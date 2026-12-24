using System.Numerics;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The verification (Req. 23.1–23.3): compares each measured sum — the four guided ones and any channel or group by id — with
/// what the applied configuration predicts, reads the error of every junction band the sum crosses, approves at 1 dB, and
/// suggests the causes of a difference ordered by how much each explains.
/// </summary>
/// <remarks>
/// The prediction and the measurement are read by the SAME reader on the SAME grid (<see cref="TransferReader"/>), so the
/// difference the report shows is the DSP's and the room's, never a difference between two ways of reading. Nothing here
/// touches a display curve or a junction's own short window: those are the engine's decisions, and the verification is
/// checking the engine's output against a microphone, not re-deciding either (Req. 5.10).
/// </remarks>
public static class VerificationService
{
    /// <summary>The bands each predefined sum is compared in: the junctions its channels actually cross.</summary>
    private static readonly IReadOnlyDictionary<SumKind, IReadOnlyList<JunctionClass>> SumBands =
        new Dictionary<SumKind, IReadOnlyList<JunctionClass>>
        {
            [SumKind.SubMidbassLeft] = [JunctionClass.Bass],
            [SumKind.SubMidbassRight] = [JunctionClass.Bass],
            [SumKind.FrontLeftRight] = [JunctionClass.MidbassMid, JunctionClass.MidTweeter],
            [SumKind.System] = [JunctionClass.Bass, JunctionClass.MidbassMid, JunctionClass.MidTweeter]
        };

    /// <summary>
    /// Verifies the applied configuration against the round's sums.
    /// </summary>
    /// <param name="inputs">The round, the applied version, the profile and the captures.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inputs"/> is null.</exception>
    public static VerificationReport Verify(VerificationInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        var plantIssues = new List<CaptureIssue>();
        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(inputs, plantIssues);
        IReadOnlyList<CaptureDocument> requestedCaptures = SumCaptures(inputs);

        var sums = new List<SumComparison>();
        var sumRefusals = new List<VerificationRefusal>();
        var causeTargets = new List<CauseTarget>();
        foreach (CaptureDocument capture in requestedCaptures)
        {
            SumComparison? comparison = Compare(inputs, plants, plantIssues, capture, causeTargets, sumRefusals);
            if (comparison is not null)
            {
                sums.Add(comparison);
            }
        }

        foreach (string id in (inputs.TargetSumIds ?? []).Distinct(StringComparer.Ordinal))
        {
            if (!requestedCaptures.Any(capture => string.Equals(capture.Id, id, StringComparison.Ordinal)))
            {
                sumRefusals.Add(new VerificationRefusal(
                    id, Key: null, PointId: null, VerificationFailureReason.UnknownMeasurement, "UNKNOWN_MEASUREMENT",
                    $"A rodada não tem a soma de verificação '{id}'."));
            }
        }

        var ordered = Array.AsReadOnly(sums.OrderBy(sum => sum.Key, StringComparer.Ordinal).ToArray());
        var orderedRefusals = Array.AsReadOnly(sumRefusals
            .OrderBy(refusal => refusal.MeasurementId, StringComparer.Ordinal)
            .ThenBy(refusal => refusal.Key, StringComparer.Ordinal)
            .ToArray());

        bool passed = requestedCaptures.Count > 0 &&
            orderedRefusals.Count == 0 &&
            ordered.Count == requestedCaptures.Count &&
            ordered.All(sum => sum.MagnitudePassed);

        IReadOnlyList<CauseHypothesis> causes = passed || causeTargets.Count == 0
            ? Array.Empty<CauseHypothesis>()
            : CauseSearch.Search(inputs, plants, causeTargets);

        return new VerificationReport(
            passed,
            inputs.Context,
            ordered,
            causes,
            VariantLeveler.Level(inputs, plants),
            orderedRefusals);
    }

    /// <summary>
    /// The verification sums the user asked for: the ones named in <see cref="VerificationInputs.TargetSumIds"/>, or every
    /// verification sum of the round when none was named. Only the round's own captures are read. A sum measured again at the
    /// same point replaces the earlier one, unless the user named the earlier one by id.
    /// </summary>
    /// <param name="inputs">The round and the captures.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inputs"/> is null.</exception>
    public static IReadOnlyList<CaptureDocument> SumCaptures(VerificationInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        HashSet<string>? requested = inputs.TargetSumIds is { Count: > 0 } ids
            ? new HashSet<string>(ids, StringComparer.Ordinal)
            : null;

        IEnumerable<CaptureDocument> sums = inputs.Captures
            .Where(capture => string.Equals(capture.RoundId, inputs.Context.RoundId, StringComparison.Ordinal))
            .Where(capture => requested?.Contains(capture.Id) ?? capture.Kind == CaptureKind.VerificationSum);
        if (requested is null)
        {
            sums = sums
                .GroupBy(capture => SumIdentity(capture, inputs))
                .Select(group => group
                    .OrderBy(capture => capture.CreatedUtc)
                    .ThenBy(capture => capture.Id, StringComparer.Ordinal)
                    .Last());
        }

        return Array.AsReadOnly(sums.OrderBy(capture => capture.Id, StringComparer.Ordinal).ToArray());
    }

