using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Junctions;

/// <summary>The measured harmonic distortion of one channel, in percent, over frequency (Req. 15.10).</summary>
/// <param name="ChannelId">The channel the distortion belongs to.</param>
/// <param name="PercentOnHz">The THD in percent at each frequency, ascending.</param>
public sealed record ChannelThd(string ChannelId, IReadOnlyList<SignalPoint> PercentOnHz);

/// <summary>The p1/p5/p9 arrivals of one role's two channels, in ms, referenced to the loopback (Req. 15.6).</summary>
/// <param name="Role">The role whose band the arrivals were read in.</param>
/// <param name="LeftMs">The left channel's arrivals by point id, in ms.</param>
/// <param name="RightMs">The right channel's arrivals by point id, in ms.</param>
public sealed record RoleArrivals(
    ChannelRole Role,
    IReadOnlyDictionary<string, double> LeftMs,
    IReadOnlyDictionary<string, double> RightMs);

/// <summary>One point of an upper junction: both ways' plants, already de-chained.</summary>
/// <param name="Lower">The lower way's plant.</param>
/// <param name="Upper">The upper way's plant.</param>
public sealed record UpperJunctionPoint(WayPlant Lower, WayPlant Upper);

/// <summary>The plants of one upper junction — midbass↔midrange or midrange↔tweeter — on both sides.</summary>
/// <param name="Junction">Which junction this is.</param>
/// <param name="Left">The left side's points.</param>
/// <param name="Right">The right side's points.</param>
/// <param name="TuneSides">The tuner's own view, when the caller wants the junction tuner to propose the candidate set;
/// null proposes it from the device's lattice instead.</param>
public sealed record UpperJunctionInputs(
    JunctionClass Junction,
    IReadOnlyList<UpperJunctionPoint> Left,
    IReadOnlyList<UpperJunctionPoint> Right,
    IReadOnlyList<JunctionTuneSide>? TuneSides = null);

/// <summary>What the crossover planner reads (Req. 15.1–15.13).</summary>
/// <param name="BassLeft">The sub↔midbass junction's left plants; the same record the sub solver reads.</param>
/// <param name="BassRight">The sub↔midbass junction's right plants.</param>
/// <param name="MidbassMid">The midbass↔midrange plants; null skips that junction.</param>
/// <param name="MidTweeter">The mid↔tweeter plants; null skips that junction.</param>
/// <param name="Arrivals">Each role's p1/p5/p9 arrivals, for the left/right delay difference (Req. 15.6); empty leaves a
/// difference at zero.</param>
/// <param name="Thd">Each channel's measured distortion, for the demotion of Req. 15.10; null skips it.</param>
/// <param name="TargetDb">The target curve on the bass decision grid; null reads a flat one. It only feeds the 130–250 Hz
/// warning (Req. 15.9).</param>
/// <param name="FrontLargestInternalDelayMs">The largest delay already dialled on the front block, in ms.</param>
public sealed record PlannerInputs(
    JunctionSide BassLeft,
    JunctionSide BassRight,
    UpperJunctionInputs? MidbassMid = null,
    UpperJunctionInputs? MidTweeter = null,
    IReadOnlyList<RoleArrivals>? Arrivals = null,
    IReadOnlyList<ChannelThd>? Thd = null,
    IReadOnlyList<double?>? TargetDb = null,
    double FrontLargestInternalDelayMs = 0.0);

/// <summary>The planner's knobs, all of them the design's numbers (Req. 15).</summary>
/// <param name="TopN">How many candidates each junction delivers (Req. 15.11).</param>
/// <param name="ShortlistPerBand">How many bass pairs survive the short list per crossing band (Req. 15.2).</param>
/// <param name="ShortlistBandOct">The width of one crossing band of the short list, in octaves (Req. 15.2).</param>
/// <param name="BassFullEvaluations">How many short-listed pairs get the full solver run (Req. 15.2). The short list is what
/// bounds the search; this budget bounds how many of its leaders the expensive solver actually reads.</param>
/// <param name="RefineShortlist">Widen each short-listed pair with the ±1/12-octave refinement before the full run
/// (Req. 15.1).</param>
/// <param name="UpperSeparationDb">How far below the other way each driver must sit one octave out (Req. 15.8).</param>
/// <param name="BassMarginDropOct">How much of the bass Margin an upper candidate may cost (Req. 15.4).</param>
/// <param name="ThdWarnPercent">The THD above which a candidate is demoted (Req. 15.10).</param>
/// <param name="MidbassWarnLowHz">The lower edge of the band the midbass's level is checked in (Req. 15.9).</param>
/// <param name="MidbassWarnHighHz">Its upper edge.</param>
/// <param name="MidbassWarnDb">How far below the levelled target the midbass must fall to warn (Req. 15.9).</param>
/// <param name="MidbassReferenceLowHz">The lower edge of the passband the target is levelled on (Req. 15.9).</param>
/// <param name="MidbassReferenceHighHz">Its upper edge.</param>
public sealed record PlannerOptions(
    int TopN = 3,
    int ShortlistPerBand = 40,
    double ShortlistBandOct = 0.25,
    int BassFullEvaluations = 2,
    bool RefineShortlist = true,
    double UpperSeparationDb = 24.0,
    double BassMarginDropOct = 0.1,
    double ThdWarnPercent = 10.0,
    double MidbassWarnLowHz = 130.0,
    double MidbassWarnHighHz = 250.0,
    double MidbassWarnDb = 3.0,
    double MidbassReferenceLowHz = 260.0,
    double MidbassReferenceHighHz = 1_000.0);

/// <summary>The engines the planner drives. The defaults are the real ones; a test substitutes its own so a property runs
/// without paying the solver's own search.</summary>
/// <param name="BassSolve">The sub solver, for one pair of bass filters (Req. 15.2).</param>
/// <param name="BassEvaluate">The sub solver's exact evaluation of one candidate (Req. 15.4).</param>
/// <param name="UpperTune">The junction tuner, for an upper junction's candidate set.</param>
/// <param name="ResolveWindow">The auto-setup's window resolution.</param>
public sealed record PlannerPorts(
    Func<SubSolveRequest, SubSolveResult> BassSolve,
    Func<SubSolveRequest, int, bool, double, RotationChoice?, JunctionScore> BassEvaluate,
    Func<IReadOnlyList<JunctionTuneSide>, JunctionTuneOptions, JunctionTuneResult> UpperTune,
    Func<IReadOnlyList<AutoSetupSource>, int, CrossoverAutoSetupOptions, JunctionWindowResolution> ResolveWindow)
{
    /// <summary>The real engines.</summary>
    public static PlannerPorts Default { get; } = new(
        BassSolve: SubIntegrationSolver.Solve,
        BassEvaluate: (request, ticks, invert, level, rotation) =>
            SubIntegrationSolver.EvaluateAt(request, ticks, invert, level, rotation),
        UpperTune: CrossoverJunctionTuner.Tune,
        ResolveWindow: CrossoverAutoSetup.ResolveJunctionWindow);
}

/// <summary>One candidate of one junction as the planner delivers it (Req. 15.11).</summary>
/// <param name="Rank">1-based rank within its junction.</param>
/// <param name="Junction">The junction's id, e.g. <c>sub-midbass</c>.</param>
/// <param name="LowerLowPass">The lower way's low-pass; on the grid of the profile.</param>
/// <param name="UpperHighPass">The upper way's high-pass; on the grid of the profile.</param>
/// <param name="CrossingHz">The predicted acoustic crossing, in Hz; NaN when the ways do not cross.</param>
/// <param name="WorstMarginOct">The Margin of the Largura_30 at the worst side, in octaves.</param>
/// <param name="MedianWidthOct">The median Largura_30 across points and sides, in octaves.</param>
/// <param name="WorstLossDb">The worst Perda_de_Soma, in dB.</param>
/// <param name="MedianLossDb">The median Perda_de_Soma, in dB.</param>
/// <param name="PowerSumDb">The worst ear group's coherent power sum, in dB; null below 1 kHz.</param>
/// <param name="ThdWarning">A driver passed the THD limit in the junction's band (Req. 15.10).</param>
/// <param name="ThdPercent">The worst THD read in the junction's band, in percent; null without distortion data.</param>
/// <param name="BassMarginDropOct">How much of the bass junction's Margin this candidate costs, in octaves (Req. 15.4).</param>
/// <param name="LeftMinusRightDelayTicks">The pair's left/right delay difference, delay_L − delay_R, in device ticks; the
/// design's rule is <c>delay_L − delay_R = −(arrival_L − arrival_R) ± 0.10 ms</c> (Req. 15.6).</param>
/// <param name="LeftMinusRightDelayMs">The same, in ms (Req. 15.6).</param>
/// <param name="Bass">For the bass junction, the sub solver's own candidate; null elsewhere.</param>
/// <param name="PredictedSum">The predicted summed response on the Grade_Log (Req. 15.11).</param>
public sealed record CrossoverCandidate(
    int Rank,
    string Junction,
    FilterSetting LowerLowPass,
    FilterSetting UpperHighPass,
    double CrossingHz,
    double WorstMarginOct,
    double MedianWidthOct,
    double WorstLossDb,
    double MedianLossDb,
    double? PowerSumDb,
    bool ThdWarning,
    double? ThdPercent,
    double BassMarginDropOct,
    int LeftMinusRightDelayTicks,
    double LeftMinusRightDelayMs,
    SubCandidate? Bass,
    IReadOnlyList<CurveValue> PredictedSum);

