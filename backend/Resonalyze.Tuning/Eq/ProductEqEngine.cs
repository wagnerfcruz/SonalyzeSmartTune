using System.Globalization;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Eq;

/// <summary>
/// The product EQ (T22.1–T22.2): it turns one channel's measured response, the target and the bank the channel already
/// dials into a bank the processor really accepts, in two stages — the persistent resonances and the left/right
/// differences first, the broad tonal shape after — quantized to the device's grid and bounded by the boost mask and the
/// operational envelope.
/// </summary>
/// <remarks>
/// <para>
/// The measurement is the response the channel plays WITH the chain it already dials, locked slots included. The engine
/// therefore never re-applies a locked slot: it keeps it in the bank and leaves its effect where it already is. The bands
/// the proposal adds are the only thing that moves, and <see cref="ProductEqProposal.RmsErrorBeforeDb"/> and
/// <see cref="ProductEqProposal.RmsErrorAfterDb"/> are read on that same basis, so the improvement is the proposal's and
/// not a re-level of the channel.
/// </para>
/// <para>
/// The level itself is never the EQ's business: <see cref="ProductEqOptions.AlignLevel"/> only removes the constant offset
/// between the measurement and the target over the fit band before shaping, and reports it as
/// <see cref="ProductEqProposal.LevelOffsetDb"/>. A cuts-only bank therefore cannot fake a level correction by digging.
/// </para>
/// <para>
/// The boost mask is consulted at the centre AND through the skirts: the fit is told which frequencies may be lifted, and
/// the finished cascade is then re-read on a dense grid, because two overlapping bands can each pass the check at their own
/// centre while their sum breaks the ceiling between them.
/// </para>
/// </remarks>
public static class ProductEqEngine
{
    /// <summary>Points per octave the proposal is reported on; the display's own resolution.</summary>
    public const double ReportPointsPerOctave = 24.0;

    /// <summary>The most repair passes the skirt check runs before it gives up and drops the offending bands.</summary>
    private const int RepairPasses = 4;

    /// <summary>
    /// The whole cascade may not exceed the ceiling by more than this, in dB, before it is repaired: the fit's own
    /// tolerance, so a bank that never lifts is not refused for rounding noise.
    /// </summary>
    private const double SkirtToleranceDb = 0.05;
    private const double NumericalCeilingToleranceDb = 1e-6;

    /// <summary>How far below its own strongest octave a channel is still considered to be playing, in dB.</summary>
    private const double UsefulBandDb = 20.0;

    /// <summary>The widest deviation a band may leave at its own centre, in dB, for the slot to be worth keeping.</summary>
    private const double KeepImprovementDb = 0.1;

    /// <summary>
    /// Proposes a bank for <paramref name="request"/> (T22.1, T22.2). The result is deterministic: the same request always
    /// gives the same bank.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> or one of its parts is null.</exception>
    /// <exception cref="ArgumentException">The source has no usable point inside the fit band, with the reason in
    /// Portuguese.</exception>
    public static ProductEqProposal Propose(ProductEqRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Source);
        ArgumentNullException.ThrowIfNull(request.ExistingBank);
        ArgumentNullException.ThrowIfNull(request.Capabilities);

        ProductEqCapabilities capabilities = request.Capabilities;
        ProductEqOptions options = request.EffectiveOptions;
        ProductEqSource source = request.Source;

        if (source.MagnitudeDb.Count < 2)
        {
            throw new ArgumentException(
                "A resposta medida do canal precisa de pelo menos dois pontos para ser equalizada.",
                nameof(request));
        }

        double lowHz = Math.Max(capabilities.MinFrequencyHz, source.MagnitudeDb[0].X);
        double highHz = Math.Min(capabilities.MaxFrequencyHz, source.MagnitudeDb[^1].X);
        if (!(highHz > lowHz))
        {
            throw new ArgumentException(
                "A resposta medida não cobre nenhuma faixa que o processador aceite equalizar.",
                nameof(request));
        }

        IReadOnlyList<double> grid = ReportGrid(lowHz, highHz);
        double[] measured = Resample(source.MagnitudeDb, grid, smoothingOctaves: options.SmoothingOctaves);
        double[] target = ResolveTarget(request.Target, grid);
        bool[] valid = UsablePoints(measured, target, grid);

        int usable = 0;
        for (int i = 0; i < valid.Length; i++)
        {
            if (valid[i])
            {
                usable++;
            }
        }

        if (usable < 2)
        {
            throw new ArgumentException(
                "A resposta medida não tem pontos finitos suficientes na faixa do processador para ser equalizada.",
                nameof(request));
        }

        double bandLevel = KeepUsefulBand(measured, target, valid, grid);
        double levelOffset = options.AlignLevel ? bandLevel : 0.0;
        var aligned = new double[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            aligned[i] = valid[i] ? measured[i] - levelOffset : double.NaN;
        }

        var warnings = new List<string>();