    /// <summary>What a sum measured and where; a sum that names neither clearly is only ever itself.</summary>
    private static (string Target, string PointId) SumIdentity(CaptureDocument capture, VerificationInputs inputs) =>
        SumTarget.TryResolve(capture.Sum, capture.GroupId, capture.MemberChannelIds, inputs.Project.Car, out SumTarget target) &&
        TryPoint(capture, out string pointId)
            ? (target.Key, pointId)
            : (string.Empty, capture.Id);

    private static bool TryPoint(CaptureDocument capture, out string pointId) =>
        WizardPoints.TryCanonical(capture.PointId, capture.ChannelId, out pointId) ||
        WizardPoints.TryCanonical(capture.PointId, out pointId);

    /// <summary>The junction bands a sum is compared in, by its kind; resolved from its members for a sum named by id.</summary>
    /// <param name="sum">The sum's kind; null for a channel or group.</param>
    /// <param name="members">The channels that played, for a sum named by id.</param>
    /// <param name="inputs">The car, for the roles the bands follow.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<JunctionClass> BandsOf(
        SumKind? sum, IReadOnlyList<string> members, VerificationInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(inputs);

        if (sum is { } kind && SumBands.TryGetValue(kind, out IReadOnlyList<JunctionClass>? bands))
        {
            return bands;
        }

        // A sum named by id is read where its own channels cross: the bass when a subwoofer plays with a midbass, the upper
        // two when the front block plays.
        bool hasSub = members.Any(id => inputs.RoleOf(id) == ChannelRole.Subwoofer);
        bool hasMidbass = members.Any(id => inputs.RoleOf(id) == ChannelRole.Midbass);
        bool hasMidrange = members.Any(id => inputs.RoleOf(id) == ChannelRole.Midrange);
        bool hasTweeter = members.Any(id => inputs.RoleOf(id) == ChannelRole.Tweeter);

        var resolved = new List<JunctionClass>(3);
        if (hasSub && hasMidbass)
        {
            resolved.Add(JunctionClass.Bass);
        }

        if (hasMidbass && hasMidrange)
        {
            resolved.Add(JunctionClass.MidbassMid);
        }

        if (hasMidrange && hasTweeter)
        {
            resolved.Add(JunctionClass.MidTweeter);
        }

