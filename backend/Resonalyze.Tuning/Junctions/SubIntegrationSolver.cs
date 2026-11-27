using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tuning.Junctions;

/// <summary>One way's plant at one microphone point, ready to be simulated: its decision spectrum, with the chain the
/// capture was taken through already divided out. The plant is what a candidate's chain multiplies.</summary>
/// <param name="PointId">The microphone point, e.g. "p5".</param>
/// <param name="TimeOfFlightMs">The way's time of flight from the capture's arrival; information only.</param>
/// <param name="Spectrum">The plant on the class's decision grid.</param>
public sealed record WayPlant(string PointId, double TimeOfFlightMs, PointSpectrum Spectrum);

/// <summary>The subwoofer's and the midbass's plants at one point, ready to be simulated for each candidate.</summary>
/// <param name="PointId">The microphone point.</param>
/// <param name="Sub">The subwoofer's plant.</param>
/// <param name="Midbass">The midbass's plant.</param>
public sealed record JunctionPoint(string PointId, WayPlant Sub, WayPlant Midbass);

/// <summary>One side of the junction: its points.</summary>
/// <param name="Points">The points of this side.</param>
public sealed record JunctionSide(IReadOnlyList<JunctionPoint> Points)
{
    /// <summary>A side with no points.</summary>
    public static JunctionSide Empty { get; } = new(Array.Empty<JunctionPoint>());
}

/// <summary>The filters a candidate dials on the subwoofer and on the midbass, and the ceiling of the sub's level.</summary>
/// <param name="SubHighPass">The subwoofer's high-pass; null for none.</param>
/// <param name="SubLowPass">The subwoofer's low-pass; null for none.</param>
/// <param name="MidbassHighPass">The midbass's high-pass; null for none.</param>
/// <param name="MidbassLowPass">The midbass's low-pass; null for none.</param>
/// <param name="SubLevelHighDb">The loudest the sub's level can be dialled relative to the front; 0 for a cut-only control,
/// which keeps the design's grid inside what the device reaches.</param>
public sealed record SubFilters(
    FilterSetting? SubHighPass,
    FilterSetting? SubLowPass,
    FilterSetting? MidbassHighPass,
    FilterSetting? MidbassLowPass,
    double SubLevelHighDb = JunctionConstants.SubLevelHighDb);

/// <summary>The front block's internal delays, so the front's shift respects the largest one already dialled.</summary>
/// <param name="LargestInternalDelayMs">The largest delay among the front channels, in ms.</param>
public sealed record FrontBlock(double LargestInternalDelayMs);

/// <summary>The tape-measure prior (Req. 14.8): the distance the user measured between the sub and a front way, and the
/// standard deviation the reading is held to.</summary>
/// <param name="DistanceCm">The measured distance, in cm.</param>
/// <param name="SigmaMs">The standard deviation, in ms; 1.0 by default.</param>
public sealed record TapePrior(double DistanceCm, double SigmaMs = JunctionConstants.TapeSigmaMs);

/// <summary>A Salto_de_Ciclo label (Req. 14.5): how many cycles the candidate is from a better-ranked candidate, and in
/// which direction.</summary>
/// <param name="IsCycleSkip">The difference is a whole number of cycles, to within a quarter.</param>
/// <param name="Cycles">The number of cycles.</param>
/// <param name="SubLate">True when the sub is late relative to the better candidate ("sub atrasado").</param>
/// <param name="Message">The label in Portuguese.</param>
public sealed record CycleSkip(bool IsCycleSkip, int Cycles, bool SubLate, string Message)
{
    /// <summary>No cycle skip.</summary>
    public static CycleSkip None { get; } = new(false, 0, false, string.Empty);
}

