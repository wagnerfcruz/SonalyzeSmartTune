using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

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

/// <summary>One side of the junction: its points, the delay the front's block already dials on this side, and the filters
/// that side's own midbass runs.</summary>
/// <param name="Points">The points of this side.</param>
/// <param name="SideDelayMs">The delay the side's own front channel already carries, in ms, which every candidate adds to
/// its common shift (Req. 14.6). Zero when the side has none.</param>
/// <param name="Filters">The crossover the side's own midbass channel dials; null uses the request's shared midbass
/// filters. Each side has its own channel, its own declared filters and its own delay, so the prediction never replicates
/// one side's chain on the other (Req. 14.1, 14.6).</param>
public sealed record JunctionSide(IReadOnlyList<JunctionPoint> Points, double SideDelayMs = 0.0, MidbassFilters? Filters = null)
{
    /// <summary>A side with no points.</summary>
    public static JunctionSide Empty { get; } = new(Array.Empty<JunctionPoint>());
}

/// <summary>The crossover a midbass channel dials: the high-pass and the low-pass that side's own output carries.</summary>
/// <param name="HighPass">The active high-pass; null for none.</param>
/// <param name="LowPass">The active low-pass; null for none.</param>
public sealed record MidbassFilters(FilterSetting? HighPass, FilterSetting? LowPass);

/// <summary>The filters a candidate dials on the subwoofer and on the midbass, and the ceiling of the sub's level.</summary>
/// <param name="SubHighPass">The subwoofer's high-pass; null for none.</param>
/// <param name="SubLowPass">The subwoofer's low-pass; null for none.</param>
/// <param name="MidbassHighPass">The midbass's high-pass; null for none.</param>
/// <param name="MidbassLowPass">The midbass's low-pass; null for none.</param>
/// <param name="SubLevelHighDb">The loudest the sub's level can be dialled relative to the front. On a cut-only device the
/// solver still SEARCHES the whole −6…+12 dB grid, realizing a positive relative level by cutting the front instead of
/// boosting the sub (Req. 14.1).</param>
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

/// <summary>One side's residual group delay (Req. 13.16): the median, the median absolute deviation and the largest
/// magnitude of the local slope readings of every point of that side, or the reason the phase did not support an estimate.
/// </summary>
/// <param name="Side">The side as the user reads it: "esquerdo" or "direito".</param>
/// <param name="MedianMs">The median group delay of the side, in ms; NaN when unavailable.</param>
/// <param name="DispersionMs">Its median absolute deviation, in ms; NaN when unavailable.</param>
/// <param name="WorstMs">The largest magnitude of the readings, in ms; NaN when unavailable.</param>
/// <param name="Reason">Why the estimate is unavailable, in Portuguese; null when it is available.</param>
public sealed record SideGroupDelay(string Side, double MedianMs, double DispersionMs, double WorstMs, string? Reason)
{
    /// <summary>The side's reading from the metric's summary.</summary>
    public static SideGroupDelay Of(string side, ResidualGroupDelay reading) =>
        new(side, reading.MedianMs, reading.DispersionMs, reading.WorstMs, reading.Reason);
}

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

/// <summary>The subwoofer's leak into the midbass's own band (Req. 15): how far the sub sits below the midbass one octave
/// above the crossing, and how far its worst bin sits below over [125·k, 200·k] Hz, read per side. A ratio in dB nearer to
/// zero is a WORSE leak, so the worst side is the one with the largest reading.</summary>
/// <param name="PointDb">The sub over the midbass at 100·k Hz, in dB, as the spatial median of the worst side.</param>
/// <param name="WorstBandDb">The WORST (largest) bin of [125·k, 200·k] Hz, in dB, as the spatial median of the worst
/// side.</param>
/// <param name="AnchorHz">The frequency of the worst bin actually evaluated, in Hz — never the dimensionless factor k.</param>
/// <param name="Leaks">True when either reading passes its limit — the sub reaches into the midbass's band.</param>
/// <param name="Reason">Why the leak could not be read, in Portuguese; null when it could.</param>
public sealed record LeakReading(double PointDb, double WorstBandDb, double AnchorHz, bool Leaks, string? Reason)
{
    /// <summary>A reading that could not be taken, with the reason.</summary>
    public static LeakReading Unavailable(string reason) =>
        new(double.NaN, double.NaN, double.NaN, false, reason);
}