        return resolved.Count > 0 ? Array.AsReadOnly(resolved.ToArray()) : JunctionClass.All;
    }

    /// <summary>
    /// Compares one measured sum with its prediction at the same point and records what a cause search needs to score a later
    /// change against it. Records an explicit <see cref="VerificationRefusal"/> whenever the sum cannot be resolved or predicted.
    /// </summary>
    private static SumComparison? Compare(
        VerificationInputs inputs,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CaptureIssue> plantIssues,
        CaptureDocument capture,
        ICollection<CauseTarget> causeTargets,
        ICollection<VerificationRefusal> refusals)
    {
        if (!SumTarget.TryResolve(capture.Sum, capture.GroupId, capture.MemberChannelIds, inputs.Project.Car, out SumTarget target))
        {
            refusals.Add(new VerificationRefusal(
                capture.Id,
                Key: null,
                PointId: capture.PointId,
                VerificationFailureReason.UnresolvedTarget,
                "UNRESOLVED_TARGET",
                $"A soma de verificação '{capture.Id}' não tem alvo ou canais membros válidos para comparação."));
            return null;
        }

        if (!TryPoint(capture, out string pointId))
        {
            refusals.Add(new VerificationRefusal(
                capture.Id,
                target.Key,
                capture.PointId,
                VerificationFailureReason.InvalidPoint,
                "INVALID_POINT",
                $"A soma de verificação '{capture.Id}' não informa um ponto de microfone canônico válido."));
            return null;
        }

        var chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal);
        var missingApplied = new List<string>();
        foreach (string channelId in target.MemberChannelIds)
        {
            if (inputs.AppliedConfig(channelId) is { } applied)
            {
                chains[channelId] = SumPredictor.ChainOf(applied, inputs.Profile, inputs.RoleOf(channelId));
            }
            else
            {
                missingApplied.Add(channelId);
            }
        }

        if (missingApplied.Count > 0)
        {
            refusals.Add(new VerificationRefusal(
                capture.Id,
                target.Key,
                pointId,
                VerificationFailureReason.MissingAppliedConfig,
                "MISSING_APPLIED_CONFIG",
                $"A configuração aplicada não contém todos os canais membros da soma '{target.Key}': " +
                $"{string.Join(", ", missingApplied)}.",
                Array.AsReadOnly(missingApplied.ToArray())));
            return null;
        }

        // An unknown EQ bank or filter set simulates as if it were flat, so the sum would be judged against a chain nobody
        // declared the DSP to be running.
        string[] undeclared = target.MemberChannelIds
            .Where(id => !SumPredictor.IsChainDeclared(inputs.AppliedConfig(id)!))
            .ToArray();
        if (undeclared.Length > 0)
        {
            refusals.Add(new VerificationRefusal(
                capture.Id,
                target.Key,
                pointId,
                VerificationFailureReason.IndeterminateChain,
                "APPLIED_CHAIN_UNKNOWN",
                $"A configuração aplicada não declara os filtros ou a equalização de {string.Join(", ", undeclared)}: " +
                $"a soma '{target.Key}' não pode ser prevista. Declare-os, mesmo que não haja nenhum."));
            return null;
        }

        if (ChainSimulator.VerifiedLawFor(inputs.Profile) is null &&
            target.MemberChannelIds.Any(id => ChainSimulator.DialsRotation(chains[id])))
        {
            refusals.Add(new VerificationRefusal(
                capture.Id,
                target.Key,
                pointId,
                VerificationFailureReason.MismatchedRotationLaw,
                "UNVERIFIED_ROTATION_LAW",
                $"A soma '{target.Key}' aplica rotação de fase sem lei de rotação verificada para este perfil."));
            return null;
        }

        var missingPlants = new List<string>();
        foreach (string channelId in target.MemberChannelIds)
        {
            bool hasPlant = plants.Any(candidate =>
                string.Equals(candidate.ChannelId, channelId, StringComparison.Ordinal) &&
                string.Equals(candidate.PointId, pointId, StringComparison.Ordinal));
            if (!hasPlant)
            {
                missingPlants.Add(channelId);
            }
        }

        if (missingPlants.Count > 0)
        {
            (VerificationFailureReason reason, string code, string message) =
                ClassifyMissingPlant(plantIssues, target.Key, pointId, missingPlants);
            refusals.Add(new VerificationRefusal(
                capture.Id,
                target.Key,
                pointId,
                reason,
                code,
                message,
                Array.AsReadOnly(missingPlants.ToArray())));
            return null;
        }

        PredictedSum? predicted = SumPredictor.Sum(inputs.Profile, plants, chains, target.MemberChannelIds, pointId);
        if (predicted is null)
        {
            refusals.Add(new VerificationRefusal(
                capture.Id,
                target.Key,
                pointId,
                VerificationFailureReason.MissingPlant,
                "PREDICTION_UNAVAILABLE",
                $"A soma prevista para '{target.Key}' no ponto '{pointId}' não pôde ser construída."));
            return null;
        }

        if (WizardPlantReader.CaptureRefusal(capture) is { } unusable)
        {
            refusals.Add(new VerificationRefusal(
                capture.Id, target.Key, pointId, ReasonOf(unusable.Code), unusable.Code,
                $"A soma de verificação '{capture.Id}' não pode ser usada: {unusable.Message}"));
            return null;
        }

        if (SumPredictor.ReadImpulse(capture) is not { } impulse)
        {
            refusals.Add(new VerificationRefusal(
                capture.Id,
                target.Key,
                pointId,
                VerificationFailureReason.InvalidImpulse,
                "INVALID_IMPULSE",
                $"O impulso da soma de verificação '{capture.Id}' é ilegível, vazio, sem sinal, tem amostras não finitas ou taxa de amostragem inválida."));
            return null;
        }

        PointSpectrum measured = TransferReader.Read(impulse, capture.SampleRateHz, predicted.Spectrum.FrequenciesHz);

        var bands = new List<SumBand>();
        var failing = new List<JunctionClass>();
        IReadOnlyList<JunctionClass> crossing = BandsOf(capture.Sum, target.MemberChannelIds, inputs);
        double worst = double.NegativeInfinity;
        Func<double, bool>[] memberEvidence = target.MemberChannelIds
            .Select(id => EvidenceOf(plants, chains[id], id, pointId, inputs.Profile)).ToArray();
        (double sumLowHz, double sumHighHz) = ChannelPlant.DeclaredRange(capture);
        var uncoveredChannels = new SortedSet<string>(StringComparer.Ordinal);
        var uncoveredBands = new List<string>();
        bool sumUncovered = false;
        bool[] sumEmpty = TransferReader.EmptyBins(impulse, capture.SampleRateHz, measured.FrequenciesHz);
        foreach (JunctionClass junction in crossing)
        {
            (double low, double high) = VerificationTolerances.BandOf(junction);

            // Every bin of the band needs evidence from the measured sum and from each way that still plays there. A band
            // with a gap has no error to report: whatever the remaining bins say, it was not verified.
            bool covered = true;
            int filled = 0;
            for (int i = 0; i < measured.Count; i++)
            {
                double hz = measured.FrequenciesHz[i];
                if (hz < low || hz > high)
                {
                    continue;
                }

                if (measured.Values[i] is null || hz < sumLowHz || hz > sumHighHz)
                {
                    covered = false;
                    sumUncovered = true;
                }

                filled += sumEmpty[i] ? 0 : 1;
                for (int member = 0; member < memberEvidence.Length; member++)
                {
                    if (!memberEvidence[member](hz))
                    {
                        covered = false;
                        uncoveredChannels.Add(target.MemberChannelIds[member]);
                    }
                }
            }

            if (!covered)
            {
                uncoveredBands.Add($"{PtBr.Number(low, 0)}–{PtBr.Number(high, 0)} Hz");
                bands.Add(new SumBand(junction.Name, null, null, null, null, 0));
                continue;
            }

            ErrorReading reading = VerificationErrorReader.Read(predicted.Spectrum, measured, low, high, inputs.FrameworkDb);

            // A sum that declares the band but recorded nothing in it reads only leakage there. That can agree with the
            // prediction, but it cannot accuse the system of an error: the band is a gap, and it still is not approved.
            if (!reading.Approved && filled < VerificationTolerances.MinimumBins)
            {
                sumUncovered = true;
                uncoveredBands.Add($"{PtBr.Number(low, 0)}–{PtBr.Number(high, 0)} Hz");
                bands.Add(new SumBand(junction.Name, null, null, null, null, 0));
                continue;
            }

            double? error = reading.IsUnreadable ? null : reading.RmsErrorDb;
            bands.Add(new SumBand(
                junction.Name,
                error,
                Dip(predicted.Spectrum, junction),
                Dip(measured, junction),
                reading.ArrivalDifferenceMs,
                reading.Bins));

            if (error is null)
            {
                continue;
            }

            worst = Math.Max(worst, error.Value);

            // A band takes part in the cause search whenever it FAILS, and a band fails for either of the two reasons the verdict
            // has: the sum difference over the bar, or the sums displaced past the tolerance. Collecting only the first would
            // leave a sum refused for its displacement with no cause to explain it — the exact mistake Req. 23.3 names.
            if (!reading.Approved)
            {
                failing.Add(junction);
            }
        }

        if (uncoveredBands.Count > 0)
        {
            var gaps = new List<string>(uncoveredChannels.Select(id => $"a captura do canal '{id}'"));
            if (sumUncovered)
            {
                gaps.Add($"a soma medida '{capture.Id}'");
            }

            refusals.Add(new VerificationRefusal(
                capture.Id,
                target.Key,
                pointId,
                VerificationFailureReason.InsufficientCoverage,
                "INSUFFICIENT_COVERAGE",
                $"A soma '{target.Key}' não pode ser conferida em {PtBr.List(uncoveredBands)}: não cobre a faixa inteira " +
                $"{PtBr.List(gaps)}. Meça de novo com a varredura cobrindo essa faixa.",
                Array.AsReadOnly(uncoveredChannels.ToArray())));
        }

        double? worstError = double.IsNegativeInfinity(worst) ? null : worst;
        if (failing.Count > 0)
        {
            causeTargets.Add(new CauseTarget(
                target.Key,
                target.MemberChannelIds,
                pointId,
                Array.AsReadOnly(failing.ToArray()),
                measured,
                chains));
        }

        return new SumComparison(
            capture.Sum,
            capture.GroupId,
            target.MemberChannelIds,
            pointId,
            Array.AsReadOnly(bands.ToArray()),
            worstError,
            MeasurementArrival(impulse, capture.SampleRateHz),
            capture.Id);
    }

    /// <summary>
    /// Whether a way's own capture says anything at a frequency: it was swept there and its plant could be read. Where the
    /// applied chain already holds the way under the de-embedder's floor, a missing reading is its legitimate stopband and
    /// not a gap.
    /// </summary>
    internal static Func<double, bool> EvidenceOf(
        IReadOnlyList<ChannelPlant> plants, ChannelChain chain, string channelId, string pointId, DeviceProfile profile)
    {
        ChannelPlant plant = plants.First(candidate =>
            string.Equals(candidate.ChannelId, channelId, StringComparison.Ordinal) &&
            string.Equals(candidate.PointId, pointId, StringComparison.Ordinal));
        var readable = new HashSet<double>();
        for (int i = 0; i < plant.Spectrum.Count; i++)
        {
            double hz = plant.Spectrum.FrequenciesHz[i];
            if (plant.Spectrum.Values[i] is not null && hz >= plant.LowHz && hz <= plant.HighHz)
            {
                readable.Add(hz);
            }
        }

        Func<double, Complex> response = ChainSimulator.Response(
            chain,
            profile.Grid.ProcessorSampleRateHz,
            ChainSimulator.VerifiedLawFor(profile) ?? ChainSimulator.LawFor(profile),
            ChainSimulator.BesselCornerScaleOf(profile));
        double floor = Math.Pow(10.0, ChainDeembedder.FloorDb / 20.0);
        return hz => readable.Contains(hz) || response(hz).Magnitude < floor;
    }

    /// <summary>The structured reason a refused capture's own code stands for.</summary>
    private static VerificationFailureReason ReasonOf(string code) => code switch
    {
        "LOOPBACK" or "MINIMUM_PHASE" or "MMM" => VerificationFailureReason.UnusableTimeReference,
        "PEQ_UNKNOWN" or "FILTERS_UNDECLARED" => VerificationFailureReason.IndeterminateChain,
        "UNVERIFIED_ROTATION" or "ROTATION_UNVERIFIED" or "ROTATION_REVISION_MISMATCH" =>
            VerificationFailureReason.MismatchedRotationLaw,
        "INVALID_IMPULSE" => VerificationFailureReason.InvalidImpulse,
        _ => VerificationFailureReason.FailedQuality
    };

    private static (VerificationFailureReason Reason, string Code, string Message) ClassifyMissingPlant(
        IReadOnlyList<CaptureIssue> plantIssues,
        string sumKey,
        string pointId,
        IReadOnlyList<string> missingChannels)
    {
        foreach (string channelId in missingChannels)
        {
            CaptureIssue? issue = plantIssues.FirstOrDefault(candidate =>
                string.Equals(candidate.ChannelId, channelId, StringComparison.Ordinal) &&
                string.Equals(candidate.PointId, pointId, StringComparison.Ordinal));
            if (issue is not null)
            {
                return (ReasonOf(issue.Code), issue.Code, $"Canal '{channelId}' no ponto '{pointId}': {issue.Reason}");
            }
        }

        return (
            VerificationFailureReason.MissingPlant,
            "MISSING_PLANT",
            $"Falta planta individual no ponto '{pointId}' para os canais da soma '{sumKey}': " +
            $"{string.Join(", ", missingChannels)}.");
    }

    /// <summary>
    /// The Vale of one response in one junction: the worst deviation inside the class's dip band from the level fitted over its
    /// fit band. The fit is the response's own level, so a Vale of −6 dB means the sum dips 6 dB below where its own fit band
    /// sits — the reading a user makes of the graph, not a comparison with an external target the verification does not have.
    /// </summary>
    private static double? Dip(PointSpectrum spectrum, JunctionClass junction)
    {
        double[] magnitudes = spectrum.MagnitudeDb();
        IReadOnlyList<double?> target = Array.ConvertAll(magnitudes, value =>
            double.IsNaN(value) ? (double?)null : 0.0);
        double dip = JunctionMetrics.DipDb(spectrum.Values, spectrum.FrequenciesHz, target, junction);
        return double.IsNaN(dip) || double.IsInfinity(dip) ? null : dip;
    }

    /// <summary>The measured sum's arrival, in ms after the loopback reference: the index of the impulse's own peak.</summary>
    private static double? MeasurementArrival(double[] impulse, int sampleRateHz)
    {
        if (impulse.Length == 0 || sampleRateHz <= 0)
        {
            return null;
        }

        int peak = 0;
        double best = 0.0;
        for (int i = 0; i < impulse.Length; i++)
        {
            double magnitude = Math.Abs(impulse[i]);
            if (magnitude > best)
            {
                best = magnitude;
                peak = i;
            }
        }

        return peak * 1000.0 / sampleRateHz;
    }
}