/// <summary>One junction candidate the solver delivers (Req. 14.11).</summary>
/// <param name="FrontShiftTicks">The front's delay relative to the sub, in device ticks; the sub is at 0.</param>
/// <param name="FrontShiftMs">The same, in ms.</param>
/// <param name="FrontShiftCm">The same, as a path difference, in cm.</param>
/// <param name="SubInvert">The subwoofer's polarity is inverted.</param>
/// <param name="SubLevelDb">The subwoofer's level relative to the front, in dB.</param>
/// <param name="MarginOct">The Margin of the worst side, in octaves.</param>
/// <param name="WorstWidthOct">The worst-case Largura_30, in octaves.</param>
/// <param name="MedianWidthOct">The median Largura_30, in octaves.</param>
/// <param name="WorstLossDb">The worst-case Perda_de_Soma, in dB.</param>
/// <param name="MedianLossDb">The median Perda_de_Soma, in dB.</param>
/// <param name="MedianDipDb">The median Vale, in dB.</param>
/// <param name="MeetsDipLimit">The dip passed its limit (Req. 13.8).</param>
/// <param name="CycleSkips">The Salto_de_Ciclo labels against better candidates of the same polarity (Req. 14.5).</param>
/// <param name="TapeSigmas">How many σ the delay is from the tape prior; NaN without one (Req. 14.8).</param>
/// <param name="RotationDegrees">The rotation dialled, when one is proposed (Req. 14.10); null for none.</param>
/// <param name="RotationCostMs">The rotation's group delay below 200 Hz, in ms (Req. 14.10).</param>
/// <param name="PredictedSumDb">The predicted summed response, in dB, on the class's grid.</param>
public sealed record SubCandidate(
    int FrontShiftTicks,
    double FrontShiftMs,
    double FrontShiftCm,
    bool SubInvert,
    double SubLevelDb,
    double MarginOct,
    double WorstWidthOct,
    double MedianWidthOct,
    double WorstLossDb,
    double MedianLossDb,
    double MedianDipDb,
    bool MeetsDipLimit,
    IReadOnlyList<CycleSkip> CycleSkips,
    double TapeSigmas,
    double? RotationDegrees,
    double RotationCostMs,
    IReadOnlyList<CurveValue> PredictedSumDb)
{
    /// <summary>A Salto_de_Ciclo label requires the user's confirmation before the candidate is applied (Req. 14.5,
    /// 21.3).</summary>
    public bool RequiresConfirmation
    {
        get
        {
            for (int i = 0; i < CycleSkips.Count; i++)
            {
                if (CycleSkips[i].IsCycleSkip)
                {
                    return true;
                }
            }

            return false;
        }
    }
}

/// <summary>The score of one junction configuration (Req. 14.11, 22.8): the metrics the ranking reads, plus the predicted
/// sum. The fine-tune tool returns the same record from the same functions, so the two cannot disagree.</summary>
/// <param name="MarginOct">The Margin of the worst side, in octaves.</param>
/// <param name="WorstWidthOct">The worst-case Largura_30, in octaves.</param>
/// <param name="MedianWidthOct">The median Largura_30, in octaves.</param>
/// <param name="WorstLossDb">The worst-case Perda_de_Soma, in dB.</param>
/// <param name="MedianLossDb">The median Perda_de_Soma, in dB.</param>
/// <param name="MedianDipDb">The median Vale, in dB.</param>
/// <param name="PredictedSumDb">The predicted sum, in dB, on the class's grid.</param>
public sealed record JunctionScore(
    double MarginOct,
    double WorstWidthOct,
    double MedianWidthOct,
    double WorstLossDb,
    double MedianLossDb,
    double MedianDipDb,
    IReadOnlyList<CurveValue> PredictedSumDb);

/// <summary>What the solver is asked (Req. 14.1–14.10).</summary>
/// <param name="Left">The left side's points.</param>
/// <param name="Right">The right side's points.</param>
/// <param name="Filters">The filters the candidate dials.</param>
/// <param name="Profile">The device profile the search runs in.</param>
/// <param name="Front">The front block's internal delays.</param>
/// <param name="JunctionClass">The junction's class; the bass one by default.</param>
/// <param name="Tape">The tape prior; null when the user gave none.</param>
/// <param name="TargetDb">A flat target when null.</param>
/// <param name="TopN">How many distinct candidates to deliver; 3 by default (Req. 14.11).</param>
/// <param name="SubArrival">The subwoofer's arrival triangulation (Req. 14.4), read by the caller from the raw captures;
/// information only.</param>
public sealed record SubSolveRequest(
    JunctionSide Left,
    JunctionSide Right,
    SubFilters Filters,
    DeviceProfile Profile,
    FrontBlock Front,
    JunctionClass? JunctionClass = null,
    TapePrior? Tape = null,
    IReadOnlyList<double?>? TargetDb = null,
    int TopN = 3,
    ArrivalReading? SubArrival = null);