/// <summary>One junction's candidates, best first (Req. 15.11).</summary>
/// <param name="Junction">The junction's id.</param>
/// <param name="Name">The junction as the user reads it.</param>
/// <param name="Top">The candidates, best first, at most <see cref="PlannerOptions.TopN"/>.</param>
public sealed record JunctionCandidates(string Junction, string Name, IReadOnlyList<CrossoverCandidate> Top);

/// <summary>The planner's answer (Req. 15.11).</summary>
/// <param name="Junctions">One entry per junction the plan has, in the resolution order of Req. 15.2.</param>
/// <param name="Warnings">What the user should know, in Portuguese.</param>
/// <param name="Log">The decision log, in Portuguese.</param>
public sealed record CrossoverPlan(IReadOnlyList<JunctionCandidates> Junctions, IReadOnlyList<string> Warnings, string Log)
{
    /// <summary>The junctions' ids in the order the plan resolved them (Property 29, Req. 15.2).</summary>
    public IReadOnlyList<string> Order
    {
        get
        {
            var ids = new string[Junctions.Count];
            for (int i = 0; i < Junctions.Count; i++)
            {
                ids[i] = Junctions[i].Junction;
            }

            return Array.AsReadOnly(ids);
        }
    }
}

/// <summary>One candidate's two sides' scores, as the minimax choice reads them (Property 30).</summary>
public sealed record SideScores(string Key, double Left, double Right);

/// <summary>What the minimax choice picked (Property 30, Req. 15.5).</summary>
/// <param name="Key">The winning candidate's key.</param>
/// <param name="WorstSideScore">Its worst side's score, the quantity the choice maximized.</param>
public sealed record SymmetricChoice(string Key, double WorstSideScore);

/// <summary>
/// The crossover planner (Req. 15.1–15.13): it resolves the junctions bottom-up — sub↔midbass, then midbass↔midrange, then
/// midrange↔tweeter — so the bass junction is never sacrificed to the ones above it. The bass junction searches the
/// device's own lattice, short-lists by the filters' own shape and then at p5, and hands the survivors to the real
/// <see cref="SubIntegrationSolver.Solve"/> on every point and both sides; each upper junction takes the tuner's candidate
/// set (or the device's lattice), filters it by the one-octave separation rule and by the change it makes to the bass
/// junction, and reclassifies it by the Margin of the Largura_30 (midbass↔mid) or by the worst ear group's coherent power
/// sum (mid↔tweeter). Every emitted filter is on the <see cref="DeviceGrid"/>.
/// </summary>
public static class CrossoverPlanner
{
    /// <summary>The junction ids, in the resolution order of Req. 15.2.</summary>
    public const string SubMidbass = "sub-midbass";

    public const string MidbassMidrange = "midbass-midrange";

    public const string MidrangeTweeter = "midrange-tweeter";

    /// <summary>How far from the handover the separation rule is read, in octaves (Req. 15.8).</summary>
    public const double SeparationOctaves = 1.0;

    /// <summary>The warning the midbass's response raises when it falls too far below the target (Req. 15.9).</summary>
    public const string MidbassCutWarning = "Midbass cortado demais entre 130 e 250 Hz.";

    /// <summary>The label a candidate carries when a driver's THD passes the limit (Req. 15.10).</summary>
    public const string ThdWarningLabel = "Distorção acima de 10 % na banda da junção.";

    /// <summary>The points the left/right difference is read from (Req. 15.6).</summary>
    public static IReadOnlyList<string> ArrivalPoints { get; } = Array.AsReadOnly(new[] { "p1", "p5", "p9" });

    /// <summary>The gate the role's arrival is read through, in ms (Req. 15.6).</summary>
    public const double ArrivalGateMs = 5.0;

    /// <summary>
    /// The band a role's arrival is read in (Req. 15.6): the midbass over 200–800 Hz; the midrange and the tweeter over
    /// 1–4 kHz.
    /// </summary>
    /// <param name="role">The channel's role.</param>
    /// <exception cref="ArgumentOutOfRangeException">A role with no band, such as the subwoofer or a rear channel.</exception>
    public static (double Lo, double Hi) ArrivalBandOf(ChannelRole role) => role switch
    {
        ChannelRole.Midbass => (200.0, 800.0),
        ChannelRole.Midrange => (1_000.0, 4_000.0),
        ChannelRole.Tweeter => (1_000.0, 4_000.0),
        _ => throw new ArgumentOutOfRangeException(
            nameof(role), role, "Só o midbass, o midrange e o tweeter têm banda de leitura de chegada.")
    };

    /// <summary>
    /// The role's band-limited arrival of one capture, in ms, read through the role's own band and the 5 ms gate
    /// (Req. 15.6). NaN when the reading is unavailable or the estimators disagree.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="impulse"/> is null.</exception>
    public static double ReadArrivalMs(IReadOnlyList<double> impulse, int sampleRateHz, ChannelRole role)
    {
        ArgumentNullException.ThrowIfNull(impulse);
        (double lo, double hi) = ArrivalBandOf(role);
        ArrivalReading reading = ArrivalTriangulation.Read(impulse, sampleRateHz, (lo, hi), ArrivalGateMs);
        return reading.Verdict == ArrivalVerdict.Reliable ? reading.PeakMs : double.NaN;
    }

    /// <summary>
    /// The median of the arrivals the table holds for the role, per side (Req. 15.6). NaN for a side the table does not
    /// carry.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="arrivals"/> is null.</exception>
    public static (double LeftMs, double RightMs) MedianArrivals(IReadOnlyList<RoleArrivals> arrivals, ChannelRole role)
    {
        ArgumentNullException.ThrowIfNull(arrivals);

        foreach (RoleArrivals candidate in arrivals)
        {
            if (candidate is not null && candidate.Role == role)
            {
                return (MedianOfPoints(candidate.LeftMs), MedianOfPoints(candidate.RightMs));
            }
        }

        return (double.NaN, double.NaN);
    }

    /// <summary>
    /// Resolves every junction the inputs describe, in the design's order, delivering the top candidates of each.
    /// </summary>
    /// <param name="inputs">The plants, the arrivals, the distortion and the target.</param>
    /// <param name="profile">The device whose grid every candidate must belong to.</param>
    /// <param name="options">The planner's knobs; the design's defaults when null.</param>
    /// <param name="ports">The engines; the real ones when null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inputs"/> or <paramref name="profile"/> is null.</exception>
    public static CrossoverPlan Plan(
        PlannerInputs inputs,
        DeviceProfile profile,
        PlannerOptions? options = null,
        PlannerPorts? ports = null)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(profile);
        options ??= new PlannerOptions();
        ports ??= PlannerPorts.Default;

        var warnings = new List<string>();
        var log = new List<string>();
        var junctions = new List<JunctionCandidates>();

        // 1. sub↔midbass, alone and unconstrained: everything above it is judged by what it costs here (Req. 15.2).
        BassResolution bass = ResolveBass(inputs, profile, options, ports, warnings, log);
        junctions.Add(bass.Candidates);

        // 2. midbass↔midrange: every candidate is re-read against the bass junction with its own midbass low-pass.
        double midbassLowPassHz = double.NaN;
        if (inputs.MidbassMid is { } midbassMid)
        {
            UpperResolution upper = ResolveUpper(
                midbassMid, JunctionClass.MidbassMid, MidbassMidrange, ChannelRole.Midbass,
                inputs, bass, profile, options, ports, warnings, log);
            if (upper.Candidates.Top.Count > 0)
            {
                junctions.Add(upper.Candidates);
                midbassLowPassHz = upper.Candidates.Top[0].LowerLowPass.FrequencyHz;
            }
        }

        // 3. midrange↔tweeter, judged against the same bass junction.
        if (inputs.MidTweeter is { } midTweeter)
        {
            UpperResolution upper = ResolveUpper(
                midTweeter, JunctionClass.MidTweeter, MidrangeTweeter, ChannelRole.Midrange,
                inputs, bass, profile, options, ports, warnings, log);
            if (upper.Candidates.Top.Count > 0)
            {
                junctions.Add(upper.Candidates);
            }
        }

        // The warning of Req. 15.9 reads the midbass through the high-pass the bass junction chose and the low-pass the
        // midbass↔mid junction chose: with no upper junction there is no low-pass to cut it with, and the check is idle.
        if (double.IsFinite(midbassLowPassHz) && bass.Candidates.Top.Count > 0)
        {
            CrossoverCandidate best = bass.Candidates.Top[0];
            if (MidbassTooCut(best.UpperHighPass, midbassLowPassHz, inputs, profile, options))
            {
                warnings.Add(MidbassCutWarning);
                log.Add($"Aviso: {MidbassCutWarning}");
            }
        }