/// <summary>One junction candidate the solver delivers (Req. 14.11).</summary>
/// <param name="FrontShiftTicks">The front's delay relative to the sub, in device ticks; the sub is at 0.</param>
/// <param name="FrontShiftMs">The same, in ms.</param>
/// <param name="FrontShiftCm">The same, as a path difference, in cm.</param>
/// <param name="SubInvert">The subwoofer's polarity is inverted.</param>
/// <param name="SubLevelDb">The subwoofer's level relative to the front, in dB. On a cut-only device a positive value is
/// realized by cutting the front by the same amount.</param>
/// <param name="SubGainDb">The gain the subwoofer's channel physically dials, in dB (the device's own sign).</param>
/// <param name="FrontGainDb">The gain the front's channels physically dial, in dB (the device's own sign).</param>
/// <param name="MarginOct">The Margin of the worst side, in octaves.</param>
/// <param name="WorstWidthOct">The worst-case Largura_30, in octaves.</param>
/// <param name="MedianWidthOct">The median Largura_30, in octaves.</param>
/// <param name="WorstLossDb">The worst-case Perda_de_Soma, in dB.</param>
/// <param name="MedianLossDb">The median Perda_de_Soma, in dB.</param>
/// <param name="MedianDipDb">The median Vale, in dB.</param>
/// <param name="MeetsDipLimit">The dip passed its limit (Req. 13.8).</param>
/// <param name="RobustNullDb">The Nulo_Robusto, in dB; NaN when unavailable (Req. 13.10, 14.11).</param>
/// <param name="CrossingHz">The measured acoustic crossing, in Hz; NaN when the ways do not cross (Req. 13.1, 14.11).</param>
/// <param name="ResidualGroupDelayMs">The residual group delay of the worst side, in ms; NaN when unavailable
/// (Req. 13.16).</param>
/// <param name="ResidualGroupDelayDispersionMs">Its median absolute deviation, in ms; NaN when unavailable.</param>
/// <param name="ResidualGroupDelayWorstMs">The largest magnitude of the per-bin readings of the worst side, in ms; NaN
/// when unavailable (Req. 13.16).</param>
/// <param name="ResidualGroupDelays">Each side's own reading — median, dispersion and worst magnitude, or the reason it is
/// unavailable — so one side's clean phase never hides the other's lag (Req. 13.16).</param>
/// <param name="ResidualGroupDelayReason">Why the residual group delay is unavailable, in Portuguese; null when it is.</param>
/// <param name="PowerSumDb">The worst group's coherent power sum, in dB; NaN below 1 kHz, where the junction is scored by
/// width instead (Req. 13.11).</param>
/// <param name="Leak">The sub's leak into the midbass's band, read per side; null when it was not read.</param>
/// <param name="CycleSkips">The Salto_de_Ciclo labels against better candidates of the same polarity (Req. 14.5).</param>
/// <param name="TapeSigmas">How many σ the delay is from the tape prior; NaN without one (Req. 14.8).</param>
/// <param name="TapeDeltaCm">The signed distance between the candidate's delay and the tape's, in cm, along the path; NaN
/// without a prior (Req. 14.8).</param>
/// <param name="RotationDegrees">The rotation dialled, when one is proposed (Req. 14.10); null for none.</param>
/// <param name="RotationCostMs">The rotation's group delay below 200 Hz, in ms (Req. 14.10).</param>
/// <param name="AllPass">The all-pass dialled, when one is proposed (Req. 14.10); null for none.</param>
/// <param name="AllPassCostMs">The all-pass's group delay below 200 Hz, in ms (Req. 14.10).</param>
/// <param name="PredictedSumDb">The predicted summed response, in dB, on the class's grid.</param>
public sealed record SubCandidate(
    int FrontShiftTicks,
    double FrontShiftMs,
    double FrontShiftCm,
    bool SubInvert,
    double SubLevelDb,
    double SubGainDb,
    double FrontGainDb,
    double MarginOct,
    double WorstWidthOct,
    double MedianWidthOct,
    double WorstLossDb,
    double MedianLossDb,
    double MedianDipDb,
    bool MeetsDipLimit,
    double RobustNullDb,
    double CrossingHz,
    double ResidualGroupDelayMs,
    double ResidualGroupDelayDispersionMs,
    double ResidualGroupDelayWorstMs,
    string? ResidualGroupDelayReason,
    IReadOnlyList<SideGroupDelay> ResidualGroupDelays,
    double PowerSumDb,
    LeakReading? Leak,
    IReadOnlyList<CycleSkip> CycleSkips,
    double TapeSigmas,
    double TapeDeltaCm,
    double? RotationDegrees,
    double RotationCostMs,
    AllPassSetting? AllPass,
    double AllPassCostMs,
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
/// <param name="MeetsDipLimit">The Vale passed its limit (Req. 13.8); false when it did not, so the fine-tune view can
/// refuse the same candidate the ranking does.</param>
/// <param name="RobustNullDb">The Nulo_Robusto, in dB.</param>
/// <param name="CrossingHz">The measured acoustic crossing, in Hz.</param>
/// <param name="PredictedSumDb">The predicted sum, in dB, on the class's grid.</param>
public sealed record JunctionScore(
    double MarginOct,
    double WorstWidthOct,
    double MedianWidthOct,
    double WorstLossDb,
    double MedianLossDb,
    double MedianDipDb,
    bool MeetsDipLimit,
    double RobustNullDb,
    double CrossingHz,
    IReadOnlyList<CurveValue> PredictedSumDb,
    double PowerSumDb = double.NaN);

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
/// <param name="SubsonicWarning">The forgotten-subsonic detector's finding for the subwoofer, in Portuguese; null when it
/// did not fire. The solver passes it through to the result (Req. 14.12).</param>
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
    ArrivalReading? SubArrival = null,
    string? SubsonicWarning = null,
    IReadOnlyList<double>? TargetFrequenciesHz = null)
{
    /// <summary>Stops the search when the caller no longer wants the answer.</summary>
    public CancellationToken Cancellation { get; init; }
}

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

    /// <summary>The fine pass's half-width around each seed, in ticks — ±100 ticks of the reference grid (Req. 14.1).</summary>
    public const int FineReachTicks = 100;

    /// <summary>How many best local maxima the fine pass refines, per level and polarity.</summary>
    private const int FineSeeds = 3;

    /// <summary>How close two margins must be to count as the same plateau, in octaves. The walk over a plateau re-derives
    /// a neighbour's margin from the delay alone, while the evaluated candidate carries the value the solver computed for
    /// it; the two differ in the last bits of a double, so an exact equality would break the run at the leader.</summary>
    private const double PlateauToleranceOct = 1e-9;

    /// <summary>How many leading candidates get a rotation or an all-pass tried (Req. 14.10).</summary>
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

        // A front block that cannot be placed on the grid is infeasible BEFORE the search: a delay above the ceiling has no
        // feasible shift left for the candidate, and a non-finite delay (NaN, ±∞) is not a delay at all — letting it reach
        // ToDelayTicks would throw on a value the user can still fix by correcting the declared front.
        if (!double.IsFinite(request.Front.LargestInternalDelayMs) ||
            request.Front.LargestInternalDelayMs > grid.MaxDelayMs)
        {
            string measured = double.IsFinite(request.Front.LargestInternalDelayMs)
                ? $"{PtBr.Number(request.Front.LargestInternalDelayMs, 2)} ms excede o teto de {PtBr.Number(grid.MaxDelayMs, 2)} ms"
                : $"não é um atraso finito ({PtBr.Number(request.Front.LargestInternalDelayMs, 2)} ms)";
            string reason = $"Bloco frontal inviável: o atraso interno {measured}.";
            return new SubSolveResult(Array.Empty<SubCandidate>(), new[] { reason },
                request.SubArrival ?? ArrivalReading.Unavailable(reason), reason);
        }

        int maxTicks = grid.MaxDelayTicks;
        int largestInternalTicks = Math.Max(0, grid.ToDelayTicks(request.Front.LargestInternalDelayMs));
        int maxShiftTicks = maxTicks - largestInternalTicks;
        int coarseTicks = Math.Max(1, grid.ToDelayTicks(CoarseStepMs));
        int fineTicks = Math.Max(1, grid.ToDelayTicks(FineStepMs));
        int reachTicks = Math.Max(1, CrossoverPlanner.ReachTicks(junction.ReachMs, grid.DelayStepMs));

        IReadOnlyList<double> levels = Levels(request.Filters, grid);

        // The frontiers: each level with each polarity and the flat rotation. A rotation or an all-pass is tried later,
        // only around the leaders, because it multiplies the search by the number of verified settings.
        var evaluations = new List<Evaluation>();
        var evaluated = new HashSet<string>(StringComparer.Ordinal);
        // The search moves only the delay inside one frontier, so each chain's filters are read once and reused.
        var filterResponses = new FilterResponses();
        var pending = new List<(int Shift, double Level, bool Invert, RotationChoice? Rotation, AllPassChoice? AllPass)>();
        foreach (double level in levels)
        {
            foreach (bool invert in new[] { false, true })
            {
                for (int shift = 0; shift <= maxShiftTicks; shift += coarseTicks)
                {
                    Add(shift, level, invert, rotation: null, allPass: null);
                }

                Flush();

                // The fine pass: 0.01 ms in ±100 ticks around the three best coarse local maxima of this frontier.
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
                    for (int shift = Math.Max(0, seed - FineReachTicks);
                         shift <= Math.Min(maxShiftTicks, seed + FineReachTicks);
                         shift += fineTicks)
                    {
                        Add(shift, level, invert, rotation: null, allPass: null);
                    }
                }

                Flush();
            }
        }

        void Add(int shift, double level, bool invert, RotationChoice? rotation, AllPassChoice? allPass)
        {
            string key = CandidateKey(shift, level, invert, rotation?.Degrees ?? 0.0, allPass?.Setting.FrequencyHz ?? 0.0);
            if (!evaluated.Add(key))
            {
                return;
            }

            pending.Add((shift, level, invert, rotation, allPass));
        }

        // Each evaluation is a pure function of its own candidate and lands at its own index, so the outcome is the
        // sequential one whatever order the threads finish in.
        void Flush()
        {
            var batch = new Evaluation[pending.Count];
            Parallel.For(0, batch.Length, new ParallelOptions { CancellationToken = request.Cancellation }, i =>
            {
                var (shift, level, invert, rotation, allPass) = pending[i];
                batch[i] = EvaluateCore(request, junction, shift, level, invert, rotation, allPass,
                    search: filterResponses);
            });
            evaluations.AddRange(batch);
            pending.Clear();
        }

        // A rotation or an all-pass enters only when the profile's lane is verified (Req. 12.7, 14.10).
        string log = string.Empty;
        double rotationReference = RotationReferenceOf(request, junction);
        IReadOnlyList<RotationChoice> rotations = PhaseControlPolicy.RotationChoices(request.Profile, rotationReference);
        IReadOnlyList<AllPassChoice> allPasses = PhaseControlPolicy.AllPassChoices(request.Profile, rotationReference);
        if (rotations.Count > 0 || allPasses.Count > 0)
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
                    Add(seed.ShiftTicks, seed.Level, seed.Invert, choice, allPass: null);
                }

                foreach (AllPassChoice choice in allPasses)
                {
                    Add(seed.ShiftTicks, seed.Level, seed.Invert, rotation: null, choice);
                }
            }

            Flush();
        }
        else if (request.Profile.PhaseRotation.Value)
        {
            log = "A lei de rotação não está verificada: nenhum candidato com rotação foi proposto (Req. 12.7).";
        }

        // Widths at missing neighbour ticks need only the extra delay: the crossing and magnitudes
        // of a fixed level, polarity and filter configuration are independent of that delay.
        var marginByFrontier = new Dictionary<string, Func<int, double>>(StringComparer.Ordinal);
        foreach (var frontier in evaluations.GroupBy(candidate => candidate.Frontier))
        {
            Evaluation seed = frontier.First();
            var widths = frontier.ToDictionary(candidate => candidate.ShiftTicks, candidate => candidate.WorstWidthOct);
            SimulatedSide[] sides = SimulateSides(request, junction, 0, seed.SubGainDb, seed.FrontGainDb,
                seed.Invert, seed.Rotation, seed.AllPass);
            int crossing = CommonCrossingColumn(sides, junction);
            var points = sides.SelectMany(side => side.Points)
                .Select(point => (Sub: ToArray(point.Sub), Mid: ToArray(point.Mid), Frequencies: point.Sub.FrequenciesHz))
                .ToArray();

            double WidthAt(int tick)
            {
                if (crossing < 0) return 0.0;
                if (widths.TryGetValue(tick, out double width)) return width;

                width = double.PositiveInfinity;
                double radiansPerHz = -Math.Tau * grid.DelayMs(tick) / 1000.0;
                foreach (var point in points)
                {
                    var shifted = new Complex[point.Mid.Length];
                    for (int bin = 0; bin < shifted.Length; bin++)
                    {
                        shifted[bin] = point.Mid[bin] * Complex.FromPolarCoordinates(1.0, radiansPerHz * point.Frequencies[bin]);
                    }
                    width = Math.Min(width, JunctionMetrics.Width30Oct(point.Sub, shifted, crossing));
                    if (width == 0.0) break;
                }
                widths[tick] = width;
                return width;
            }

            double MarginAt(int tick)
            {
                double margin = WidthAt(tick);
                int end = Math.Min(maxShiftTicks, tick + reachTicks);
                for (int other = Math.Max(0, tick - reachTicks); other <= end && margin > 0.0; other++)
                {
                    margin = Math.Min(margin, WidthAt(other));
                }
                return margin;
            }
            marginByFrontier.Add(frontier.Key, MarginAt);
        }
        for (int i = 0; i < evaluations.Count; i++)
        {
            Evaluation candidate = evaluations[i];
            evaluations[i] = candidate with { MarginOct = marginByFrontier[candidate.Frontier](candidate.ShiftTicks) };
        }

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
                MeetsDipLimit: evaluation.MeetsDipLimit,
                PowerSumDb: evaluation.PowerSumDb));
        }

        IReadOnlyList<RankedEntry> order = CandidateRanking.Rank(ranked);
        var byKey = new Dictionary<string, Evaluation>(evaluations.Count, StringComparer.Ordinal);
        foreach (Evaluation evaluation in evaluations)
        {
            byKey[evaluation.Key] = evaluation;
        }

        // The ordered list as the solver ranks it, used for the cycle-skip labels: a candidate is labelled against the
        // better ones of ITS OWN polarity, wherever they sit in the full order — not only against the top already cut.
        var ordered = new List<Evaluation>(order.Count);
        foreach (RankedEntry entry in order)
        {
            if (byKey.TryGetValue(entry.Candidate.Key, out Evaluation? evaluation))
            {
                ordered.Add(evaluation);
            }
        }

        // The junction's own ordering over a set of evaluations, by the same keys the ranking reads: the plateau's centre
        // re-enters the order through THIS, so a candidate it does not beat stays ahead of it (Req. 13.4–13.9).
        List<Evaluation> ReRank(List<Evaluation> candidates)
        {
            var keys = new Dictionary<string, Evaluation>(candidates.Count, StringComparer.Ordinal);
            var toRank = new List<RankedCandidate>(candidates.Count);
            foreach (Evaluation candidate in candidates)
            {
                keys[candidate.Key] = candidate;
                toRank.Add(new RankedCandidate(
                    Key: candidate.Key,
                    DelayTicks: candidate.ShiftTicks,
                    Invert: candidate.Invert,
                    MarginOct: candidate.MarginOct,
                    WorstWidthOct: candidate.WorstWidthOct,
                    MedianWidthOct: candidate.MedianWidthOct,
                    MedianLossDb: candidate.MedianLossDb,
                    MedianDipDb: candidate.MedianDipDb,
                    MeetsDipLimit: candidate.MeetsDipLimit,
                    PowerSumDb: candidate.PowerSumDb));
            }

            var sorted = new List<Evaluation>(candidates.Count);
            foreach (RankedEntry entry in CandidateRanking.Rank(toRank))
            {
                if (keys.TryGetValue(entry.Candidate.Key, out Evaluation? candidate))
                {
                    sorted.Add(candidate);
                }
            }

            return sorted;
        }

        // One CENTRE per contiguous plateau, so a plateau never spends two of the Top-N places. A run [first..last] of
        // ticks that share a margin inside the same (polarity, level, rotation, all-pass) is replaced by the tick at its
        // centre. IsDistinct alone does not prevent this: it rejects only candidates within ONE reach of each other, while
        // a plateau of a gentle edge can run far longer than that, so its two ENDS would both pass as distinct and spend
        // two of the Top-N places on delays that deliver the same junction.
        //
        // The pass runs over what the Top-N can actually REACH: the IsDistinct selection is simulated on the current order
        // and each of its candidates is checked for a plateau that still holds a second entry in the order. A fixed window
        // over the first entries would miss the plateau that starts BELOW a dense cluster of near-reach discards — the
        // sharp peak of one frontier fills that window with ticks IsDistinct throws away, and the duplicate that matters
        // sits beyond it. Every collapse removes at least one entry from the order, so the loop terminates; a centre that
        // is NOT eligible collapses to the plateau's best ranked representative instead of aborting the pass, so a later
        // plateau is still recentred.
        int wanted = Math.Max(1, request.TopN);
        int passBudget = ordered.Count;
        for (int pass = 0; pass < passBudget; pass++)
        {
            var reachable = new List<Evaluation>(wanted);
            for (int i = 0; i < ordered.Count && reachable.Count < wanted; i++)
            {
                if (IsDistinct(ordered[i], reachable, reachTicks))
                {
                    reachable.Add(ordered[i]);
                }
            }

            // The first candidate the Top-N reaches whose contiguous plateau still holds a second entry in the order. The
            // run is walked with the solver's tolerance: an evaluated tick carries the margin the solver computed for it,
            // while the walk re-derives its neighbours from the delay alone, and the two differ in the last bits of a
            // double, so an exact equality would break the run at the candidate itself.
            Evaluation? duplicate = null;
            int first = 0;
            int last = 0;
            for (int i = 0; i < reachable.Count && duplicate is null; i++)
            {
                Evaluation candidate = reachable[i];
                if (!PlateauOf(candidate, maxShiftTicks, marginByFrontier[candidate.Frontier],
                        out int runFirst, out int runLast))
                {
                    continue;
                }

                int present = 0;
                foreach (Evaluation other in ordered)
                {
                    if (string.Equals(other.Frontier, candidate.Frontier, StringComparison.Ordinal) &&
                        other.ShiftTicks >= runFirst && other.ShiftTicks <= runLast)
                    {
                        present++;
                        if (present >= 2)
                        {
                            break;
                        }
                    }
                }

                if (present >= 2)
                {
                    duplicate = candidate;
                    first = runFirst;
                    last = runLast;
                }
            }

            if (duplicate is null)
            {
                break;
            }

            Func<int, double> marginAt = marginByFrontier[duplicate.Frontier];

            // The best ranked representative of the plateau already in the order: the centre must not worsen it, and it is
            // what the plateau keeps when the centre is not eligible.
            Evaluation bestInPlateau = duplicate;
            foreach (Evaluation candidate in ordered)
            {
                if (string.Equals(candidate.Frontier, duplicate.Frontier, StringComparison.Ordinal) &&
                    candidate.ShiftTicks >= first && candidate.ShiftTicks <= last)
                {
                    bestInPlateau = candidate;
                    break;
                }
            }

            int centre = first + (last - first) / 2;
            Evaluation middle = centre == bestInPlateau.ShiftTicks
                ? bestInPlateau
                : EvaluateCore(request, junction, centre, bestInPlateau.Level, bestInPlateau.Invert,
                        bestInPlateau.Rotation, bestInPlateau.AllPass)
                    with { MarginOct = marginAt(centre) };

            // The centre is eligible unless it WORSENS what already outranks the margin: the dip verdict (passing when the
            // edge failed is an improvement, not a worsening), the dip depth when both fail, and the power sum when the
            // junction is scored by it.
            bool eligible =
                (!bestInPlateau.MeetsDipLimit || middle.MeetsDipLimit) &&
                (bestInPlateau.MeetsDipLimit || middle.MeetsDipLimit || middle.MedianDipDb >= bestInPlateau.MedianDipDb) &&
                (!double.IsFinite(bestInPlateau.PowerSumDb) || middle.PowerSumDb >= bestInPlateau.PowerSumDb);

            // Replace the ENTIRE plateau — every candidate of that frontier whose tick falls in [first..last] — by its
            // centre, or by its best ranked representative when the centre is not eligible, so no other tick of the same
            // run can reach the Top-N through IsDistinct.
            Evaluation winner = eligible ? middle : bestInPlateau;
            var replanked = new List<Evaluation>(ordered.Count);
            replanked.Add(winner);
            foreach (Evaluation candidate in ordered)
            {
                bool inPlateau =
                    string.Equals(candidate.Frontier, duplicate.Frontier, StringComparison.Ordinal) &&
                    candidate.ShiftTicks >= first && candidate.ShiftTicks <= last;
                if (!inPlateau)
                {
                    replanked.Add(candidate);
                }
            }

            // Re-rank against everything else rather than forcing the centre to the front: a candidate of another frontier
            // with a larger margin — or a better near-tie break — must still win over the recentred one.
            ordered = ReRank(replanked);
        }

        var chosen = new List<Evaluation>(wanted);
        foreach (Evaluation evaluation in ordered)
        {
            if (IsDistinct(evaluation, chosen, reachTicks)) chosen.Add(evaluation);
            if (chosen.Count == wanted) break;
        }

        var top = new List<SubCandidate>(chosen.Count);
        for (int i = 0; i < chosen.Count; i++)
        {
            // The search read only what the ranking needs; a delivered candidate gets its full reading.
            Evaluation searched = chosen[i];
            Evaluation evaluation = EvaluateCore(request, junction, searched.ShiftTicks, searched.Level, searched.Invert,
                searched.Rotation, searched.AllPass) with { MarginOct = searched.MarginOct };
            var labels = new List<CycleSkip>();

            // The labels compare the candidate against the candidates ALREADY SELECTED above it in the delivered list — the
            // distinct ones, `chosen[0..i-1]` — never against the raw `ordered` list. `ordered` still holds the ticks a
            // plateau collapsed, the near-reach discards and the candidates below the Top-N, so labelling against it would
            // count a skip against a candidate the user never sees, and would repeat the same (cycles, direction) once for
            // each such entry. A candidate that leads the list carries no label at all (Req. 14.5).
            for (int betterIndex = 0; betterIndex < i; betterIndex++)
            {
                Evaluation better = chosen[betterIndex];

                // Each better candidate of the SAME polarity, against this one (Req. 14.5). The period is the MEASURED
                // acoustic crossing of the candidate being compared (the leader of the pair), not a fixed centre of the
                // class's window: a real cycle at 70 Hz lasts 14.29 ms, not the 8.5 ms the window's centre would give.
                if (better.Invert != evaluation.Invert)
                {
                    continue;
                }

                CycleSkip label = LabelCycleSkipAt(evaluation.ShiftMs - better.ShiftMs, better.CrossingHz);
                if (!label.IsCycleSkip)
                {
                    continue;
                }

                // One label per (number of cycles, direction): several better candidates a whole cycle away, or the same
                // candidate read twice through rounding, must not repeat the same sentence on the recommendation.
                bool duplicate = false;
                foreach (CycleSkip existing in labels)
                {
                    if (existing.Cycles == label.Cycles && existing.SubLate == label.SubLate)
                    {
                        duplicate = true;
                        break;
                    }
                }

                if (!duplicate)
                {
                    labels.Add(label);
                }
            }

            double tapeSigmas = double.NaN;
            double tapeDeltaCm = double.NaN;
            if (request.Tape is { } tape)
            {
                double predictedMs = tape.DistanceCm / DeviceGrid.SpeedOfSoundMetersPerSecond * 10.0;
                double deltaMs = evaluation.ShiftMs - predictedMs;
                tapeSigmas = Math.Abs(deltaMs) / tape.SigmaMs;
                tapeDeltaCm = deltaMs * DeviceGrid.SpeedOfSoundMetersPerSecond / 10.0;
            }

            top.Add(new SubCandidate(
                FrontShiftTicks: evaluation.ShiftTicks,
                FrontShiftMs: evaluation.ShiftMs,
                FrontShiftCm: grid.DelayCm(evaluation.ShiftTicks),
                SubInvert: evaluation.Invert,
                SubLevelDb: evaluation.Level,
                SubGainDb: evaluation.SubGainDb,
                FrontGainDb: evaluation.FrontGainDb,
                MarginOct: evaluation.MarginOct,
                WorstWidthOct: evaluation.WorstWidthOct,
                MedianWidthOct: evaluation.MedianWidthOct,
                WorstLossDb: evaluation.WorstLossDb,
                MedianLossDb: evaluation.MedianLossDb,
                MedianDipDb: evaluation.MedianDipDb,
                MeetsDipLimit: evaluation.MeetsDipLimit,
                RobustNullDb: evaluation.RobustNullDb,
                CrossingHz: evaluation.CrossingHz,
                ResidualGroupDelayMs: evaluation.ResidualGroupDelay.MedianMs,
                ResidualGroupDelayDispersionMs: evaluation.ResidualGroupDelay.DispersionMs,
                ResidualGroupDelayWorstMs: evaluation.ResidualGroupDelay.WorstMs,
                ResidualGroupDelayReason: evaluation.ResidualGroupDelay.Reason,
                ResidualGroupDelays: evaluation.ResidualGroupDelays,
                PowerSumDb: evaluation.PowerSumDb,
                Leak: evaluation.Leak,
                CycleSkips: Array.AsReadOnly(labels.ToArray()),
                TapeSigmas: tapeSigmas,
                TapeDeltaCm: tapeDeltaCm,
                RotationDegrees: evaluation.Rotation?.Degrees,
                RotationCostMs: evaluation.Rotation?.CostMs ?? 0.0,
                AllPass: evaluation.AllPass?.Setting,
                AllPassCostMs: evaluation.AllPass?.CostMs ?? 0.0,
                PredictedSumDb: evaluation.PredictedSumDb));
        }

        var warnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.SubsonicWarning))
        {
            // The forgotten-subsonic finding travels with the solution, so the user sees it where the junction is applied
            // (Req. 14.12).
            warnings.Add(request.SubsonicWarning);
        }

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

        if (request.Tape is { } prior && top.Count > 0)
        {
            // Only the FIRST candidate carries the warning: the message names "o delay recomendado", which is the one the
            // user would apply (Req. 14.9).
            SubCandidate recommended = top[0];
            if (recommended.TapeSigmas > JunctionConstants.TapeWarningSigmas)
            {
                warnings.Add(
                    $"O delay recomendado difere da trena em {PtBr.Number(recommended.TapeSigmas, 1)} σ " +
                    $"(Δd de {PtBr.Number(recommended.TapeDeltaCm, 1)} cm): confira as distâncias e a posição do microfone.");
            }

            _ = prior;
        }

        if (top.Count > 0 && top[0].Leak is { Leaks: true } leak)
        {
            warnings.Add(
                $"O sub vaza para a banda do midbass: {PtBr.Number(leak.PointDb, 1)} dB uma oitava acima do corte e " +
                $"{PtBr.Number(leak.WorstBandDb, 1)} dB no pior bin, em {PtBr.Number(leak.AnchorHz)} Hz. " +
                "Reveja o passa-baixas do sub.");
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
    /// worst side deciding. The Margin is read from the evaluated neighbourhood around <paramref name="frontShiftTicks"/>,
    /// so the fine-tune view reports the same Margin the solver's ranking used (Req. 13.3). The fine-tune tool calls this,
    /// so the two views cannot disagree.
    /// </summary>
    /// <param name="request">The junction's request.</param>
    /// <param name="frontShiftTicks">The front's delay, in device ticks.</param>
    /// <param name="subInvert">The subwoofer's polarity is inverted.</param>
    /// <param name="subLevelDb">The subwoofer's level relative to the front, in dB.</param>
    /// <param name="rotation">The rotation dialled on the subwoofer; null for none.</param>
    /// <param name="allPass">The all-pass dialled on the subwoofer; null for none. A delivered candidate that carries one must
    /// be re-read WITH it, or the re-read describes a different chain than the one being delivered (Req. 15.4).</param>
    /// <param name="displayPointId">The point whose predicted sum the caller plots; null keeps the worst-width point, which
    /// is what the ranking reads. The metrics stay worst-case over every point either way (Req. 22.4).</param>
    /// <exception cref="ArgumentNullException">The request or one of its parts is null.</exception>
    /// <exception cref="ArgumentException">The request dials a rotation without a verified law, or an all-pass the profile
    /// does not offer (Req. 12.7).</exception>
    public static JunctionScore EvaluateAt(
        SubSolveRequest request, int frontShiftTicks, bool subInvert, double subLevelDb, RotationChoice? rotation,
        AllPassChoice? allPass = null, string? displayPointId = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        // A rotation or an all-pass is only simulated when the profile's lane is verified: the search refuses an unverified
        // rotation, and the exact evaluation must refuse the same thing instead of predicting it at an assumed angle
        // (Req. 12.7).
        if (rotation is not null && !PhaseControlPolicy.CanProposeRotation(request.Profile))
        {
            throw new ArgumentException(
                "A rotação de fase exige uma lei de rotação verificada no perfil (Req. 12.7).", nameof(rotation));
        }

        if (allPass is not null && !PhaseControlPolicy.CanProposeAllPass(request.Profile))
        {
            throw new ArgumentException(
                "O all-pass exige uma lei de all-pass verificada no perfil (Req. 12.7).", nameof(allPass));
        }

        JunctionClass junction = request.JunctionClass ?? JunctionClass.Bass;
        DeviceGrid grid = request.Profile.Grid;
        int reachTicks = Math.Max(1, CrossoverPlanner.ReachTicks(junction.ReachMs, grid.DelayStepMs));

        // The neighbourhood the Margin needs: every tick within the reach, evaluated, so the reported Margin is the
        // smallest width among the candidates that actually compete with this one (Req. 13.3). Without it a coarse
        // candidate with no neighbour evaluated would keep its own width as its Margin.
        var neighbourhood = new List<Evaluation>();
        int largestInternalTicks = Math.Max(0, grid.ToDelayTicks(request.Front.LargestInternalDelayMs));
        int maxShiftTicks = grid.MaxDelayTicks - largestInternalTicks;
        if (request.Front.LargestInternalDelayMs > grid.MaxDelayMs || frontShiftTicks < 0 || frontShiftTicks > maxShiftTicks)
        {
            throw new ArgumentOutOfRangeException(nameof(frontShiftTicks), "O deslocamento do bloco frontal excede a grade de delay do perfil.");
        }
        int low = Math.Max(0, frontShiftTicks - reachTicks);
        int high = Math.Min(maxShiftTicks, frontShiftTicks + reachTicks);
        var filterResponses = new FilterResponses();
        for (int shift = low; shift <= high; shift++)
        {
            // Only the width of a neighbour is read.
            neighbourhood.Add(EvaluateCore(
                request, junction, shift, subLevelDb, subInvert, rotation, allPass, search: filterResponses));
        }

        Evaluation centre = EvaluateCore(
            request, junction, frontShiftTicks, subLevelDb, subInvert, rotation, allPass, displayPointId);
        double margin = centre.WorstWidthOct;
        foreach (Evaluation other in neighbourhood)
        {
            if (other.WorstWidthOct < margin)
            {
                margin = other.WorstWidthOct;
            }
        }

        return ScoreOf(centre, margin);
    }

    private static JunctionScore ScoreOf(Evaluation centre, double margin) => new(
        margin,
        centre.WorstWidthOct,
        centre.MedianWidthOct,
        centre.WorstLossDb,
        centre.MedianLossDb,
        centre.MedianDipDb,
        centre.MeetsDipLimit,
        centre.RobustNullDb,
        centre.CrossingHz,
        centre.PredictedSumDb,
        centre.PowerSumDb);

    /// <summary>
    /// Scores many delays of one request with everything else neutral (N05). The shifts are RELATIVE, so they may be
    /// negative and no device ceiling applies here: the caller checks the delays it will dial. Each tick is evaluated once
    /// and shared by the Margins that need it.
    /// </summary>
    /// <param name="request">The junction's request.</param>
    /// <param name="shifts">The relative delays of the upper way, in device ticks.</param>
    /// <param name="neighbourStep">The spacing of the neighbours a Margin reads, in ticks; 1 is exact.</param>
    internal static IReadOnlyList<JunctionScore> ScoreDelays(
        SubSolveRequest request, IReadOnlyList<int> shifts, int neighbourStep)
    {
        JunctionClass junction = request.JunctionClass ?? JunctionClass.Bass;
        int reach = Math.Max(1, CrossoverPlanner.ReachTicks(junction.ReachMs, request.Profile.Grid.DelayStepMs));
        var evaluated = new Dictionary<int, Evaluation>();
        var scores = new JunctionScore[shifts.Count];
        for (int i = 0; i < scores.Length; i++)
        {
            Evaluation centre = At(shifts[i]);
            double margin = centre.WorstWidthOct;
            for (int offset = neighbourStep; offset <= reach; offset += neighbourStep)
            {
                margin = Math.Min(margin, Math.Min(
                    At(shifts[i] - offset).WorstWidthOct, At(shifts[i] + offset).WorstWidthOct));
            }

            scores[i] = ScoreOf(centre, margin);
        }

        return scores;

        Evaluation At(int shift)
        {
            if (!evaluated.TryGetValue(shift, out Evaluation? found))
            {
                found = EvaluateCore(request, junction, shift, 0.0, false, null, null);
                evaluated[shift] = found;
            }

            return found;
        }
    }

    /// <summary>
    /// The chains a candidate dials, resolved exactly as <see cref="SimulateSides"/> applies them (T29): the subwoofer's
    /// chain and each side's own midbass chain, with that side's declared delay added to the candidate's common shift and
    /// that side's own crossover. The dual-engine review serializes THESE chains, so the Python bench multiplies the same
    /// factors the C# engine does instead of re-deriving them from the request.
    /// </summary>
    /// <param name="request">The junction's request.</param>
    /// <param name="junction">The junction's class.</param>
    /// <param name="shiftMs">The front's shift relative to the sub, in ms.</param>
    /// <param name="subGainDb">The subwoofer's physical gain, in dB.</param>
    /// <param name="frontGainDb">The front's physical gain, in dB.</param>
    /// <param name="invert">The subwoofer's polarity is inverted.</param>
    /// <param name="rotation">The rotation dialled on the subwoofer; null for none.</param>
    /// <param name="allPass">The all-pass dialled on the subwoofer; null for none.</param>
    /// <exception cref="ArgumentNullException">The request or one of its parts is null.</exception>
    public static (ChannelChain Sub, ChannelChain Left, ChannelChain Right) ChainsFor(
        SubSolveRequest request,
        JunctionClass junction,
        double shiftMs,
        double subGainDb,
        double frontGainDb,
        bool invert,
        RotationChoice? rotation,
        AllPassChoice? allPass)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(junction);

        var subChain = new ChannelChain(
            HighPass: request.Filters.SubHighPass,
            LowPass: request.Filters.SubLowPass,
            Invert: invert,
            GainDb: subGainDb,
            DelayMs: 0.0,
            RotationDegrees: rotation?.Degrees,
            RotationReferenceHz: RotationReferenceOf(request, junction),
            AllPass: allPass?.Setting);

        return (subChain,
            MidbassChain(request, request.Left, shiftMs, frontGainDb),
            MidbassChain(request, request.Right, shiftMs, frontGainDb));
    }

    // The side's own midbass channel dials its own filters; the request's are the shared fallback. Replicating one side's
    // chain on the other would predict a junction the car does not have (Req. 14.1, 14.6).
    private static ChannelChain MidbassChain(
        SubSolveRequest request, JunctionSide side, double shiftMs, double frontGainDb)
    {
        MidbassFilters midbassFilters = side.Filters
            ?? new MidbassFilters(request.Filters.MidbassHighPass, request.Filters.MidbassLowPass);
        return new ChannelChain(
            HighPass: midbassFilters.HighPass,
            LowPass: midbassFilters.LowPass,
            GainDb: frontGainDb,
            DelayMs: shiftMs + side.SideDelayMs);
    }

    /// <summary>
    /// One physical point's reading of a candidate (T29): the metrics the junction reads there, and the summed response
    /// itself, so a second engine can be compared point by point instead of only through the worst-case aggregate.
    /// </summary>
    /// <param name="Side">The side as the user reads it: "esquerdo" or "direito".</param>
    /// <param name="PointId">The microphone point.</param>
    /// <param name="CrossingHz">The measured acoustic crossing the metrics read, in Hz; NaN when the ways do not cross.</param>
    /// <param name="WidthOct">The Largura_30 at this point, in octaves.</param>
    /// <param name="LossDb">The Perda_de_Soma at this point, in dB.</param>
    /// <param name="DipDb">The Vale at this point, in dB.</param>
    /// <param name="RobustNullDb">The Nulo_Robusto at this point, in dB; NaN when unavailable.</param>
    /// <param name="ResidualGroupDelayMs">The residual group delay at this point, in ms; NaN when the phase does not
    /// support an estimate.</param>
    /// <param name="SumDb">The summed response's magnitude, in dB, on the class's grid; null where the sum has no reading.</param>
    /// <param name="SumPhaseDeg">The summed response's phase, in degrees, on the class's grid; null where it has none.</param>
    public sealed record PointJunctionReading(
        string Side,
        string PointId,
        double CrossingHz,
        double WidthOct,
        double LossDb,
        double DipDb,
        double RobustNullDb,
        double ResidualGroupDelayMs,
        IReadOnlyList<double?> SumDb,
        IReadOnlyList<double?> SumPhaseDeg);

    /// <summary>
    /// Reads one candidate at every physical point (T29): the same chains, the same common crossing column and the same
    /// metrics <see cref="EvaluateCore"/> aggregates, reported per point instead of reduced to the worst case. The
    /// dual-engine review compares this reading against the Python bench's, so a divergence is located at the seat it
    /// happens at.
    /// </summary>
    /// <param name="request">The junction's request.</param>
    /// <param name="frontShiftTicks">The front's delay, in device ticks.</param>
    /// <param name="subInvert">The subwoofer's polarity is inverted.</param>
    /// <param name="subLevelDb">The subwoofer's level relative to the front, in dB.</param>
    /// <param name="rotation">The rotation dialled on the subwoofer; null for none.</param>
    /// <param name="allPass">The all-pass dialled on the subwoofer; null for none.</param>
    /// <exception cref="ArgumentNullException">The request or one of its parts is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The shift is outside the profile's grid.</exception>
    public static IReadOnlyList<PointJunctionReading> ReadPoints(
        SubSolveRequest request,
        int frontShiftTicks,
        bool subInvert,
        double subLevelDb,
        RotationChoice? rotation = null,
        AllPassChoice? allPass = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        JunctionClass junction = request.JunctionClass ?? JunctionClass.Bass;
        DeviceGrid grid = request.Profile.Grid;
        int largestInternalTicks = Math.Max(0, grid.ToDelayTicks(request.Front.LargestInternalDelayMs));
        int maxShiftTicks = grid.MaxDelayTicks - largestInternalTicks;
        if (frontShiftTicks < 0 || frontShiftTicks > maxShiftTicks)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frontShiftTicks), "O deslocamento do bloco frontal excede a grade de delay do perfil.");
        }

        double shiftMs = grid.DelayMs(frontShiftTicks);
        (double subGainDb, double frontGainDb) = RealizableGains(subLevelDb, request.Filters.SubLevelHighDb, grid);
        SimulatedSide[] sides = SimulateSides(
            request, junction, shiftMs, subGainDb, frontGainDb, subInvert, rotation, allPass);
        int commonColumn = CommonCrossingColumn(sides, junction);

        var readings = new List<PointJunctionReading>(request.Left.Points.Count + request.Right.Points.Count);
        for (int s = 0; s < sides.Length; s++)
        {
            string sideName = s == 0 ? "esquerdo" : "direito";
            foreach (SimulatedPoint point in sides[s].Points)
            {
                PointSpectrum sum = JunctionReader.Sum(point.Sub, point.Mid);
                var sumDb = new double?[sum.Count];
                var sumPhase = new double?[sum.Count];
                for (int i = 0; i < sum.Count; i++)
                {
                    if (sum.Values[i] is { } value && double.IsFinite(value.Real) && double.IsFinite(value.Imaginary))
                    {
                        double magnitude = value.Magnitude;
                        sumDb[i] = magnitude > 0.0 ? 20.0 * Math.Log10(magnitude) : JunctionConstants.SumLossFloorDb;
                        sumPhase[i] = value.Phase * 180.0 / Math.PI;
                    }
                }

                if (commonColumn < 0)
                {
                    readings.Add(new PointJunctionReading(
                        sideName, point.PointId, double.NaN, 0.0, JunctionConstants.SumLossFloorDb,
                        JunctionConstants.SumLossFloorDb, double.NaN, double.NaN,
                        Array.AsReadOnly(sumDb), Array.AsReadOnly(sumPhase)));
                    continue;
                }

                double fx = point.Sub.FrequenciesHz[commonColumn];
                Complex[] a = ToArray(point.Sub);
                Complex[] b = ToArray(point.Mid);
                Complex?[] nullableA = ToNullableValues(point.Sub);
                Complex?[] nullableB = ToNullableValues(point.Mid);

                readings.Add(new PointJunctionReading(
                    sideName,
                    point.PointId,
                    fx,
                    JunctionMetrics.Width30Oct(a, b, commonColumn),
                    JunctionMetrics.SumLossDb(nullableA, nullableB, point.Sub.FrequenciesHz, fx),
                    JunctionMetrics.DipDb(
                        ToNullableValues(sum), sum.FrequenciesHz,
                        TargetOn(sum, request.TargetDb, request.TargetFrequenciesHz), junction),
                    JunctionMetrics.RobustWorstNullDb(
                        nullableA, nullableB, point.Sub.FrequenciesHz,
                        (junction.CrossingWindow.Lo, junction.CrossingWindow.Hi)),
                    JunctionMetrics.ResidualGroupDelayMs(
                        a, b, point.Sub.FrequenciesHz, (junction.CrossingWindow.Lo, junction.CrossingWindow.Hi)).MedianMs,
                    Array.AsReadOnly(sumDb),
                    Array.AsReadOnly(sumPhase)));
            }
        }

        return Array.AsReadOnly(readings.ToArray());
    }

    private static SimulatedSide[] SimulateSides(
        SubSolveRequest request, JunctionClass junction, double shiftMs, double subGainDb, double frontGainDb,
        bool invert, RotationChoice? rotation, AllPassChoice? allPass, FilterResponses? search = null)
    {
        int processorRate = request.Profile.Grid.ProcessorSampleRateHz;
        IPhaseRotationLaw law = ChainSimulator.LawFor(request.Profile);
        double besselScale = ChainSimulator.BesselCornerScaleOf(request.Profile);
        (ChannelChain subChain, ChannelChain leftChain, ChannelChain rightChain) =
            ChainsFor(request, junction, shiftMs, subGainDb, frontGainDb, invert, rotation, allPass);

        // Each side keeps its simulated spectra by canonical point id: the residual group delay, the power sum and the leak
        // all read them, and none re-simulates a chain that was already built.
        var sides = new SimulatedSide[2];
        for (int s = 0; s < 2; s++)
        {
            JunctionSide side = s == 0 ? request.Left : request.Right;
            ChannelChain midbassChain = s == 0 ? leftChain : rightChain;

            var simulated = new List<SimulatedPoint>(side.Points.Count);
            foreach (JunctionPoint point in side.Points)
            {
                PointSpectrum sub = Simulate(point.Sub.Spectrum, subChain);
                PointSpectrum mid = Simulate(point.Midbass.Spectrum, midbassChain);
                simulated.Add(new SimulatedPoint(point.PointId, sub, mid));
            }

            sides[s] = new SimulatedSide(side, simulated);
        }

        return sides;

        // With a cache, the same product as ChainSimulator.Simulate in the same order (the delay is its last factor), so
        // the values are the same to the last bit.
        PointSpectrum Simulate(PointSpectrum plant, ChannelChain chain)
        {
            if (search is null)
            {
                return ChainSimulator.Simulate(plant, chain, processorRate, law, besselScale);
            }

            Complex[] filters = search.GetOrAdd((chain with { DelayMs = 0.0 }, plant.FrequenciesHz), key =>
            {
                Func<double, Complex> response = ChainSimulator.Response(key.Chain, processorRate, law, besselScale);
                var values = new Complex[key.FrequenciesHz.Count];
                for (int i = 0; i < values.Length; i++)
                {
                    values[i] = response(key.FrequenciesHz[i]);
                }

                return values;
            });
            var simulated = new Complex?[plant.Count];
            for (int i = 0; i < simulated.Length; i++)
            {
                if (plant.Values[i] is not { } value)
                {
                    continue;
                }

                Complex response = filters[i];
                if (chain.DelayMs != 0.0)
                {
                    response *= Complex.FromPolarCoordinates(1.0, -Math.Tau * plant.FrequenciesHz[i] * chain.DelayMs / 1000.0);
                }

                simulated[i] = value * response;
            }

            return new PointSpectrum(plant.FrequenciesHz, Array.AsReadOnly(simulated), plant.SampleRateHz);
        }
    }

    // Each chain's filter response without its delay, per frequency grid.
    private sealed class FilterResponses
        : System.Collections.Concurrent.ConcurrentDictionary<(ChannelChain Chain, IReadOnlyList<double> FrequenciesHz), Complex[]>
    {
    }

    private static Evaluation EvaluateCore(
        SubSolveRequest request,
        JunctionClass junction,
        int shiftTicks,
        double level,
        bool invert,
        RotationChoice? rotation,
        AllPassChoice? allPass,
        string? displayPointId = null,
        FilterResponses? search = null)
    {
        // During the search only what the ranking compares is read; the robust null, the group delay, the leak and the
        // plotted sum are the delivered candidates' and are left empty here.
        bool rankingOnly = search is not null;
        DeviceGrid grid = request.Profile.Grid;
        double shiftMs = grid.DelayMs(shiftTicks);
        (double subGainDb, double frontGainDb) = RealizableGains(level, request.Filters.SubLevelHighDb, grid);
        SimulatedSide[] sides = SimulateSides(
            request, junction, shiftMs, subGainDb, frontGainDb, invert, rotation, allPass, search);

        var widths = new List<double>(request.Left.Points.Count + request.Right.Points.Count);
        var losses = new List<double>(widths.Capacity);
        var dips = new List<double>(widths.Capacity);
        var nulls = new List<double>(widths.Capacity);
        var crossingHzValues = new List<double>(widths.Capacity);
        IReadOnlyList<CurveValue> predicted = Array.Empty<CurveValue>();
        double predictedWorst = double.PositiveInfinity;

        // ONE crossing column for every point and both sides: the design reads the crossing on the RMS magnitude across
        // the points, so a pair that crosses at slightly different frequencies at each microphone still has a single fx
        // the width, the loss, the null and the power sum all read (Req. 13.1). Reading a column per point (and taking
        // their median afterwards) made the metrics of a candidate describe different frequencies at different seats.
        int commonColumn = CommonCrossingColumn(sides, junction);
        foreach (SimulatedSide side in sides)
        {
            foreach (SimulatedPoint point in side.Points)
            {
                if (commonColumn < 0)
                {
                    // No crossing anywhere in the window: the two ways do not meet, so the pair is a bad candidate. The
                    // values are the WORST physical ones the metrics can take — never 0 dB of loss, which is the best
                    // score the ranking could give — so no aggregation step can turn an unmatched pair into a winner.
                    widths.Add(0.0);
                    losses.Add(JunctionConstants.SumLossFloorDb);
                    dips.Add(JunctionConstants.SumLossFloorDb);
                    nulls.Add(double.NaN);
                    crossingHzValues.Add(double.NaN);
                    continue;
                }

                double fx = point.Sub.FrequenciesHz[commonColumn];
                Complex[] a = ToArray(point.Sub);
                Complex[] b = ToArray(point.Mid);

                // The nullable pair, so the metrics see a bin the capture has nothing at as "no reading" instead of a zero
                // that sums and divides like a real one. The width keeps the dense pair, because a zero has no phase and the
                // walk stops there anyway.
                Complex?[] nullableA = ToNullableValues(point.Sub);
                Complex?[] nullableB = ToNullableValues(point.Mid);

                double width = JunctionMetrics.Width30Oct(a, b, commonColumn);
                double loss = JunctionMetrics.SumLossDb(nullableA, nullableB, point.Sub.FrequenciesHz, fx);

                PointSpectrum sum = JunctionReader.Sum(point.Sub, point.Mid);
                double dip = JunctionMetrics.DipDb(
                    ToNullableValues(sum), sum.FrequenciesHz,
                    TargetOn(sum, request.TargetDb, request.TargetFrequenciesHz), junction);

                // The robust null is measured for every point, on the same pair the width and the loss read (Req. 13.10).
                double robust = rankingOnly ? double.NaN : JunctionMetrics.RobustWorstNullDb(
                    nullableA, nullableB, point.Sub.FrequenciesHz, (junction.CrossingWindow.Lo, junction.CrossingWindow.Hi));

                widths.Add(width);
                losses.Add(loss);
                dips.Add(dip);
                nulls.Add(robust);
                crossingHzValues.Add(fx);

                // The curve the caller PLOTS is the point it asked for: with p1 selected and p5 carrying the worst width,
                // the view must show p1's sum, or the user reads one seat's curve under another seat's name. The metrics
                // below stay worst-case over every point, which is what the ranking and the sheet's limits read.
                if (rankingOnly)
                {
                    continue;
                }

                if (displayPointId is { } wanted)
                {
                    if (string.Equals(point.PointId, wanted, StringComparison.Ordinal))
                    {
                        predicted = PredictedSumOf(sum);
                    }
                }
                else if (width < predictedWorst)
                {
                    predictedWorst = width;
                    predicted = PredictedSumOf(sum);
                }
            }
        }

        if (predicted.Count == 0 && !rankingOnly)
        {
            // Even a crossingless candidate gets a sum so the fine-tune view can plot something — and it is the requested
            // point's sum when the caller named one, for the same reason the crossing case is: the curve must belong to
            // the seat the user selected.
            SimulatedPoint? point = null;
            if (displayPointId is { } wanted)
            {
                foreach (SimulatedSide side in sides)
                {
                    foreach (SimulatedPoint candidate in side.Points)
                    {
                        if (string.Equals(candidate.PointId, wanted, StringComparison.Ordinal))
                        {
                            point = candidate;
                            break;
                        }
                    }

                    if (point is not null)
                    {
                        break;
                    }
                }
            }

            point ??= sides[0].Points.Count > 0 ? sides[0].Points[0]
                : sides[1].Points.Count > 0 ? sides[1].Points[0]
                : null;
            if (point is not null)
            {
                predicted = PredictedSumOf(JunctionReader.Sum(point.Sub, point.Mid));
            }
        }

        // The crossing the cycle labels and the power sum read: the measured acoustic one, never the class's centre. When
        // the pairs cross at different frequencies the median decides.
        double crossingHz = Median(crossingHzValues);
        double[] frequencies = GridOf(junction);

        // The worst side's residual group delay (Req. 13.16), read over every point of that side.
        var sideGroupDelay = new ResidualGroupDelay[2];
        for (int s = 0; s < 2; s++)
        {
            if (rankingOnly)
            {
                sideGroupDelay[s] = ResidualGroupDelay.Unavailable(string.Empty);
                continue;
            }

            var pairs = new List<(Complex[] Lower, Complex[] Upper)>(sides[s].Points.Count);
            foreach (SimulatedPoint point in sides[s].Points)
            {
                pairs.Add((ToArray(point.Sub), ToArray(point.Mid)));
            }

            sideGroupDelay[s] = JunctionMetrics.ResidualGroupDelayMs(
                pairs, frequencies, (junction.CrossingWindow.Lo, junction.CrossingWindow.Hi));
        }

        double powerSum = double.NaN;
        if (junction.PowerSum && double.IsFinite(crossingHz))
        {
            // Scored by the coherent power sum: the worst ear group decides (Req. 13.11). The simulated midbass ALREADY
            // carries the candidate's shift (it was dialled into its chain), so the power sum applies no delay of its own:
            // passing shiftMs here would delay a way that is already delayed, scoring a junction nobody dialled.
            powerSum = JunctionMetrics.WorstGroupPowerSumDb(EarGroups(sides), frequencies, 0.0, crossingHz);
        }

        LeakReading? leak = junction.PowerSum || rankingOnly
            ? null
            : ReadLeak(sides, junction, crossingHz);

        double medianDip = Median(dips);
        return new Evaluation(
            ShiftTicks: shiftTicks,
            ShiftMs: shiftMs,
            Level: level,
            SubGainDb: subGainDb,
            FrontGainDb: frontGainDb,
            Invert: invert,
            Rotation: rotation,
            AllPass: allPass,
            WorstWidthOct: MinimumOrZero(widths),
            MedianWidthOct: Median(widths),
            WorstLossDb: MinimumOrFloor(losses),
            MedianLossDb: Median(losses),
            MedianDipDb: medianDip,
            WorstDipDb: MinimumOrFloor(dips),
            MeetsDipLimit: medianDip >= JunctionConstants.DipLimitDb,
            RobustNullDb: MinimumFiniteOrNaN(nulls),
            CrossingHz: crossingHz,
            ResidualGroupDelay: WorstSide(sideGroupDelay),
            ResidualGroupDelays: Array.AsReadOnly(new[]
            {
                SideGroupDelay.Of("esquerdo", sideGroupDelay[0]),
                SideGroupDelay.Of("direito", sideGroupDelay[1])
            }),
            PowerSumDb: powerSum,
            Leak: leak,
            PredictedSumDb: predicted);
    }

    // The ONE crossing column every point of both sides reads (Req. 13.1): the difference of the RMS magnitudes across
    // the points, in dB, descending through zero inside the class's crossing window. The RMS is taken per frequency over
    // every point of both sides, so a pair that crosses at a slightly different frequency at each microphone still has a
    // single column the width, the loss, the null and the power sum share. −1 when the ways never cross in the window.
    private static int CommonCrossingColumn(SimulatedSide[] sides, JunctionClass junction)
    {
        PointSpectrum? template = null;
        foreach (SimulatedSide side in sides)
        {
            if (side.Points.Count > 0)
            {
                template = side.Points[0].Sub;
                break;
            }
        }

        if (template is null || template.Count == 0)
        {
            return -1;
        }

        int count = template.Count;
        var lower = new double[count];
        var upper = new double[count];
        var pairCounts = new int[count];
        var lowerPower = new double[count];
        var upperPower = new double[count];
        for (int s = 0; s < sides.Length; s++)
        {
            foreach (SimulatedPoint point in sides[s].Points)
            {
                for (int i = 0; i < count && i < point.Sub.Count && i < point.Mid.Count; i++)
                {
                    if (point.Sub.Values[i] is not { } sub || point.Mid.Values[i] is not { } mid)
                    {
                        continue;
                    }

                    double subPower = sub.Magnitude * sub.Magnitude;
                    double midPower = mid.Magnitude * mid.Magnitude;
                    if (double.IsFinite(subPower) && double.IsFinite(midPower))
                    {
                        lowerPower[i] += subPower;
                        upperPower[i] += midPower;
                        pairCounts[i]++;
                    }
                }
            }
        }

        for (int i = 0; i < count; i++)
        {
            lower[i] = pairCounts[i] > 0 && lowerPower[i] > 0.0 ? 10.0 * Math.Log10(lowerPower[i] / pairCounts[i]) : double.NaN;
            upper[i] = pairCounts[i] > 0 && upperPower[i] > 0.0 ? 10.0 * Math.Log10(upperPower[i] / pairCounts[i]) : double.NaN;
        }

        // The band of the crossing window, on the same spectrum the magnitudes were read from.
        int first = -1;
        int last = -1;
        for (int i = 0; i < count; i++)
        {
            double hz = template.FrequenciesHz[i];
            if (hz < junction.CrossingWindow.Lo || hz > junction.CrossingWindow.Hi)
            {
                continue;
            }

            if (first < 0)
            {
                first = i;
            }

            last = i;
        }

        if (first < 0)
        {
            return -1;
        }

        return JunctionMetrics.CrossingIndex(lower, upper, first, last) ?? -1;
    }

    // The worst side's residual group delay: the reading with the largest magnitude, so a side that lags behind decides.
    private static ResidualGroupDelay WorstSide(ResidualGroupDelay[] readings)
    {
        ResidualGroupDelay worst = ResidualGroupDelay.Unavailable(
            "A fase não sustenta a estimativa do atraso de grupo residual.");
        double worstMagnitude = double.NegativeInfinity;
        foreach (ResidualGroupDelay reading in readings)
        {
            if (!reading.IsAvailable || !(reading.WorstMs > worstMagnitude))
            {
                continue;
            }

            worstMagnitude = reading.WorstMs;
            worst = reading;
        }

        return worst;
    }

    // The three ear groups of Req. 13.11 — left (p2–p4), right (p6–p8) and central (p1, p5, p9) — built from the canonical
    // point ids the captures carry, keeping BOTH the side and the point: two sides may hold a capture at the same physical
    // point (the left and the right midbass both measured at p1), and a dictionary keyed by the point alone would let one
    // overwrite the other — hiding a point from the group that has to decide the worst sum. A group with no point is
    // empty, and the worst group is taken over the groups that have one.
    private static IReadOnlyList<PowerSumGroup> EarGroups(SimulatedSide[] sides)
    {
        var entries = new List<(string Canonical, SimulatedPoint Point)>();
        foreach (SimulatedSide side in sides)
        {
            foreach (SimulatedPoint point in side.Points)
            {
                if (WizardPoints.TryCanonical(point.PointId, out string canonical))
                {
                    entries.Add((canonical, point));
                }
            }
        }

        return Array.AsReadOnly(new[]
        {
            GroupOf("esquerdo", new[] { "p2", "p3", "p4" }, entries),
            GroupOf("direito", new[] { "p6", "p7", "p8" }, entries),
            GroupOf("central", new[] { "p1", "p5", "p9" }, entries)
        });
    }

    private static PowerSumGroup GroupOf(
        string name, string[] members, List<(string Canonical, SimulatedPoint Point)> entries)
    {
        var lower = new List<Complex?[]>(entries.Count);
        var upper = new List<Complex?[]>(entries.Count);
        foreach (string member in members)
        {
            foreach ((string canonical, SimulatedPoint point) in entries)
            {
                if (!string.Equals(canonical, member, StringComparison.Ordinal))
                {
                    continue;
                }

                lower.Add(ToNullable(point.Sub.Values));
                upper.Add(ToNullable(point.Mid.Values));
            }
        }

        return new PowerSumGroup(name, Array.AsReadOnly(lower.ToArray()), Array.AsReadOnly(upper.ToArray()));
    }

    // The sub's leak into the midbass's band (Req. 15), read by the ONE shared reader the diagnosis uses too, so the two
    // can never disagree about the order of the aggregation: the difference per PHYSICAL POINT, then each side's spatial
    // median, then the WORST side. Reducing each way to a median before subtracting computes a different quantity.
    private static LeakReading ReadLeak(SimulatedSide[] sides, JunctionClass junction, double measuredCrossingHz)
    {
        var perSide = new IReadOnlyList<LeakPoint>[sides.Length];
        for (int s = 0; s < sides.Length; s++)
        {
            IReadOnlyList<SimulatedPoint> points = sides[s].Points;
            var pairs = new LeakPoint[points.Count];
            for (int i = 0; i < pairs.Length; i++)
            {
                pairs[i] = new LeakPoint(points[i].Sub, points[i].Mid);
            }

            perSide[s] = pairs;
        }

        return SubLeakReader.Read(perSide, junction, measuredCrossingHz);
    }

    // The contiguous run [first..last] of ticks that keep `candidate`'s margin in its frontier; false when the run holds
    // no tick besides the candidate itself, so there is no plateau to collapse.
    private static bool PlateauOf(
        Evaluation candidate, int maxShiftTicks, Func<int, double> marginAt, out int first, out int last)
    {
        double margin = candidate.MarginOct;
        first = candidate.ShiftTicks;
        last = first;
        if (!double.IsFinite(margin))
        {
            return false;
        }

        bool SameMargin(double value) => double.IsFinite(value) && Math.Abs(value - margin) <= PlateauToleranceOct;
        while (first > 0 && SameMargin(marginAt(first - 1))) first--;
        while (last < maxShiftTicks && SameMargin(marginAt(last + 1))) last++;

        return first != last;
    }

    // One simulated point: its canonical id and the two ways' responses after the candidate's chain.
    private sealed record SimulatedPoint(string PointId, PointSpectrum Sub, PointSpectrum Mid);

    // One side's simulated points, with the side itself (its own front delay).
    private sealed record SimulatedSide(JunctionSide Side, IReadOnlyList<SimulatedPoint> Points);

    // The relative level the search dials and the gains the device physically takes. A positive relative level (the sub
    // louder than the front) is realized by cutting the front when the sub cannot be boosted past its own ceiling: the
    // pair (sub, front) keeps the same difference, so the junction's sum is unchanged (Req. 14.1, 14.6).
    public static (double SubGainDb, double FrontGainDb) RealizableGains(
        double relativeLevelDb, double subLevelHighDb, DeviceGrid grid)
    {
        double subCeiling = Math.Min(subLevelHighDb, grid.Gain.MaxDb);
        if (relativeLevelDb <= subCeiling)
        {
            return (grid.QuantizeGainDb(relativeLevelDb), 0.0);
        }

        // Above the sub's ceiling the front is cut by the excess: the sub stays at its ceiling and the front comes down.
        double excess = relativeLevelDb - subCeiling;
        return (grid.QuantizeGainDb(subCeiling), grid.QuantizeGainDb(-excess));
    }

    private static IReadOnlyList<double> Levels(SubFilters filters, DeviceGrid grid)
    {
        // The design's whole grid, −6…+12 dB by 2 (Req. 14.1). The levels are the RELATIVE levels of the search: the grid
        // of the device's absolute gain must never shorten or quantize them, because a level the sub cannot dial on its own
        // is realized by cutting the front (see RealizableGains). Quantizing here would erase every positive level on a
        // cut-only device.
        var levels = new List<double>();
        for (double level = JunctionConstants.SubLevelLowDb;
             level <= JunctionConstants.SubLevelHighDb + 1e-9;
             level += JunctionConstants.SubLevelStepDb)
        {
            if (!levels.Contains(level))
            {
                levels.Add(level);
            }
        }

        if (levels.Count == 0)
        {
            levels.Add(0.0);
        }

        _ = filters;
        _ = grid;
        return levels;
    }

    internal static double RotationReferenceOf(SubSolveRequest request, JunctionClass junction) =>
        request.Filters.SubLowPass?.FrequencyHz ?? request.Filters.SubHighPass?.FrequencyHz ?? junction.CrossingWindow.Lo;

    private static bool IsDistinct(Evaluation candidate, List<Evaluation> chosen, int reachTicks)
    {
        foreach (Evaluation other in chosen)
        {
            bool samePolarity = other.Invert == candidate.Invert;
            bool sameLevel = Math.Abs(other.Level - candidate.Level) < 1e-9;
            bool sameRotation = Math.Abs((other.Rotation?.Degrees ?? 0.0) - (candidate.Rotation?.Degrees ?? 0.0)) < 1e-9;
            bool sameAllPass = Math.Abs(
                (other.AllPass?.Setting.FrequencyHz ?? 0.0) - (candidate.AllPass?.Setting.FrequencyHz ?? 0.0)) < 1e-9;
            bool nearDelay = Math.Abs(other.ShiftTicks - candidate.ShiftTicks) <= reachTicks;
            if (samePolarity && sameLevel && sameRotation && sameAllPass && nearDelay)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The Salto_de_Ciclo rule (Req. 14.5): the label of a candidate whose front's delay differs from a better one of the same
    /// polarity by <paramref name="deltaMs"/> (positive means the candidate's front is LATER, so its sub is EARLIER), at
    /// the junction's crossing. A whole number of cycles to within a quarter is a skip of that many cycles. Exposed so the
    /// property test exercises the solver's own rule rather than a copy of it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="junction"/> is null.</exception>
    public static CycleSkip LabelCycleSkip(double deltaMs, JunctionClass junction)
    {
        ArgumentNullException.ThrowIfNull(junction);
        return LabelCycleSkipAt(deltaMs, (junction.CrossingWindow.Lo + junction.CrossingWindow.Hi) / 2.0);
    }

    /// <summary>
    /// The Salto_de_Ciclo rule at the MEASURED acoustic crossing <paramref name="crossingHz"/> (Req. 14.5): the label of a
    /// candidate whose front's delay differs from a better one of the same polarity by <paramref name="deltaMs"/>, in
    /// cycles of 1/crossingHz. A fixed period of the class's window is never used — a real cycle at 70 Hz lasts 14.29 ms,
    /// not the 8.5 ms the window's centre would give.
    /// </summary>
    public static CycleSkip LabelCycleSkipAt(double deltaMs, double crossingHz)
    {
        if (!(crossingHz > 0.0) || !double.IsFinite(crossingHz) || Math.Abs(deltaMs) < 1e-12)
        {
            return CycleSkip.None;
        }

        double periodMs = 1000.0 / crossingHz;
        double cycles = deltaMs / periodMs;
        double rounded = Math.Round(cycles, MidpointRounding.AwayFromZero);
        if (Math.Abs(rounded) < 1.0 || Math.Abs(cycles - rounded) > 0.25)
        {
            return CycleSkip.None;
        }

        // A candidate whose front's delay is LATER than the better one's has its sub EARLIER by that much: the sub is
        // "adiantado". The sub is LATE when the candidate's τ is SMALLER than the better candidate's τ.
        int count = (int)Math.Abs(rounded);
        bool subLate = deltaMs < 0.0;
        string direction = subLate ? "sub atrasado" : "sub adiantado";
        return new CycleSkip(
            IsCycleSkip: true,
            Cycles: count,
            SubLate: subLate,
            Message: $"Salto de ciclo: {count} ciclo(s), {direction} em relação ao candidato melhor. " +
                     "Confirme antes de aplicar.");
    }

    private static double[] GridOf(JunctionClass junction) => JunctionReader.GridOf(junction);

    private static IReadOnlyList<CurveValue> PredictedSumOf(PointSpectrum sum)
    {
        var values = new CurveValue[sum.Count];
        for (int i = 0; i < sum.Count; i++)
        {
            values[i] = CurveValue.From(sum.FrequenciesHz[i], sum[i].MagnitudeDb);
        }

        return Array.AsReadOnly(values);
    }

    private static IReadOnlyList<double?> TargetOn(
        PointSpectrum spectrum, IReadOnlyList<double?>? target, IReadOnlyList<double>? targetFrequencies = null)
    {
        // Without a user target the dip is read against a flat 0 dB one, levelled by the fit over the dip's own fitting
        // band: the design's target is a level-aligned curve, and a flat one is the neutral choice when none was given.
        //
        // A user target is documented on the junction's decision grid, so it is read by INDEX only when it has one entry per
        // bin. A target of another length belongs to another grid and is NOT indexed blindly: a bin would then read the
        // level of a different frequency. Those bins read null ("no target here"), and the dip is reported unavailable
        // rather than measured against the wrong curve (Req. 13.8). A null entry of a correctly sized target is preserved
        // as null too — it means "no target here", never 0 dB.
        var values = new double?[spectrum.Count];
        if (target is not { Count: > 0 })
        {
            // No user target: a flat 0 dB one, which the dip's own fit levels.
            Array.Fill(values, 0.0);
            return Array.AsReadOnly(values);
        }

        // A target of another length than the decision grid is not indexed by raw position: its bins read null, and the
        // dip is then unavailable rather than measured against the wrong curve (Req. 13.8). A null entry of a correctly
        // sized target is preserved as null too — it means "no target here", never 0 dB.
        //
        // The caller states the grid the target was sampled at when it knows it, and then LENGTH IS NOT ENOUGH: two grids
        // of the same size at different frequencies are different grids, and reading one by the other's position compares a
        // level at one frequency against a reading at another. The frequencies are checked bin by bin here, where the grid
        // is still known; a mismatch makes the whole comparison unavailable.
        bool aligned = target.Count == spectrum.Count &&
            (targetFrequencies is not { Count: > 0 } || JunctionMetrics.TargetGridMatches(targetFrequencies, spectrum.FrequenciesHz));

        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = aligned ? target[i] : null;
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

    private static Complex?[] ToNullable(IReadOnlyList<Complex?> values)
    {
        var result = new Complex?[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            result[i] = values[i];
        }

        return result;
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

    // The smallest width, with 0 for "no width at all": a width is never negative, so 0 is its worst honest value and a
    // missing reading cannot inflate the worst case above the point that has one. NaN is skipped (not taken as 0, which
    // would report a missing width as the worst possible one).
    private static double MinimumOrZero(List<double> values)
    {
        double worst = double.PositiveInfinity;
        foreach (double value in values)
        {
            if (double.IsFinite(value) && value < worst)
            {
                worst = value;
            }
        }

        return double.IsFinite(worst) ? worst : 0.0;
    }

    // The smallest finite value, or NaN when none is finite — for a metric that must say "unavailable" rather than 0.
    private static double MinimumFiniteOrNaN(List<double> values)
    {
        double worst = double.PositiveInfinity;
        foreach (double value in values)
        {
            if (double.IsFinite(value) && value < worst)
            {
                worst = value;
            }
        }

        return double.IsFinite(worst) ? worst : double.NaN;
    }

    // The smallest value a catastrophic reading can take: a −∞ (an exact cancellation, a zero sum) counts at
    // JunctionConstants.SumLossFloorDb instead of being discarded as "not finite", so no aggregation can turn the worst
    // possible junction into the best-scoring 0 dB. NaN is a reading that was not taken and is skipped; when nothing else
    // is left, the result is NaN (unavailable), never 0.
    private static double MinimumOrFloor(List<double> values)
    {
        double worst = double.PositiveInfinity;
        bool any = false;
        foreach (double value in values)
        {
            if (double.IsNaN(value))
            {
                continue;
            }

            any = true;
            double candidate = double.IsFinite(value) ? value : JunctionConstants.SumLossFloorDb;
            if (candidate < worst)
            {
                worst = candidate;
            }
        }

        return any ? worst : double.NaN;
    }

    private static string CandidateKey(
        int shift, double level, bool invert, double rotationDegrees, double allPassHz) =>
        $"{shift}|{(invert ? 1 : 0)}|{level.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}|" +
        rotationDegrees.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "|" +
        allPassHz.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);

    private static string FrontierKey(
        double level, bool invert, double? rotationDegrees = null, double? allPassHz = null) =>
        $"{level.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}|{(invert ? 1 : 0)}|" +
        (rotationDegrees ?? 0.0).ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "|" +
        (allPassHz ?? 0.0).ToString("F3", System.Globalization.CultureInfo.InvariantCulture);

    private sealed record Evaluation(
        int ShiftTicks,
        double ShiftMs,
        double Level,
        double SubGainDb,
        double FrontGainDb,
        bool Invert,
        RotationChoice? Rotation,
        AllPassChoice? AllPass,
        double WorstWidthOct,
        double MedianWidthOct,
        double WorstLossDb,
        double MedianLossDb,
        double MedianDipDb,
        double WorstDipDb,
        bool MeetsDipLimit,
        double RobustNullDb,
        double CrossingHz,
        ResidualGroupDelay ResidualGroupDelay,
        IReadOnlyList<SideGroupDelay> ResidualGroupDelays,
        double PowerSumDb,
        LeakReading? Leak,
        IReadOnlyList<CurveValue> PredictedSumDb)
    {
        public double MarginOct { get; init; } = WorstWidthOct;

        public string Key => CandidateKey(
            ShiftTicks, Level, Invert, Rotation?.Degrees ?? 0.0, AllPass?.Setting.FrequencyHz ?? 0.0);

        public string Frontier => FrontierKey(
            Level, Invert, Rotation?.Degrees, AllPass?.Setting.FrequencyHz);
    }
}