/// <summary>The subwoofer junction's solution (Req. 14.11).</summary>
/// <param name="Top">The distinct candidates, best first, at most the request's <paramref name="TopN"/>.</param>
/// <param name="Warnings">Things the user should know, in Portuguese.</param>
/// <param name="SubArrival">The subwoofer's arrival triangulation; information only.</param>
/// <param name="Log">The solver's decision log, in Portuguese.</param>
public sealed record SubSolveResult(
    IReadOnlyList<SubCandidate> Top,
    IReadOnlyList<string> Warnings,
    ArrivalReading SubArrival,
    string Log);

/// <summary>
/// The sub↔midbass solver (Req. 14.1–14.13): it searches the front's delay relative to the sub, the subwoofer's polarity and
/// its level together, evaluating the actual sum at every point on both sides and taking the worst. The ranking is the
/// junction's own (<see cref="CandidateRanking"/>), and the margin is the design's (<see cref="JunctionMetrics.Margins"/>),
/// so the candidate it delivers cannot disagree with the fine-tune tool's.
/// </summary>
public static class SubIntegrationSolver
{
    /// <summary>The coarse search step, in ms (Req. 14.1).</summary>
    public const double CoarseStepMs = 0.2;

    /// <summary>The fine search step, in ms (Req. 14.1).</summary>
    public const double FineStepMs = 0.01;

    /// <summary>How many best local maxima the fine pass refines, per level and polarity.</summary>
    private const int FineSeeds = 3;

    /// <summary>How many leading candidates get a rotation tried (Req. 14.10).</summary>
    private const int RotationCandidates = 8;

    /// <summary>Solves the junction, delivering up to <paramref name="SubSolveRequest.TopN"/> distinct candidates.</summary>
    /// <exception cref="ArgumentNullException">The request or one of its parts is null.</exception>
    /// <exception cref="ArgumentException">Both sides have no points, with the reason in Portuguese.</exception>
    public static SubSolveResult Solve(SubSolveRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Left);
        ArgumentNullException.ThrowIfNull(request.Right);
        ArgumentNullException.ThrowIfNull(request.Filters);
        ArgumentNullException.ThrowIfNull(request.Profile);
        ArgumentNullException.ThrowIfNull(request.Front);

        JunctionClass junction = request.JunctionClass ?? JunctionClass.Bass;
        DeviceGrid grid = request.Profile.Grid;

        if (request.Left.Points.Count == 0 && request.Right.Points.Count == 0)
        {
            throw new ArgumentException(
                "A junção do sub precisa de ao menos um ponto em um dos lados.", nameof(request));
        }

        int maxTicks = grid.MaxDelayTicks;
        int largestInternalTicks = Math.Max(0, grid.ToDelayTicks(request.Front.LargestInternalDelayMs));
        int maxShiftTicks = Math.Max(0, maxTicks - largestInternalTicks);
        int coarseTicks = Math.Max(1, grid.ToDelayTicks(CoarseStepMs));
        int fineTicks = Math.Max(1, grid.ToDelayTicks(FineStepMs));
        int reachTicks = Math.Max(1, grid.ToDelayTicks(junction.ReachMs));

        IReadOnlyList<double> levels = Levels(request.Filters, grid);

        // The frontiers: each level with each polarity and the flat rotation. A rotation is tried later, only around the
        // leaders, because it multiplies the search by the number of verified angles.
        var evaluations = new List<Evaluation>();
        var evaluated = new HashSet<string>(StringComparer.Ordinal);
        foreach (double level in levels)
        {
            foreach (bool invert in new[] { false, true })
            {
                for (int shift = 0; shift <= maxShiftTicks; shift += coarseTicks)
                {
                    Add(shift, level, invert, rotation: null);
                }

                // The fine pass: 0.01 ms around the three best coarse local maxima of this frontier.
                var frontier = new List<Evaluation>();
                string frontierKey = FrontierKey(level, invert);
                foreach (Evaluation candidate in evaluations)
                {
                    if (string.Equals(candidate.Frontier, frontierKey, StringComparison.Ordinal))
                    {
                        frontier.Add(candidate);
                    }
                }

                if (frontier.Count == 0)
                {
                    continue;
                }

                frontier.Sort((left, right) => right.WorstWidthOct.CompareTo(left.WorstWidthOct));
                var seeds = new List<int>(FineSeeds);
                for (int i = 0; i < frontier.Count && seeds.Count < FineSeeds; i++)
                {
                    int shift = frontier[i].ShiftTicks;
                    bool localMax = true;
                    foreach (Evaluation other in frontier)
                    {
                        if (other.ShiftTicks != shift &&
                            Math.Abs(other.ShiftTicks - shift) <= coarseTicks &&
                            other.WorstWidthOct > frontier[i].WorstWidthOct)
                        {
                            localMax = false;
                            break;
                        }
                    }

                    if (localMax)
                    {
                        seeds.Add(shift);
                    }
                }

                if (seeds.Count == 0)
                {
                    seeds.Add(frontier[0].ShiftTicks);
                }

                foreach (int seed in seeds)
                {
                    for (int shift = Math.Max(0, seed - coarseTicks);
                         shift <= Math.Min(maxShiftTicks, seed + coarseTicks);
                         shift += fineTicks)
                    {
                        Add(shift, level, invert, rotation: null);
                    }
                }
            }
        }