        return new CrossoverPlan(
            Array.AsReadOnly(junctions.ToArray()),
            Array.AsReadOnly(warnings.ToArray()),
            string.Join(Environment.NewLine, log));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Pure rules (Req. 15.7, 15.8, 15.12, 15.13; Properties 29–31)
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>True when the device accepts the filter's family, slope and corner (Req. 15.1, 15.13).</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static bool IsOnGrid(DeviceProfile profile, FilterSetting filter)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(filter);
        return profile.Grid.CheckFilter(filter).IsAccepted;
    }

    /// <summary>
    /// True when each way sits at least <paramref name="db"/> below the other one octave either side of the handover
    /// (Req. 15.8): at <c>fc/2</c> the lower way is the strong one and the upper must be that far below it; at <c>2·fc</c>
    /// the roles swap, and the lower must be that far below the upper. The handover is the two corners' geometric middle,
    /// so a split-corner pair is still judged around the frequency the user dials.
    /// </summary>
    /// <param name="lowerLowPass">The lower way's low-pass.</param>
    /// <param name="upperHighPass">The upper way's high-pass.</param>
    /// <param name="processorSampleRateHz">The rate the device realizes the filters at.</param>
    /// <param name="db">How far below the other way each must sit; 24 dB by default.</param>
    /// <param name="octaves">How far from the handover the reading is taken; one octave by default.</param>
    /// <exception cref="ArgumentNullException">An edge is null.</exception>
    public static bool MeetsSeparation(
        FilterSetting lowerLowPass,
        FilterSetting upperHighPass,
        int processorSampleRateHz,
        double db = 24.0,
        double octaves = SeparationOctaves)
    {
        ArgumentNullException.ThrowIfNull(lowerLowPass);
        ArgumentNullException.ThrowIfNull(upperHighPass);

        double center = Math.Sqrt(lowerLowPass.FrequencyHz * upperHighPass.FrequencyHz);
        double span = Math.Pow(2.0, octaves);
        var lowPass = new CrossoverSpec(CrossoverKind.LowPass, LowPassEdge: EdgeOf(lowerLowPass));
        var highPass = new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: EdgeOf(upperHighPass));

        // Below the handover the lower way is the strong one: the upper must be at least `db` under it.
        double below = center / span;
        if (MagnitudeDbOf(lowPass, below, processorSampleRateHz) -
            MagnitudeDbOf(highPass, below, processorSampleRateHz) < db)
        {
            return false;
        }

        // Above it the roles swap.
        double above = center * span;
        return MagnitudeDbOf(highPass, above, processorSampleRateHz) -
               MagnitudeDbOf(lowPass, above, processorSampleRateHz) >= db;
    }

    /// <summary>
    /// The worst deviation of an ideal, symmetric, aligned Linkwitz-Riley 24 dB/oct pair's sum from 0 dB over
    /// <paramref name="octaves"/> either side of <paramref name="crossingHz"/>, in dB (Property 31, Req. 15.12).
    /// </summary>
    /// <param name="crossingHz">The shared corner, in Hz.</param>
    /// <param name="processorSampleRateHz">The rate the filters are realized at.</param>
    /// <param name="octaves">How far either side the sum is read; one octave by default.</param>
    /// <exception cref="ArgumentOutOfRangeException">The corner or the rate is not positive.</exception>
    public static double Lr24WorstDeviationDb(double crossingHz, int processorSampleRateHz, double octaves = 1.0)
    {
        if (!(crossingHz > 0.0) || !double.IsFinite(crossingHz))
        {
            throw new ArgumentOutOfRangeException(
                nameof(crossingHz), crossingHz, "A frequência de cruzamento precisa ser positiva.");
        }

        if (processorSampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(processorSampleRateHz), processorSampleRateHz, "A taxa precisa ser positiva.");
        }

        var lowPass = new CrossoverSpec(
            CrossoverKind.LowPass,
            LowPassEdge: new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, crossingHz, 24));
        var highPass = new CrossoverSpec(
            CrossoverKind.HighPass,
            HighPassEdge: new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, crossingHz, 24));

        double span = Math.Pow(2.0, octaves);
        double nyquist = processorSampleRateHz / 2.0;
        double worst = 0.0;
        const int steps = 240;
        for (int i = 0; i <= steps; i++)
        {
            double hz = crossingHz * Math.Pow(span, 2.0 * i / steps - 1.0);
            if (hz >= nyquist)
            {
                continue;
            }

            Complex sum = CrossoverFilter.Response(lowPass, hz, processorSampleRateHz) +
                          CrossoverFilter.Response(highPass, hz, processorSampleRateHz);
            double magnitude = sum.Magnitude;
            worst = Math.Max(worst, magnitude > 0.0 ? Math.Abs(20.0 * Math.Log10(magnitude)) : double.PositiveInfinity);
        }

        return worst;
    }

    /// <summary>
    /// The minimax choice (Req. 15.5, Property 30): among <paramref name="candidates"/> it picks the one with the largest
    /// worst-side score, ties broken by the ordinal key so the answer is deterministic and independent of the input's
    /// order. One filter is written to both sides, so the choice carries no per-side filter.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">There is no candidate, or a score is not finite.</exception>
    public static SymmetricChoice ChooseMinimax(IEnumerable<SideScores> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        SymmetricChoice? best = null;
        foreach (SideScores candidate in candidates)
        {
            ArgumentNullException.ThrowIfNull(candidate);
            if (!double.IsFinite(candidate.Left) || !double.IsFinite(candidate.Right))
            {
                throw new ArgumentException("A pontuação de cada lado precisa ser finita.", nameof(candidates));
            }

            double worst = Math.Min(candidate.Left, candidate.Right);
            if (best is null ||
                worst > best.WorstSideScore + 1e-12 ||
                (Math.Abs(worst - best.WorstSideScore) <= 1e-12 && string.CompareOrdinal(candidate.Key, best.Key) < 0))
            {
                best = new SymmetricChoice(candidate.Key, worst);
            }
        }

        return best ?? throw new ArgumentException("A escolha minimax precisa de ao menos um candidato.", nameof(candidates));
    }

    /// <summary>
    /// The pair's left/right delay difference, <c>delay_L − delay_R</c> (Req. 15.6): the grid tick nearest to
    /// <c>−(arrivalLeft − arrivalRight)</c>, chosen among the ticks inside ±<paramref name="toleranceMs"/> when any is, so
    /// the proposal is both on the grid and within tolerance. A pair whose arrivals are unavailable is left at zero.
    /// </summary>
    /// <param name="arrivalLeftMs">The left channel's raw arrival, in ms; NaN when unavailable.</param>
    /// <param name="arrivalRightMs">The right channel's raw arrival, in ms; NaN when unavailable.</param>
    /// <param name="grid">The device's delay grid.</param>
    /// <param name="toleranceMs">The tolerance of Req. 15.6; 0.10 ms by default.</param>
    /// <exception cref="ArgumentNullException"><paramref name="grid"/> is null.</exception>
    public static int LeftRightDifferenceTicks(
        double arrivalLeftMs,
        double arrivalRightMs,
        DeviceGrid grid,
        double toleranceMs = JunctionConstants.LrOffsetToleranceMs)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (!double.IsFinite(arrivalLeftMs) || !double.IsFinite(arrivalRightMs))
        {
            return 0;
        }

        double targetMs = -(arrivalLeftMs - arrivalRightMs);
        int nearest = grid.ToDelayTicks(targetMs);
        if (Math.Abs(grid.DelayMs(nearest) - targetMs) <= toleranceMs)
        {
            return nearest;
        }

        // Quantization alone may miss the window on a coarse grid; look for a tick that lands inside it before accepting
        // the error.
        int reach = Math.Max(1, (int)Math.Ceiling(toleranceMs / grid.DelayStepMs) + 1);
        int best = int.MaxValue;
        double bestError = double.PositiveInfinity;
        for (int offset = -reach; offset <= reach; offset++)
        {
            int tick = nearest + offset;
            double error = Math.Abs(grid.DelayMs(tick) - targetMs);
            if (error <= toleranceMs &&
                (error < bestError - 1e-12 ||
                 (Math.Abs(error - bestError) <= 1e-12 && Math.Abs(tick) < Math.Abs(best))))
            {
                best = tick;
                bestError = error;
            }
        }

        return best == int.MaxValue ? nearest : best;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Bass junction (Req. 15.2, 15.3, 15.7; Property 29)
    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Pair(FilterSetting SubLp, FilterSetting MbHp);

    private sealed record BassCandidate(Pair Pair, SubCandidate Planned, string Key);

    private sealed record BassResolution(JunctionCandidates Candidates, SubSolveRequest? BestRequest, SubCandidate? Best);

    private static BassResolution ResolveBass(
        PlannerInputs inputs,
        DeviceProfile profile,
        PlannerOptions options,
        PlannerPorts ports,
        List<string> warnings,
        List<string> log)
    {
        int rate = profile.Grid.ProcessorSampleRateHz;
        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> pairs = CrossoverCandidateSpace.BassPairs(profile);
        log.Add($"Junção do grave: {pairs.Count} par(es) de filtros na grade do perfil.");

        // The first cut reads the FILTERS' own shape — inexpensive, no measured plant — and keeps the best of every
        // 0.25-octave crossing BAND, not the best of the whole lattice: the bass junction's real crossing is what the
        // measured ways decide, and the short list must span the bands so a pair whose crossing is one octave off the
        // filter's nominal corner still reaches the solver (Req. 15.2).
        var shaped = new List<(Pair Pair, double Crossing, double Deviation, double Isolation)>(pairs.Count);
        foreach ((FilterSetting subLp, FilterSetting mbHp) in pairs)
        {
            if (ShapeScore(subLp, mbHp, rate) is { } shape)
            {
                shaped.Add((new Pair(subLp, mbHp), shape.CrossingHz, shape.DeviationDb, shape.IsolationDb));
            }
        }

        // ISOLATION leads, its shape breaks a tie. A coincident first-order pair sums exactly flat and would win on shape
        // alone, but it hands over across two octaves and the sub reaches the midbass's band — the very leak Req. 15.7
        // refuses. Ordering by the steeper pair first puts the pairs the measured junction can actually accept at the head
        // of every band; the shape then picks the best behaved among them.
        shaped.Sort((left, right) =>
        {
            int byIsolation = right.Isolation.CompareTo(left.Isolation);
            if (byIsolation != 0)
            {
                return byIsolation;
            }

            int byDeviation = left.Deviation.CompareTo(right.Deviation);
            return byDeviation != 0 ? byDeviation : string.CompareOrdinal(KeyOf(left.Pair), KeyOf(right.Pair));
        });

        var banded = new List<Pair>();
        var perBand = new Dictionary<long, int>();
        var bandKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach ((Pair pair, double crossing, _, _) in shaped)
        {
            long band = (long)Math.Floor(Math.Log2(crossing) / options.ShortlistBandOct);
            perBand.TryGetValue(band, out int count);
            if (count >= options.ShortlistPerBand)
            {
                continue;
            }

            perBand[band] = count + 1;
            if (bandKeys.Add(KeyOf(pair)))
            {
                banded.Add(pair);
            }
        }

        // The mandatory seeds are always among the short list, even when their shape put them last (Req. 15.3).
        foreach ((FilterSetting subLp, FilterSetting mbHp) in CrossoverCandidateSpace.BassSeeds(profile))
        {
            var seed = new Pair(subLp, mbHp);
            if (bandKeys.Add(KeyOf(seed)))
            {
                banded.Add(seed);
            }
        }

        // The second cut reads each banded pair AT p5 with the real plants, then keeps the leaders (Req. 15.2).
        var atP5 = new List<(Pair Pair, double Score)>(banded.Count);
        foreach (Pair pair in banded)
        {
            if (P5Score(pair, inputs, profile) is { } score)
            {
                atP5.Add((pair, score));
            }
        }

        atP5.Sort((left, right) =>
        {
            int byScore = right.Score.CompareTo(left.Score);
            return byScore != 0 ? byScore : string.CompareOrdinal(KeyOf(left.Pair), KeyOf(right.Pair));
        });

        // The refinement of Req. 15.1 changes WHICH pairs reach the solver, never how many: each leader is offered its own
        // ±1/12-octave neighbours first, then the next leader, and the list is cut at the full-evaluation budget. Letting
        // the refinement ADD pairs would multiply the solver's own search by five.
        var shortlisted = new List<Pair>(options.BassFullEvaluations);
        var shortlistedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach ((Pair leader, _) in atP5)
        {
            if (shortlisted.Count >= options.BassFullEvaluations)
            {
                break;
            }

            // The leader itself always goes: the refinement only ADDS its neighbours when the budget has room, and never
            // displaces the pair the short list actually chose.
            if (shortlistedKeys.Add(KeyOf(leader)))
            {
                shortlisted.Add(leader);
            }

            if (!options.RefineShortlist)
            {
                continue;
            }

            foreach ((FilterSetting subLp, FilterSetting mbHp) in
                     CrossoverCandidateSpace.Refine(profile, (leader.SubLp, leader.MbHp)))
            {
                var candidate = new Pair(subLp, mbHp);
                if (shortlisted.Count < options.BassFullEvaluations && shortlistedKeys.Add(KeyOf(candidate)))
                {
                    shortlisted.Add(candidate);
                }
            }
        }

        // The final, most expensive stage: the real solver on every point and both sides (Req. 15.2).
        var candidates = new List<BassCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int evaluated = 0;
        foreach (Pair pair in shortlisted)
        {
            if (!IsOnGrid(profile, pair.SubLp) || !IsOnGrid(profile, pair.MbHp))
            {
                continue;
            }

            evaluated++;
            var request = new SubSolveRequest(
                Left: inputs.BassLeft,
                Right: inputs.BassRight,
                Filters: new SubFilters(
                    SubHighPass: null,
                    SubLowPass: pair.SubLp,
                    MidbassHighPass: pair.MbHp,
                    MidbassLowPass: null,
                    SubLevelHighDb: profile.Grid.Gain.MaxDb),
                Profile: profile,
                Front: new FrontBlock(inputs.FrontLargestInternalDelayMs),
                JunctionClass: JunctionClass.Bass,
                TargetDb: inputs.TargetDb,
                TopN: options.TopN);

            SubSolveResult solved = ports.BassSolve(request);
            foreach (SubCandidate candidate in solved.Top)
            {
                // A candidate whose sub reaches into the midbass's band is not a candidate (Req. 15.7).
                if (candidate.Leak is { Leaks: true })
                {
                    continue;
                }

                string key = $"{KeyOf(pair)}|{candidate.FrontShiftTicks}|{candidate.SubInvert}|{candidate.SubLevelDb:F3}";
                if (seen.Add(key))
                {
                    candidates.Add(new BassCandidate(pair, candidate, key));
                }
            }
        }

        log.Add($"Solver completo sobre {evaluated} par(es); {candidates.Count} candidato(s) sem vazamento.");

        // Ranked by the junction's own rules, so the planner cannot disagree with the solver (Req. 13.4–13.9).
        var byKey = new Dictionary<string, BassCandidate>(StringComparer.Ordinal);
        var ranked = new List<RankedCandidate>(candidates.Count);
        foreach (BassCandidate candidate in candidates)
        {
            byKey[candidate.Key] = candidate;
            ranked.Add(new RankedCandidate(
                Key: candidate.Key,
                DelayTicks: candidate.Planned.FrontShiftTicks,
                Invert: candidate.Planned.SubInvert,
                MarginOct: candidate.Planned.MarginOct,
                WorstWidthOct: candidate.Planned.WorstWidthOct,
                MedianWidthOct: candidate.Planned.MedianWidthOct,
                MedianLossDb: candidate.Planned.MedianLossDb,
                MedianDipDb: candidate.Planned.MedianDipDb,
                MeetsDipLimit: candidate.Planned.MeetsDipLimit));
        }

        (double leftMs, double rightMs) = MedianArrivals(inputs.Arrivals ?? [], ChannelRole.Midbass);
        int differenceTicks = LeftRightDifferenceTicks(leftMs, rightMs, profile.Grid);
        double differenceMs = profile.Grid.DelayMs(differenceTicks);

        // The THD demotion applies to the bass junction too (Req. 15.10): a pair whose driver passes 10 % in the band is
        // listed after every clean one, however good its own Margin. The order is otherwise the junction's own ranking.
        IReadOnlyList<RankedEntry> rankedBass = CandidateRanking.Rank(ranked);
        var orderedBass = new List<RankedEntry>(rankedBass.Count);
        foreach (RankedEntry entry in rankedBass)
        {
            double? thd = JunctionThdAt(inputs.Thd, CrossingOf(byKey[entry.Candidate.Key].Pair), JunctionClass.Bass);
            if (thd is not { } value || value <= options.ThdWarnPercent)
            {
                orderedBass.Add(entry);
            }
        }

        foreach (RankedEntry entry in rankedBass)
        {
            double? thd = JunctionThdAt(inputs.Thd, CrossingOf(byKey[entry.Candidate.Key].Pair), JunctionClass.Bass);
            if (thd is { } value && value > options.ThdWarnPercent)
            {
                orderedBass.Add(entry);
            }
        }

        var top = new List<CrossoverCandidate>(options.TopN);
        foreach (RankedEntry entry in orderedBass)
        {
            if (top.Count >= options.TopN)
            {
                break;
            }

            BassCandidate bass = byKey[entry.Candidate.Key];
            double? thd = JunctionThdAt(inputs.Thd, CrossingOf(bass.Pair), JunctionClass.Bass);
            top.Add(new CrossoverCandidate(
                Rank: top.Count + 1,
                Junction: SubMidbass,
                LowerLowPass: bass.Pair.SubLp,
                UpperHighPass: bass.Pair.MbHp,
                CrossingHz: bass.Planned.CrossingHz,
                WorstMarginOct: bass.Planned.MarginOct,
                MedianWidthOct: bass.Planned.MedianWidthOct,
                WorstLossDb: bass.Planned.WorstLossDb,
                MedianLossDb: bass.Planned.MedianLossDb,
                PowerSumDb: null,
                ThdWarning: thd is { } value && value > options.ThdWarnPercent,
                ThdPercent: thd,
                BassMarginDropOct: 0.0,
                LeftMinusRightDelayTicks: differenceTicks,
                LeftMinusRightDelayMs: differenceMs,
                Bass: bass.Planned,
                PredictedSum: ResampleToDisplay(bass.Planned.PredictedSumDb)));
        }

        if (top.Count == 0)
        {
            warnings.Add("Nenhum candidato do grave passou pelos limites de vazamento e pela grade do perfil.");
        }

        // The junction the upper candidates are re-read against is the one the plan delivers: its request carries the
        // sub's filters, and its candidate carries the shift, the polarity and the level to evaluate.
        SubSolveRequest? bestJunctionRequest = null;
        SubCandidate? best = null;
        if (top.Count > 0)
        {
            best = top[0].Bass;
            foreach (BassCandidate candidate in candidates)
            {
                if (!ReferenceEquals(candidate.Planned, best))
                {
                    continue;
                }

                bestJunctionRequest = new SubSolveRequest(
                    Left: inputs.BassLeft,
                    Right: inputs.BassRight,
                    Filters: new SubFilters(
                        SubHighPass: null,
                        SubLowPass: candidate.Pair.SubLp,
                        MidbassHighPass: candidate.Pair.MbHp,
                        MidbassLowPass: null,
                        SubLevelHighDb: profile.Grid.Gain.MaxDb),
                    Profile: profile,
                    Front: new FrontBlock(inputs.FrontLargestInternalDelayMs),
                    JunctionClass: JunctionClass.Bass,
                    TargetDb: inputs.TargetDb,
                    TopN: options.TopN);
                break;
            }
        }

        return new BassResolution(
            new JunctionCandidates(SubMidbass, "Subwoofer e midbass", Array.AsReadOnly(top.ToArray())),
            bestJunctionRequest,
            best);
    }

    // The filters' own shape, no plant: the summed magnitude's worst deviation from flat across the handover, and where
    // the two corners cross. Cheap enough to sweep the whole lattice.
    // The filters' own handover, no plant: where the two corners cross, the worst deviation of their sum from flat within
    // ±1 octave of it, and the isolation the pair reaches two octaves out. The ISOLATION is what separates a steep pair
    // from a gentle one: a first-order Butterworth pair sums exactly flat and would win on shape alone, yet it lets the sub
    // reach the midbass's band — precisely what Req. 15.7 refuses. The shape is only the tie-break.
    private static (double CrossingHz, double DeviationDb, double IsolationDb)? ShapeScore(
        FilterSetting subLowPass, FilterSetting midbassHighPass, int rate)
    {
        var lowPass = new CrossoverSpec(CrossoverKind.LowPass, LowPassEdge: EdgeOf(subLowPass));
        var highPass = new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: EdgeOf(midbassHighPass));

        // The coarse sweep finds the crossing (the filters' own, before any measured plant), then the shape is read one
        // octave either side of it.
        double coarseLow = Math.Min(subLowPass.FrequencyHz, midbassHighPass.FrequencyHz) / 4.0;
        double coarseHigh = Math.Max(subLowPass.FrequencyHz, midbassHighPass.FrequencyHz) * 4.0;
        double step = Math.Pow(2.0, 1.0 / 24.0);
        double previous = double.NaN;
        double crossing = double.NaN;
        for (double hz = coarseLow; hz <= coarseHigh; hz *= step)
        {
            double difference = MagnitudeDbOf(lowPass, hz, rate) - MagnitudeDbOf(highPass, hz, rate);
            if (double.IsNaN(crossing) && double.IsFinite(previous) && previous >= 0.0 && difference < 0.0)
            {
                crossing = hz;
            }

            previous = difference;
        }

        if (double.IsNaN(crossing))
        {
            return null;
        }

        double worst = 0.0;
        for (int i = 0; i <= 96; i++)
        {
            double hz = crossing * Math.Pow(2.0, 2.0 * i / 96 - 1.0);
            double magnitude = (CrossoverFilter.Response(lowPass, hz, rate) +
                                CrossoverFilter.Response(highPass, hz, rate)).Magnitude;
            if (magnitude > 0.0 && double.IsFinite(magnitude))
            {
                worst = Math.Max(worst, Math.Abs(20.0 * Math.Log10(magnitude)));
            }
        }

        // The two ways' magnitudes two octaves out, as POSITIVE attenuation: how far the sub sits under the midbass below
        // the crossing and the midbass under the sub above it. The pair's isolation is the WEAKER of the two — a pair is
        // only as separated as its worse side — so a gentler filter reads a smaller number and sorts below a steeper one.
        double belowDb = MagnitudeDbOf(lowPass, crossing / 4.0, rate) - MagnitudeDbOf(highPass, crossing / 4.0, rate);
        double aboveDb = MagnitudeDbOf(highPass, crossing * 4.0, rate) - MagnitudeDbOf(lowPass, crossing * 4.0, rate);
        double isolation = Math.Min(belowDb, aboveDb);

        return (crossing, worst, double.IsFinite(isolation) ? isolation : double.NegativeInfinity);
    }

    // The points the short list reads: p5 on both sides, as the design has it (Req. 15.2). A project whose captures do not
    // name p5 — a test's synthetic pair, or one taken under another protocol — is read at every point it does have, so the
    // short list never comes back empty for lack of one name.
    private static IEnumerable<JunctionPoint> ShortlistPoints(JunctionSide left, JunctionSide right)
    {
        var atP5 = left.Points.Concat(right.Points)
            .Where(point => string.Equals(point.PointId, "p5", StringComparison.Ordinal))
            .ToArray();
        return atP5.Length > 0 ? atP5 : left.Points.Concat(right.Points).ToArray();
    }

    // The best alignment of the pair on the short list's points, both sides, on the solver's coarse delay league: the score is the worst
    // Largura_30 the pair reaches, so a pair that cannot be aligned reads badly whichever delay the solver would pick
    // (Req. 15.2).
    private static double? P5Score(Pair pair, PlannerInputs inputs, DeviceProfile profile)
    {
        int rate = profile.Grid.ProcessorSampleRateHz;
        var lowPassChain = new ChannelChain(LowPass: pair.SubLp);
        var highPassChain = new ChannelChain(HighPass: pair.MbHp);

        var pairs = new List<(PointSpectrum Sub, PointSpectrum Mid)>(
            ShortlistPoints(inputs.BassLeft, inputs.BassRight).Select(point => (
                ChainSimulator.Simulate(point.Sub.Spectrum, lowPassChain, rate),
                ChainSimulator.Simulate(point.Midbass.Spectrum, highPassChain, rate))));
        if (pairs.Count == 0)
        {
            return null;
        }

        IReadOnlyList<double> frequencies = pairs[0].Sub.FrequenciesHz;
        int column = CrossingColumnOf(pairs, JunctionClass.Bass);
        if (column < 0)
        {
            return 0.0;
        }

        var lower = new Complex[pairs.Count][];
        var upper = new Complex[pairs.Count][];
        for (int i = 0; i < pairs.Count; i++)
        {
            lower[i] = ValuesOf(pairs[i].Sub);
            upper[i] = ValuesOf(pairs[i].Mid);
        }

        // The score is the pair's WORST SUMMED LOSS over the alignment league, not the phase width. A width alone rewards
        // any coincident pair whose phase just happens to hold (a first-order pair is in phase across the whole band) while
        // the real junction — a steep pair whose corners meet — is what actually sums. The loss is the junction's own
        // criterion (Req. 13.7), so a pair that cannot sum reads badly however wide its phase window is.
        double best = double.NegativeInfinity;
        int coarseTicks = Math.Max(1, profile.Grid.ToDelayTicks(SubIntegrationSolver.CoarseStepMs));
        double crossingHz = frequencies[column];
        for (int ticks = 0; ticks <= profile.Grid.MaxDelayTicks; ticks += coarseTicks)
        {
            double delayMs = profile.Grid.DelayMs(ticks);
            foreach (bool invert in new[] { false, true })
            {
                double worst = double.PositiveInfinity;
                double total = 0.0;
                int counted = 0;
                for (int i = 0; i < pairs.Count; i++)
                {
                    Complex[] shifted = Shift(upper[i], frequencies, delayMs);
                    if (invert)
                    {
                        for (int bin = 0; bin < shifted.Length; bin++)
                        {
                            shifted[bin] = -shifted[bin];
                        }
                    }

                    double loss = JunctionMetrics.SumLossDb(lower[i], shifted, frequencies, crossingHz);
                    if (double.IsFinite(loss))
                    {
                        worst = Math.Min(worst, loss);
                        total += loss;
                        counted++;
                    }
                }

                if (counted > 0)
                {
                    double score = 0.5 * (worst + total / counted);
                    best = Math.Max(best, score);
                }
            }
        }

        return double.IsNegativeInfinity(best) ? null : best;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Upper junctions (Req. 15.4, 15.8, 15.10; Property 29)
    // ---------------------------------------------------------------------------------------------------------------

    private sealed record UpperScored(
        FilterSetting LowerLowPass,
        FilterSetting UpperHighPass,
        double CrossingHz,
        double MarginOct,
        double MedianWidthOct,
        double WorstLossDb,
        double MedianLossDb,
        double PowerSumDb,
        double BassDropOct,
        double LeftScore,
        double RightScore,
        IReadOnlyList<CurveValue> PredictedSum);

    private sealed record UpperResolution(JunctionCandidates Candidates);

    private static UpperResolution ResolveUpper(
        UpperJunctionInputs inputs,
        JunctionClass junction,
        string id,
        ChannelRole lowerRole,
        PlannerInputs plannerInputs,
        BassResolution bass,
        DeviceProfile profile,
        PlannerOptions options,
        PlannerPorts ports,
        List<string> warnings,
        List<string> log)
    {
        int rate = profile.Grid.ProcessorSampleRateHz;
        (double lowHz, double highHz) = JunctionWindow(inputs, junction, profile, ports, log);
        if (!(highHz > lowHz))
        {
            warnings.Add($"A janela da junção {junction.Name} ficou vazia: nenhuma frequência da grade do perfil serve.");
            return new UpperResolution(
                new JunctionCandidates(id, JunctionName(junction), Array.Empty<CrossoverCandidate>()));
        }

        IReadOnlyList<(FilterSetting LowPass, FilterSetting HighPass)> proposed =
            ProposeUpper(inputs, profile, lowHz, highHz, ports, log);

        var accepted = new List<UpperScored>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach ((FilterSetting lowPass, FilterSetting highPass) in proposed)
        {
            if (!IsOnGrid(profile, lowPass) || !IsOnGrid(profile, highPass))
            {
                continue;
            }

            // One octave either way each driver must be at least 24 dB below the other (Req. 15.8).
            if (!MeetsSeparation(lowPass, highPass, rate, options.UpperSeparationDb))
            {
                continue;
            }

            string key = $"{KeyOf(lowPass)}|{KeyOf(highPass)}";
            if (!keys.Add(key) || ScoreUpper(inputs, junction, lowPass, highPass, rate) is not { } reading)
            {
                continue;
            }

            // The bass junction is recomputed with this candidate's own midbass low-pass; a candidate that costs it more
            // than 0.1 octave of Margin, in the worst case or in the median, is refused (Req. 15.4).
            double drop = 0.0;
            if (junction == JunctionClass.MidbassMid && bass.Best is { } best && bass.BestRequest is { } bestRequest)
            {
                drop = BassMarginDrop(bestRequest, best, lowPass, ports);
                if (drop > options.BassMarginDropOct)
                {
                    log.Add($"Candidato {lowPass.FrequencyHz:F0} Hz rejeitado: custa {drop:F3} oct da margem do grave.");
                    continue;
                }
            }

            accepted.Add(new UpperScored(
                lowPass, highPass, reading.CrossingHz, reading.MarginOct, reading.MedianWidthOct,
                reading.WorstLossDb, reading.MedianLossDb, reading.PowerSumDb, drop,
                reading.LeftScore, reading.RightScore, reading.PredictedSum));
        }

        // MINIMAX first (Req. 15.5): the candidate whose WORSE side is best leads, so a candidate that is excellent on one
        // seat and poor on the other cannot win. One filter is written to both sides, so the choice carries no per-side
        // filter. Inside the minimax order the design's own ruler breaks ties — the Margin of the Largura_30 below 1 kHz,
        // the power sum above it (Req. 15.2).
        bool byPowerSum = junction.PowerSum;
        var worstSideByKey = new Dictionary<string, double>(StringComparer.Ordinal);
        var minimaxKeys = new List<string>(accepted.Count);
        foreach (UpperScored candidate in accepted)
        {
            string key = $"{KeyOf(candidate.LowerLowPass)}|{KeyOf(candidate.UpperHighPass)}";
            worstSideByKey[key] = Math.Min(candidate.LeftScore, candidate.RightScore);
            minimaxKeys.Add(key);
        }

        if (accepted.Count > 0)
        {
            var scores = accepted.Select(candidate => new SideScores(
                $"{KeyOf(candidate.LowerLowPass)}|{KeyOf(candidate.UpperHighPass)}",
                candidate.LeftScore,
                candidate.RightScore));
            SymmetricChoice leader = ChooseMinimax(scores);
            log.Add($"Junção {junction.Name}: o candidato minimax é {leader.Key} (pior lado {leader.WorstSideScore:F3}).");
        }

        accepted.Sort((left, right) =>
        {
            double leftWorst = worstSideByKey[$"{KeyOf(left.LowerLowPass)}|{KeyOf(left.UpperHighPass)}"];
            double rightWorst = worstSideByKey[$"{KeyOf(right.LowerLowPass)}|{KeyOf(right.UpperHighPass)}"];
            int byWorst = rightWorst.CompareTo(leftWorst);
            if (byWorst != 0)
            {
                return byWorst;
            }

            if (byPowerSum)
            {
                int byPower = CompareDescending(left.PowerSumDb, right.PowerSumDb);
                if (byPower != 0)
                {
                    return byPower;
                }
            }

            int byMargin = right.MarginOct.CompareTo(left.MarginOct);
            if (byMargin != 0)
            {
                return byMargin;
            }

            int byWidth = right.MedianWidthOct.CompareTo(left.MedianWidthOct);
            return byWidth != 0 ? byWidth : string.CompareOrdinal(KeyOf(left.LowerLowPass), KeyOf(right.LowerLowPass));
        });

        // A candidate whose driver passes 10 % of THD is demoted below every clean one (Req. 15.10).
        var ordered = new List<UpperScored>(accepted.Count);
        foreach (UpperScored candidate in accepted)
        {
            if (!IsDistorted(plannerInputs.Thd, candidate, junction, options))
            {
                ordered.Add(candidate);
            }
        }

        foreach (UpperScored candidate in accepted)
        {
            if (IsDistorted(plannerInputs.Thd, candidate, junction, options))
            {
                ordered.Add(candidate);
            }
        }

        (double leftMs, double rightMs) = MedianArrivals(plannerInputs.Arrivals ?? [], lowerRole);
        int differenceTicks = LeftRightDifferenceTicks(leftMs, rightMs, profile.Grid);
        double differenceMs = profile.Grid.DelayMs(differenceTicks);

        var top = new List<CrossoverCandidate>(options.TopN);
        foreach (UpperScored candidate in ordered)
        {
            if (top.Count >= options.TopN)
            {
                break;
            }

            double? thd = JunctionThdAt(plannerInputs.Thd, CrossingOf(candidate.LowerLowPass, candidate.UpperHighPass), junction);
            top.Add(new CrossoverCandidate(
                Rank: top.Count + 1,
                Junction: id,
                LowerLowPass: candidate.LowerLowPass,
                UpperHighPass: candidate.UpperHighPass,
                CrossingHz: candidate.CrossingHz,
                WorstMarginOct: candidate.MarginOct,
                MedianWidthOct: candidate.MedianWidthOct,
                WorstLossDb: candidate.WorstLossDb,
                MedianLossDb: candidate.MedianLossDb,
                PowerSumDb: byPowerSum && double.IsFinite(candidate.PowerSumDb) ? candidate.PowerSumDb : null,
                ThdWarning: thd is { } value && value > options.ThdWarnPercent,
                ThdPercent: thd,
                BassMarginDropOct: candidate.BassDropOct,
                LeftMinusRightDelayTicks: differenceTicks,
                LeftMinusRightDelayMs: differenceMs,
                Bass: null,
                PredictedSum: ResampleToDisplay(candidate.PredictedSum)));
        }

        if (top.Count == 0)
        {
            warnings.Add(
                $"Nenhum candidato da junção {junction.Name} passou pela separação de uma oitava e pela proteção do grave.");
        }

        log.Add($"Junção {junction.Name}: {proposed.Count} proposto(s), {accepted.Count} aceito(s) pelas regras.");
        return new UpperResolution(new JunctionCandidates(id, JunctionName(junction), Array.AsReadOnly(top.ToArray())));
    }

    private static bool IsDistorted(
        IReadOnlyList<ChannelThd>? thd, UpperScored candidate, JunctionClass junction, PlannerOptions options)
    {
        double? value = JunctionThdAt(
            thd, CrossingOf(candidate.LowerLowPass, candidate.UpperHighPass), junction);
        return value is { } percent && percent > options.ThdWarnPercent;
    }

    private static (double LowHz, double HighHz) JunctionWindow(
        UpperJunctionInputs inputs, JunctionClass junction, DeviceProfile profile, PlannerPorts ports, List<string> log)
    {
        double low = junction.LowPassBounds.Lo;
        double high = junction.LowPassBounds.Hi;

        // The auto-setup only refines the window when it can read both ways' magnitudes.
        try
        {
            if (inputs.TuneSides is { Count: > 0 } sides &&
                sides[0].LowerMagnitude is { Count: > 1 } upperMagnitude &&
                sides[0].UpperMagnitude is { Count: > 1 } lowerMagnitude)
            {
                CrossoverAutoSetupOptions setup = CrossoverCandidateSpace.AutoSetupOptions(profile, sides[0].SampleRate);
                JunctionWindowResolution resolved = ports.ResolveWindow(
                    [
                        new AutoSetupSource(upperMagnitude, DriverType.Midbass),
                        new AutoSetupSource(lowerMagnitude, DriverType.Midrange)
                    ],
                    0,
                    setup);
                if (resolved.HighHz > resolved.LowHz)
                {
                    low = Math.Max(low, resolved.LowHz);
                    high = Math.Min(high, resolved.HighHz);
                    log.Add(
                        $"Janela {junction.Name}: {resolved.LowHz:F0}–{resolved.HighHz:F0} Hz pela resolução do ajuste automático.");
                }
            }
        }
        catch (ArgumentException)
        {
            // A window the auto-setup refuses leaves the class's own bounds in place.
        }

        return (low, high);
    }

    private static IReadOnlyList<(FilterSetting LowPass, FilterSetting HighPass)> ProposeUpper(
        UpperJunctionInputs inputs, DeviceProfile profile, double lowHz, double highHz, PlannerPorts ports, List<string> log)
    {
        if (inputs.TuneSides is { Count: > 0 } sides)
        {
            JunctionTuneOptions options = CrossoverCandidateSpace.TuneOptions(profile, lowHz, highHz);
            try
            {
                JunctionTuneResult tuned = ports.UpperTune(sides, options);
                var proposed = new List<(FilterSetting, FilterSetting)>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (JunctionTuneCandidate candidate in new[] { tuned.Current, tuned.Best }.Concat(tuned.RunnersUp))
                {
                    if (candidate.LowerLowPass is not { } lowPass || candidate.UpperHighPass is not { } highPass)
                    {
                        continue;
                    }

                    var lower = new FilterSetting(lowPass.Family, lowPass.SlopeDbPerOctave, lowPass.FrequencyHz);
                    var upper = new FilterSetting(highPass.Family, highPass.SlopeDbPerOctave, highPass.FrequencyHz);
                    string key = $"{KeyOf(lower)}|{KeyOf(upper)}";
                    if (seen.Add(key))
                    {
                        proposed.Add((lower, upper));
                    }
                }

                log.Add($"Conjunto do afinador: {proposed.Count} par(es) de cantos.");
                return proposed;
            }
            catch (ArgumentException)
            {
                // A set the tuner refuses falls through to the device's own lattice.
            }
        }

        // No tuner view: the device's own lattice is the candidate set, both corners alike.
        IReadOnlyList<FilterSetting> corners = CrossoverCandidateSpace.Lattice(profile, (lowHz, highHz));
        var lattice = new List<(FilterSetting, FilterSetting)>(corners.Count);
        foreach (FilterSetting corner in corners)
        {
            lattice.Add((corner, corner));
        }

        log.Add($"Reticulado do perfil: {lattice.Count} par(es) de cantos.");
        return lattice;
    }

    private sealed record UpperReading(
        double CrossingHz,
        double MarginOct,
        double MedianWidthOct,
        double WorstLossDb,
        double MedianLossDb,
        double PowerSumDb,
        double LeftScore,
        double RightScore,
        IReadOnlyList<CurveValue> PredictedSum);

    // Scores one candidate on the plants themselves: the ways through their own candidate edges, the crossing column, the
    // Largura_30 and its Margin over the reach, and the worst ear group's power sum above 1 kHz (Req. 15.2, 13.3, 13.11).
    private static UpperReading? ScoreUpper(
        UpperJunctionInputs inputs, JunctionClass junction, FilterSetting lowPass, FilterSetting highPass, int rate)
    {
        IPhaseRotationLaw law = HelixLaw.Instance;
        var lowerChain = new ChannelChain(LowPass: lowPass);
        var upperChain = new ChannelChain(HighPass: highPass);

        // Every point of both sides, simulated once through the candidate's own edges; the ONE crossing column every point
        // reads is taken from their RMS difference, exactly as the solver does (Req. 13.1).
        var pairs = new List<(PointSpectrum Sub, PointSpectrum Mid)>();
        var earGroups = new List<PowerSumGroup>();
        var sideCounts = new int[2];
        int side = 0;
        foreach ((IReadOnlyList<UpperJunctionPoint> points, string name) in new[]
                 {
                     (inputs.Left, "esquerdo"), (inputs.Right, "direito")
                 })
        {
            var sidePairs = new List<(PointSpectrum Sub, PointSpectrum Mid)>(points.Count);
            foreach (UpperJunctionPoint point in points)
            {
                sidePairs.Add((
                    ChainSimulator.Simulate(point.Lower.Spectrum, lowerChain, rate, law),
                    ChainSimulator.Simulate(point.Upper.Spectrum, upperChain, rate, law)));
            }

            if (sidePairs.Count > 0)
            {
                earGroups.Add(new PowerSumGroup(
                    name,
                    Array.AsReadOnly(sidePairs.Select(pair => ArrayOf(pair.Sub)).ToArray()),
                    Array.AsReadOnly(sidePairs.Select(pair => ArrayOf(pair.Mid)).ToArray())));
            }

            sideCounts[side++] = sidePairs.Count;
            pairs.AddRange(sidePairs);
        }

        if (pairs.Count == 0)
        {
            return null;
        }

        int column = CrossingColumnOf(pairs, junction);
        if (column < 0)
        {
            return null;
        }

        IReadOnlyList<double> frequencies = pairs[0].Sub.FrequenciesHz;
        double crossing = frequencies[column];
        var widths = new List<double>(pairs.Count);
        var losses = new List<double>(pairs.Count);

        // Per SIDE, not only as a whole: the candidate is chosen on its WORST side (Req. 15.5), so the two readings are
        // kept apart and the minimax choice below compares them. A side that was not measured keeps the other's worst.
        var leftWidths = new List<double>(sideCounts[0]);
        var rightWidths = new List<double>(sideCounts[1]);
        int cursor = 0;
        foreach ((PointSpectrum sub, PointSpectrum mid) in pairs)
        {
            Complex[] lower = ValuesOf(sub);
            Complex[] upper = ValuesOf(mid);
            double width = JunctionMetrics.Width30Oct(lower, upper, column);
            widths.Add(width);
            losses.Add(JunctionMetrics.SumLossDb(lower, upper, frequencies, crossing));
            if (cursor < sideCounts[0])
            {
                leftWidths.Add(width);
            }
            else
            {
                rightWidths.Add(width);
            }

            cursor++;
        }

        // The Margin (Req. 13.3): the smallest worst-case width a delay within the reach reaches, never above this
        // candidate's own width. The ways are already aligned by their measured arrival, so the league is read around zero.
        double margin = MarginOf(inputs, junction, lowerChain, upperChain, rate, column);

        double powerSum = double.NaN;
        if (junction.PowerSum && earGroups.Count > 0)
        {
            powerSum = JunctionMetrics.WorstGroupPowerSumDb(earGroups, frequencies, 0.0, crossing);
        }

        // Below 1 kHz the junction is scored by the Largura_30's Margin; above it, by the coherent power sum (Req. 13.11).
        double overall = junction.PowerSum && double.IsFinite(powerSum) ? powerSum : margin;
        double leftScore = leftWidths.Count > 0 ? Minimum(leftWidths) : overall;
        double rightScore = rightWidths.Count > 0 ? Minimum(rightWidths) : overall;

        IReadOnlyList<CurveValue> sum = DisplayOf(JunctionReader.Sum(pairs[0].Sub, pairs[0].Mid));
        return new UpperReading(
            crossing, margin, Median(widths), Minimum(losses), Median(losses), powerSum, leftScore, rightScore, sum);
    }


    private static double MarginOf(
        UpperJunctionInputs inputs,
        JunctionClass junction,
        ChannelChain lowerChain,
        ChannelChain upperChain,
        int rate,
        int column)
    {
        int reachTicks = Math.Max(1, (int)Math.Round(junction.ReachMs / 0.01));
        int step = Math.Max(1, reachTicks / 4);
        double margin = double.PositiveInfinity;
        foreach (int ticks in new[] { 0, step, -step, 2 * step, -2 * step, reachTicks, -reachTicks })
        {
            double delayMs = ticks * 0.01;
            double worst = double.PositiveInfinity;
            foreach ((IReadOnlyList<UpperJunctionPoint> points, _) in new[]
                     {
                         (inputs.Left, "esquerdo"), (inputs.Right, "direito")
                     })
            {
                foreach (UpperJunctionPoint point in points)
                {
                    PointSpectrum lower = ChainSimulator.Simulate(point.Lower.Spectrum, lowerChain, rate);
                    PointSpectrum upper = ChainSimulator.Simulate(point.Upper.Spectrum, upperChain, rate);
                    Complex[] shifted = Shift(ValuesOf(upper), lower.FrequenciesHz, delayMs);
                    worst = Math.Min(worst, JunctionMetrics.Width30Oct(ValuesOf(lower), shifted, column));
                    if (worst == 0.0)
                    {
                        break;
                    }
                }

                if (worst == 0.0)
                {
                    break;
                }
            }

            if (double.IsFinite(worst))
            {
                margin = Math.Min(margin, worst);
            }
        }

        return double.IsInfinity(margin) ? 0.0 : margin;
    }

    private static double BassMarginDrop(
        SubSolveRequest request, SubCandidate before, FilterSetting midbassLowPass, PlannerPorts ports)
    {
        try
        {
            SubSolveRequest withLowPass = request with
            {
                Filters = request.Filters with { MidbassLowPass = midbassLowPass }
            };
            JunctionScore after = ports.BassEvaluate(
                withLowPass, before.FrontShiftTicks, before.SubInvert, before.SubLevelDb, null);
            double worstDrop = before.MarginOct - after.MarginOct;
            double medianDrop = before.MedianWidthOct - after.MedianWidthOct;
            return Math.Max(0.0, Math.Max(worstDrop, medianDrop));
        }
        catch (ArgumentOutOfRangeException)
        {
            // A shift the grid refuses cannot be re-read: the candidate is treated as costing the whole drop.
            return double.PositiveInfinity;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The 130–250 Hz warning (Req. 15.9)
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// True when the midbass, filtered by the two edges the plan gives it, falls more than the limit below the target's own
    /// shape in some third-octave band between the warning edges (Req. 15.9). The target is levelled against the midbass's
    /// passband above the warning band, so a uniformly loud or quiet car is not "cut too much" and only the shape counts.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static bool MidbassTooCut(
        FilterSetting midbassHighPass,
        double midbassLowPassHz,
        PlannerInputs inputs,
        DeviceProfile profile,
        PlannerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(midbassHighPass);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(profile);
        options ??= new PlannerOptions();

        GridResult<FilterSetting> lowPassCheck = profile.Grid.CheckFilter(new FilterSetting(
            midbassHighPass.Family, midbassHighPass.SlopeDbPerOctave, midbassLowPassHz));
        if (!lowPassCheck.IsAccepted)
        {
            return false;
        }

        IReadOnlyList<double?>? response = MidbassResponseOn(
            new ChannelChain(HighPass: midbassHighPass, LowPass: lowPassCheck.Value), inputs, profile);
        if (response is null)
        {
            return false;
        }

        IReadOnlyList<double> grid = inputs.BassLeft.Points.Count > 0
            ? inputs.BassLeft.Points[0].Midbass.Spectrum.FrequenciesHz
            : JunctionReader.GridOf(JunctionClass.Bass);

        // The offset between the response and the target over the passband above the warning band: the comparison is of
        // shape, never of how loud the car happens to be.
        var reference = new List<double>();
        for (int i = 0; i < grid.Count && i < response.Count; i++)
        {
            if (grid[i] < options.MidbassReferenceLowHz || grid[i] > options.MidbassReferenceHighHz ||
                response[i] is not { } db)
            {
                continue;
            }

            reference.Add(db - TargetAt(inputs.TargetDb, i));
        }

        if (reference.Count == 0)
        {
            return false;
        }

        double offset = Median(reference);
        double ratio = Math.Pow(2.0, 1.0 / 3.0);
        for (double center = options.MidbassWarnLowHz; center <= options.MidbassWarnHighHz + 1e-9; center *= ratio)
        {
            double low = center / Math.Sqrt(ratio);
            double high = center * Math.Sqrt(ratio);
            var deviations = new List<double>();
            for (int i = 0; i < grid.Count && i < response.Count; i++)
            {
                if (grid[i] < low || grid[i] > high || response[i] is not { } db)
                {
                    continue;
                }

                deviations.Add(db - TargetAt(inputs.TargetDb, i) - offset);
            }

            if (deviations.Count > 0 && Median(deviations) < -options.MidbassWarnDb)
            {
                return true;
            }
        }

        return false;
    }

    // The midbass filtered by the given chain, as the spatial median across the points of both sides, on the bass grid.
    private static IReadOnlyList<double?>? MidbassResponseOn(
        ChannelChain chain, PlannerInputs inputs, DeviceProfile profile)
    {
        int rate = profile.Grid.ProcessorSampleRateHz;
        IReadOnlyList<double> grid = inputs.BassLeft.Points.Count > 0
            ? inputs.BassLeft.Points[0].Midbass.Spectrum.FrequenciesHz
            : JunctionReader.GridOf(JunctionClass.Bass);
        var perBin = new List<double>[grid.Count];
        for (int i = 0; i < perBin.Length; i++)
        {
            perBin[i] = [];
        }

        bool any = false;
        foreach (JunctionSide side in new[] { inputs.BassLeft, inputs.BassRight })
        {
            foreach (JunctionPoint point in side.Points)
            {
                PointSpectrum filtered = ChainSimulator.Simulate(point.Midbass.Spectrum, chain, rate);
                for (int i = 0; i < filtered.Count && i < perBin.Length; i++)
                {
                    double db = filtered[i].MagnitudeDb;
                    if (double.IsFinite(db))
                    {
                        perBin[i].Add(db);
                        any = true;
                    }
                }
            }
        }

        if (!any)
        {
            return null;
        }

        var response = new double?[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            response[i] = perBin[i].Count > 0 ? Median(perBin[i]) : null;
        }

        return response;
    }

    private static double TargetAt(IReadOnlyList<double?>? target, int index) =>
        target is not null && index < target.Count && target[index] is { } value && double.IsFinite(value) ? value : 0.0;

    // ---------------------------------------------------------------------------------------------------------------
    // Small shared helpers
    // ---------------------------------------------------------------------------------------------------------------

    private static int CrossingColumnOf(
        IReadOnlyList<(PointSpectrum Sub, PointSpectrum Mid)> pairs, JunctionClass junction)
    {
        if (pairs.Count == 0 || pairs[0].Sub.Count == 0)
        {
            return -1;
        }

        IReadOnlyList<double> frequencies = pairs[0].Sub.FrequenciesHz;
        int count = frequencies.Count;
        var differences = new double[count];
        var seen = new int[count];
        foreach ((PointSpectrum sub, PointSpectrum mid) in pairs)
        {
            for (int i = 0; i < count && i < sub.Count && i < mid.Count; i++)
            {
                double a = sub.Values[i]?.Magnitude ?? double.NaN;
                double b = mid.Values[i]?.Magnitude ?? double.NaN;
                if (!(a > 0.0) || !(b > 0.0))
                {
                    continue;
                }

                differences[i] += 20.0 * Math.Log10(a / b);
                seen[i]++;
            }
        }

        var lower = new double[count];
        var upper = new double[count];
        for (int i = 0; i < count; i++)
        {
            lower[i] = seen[i] > 0 ? differences[i] / seen[i] : double.NaN;
            upper[i] = 0.0;
        }

        int first = FirstAtOrAbove(frequencies, junction.CrossingWindow.Lo);
        int last = LastAtOrBelow(frequencies, junction.CrossingWindow.Hi);
        return JunctionMetrics.CrossingIndex(lower, upper, Math.Max(0, first), Math.Min(count - 1, last)) ?? -1;
    }

    private static Complex[] Shift(IReadOnlyList<Complex> values, IReadOnlyList<double> frequencies, double delayMs)
    {
        var shifted = new Complex[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            shifted[i] = values[i] * Complex.FromPolarCoordinates(1.0, -Math.Tau * frequencies[i] * delayMs / 1000.0);
        }

        return shifted;
    }

    private static Complex[] ValuesOf(PointSpectrum spectrum)
    {
        var values = new Complex[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i] ?? Complex.Zero;
        }

        return values;
    }

    private static Complex?[] ArrayOf(PointSpectrum spectrum)
    {
        var values = new Complex?[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i];
        }

        return values;
    }

    private static CrossoverEdge EdgeOf(FilterSetting filter) =>
        new(filter.Family, filter.FrequencyHz, filter.SlopeDbPerOctave);

    private static double MagnitudeDbOf(CrossoverSpec spec, double frequencyHz, int processorSampleRateHz)
    {
        double magnitude = CrossoverFilter.Response(spec, frequencyHz, processorSampleRateHz).Magnitude;
        return magnitude > 0.0 ? 20.0 * Math.Log10(magnitude) : double.NegativeInfinity;
    }

    private static double CrossingOf(Pair pair) => Math.Sqrt(pair.SubLp.FrequencyHz * pair.MbHp.FrequencyHz);

    private static double CrossingOf(FilterSetting lowPass, FilterSetting highPass) =>
        Math.Sqrt(lowPass.FrequencyHz * highPass.FrequencyHz);

    private static double? JunctionThdAt(IReadOnlyList<ChannelThd>? thd, double crossingHz, JunctionClass junction)
    {
        if (thd is null || thd.Count == 0 || !double.IsFinite(crossingHz))
        {
            return null;
        }

        double low = Math.Max(junction.CrossingWindow.Lo, crossingHz / Math.Sqrt(2.0));
        double high = Math.Min(junction.CrossingWindow.Hi, crossingHz * Math.Sqrt(2.0));
        double worst = double.NaN;
        foreach (ChannelThd channel in thd)
        {
            foreach (SignalPoint point in channel.PercentOnHz)
            {
                if (point.X < low || point.X > high || !double.IsFinite(point.Y))
                {
                    continue;
                }

                worst = double.IsNaN(worst) ? point.Y : Math.Max(worst, point.Y);
            }
        }

        return double.IsNaN(worst) ? null : worst;
    }

    private static string KeyOf(Pair pair) => $"{KeyOf(pair.SubLp)}|{KeyOf(pair.MbHp)}";

    private static string KeyOf(FilterSetting filter) =>
        $"{filter.Family}|{filter.SlopeDbPerOctave}|{filter.FrequencyHz:F3}";

    private static string JunctionName(JunctionClass junction) =>
        junction == JunctionClass.MidbassMid ? "Midbass e midrange"
        : junction == JunctionClass.MidTweeter ? "Midrange e tweeter"
        : junction.Name;

    private static double MedianOfPoints(IReadOnlyDictionary<string, double> values)
    {
        var readings = new List<double>(values.Count);
        foreach (string point in ArrivalPoints)
        {
            if (values.TryGetValue(point, out double ms) && double.IsFinite(ms))
            {
                readings.Add(ms);
            }
        }

        return readings.Count > 0 ? Median(readings) : double.NaN;
    }

    private static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return double.NaN;
        }

        var sorted = new double[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            sorted[i] = values[i];
        }

        Array.Sort(sorted);
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : 0.5 * (sorted[middle - 1] + sorted[middle]);
    }

    private static double Minimum(IReadOnlyList<double> values)
    {
        double min = double.PositiveInfinity;
        foreach (double value in values)
        {
            min = Math.Min(min, value);
        }

        return min;
    }

    // Descending order with an unavailable reading (NaN) always last, so a candidate with no power sum never leads.
    private static int CompareDescending(double left, double right)
    {
        bool leftHas = double.IsFinite(left);
        bool rightHas = double.IsFinite(right);
        if (!leftHas || !rightHas)
        {
            return leftHas == rightHas ? 0 : leftHas ? -1 : 1;
        }

        return right.CompareTo(left);
    }

    private static int FirstAtOrAbove(IReadOnlyList<double> values, double threshold)
    {
        for (int i = 0; i < values.Count; i++)
        {
            if (values[i] >= threshold)
            {
                return i;
            }
        }

        return 0;
    }

    private static int LastAtOrBelow(IReadOnlyList<double> values, double threshold)
    {
        for (int i = values.Count - 1; i >= 0; i--)
        {
            if (values[i] <= threshold)
            {
                return i;
            }
        }

        return values.Count - 1;
    }

    private static IReadOnlyList<CurveValue> DisplayOf(PointSpectrum sum)
    {
        var points = new CurveValue[sum.Count];
        for (int i = 0; i < sum.Count; i++)
        {
            points[i] = new CurveValue(sum.FrequenciesHz[i], sum[i].MagnitudeDb);
        }

        return Array.AsReadOnly(points);
    }

    // The sum on the Grade_Log (Req. 15.11): linear in dB over log frequency, a null where either neighbour is null.
    private static IReadOnlyList<CurveValue> ResampleToDisplay(IReadOnlyList<CurveValue> decision)
    {
        IReadOnlyList<double> grid = LogGrid.Default;
        var result = new CurveValue[grid.Count];
        if (decision.Count == 0)
        {
            for (int i = 0; i < grid.Count; i++)
            {
                result[i] = new CurveValue(grid[i], null);
            }

            return Array.AsReadOnly(result);
        }

        int cursor = 0;
        for (int i = 0; i < grid.Count; i++)
        {
            double hz = grid[i];
            while (cursor + 1 < decision.Count && decision[cursor + 1].X < hz)
            {
                cursor++;
            }

            if (hz < decision[0].X || hz > decision[^1].X)
            {
                result[i] = new CurveValue(hz, null);
                continue;
            }

            if (cursor + 1 >= decision.Count)
            {
                result[i] = new CurveValue(hz, decision[^1].Y);
                continue;
            }

            CurveValue left = decision[cursor];
            CurveValue right = decision[cursor + 1];
            if (left.Y is not { } leftDb || right.Y is not { } rightDb)
            {
                result[i] = new CurveValue(hz, null);
                continue;
            }

            double position = (Math.Log(hz) - Math.Log(left.X)) / (Math.Log(right.X) - Math.Log(left.X));
            result[i] = new CurveValue(hz, leftDb + (rightDb - leftDb) * position);
        }

        return Array.AsReadOnly(result);
    }
}
