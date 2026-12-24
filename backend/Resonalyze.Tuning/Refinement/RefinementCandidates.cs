using System.Globalization;
using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Refinement;

/// <summary>One candidate of T23.2, with its delta, its readings and its comparison against A.</summary>
/// <param name="Kind">Which of the four candidates it is.</param>
/// <param name="Delta">The delta that turns A into this candidate.</param>
/// <param name="Metrics">The candidate's readings.</param>
/// <param name="Comparison">Its comparison against A, with the gain the decision reads.</param>
/// <param name="Recommended">True when this is the candidate the flow recommends applying.</param>
/// <param name="Preserved">True when A is preserved instead of this candidate: the gain sat inside the repeatability, or
/// the candidate could not be built.</param>
/// <param name="Reason">Why the candidate is or is not recommended, in Portuguese.</param>
/// <param name="PostEq">The alignment check made after the filters were final (N05); null when they did not change.</param>
public sealed record RefinementCandidate(
    RefinementDeltaKind Kind,
    RefinementDelta Delta,
    RefinementMetrics Metrics,
    RefinementComparison Comparison,
    bool Recommended,
    bool Preserved,
    string Reason,
    PostEqReport? PostEq = null);

/// <summary>
/// The whole evaluation of T23.2: A's readings, the four candidates, and which one the flow recommends — or A itself,
/// when no candidate beats the repeatability.
/// </summary>
/// <param name="Base">A's readings.</param>
/// <param name="Candidates">The four candidates, in the design's order: A, retimed, minimal, structural.</param>
/// <param name="Recommended">The recommended candidate; the unchanged one when A is preserved.</param>
/// <param name="PreservedBase">True when A is the answer: no candidate beat the repeatability.</param>
/// <param name="Justification">The decision in Portuguese, ready to show the user.</param>
public sealed record RefinementEvaluation(
    RefinementMetrics Base,
    IReadOnlyList<RefinementCandidate> Candidates,
    RefinementCandidate Recommended,
    bool PreservedBase,
    string Justification);

/// <summary>What the candidate builder needs beyond the plants (T23.2).</summary>
/// <param name="Profile">The active profile: the grid every delay, gain and crossover must belong to.</param>
/// <param name="Car">The car, whose roles give the sums their members.</param>
/// <param name="Envelope">The operational envelope; null when the user did not declare it.</param>
/// <param name="Target">The target curve the candidates aim at; null reads a flat target.</param>
/// <param name="Capabilities">What the processor accepts from the product EQ.</param>
/// <param name="PointId">The microphone point the readings are taken at.</param>
/// <param name="BaseRevision">The revision the deltas are computed against.</param>
/// <param name="EnvelopeMap">The chain's gain stage map (T20), whose drivers state the Fs each way may not be driven
/// below; null when the user did not declare it, and then no floor is enforced because none is known.</param>
/// <param name="TargetDb">The target on the verification grid, in dB; null entries mean "no target here". Null when the
/// project has no target at all.</param>
public sealed record RefinementCandidateContext(
    DeviceProfile Profile,
    CarSetup Car,
    OperationalEnvelope? Envelope,
    TargetCurve? Target,
    ProductEqCapabilities Capabilities,
    string PointId,
    RefinementRevision BaseRevision,
    IReadOnlyList<double?>? TargetDb,
    GainStageMap? EnvelopeMap = null)
{
    /// <summary>The project snapshot the wizard's plant reader needs.</summary>
    public required ProjectSnapshot Project { get; init; }

    /// <summary>The round's captures.</summary>
    public required IReadOnlyList<CaptureDocument> Captures { get; init; }

    /// <summary>The round the plants are read from.</summary>
    public required string RoundId { get; init; }
}

/// <summary>
/// Builds and evaluates the four candidates of T23.2 over A: the preset unchanged, a retime only, a contained adjustment,
/// and a wider structural alternative. Each candidate is a real configuration built by the engines the design already
/// has — the junction solver for the retime, <see cref="ProductEqEngine"/> for the EQ — and each is compared with A by
/// <see cref="RefinementMetricsReader"/> on the verification's own predicted sums.
/// </summary>
public static class RefinementCandidateBuilder
{
    /// <summary>
    /// The most members the contained candidate may move (T23.2). Above it the candidate stops being "minimal": a delta
    /// that rewrites half the DSP configuration is the structural alternative, not a contained adjustment.
    /// </summary>
    public const int MinimalChangeLimit = 6;