        void Add(int shift, double level, bool invert, RotationChoice? rotation)
        {
            string key = CandidateKey(shift, level, invert, rotation?.Degrees ?? 0.0);
            if (!evaluated.Add(key))
            {
                return;
            }

            evaluations.Add(EvaluateCore(request, junction, shift, level, invert, rotation));
        }

        // A rotation or an all-pass enters only when the profile's lane is verified (Req. 12.7, 14.10).
        string log = string.Empty;
        IReadOnlyList<RotationChoice> rotations = PhaseControlPolicy.RotationChoices(
            request.Profile, RotationReferenceOf(request, junction));
        if (rotations.Count > 0)
        {
            evaluations.Sort((left, right) => right.WorstWidthOct.CompareTo(left.WorstWidthOct));
            int leaderCount = Math.Min(RotationCandidates, evaluations.Count);
            var leaders = new List<Evaluation>(leaderCount);
            for (int i = 0; i < leaderCount; i++)
            {
                leaders.Add(evaluations[i]);
            }

            foreach (Evaluation seed in leaders)
            {
                foreach (RotationChoice choice in rotations)
                {
                    Add(seed.ShiftTicks, seed.Level, seed.Invert, choice);
                }
            }
        }
        else if (request.Profile.PhaseRotation.Value)
        {
            log = "A lei de rotação não está verificada: nenhum candidato com rotação foi proposto (Req. 12.7).";
        }

        // The Margin of each candidate: the smallest worst width among the candidates of its own frontier (level,
        // polarity, rotation) within the reach. Applied per frontier, as the design has it.
        ApplyMargins(evaluations, reachTicks);

        // Rank by the junction's own rules.
        var ranked = new List<RankedCandidate>(evaluations.Count);
        foreach (Evaluation evaluation in evaluations)
        {
            ranked.Add(new RankedCandidate(
                Key: evaluation.Key,
                DelayTicks: evaluation.ShiftTicks,
                Invert: evaluation.Invert,
                MarginOct: evaluation.MarginOct,
                WorstWidthOct: evaluation.WorstWidthOct,
                MedianWidthOct: evaluation.MedianWidthOct,
                MedianLossDb: evaluation.MedianLossDb,
                MedianDipDb: evaluation.MedianDipDb,
                MeetsDipLimit: evaluation.MeetsDipLimit));
        }

        IReadOnlyList<RankedEntry> order = CandidateRanking.Rank(ranked);
        var byKey = new Dictionary<string, Evaluation>(evaluations.Count, StringComparer.Ordinal);
        foreach (Evaluation evaluation in evaluations)
        {
            byKey[evaluation.Key] = evaluation;
        }

        int wanted = Math.Max(1, request.TopN);
        var chosen = new List<Evaluation>(wanted);
        foreach (RankedEntry entry in order)
        {
            if (chosen.Count >= wanted)
            {
                break;
            }

            if (byKey.TryGetValue(entry.Candidate.Key, out Evaluation? evaluation) &&
                IsDistinct(evaluation, chosen, reachTicks))
            {
                chosen.Add(evaluation);
            }
        }