        // The bank that came in, and the slots it keeps.
        IReadOnlyList<DeclaredPeqSlot> existingSlots = request.ExistingBank.Slots;
        // Every slot the bank already occupies is kept exactly as it is: the proposal never rewrites, reorders or frees a
        // slot the user put something in. A slot numbered above the profile's own count is kept too, because the proposal
        // may not silently drop a setting it cannot represent.
        var lockedSlots = new List<DeclaredPeqSlot>(existingSlots.Count);
        foreach (DeclaredPeqSlot slot in existingSlots)
        {
            if (slot.Slot > capabilities.SlotCount)
            {
                warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"O slot {slot.Slot} do banco atual passa dos {capabilities.SlotCount} slots do perfil e foi mantido como está."));
            }

            lockedSlots.Add(slot);
        }

        // Every slot the bank already occupies is unavailable to the fit, whether or not its band is transparent: the
        // slot is the device's, and the user put something there.
        int occupied = Math.Min(capabilities.SlotCount, existingSlots.Count);
        int budget = Math.Max(0, capabilities.SlotCount - occupied);
        if (budget == 0 && existingSlots.Count >= capabilities.SlotCount)
        {
            warnings.Add("O banco já usa todos os slots do perfil: nenhuma banda nova cabe.");
        }

        if (options.AllowedTypes is { Count: 0 })
        {
            warnings.Add("O perfil não declara nenhuma forma de banda; só as ressonâncias com a forma padrão foram tentadas.");
        }

        double ceiling = request.BoostCeilingDb;
        bool[] boostAllowed = BoostMask(source, grid, measured, valid, options, ceiling);
        IReadOnlyList<SignalPoint> maskCurve = MaskCurve(grid, boostAllowed, ceiling);

        IReadOnlyList<PeqBandType> allowedTypes = options.AllowedTypes ?? capabilities.AllowedTypes;

        // ---- Stage 1: the persistent resonances and the left/right differences ----
        int resonanceBudget = Math.Min(budget, options.ResonanceSlots ?? ProductEqOptions.DefaultResonanceSlots(budget));
        var placed = new List<PlacedBand>(budget);
        double[] running = (double[])aligned.Clone();

        double[] trend = Trend(aligned, grid, valid, options.FineWindowOctaves);
        var fineTarget = new double[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            fineTarget[i] = valid[i] ? trend[i] : double.NaN;
        }

        if (resonanceBudget > 0)
        {
            List<PeqBand> resonances = Fit(
                grid, running, fineTarget, valid, boostAllowed, capabilities, options, ceiling,
                maxBands: resonanceBudget, qMin: options.ResonanceQMin, qMax: capabilities.ProcessorSampleRateHz > 0 ? 20.0 : 10.0,
                types: NarrowTypes(allowedTypes));
            AddPlaced(placed, resonances, grid, stage: 1, capabilities);
            Apply(running, placed, grid, capabilities);
        }

        // ---- Stage 2: the broad tonal shape ----
        int tonalBudget = Math.Max(0, budget - placed.Count);
        if (tonalBudget > 0)
        {
            List<PeqBand> tonal = Fit(
                grid, running, target, valid, boostAllowed, capabilities, options, ceiling,
                maxBands: tonalBudget, qMin: 0.4, qMax: Math.Max(0.5, options.BroadQMax),
                types: BroadTypes(allowedTypes));
            AddPlaced(placed, tonal, grid, stage: 2, capabilities);
            Apply(running, placed, grid, capabilities);
        }

        // ---- The skirts: two bands may each pass at their centre and break the ceiling between them ----
        int repaired = RepairSkirts(placed, grid, boostAllowed, ceiling, capabilities);
        if (repaired > 0)
        {
            warnings.Add(repaired == 1
                ? "Uma banda foi reduzida para as saias não passarem da máscara de boost."
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"{repaired} bandas foram reduzidas para as saias não passarem da máscara de boost."));
        }

        // ---- Quantization: the numbers the device dials, and the cascade re-read from them ----
        double quantizedCeiling = capabilities.QuantizedBoostCeilingDb(ceiling);
        List<DeclaredPeqSlot> proposedSlots = Quantize(placed, lockedSlots, capabilities, quantizedCeiling, grid, warnings);
        var proposedBank = proposedSlots.Count == 0
            ? DeclaredPeqBank.ConfirmedEmpty
            : DeclaredPeqBank.Known(proposedSlots);

        // The skirt check ran on the FITTED bands; quantization then rounds each gain to the device's step, and a step
        // rounded up can push the cascade past the mask it just satisfied. The check is therefore run AGAIN on the cascade
        // the device will actually play, and any band still over is reduced or dropped until the sum holds.
        int quantizedRepairs = EnforceMaskOnBank(proposedSlots, lockedSlots, grid, boostAllowed, quantizedCeiling, capabilities);
        if (quantizedRepairs > 0)
        {
            proposedBank = proposedSlots.Count == 0
                ? DeclaredPeqBank.ConfirmedEmpty
                : DeclaredPeqBank.Known(proposedSlots);

            // The pass above changed the bank's own slots, so the proposal's band list is brought back in step with it:
            // a band the pass removed leaves the list, and a band it reduced carries the reduced gain and the restated Q.
            // Without this the DTO would describe bands the bank no longer has, and TotalEqDb would disagree with Bands.
            SyncPlaced(placed, proposedSlots, grid, capabilities);

            warnings.Add(quantizedRepairs == 1
                ? "Uma banda foi reduzida depois do arredondamento para a cascata não passar da máscara de boost."
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"{quantizedRepairs} bandas foram reduzidas depois do arredondamento para a cascata não passar da máscara de boost."));
        }

        // The measurement ALREADY carries whatever chain the channel plays, locked slots included. Only the NEW bands are
        // a change to it, so the improvement is read on their own cascade: summing the whole bank would count every locked
        // slot a second time and make a full bank look like it improved the channel.
        var newSlots = new List<DeclaredPeqSlot>(proposedSlots.Count);
        var lockedNumbers = new HashSet<int>(lockedSlots.Select(slot => slot.Slot));
        foreach (DeclaredPeqSlot slot in proposedSlots)
        {
            if (!lockedNumbers.Contains(slot.Slot))
            {
                newSlots.Add(slot);
            }
        }

        var deltaBank = newSlots.Count == 0
            ? DeclaredPeqBank.ConfirmedEmpty
            : DeclaredPeqBank.Known(newSlots);
        double[] delta = CascadeDb(deltaBank, grid, capabilities.ProcessorSampleRateHz);
        double[] whole = CascadeDb(proposedBank, grid, capabilities.ProcessorSampleRateHz);

        double errorBefore = RmsDeviation(aligned, target, valid);
        var after = new double[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            after[i] = valid[i] ? aligned[i] + delta[i] : double.NaN;
        }

        double errorAfter = RmsDeviation(after, target, valid);
        double highest = Highest(whole, grid, valid);

        bool improves = newSlots.Count > 0 && double.IsFinite(errorAfter) && double.IsFinite(errorBefore) &&
                        errorAfter + KeepImprovementDb < errorBefore;
        if (!improves)
        {
            // The budget could not buy anything: the bank the channel already dials goes back untouched, and the reason
            // says why rather than leaving the user with a silent no-op.
            string reason = ExplainNoGain(request, budget, occupied, errorBefore, errorAfter, options);
            double[] unchanged = CascadeDb(request.ExistingBank, grid, capabilities.ProcessorSampleRateHz);
            return new ProductEqProposal(
                source.ChannelId,
                request.ExistingBank,
                Array.Empty<ProductEqBandProposal>(),
                ToCurve(grid, unchanged),
                maskCurve,
                errorBefore,
                errorBefore,
                Highest(unchanged, grid, valid),
                levelOffset,
                0.0,
                Changed: false,
                reason,
                Array.AsReadOnly(warnings.ToArray()),
                DeclaredPeqBank.ConfirmedEmpty);
        }

        var bandProposals = new ProductEqBandProposal[placed.Count];
        for (int i = 0; i < placed.Count; i++)
        {
            bandProposals[i] = new ProductEqBandProposal(
                placed[i].Slot,
                placed[i].Band,
                BandResponse(placed[i].Band, grid, capabilities.ProcessorSampleRateHz),
                placed[i].Stage);
        }

        return new ProductEqProposal(
            source.ChannelId,
            proposedBank,
            Array.AsReadOnly(bandProposals),
            ToCurve(grid, whole),
            maskCurve,
            errorBefore,
            errorAfter,
            highest,
            levelOffset,
            0.0,
            Changed: true,
            Reason: null,
            Array.AsReadOnly(warnings.ToArray()),
            deltaBank);
    }

    /// <summary>
    /// Proposes the two sides of a pair (T22.1): each fitted against the same target, with the pair's own difference read
    /// before and after. A side whose fit cannot improve keeps its bank, so one side's gain never forces the other's.
    /// </summary>
    /// <param name="left">The left side's request.</param>
    /// <param name="right">The right side's request.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ProductEqPairProposal ProposePair(ProductEqRequest left, ProductEqRequest right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        ProductEqProposal leftProposal = Propose(left);
        ProductEqProposal rightProposal = Propose(right);

        double before = PairDifference(left, right, useProposal: false);
        double after = PairDifference(left, right, useProposal: true, leftProposal, rightProposal);

        var warnings = new List<string>();
        warnings.AddRange(leftProposal.Warnings);
        warnings.AddRange(rightProposal.Warnings);
        if (double.IsFinite(before) && double.IsFinite(after) && after > before + 1.0)
        {
            warnings.Add(
                "A diferença entre os lados aumentou depois do EQ: confira a simetria dos canais antes de aplicar.");
        }

        return new ProductEqPairProposal(
            new ProductEqSideProposal(leftProposal, before, after),
            new ProductEqSideProposal(rightProposal, before, after),
            before,
            after,
            Array.AsReadOnly(warnings.ToArray()));

        double PairDifference(
            ProductEqRequest leftRequest,
            ProductEqRequest rightRequest,
            bool useProposal,
            ProductEqProposal? appliedLeft = null,
            ProductEqProposal? appliedRight = null)
        {
            IReadOnlyList<SignalPoint> leftPoints = leftRequest.Source.MagnitudeDb;
            IReadOnlyList<SignalPoint> rightPoints = rightRequest.Source.MagnitudeDb;
            double lo = Math.Max(leftPoints[0].X, rightPoints[0].X);
            double hi = Math.Min(leftPoints[^1].X, rightPoints[^1].X);
            lo = Math.Max(lo, leftRequest.Capabilities.MinFrequencyHz);
            hi = Math.Min(hi, leftRequest.Capabilities.MaxFrequencyHz);
            if (!(hi > lo))
            {
                return double.NaN;
            }

            IReadOnlyList<double> shared = ReportGrid(lo, hi);
            double[] l = Resample(leftPoints, shared, leftRequest.EffectiveOptions.SmoothingOctaves);
            double[] r = Resample(rightPoints, shared, rightRequest.EffectiveOptions.SmoothingOctaves);
            if (useProposal && appliedLeft is not null && appliedRight is not null)
            {
                // Only the bands the proposal ADDS: the measurement already carries whatever chain each side plays,
                // locked slots included, so adding the whole bank again would count every locked slot twice and report a
                // difference the car does not have.
                double[] lc = appliedLeft.AddedCascadeDb(shared, leftRequest.Capabilities.ProcessorSampleRateHz);
                double[] rc = appliedRight.AddedCascadeDb(shared, rightRequest.Capabilities.ProcessorSampleRateHz);
                for (int i = 0; i < shared.Count; i++)
                {
                    if (double.IsFinite(l[i]) && double.IsFinite(lc[i]))
                    {
                        l[i] += lc[i];
                    }

                    if (double.IsFinite(r[i]) && double.IsFinite(rc[i]))
                    {
                        r[i] += rc[i];
                    }
                }
            }

            double sum = 0.0;
            int count = 0;
            for (int i = 0; i < shared.Count; i++)
            {
                if (!double.IsFinite(l[i]) || !double.IsFinite(r[i]))
                {
                    continue;
                }

                double difference = l[i] - r[i];
                sum += difference * difference;
                count++;
            }

            return count > 0 ? Math.Sqrt(sum / count) : double.NaN;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The fit itself
    // ---------------------------------------------------------------------------------------------------------------

    private static List<PeqBand> Fit(
        IReadOnlyList<double> grid,
        double[] source,
        double[] target,
        bool[] valid,
        bool[] boostAllowed,
        ProductEqCapabilities capabilities,
        ProductEqOptions options,
        double ceiling,
        int maxBands,
        double qMin,
        double qMax,
        IReadOnlyList<PeqBandType> types)
    {
        if (maxBands <= 0)
        {
            return new List<PeqBand>();
        }

        var sourcePoints = new List<SignalPoint>(grid.Count);
        var targetPoints = new List<SignalPoint>(grid.Count);
        for (int i = 0; i < grid.Count; i++)
        {
            if (!valid[i])
            {
                continue;
            }

            sourcePoints.Add(new SignalPoint(grid[i], source[i]));
            targetPoints.Add(new SignalPoint(grid[i], target[i]));
        }

        if (sourcePoints.Count < 2)
        {
            return new List<PeqBand>();
        }

        var noBoost = new List<EqNoBoostBand>();
        for (int i = 0; i < grid.Count; i++)
        {
            if (valid[i] && !boostAllowed[i])
            {
                noBoost.Add(new EqNoBoostBand(grid[i], grid[i]));
            }
        }

        var fitOptions = new EqAutoTuner.Options
        {
            MaxBands = maxBands,
            MinFrequencyHz = grid[0],
            MaxFrequencyHz = grid[^1],
            BandGainMinDb = capabilities.BandGainMinDb,
            BandGainMaxDb = Math.Max(0.0, Math.Min(ceiling, capabilities.BandGainMaxDb)),
            QMin = qMin,
            QMax = qMax,
            // The level is not the EQ's: the preamp is pinned to 0 so a fitted bank never re-levels the channel.
            PreampMinDb = 0.0,
            PreampMaxDb = 0.0,
            TotalGainMaxDb = options.BoostPolicy == ProductEqBoostPolicy.CutsOnly ? 0.0 : ceiling,
            StopResidualDb = options.StopResidualDb,
            SampleRateHz = capabilities.ProcessorSampleRateHz,
            Boosts = options.BoostPolicy == ProductEqBoostPolicy.CutsOnly
                ? EqAutoTuneBoosts.Off
                : EqAutoTuneBoosts.Allowed,
            BoostMask = new EqBoostabilityMask.Options { CoherenceFloor = options.CoherenceFloor },
            ForbiddenRegionMaxBoostDb = options.ForbiddenRegionMaxBoostDb,
            NoBoostBands = noBoost,
            AllowShelves = types.Any(type => type.IsShelving())
        };

        EqualizationCurve fitted = EqAutoTuner.Tune(sourcePoints, targetPoints, fitOptions);
        var bands = new List<PeqBand>(fitted.Bands.Count);
        foreach (PeqBand band in fitted.Bands)
        {
            // A band the device cannot dial is not a proposal: the shapes are the profile's, not the fitter's.
            if (!types.Contains(band.Type))
            {
                continue;
            }

            if (band.FrequencyHz < grid[0] || band.FrequencyHz > grid[^1])
            {
                continue;
            }

            bands.Add(band);
        }

        return bands;
    }

    private static IReadOnlyList<PeqBandType> NarrowTypes(IReadOnlyList<PeqBandType> allowed)
    {
        var types = new List<PeqBandType>(2);
        if (allowed.Contains(PeqBandType.Peaking))
        {
            types.Add(PeqBandType.Peaking);
        }

        return types.Count > 0 ? types : allowed;
    }

    private static IReadOnlyList<PeqBandType> BroadTypes(IReadOnlyList<PeqBandType> allowed) =>
        allowed.Where(type => !type.IsAllPass()).ToList();

    private static void AddPlaced(
        List<PlacedBand> placed,
        IReadOnlyList<PeqBand> bands,
        IReadOnlyList<double> grid,
        int stage,
        ProductEqCapabilities capabilities)
    {
        foreach (PeqBand band in bands)
        {
            placed.Add(new PlacedBand(
                Slot: 0,
                Band: band,
                Stage: stage,
                Response: BandResponseArray(band, grid, capabilities.ProcessorSampleRateHz)));
        }
    }

    private static void Apply(
        double[] running,
        List<PlacedBand> placed,
        IReadOnlyList<double> grid,
        ProductEqCapabilities capabilities)
    {
        double[] cascade = CascadeOfPlaced(placed, grid, capabilities.ProcessorSampleRateHz);
        for (int i = 0; i < grid.Count; i++)
        {
            if (double.IsFinite(running[i]))
            {
                running[i] += cascade[i];
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The skirts and the quantization
    // ---------------------------------------------------------------------------------------------------------------

    private static int RepairSkirts(
        List<PlacedBand> placed,
        IReadOnlyList<double> grid,
        bool[] boostAllowed,
        double ceiling,
        ProductEqCapabilities capabilities)
    {
        int repairs = 0;
        for (int pass = 0; pass < RepairPasses; pass++)
        {
            double[] cascade = CascadeOfPlaced(placed, grid, capabilities.ProcessorSampleRateHz);
            int worst = -1;
            double excess = 0.0;
            for (int i = 0; i < grid.Count; i++)
            {
                if (!double.IsFinite(cascade[i]))
                {
                    continue;
                }

                double limit = boostAllowed[i] ? ceiling : 0.0;
                double over = cascade[i] - limit;
                if (over > excess + SkirtToleranceDb)
                {
                    excess = over;
                    worst = i;
                }
            }

            if (worst < 0)
            {
                return repairs;
            }

            // The band with the most gain at the offending frequency is the one to shrink: it is the one whose skirt is
            // lifting a frequency the mask forbids.
            int target = -1;
            double share = 0.0;
            for (int b = 0; b < placed.Count; b++)
            {
                double response = placed[b].Response[worst];
                if (double.IsFinite(response) && response > share)
                {
                    share = response;
                    target = b;
                }
            }

            if (target < 0)
            {
                return repairs;
            }

            PlacedBand band = placed[target];
            double reduced = band.Band.GainDb - excess - SkirtToleranceDb;
            if (reduced <= 0.0)
            {
                placed.RemoveAt(target);
            }
            else
            {
                placed[target] = band with
                {
                    Band = band.Band with { GainDb = reduced },
                    Response = BandResponseArray(band.Band with { GainDb = reduced }, grid, capabilities.ProcessorSampleRateHz)
                };
            }

            repairs++;
        }

        return repairs;
    }

    /// <summary>
    /// Gives every placed band the slot it will occupy and the numbers the device dials. The bands are UPDATED in place so
    /// the proposal's own list carries the slot each one went to — a band reported with slot 0 would be a band the Auto
    /// PEQ Table could not place.
    /// </summary>
    /// <summary>
    /// Holds the mask on the cascade the device will actually play (T22.2): after quantization each gain is a step of the
    /// device's grid, and a step rounded up can push the sum past the ceiling the fit had satisfied. The slots the bank
    /// already carried are never touched — they are the user's — so only the proposal's own bands are reduced, and a band
    /// reduced to nothing is removed. Returns how many bands were changed.
    /// </summary>
    private static int EnforceMaskOnBank(
        List<DeclaredPeqSlot> proposedSlots,
        IReadOnlyList<DeclaredPeqSlot> lockedSlots,
        IReadOnlyList<double> grid,
        bool[] boostAllowed,
        double ceiling,
        ProductEqCapabilities capabilities)
    {
        var lockedNumbers = new HashSet<int>(lockedSlots.Select(slot => slot.Slot));
        int repairs = 0;

        for (int pass = 0; pass < RepairPasses; pass++)
        {
            var bank = proposedSlots.Count == 0
                ? DeclaredPeqBank.ConfirmedEmpty
                : DeclaredPeqBank.Known(proposedSlots);
            double[] cascade = CascadeDb(bank, grid, capabilities.ProcessorSampleRateHz);

            int worstBin = -1;
            double excess = 0.0;
            for (int i = 0; i < grid.Count; i++)
            {
                if (!double.IsFinite(cascade[i]))
                {
                    continue;
                }

                // Where the mask forbids a boost the limit is zero; where it allows one it is the ceiling. The locked
                // slots' own contribution is part of the sum, so a proposal is judged on the bank as a whole.
                // On the quantized bank, numerical tolerance (not the acoustic skirt tolerance) guards the protection
                // ceiling so a step rounded up by 0.04 dB never slips past the envelope.
                double limit = boostAllowed[i] ? ceiling : 0.0;
                double over = cascade[i] - limit;
                if (over > NumericalCeilingToleranceDb && over > excess + NumericalCeilingToleranceDb)
                {
                    excess = over;
                    worstBin = i;
                }
            }

            if (worstBin < 0)
            {
                return repairs;
            }

            // The NEW band contributing most at the offending bin is the one to shrink; a bank whose excess is entirely
            // the locked slots' is left alone, because the proposal may not rewrite what the user dialled.
            int target = -1;
            double share = 0.0;
            for (int i = 0; i < proposedSlots.Count; i++)
            {
                if (lockedNumbers.Contains(proposedSlots[i].Slot) || proposedSlots[i].Bypassed)
                {
                    continue;
                }

                double response = DigitalEqualizationResponse.MagnitudeDbAt(
                    proposedSlots[i].ToBand(), grid[worstBin], capabilities.ProcessorSampleRateHz);
                if (double.IsFinite(response) && response > share)
                {
                    share = response;
                    target = i;
                }
            }

            if (target < 0)
            {
                return repairs;
            }

            DeclaredPeqSlot slot = proposedSlots[target];

            // Rounded DOWN to the device's step, never to nearest: the band is being shrunk to get under the ceiling, and
            // a step rounded back up would leave the very breach this pass exists to remove.
            double wanted = slot.GainDb - excess;
            double reduced = capabilities.BandGainStepDb > 0.0
                ? Math.Floor((wanted / capabilities.BandGainStepDb) + 1e-9) * capabilities.BandGainStepDb
                : wanted;
            if (capabilities.BandGainStepDb > 0.0 && reduced >= slot.GainDb - 1e-9)
            {
                reduced = slot.GainDb - capabilities.BandGainStepDb;
            }

            if (reduced <= 0.0)
            {
                // A boost that cannot be shrunk and still boost is not a boost: the band goes rather than turning into a
                // cut the fit never asked for.
                proposedSlots.RemoveAt(target);
            }
            else
            {
                // The Q travels with the gain: the dialled number is the convention's own, so the reduced band is
                // restated before it goes back into the slot.
                PeqBand rbj = slot.ToBand() with { GainDb = reduced };
                PeqBand dialled = PeqQConventions.ToConvention(rbj, slot.Convention);
                proposedSlots[target] = slot with { GainDb = reduced, Q = dialled.Q };
            }

            repairs++;
        }

        return repairs;
    }

    /// <summary>
    /// Brings the proposal's band list back in step with the bank after a post-quantization repair: a band the repair
    /// removed leaves the list, and a band it reduced carries the reduced gain, the restated Q and the response of the
    /// band the device will actually dial. The order is kept, so the list reads the same way it did before the repair.
    /// </summary>
    private static void SyncPlaced(
        List<PlacedBand> placed,
        IReadOnlyList<DeclaredPeqSlot> proposedSlots,
        IReadOnlyList<double> grid,
        ProductEqCapabilities capabilities)
    {
        var bySlot = new Dictionary<int, DeclaredPeqSlot>(proposedSlots.Count);
        foreach (DeclaredPeqSlot slot in proposedSlots)
        {
            bySlot[slot.Slot] = slot;
        }

        for (int i = placed.Count - 1; i >= 0; i--)
        {
            PlacedBand band = placed[i];

            // A placed band with no slot never reached the bank (it was dropped by quantization), so it is not part of the
            // proposal either.
            if (band.Slot < 1 || !bySlot.TryGetValue(band.Slot, out DeclaredPeqSlot? slot))
            {
                placed.RemoveAt(i);
                continue;
            }

            // The slot's band is the RBJ one the cascade computes; its response is re-read from it, never from the fitted
            // band the repair may have shrunk.
            PeqBand realized = slot.ToBand();
            if (Math.Abs(realized.GainDb - band.Band.GainDb) < 1e-12 &&
                Math.Abs(realized.Q - band.Band.Q) < 1e-12 &&
                Math.Abs(realized.FrequencyHz - band.Band.FrequencyHz) < 1e-12)
            {
                continue;
            }

            placed[i] = band with
            {
                Band = realized,
                Response = BandResponseArray(realized, grid, capabilities.ProcessorSampleRateHz)
            };
        }
    }

    private static List<DeclaredPeqSlot> Quantize(
        List<PlacedBand> placed,
        IReadOnlyList<DeclaredPeqSlot> lockedSlots,
        ProductEqCapabilities capabilities,
        double quantizedCeiling,
        IReadOnlyList<double> grid,
        List<string> warnings)
    {
        var used = new HashSet<int>();
        foreach (DeclaredPeqSlot slot in lockedSlots)
        {
            used.Add(slot.Slot);
        }

        var result = new List<DeclaredPeqSlot>(lockedSlots.Count + placed.Count);
        result.AddRange(lockedSlots);

        // The bands are taken in frequency order so the slot numbering is deterministic, and the ones that survive
        // quantization keep their place in the proposal's own list.
        var ordered = placed.OrderBy(band => band.Band.FrequencyHz).ToList();
        var kept = new List<PlacedBand>(ordered.Count);
        int next = 1;
        foreach (PlacedBand band in ordered)
        {
            while (next <= capabilities.SlotCount && used.Contains(next))
            {
                next++;
            }

            if (next > capabilities.SlotCount)
            {
                warnings.Add("Os slots livres acabaram antes de todas as bandas caberem; as bandas restantes foram descartadas.");
                break;
            }

            double gain = QuantizeStep(band.Band.GainDb, capabilities.BandGainStepDb);
            double maxPositiveGain = Math.Min(capabilities.BandGainMaxDb, Math.Max(0.0, quantizedCeiling));
            gain = Math.Clamp(gain, capabilities.BandGainMinDb, maxPositiveGain);
            double frequency = capabilities.FrequencyStepHz > 0.0
                ? QuantizeStep(band.Band.FrequencyHz, capabilities.FrequencyStepHz)
                : band.Band.FrequencyHz;
            frequency = Math.Clamp(frequency, capabilities.MinFrequencyHz, Math.Min(capabilities.MaxFrequencyHz, capabilities.NyquistHz * 0.98));

            if (gain == 0.0)
            {
                // A band quantized to nothing costs a slot and buys nothing: the slot stays free.
                continue;
            }

            // The number is dialled in the device's convention: the cascade computes RBJ, so the slot carries the
            // convention's own Q and the reader restates it.
            PeqBand rbj = band.Band with { FrequencyHz = frequency, GainDb = gain };
            PeqBand dialled = PeqQConventions.ToConvention(rbj, capabilities.QConvention);

            used.Add(next);
            kept.Add(band with
            {
                Slot = next,
                Band = rbj,
                Response = BandResponseArray(rbj, grid, capabilities.ProcessorSampleRateHz)
            });
            result.Add(new DeclaredPeqSlot(
                next,
                dialled.Type,
                frequency,
                gain,
                dialled.Q,
                capabilities.QConvention,
                Bypassed: false,
                DeclarationSource: "Auto EQ"));
            next++;
        }

        // The proposal's list becomes the bands that really went in, with their slots and their quantized numbers.
        placed.Clear();
        placed.AddRange(kept);

        result.Sort((left, right) => left.Slot.CompareTo(right.Slot));
        return result;
    }

    private static double QuantizeStep(double value, double step) =>
        step > 0.0 ? Math.Round(value / step, MidpointRounding.AwayFromZero) * step : value;

    // ---------------------------------------------------------------------------------------------------------------
    // The boost mask
    // ---------------------------------------------------------------------------------------------------------------

    private static bool[] BoostMask(
        ProductEqSource source,
        IReadOnlyList<double> grid,
        double[] measured,
        bool[] valid,
        ProductEqOptions options,
        double ceiling)
    {
        double[]? coherence = null;
        if (source.Coherence is { Count: >= 2 } points)
        {
            coherence = Resample(points, grid, smoothingOctaves: 0.0);
        }

        bool[] allowed = EqBoostabilityMask.ComputeBoostAllowed(
            grid,
            measured,
            valid,
            coherence,
            new EqBoostabilityMask.Options { CoherenceFloor = options.CoherenceFloor });

        // A null whose depth the dispersion does not confirm is not a null: an MMM band with a large spatial spread is a
        // seat-dependent cancellation, and a boost there lifts one seat and digs another.
        if (source.SpreadDb is { Count: >= 2 } spreadPoints)
        {
            double[] spread = Resample(spreadPoints, grid, smoothingOctaves: 0.0);
            for (int i = 0; i < grid.Count; i++)
            {
                if (double.IsFinite(spread[i]) && spread[i] > NullSpreadLimitDb)
                {
                    allowed[i] = false;
                }
            }
        }

        if (options.BoostPolicy == ProductEqBoostPolicy.CutsOnly)
        {
            Array.Clear(allowed);
        }
        else if (!(ceiling > 0.0))
        {
            Array.Clear(allowed);
        }

        return allowed;
    }

    /// <summary>The spatial spread above which a dip is a seat's and not the cabin's, in dB.</summary>
    public const double NullSpreadLimitDb = 6.0;

    private static IReadOnlyList<SignalPoint> MaskCurve(
        IReadOnlyList<double> grid,
        bool[] boostAllowed,
        double ceiling)
    {
        var points = new SignalPoint[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            points[i] = new SignalPoint(grid[i], boostAllowed[i] ? ceiling : 0.0);
        }

        return Array.AsReadOnly(points);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Curves and helpers
    // ---------------------------------------------------------------------------------------------------------------

    private static IReadOnlyList<double> ReportGrid(double lowHz, double highHz)
    {
        double ratio = Math.Pow(2.0, 1.0 / ReportPointsPerOctave);
        var grid = new List<double>(512);
        for (double value = lowHz; value <= highHz; value *= ratio)
        {
            grid.Add(value);
        }

        if (grid.Count == 0 || grid[^1] < highHz)
        {
            grid.Add(highHz);
        }

        return grid;
    }

    private static double[] Resample(
        IReadOnlyList<SignalPoint> points,
        IReadOnlyList<double> grid,
        double smoothingOctaves)
    {
        var values = new double[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            values[i] = InterpolateDbLog(points, grid[i]);
        }

        return smoothingOctaves > 0.0 ? Smooth(values, grid, smoothingOctaves) : values;
    }

    // Linear in ln f, with a NaN gap read as a gap and no end clamp: a point outside the measured range has no value, and
    // an extrapolated one would be a reading the capture never made.
    private static double InterpolateDbLog(IReadOnlyList<SignalPoint> points, double frequencyHz)
    {
        int count = points.Count;
        if (count == 0 || !double.IsFinite(frequencyHz))
        {
            return double.NaN;
        }

        if (frequencyHz < points[0].X || frequencyHz > points[count - 1].X)
        {
            return double.NaN;
        }

        int lo = 0;
        int hi = count - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (points[mid].X <= frequencyHz)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        SignalPoint a = points[lo];
        SignalPoint b = points[hi];
        if (!double.IsFinite(a.Y) || !double.IsFinite(b.Y))
        {
            return double.NaN;
        }

        if (a.X <= 0.0 || b.X <= 0.0)
        {
            return a.Y;
        }

        double span = Math.Log(b.X) - Math.Log(a.X);
        if (!(span > 0.0))
        {
            return a.Y;
        }

        double fraction = (Math.Log(frequencyHz) - Math.Log(a.X)) / span;
        return a.Y + fraction * (b.Y - a.Y);
    }

    // A moving mean in log frequency, skipped over gaps: the display's smoothing, applied to the fit's input only.
    private static double[] Smooth(double[] values, IReadOnlyList<double> grid, double octaves)
    {
        var result = new double[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            if (!double.IsFinite(values[i]))
            {
                result[i] = double.NaN;
                continue;
            }

            double center = Math.Log2(grid[i]);
            double sum = 0.0;
            int count = 0;
            for (int j = 0; j < values.Length; j++)
            {
                if (!double.IsFinite(values[j]))
                {
                    continue;
                }

                if (Math.Abs(Math.Log2(grid[j]) - center) <= octaves / 2.0)
                {
                    sum += values[j];
                    count++;
                }
            }

            result[i] = count > 0 ? sum / count : values[i];
        }

        return result;
    }

    private static double[] Trend(double[] values, IReadOnlyList<double> grid, bool[] valid, double octaves)
    {
        var trend = new double[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            if (!valid[i])
            {
                trend[i] = double.NaN;
                continue;
            }

            double center = Math.Log2(grid[i]);
            double sum = 0.0;
            int count = 0;
            for (int j = 0; j < values.Length; j++)
            {
                if (!valid[j])
                {
                    continue;
                }

                if (Math.Abs(Math.Log2(grid[j]) - center) <= octaves / 2.0)
                {
                    sum += values[j];
                    count++;
                }
            }

            trend[i] = count > 0 ? sum / count : values[i];
        }

        return trend;
    }

    private static double[] ResolveTarget(TargetCurve? target, IReadOnlyList<double> grid)
    {
        var values = new double[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            values[i] = target?.LevelAt(grid[i]) ?? 0.0;
        }

        return values;
    }

    private static bool[] UsablePoints(double[] measured, double[] target, IReadOnlyList<double> grid)
    {
        var valid = new bool[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            valid[i] = double.IsFinite(measured[i]) && double.IsFinite(target[i]);
        }

        return valid;
    }

    // The channel plays only part of the grid. Its stopband and noise floor are neither its level nor something to shape:
    // averaged in, they pull the level down and the fit then digs the band the driver really plays. The band is one
    // contiguous range read on the one-octave trend, so a dip INSIDE it stays in and is still seen by the boost mask.
    // Returns the level over the band and clears the points outside it.
    private static double KeepUsefulBand(double[] measured, double[] target, bool[] valid, IReadOnlyList<double> grid)
    {
        var deviation = new double[measured.Length];
        for (int i = 0; i < deviation.Length; i++)
        {
            deviation[i] = valid[i] ? measured[i] - target[i] : double.NaN;
        }

        double[] trend = Trend(deviation, grid, valid, octaves: 1.0);
        double top = double.NegativeInfinity;
        foreach (double value in trend)
        {
            if (value > top)
            {
                top = value;
            }
        }

        int first = Array.FindIndex(trend, value => value >= top - UsefulBandDb);
        int last = Array.FindLastIndex(trend, value => value >= top - UsefulBandDb);
        var inside = new List<double>(last - first + 1);
        bool bandLimited = false;
        for (int i = 0; i < valid.Length; i++)
        {
            if (!valid[i])
            {
                continue;
            }

            if (i < first || i > last)
            {
                valid[i] = false;
                bandLimited = true;
                continue;
            }

            inside.Add(deviation[i]);
        }

        // The skirts still inside the range pull a mean down; the median holds the level of the passband.
        if (!bandLimited)
        {
            return inside.Average();
        }

        inside.Sort();
        return inside[inside.Count / 2];
    }

    private static double RmsDeviation(double[] values, double[] target, bool[] valid)
    {
        double sum = 0.0;
        int count = 0;
        for (int i = 0; i < valid.Length; i++)
        {
            if (!valid[i] || !double.IsFinite(values[i]))
            {
                continue;
            }

            double error = values[i] - target[i];
            sum += error * error;
            count++;
        }

        return count > 0 ? Math.Sqrt(sum / count) : double.NaN;
    }

    private static double Highest(double[] cascade, IReadOnlyList<double> grid, bool[] valid)
    {
        double highest = 0.0;
        for (int i = 0; i < grid.Count; i++)
        {
            if (valid[i] && double.IsFinite(cascade[i]) && cascade[i] > highest)
            {
                highest = cascade[i];
            }
        }

        return highest;
    }

    private static IReadOnlyList<SignalPoint> ToCurve(IReadOnlyList<double> grid, double[] values)
    {
        var points = new SignalPoint[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            points[i] = new SignalPoint(grid[i], values[i]);
        }

        return Array.AsReadOnly(points);
    }

    private static IReadOnlyList<SignalPoint> BandResponse(
        PeqBand band,
        IReadOnlyList<double> grid,
        int processorSampleRateHz) =>
        ToCurve(grid, BandResponseArray(band, grid, processorSampleRateHz));

    private static double[] BandResponseArray(
        PeqBand band,
        IReadOnlyList<double> grid,
        int processorSampleRateHz)
    {
        var values = new double[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            values[i] = DigitalEqualizationResponse.MagnitudeDbAt(band, grid[i], processorSampleRateHz);
        }

        return values;
    }

    /// <summary>
    /// The magnitude of <paramref name="bank"/>'s whole cascade, preamp excluded, on <paramref name="grid"/>. A bank whose
    /// state is <see cref="PeqDeclarationState.Unknown"/> reads NaN everywhere: nobody declared it, so its response is not
    /// a number. Exposed so a caller can read the cascade of the bands a proposal ADDS without re-deriving the arithmetic.
    /// </summary>
    /// <param name="bank">The bank to read.</param>
    /// <param name="grid">The frequencies, ascending.</param>
    /// <param name="processorSampleRateHz">The DSP's filter rate.</param>
    /// <exception cref="ArgumentNullException"><paramref name="bank"/> or <paramref name="grid"/> is null.</exception>
    public static double[] CascadeOf(
        DeclaredPeqBank bank,
        IReadOnlyList<double> grid,
        int processorSampleRateHz)
    {
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(grid);

        return CascadeDb(bank, grid, processorSampleRateHz);
    }

    private static double[] CascadeDb(
        DeclaredPeqBank bank,
        IReadOnlyList<double> grid,
        int processorSampleRateHz)
    {
        var values = new double[grid.Count];
        if (bank.State == PeqDeclarationState.Unknown)
        {
            for (int i = 0; i < grid.Count; i++)
            {
                values[i] = double.NaN;
            }

            return values;
        }

        PeqBand[] bands = bank.ActiveBands();
        for (int i = 0; i < grid.Count; i++)
        {
            double total = 0.0;
            for (int b = 0; b < bands.Length; b++)
            {
                total += DigitalEqualizationResponse.MagnitudeDbAt(bands[b], grid[i], processorSampleRateHz);
            }

            values[i] = total;
        }

        return values;
    }

    private static double[] CascadeOfPlaced(
        IReadOnlyList<PlacedBand> placed,
        IReadOnlyList<double> grid,
        int processorSampleRateHz)
    {
        var values = new double[grid.Count];
        foreach (PlacedBand band in placed)
        {
            double[] response = band.Response.Count == grid.Count
                ? ArrayFrom(band.Response)
                : BandResponseArray(band.Band, grid, processorSampleRateHz);
            for (int i = 0; i < grid.Count; i++)
            {
                values[i] += response[i];
            }
        }

        return values;
    }

    private static double[] ArrayFrom(IReadOnlyList<double> values)
    {
        var copy = new double[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            copy[i] = values[i];
        }

        return copy;
    }

    private static string ExplainNoGain(
        ProductEqRequest request,
        int budget,
        int occupied,
        double errorBefore,
        double errorAfter,
        ProductEqOptions options)
    {
        ProductEqCapabilities capabilities = request.Capabilities;
        if (budget == 0)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"O canal já usa todos os {capabilities.SlotCount} slots do perfil: não há slot livre para melhorar o ajuste.");
        }

        if (options.BoostPolicy == ProductEqBoostPolicy.CutsOnly && !(request.BoostCeilingDb > 0.0))
        {
            return "O envelope operacional não deixa folga de ganho neste canal, então o banco só pode cortar, e cortar não aproxima a resposta do alvo.";
        }

        if (!double.IsFinite(errorBefore))
        {
            return "A resposta medida não tem pontos comparáveis com o alvo na faixa do processador.";
        }

        if (double.IsFinite(errorAfter) && errorAfter >= errorBefore)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"O orçamento de {budget} slot(s) não reduz o erro: ele fica em {PtBr.Number(errorAfter, 2)} dB contra {PtBr.Number(errorBefore, 2)} dB antes, então o banco atual foi mantido.");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"As bandas que cabem em {budget} slot(s) não melhoram o erro em mais de {PtBr.Number(KeepImprovementDb, 2)} dB, então o banco atual foi mantido.");
    }

    private sealed record PlacedBand(
        int Slot,
        PeqBand Band,
        int Stage,
        IReadOnlyList<double> Response);
}