    /// <summary>The PEQ slots the contained candidate may spend per channel.</summary>
    public const int MinimalSlotsPerChannel = 2;

    /// <summary>The fewest members a candidate must move for its delta to be worth calling a change.</summary>
    private const int MinimumStructuralChanges = 1;

    /// <summary>
    /// Evaluates A and the four candidates (T23.2).
    /// </summary>
    /// <param name="baseChannels">A's settings, as the applied version dials them.</param>
    /// <param name="plants">The round's plants, as <see cref="SumPredictor.Plants"/> read them.</param>
    /// <param name="context">The profile, the car, the envelope, the target and the readings' point.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static RefinementEvaluation Evaluate(
        IReadOnlyList<ChannelConfig> baseChannels,
        IReadOnlyList<ChannelPlant> plants,
        RefinementCandidateContext context)
    {
        ArgumentNullException.ThrowIfNull(baseChannels);
        ArgumentNullException.ThrowIfNull(plants);
        ArgumentNullException.ThrowIfNull(context);

        RefinementMetrics baseMetrics = RefinementMetricsReader.Read(
            context.Profile, plants, baseChannels, baseChannels, context.Car, context.PointId,
            changeCount: 0, context.TargetDb);

        var candidates = new List<RefinementCandidate>(4)
        {
            CandidateOf(
                RefinementDeltaKind.Unchanged,
                "delta-a",
                baseChannels,
                baseChannels,
                baseMetrics,
                plants,
                context,
                "Nenhuma mudança: o preset atual é reproduzido exatamente.")
        };

        IReadOnlyList<ChannelConfig>? retimed = Retime(baseChannels, plants, context);
        candidates.Add(CandidateOf(RefinementDeltaKind.Retime, "delta-retime", retimed, baseChannels, baseMetrics, plants, context,
            "Re-alinhamento de delay, polaridade e nível da junção do grave, sem alterar EQ nem crossovers."));

        // One reading serves both EQ candidates: the plants are the car's, not a candidate's.
        var ways = new Lazy<IReadOnlyList<WizardWay>>(() => ReadWays(baseChannels, context,
            ChannelRole.Subwoofer, ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter) ?? []);

        IReadOnlyList<ChannelConfig>? minimal = retimed is null ? null : AddEq(
            retimed, baseChannels, plants, context, slotsPerChannel: MinimalSlotsPerChannel,
            maxChannels: int.MaxValue, changeLimit: MinimalChangeLimit);
        PostEqReport? minimalCheck = null;
        if (minimal is not null)
        {
            (minimal, minimalCheck) = PostEqRealignment.Apply(
                retimed!, minimal, context.Car, context.Profile, () => ways.Value,
                channels => RefinementDelta.ChangesBetween(baseChannels, channels).Count <= MinimalChangeLimit);
        }

        candidates.Add(CandidateOf(RefinementDeltaKind.Minimal, "delta-minimal", minimal, baseChannels, baseMetrics, plants, context,
            "Ajuste contido: o re-alinhamento do grave com até " +
            MinimalSlotsPerChannel.ToString(CultureInfo.InvariantCulture) + " banda(s) de EQ por canal, respeitando o " +
            "limite de " + MinimalChangeLimit.ToString(CultureInfo.InvariantCulture) + " mudanças.") with { PostEq = minimalCheck });

        IReadOnlyList<ChannelConfig> aligned = retimed ?? baseChannels;
        IReadOnlyList<ChannelConfig>? structural = Structural(aligned, baseChannels, plants, context);
        PostEqReport? structuralCheck = null;
        if (structural is not null)
        {
            (structural, structuralCheck) = PostEqRealignment.Apply(
                aligned, structural, context.Car, context.Profile, () => ways.Value);
        }

        candidates.Add(CandidateOf(RefinementDeltaKind.Structural, "delta-structural", structural, baseChannels, baseMetrics,
            plants, context,
            "Alternativa estrutural: crossover do grave reposicionado na grade do perfil, EQ amplo e re-alinhamento, " +
            "dentro do envelope operacional.") with { PostEq = structuralCheck });

        return Decide(baseMetrics, candidates);
    }

    /// <summary>
    /// The retime candidate: the junction solver's best delay, polarity and level for the bass, with no EQ and no
    /// crossover moved. Null when the round does not carry the solos the search needs, or when the shift would put any
    /// channel off the device's grid.
    /// </summary>
    /// <remarks>
    /// <see cref="SubCandidate.FrontShiftTicks"/> and <see cref="SubCandidate.FrontGainDb"/> are a shift of the WHOLE
    /// front block — every <see cref="ChannelRole.Midbass"/>, <see cref="ChannelRole.Midrange"/> and
    /// <see cref="ChannelRole.Tweeter"/> — exactly as <c>WizardSheetBuilder.Build</c> reads them. Writing the shift as an
    /// absolute delay on the midbass alone collapses the left/right and midbass/tweeter differences the preset dialled,
    /// which is the configuration the round measured; every front channel therefore keeps its own offset and receives the
    /// same shift.
    /// </remarks>
    /// <param name="baseChannels">A's settings.</param>
    /// <param name="plants">The round's plants.</param>
    /// <param name="context">The context.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<ChannelConfig>? Retime(
        IReadOnlyList<ChannelConfig> baseChannels,
        IReadOnlyList<ChannelPlant> plants,
        RefinementCandidateContext context)
    {
        ArgumentNullException.ThrowIfNull(baseChannels);
        ArgumentNullException.ThrowIfNull(plants);
        ArgumentNullException.ThrowIfNull(context);

        if (SolveBass(baseChannels, context) is not { } solved || solved.Top.Count == 0)
        {
            return null;
        }

        SubCandidate best = solved.Top[0];
        if (!double.IsFinite(best.FrontShiftMs))
        {
            return null;
        }

        DeviceProfile profile = context.Profile;
        int frontTicks = best.FrontShiftTicks;

        // The subwoofer's own gain must be dialable before anything is written: a candidate whose level the device cannot
        // take describes a sheet nobody can type.
        if (!profile.Grid.CheckGainDb(best.SubGainDb, "subwoofer").IsAccepted)
        {
            return null;
        }

        double subGain = profile.Grid.QuantizeGainDb(best.SubGainDb);

        var result = new List<ChannelConfig>(baseChannels.Count);
        foreach (ChannelConfig channel in baseChannels)
        {
            ChannelRole? role = RoleOf(context.Car, channel.ChannelId);
            if (role == ChannelRole.Subwoofer)
            {
                // The solver's semantics: the sub sits at 0 ms and takes the polarity, level and realized phase controls
                // (rotation and all-pass) it found.
                result.Add(channel with
                {
                    DelayMs = 0.0,
                    Invert = best.SubInvert,
                    GainDb = subGain,
                    RotationDegrees = best.RotationDegrees,
                    AllPass = best.AllPass
                });
                continue;
            }

            if (role is not (ChannelRole.Midbass or ChannelRole.Midrange or ChannelRole.Tweeter))
            {
                result.Add(channel);
                continue;
            }

            // Every front channel moves by the same shift, keeping its own offset: the left/right difference and the
            // midbass/tweeter difference the preset dialled survive the retime.
            int ticks = profile.Grid.ToDelayTicks(channel.DelayMs) + frontTicks;
            double gain = channel.GainDb + best.FrontGainDb;
            if (!profile.Grid.CheckDelayTicks(ticks, channel.ChannelId).IsAccepted ||
                !profile.Grid.CheckGainDb(gain, channel.ChannelId).IsAccepted)
            {
                // One channel the device cannot dial makes the whole sheet undialable; refusing the candidate is honest,
                // and the structural alternative (or A) remains available.
                return null;
            }

            result.Add(channel with
            {
                DelayMs = profile.Grid.DelayMs(ticks),
                GainDb = profile.Grid.QuantizeGainDb(gain)
            });
        }

        return Array.AsReadOnly(result.ToArray());
    }

    /// <summary>
    /// The contained candidate: <paramref name="channels"/> plus at most <paramref name="slotsPerChannel"/> EQ bands per
    /// channel, stopping before the delta would exceed <paramref name="changeLimit"/> changes.
    /// </summary>
    private static IReadOnlyList<ChannelConfig>? AddEq(
        IReadOnlyList<ChannelConfig> channels,
        IReadOnlyList<ChannelConfig> baseChannels,
        IReadOnlyList<ChannelPlant> plants,
        RefinementCandidateContext context,
        int slotsPerChannel,
        int maxChannels,
        int changeLimit)
    {
        var current = new List<ChannelConfig>(channels);
        int applied = 0;
        foreach (ChannelConfig channel in channels.OrderBy(config => config.ChannelId, StringComparer.Ordinal))
        {
            if (applied >= maxChannels)
            {
                break;
            }

            if (RefinementDelta.ChangesBetween(baseChannels, current.ToArray()).Count >= changeLimit)
            {
                break;
            }

            ProductEqProposal? proposal = Propose(channel, plants, context, slotsPerChannel);
            if (proposal is null || !proposal.Changed)
            {
                continue;
            }

            int index = current.FindIndex(config =>
                string.Equals(config.ChannelId, channel.ChannelId, StringComparison.Ordinal));
            var trial = new List<ChannelConfig>(current) { [index] = current[index] with { PeqBank = proposal.Bank } };
            if (RefinementDelta.ChangesBetween(baseChannels, trial.ToArray()).Count > changeLimit)
            {
                continue;
            }

            current = trial;
            applied++;
        }

        return applied == 0 ? null : Array.AsReadOnly(current.ToArray());
    }

    /// <summary>
    /// The structural candidate: the retime, a crossover moved to the acoustic crossing the solver measured — quantized on
    /// the profile's grid and refused when the profile cannot dial it — and a full-budget EQ fit against the predicted
    /// channel responses under that chain.
    /// </summary>
    private static IReadOnlyList<ChannelConfig>? Structural(
        IReadOnlyList<ChannelConfig> retimed,
        IReadOnlyList<ChannelConfig> baseChannels,
        IReadOnlyList<ChannelPlant> plants,
        RefinementCandidateContext context)
    {
        IReadOnlyList<ChannelConfig> withCrossovers = MoveCrossovers(retimed, baseChannels, context);

        IReadOnlyList<ChannelConfig>? withEq = AddEq(
            withCrossovers, baseChannels, plants, context,
            slotsPerChannel: context.Capabilities.SlotCount,
            maxChannels: int.MaxValue,
            changeLimit: int.MaxValue);

        IReadOnlyList<ChannelConfig> result = withEq ?? withCrossovers;
        return RefinementDelta.ChangesBetween(baseChannels, result).Count < MinimumStructuralChanges
            ? null
            : result;
    }

    // Moves the bass crossover to the acoustic crossing the solver measured. The change is only proposed when the profile
    // can dial the corner AND the mechanical protection of T20 allows it: a high-pass below a driver's Fs floor would drive
    // the cone past its excursion limit, so the channel keeps its original high-pass instead.
    private static IReadOnlyList<ChannelConfig> MoveCrossovers(
        IReadOnlyList<ChannelConfig> channels,
        IReadOnlyList<ChannelConfig> baseChannels,
        RefinementCandidateContext context)
    {
        if (SolveBass(channels, context) is not { } solved || solved.Top.Count == 0)
        {
            return channels;
        }

        double crossing = solved.Top[0].CrossingHz;
        if (!double.IsFinite(crossing) || !(crossing > 0.0))
        {
            return channels;
        }

        JunctionClass? junction = JunctionClass.ForCrossover(crossing);
        if (junction is null || !ReferenceEquals(junction, JunctionClass.Bass))
        {
            // The structural alternative changes the BASS crossover: a crossing the bass window does not hold is not this
            // candidate's business, and moving another junction's edges would re-time the whole front.
            return channels;
        }

        double corner = context.Profile.Grid.QuantizeFrequencyHz(crossing);
        var result = new List<ChannelConfig>(channels.Count);
        foreach (ChannelConfig channel in channels)
        {
            ChannelRole? role = RoleOf(context.Car, channel.ChannelId);
            if (role == ChannelRole.Subwoofer && channel.LowPass is { } lowPass)
            {
                FilterSetting candidate = lowPass with { FrequencyHz = corner };
                result.Add(context.Profile.Grid.CheckFilter(candidate).IsAccepted
                    ? channel with { LowPass = candidate }
                    : channel);
            }
            else if (role == ChannelRole.Midbass)
            {
                result.Add(MovedHighPass(channel, corner, context));
            }
            else
            {
                result.Add(channel);
            }
        }

        return Array.AsReadOnly(result.ToArray());
    }

    /// <summary>
    /// The channel with its high-pass moved to <paramref name="cornerHz"/>, or the channel unchanged when the move is not
    /// allowed: the profile must accept the filter AND the T20 mechanical protection must allow the new corner. A channel
    /// with no high-pass, or one whose driver states no Fs, keeps its own filter when the grid accepts the move.
    /// </summary>
    /// <param name="channel">The channel whose high-pass would move.</param>
    /// <param name="cornerHz">The corner the candidate would dial, in Hz.</param>
    /// <param name="context">The context, whose profile and gain stage map decide.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ChannelConfig MovedHighPass(
        ChannelConfig channel, double cornerHz, RefinementCandidateContext context)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(context);

        if (channel.HighPass is not { } highPass)
        {
            return channel;
        }

        FilterSetting candidate = highPass with { FrequencyHz = cornerHz };
        GridResult<FilterSetting> checkedFilter = context.Profile.Grid.CheckFilter(candidate);
        if (!checkedFilter.IsAccepted)
        {
            return channel;
        }

        // Revalidate mechanical protection on the post-quantization filter using both CarSetup and GainStageMap.
        FilterSetting quantized = checkedFilter.Value;
        return HighPassAllowed(quantized, channel.ChannelId, context.Car, context.EnvelopeMap)
            ? channel with { HighPass = quantized }
            : channel;
    }

    /// <summary>
    /// The T20 mechanical protection, as the structural candidate applies it: a high-pass below the floor the driver's Fs
    /// allows at its own slope would unload the cone, so the corner is refused. A channel whose driver states no Fs — or a
    /// project with no gain stage map — has no floor to enforce, which is what <see cref="DriverProtection"/> already says.
    /// </summary>
    /// <param name="candidate">The high-pass the candidate would dial.</param>
    /// <param name="channelId">The channel it belongs to.</param>
    /// <param name="map">The chain's gain stage map; null when the user did not declare it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="candidate"/> is null.</exception>
    public static bool HighPassAllowed(FilterSetting candidate, string channelId, GainStageMap? map) =>
        HighPassAllowed(candidate, channelId, car: null, map);

    /// <summary>
    /// Mechanical protection check combining both <see cref="CarSetup"/> and <see cref="GainStageMap"/> via
    /// <see cref="DriverProtection.ResolveFs(string, CarSetup?, GainStageMap?)"/>, respecting subwoofer policy.
    /// </summary>
    public static bool HighPassAllowed(FilterSetting candidate, string channelId, CarSetup? car, GainStageMap? map)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        ChannelRole? role = car is null ? null : RoleOf(car, channelId);
        ResolvedDriverFs resolved = DriverProtection.ResolveFs(channelId, car, map);
        return DriverProtection.IsSafeHighPass(candidate, resolved.EffectiveFsHz, role);
    }

    // The product EQ's proposal for one channel, fitted against the channel's PREDICTED magnitude under its own chain — so
    // a candidate that changed the crossover is equalized against the response that crossover actually produces.
    private static ProductEqProposal? Propose(
        ChannelConfig channel,
        IReadOnlyList<ChannelPlant> plants,
        RefinementCandidateContext context,
        int slotsPerChannel)
    {
        ChannelPlant? plant = plants.FirstOrDefault(candidate =>
            string.Equals(candidate.ChannelId, channel.ChannelId, StringComparison.Ordinal) &&
            string.Equals(candidate.PointId, context.PointId, StringComparison.Ordinal));
        if (plant is null)
        {
            return null;
        }

        ChannelRole? role = RoleOf(context.Car, channel.ChannelId);
        ChannelChain chain = SumPredictor.ChainOf(channel, context.Profile, role);
        PointSpectrum predicted = ChainSimulator.Simulate(
            plant.Spectrum, chain, context.Profile.Grid.ProcessorSampleRateHz,
            ChainSimulator.VerifiedLawFor(context.Profile), ChainSimulator.BesselCornerScaleOf(context.Profile));

        var magnitude = new SignalPoint[predicted.Count];
        for (int i = 0; i < predicted.Count; i++)
        {
            magnitude[i] = new SignalPoint(
                predicted.FrequenciesHz[i],
                predicted.Values[i] is { } value && value.Magnitude > 0.0
                    ? 20.0 * Math.Log10(value.Magnitude)
                    : double.NaN);
        }

        var source = ProductEqSource.FromReferencedSolo(
            channel.ChannelId, Array.AsReadOnly(magnitude), context.Profile.Grid.ProcessorSampleRateHz);

        try
        {
            return ProductEqEngine.Propose(new ProductEqRequest(
                source,
                context.Target,
                channel.PeqBank ?? DeclaredPeqBank.Unknown,
                context.Capabilities,
                context.Envelope,
                new ProductEqOptions(
                    BoostPolicy: ProductEqBoostPolicy.CutsOnly,
                    ResonanceSlots: slotsPerChannel)));
        }
        catch (ArgumentException)
        {
            // A channel the fit cannot read has no EQ candidate; the other channels still do, and the flow never invents a
            // bank for a response it could not measure.
            return null;
        }
    }

    // The bass junction's own search, built from the round's captures through the wizard's plant reader so the solver reads
    // the same spectra the wizard does.
    // The round's plants with `channels` as the dialled version; null when the captures cannot be read.
    private static IReadOnlyList<WizardWay>? ReadWays(
        IReadOnlyList<ChannelConfig> channels, RefinementCandidateContext context, params ChannelRole[] roles)
    {
        string candidateVersionId = "__refinement_candidate__";
        while (context.Project.ConfigVersion(candidateVersionId) is not null)
        {
            candidateVersionId += "_";
        }

        var versions = new List<ConfigVersion>(context.Project.ConfigVersions.Count + 1);
        versions.AddRange(context.Project.ConfigVersions);
        versions.Add(new ConfigVersion(
            candidateVersionId, versions.Count, ConfigKind.Manual, DateTimeOffset.UnixEpoch, null, null, channels));

        ProjectSnapshot project = context.Project with { ConfigVersions = Array.AsReadOnly(versions.ToArray()) };
        try
        {
            return WizardPlantReader.Read(
                project, context.Captures, context.RoundId, candidateVersionId, context.Profile, roles);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            return null;
        }
    }

    private static SubSolveResult? SolveBass(
        IReadOnlyList<ChannelConfig> channels,
        RefinementCandidateContext context)
    {
        if (ReadWays(channels, context, ChannelRole.Subwoofer, ChannelRole.Midbass) is not { } ways)
        {
            return null;
        }

        WizardWay? sub = ways.FirstOrDefault(way => way.Role == ChannelRole.Subwoofer);
        WizardWay? left = ways.FirstOrDefault(way => way.Role == ChannelRole.Midbass && way.Side == ChannelSide.Left);
        WizardWay? right = ways.FirstOrDefault(way => way.Role == ChannelRole.Midbass && way.Side == ChannelSide.Right);
        if (sub is null || left is null || right is null)
        {
            return null;
        }

        JunctionSide leftSide = BassSideOf(sub, left, context.Profile);
        JunctionSide rightSide = BassSideOf(sub, right, context.Profile);
        if (leftSide.Points.Count == 0 && rightSide.Points.Count == 0)
        {
            return null;
        }

        ChannelConfig? subConfig = channels.FirstOrDefault(config =>
            string.Equals(config.ChannelId, sub.ChannelId, StringComparison.Ordinal));
        ChannelConfig? leftConfig = channels.FirstOrDefault(config =>
            string.Equals(config.ChannelId, left.ChannelId, StringComparison.Ordinal));
        double frontDelay = channels
            .Where(config => RoleOf(context.Car, config.ChannelId) is
                ChannelRole.Midbass or ChannelRole.Midrange or ChannelRole.Tweeter)
            .Select(config => config.DelayMs)
            .DefaultIfEmpty(0.0)
            .Max();

        try
        {
            return SubIntegrationSolver.Solve(new SubSolveRequest(
                Left: leftSide,
                Right: rightSide,
                Filters: new SubFilters(
                    subConfig?.HighPass, subConfig?.LowPass,
                    leftConfig?.HighPass, leftConfig?.LowPass,
                    context.Profile.Grid.Gain.MaxDb),
                Profile: context.Profile,
                Front: new FrontBlock(frontDelay),
                JunctionClass: JunctionClass.Bass,
                TargetDb: context.TargetDb,
                TopN: 3));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static JunctionSide BassSideOf(WizardWay subWay, WizardWay midbass, DeviceProfile profile)
    {
        var points = new List<JunctionPoint>(midbass.Measurements.Count);
        foreach ((string pointId, PointSpectrum midPlant) in
                 midbass.Spectra(JunctionClass.Bass).OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!subWay.Measurements.TryGetValue(pointId, out WizardMeasurement? subMeasurement))
            {
                continue;
            }

            points.Add(new JunctionPoint(
                pointId,
                new WayPlant(pointId, subMeasurement.ArrivalMs,
                    WizardChains.Simulate(subMeasurement.Spectra[JunctionClass.Bass],
                        new ChannelChain(PeqBank: subWay.Config?.PeqBank), profile)),
                new WayPlant(pointId, midbass.ArrivalAt(pointId),
                    WizardChains.Simulate(midPlant, WizardChains.FixedFrontStages(midbass), profile))));
        }

        return new JunctionSide(
            Array.AsReadOnly(points.ToArray()),
            SideDelayMs: midbass.DelayMs,
            Filters: midbass.Config is { } config ? new MidbassFilters(config.HighPass, config.LowPass) : null);
    }

    private static RefinementCandidate CandidateOf(
        RefinementDeltaKind kind,
        string deltaId,
        IReadOnlyList<ChannelConfig>? channels,
        IReadOnlyList<ChannelConfig> baseChannels,
        RefinementMetrics baseMetrics,
        IReadOnlyList<ChannelPlant> plants,
        RefinementCandidateContext context,
        string summary)
    {
        if (channels is null)
        {
            RefinementDelta empty = RefinementDelta.Unchanged(context.BaseRevision, baseChannels, deltaId);
            return new RefinementCandidate(
                kind, empty, baseMetrics, RefinementMetricsReader.Compare(baseMetrics, baseMetrics),
                Recommended: false,
                Preserved: true,
                "O candidato não pôde ser construído a partir das medições desta rodada, então A foi mantido.");
        }

        RefinementDelta delta = RefinementDelta.Create(
            deltaId, kind, context.BaseRevision, baseChannels, channels, summary);
        RefinementMetrics metrics = RefinementMetricsReader.Read(
            context.Profile, plants, baseChannels, delta.Channels, context.Car, context.PointId,
            delta.ChangeCount, context.TargetDb);
        RefinementComparison comparison = RefinementMetricsReader.Compare(baseMetrics, metrics);

        return new RefinementCandidate(
            kind, delta, metrics, comparison, Recommended: false, Preserved: false, Reason: string.Empty);
    }

    // The decision of T23.2: the candidate with the largest gain wins; a gain inside the repeatability preserves A, with
    // the justification in Portuguese. A tie in gain prefers fewer changes, then the design's own order.
    /// <summary>
    /// Decides which candidate to recommend (T23.2), from A's readings and the candidates. A gain inside
    /// <see cref="RefinementRepeatability.GainDb"/> preserves A: the same measurement twice is the same configuration, and
    /// moving the DSP for a difference the microphone cannot resolve would only add variation. Exposed so the decision can
    /// be exercised without a full evaluation.
    /// </summary>
    /// <param name="baseMetrics">A's readings.</param>
    /// <param name="candidates">The candidates, A included.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The candidates do not include A.</exception>
    public static RefinementEvaluation Decide(
        RefinementMetrics baseMetrics, IReadOnlyList<RefinementCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(baseMetrics);
        ArgumentNullException.ThrowIfNull(candidates);

        if (candidates.Count == 0 ||
            !candidates.Any(candidate => candidate.Kind == RefinementDeltaKind.Unchanged))
        {
            throw new ArgumentException(
                "A decisão precisa incluir o preset atual (A) entre os candidatos.", nameof(candidates));
        }

        RefinementCandidate? best = null;
        foreach (RefinementCandidate candidate in candidates)
        {
            if (candidate.Kind == RefinementDeltaKind.Unchanged || candidate.Delta.IsEmpty)
            {
                continue;
            }

            if (candidate.Comparison.GainDb is not { } gain || RefinementRepeatability.Ties(gain))
            {
                continue;
            }

            if (best is null ||
                candidate.Comparison.GainDb > best.Comparison.GainDb ||
                (candidate.Comparison.GainDb == best.Comparison.GainDb &&
                 candidate.Metrics.ChangeCount < best.Metrics.ChangeCount))
            {
                best = candidate;
            }
        }

        if (best is null)
        {
            var preserved = new List<RefinementCandidate>(candidates.Count);
            foreach (RefinementCandidate candidate in candidates)
            {
                bool isUnchanged = candidate.Kind == RefinementDeltaKind.Unchanged;
                preserved.Add(candidate with
                {
                    Recommended = isUnchanged,
                    Preserved = !isUnchanged,
                    Reason = isUnchanged
                        ? "A configuração atual (A) é mantida: nenhum candidato superou a repetibilidade."
                        : candidate.Comparison.GainDb is { } gain && gain < -RefinementRepeatability.GainDb
                            ? "Mantido A: este candidato piora o resultado em " +
                              PtBr.Number(-gain, 1) + " dB."
                            : "Mantido A: o ganho deste candidato não supera a repetibilidade de " +
                              PtBr.Number(RefinementRepeatability.GainDb, 1) + " dB."
                });
            }

            return new RefinementEvaluation(
                baseMetrics,
                Array.AsReadOnly(preserved.ToArray()),
                preserved.First(candidate => candidate.Recommended),
                PreservedBase: true,
                Justification: string.Create(
                    CultureInfo.InvariantCulture,
                    $"Empate dentro da repetibilidade: nenhum candidato reduz o erro audível em mais de {PtBr.Number(RefinementRepeatability.GainDb, 1)} dB, então o preset atual (A) foi preservado. Mudar a configuração por uma diferença que a medição não resolve só acrescentaria variação."));
        }

        var decided = new List<RefinementCandidate>(candidates.Count);
        foreach (RefinementCandidate candidate in candidates)
        {
            if (candidate.Kind == RefinementDeltaKind.Unchanged)
            {
                decided.Add(candidate with
                {
                    Recommended = false,
                    Preserved = false,
                    Reason = "A configuração atual, como referência: os candidatos são medidos contra ela."
                });
                continue;
            }

            bool recommended = ReferenceEquals(candidate, best);
            decided.Add(candidate with
            {
                Recommended = recommended,
                Preserved = false,
                Reason = recommended
                    ? string.Create(
                        CultureInfo.InvariantCulture,
                        $"Recomendado: reduz o erro audível em {PtBr.Number(candidate.Comparison.GainDb!.Value, 2)} dB " +
                        $"com {candidate.Metrics.ChangeCount} mudança(s).")
                    : candidate.Comparison.GainDb is { } gain
                        ? string.Create(
                            CultureInfo.InvariantCulture,
                            $"Não recomendado: ganho de {PtBr.Number(gain, 2)} dB, abaixo do melhor candidato.")
                        : "Não recomendado: as leituras deste candidato não puderam ser comparadas com A."
            });
        }

        return new RefinementEvaluation(
            baseMetrics,
            Array.AsReadOnly(decided.ToArray()),
            decided.First(candidate => candidate.Recommended),
            PreservedBase: false,
            Justification: string.Create(
                CultureInfo.InvariantCulture,
                $"O candidato {Label(best.Kind)} reduz o erro audível em {PtBr.Number(best.Comparison.GainDb!.Value, 2)} dB " +
                $"com {best.Metrics.ChangeCount} mudança(s), acima da repetibilidade de " +
                $"{PtBr.Number(RefinementRepeatability.GainDb, 1)} dB."));
    }

    private static string Label(RefinementDeltaKind kind) => kind switch
    {
        RefinementDeltaKind.Unchanged => "A (inalterado)",
        RefinementDeltaKind.Retime => "A apenas retimado",
        RefinementDeltaKind.Minimal => "ajuste mínimo",
        _ => "alternativa estrutural"
    };

    private static ChannelRole? RoleOf(CarSetup car, string channelId) =>
        car.Channels.FirstOrDefault(channel =>
            string.Equals(channel.ChannelId, channelId, StringComparison.Ordinal))?.Role;
}