        var top = new List<SubCandidate>(chosen.Count);
        for (int i = 0; i < chosen.Count; i++)
        {
            Evaluation evaluation = chosen[i];
            var labels = new List<CycleSkip>();
            for (int j = 0; j < i; j++)
            {
                // Each better candidate of the same polarity, against this one (Req. 14.5).
                if (chosen[j].Invert == evaluation.Invert)
                {
                    CycleSkip label = CycleSkipBetween(
                        evaluation, chosen[j], junction,
                        grid.DelayMs(evaluation.ShiftTicks) - grid.DelayMs(chosen[j].ShiftTicks));
                    if (label.IsCycleSkip)
                    {
                        labels.Add(label);
                    }
                }
            }

            double tapeSigmas = request.Tape is { } tape
                ? Math.Abs(evaluation.ShiftMs - tape.DistanceCm / DeviceGrid.SpeedOfSoundMetersPerSecond * 10.0) / tape.SigmaMs
                : double.NaN;

            top.Add(new SubCandidate(
                FrontShiftTicks: evaluation.ShiftTicks,
                FrontShiftMs: evaluation.ShiftMs,
                FrontShiftCm: grid.DelayCm(evaluation.ShiftTicks),
                SubInvert: evaluation.Invert,
                SubLevelDb: evaluation.Level,
                MarginOct: evaluation.MarginOct,
                WorstWidthOct: evaluation.WorstWidthOct,
                MedianWidthOct: evaluation.MedianWidthOct,
                WorstLossDb: evaluation.WorstLossDb,
                MedianLossDb: evaluation.MedianLossDb,
                MedianDipDb: evaluation.MedianDipDb,
                MeetsDipLimit: evaluation.MeetsDipLimit,
                CycleSkips: Array.AsReadOnly(labels.ToArray()),
                TapeSigmas: tapeSigmas,
                RotationDegrees: evaluation.Rotation?.Degrees,
                RotationCostMs: evaluation.Rotation?.CostMs ?? 0.0,
                PredictedSumDb: evaluation.PredictedSumDb));
        }

        var warnings = new List<string>();
        bool anyPasses = false;
        foreach (SubCandidate candidate in top)
        {
            if (candidate.MeetsDipLimit)
            {
                anyPasses = true;
                break;
            }
        }

        if (!anyPasses && top.Count > 0)
        {
            warnings.Add(
                "Nenhum candidato passou no limite de Vale: os mais próximos aparecem marcados como \"abaixo do limite " +
                "de vale\". Reveja os crossovers antes de aplicar.");
        }

        if (request.Tape is { })
        {
            foreach (SubCandidate candidate in top)
            {
                if (candidate.TapeSigmas > JunctionConstants.TapeWarningSigmas)
                {
                    warnings.Add(
                        $"O delay recomendado difere da trena em {PtBr.Number(candidate.TapeSigmas, 1)} σ: " +
                        "confira as distâncias e a posição do microfone.");
                    break;
                }
            }
        }

        return new SubSolveResult(
            Array.AsReadOnly(top.ToArray()),
            Array.AsReadOnly(warnings.ToArray()),
            request.SubArrival ?? ArrivalReading.Unavailable(
                "A chegada do sub não foi lida: ela vem das capturas do sub, não da junção simulada."),
            log);
    }

    /// <summary>
    /// Evaluates one candidate exactly (Req. 14.2, 22.8): the sum at every point on both sides and its metrics, with the
    /// worst side deciding. The fine-tune tool calls this, so the two views cannot disagree.
    /// </summary>
    /// <exception cref="ArgumentNullException">The request or one of its parts is null.</exception>
    public static JunctionScore EvaluateAt(
        SubSolveRequest request, int frontShiftTicks, bool subInvert, double subLevelDb, RotationChoice? rotation)
    {
        ArgumentNullException.ThrowIfNull(request);
        JunctionClass junction = request.JunctionClass ?? JunctionClass.Bass;
        Evaluation evaluation = EvaluateCore(request, junction, frontShiftTicks, subLevelDb, subInvert, rotation);
        return new JunctionScore(
            evaluation.MarginOct,
            evaluation.WorstWidthOct,
            evaluation.MedianWidthOct,
            evaluation.WorstLossDb,
            evaluation.MedianLossDb,
            evaluation.MedianDipDb,
            evaluation.PredictedSumDb);
    }

    private static Evaluation EvaluateCore(
        SubSolveRequest request,
        JunctionClass junction,
        int shiftTicks,
        double level,
        bool invert,
        RotationChoice? rotation)
    {
        DeviceGrid grid = request.Profile.Grid;
        int processorRate = grid.ProcessorSampleRateHz;
        double shiftMs = grid.DelayMs(shiftTicks);
        IPhaseRotationLaw law = ChainSimulator.LawFor(request.Profile);
        double besselScale = ChainSimulator.BesselCornerScaleOf(request.Profile);

        var subChain = new ChannelChain(
            HighPass: request.Filters.SubHighPass,
            LowPass: request.Filters.SubLowPass,
            Invert: invert,
            GainDb: level,
            DelayMs: 0.0,
            RotationDegrees: rotation?.Degrees,
            RotationReferenceHz: RotationReferenceOf(request, junction));
        var midbassChain = new ChannelChain(
            HighPass: request.Filters.MidbassHighPass,
            LowPass: request.Filters.MidbassLowPass,
            DelayMs: shiftMs);

        var widths = new List<double>(request.Left.Points.Count + request.Right.Points.Count);
        var losses = new List<double>(widths.Capacity);
        var dips = new List<double>(widths.Capacity);
        IReadOnlyList<CurveValue> predicted = Array.Empty<CurveValue>();
        double predictedWorst = double.PositiveInfinity;

        foreach (JunctionSide side in new[] { request.Left, request.Right })
        {
            foreach (JunctionPoint point in side.Points)
            {
                PointSpectrum sub = ChainSimulator.Simulate(point.Sub.Spectrum, subChain, processorRate, law, besselScale);
                PointSpectrum mid = ChainSimulator.Simulate(point.Midbass.Spectrum, midbassChain, processorRate, law, besselScale);

                double[] lower = sub.MagnitudeDb();
                double[] upper = mid.MagnitudeDb();
                (int first, int last) = sub.Band(junction.CrossingWindow.Lo, junction.CrossingWindow.Hi);
                int? crossing = JunctionMetrics.CrossingIndex(lower, upper, first, last);
                if (crossing is not { } column)
                {
                    // No crossing in the window: the two ways do not meet there, so the pair is a bad candidate. A width
                    // of zero and a loss of −∞ keep it at the bottom without pretending to a metric it does not have.
                    widths.Add(0.0);
                    losses.Add(double.NegativeInfinity);
                    dips.Add(double.NegativeInfinity);
                    continue;
                }

                double fx = sub.FrequenciesHz[column];
                Complex[] a = ToArray(sub);
                Complex[] b = ToArray(mid);
                double width = JunctionMetrics.Width30Oct(a, b, column);
                double loss = JunctionMetrics.SumLossDb(a, b, sub.FrequenciesHz, fx);

                PointSpectrum sum = JunctionReader.Sum(sub, mid);
                double dip = JunctionMetrics.DipDb(
                    ToNullableValues(sum), sum.FrequenciesHz, TargetOn(sum, request.TargetDb), junction);

                widths.Add(width);
                losses.Add(loss);
                dips.Add(dip);
                if (width < predictedWorst)
                {
                    predictedWorst = width;
                    predicted = PredictedSumOf(sum);
                }
            }
        }

        if (predicted.Count == 0)
        {
            // Even a crossingless candidate gets a sum so the fine-tune view can plot something.
            JunctionPoint? point = FirstPoint(request);
            if (point is not null)
            {
                PointSpectrum sub = ChainSimulator.Simulate(point.Sub.Spectrum, subChain, processorRate, law, besselScale);
                PointSpectrum mid = ChainSimulator.Simulate(point.Midbass.Spectrum, midbassChain, processorRate, law, besselScale);
                predicted = PredictedSumOf(JunctionReader.Sum(sub, mid));
            }
        }

        double medianDip = Median(dips);
        return new Evaluation(
            ShiftTicks: shiftTicks,
            ShiftMs: shiftMs,
            Level: level,
            Invert: invert,
            Rotation: rotation,
            WorstWidthOct: MaximumFinite(widths),
            MedianWidthOct: Median(widths),
            WorstLossDb: MinimumFinite(losses),
            MedianLossDb: Median(losses),
            MedianDipDb: medianDip,
            MeetsDipLimit: medianDip >= JunctionConstants.DipLimitDb,
            PredictedSumDb: predicted);
    }

    // The Margin per frontier: the smallest worst width among the candidates of the same (level, polarity, rotation) within
    // the reach, so a candidate that has a strong neighbour inherits its weakness (Req. 13.3).
    private static void ApplyMargins(List<Evaluation> evaluations, int reachTicks)
    {
        var frontiers = new Dictionary<string, List<int>>(evaluations.Count, StringComparer.Ordinal);
        for (int i = 0; i < evaluations.Count; i++)
        {
            string key = FrontierKey(evaluations[i].Level, evaluations[i].Invert, evaluations[i].Rotation?.Degrees);
            if (!frontiers.TryGetValue(key, out List<int>? indices))
            {
                indices = [];
                frontiers[key] = indices;
            }

            indices.Add(i);
        }

        foreach (List<int> indices in frontiers.Values)
        {
            indices.Sort((left, right) => evaluations[left].ShiftTicks.CompareTo(evaluations[right].ShiftTicks));

            // The reach is in ticks; the candidates may be spaced at the coarse or the fine step, so the window is walked
            // by the shift difference rather than by an index offset.
            for (int k = 0; k < indices.Count; k++)
            {
                int index = indices[k];
                double minimum = evaluations[index].WorstWidthOct;
                for (int m = 0; m < indices.Count; m++)
                {
                    int other = indices[m];
                    if (Math.Abs(evaluations[other].ShiftTicks - evaluations[index].ShiftTicks) <= reachTicks &&
                        evaluations[other].WorstWidthOct < minimum)
                    {
                        minimum = evaluations[other].WorstWidthOct;
                    }
                }

                evaluations[index] = evaluations[index] with { MarginOct = minimum };
            }
        }
    }

    private static IReadOnlyList<double> Levels(SubFilters filters, DeviceGrid grid)
    {
        var levels = new List<double>();
        for (double level = JunctionConstants.SubLevelLowDb;
             level <= JunctionConstants.SubLevelHighDb + 1e-9;
             level += JunctionConstants.SubLevelStepDb)
        {
            double quantized = grid.QuantizeGainDb(level);
            if (quantized <= filters.SubLevelHighDb + 1e-9 && !levels.Contains(quantized))
            {
                levels.Add(quantized);
            }
        }

        if (levels.Count == 0)
        {
            levels.Add(0.0);
        }

        return levels;
    }

    private static double RotationReferenceOf(SubSolveRequest request, JunctionClass junction) =>
        request.Filters.SubHighPass?.FrequencyHz ?? junction.CrossingWindow.Lo;

    private static bool IsDistinct(Evaluation candidate, List<Evaluation> chosen, int reachTicks)
    {
        foreach (Evaluation other in chosen)
        {
            bool samePolarity = other.Invert == candidate.Invert;
            bool sameLevel = Math.Abs(other.Level - candidate.Level) < 1e-9;
            bool sameRotation = Math.Abs((other.Rotation?.Degrees ?? 0.0) - (candidate.Rotation?.Degrees ?? 0.0)) < 1e-9;
            bool nearDelay = Math.Abs(other.ShiftTicks - candidate.ShiftTicks) <= reachTicks;
            if (samePolarity && sameLevel && sameRotation && nearDelay)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The Salto_de_Ciclo rule (Req. 14.5): the label of a candidate whose front's delay differs from a better one of the same
    /// polarity by <paramref name="deltaMs"/> (+ means the candidate's front is later, so the sub is earlier), at the
    /// junction's crossing. A whole number of cycles to within a quarter is a skip of that many cycles. Exposed so the
    /// property test exercises the solver's own rule rather than a copy of it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="junction"/> is null.</exception>
    public static CycleSkip LabelCycleSkip(double deltaMs, JunctionClass junction)
    {
        ArgumentNullException.ThrowIfNull(junction);

        // A whole cycle at the crossing is a Salto_de_Ciclo: T = 1/fx, and |Δτ/T − n| ≤ 0.25 (Req. 14.5).
        double fx = (junction.CrossingWindow.Lo + junction.CrossingWindow.Hi) / 2.0;
        if (!(fx > 0.0) || Math.Abs(deltaMs) < 1e-12)
        {
            return CycleSkip.None;
        }

        double periodMs = 1000.0 / fx;
        double cycles = deltaMs / periodMs;
        double rounded = Math.Round(cycles, MidpointRounding.AwayFromZero);
        if (Math.Abs(rounded) < 1.0 || Math.Abs(cycles - rounded) > 0.25)
        {
            return CycleSkip.None;
        }

        // A candidate with a LATER front's delay than the better one has the sub EARLIER by that much: the label names the
        // sub's direction, as the design's "sub atrasado" wording does.
        int count = (int)Math.Abs(rounded);
        bool subLate = deltaMs > 0.0;
        string direction = subLate ? "sub atrasado" : "sub adiantado";
        return new CycleSkip(
            IsCycleSkip: true,
            Cycles: count,
            SubLate: subLate,
            Message: $"Salto de ciclo: {count} ciclo(s), {direction} em relação ao candidato melhor. " +
                     "Confirme antes de aplicar.");
    }

    private static CycleSkip CycleSkipBetween(
        Evaluation candidate, Evaluation better, JunctionClass junction, double deltaMs) =>
        LabelCycleSkip(deltaMs, junction);

    private static JunctionPoint? FirstPoint(SubSolveRequest request) =>
        request.Left.Points.Count > 0 ? request.Left.Points[0]
        : request.Right.Points.Count > 0 ? request.Right.Points[0]
        : null;

    private static IReadOnlyList<CurveValue> PredictedSumOf(PointSpectrum sum)
    {
        var values = new CurveValue[sum.Count];
        for (int i = 0; i < sum.Count; i++)
        {
            values[i] = CurveValue.From(sum.FrequenciesHz[i], sum[i].MagnitudeDb);
        }

        return Array.AsReadOnly(values);
    }

    private static IReadOnlyList<double?> TargetOn(PointSpectrum spectrum, IReadOnlyList<double?>? target)
    {
        // Without a user target the dip is read against a flat 0 dB one, levelled by the fit over the dip's own fitting
        // band: the design's target is a level-aligned curve, and a flat one is the neutral choice when none was given.
        var values = new double?[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = target is { Count: > 0 } ? target[Math.Min(target.Count - 1, i)] ?? 0.0 : 0.0;
        }

        return Array.AsReadOnly(values);
    }

    private static Complex?[] ToNullableValues(PointSpectrum spectrum)
    {
        var values = new Complex?[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i];
        }

        return values;
    }

    private static Complex[] ToArray(PointSpectrum spectrum)
    {
        var values = new Complex[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i] ?? Complex.Zero;
        }

        return values;
    }

    private static double Median(List<double> values)
    {
        var sorted = new List<double>(values.Count);
        foreach (double value in values)
        {
            if (double.IsFinite(value))
            {
                sorted.Add(value);
            }
        }

        if (sorted.Count == 0)
        {
            return double.NaN;
        }

        sorted.Sort();
        int middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : 0.5 * (sorted[middle - 1] + sorted[middle]);
    }

    private static double MaximumFinite(List<double> values)
    {
        double worst = double.NegativeInfinity;
        foreach (double value in values)
        {
            if (double.IsFinite(value) && value > worst)
            {
                worst = value;
            }
        }

        return double.IsFinite(worst) ? worst : 0.0;
    }

    private static double MinimumFinite(List<double> values)
    {
        double worst = double.PositiveInfinity;
        foreach (double value in values)
        {
            if (double.IsFinite(value) && value < worst)
            {
                worst = value;
            }
        }

        return double.IsFinite(worst) ? worst : double.NegativeInfinity;
    }

    private static string CandidateKey(int shift, double level, bool invert, double rotationDegrees) =>
        $"{shift}|{(invert ? 1 : 0)}|{level.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}|" +
        rotationDegrees.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);

    private static string FrontierKey(double level, bool invert, double? rotationDegrees = null) =>
        $"{level.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}|{(invert ? 1 : 0)}|" +
        (rotationDegrees ?? 0.0).ToString("F3", System.Globalization.CultureInfo.InvariantCulture);

    private sealed record Evaluation(
        int ShiftTicks,
        double ShiftMs,
        double Level,
        bool Invert,
        RotationChoice? Rotation,
        double WorstWidthOct,
        double MedianWidthOct,
        double WorstLossDb,
        double MedianLossDb,
        double MedianDipDb,
        bool MeetsDipLimit,
        IReadOnlyList<CurveValue> PredictedSumDb)
    {
        public double MarginOct { get; init; } = WorstWidthOct;

        public string Key => CandidateKey(ShiftTicks, Level, Invert, Rotation?.Degrees ?? 0.0);

        public string Frontier => FrontierKey(Level, Invert, Rotation?.Degrees);
    }
}
