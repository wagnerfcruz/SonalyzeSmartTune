using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Junctions;

/// <summary>How serious a <see cref="WizardMessage"/> is, as the design's badge vocabulary reads it (Req. 15.9, 15.10).</summary>
public enum WizardMessageSeverity
{
    /// <summary>Information: the user should know it, nothing is wrong.</summary>
    Info = 0,

    /// <summary>A warning: the plan is usable but something should be looked at.</summary>
    Warning = 1
}

/// <summary>
/// One message the wizard shows the user (design C3): a stable English <paramref name="Code"/> for tests and the CLI, the
/// severity the badge paints, the reason in Portuguese and the junction it belongs to when it belongs to one.
/// </summary>
/// <param name="Code">A stable code, e.g. <c>MIDBASS_CUT</c>.</param>
/// <param name="Severity">How serious it is.</param>
/// <param name="Message">The reason in Portuguese.</param>
/// <param name="Junction">The junction the message is about; null for a message about the plan as a whole.</param>
public sealed record WizardMessage(string Code, WizardMessageSeverity Severity, string Message, string? Junction = null);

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
/// <param name="LowerChannelIds">The channel ids of the lower way, so the THD lookup reads only the drivers in the
/// junction (Req. 15.10).</param>
/// <param name="UpperChannelIds">The channel ids of the upper way.</param>
/// <param name="TuneSides">The tuner's own view, when the caller wants the junction tuner to propose the candidate set;
/// null proposes it from the device's lattice instead.</param>
public sealed record UpperJunctionInputs(
    JunctionClass Junction,
    IReadOnlyList<UpperJunctionPoint> Left,
    IReadOnlyList<UpperJunctionPoint> Right,
    IReadOnlyList<string>? LowerChannelIds = null,
    IReadOnlyList<string>? UpperChannelIds = null,
    IReadOnlyList<JunctionTuneSide>? TuneSides = null);

/// <summary>What the crossover planner reads (Req. 15.1–15.13).</summary>
/// <param name="BassLeft">The sub↔midbass junction's left plants; the same record the sub solver reads.</param>
/// <param name="BassRight">The sub↔midbass junction's right plants.</param>
/// <param name="MidbassMid">The midbass↔midrange plants; null skips that junction.</param>
/// <param name="MidTweeter">The mid↔tweeter plants; null skips that junction.</param>
/// <param name="Arrivals">Each role's p1/p5/p9 arrivals, for the left/right delay difference (Req. 15.6); empty leaves a
/// candidate offset unavailable.</param>
/// <param name="Thd">Each channel's measured distortion, for the demotion of Req. 15.10; null skips it.</param>
/// <param name="TargetDb">The target curve on the bass decision grid; null reads a flat one. It only feeds the 130–250 Hz
/// warning (Req. 15.9).</param>
/// <param name="TargetFrequenciesHz">The frequencies <paramref name="TargetDb"/> was sampled at, in Hz; null leaves the
/// curve trusted by length alone. When supplied, a target whose grid does not match the response's is refused rather than
/// read by raw index — two grids of the same length are not the same grid (Req. 13.8).</param>
/// <param name="FrontLargestInternalDelayMs">The largest delay already dialled on the front block, in ms.</param>
/// <param name="SubChannelIds">The subwoofer's channel ids, so the bass junction's THD lookup reads only its own drivers
/// (Req. 15.10).</param>
/// <param name="MidbassChannelIds">The midbasses' channel ids.</param>
/// <param name="FsHzByChannel">Each driver's free-air resonance, in Hz, by channel id (T20). A way whose Fs is stated
/// refuses a high-pass below the floor its slope allows (2×Fs at 24 dB/oct, 3×Fs at 12 dB/oct, 4×Fs at 6 dB/oct); a
/// channel left out has no floor to enforce.</param>
/// <param name="Subsonic">The subwoofer's subsonic high-pass (T20), which enters the bass junction's simulation because
/// its phase rotation moves the crossing; null for none.</param>
public sealed record PlannerInputs(
    JunctionSide BassLeft,
    JunctionSide BassRight,
    UpperJunctionInputs? MidbassMid = null,
    UpperJunctionInputs? MidTweeter = null,
    IReadOnlyList<RoleArrivals>? Arrivals = null,
    IReadOnlyList<ChannelThd>? Thd = null,
    IReadOnlyList<double?>? TargetDb = null,
    double FrontLargestInternalDelayMs = 0.0,
    IReadOnlyList<string>? SubChannelIds = null,
    IReadOnlyList<string>? MidbassChannelIds = null,
    IReadOnlyList<double>? TargetFrequenciesHz = null,
    IReadOnlyDictionary<string, double>? FsHzByChannel = null,
    FilterSetting? Subsonic = null);

/// <summary>The planner's knobs, all of them the design's numbers (Req. 15).</summary>
/// <param name="TopN">How many candidates each junction delivers (Req. 15.11).</param>
/// <param name="ShortlistPerBand">How many bass pairs survive the short list per crossing band (Req. 15.2).</param>
/// <param name="ShortlistBandOct">The width of one crossing band of the short list, in octaves (Req. 15.2).</param>
/// <param name="BassFullEvaluations">How many short-listed pairs get the full solver run (Req. 15.2). The default,
/// <see cref="DefaultBassFullEvaluations"/>, keeps the search to a few minutes and spreads it over every crossing band; the
/// log says how many pairs were left out. Null reads EVERY survivor of the short list and its refinement, which takes
/// hours, and zero disables the run: the plan then reports that it could not certify the bass junction rather than
/// pretending it did.</param>
/// <param name="RefineShortlist">Widen each short-listed pair with the ±1/12-octave refinement before the full run
/// (Req. 15.1).</param>
/// <param name="UpperSeparationDb">How far below the other way each driver must sit one octave out (Req. 15.8).</param>
/// <param name="BassMarginDropOct">How much of the bass Margin an upper candidate may cost (Req. 15.4).</param>
/// <param name="BassMarginFloorOct">The in-phase width that is enough by itself, whatever the drop (Req. 15.4): one octave is
/// ±½ octave around the crossing, held at every point and at ±0.10 ms.</param>
/// <param name="ThdWarnPercent">The THD above which a candidate is demoted (Req. 15.10). Null reads each junction's own
/// limit (<see cref="JunctionClass.ThdWarnPercent"/>): 10 % for the bass, 3 % for midbass↔mid and 2 % for mid↔tweeter. A
/// caller that states a number overrides every junction with it.</param>
/// <param name="MidbassWarnLowHz">The lower edge of the band the midbass's level is checked in (Req. 15.9).</param>
/// <param name="MidbassWarnHighHz">Its upper edge.</param>
/// <param name="MidbassWarnDb">How far below the levelled target the midbass must fall to warn (Req. 15.9).</param>
/// <param name="MidbassReferenceLowHz">The lower edge of the passband the target is levelled on (Req. 15.9).</param>
/// <param name="MidbassReferenceHighHz">Its upper edge.</param>
public sealed record PlannerOptions(
    int TopN = 3,
    int ShortlistPerBand = 40,
    double ShortlistBandOct = 0.25,
    int? BassFullEvaluations = PlannerOptions.DefaultBassFullEvaluations,
    bool RefineShortlist = true,
    double UpperSeparationDb = 24.0,
    double BassMarginDropOct = 0.1,
    double? ThdWarnPercent = null,
    double MidbassWarnLowHz = 130.0,
    double MidbassWarnHighHz = 250.0,
    double MidbassWarnDb = 3.0,
    double MidbassReferenceLowHz = 260.0,
    double MidbassReferenceHighHz = 1_000.0,
    double BassMarginFloorOct = 1.0)
{
    /// <summary>About three minutes of search on an 8-core machine. On the synthetic cabin the best of these holds 1.53
    /// octaves of Margin and the best of the whole short list 1.67: both past the octave <see cref="BassMarginFloorOct"/> takes
    /// as enough.</summary>
    public const int DefaultBassFullEvaluations = 48;

    /// <summary>The single bass protection rule (Req. 15.4), shared by the planner and by the final sheet: the junction keeps
    /// its Margin and median width within the allowed drop, or still holds the floor on both.</summary>
    public bool PreservesBass(double margin, double median, double referenceMargin, double referenceMedian) =>
        double.IsFinite(margin) && double.IsFinite(median) &&
        (Math.Min(margin, median) >= BassMarginFloorOct - 1e-9 ||
         (referenceMargin - margin <= BassMarginDropOct + 1e-9 && referenceMedian - median <= BassMarginDropOct + 1e-9));

    /// <summary>The THD that demotes a candidate of <paramref name="junction"/>: the caller's override when
    /// <see cref="ThdWarnPercent"/> states one, the junction's own limit otherwise (Req. 15.10).</summary>
    public double ThdWarnPercentOf(JunctionClass junction)
    {
        ArgumentNullException.ThrowIfNull(junction);
        return ThdWarnPercent ?? junction.ThdWarnPercent;
    }
}

/// <summary>The engines the planner drives. The defaults are the real ones; a test substitutes its own so a property runs
/// without paying the solver's own search.</summary>
/// <param name="BassSolve">The sub solver, for one pair of bass filters (Req. 15.2).</param>
/// <param name="BassEvaluate">The sub solver's exact evaluation of one candidate (Req. 15.4).</param>
/// <param name="UpperTune">The junction tuner, for an upper junction's candidate set.</param>
/// <param name="ResolveWindow">The auto-setup's window resolution.</param>
/// <param name="BassEvaluateAllPass">The exact evaluation of a candidate that also dials an ALL-PASS. When null, a delivered
/// bass candidate carrying an all-pass cannot be re-read for the 0.1-octave protection and the protection is reported
/// uncertified instead of measured on a chain that omits it (Req. 15.4).</param>
public sealed record PlannerPorts(
    Func<SubSolveRequest, SubSolveResult> BassSolve,
    Func<SubSolveRequest, int, bool, double, RotationChoice?, JunctionScore> BassEvaluate,
    Func<IReadOnlyList<JunctionTuneSide>, JunctionTuneOptions, JunctionTuneResult> UpperTune,
    Func<IReadOnlyList<AutoSetupSource>, int, CrossoverAutoSetupOptions, JunctionWindowResolution> ResolveWindow,
    Func<SubSolveRequest, int, bool, double, RotationChoice?, AllPassChoice?, JunctionScore>? BassEvaluateAllPass = null)
{
    /// <summary>The real engines.</summary>
    public static PlannerPorts Default { get; } = new(
        BassSolve: SubIntegrationSolver.Solve,
        BassEvaluate: (request, ticks, invert, level, rotation) =>
            SubIntegrationSolver.EvaluateAt(request, ticks, invert, level, rotation),
        UpperTune: CrossoverJunctionTuner.Tune,
        ResolveWindow: CrossoverAutoSetup.ResolveJunctionWindow,
        BassEvaluateAllPass: (request, ticks, invert, level, rotation, allPass) =>
            SubIntegrationSolver.EvaluateAt(request, ticks, invert, level, rotation, allPass));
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
/// <param name="BassMarginDropOct">How much of the bass junction's Margin this candidate costs, in octaves (Req. 15.4);
/// NaN when the bass junction could not be re-read and the protection is therefore uncertified.</param>
/// <param name="LeftMinusRightDelayTicks">The pair's left/right delay difference, delay_L − delay_R, in device ticks; the
/// design's rule is <c>delay_L − delay_R = −(arrival_L − arrival_R) ± 0.10 ms</c> (Req. 15.6).</param>
/// <param name="LeftMinusRightDelayMs">The same, in ms. Both fields are null for an unavailable adjustment.</param>
/// <param name="Bass">For the bass junction, the sub solver's own candidate; null elsewhere.</param>
/// <param name="PredictedSum">The predicted summed response on the Grade_Log (Req. 15.11), from the FULL chain the junction
/// hands over — the bass edges chosen below and this junction's own edges.</param>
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
    int? LeftMinusRightDelayTicks,
    double? LeftMinusRightDelayMs,
    SubCandidate? Bass,
    IReadOnlyList<CurveValue> PredictedSum);

/// <summary>One junction's candidates, best first (Req. 15.11).</summary>
/// <param name="Junction">The junction's id.</param>
/// <param name="Name">The junction as the user reads it.</param>
/// <param name="Top">The candidates, best first, at most <see cref="PlannerOptions.TopN"/>.</param>
public sealed record JunctionCandidates(string Junction, string Name, IReadOnlyList<CrossoverCandidate> Top);

/// <summary>The left/right delay difference one role's pair takes, in ticks and ms (Req. 15.6). NaN when the role's
/// arrivals are unavailable, so the caller knows the offset was not certified.</summary>
/// <param name="Role">The role whose pair the offset belongs to.</param>
/// <param name="LeftMinusRightDelayTicks">delay_L − delay_R, in device ticks.</param>
/// <param name="LeftMinusRightDelayMs">The same, in ms.</param>
public sealed record RoleOffset(ChannelRole Role, int LeftMinusRightDelayTicks, double LeftMinusRightDelayMs);

/// <summary>The planner's answer (Req. 15.11, design C3).</summary>
/// <param name="Junctions">One entry per junction the plan has, in the resolution order of Req. 15.2.</param>
/// <param name="Warnings">What the user should know, in Portuguese, as typed messages.</param>
/// <param name="Log">The decision log, in Portuguese.</param>
/// <param name="Offsets">The left/right offset of each front role the plan covers — midbass, midrange and tweeter — so the
/// orchestration of Req. 16 does not have to re-derive it and the tweeter's is never lost (Req. 15.6).</param>
public sealed record CrossoverPlan(
    IReadOnlyList<JunctionCandidates> Junctions,
    IReadOnlyList<WizardMessage> Warnings,
    string Log,
    IReadOnlyList<RoleOffset> Offsets)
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

    /// <summary>The offset a role's pair takes, or null when the plan did not cover that role.</summary>
    public RoleOffset? OffsetOf(ChannelRole role)
    {
        foreach (RoleOffset offset in Offsets)
        {
            if (offset.Role == role)
            {
                return offset;
            }
        }

        return null;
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
/// device's own lattice, short-lists it at p5 by crossing band and hands the survivors to the real
/// <see cref="SubIntegrationSolver.Solve"/> on every point and both sides; each upper junction takes the tuner's candidate
/// set (or the device's lattice), keeps the combinations the device really offers, filters it by the ACOUSTIC separation of
/// Req. 15.8 and by the change it makes to the bass junction, and reclassifies it with the minimax of the design's own
/// ruler — the Margin of the Largura_30 below 1 kHz, the worst ear group's coherent power sum above it. Every emitted
/// filter is on the <see cref="DeviceGrid"/>.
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

    /// <summary>The stable code of the 130–250 Hz warning (Req. 15.9).</summary>
    public const string MidbassCutCode = "MIDBASS_CUT";

    /// <summary>The label a candidate carries when a driver's THD passes the limit (Req. 15.10). The limit is the
    /// junction's own, so the label states the number that really demoted the candidate.</summary>
    public static string ThdWarningLabelOf(JunctionClass junction)
    {
        ArgumentNullException.ThrowIfNull(junction);
        return $"Distorção acima de {PtBr.Number(junction.ThdWarnPercent)} % na banda da junção.";
    }

    /// <summary>The stable code of the THD demotion (Req. 15.10).</summary>
    public const string ThdWarningCode = "THD_DEMOTED";

    /// <summary>The code of a junction that lost every candidate (Req. 15.11).</summary>
    public const string NoCandidatesCode = "NO_CANDIDATES";

    /// <summary>The role's left/right delay difference cannot be realized on the device's delay range (Req. 15.6).</summary>
    public const string OffsetInfeasibleCode = "OFFSET_INFEASIBLE";

    /// <summary>An upper junction was withheld because the junction below it did not resolve the chain (design C3).</summary>
    public const string ChainDependencyCode = "CHAIN_DEPENDENCY_UNRESOLVED";

    /// <summary>Bass pairs the capture gave no leak reading for, so they could not be certified (Req. 15.7).</summary>
    public const string BassLeakUnmeasuredCode = "BASS_LEAK_UNMEASURED";

    /// <summary>Bass pairs refused because the sub really leaks past the limit over the midbass (Req. 15.7).</summary>
    public const string BassLeakViolatedCode = "BASS_LEAK_VIOLATED";

    /// <summary>The code of an upper junction whose bass protection could not be certified (Req. 15.4).</summary>
    public const string BassProtectionUncertifiedCode = "BASS_PROTECTION_UNCERTIFIED";

    /// <summary>How many pairs the lattice fallback scores for an upper junction: enough to cover the handover, few enough
    /// that the fallback stays cheaper than the tuner it replaces. The pairs are chosen by a sweep that keeps each family
    /// with its own slope and parts the two corners far enough to plausibly separate, never by a blind even stride over the
    /// flat lattice.</summary>
    public const int UpperLatticeSample = 24;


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
    /// The role's band-limited arrival of one capture, in ms, read through the role's own band and gate of Req. 15.6
    /// (design ArrivalRead). NaN when the capture supplies no reading at all.
    /// </summary>
    /// <remarks>
    /// The arrival is the crest of the direct sound on the role's own zero-phase band — the flight time of Req. 15.6's
    /// raw arrival, which the mask does not move. It is deliberately NOT gated on the triangulation verdict: the four
    /// estimators of Req. 14.4 span the crest AND the two leading edges, so over a role's narrow reading band their
    /// spread measures the band's own lobe width (about 1/Δf, roughly 1.7 ms over 200–800 Hz) rather than the capture's
    /// trustworthiness, and every front way would read "mal-posto" on a perfectly clean capture. The spread verdict
    /// belongs to the subwoofer's 30–100 Hz reading, where the onset genuinely is ill-posed (Req. 14.3, 14.4); a role
    /// band's crest is well posed.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="impulse"/> is null.</exception>
    public static double ReadArrivalMs(IReadOnlyList<double> impulse, int sampleRateHz, ChannelRole role)
    {
        ArgumentNullException.ThrowIfNull(impulse);
        ((double lo, double hi), double gateMs) = ArrivalReadOf(role);
        return ArrivalTriangulation.ReadBandPeakMs(impulse, sampleRateHz, (lo, hi), gateMs);
    }

    // Req. 15.6's read bands, the design's ArrivalRead table: the subwoofer between 30 and 100 Hz through the 30 ms
    // gate its own triangulation uses, the midbass over 200–800 Hz, and the midrange, the tweeter and the rear fill
    // over 1–4 kHz, each through the 5 ms gate.
    private static ((double Lo, double Hi) Band, double GateMs) ArrivalReadOf(ChannelRole role) => role switch
    {
        ChannelRole.Subwoofer => (ArrivalTriangulation.Band, ArrivalTriangulation.GateMs),
        ChannelRole.Rear => (ArrivalBandOf(ChannelRole.Tweeter), ArrivalGateMs),
        _ => (ArrivalBandOf(role), ArrivalGateMs)
    };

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

        var warnings = new List<WizardMessage>();
        var log = new List<string>();
        var junctions = new List<JunctionCandidates>();

        // Every front role the arrivals table carries gets its offset, in the protocol's order — including the tweeter, whose
        // pair belongs to the top junction and would otherwise be lost when that junction delivered nothing (Req. 15.6).
        var offsets = new List<RoleOffset>();
        foreach (ChannelRole role in new[] { ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter })
        {
            if (!(inputs.Arrivals ?? []).Any(entry => entry is not null && entry.Role == role))
            {
                continue;
            }

            if (OffsetOf(inputs, role, profile) is { } offset)
            {
                offsets.Add(offset);
            }
            else
            {
                // The pair cannot be dialled on this device: the difference exceeds its delay ceiling, so there is no
                // (delay_L, delay_R) at all. The offset is withheld and the reason is stated, never a number the sheet
                // could not realize.
                warnings.Add(new WizardMessage(
                    OffsetInfeasibleCode, WizardMessageSeverity.Warning,
                    $"A diferença de atraso entre esquerda e direita d{OffsetLabel(role)} não é realizável na grade do perfil " +
                    $"dentro de ±{PtBr.Number(JunctionConstants.LrOffsetToleranceMs, 2)} ms.",
                    SubMidbass));
            }
        }

        // 1. sub↔midbass, alone and unconstrained: everything above it is judged by what it costs here (Req. 15.2).
        RoleOffset? AvailableOffset(ChannelRole role) =>
            offsets.Find(offset => offset.Role == role && double.IsFinite(offset.LeftMinusRightDelayMs));

        RoleOffset? midbassOffset = AvailableOffset(ChannelRole.Midbass);
        BassResolution bass = ResolveBass(midbassOffset, inputs, profile, options, ports, warnings, log);
        junctions.Add(bass.Candidates);

        // 2. midbass↔midrange: every candidate is re-read against the bass junction with its own midbass low-pass. The
        // midbass's own HIGH-PASS — chosen by the bass junction a moment ago — is carried into every simulation below, so
        // the sum predicted here is the chain the sheet will really run (Req. 15.11).
        FilterSetting? midbassHighPass = bass.Candidates.Top.Count > 0 ? bass.Candidates.Top[0].UpperHighPass : null;
        FilterSetting? midbassLowPass = null;
        FilterSetting? midrangeHighPass = null;
        if (inputs.MidbassMid is { } midbassMid)
        {
            UpperResolution upper = ResolveUpper(
                midbassMid, JunctionClass.MidbassMid, MidbassMidrange, midbassOffset, midbassHighPass,
                inputs, bass, profile, options, ports, warnings, log);
            if (upper.Candidates.Top.Count > 0)
            {
                junctions.Add(upper.Candidates);
                midbassLowPass = upper.Candidates.Top[0].LowerLowPass;
                midrangeHighPass = upper.Candidates.Top[0].UpperHighPass;
            }
        }

        // 3. midrange↔tweeter: the midrange now carries BOTH the high-pass the junction above gave it and its own new
        // low-pass, so the predicted sum is the whole front chain.
        //
        // When the midbass↔midrange junction was ASKED FOR but delivered nothing, the front chain is unresolved: the midrange
        // has no high-pass to carry, so any candidate here would be scored on a chain the sheet cannot run. The junction is
        // therefore withheld rather than published as applicable, with a typed diagnostic naming the missing dependency
        // (design.md C3). A plan that simply does not request MidbassMid is unaffected — the mid↔tweeter junction then runs
        // on its own, which is the normal isolated evaluation.
        if (inputs.MidTweeter is not null && inputs.MidbassMid is not null && midrangeHighPass is null)
        {
            warnings.Add(new WizardMessage(
                ChainDependencyCode, WizardMessageSeverity.Warning,
                "A junção midrange↔tweeter não foi publicada: o midbass↔midrange não entregou candidatos e o midrange " +
                "ficaria sem o passa-altas que a cadeia da frente precisa.",
                MidrangeTweeter));
            log.Add("Junção midrange↔tweeter bloqueada: a junção midbass↔midrange não resolveu a cadeia da frente.");
        }
        else if (inputs.MidTweeter is { } midTweeter)
        {
            UpperResolution upper = ResolveUpper(
                midTweeter, JunctionClass.MidTweeter, MidrangeTweeter,
                AvailableOffset(ChannelRole.Midrange), midrangeHighPass,
                inputs, bass, profile, options, ports, warnings, log);
            if (upper.Candidates.Top.Count > 0)
            {
                junctions.Add(upper.Candidates);
            }
        }

        // The warning of Req. 15.9 reads the midbass through the high-pass the bass junction chose and the low-pass the
        // midbass↔mid junction chose. With no upper junction there is no low-pass of its own, and the midbass runs only
        // its high-pass — so the check still runs, on the chain the plan really gives it, rather than being skipped.
        if (bass.Candidates.Top.Count > 0)
        {
            CrossoverCandidate best = bass.Candidates.Top[0];
            if (MidbassTooCut(best.UpperHighPass, midbassLowPass, inputs, profile, options))
            {
                warnings.Add(new WizardMessage(MidbassCutCode, WizardMessageSeverity.Warning, MidbassCutWarning, SubMidbass));
                log.Add($"Aviso: {MidbassCutWarning}");
            }
        }

        return new CrossoverPlan(
            Array.AsReadOnly(junctions.ToArray()),
            Array.AsReadOnly(warnings.ToArray()),
            string.Join(Environment.NewLine, log),
            Array.AsReadOnly(offsets.ToArray()));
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
    /// True when each ACOUSTIC way sits at least <paramref name="db"/> below the other one octave either side of their
    /// measured crossing (Req. 15.8). The reading is on the plants times the candidate edges, never on the edges alone:
    /// a measured driver that carries +6 dB of elevation makes the electrical edges 24 dB apart yet the acoustic ways only
    /// 18 dB, and it is the acoustic pair the user hears. A pair without a plant (a synthetic test) reads its own edges,
    /// which is the same rule with a flat plant.
    /// </summary>
    /// <param name="lowerLowPass">The lower way's low-pass.</param>
    /// <param name="upperHighPass">The upper way's high-pass.</param>
    /// <param name="processorSampleRateHz">The rate the device realizes the filters at.</param>
    /// <param name="db">How far below the other way each must sit; 24 dB by default.</param>
    /// <param name="octaves">How far from the crossing the reading is taken; one octave by default.</param>
    /// <param name="left">The left side's points; empty reads the bare edges.</param>
    /// <param name="right">The right side's points; empty reads the bare edges.</param>
    /// <param name="carriedLowerEdge">The high-pass the junction below already gave the lower way, so the acoustic reading
    /// is of the chain the plan really runs; null for none.</param>
    /// <param name="besselCornerScale">The profile's verified Bessel corner scale, so a Bessel edge is simulated at the
    /// corner the device really runs; 1.0 when the profile states none.</param>
    /// <exception cref="ArgumentNullException">An edge is null.</exception>
    public static bool MeetsSeparation(
        FilterSetting lowerLowPass,
        FilterSetting upperHighPass,
        int processorSampleRateHz,
        double db = 24.0,
        double octaves = SeparationOctaves,
        IReadOnlyList<UpperJunctionPoint>? left = null,
        IReadOnlyList<UpperJunctionPoint>? right = null,
        FilterSetting? carriedLowerEdge = null,
        double besselCornerScale = 1.0)
    {
        ArgumentNullException.ThrowIfNull(lowerLowPass);
        ArgumentNullException.ThrowIfNull(upperHighPass);

        // The acoustic crossing, from the ways really measured — the lower way carrying the high-pass chosen below — then
        // the difference at ±octaves around it.
        if (AcousticSeparation(left, right, lowerLowPass, upperHighPass, carriedLowerEdge, processorSampleRateHz, db, octaves,
                besselCornerScale)
            is { } acoustic)
        {
            return acoustic;
        }

        // No plant at all: the rule reads the electrical edges, around their own geometric middle.
        double center = Math.Sqrt(lowerLowPass.FrequencyHz * upperHighPass.FrequencyHz);
        double span = Math.Pow(2.0, octaves);
        var lowPass = new CrossoverSpec(CrossoverKind.LowPass, LowPassEdge: EdgeOf(lowerLowPass, besselCornerScale));
        var highPass = new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: EdgeOf(upperHighPass, besselCornerScale));

        double below = center / span;
        if (MagnitudeDbOf(lowPass, below, processorSampleRateHz) -
            MagnitudeDbOf(highPass, below, processorSampleRateHz) < db)
        {
            return false;
        }

        double above = center * span;
        return MagnitudeDbOf(highPass, above, processorSampleRateHz) -
               MagnitudeDbOf(lowPass, above, processorSampleRateHz) >= db;
    }

    // The acoustic separation: null when neither side has plants, otherwise whether EVERY point of both sides meets the
    // rule around the pair's common acoustic crossing. A side without points does not by itself fail the rule; a side with
    // points must meet it, because the junction is heard on both seats (Req. 15.5, 15.8).
    private static bool? AcousticSeparation(
        IReadOnlyList<UpperJunctionPoint>? left,
        IReadOnlyList<UpperJunctionPoint>? right,
        FilterSetting lowerLowPass,
        FilterSetting upperHighPass,
        FilterSetting? carriedLowerEdge,
        int processorSampleRateHz,
        double db,
        double octaves,
        double besselCornerScale)
    {
        bool hasLeft = left is { Count: > 0 };
        bool hasRight = right is { Count: > 0 };
        if (!hasLeft && !hasRight)
        {
            return null;
        }

        var lowerChain = new ChannelChain(HighPass: carriedLowerEdge, LowPass: lowerLowPass);
        var upperChain = new ChannelChain(HighPass: upperHighPass);
        var simulated = new List<(PointSpectrum Lower, PointSpectrum Upper)>();
        foreach (IReadOnlyList<UpperJunctionPoint> points in new[] { left ?? [], right ?? [] })
        {
            foreach (UpperJunctionPoint point in points)
            {
                simulated.Add((
                    ChainSimulator.Simulate(point.Lower.Spectrum, lowerChain, processorSampleRateHz, null, besselCornerScale),
                    ChainSimulator.Simulate(point.Upper.Spectrum, upperChain, processorSampleRateHz, null, besselCornerScale)));
            }
        }

        // The electrical bounds identify the class unambiguously. Its acoustic window
        // can overlap another class's window (e.g. a 175 Hz midbass–midrange pair).
        JunctionClass? junction = JunctionClass.All.FirstOrDefault(candidate =>
            WithinBounds(lowerLowPass, candidate.LowPassBounds) && WithinBounds(upperHighPass, candidate.HighPassBounds));
        int column = junction is null ? -1 : CrossingColumnOf(simulated, junction);
        if (column < 0)
        {
            // The filtered ways do not cross: there is no handover to separate, and the pair is refused.
            return false;
        }

        // The crossing's frequency interpolated in log(f) between the bins that straddle it, not the right-hand bin's own
        // frequency: the rule reads at fx/2 and 2·fx, so a sixth-of-an-octave grid error in fx becomes a full third of an
        // octave of error in where the levels are read.
        return SeparatedAt(simulated, InterpolatedCrossing(simulated, column), db, octaves);
    }

    private static bool SeparatedAt(
        IReadOnlyList<(PointSpectrum Lower, PointSpectrum Upper)> simulated, double crossing, double db, double octaves)
    {
        double span = Math.Pow(2.0, octaves);
        foreach (double hz in new[] { crossing / span, crossing * span })
        {
            double worst = double.PositiveInfinity;
            int finite = 0;
            foreach ((PointSpectrum lower, PointSpectrum upper) in simulated)
            {
                double lowerDb = MagnitudeAt(lower, hz);
                double upperDb = MagnitudeAt(upper, hz);
                if (!double.IsFinite(lowerDb) || !double.IsFinite(upperDb))
                {
                    continue;
                }

                // At fx/2 the lower way is the strong one; at 2·fx the roles swap. Both readings must clear the limit.
                double difference = hz < crossing ? lowerDb - upperDb : upperDb - lowerDb;
                worst = Math.Min(worst, difference);
                finite++;
            }

            // A reading with NO finite point is not a pass: nothing was separated, the ways were simply unreadable there.
            // A tweeter read above its band would otherwise clear the rule on nothing at all.
            if (finite == 0 || worst < db)
            {
                return false;
            }
        }

        return true;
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
        RoleOffset? offset,
        PlannerInputs inputs,
        DeviceProfile profile,
        PlannerOptions options,
        PlannerPorts ports,
        List<WizardMessage> warnings,
        List<string> log)
    {
        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> pairs = CrossoverCandidateSpace.BassPairs(profile);

        // The midbass's own Fs floor (T20): the bass junction's upper way is the midbass, so a pair whose high-pass sits
        // below the floor its slope allows is refused before it is ever scored. A midbass whose Fs nobody stated has no
        // floor to enforce, and the lattice is left exactly as it was.
        double? midbassFs = FsOf(inputs, inputs.MidbassChannelIds);
        if (midbassFs is not null)
        {
            int before = pairs.Count;
            pairs = Array.AsReadOnly(pairs
                .Where(pair => DriverProtection.IsSafeHighPass(pair.MbHp, midbassFs))
                .ToArray());
            log.Add($"Junção do grave: {before - pairs.Count} par(es) recusado(s) pelo piso de Fs do midbass " +
                $"({PtBr.Number(midbassFs.Value)} Hz).");
        }

        log.Add($"Junção do grave: {pairs.Count} par(es) de filtros na grade do perfil.");

        // EVERY pair is read at p5 with the real plants — no electrical pre-cut, no heuristic short cut. What makes that
        // affordable is the edge cache below: the plant times one edge is one vector that every pair sharing that edge
        // reuses, so the p5 read of a pair costs the alignment ladder's phasors and the loss sums, not a re-simulation.
        //
        // The plants are read through the sides the solver will actually see — after the pair's left/right offset — so the
        // short list's crossing, ranking and refinement all belong to the chain the full evaluation re-reads (Req. 15.6).
        (JunctionSide alignedLeft, JunctionSide alignedRight) =
            AlignSides(inputs.BassLeft, inputs.BassRight, offset, profile.Grid);
        IReadOnlyList<(JunctionPoint Point, double DelayMs)> shortlistEntries =
            ShortlistPointsOf(alignedLeft, alignedRight);
        IReadOnlyList<JunctionPoint> shortlistPoints = shortlistEntries.Select(entry => entry.Point).ToArray();
        IReadOnlyList<double> shortlistDelays = shortlistEntries.Select(entry => entry.DelayMs).ToArray();
        int rate = profile.Grid.ProcessorSampleRateHz;
        var plantCache = new PlantCache(
            shortlistPoints, shortlistDelays, rate, ChainSimulator.BesselCornerScaleOf(profile));

        // Per band of 0.25 octave, the best ShortlistPerBand pairs by their p5 reading; the bands are then walked in order
        // of their own best reading, so a strong band contributes before a weaker one (Req. 15.2). A pair whose filtered
        // ways do not cross at p5 is UNREADABLE there, not a zero that would beat a real reading, so it is dropped.
        //
        // The reading itself is TWO numbers, because on real plants one of them degenerates: over this project's own
        // p5 the summed loss is near flat for every pair the lattice offers (any two corners can be delay-aligned into
        // some sum), so a ranking on the loss alone is a ranking on noise. The pair's ELECTRICAL shape — how far the
        // two edges' own sum falls from flat at their own meeting — is what separates a pair that sums by construction
        // from one that only sums after the alignment bends it, and it is a closed-form read the cache serves. The score
        // is the loss plus the shape's deviation, so a pair wins on its alignment league but loses to a pair whose
        // corners meet by design. Neither term is a pre-cut: every pair is still read at p5, in full.
        var atP5 = new List<(Pair Pair, double Crossing, double Score)>(pairs.Count);

        // Two passes, both exact and both independent of any scheduling:
        //  • the SERIAL pass reads the crossing column and the electrical shape of every pair. Both are served by the
        //    cache and touch shared scratch, so they stay on one thread; together they were a few hundred milliseconds
        //    of the lattice, not its bulk.
        //  • the PARALLEL pass runs only the alignment league, which is the expensive term and is a PURE function of
        //    (lower vector, upper vector, crossing): each pair's score depends on nothing another pair wrote. Every
        //    result lands at its own INDEX below, and the list is compacted in index order afterwards, so the outcome is
        //    byte-for-byte the sequential one whatever order the threads finish in.
        var crossings = new double[pairs.Count];
        var deviations = new double[pairs.Count];
        for (int i = 0; i < pairs.Count; i++)
        {
            (FilterSetting subLp, FilterSetting mbHp) = pairs[i];
            crossings[i] = plantCache.CrossingFrequencyHz(subLp, mbHp);

            // The two edges' responses at the pair's own three shape points come from the cache, so the shape costs no
            // biquad evaluation here: only the pair's own arithmetic. Read on the serial pass, like the crossing.
            deviations[i] = plantCache.ShapeDeviation(subLp, mbHp, rate);

            // Warm the edge cache for both ways of every pair, so the parallel region below only ever READS it. Without
            // this, two threads could miss the same edge at once and both try to write it.
            _ = plantCache.SubLowPass(subLp);
            _ = plantCache.MidbassHighPass(mbHp);
        }

        var scores = new double[pairs.Count];

        // The league table is built on FIRST use and then cached; building it from the parallel region would be a write that
        // every worker races on. It is touched here, on the serial pass, so the threads below only ever read it.
        _ = plantCache.LeaguePhasors(profile);

        using (var scratch = new ThreadLocal<PlantCache.LeagueScratch>(
                   () => new PlantCache.LeagueScratch(plantCache.Frequencies.Count),
                   trackAllValues: false))
        {
            Parallel.For(
                0,
                pairs.Count,
                i =>
                {
                    if (!double.IsFinite(crossings[i]))
                    {
                        scores[i] = double.NaN;
                        return;
                    }

                    (FilterSetting subLp, FilterSetting mbHp) = pairs[i];

                    // Both lookups are reads: the serial pass above already simulated every edge the lattice dials, so
                    // no thread can write a cache entry here.
                    double best = plantCache.LeagueBest(
                        plantCache.SubLowPass(subLp),
                        plantCache.MidbassHighPass(mbHp),
                        plantCache.Frequencies,
                        crossings[i],
                        profile,
                        scratch.Value!);
                    scores[i] = best;
                });
        }

        for (int i = 0; i < pairs.Count; i++)
        {
            if (double.IsNegativeInfinity(scores[i]) || !double.IsFinite(scores[i]))
            {
                continue;
            }

            atP5.Add((new Pair(pairs[i].SubLp, pairs[i].MbHp), crossings[i], scores[i] - deviations[i]));
        }

        var banded = new List<Pair>();
        var placeInBand = new List<int>();
        var bandKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (IGrouping<long, (Pair Pair, double Crossing, double Score)> band in atP5
                     .GroupBy(entry => (long)Math.Floor(Math.Log2(entry.Crossing) / options.ShortlistBandOct))
                     .OrderByDescending(group => group.Max(entry => entry.Score)))
        {
            int taken = 0;
            foreach ((Pair pair, _, _) in band
                         .OrderByDescending(entry => entry.Score)
                         .ThenBy(entry => KeyOf(entry.Pair), StringComparer.Ordinal))
            {
                if (taken >= options.ShortlistPerBand)
                {
                    break;
                }

                if (bandKeys.Add(KeyOf(pair)))
                {
                    banded.Add(pair);
                    placeInBand.Add(taken);
                    taken++;
                }
            }
        }

        // The mandatory seeds are among the short list even when their reading put them last (Req. 15.3) — but only the ones
        // that CROSSED. A seed whose ways do not meet at p5 is unreadable there, exactly like any other pair, and admitting it
        // on its name alone would put back a pair the band pass above just discarded for having no crossing: the seeds are
        // subject to the same rule as every survivor.
        var crossed = new HashSet<string>(atP5.Select(entry => KeyOf(entry.Pair)), StringComparer.Ordinal);
        foreach ((FilterSetting subLp, FilterSetting mbHp) in CrossoverCandidateSpace.BassSeeds(profile))
        {
            var seed = new Pair(subLp, mbHp);
            if (crossed.Contains(KeyOf(seed)) && bandKeys.Add(KeyOf(seed)))
            {
                banded.Add(seed);
                placeInBand.Add(1);
            }
        }

        // A budget smaller than the list must not be spent inside the first band alone: every band gives its best pair, then
        // the seeds and the second best of each, and so on.
        if (options.BassFullEvaluations is { } cap && cap < banded.Count)
        {
            banded = banded.Zip(placeInBand).OrderBy(entry => entry.Second).Select(entry => entry.First).ToList();
        }

        // The leaders are refined by ±1/12 octave (Req. 15.1); the refinement widens the short list and never replaces the
        // point it refines.
        var shortlisted = new List<Pair>(banded);
        if (options.RefineShortlist)
        {
            var refined = new List<Pair>(banded);
            var refinedKeys = new HashSet<string>(bandKeys, StringComparer.Ordinal);
            foreach (Pair leader in banded)
            {
                foreach ((FilterSetting subLp, FilterSetting mbHp) in CrossoverCandidateSpace.Refine(
                             profile, (leader.SubLp, leader.MbHp)))
                {
                    if (!DriverProtection.IsSafeHighPass(mbHp, midbassFs))
                    {
                        continue;
                    }

                    var candidate = new Pair(subLp, mbHp);

                    // A refinement neighbour enters only if it CROSSES at p5 too: widening the short list with a pair the
                    // lattice cannot read there would spend the full evaluation on a junction that does not exist.
                    if (refinedKeys.Add(KeyOf(candidate)) &&
                        double.IsFinite(plantCache.CrossingFrequencyHz(subLp, mbHp)))
                    {
                        refined.Add(candidate);
                    }
                }
            }

            shortlisted = refined;
        }

        // The full run is the most expensive stage and is bounded by the design's budget (Req. 15.2). Zero disables it, and
        // the plan then says so instead of certifying a bass junction it never read.
        var candidates = new List<BassCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int evaluated = 0;
        int uncrossed = 0;
        int unmeasuredLeak = 0;
        int violatingLeak = 0;
        int budget = options.BassFullEvaluations ?? shortlisted.Count;
        if (budget > 0)
        {
            foreach (Pair pair in shortlisted)
            {
                if (!DriverProtection.IsSafeHighPass(pair.MbHp, midbassFs))
                {
                    continue;
                }

                if (evaluated >= budget)
                {
                    break;
                }

                evaluated++;
                var request = BassRequest(pair, inputs, profile, options, offset);

                SubSolveResult solved = ports.BassSolve(request);
                foreach (SubCandidate candidate in solved.Top)
                {
                    // The leak gate needs THREE facts to certify: the ways cross at a finite frequency, and BOTH of the leak
                    // readings are finite. A missing reading is NOT a pass — with no leak data the candidate cannot be
                    // certified, and admitting it would publish a bass junction nobody checked. A real violation and a
                    // missing reading are counted apart so the log says which happened.
                    if (!double.IsFinite(candidate.CrossingHz))
                    {
                        uncrossed++;
                        continue;
                    }

                    LeakReading? leak = candidate.Leak;
                    if (leak is null || !double.IsFinite(leak.PointDb) || !double.IsFinite(leak.WorstBandDb))
                    {
                        unmeasuredLeak++;
                        continue;
                    }

                    // A candidate whose sub reaches into the midbass's band is not a candidate (Req. 15.7).
                    if (leak.Leaks)
                    {
                        violatingLeak++;
                        continue;
                    }

                    // The candidate's identity carries its PHASE control as well as its delay, polarity and level: two
                    // candidates that differ only by a rotation or an all-pass are different chains, and collapsing them into
                    // one key would silently drop one of them from the ranking. The key is a CACHE key, so it is built under
                    // the invariant culture: under pt-BR the default formatting writes "0,500" and the same candidate would
                    // then miss its own cache entry (Req. 25.4).
                    string rotationPart = candidate.RotationDegrees is { } degrees
                        ? degrees.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                        : "-";
                    string allPassPart = candidate.AllPass is { } ap
                        ? FormattableString.Invariant($"|{ap.Order}|{ap.FrequencyHz:R}|{ap.Q:R}")
                        : "|-";
                    string key = FormattableString.Invariant(
                        $"{KeyOf(pair)}|{candidate.FrontShiftTicks}|{candidate.SubInvert}|{candidate.SubLevelDb:F3}|{rotationPart}") +
                        allPassPart;
                    if (seen.Add(key))
                    {
                        candidates.Add(new BassCandidate(pair, candidate, key));
                    }
                }
            }
        }

        log.Add(budget > 0
            ? $"Solver completo sobre {evaluated} de {shortlisted.Count} par(es); {candidates.Count} candidato(s) sem vazamento" +
              $" ({violatingLeak} acima do limite, {unmeasuredLeak} sem leitura de vazamento, {uncrossed} sem cruzamento)."
            : "Orçamento do solver completo zerado: a junção do grave não foi avaliada.");

        // The two non-certifications are reported apart, because they call for different user action: a leak above the limit
        // means the crossover itself is wrong here, while a missing reading means the capture could not measure it.
        if (unmeasuredLeak > 0)
        {
            warnings.Add(new WizardMessage(
                BassLeakUnmeasuredCode, WizardMessageSeverity.Warning,
                $"{unmeasuredLeak} par(es) do grave não puderam ser certificados: a captura não deu leitura de vazamento " +
                "no ponto de escuta.", SubMidbass));
        }

        if (violatingLeak > 0)
        {
            warnings.Add(new WizardMessage(
                BassLeakViolatedCode, WizardMessageSeverity.Warning,
                $"{violatingLeak} par(es) do grave foram recusados: o sub passa do limite de vazamento na banda do midbass.",
                SubMidbass));
        }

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

        // The THD demotion applies to the bass junction too (Req. 15.10), read only on the sub's and the midbass's own
        // channels: a rear channel's 12 % must never demote a clean bass pair.
        IReadOnlyList<RankedEntry> rankedBass = CandidateRanking.Rank(ranked);
        var orderedBass = new List<RankedEntry>(rankedBass.Count);
        foreach (RankedEntry entry in rankedBass)
        {
            if (!IsBassDistorted(inputs, byKey[entry.Candidate.Key], options))
            {
                orderedBass.Add(entry);
            }
        }

        foreach (RankedEntry entry in rankedBass)
        {
            if (IsBassDistorted(inputs, byKey[entry.Candidate.Key], options))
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
            double? thd = JunctionThdAt(
                inputs.Thd, BassChannels(inputs), bass.Planned.CrossingHz, JunctionClass.Bass);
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
                ThdWarning: thd is { } value && value > options.ThdWarnPercentOf(JunctionClass.Bass),
                ThdPercent: thd,
                BassMarginDropOct: 0.0,
                LeftMinusRightDelayTicks: offset?.LeftMinusRightDelayTicks,
                LeftMinusRightDelayMs: offset?.LeftMinusRightDelayMs,
                Bass: bass.Planned,
                PredictedSum: ResampleToDisplay(bass.Planned.PredictedSumDb)));
        }

        if (top.Count == 0)
        {
            warnings.Add(new WizardMessage(
                NoCandidatesCode, WizardMessageSeverity.Warning,
                budget > 0
                    ? "Nenhum candidato do grave passou pelos limites de vazamento e pela grade do perfil."
                    : "A junção do grave não foi avaliada: o orçamento do solver completo está zerado.",
                SubMidbass));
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

                bestJunctionRequest = BassRequest(candidate.Pair, inputs, profile, options, offset);
                break;
            }
        }

        return new BassResolution(
            new JunctionCandidates(SubMidbass, "Subwoofer e midbass", Array.AsReadOnly(top.ToArray())),
            bestJunctionRequest,
            best);
    }

    private static (double Lo, double Hi) BassBounds() =>
        (JunctionClass.Bass.LowPassBounds.Lo, JunctionClass.Bass.HighPassBounds.Hi);

    // Each midbass dials the proposed high-pass and keeps its own reference low-pass and delay. The pair's left/right
    // offset is applied to the plants BEFORE the solver reads them: the two midbasses arrive at different times, and scoring
    // the sub against a left and a right that are not aligned with each other would judge the junction on a car nobody
    // dialled (Req. 15.6). The offset is the one the arrivals state, delay_L − delay_R.
    private static SubSolveRequest BassRequest(
        Pair pair, PlannerInputs inputs, DeviceProfile profile, PlannerOptions options, RoleOffset? midbassOffset = null)
    {
        (JunctionSide left, JunctionSide right) = AlignSides(inputs.BassLeft, inputs.BassRight, midbassOffset, profile.Grid);
        return new SubSolveRequest(
            Left: WithCandidateFilters(left, pair),
            Right: WithCandidateFilters(right, pair),
            Filters: new SubFilters(
                // The subwoofer's own subsonic high-pass (T20): its phase rotation moves the crossing, so the junction is
                // scored on the chain the sheet will really run. Null when the box needs none.
                SubHighPass: inputs.Subsonic,
                SubLowPass: pair.SubLp,
                MidbassHighPass: pair.MbHp,
                MidbassLowPass: null,
                SubLevelHighDb: profile.Grid.Gain.MaxDb),
            Profile: profile,
            // The front's largest delay is recomputed AFTER the left/right adjustment, before the solver limits its common
            // shift: the solver adds that shift on top of each side's own delay, so a side the alignment left at 1 ms
            // already spends 1 ms of the 20 ms ceiling and only 19 ms of shift remain. The largest is the MAXIMUM over the
            // front — the midbasses' new delays replace the ones the front block already counted, they do not add to them.
            Front: new FrontBlock(Math.Max(
                inputs.FrontLargestInternalDelayMs, Math.Max(left.SideDelayMs, right.SideDelayMs))),
            JunctionClass: JunctionClass.Bass,
            TargetDb: inputs.TargetDb,
            TargetFrequenciesHz: inputs.TargetFrequenciesHz,
            TopN: options.TopN);
    }

    private static JunctionSide WithCandidateFilters(JunctionSide side, Pair pair) =>
        side with { Filters = new MidbassFilters(pair.MbHp, side.Filters?.LowPass) };

    // The two sides brought to the pair's left/right offset, delay_L − delay_R (Req. 15.6). The solver adds one COMMON
    // shift on top of each side's own delay, so what the junction has to be scored at is a pair whose difference already
    // equals the offset — and the offset the arrivals state is the TARGET difference, not an increment. What is applied is
    // therefore the RESIDUAL, the target less the difference the sides already carry: a pair whose channels are already
    // 1 ms and 0 ms apart is left alone, and a pair that starts symmetric takes the whole offset.
    //
    // The arithmetic is done in the DEVICE'S OWN TICKS, never in floating-point ms: a residual split ±half lands on half a
    // tick (1.005/0.995 ms on a 0.01 ms grid) and the pair is then not on the grid at all. Both sides are quantized and the
    // exact residual is given to ONE side, so the result is a difference of exactly the requested number of ticks with both
    // sides on the grid. The pair is never lifted to make room: a lift keeps the difference but spends the ceiling on a
    // delay nobody asked for, and the solver would then have that much less common shift left.
    //
    // The audit's regression hook: the same alignment the planner applies, reachable so a test can assert on the delay the
    // SIMULATION uses rather than on the offset the candidate merely reports.
    internal static (JunctionSide Left, JunctionSide Right) AlignSidesForTest(
        JunctionSide left, JunctionSide right, RoleOffset? offset, DeviceGrid? grid = null) =>
        AlignSides(left, right, offset, grid ?? DeviceProfile.FromPreset("steg-ss-dsp12").Grid);

    /// <summary>
    /// The same alignment the planner applies to the bass pair, for the orchestration that rebuilds the solver's request
    /// from the sheet: the wizard must hand the solver the pair the planner SCORED, or the two read different chains and a
    /// candidate the plan certified is rejected against a baseline nobody will dial (Req. 15.6).
    /// </summary>
    internal static (JunctionSide Left, JunctionSide Right) AlignBassPair(
        JunctionSide left, JunctionSide right, RoleOffset? offset, DeviceGrid grid) =>
        AlignSides(left, right, offset, grid);

    // The audit's regression hook: the planner's own target read, reachable with an explicit grid and target grid so a test
    // can pin that two grids of the same length are not the same grid.
    internal static double? TargetAtForTest(
        IReadOnlyList<double?>? target, int index, int gridCount, IReadOnlyList<double>? grid,
        IReadOnlyList<double>? targetFrequencies) => TargetAt(target, index, gridCount, grid, targetFrequencies);

    private static (JunctionSide Left, JunctionSide Right) AlignSides(
        JunctionSide left, JunctionSide right, RoleOffset? offset, DeviceGrid grid)
    {
        if (offset is not { } roleOffset || !double.IsFinite(roleOffset.LeftMinusRightDelayMs))
        {
            return (left, right);
        }

        int maxTicks = grid.MaxDelayTicks;
        int leftTicks = grid.ToDelayTicks(left.SideDelayMs);
        int rightTicks = grid.ToDelayTicks(right.SideDelayMs);
        int targetTicks = roleOffset.LeftMinusRightDelayTicks;
        if (Math.Abs(targetTicks) > maxTicks)
        {
            return (left, right);
        }

        int residualTicks = targetTicks - (leftTicks - rightTicks);
        if (residualTicks == 0 && leftTicks >= 0 && leftTicks <= maxTicks && rightTicks >= 0 && rightTicks <= maxTicks)
        {
            return (left, right);
        }

        bool InRange(int l, int r) => l >= 0 && l <= maxTicks && r >= 0 && r <= maxTicks;

        // The whole residual goes to ONE side, in ticks, respecting both 0 and MaxDelayTicks: try adding to the side that
        // increases first, then subtracting from the opposite side, and finally project onto the exact feasible segment
        // L in [max(0, targetTicks), min(maxTicks, maxTicks + targetTicks)], R = L - targetTicks.
        int candidateLeft = residualTicks > 0 ? leftTicks + residualTicks : leftTicks;
        int candidateRight = residualTicks > 0 ? rightTicks : rightTicks - residualTicks;
        if (!InRange(candidateLeft, candidateRight))
        {
            candidateLeft = residualTicks > 0 ? leftTicks : leftTicks + residualTicks;
            candidateRight = residualTicks > 0 ? rightTicks - residualTicks : rightTicks;
        }

        if (!InRange(candidateLeft, candidateRight))
        {
            int minLeft = Math.Max(0, targetTicks);
            int maxLeft = Math.Min(maxTicks, maxTicks + targetTicks);
            candidateLeft = Math.Clamp(leftTicks, minLeft, maxLeft);
            candidateRight = candidateLeft - targetTicks;
        }

        if (!InRange(candidateLeft, candidateRight))
        {
            return (left, right);
        }

        return (left with { SideDelayMs = grid.DelayMs(candidateLeft) },
            right with { SideDelayMs = grid.DelayMs(candidateRight) });
    }

    // The points the short list reads — p5 on both sides, as the design has it (Req. 15.2) — each paired with the delay its
    // midbass channel already carries. A project whose captures do not name p5 — a test's synthetic pair, or one taken under
    // another protocol — is read at every point it does have, so the short list never comes back empty for lack of one name.
    // The delay is the side's own: the short list reads at zero common shift, and the full solver adds its shift on top.
    private static IReadOnlyList<(JunctionPoint Point, double DelayMs)> ShortlistPointsOf(
        JunctionSide left, JunctionSide right)
    {
        var all = new List<(JunctionPoint Point, double DelayMs)>(left.Points.Count + right.Points.Count);
        foreach (JunctionPoint point in left.Points)
        {
            all.Add((point, left.SideDelayMs));
        }

        foreach (JunctionPoint point in right.Points)
        {
            all.Add((point, right.SideDelayMs));
        }

        var atP5 = all.Where(entry => string.Equals(entry.Point.PointId, "p5", StringComparison.Ordinal)).ToArray();
        return Array.AsReadOnly(atP5.Length > 0 ? atP5 : all.ToArray());
    }

    // The complex H(f) of ONE edge over the short-list points, cached by the edge's own key AND by its slot. A pair shares
    // its sub low-pass with every other pair that dials it, so the lattice's p5 read never re-simulates the plants: it
    // multiplies two cached vectors. The plants themselves are read once per (plant, edge), and a plant's spectrum is
    // edge-independent, so the cost is the biquad evaluation per bin — not a per-pair simulation of the whole grid.
    private sealed class PlantCache
    {
        private readonly IReadOnlyList<JunctionPoint> points;
        private readonly int rate;
        private readonly Dictionary<string, Complex[][]> byEdge = new(StringComparer.Ordinal);

        // The delay each short-list point's midbass channel already carries, in ms, aligned to the pair's left/right
        // offset. The full solver adds `shiftMs + side.SideDelayMs` to that side's midbass, so the short list has to read
        // the plants through the same delays or it ranks pairs on a car the full evaluation never sees — a pair whose
        // crossing sits at a different frequency once the two sides are brought together. The subwoofer is mono and
        // carries none.
        private readonly IReadOnlyList<double> midbassDelaysMs;

        // The profile's verified Bessel corner scale: a Bessel edge must be simulated at the corner the device really runs,
        // exactly as the solver and the chain simulator do, or the short list ranks chains the plan will not deliver.
        private readonly double besselCornerScale;

        public PlantCache(
            IReadOnlyList<JunctionPoint> points, IReadOnlyList<double> midbassDelaysMs, int rate, double besselCornerScale)
        {
            this.points = points;
            this.midbassDelaysMs = midbassDelaysMs;
            this.rate = rate;
            this.besselCornerScale = besselCornerScale;
            Frequencies = points.Count > 0 ? points[0].Sub.Spectrum.FrequenciesHz : Array.Empty<double>();
        }

        public IReadOnlyList<double> Frequencies { get; }

        // The sub's plant times its own low-pass, one vector per short-list point.
        public Complex[][] SubLowPass(FilterSetting edge) => Values("sub", edge, highPass: false);

        // The midbass's plant times its own high-pass, one vector per short-list point.
        public Complex[][] MidbassHighPass(FilterSetting edge) => Values("midbass", edge, highPass: true);

        // The alignment league's delays and their per-bin phasors, computed once for the whole lattice. The league is
        // the processor's whole delay range — zero to its ceiling — because a pair's best sum can be found at any shift
        // the device dials, and reading only a window around the arrival difference was what made every pair score the
        // same and the ranking degenerate. The step is a COARSE grid of its own: the short list only ranks pairs against
        // each other, and the full solver re-reads its leaders at the design's own step. Each entry is one delay and its
        // e^(−j2πf·τ), so the trigonometry is paid once per delay, not once per bin per pair.
        public IReadOnlyList<(double DelayMs, Complex[] Phasor)> LeaguePhasors(DeviceProfile profile)
        {
            if (league is { } cached)
            {
                return cached;
            }

            int coarseTicks = Math.Max(1, profile.Grid.ToDelayTicks(LeagueStepMs));
            var entries = new List<(double, Complex[])>();
            for (int ticks = 0; ticks <= profile.Grid.MaxDelayTicks; ticks += coarseTicks)
            {
                double delayMs = profile.Grid.DelayMs(ticks);
                var phasor = new Complex[Frequencies.Count];
                for (int bin = 0; bin < phasor.Length; bin++)
                {
                    phasor[bin] = Complex.FromPolarCoordinates(
                        1.0, -Math.Tau * Frequencies[bin] * delayMs / 1000.0);
                }

                entries.Add((delayMs, phasor));
            }

            league = Array.AsReadOnly(entries.ToArray());
            return league;
        }

        /// <summary>The short list's own alignment step, in ms: coarser than the solver's, because it only ranks pairs
        /// and the solver re-reads the leaders at the design's own step. It is the SOLVER's coarse step — 0.20 ms — so the
        /// ranking sees the same delay lattice the full evaluation will quantize onto; a coarser step let a pair win on a
        /// delay the device cannot dial, and at 1.0 ms the quantization error near 125–200 Hz reached a tenth of a dB.</summary>
        public const double LeagueStepMs = 0.20;

        // The per-pair buffers the league's inner loop writes. One instance per thread, reused across every pair that
        // thread reads, so the lattice allocates nothing per pair and no two threads share a buffer.
        public sealed class LeagueScratch
        {
            private int capacity;

            public LeagueScratch(int bins)
            {
                capacity = Math.Max(1, bins);
                MagA = new double[capacity];
                MagB = new double[capacity];
                Products = new Complex[capacity];
            }

            public double[] MagA { get; private set; }

            public double[] MagB { get; private set; }

            public Complex[] Products { get; private set; }

            // Grows the buffers when a band needs more bins than the last one did. Only the growth allocates, and only
            // the first time; the common case is the identity check below.
            public void Ensure(int bins)
            {
                if (bins <= capacity)
                {
                    return;
                }

                capacity = bins;
                MagA = new double[bins];
                MagB = new double[bins];
                Products = new Complex[bins];
            }
        }

        // The profile the league is resolved against; the kernel below builds its table on first use.
        private IReadOnlyList<(double DelayMs, Complex[] Phasor)>? league;

        // The electrical shape of a pair: how far the two edges' OWN sum falls from flat at the geometric middle of
        // their corners, in dB, with no plant and no alignment. Two identical corners at one slope meet flat; any other
        // pair pays here for the offset the alignment league would otherwise absorb for free. Each edge's response at
        // each of the three shape points is a pure function of (edge, point), so it is cached per edge: the pair's own
        // arithmetic is three additions and three logarithms, no biquad evaluation.
        public double ShapeDeviation(FilterSetting subLowPass, FilterSetting midbassHighPass, int rate)
        {
            double crossing = Math.Sqrt(subLowPass.FrequencyHz * midbassHighPass.FrequencyHz);
            double span = Math.Sqrt(2.0);
            double worst = 0.0;
            foreach (double hz in new[] { crossing / span, crossing, crossing * span })
            {
                Complex low = EdgeAt("shape-lp", subLowPass, new CrossoverSpec(CrossoverKind.LowPass, LowPassEdge: EdgeOf(subLowPass, besselCornerScale)), hz, rate);
                Complex high = EdgeAt("shape-hp", midbassHighPass, new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: EdgeOf(midbassHighPass, besselCornerScale)), hz, rate);
                double magnitude = (low + high).Magnitude;
                if (magnitude > 0.0 && double.IsFinite(magnitude))
                {
                    worst = Math.Max(worst, Math.Abs(20.0 * Math.Log10(magnitude)));
                }
            }

            return worst;
        }

        // One edge's complex response at one of the shape's three frequencies, cached per (slot, edge, frequency): the
        // points are the same three the design's own estimate uses, so the cache holds at most six entries per pair's
        // edges and the lattice's whole shape read costs each edge three biquad evaluations ONCE.
        private Complex EdgeAt(string slot, FilterSetting edge, CrossoverSpec spec, double hz, int rate)
        {
            // A cache key is built under the invariant culture: under pt-BR the default formatting writes
            // "70,000000" and the same edge would then miss its own cache entry (Req. 25.4).
            string key = FormattableString.Invariant($"{slot}|{KeyOf(edge)}|{hz:F6}");
            if (shapeValues.TryGetValue(key, out Complex cached))
            {
                return cached;
            }

            Complex value = CrossoverFilter.Response(spec, hz, rate);
            shapeValues[key] = value;
            return value;
        }

        private readonly Dictionary<string, Complex> shapeValues = new(StringComparer.Ordinal);

        // The alignment league's read of ONE pair: the best 0.5·(worst + mean) summed loss over every (delay, polarity)
        // of the league, on both cached vectors at once. The buffers are held by the cache so the read allocates nothing
        // per pair. Three facts keep the inner loop arithmetic only:
        //   • the loss's denominator |a|+|b| does not depend on delay or polarity — it is computed once per bin;
        //   • the numerator |a ± b·e^(−jφ)|² = |a|²+|b|² ± 2·Re(a·conj(b)·e^(−jφ)), and the delay enters only as the
        //     angle of the SAME product a·conj(b), which is computed once per bin;
        //   • a polarity flip conjugates that product, which is exactly what a 180° flip of b does to the sum.
        // One loop per point, no LINQ, no closures — the whole short list's arithmetic in one place.
        public double LeagueBest(
            Complex[][] lower, Complex[][] upper, IReadOnlyList<double> frequencies, double crossingHz,
            DeviceProfile profile, LeagueScratch scratch)
        {
            ArgumentNullException.ThrowIfNull(scratch);
            int points = Math.Min(lower.Length, upper.Length);
            int bins = frequencies.Count;
            if (points == 0 || bins == 0)
            {
                return double.NegativeInfinity;
            }

            IReadOnlyList<(double DelayMs, Complex[] Phasor)> table = LeaguePhasors(profile);
            double low = crossingHz / Math.Sqrt(2.0);
            double high = crossingHz * Math.Sqrt(2.0);

            // The loss's band is CONTIGUOUS on the log grid (fx/√2 .. fx·√2), so the loops below walk its own index
            // window instead of testing every bin of the whole grid for membership — the same arithmetic, a fifth of the
            // iterations, and the short list's own lattice becomes affordable to read in full.
            int firstBin = FirstAtOrAbove(frequencies, low);
            int lastBin = LastAtOrBelow(frequencies, high);
            int bandBins = Math.Max(0, lastBin - firstBin + 1);
            int flatBins = points * bandBins;
            if (bandBins == 0)
            {
                return double.NegativeInfinity;
            }

            // Per-pair scratch, sized once per THREAD and reused for every pair that thread reads. It belongs to the
            // caller (LeagueScratch) because the lattice now runs on several threads at once: sharing one buffer across
            // them would make each pair's score depend on who else was running.
            scratch.Ensure(flatBins);
            double[] magA = scratch.MagA;
            double[] magB = scratch.MagB;
            Complex[] products = scratch.Products;
            int usable = 0;
            for (int p = 0; p < points; p++)
            {
                Complex[] a = lower[p];
                Complex[] b = upper[p];
                int row = p * bandBins;
                for (int i = firstBin; i <= lastBin && i < a.Length && i < b.Length; i++)
                {
                    double am = a[i].Magnitude;
                    double bm = b[i].Magnitude;
                    int flat = row + (i - firstBin);
                    if (am > 0.0 && bm > 0.0)
                    {
                        magA[flat] = am;
                        magB[flat] = bm;
                        products[flat] = a[i] * Complex.Conjugate(b[i]);
                        usable++;
                    }
                    else
                    {
                        magA[flat] = 0.0;
                    }
                }
            }

            if (usable == 0)
            {
                return double.NegativeInfinity;
            }

            double best = double.NegativeInfinity;
            for (int d = 0; d < table.Count; d++)
            {
                Complex[] phasor = table[d].Phasor;
                for (int polarity = 0; polarity < 2; polarity++)
                {
                    double worst = double.PositiveInfinity;
                    double total = 0.0;
                    int counted = 0;
                    for (int p = 0; p < points; p++)
                    {
                        int row = p * bandBins;
                        for (int i = 0; i < bandBins; i++)
                        {
                            int flat = row + i;
                            if (magA[flat] <= 0.0)
                            {
                                continue;
                            }

                            // The phasor's index is the bin's ABSOLUTE position on the grid, while `i` here is the
                            // band-relative one. The delay's own factor is e^(−jφ), but the product enters the sum's
                            // magnitude as conj(b·e^(−jφ)) = conj(b)·e^(+jφ), so the phasor the product takes is the
                            // CONJUGATE of the delay's own — the delay is applied by rotating in the opposite direction.
                            Complex product = products[flat] * Complex.Conjugate(phasor[firstBin + i]);
                            double numeratorSquared =
                                magA[flat] * magA[flat] + magB[flat] * magB[flat] +
                                2.0 * (polarity == 1 ? -product.Real : product.Real);
                            double denominator = magA[flat] + magB[flat];
                            double value = numeratorSquared > 0.0
                                ? 20.0 * Math.Log10(Math.Sqrt(numeratorSquared) / denominator)
                                : JunctionConstants.SumLossFloorDb;
                            double loss = Math.Max(JunctionConstants.SumLossFloorDb, value);
                            worst = Math.Min(worst, loss);
                            total += loss;
                            counted++;
                        }
                    }

                    if (counted > 0)
                    {
                        best = Math.Max(best, 0.5 * (worst + total / counted));
                    }
                }
            }

            return best;
        }

        // The pair's crossing column, cached per pair of edges: the DB-per-bin difference is the same for every pair that
        // dials the same two edges, and the lattice revisits edges heavily on both sides.
        public int? CrossingColumn(FilterSetting subLowPass, FilterSetting midbassHighPass)
        {
            int count = Frequencies.Count;
            if (crossingDifferences is null || crossingDifferences.Length < count)
            {
                crossingDifferences = new double[count];
                crossingSeen = new int[count];
                crossingLowerDb = new double[count];
                crossingZeroDb = new double[count];
                crossingPower = new double[count];
            }

            return CrossingColumnOf(
                SubLowPass(subLowPass), MidbassHighPass(midbassHighPass), Frequencies, JunctionClass.Bass,
                crossingDifferences, crossingSeen!, crossingLowerDb!, crossingZeroDb!, crossingPower!);
        }

        // The crossing's FREQUENCY, interpolated in log(f) between the two valid bins that straddle it (Req. 15.8's read).
        // CrossingIndex names the bin at which the upper way has just overtaken the lower one; the true crossing lies between
        // that bin and the previous valid one, and taking the bin's own frequency would quantize the crossing to the grid —
        // up to a sixth of an octave at the low end, which is exactly where the separation rule reads fx/2 and 2·fx for its
        // 24 dB. A bin where the difference is exactly zero is the crossing itself. NaN when the ways never cross.
        public double CrossingFrequencyHz(FilterSetting subLowPass, FilterSetting midbassHighPass)
        {
            if (CrossingColumn(subLowPass, midbassHighPass) is not { } column || column < 0)
            {
                return double.NaN;
            }

            IReadOnlyList<double> frequencies = Frequencies;
            double here = crossingLowerDb![column];
            if (!double.IsFinite(here))
            {
                return frequencies[column];
            }

            if (here == 0.0)
            {
                return frequencies[column];
            }

            // The nearest valid bin BEFORE this one; a crossing is only reported after a non-negative reading, so it exists.
            int previous = column - 1;
            while (previous >= 0)
            {
                double there = crossingLowerDb![previous];
                if (double.IsFinite(there))
                {
                    // ln(fx) = ln(f0) + d0 / (d0 - d1) · (ln(f1) − ln(f0)), with d0 at the previous bin and d1 here.
                    double d0 = there;
                    double d1 = here;
                    if (d0 - d1 != 0.0)
                    {
                        double logFx = Math.Log(frequencies[previous]) +
                                       (d0 / (d0 - d1)) * (Math.Log(frequencies[column]) - Math.Log(frequencies[previous]));
                        return Math.Exp(logFx);
                    }

                    return frequencies[column];
                }

                previous--;
            }

            return frequencies[column];
        }

        // The crossing read's scratch, held by the cache and reused for every pair: the lattice brings 39 000 pairs, and
        // four fresh arrays per pair is the allocation the read cannot afford.
        private double[]? crossingDifferences;
        private int[]? crossingSeen;
        private double[]? crossingLowerDb;
        private double[]? crossingZeroDb;
        private double[]? crossingPower;

        private Complex[][] Values(string slot, FilterSetting edge, bool highPass)
        {
            string key = $"{slot}|{KeyOf(edge)}";
            if (byEdge.TryGetValue(key, out Complex[][]? cached))
            {
                return cached;
            }

            var chain = new ChannelChain(
                LowPass: highPass ? null : edge,
                HighPass: highPass ? edge : null);
            Func<double, Complex> response = ChainSimulator.Response(chain, rate, HelixLaw.Instance, besselCornerScale);
            var values = new Complex[points.Count][];
            for (int i = 0; i < points.Count; i++)
            {
                PointSpectrum plant = highPass ? points[i].Midbass.Spectrum : points[i].Sub.Spectrum;
                // The midbass's own channel delay is part of the chain it runs: the full solver adds it to every
                // candidate's shift, so the short list must read the same way or its crossing belongs to another car.
                double delayMs = highPass && i < midbassDelaysMs.Count ? midbassDelaysMs[i] : 0.0;
                var row = new Complex[plant.Count];
                for (int bin = 0; bin < plant.Count; bin++)
                {
                    if (plant.Values[bin] is not { } value)
                    {
                        row[bin] = Complex.Zero;
                        continue;
                    }

                    double hz = plant.FrequenciesHz[bin];
                    Complex filtered = value * response(hz);
                    row[bin] = delayMs == 0.0
                        ? filtered
                        : filtered * Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delayMs / 1000.0);
                }

                values[i] = row;
            }

            byEdge[key] = values;
            return values;
        }
    }

    // The crossing column of a pair of cached vectors: the RMS difference of the ways' magnitudes across the points,
    // descending through zero inside the window. −1 when the ways do not cross there. The three scratch buffers are the
    // caller's own — the lattice reads 39 000 pairs, and a fresh array per pair would spend the short list's whole budget
    // on the garbage collector. A null buffer is allocated once and handed back; the zero row is a fixed array of NaN-free
    // zeros, so it is shared and never rebuilt.
    private static int CrossingColumnOf(
        Complex[][] lower, Complex[][] upper, IReadOnlyList<double> frequencies, JunctionClass junction,
        double[] differencesBuffer, int[] seenBuffer, double[] lowerDbBuffer, double[] zeroDbBuffer,
        double[] seenPowerBuffer)
    {
        int count = frequencies.Count;
        if (count == 0 || lower.Length == 0)
        {
            return -1;
        }

        double[] differences = differencesBuffer;
        int[] seen = seenBuffer;
        double[] lowerDb = lowerDbBuffer;
        double[] seenPower = seenPowerBuffer;
        Array.Clear(differences, 0, count);
        Array.Clear(seen, 0, count);
        Array.Clear(seenPower, 0, count);

        // The crossing is read on the ratio of the SUMMED POWERS across the points, not on the mean of per-point dB ratios.
        // The two differ whenever the points disagree: averaging 20·log10(a/b) lets a quiet point's ratio weigh as much as a
        // loud one, and it is not the quantity the solver reads. The solver sums |a|² and |b|² over the same points and takes
        // 10·log10(sum|a|² / sum|b|²) (SubIntegrationSolver's own crossing read), so the planner's short list and the plan's
        // full evaluation now agree on where the ways meet.
        for (int p = 0; p < lower.Length && p < upper.Length; p++)
        {
            Complex[] a = lower[p];
            Complex[] b = upper[p];
            for (int i = 0; i < count && i < a.Length && i < b.Length; i++)
            {
                double am = a[i].Magnitude;
                double bm = b[i].Magnitude;
                if (!(am > 0.0) || !(bm > 0.0))
                {
                    continue;
                }

                differences[i] += am * am;
                seenPower[i] += bm * bm;
                seen[i]++;
            }
        }

        for (int i = 0; i < count; i++)
        {
            lowerDb[i] = seen[i] > 0 && differences[i] > 0.0 && seenPower[i] > 0.0
                ? 10.0 * Math.Log10(differences[i] / seenPower[i])
                : double.NaN;
        }

        int first = FirstAtOrAbove(frequencies, junction.CrossingWindow.Lo);
        int last = LastAtOrBelow(frequencies, junction.CrossingWindow.Hi);
        return JunctionMetrics.CrossingIndex(lowerDb, zeroDbBuffer, Math.Max(0, first), Math.Min(count - 1, last)) ?? -1;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Upper junctions (Req. 15.4, 15.5, 15.8, 15.10; Property 29)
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
        IReadOnlyList<CurveValue> PredictedSum)
    {
        public string Key => $"{KeyOf(LowerLowPass)}|{KeyOf(UpperHighPass)}";
    }

    private sealed record UpperResolution(JunctionCandidates Candidates);

    private static UpperResolution ResolveUpper(
        UpperJunctionInputs inputs,
        JunctionClass junction,
        string id,
        RoleOffset? offset,
        FilterSetting? carriedLowerEdge,
        PlannerInputs plannerInputs,
        BassResolution bass,
        DeviceProfile profile,
        PlannerOptions options,
        PlannerPorts ports,
        List<WizardMessage> warnings,
        List<string> log)
    {
        int rate = profile.Grid.ProcessorSampleRateHz;
        (double lowHz, double highHz) = JunctionWindow(inputs, junction, profile, ports, log);
        if (!(highHz > lowHz))
        {
            warnings.Add(new WizardMessage(
                NoCandidatesCode, WizardMessageSeverity.Warning,
                $"A janela da junção {junction.Name} ficou vazia: nenhuma frequência da grade do perfil serve.", id));
            return new UpperResolution(new JunctionCandidates(id, JunctionName(junction), []));
        }

        IReadOnlyList<(FilterSetting LowPass, FilterSetting HighPass)> proposed =
            ProposeUpper(inputs, profile, lowHz, highHz, ports, log);

        // Whether the bass protection can be certified at all: it needs the delivered bass candidate and its request. When
        // either is missing the drop is NaN, never a silent zero, and the candidate is reported as uncertified (Req. 15.4).
        bool canCertifyBass = bass.Best is not null && bass.BestRequest is not null;

        var accepted = new List<UpperScored>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var bassCosts = new Dictionary<string, (double DropOct, bool Preserved)>(StringComparer.Ordinal);
        int uncertified = 0;
        foreach ((FilterSetting lowPass, FilterSetting highPass) in proposed)
        {
            // The device must offer BOTH combinations, family and slope together — the tuner's two flat lists cannot
            // promise that (Req. 15.1).
            if (!IsOnGrid(profile, lowPass) || !IsOnGrid(profile, highPass) ||
                !CrossoverCandidateSpace.IsOfferedBy(profile, lowPass) ||
                !CrossoverCandidateSpace.IsOfferedBy(profile, highPass))
            {
                continue;
            }

            // Each edge is validated against ITS OWN bound after quantization: the low-pass against the class's LowPassBounds
            // and the high-pass against its HighPassBounds. They differ for the mid↔tweeter class (1.6 kHz low-pass, 2 kHz
            // high-pass), so a single shared window would let a tweeter high-pass land at 1600 Hz — below the corner the class
            // itself states it cannot go under (design C3).
            if (!WithinBounds(lowPass, junction.LowPassBounds) || !WithinBounds(highPass, junction.HighPassBounds))
            {
                continue;
            }

            // The upper way's own Fs floor (T20): a driver driven below its resonance with a shallow filter is driven past
            // its excursion limit, so the high-pass must sit at 2×Fs at 24 dB/oct, 3×Fs at 12 dB/oct or 4×Fs at 6 dB/oct.
            // A way whose Fs nobody stated has no floor to enforce.
            if (!DriverProtection.IsSafeHighPass(highPass, FsOf(plannerInputs, inputs.UpperChannelIds)))
            {
                continue;
            }

            string key = $"{KeyOf(lowPass)}|{KeyOf(highPass)}";
            if (!keys.Add(key) ||
                ScoreUpper(inputs, junction, lowPass, highPass, carriedLowerEdge, rate,
                    ChainSimulator.BesselCornerScaleOf(profile), profile.Grid, options.UpperSeparationDb) is not { } reading)
            {
                continue;
            }

            // The bass junction is recomputed with this candidate's own midbass low-pass and the front re-timed for it; a
            // candidate that breaks the bass protection rule is refused (Req. 15.4). A candidate whose cost
            // cannot be CERTIFIED — no delivered bass reference, or a re-read that came back not finite — is refused too:
            // emitting it with an uncertified drop would claim a protection nobody checked.
            double drop = double.NaN;
            if (junction == JunctionClass.MidbassMid)
            {
                if (!canCertifyBass)
                {
                    uncertified++;
                    continue;
                }

                // The cost depends on the low-pass alone, which many pairs share.
                if (!bassCosts.TryGetValue(KeyOf(lowPass), out (double DropOct, bool Preserved) cost))
                {
                    cost = BassMarginDrop(bass.BestRequest!, bass.Best!, lowPass, ports, options);
                    bassCosts[KeyOf(lowPass)] = cost;
                }

                (drop, bool preserved) = cost;
                if (!double.IsFinite(drop))
                {
                    uncertified++;
                    continue;
                }

                if (!preserved)
                {
                    // A decision-log line is user-facing Brazilian Portuguese text, so it is formatted with PtBr and not
                    // with the machine's culture: under en-US it would print a decimal point where the rest of the log
                    // prints a comma.
                    log.Add($"Candidato {PtBr.Number(lowPass.FrequencyHz, 0)} Hz rejeitado: custa {PtBr.Number(drop, 3)} oct da margem do grave.");
                    continue;
                }
            }

            accepted.Add(new UpperScored(
                lowPass, highPass, reading.CrossingHz, reading.MarginOct, reading.MedianWidthOct,
                reading.WorstLossDb, reading.MedianLossDb, reading.PowerSumDb, drop,
                reading.LeftScore, reading.RightScore, reading.PredictedSum));
        }

        if (junction == JunctionClass.MidbassMid && uncertified > 0)
        {
            warnings.Add(new WizardMessage(
                BassProtectionUncertifiedCode, WizardMessageSeverity.Warning,
                $"A proteção da margem do grave não pôde ser conferida em {uncertified} candidato(s): " +
                "o grave não foi avaliado e a margem ficou indeterminada.", id));
        }

        // ONE order for both the log and the Top-3, on the junction's own channels: the minimax of the design's ruler
        // first — the Margin of the Largura_30 for midbass↔mid, the worst ear group's coherent power sum for mid↔tweeter —
        // then the THD demotion (Req. 15.2, 15.5, 15.10).
        IReadOnlyList<string> junctionChannels = JunctionChannels(inputs);
        List<UpperScored> ordered = OrderUpper(accepted, plannerInputs, junction, junctionChannels, options);

        if (ordered.Count > 0)
        {
            // The log names the candidate the plan actually DELIVERS — ordered[0], the head of the same list Top[0] takes.
            // Reading a separate minimax over the raw list could name a distorted candidate, or one that never reached the
            // top because a clean candidate outranked it, and the sheet would then disagree with the log beside it.
            UpperScored leader = ordered[0];
            double worstSide = junction.PowerSum && double.IsFinite(leader.PowerSumDb)
                ? leader.PowerSumDb
                : Math.Min(leader.LeftScore, leader.RightScore);
            log.Add($"Junção {junction.Name}: o candidato minimax é {leader.Key} (pior lado {PtBr.Number(worstSide, 3)}).");
        }

        var top = new List<CrossoverCandidate>(options.TopN);
        foreach (UpperScored candidate in ordered)
        {
            if (top.Count >= options.TopN)
            {
                break;
            }

            double? thd = JunctionThdAt(
                plannerInputs.Thd, junctionChannels, candidate.CrossingHz, junction);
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
                PowerSumDb: junction.PowerSum && double.IsFinite(candidate.PowerSumDb) ? candidate.PowerSumDb : null,
                ThdWarning: thd is { } value && value > options.ThdWarnPercentOf(junction),
                ThdPercent: thd,
                BassMarginDropOct: candidate.BassDropOct,
                LeftMinusRightDelayTicks: offset?.LeftMinusRightDelayTicks,
                LeftMinusRightDelayMs: offset?.LeftMinusRightDelayMs,
                Bass: null,
                PredictedSum: ResampleToDisplay(candidate.PredictedSum)));
        }

        if (top.Count == 0)
        {
            warnings.Add(new WizardMessage(
                NoCandidatesCode, WizardMessageSeverity.Warning,
                $"Nenhum candidato da junção {junction.Name} passou pela separação acústica de uma oitava e pela proteção do grave.",
                id));
        }

        log.Add($"Junção {junction.Name}: {proposed.Count} proposto(s), {accepted.Count} aceito(s) pelas regras.");
        return new UpperResolution(new JunctionCandidates(id, JunctionName(junction), Array.AsReadOnly(top.ToArray())));
    }

    // The design's single ruler for an upper junction and the THD demotion, as ONE deterministic sequence: the minimax of
    // the junction's own score (the Margin of the Largura_30 for midbass↔mid, the worst ear group's power sum for
    // mid↔tweeter), then every candidate whose driver passes the THD limit demoted below the clean ones, then the exact
    // key. The SAME list orders the Top-3 and the log (Req. 15.2, 15.5, 15.10).
    private static List<UpperScored> OrderUpper(
        IReadOnlyList<UpperScored> accepted,
        PlannerInputs plannerInputs,
        JunctionClass junction,
        IReadOnlyList<string> channelIds,
        PlannerOptions options)
    {
        if (accepted.Count == 0)
        {
            return [];
        }

        bool byPowerSum = junction.PowerSum;

        var clean = new List<UpperScored>(accepted.Count);
        var distorted = new List<UpperScored>(accepted.Count);
        foreach (UpperScored candidate in accepted)
        {
            // The reading is taken on the junction's OWN channels and at its own crossing: a rear channel's THD never
            // reaches here (Req. 15.10).
            double? thd = JunctionThdAt(plannerInputs.Thd, channelIds, candidate.CrossingHz, junction);
            (thd is { } value && value > options.ThdWarnPercentOf(junction) ? distorted : clean).Add(candidate);
        }

        int Compare(UpperScored left, UpperScored right)
        {
            // Minimax: the better WORST side first. For a power-sum junction the worst side IS the power sum (one number
            // for the pair); for a width junction it is the smaller of the two sides' Margins (Req. 15.5).
            double leftWorst = byPowerSum && double.IsFinite(left.PowerSumDb)
                ? left.PowerSumDb
                : Math.Min(left.LeftScore, left.RightScore);
            double rightWorst = byPowerSum && double.IsFinite(right.PowerSumDb)
                ? right.PowerSumDb
                : Math.Min(right.LeftScore, right.RightScore);
            // CompareScores(left, right) already puts the LARGER score first (it is right.CompareTo(left)), so the arguments
            // go in the same order as the two scores. Passing them swapped — as the earlier code did — inverted the minimax
            // and delivered the candidate with the SMALLER worst side.
            int byWorst = CompareScores(leftWorst, rightWorst);
            if (byWorst != 0)
            {
                return byWorst;
            }

            int byMargin = right.MarginOct.CompareTo(left.MarginOct);
            if (byMargin != 0)
            {
                return byMargin;
            }

            int byWidth = right.MedianWidthOct.CompareTo(left.MedianWidthOct);
            return byWidth != 0 ? byWidth : string.CompareOrdinal(left.Key, right.Key);
        }

        clean.Sort(Compare);
        distorted.Sort(Compare);
        return [.. clean, .. distorted];
    }

    private static (double LowHz, double HighHz) JunctionWindow(
        UpperJunctionInputs inputs, JunctionClass junction, DeviceProfile profile, PlannerPorts ports, List<string> log)
    {
        double low = junction.LowPassBounds.Lo;
        double high = junction.LowPassBounds.Hi;

        // The auto-setup only refines the window when it can read both ways' magnitudes, and it is handed the REAL roles of
        // the junction: a tweeter's window is not a midrange's (Req. 15.1).
        try
        {
            if (inputs.TuneSides is { Count: > 0 } sides &&
                sides[0].LowerMagnitude is { Count: > 1 } lowerMagnitude &&
                sides[0].UpperMagnitude is { Count: > 1 } upperMagnitude)
            {
                CrossoverAutoSetupOptions setup = CrossoverCandidateSpace.AutoSetupOptions(profile, sides[0].SampleRate);
                JunctionWindowResolution resolved = ports.ResolveWindow(
                    [
                        new AutoSetupSource(lowerMagnitude, DriverTypeOf(inputs.Junction, upper: false)),
                        new AutoSetupSource(upperMagnitude, DriverTypeOf(inputs.Junction, upper: true))
                    ],
                    0,
                    setup);
                if (resolved.HighHz > resolved.LowHz)
                {
                    low = Math.Max(low, resolved.LowHz);
                    high = Math.Min(high, resolved.HighHz);
                    log.Add(
                        $"Janela {junction.Name}: {PtBr.Number(resolved.LowHz, 0)}–{PtBr.Number(resolved.HighHz, 0)} Hz pela resolução do ajuste automático.");
                }
            }
        }
        catch (ArgumentException)
        {
            // A window the auto-setup refuses leaves the class's own bounds in place.
        }

        return (low, high);
    }

    // The real role of each way of a junction, for the auto-setup's window: midbass↔mid is midbass/midrange, mid↔tweeter
    // is midrange/tweeter.
    private static DriverType DriverTypeOf(JunctionClass junction, bool upper)
    {
        if (junction == JunctionClass.MidbassMid)
        {
            return upper ? DriverType.Midrange : DriverType.Midbass;
        }

        return upper ? DriverType.Tweeter : DriverType.Midrange;
    }

    private static IReadOnlyList<(FilterSetting LowPass, FilterSetting HighPass)> ProposeUpper(
        UpperJunctionInputs inputs, DeviceProfile profile, double lowHz, double highHz, PlannerPorts ports, List<string> log)
    {
        if (inputs.TuneSides is { Count: > 0 } sides)
        {
            // The tuner's two flat lists cannot express "each family with its own slopes", so it runs once per group of
            // families that share a slope list. A single call over the union would let a family propose a slope it does not
            // have (Linkwitz-Riley 12 on a profile whose LR list is 24 only) and let that pair take the few slots the tuner
            // reports, crowding out the combinations the device really offers; a single call over the INTERSECTION would
            // delete the slopes only one family has (Butterworth 6/18 on a profile that is otherwise 12/24).
            var proposed = new List<(FilterSetting, FilterSetting)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int runs = 0;
            foreach (JunctionTuneOptions options in CrossoverCandidateSpace.TuneOptionGroups(profile, lowHz, highHz))
            {
                JunctionTuneResult tuned;
                try
                {
                    tuned = ports.UpperTune(sides, options);
                    runs++;
                }
                catch (ArgumentException)
                {
                    // One group the tuner refuses does not silence the others; with none left the lattice below is used.
                    continue;
                }

                foreach (JunctionTuneCandidate candidate in new[] { tuned.Current, tuned.Best }.Concat(tuned.RunnersUp))
                {
                    if (candidate.LowerLowPass is not { } lowPass || candidate.UpperHighPass is not { } highPass)
                    {
                        continue;
                    }

                    FilterSetting lower = Canonical(profile, lowPass);
                    FilterSetting upper = Canonical(profile, highPass);

                    // A family's group only ever offers its own slopes, but the canonical edge is re-checked anyway so the
                    // association the two flat lists lose can never reach the plan (Req. 15.1).
                    if (!CrossoverCandidateSpace.IsOfferedBy(profile, lower) ||
                        !CrossoverCandidateSpace.IsOfferedBy(profile, upper))
                    {
                        continue;
                    }

                    string key = $"{KeyOf(lower)}|{KeyOf(upper)}";
                    if (seen.Add(key))
                    {
                        proposed.Add((lower, upper));
                    }
                }
            }

            if (runs > 0)
            {
                log.Add($"Conjunto do afinador: {proposed.Count} par(es) de cantos, {runs} família(s) por inclinações.");
                return proposed;
            }
        }

        // No tuner view: the device's own lattice is the candidate set. The sweep covers the resolved window with corners
        // separated on a 1/12-octave grid and walks them in order of slope, so the pairs that CAN meet the separation rule
        // are the ones scored — a blind even stride over the flat lattice spent most of its 24 slots on pairs whose corners
        // were too close to separate, which is exactly what made the fallback return nothing. The lattice is grouped by
        // (family, slope) and each group is swept across the window, its corners paired with a neighbour far enough away to
        // plausibly clear the rule at the steepest slope the group offers.
        IReadOnlyList<FilterSetting> corners = CrossoverCandidateSpace.Lattice(profile, (lowHz, highHz));
        var lattice = new List<(FilterSetting LowPass, FilterSetting HighPass)>(UpperLatticeSample);
        var latticeSeen = new HashSet<string>(StringComparer.Ordinal);

        void Offer((FilterSetting LowPass, FilterSetting HighPass) pair)
        {
            string key = $"{KeyOf(pair.LowPass)}|{KeyOf(pair.HighPass)}";
            if (lattice.Count < UpperLatticeSample && latticeSeen.Add(key))
            {
                lattice.Add(pair);
            }
        }

        // Grouped by family and slope: each group's corners are the ones the device dials, and pairing two of them keeps
        // the family/slope association the lattice was built from (Req. 15.1).
        //
        // The groups are walked in ROUNDS, one pair each per round. Draining one group before the next is what went wrong: a
        // family-alphabetical order spent the whole budget on Butterworth's gentle slopes, and a slope-descending order spent
        // it on the steep groups and starved the pairs whose crossing sits where the drivers actually need it — measured, it
        // left a junction with no clean candidate at all in the THD example. The round-robin is what puts every family and
        // every slope in front of the 24 slots, and it does so WITHOUT preferring one slope over another: the group order is
        // only a deterministic tie-break, and the fan-out across groups is what shares the budget.
        var groups = corners
            .GroupBy(edge => (edge.Family, edge.SlopeDbPerOctave))
            .OrderBy(grouped => grouped.Key.Family)
            .ThenBy(grouped => grouped.Key.SlopeDbPerOctave)
            .Select(grouped => grouped.OrderBy(edge => edge.FrequencyHz).ToArray())
            .Where(at => at.Length > 0)
            .ToArray();

        // The pairs each group offers, enumerated ONCE in a deterministic order and then handed out by the round-robin.
        // Enumerating every i < j is what guarantees the widest pair — (at[0], at[Length-1]) — is offered for every group
        // with at least two corners, which the old middle±offset/2 walk never reached: it produced (1,1) and (1,2) for a
        // two-corner group, and stopped short of (0,3) for a four-corner one. Only valid pairs are generated (i < j), so
        // no duplicate and no inverted pair can enter the lattice.
        //
        // The order puts the pairs whose corners meet nearest the WINDOW's middle first, because that is where the handover
        // has data on both sides; among equals, the wider separation goes first, since the separation rule is easier to
        // clear the further apart the corners are. Both keys are exact integers, so the order never depends on culture or
        // on the sort implementation.
        (int Low, int High)[][] pairsByGroup = groups.Select(SeparatePairsInOrder).ToArray();

        var cursors = new int[groups.Length];
        bool progressed = true;
        while (progressed && lattice.Count < UpperLatticeSample)
        {
            progressed = false;

            // Every group contributes exactly ONE pair per round, so all eighteen families/slopes are represented before any
            // of them repeats — the budget is shared, not drained. What spreads the CROSSINGS is the group's own ordering
            // (SeparatePairsInOrder walks its bands), and the cursor below advances every group through that order in step.
            for (int g = 0; g < groups.Length && lattice.Count < UpperLatticeSample; g++)
            {
                (int Low, int High)[] pairsOfGroup = pairsByGroup[g];
                if (cursors[g] >= pairsOfGroup.Length)
                {
                    continue;
                }

                (int lowIndex, int highIndex) = pairsOfGroup[cursors[g]];
                cursors[g]++;
                progressed = true;
                Offer((groups[g][lowIndex], groups[g][highIndex]));
            }
        }

        // Whatever the sweep left unfilled (a group too narrow to pair) still gets a corner, so the fallback never comes back
        // empty for lack of a partner.
        for (int i = 0; i < corners.Count && lattice.Count < UpperLatticeSample; i++)
        {
            Offer((corners[i], corners[i]));
        }

        log.Add($"Reticulado do perfil: {lattice.Count} par(es) de cantos (de {corners.Count}).");
        return lattice;
    }

    /// <summary>
    /// The corner pairs one (family, slope) group offers, in the order the fallback's round-robin hands them out: the pairs
    /// whose corners straddle the group's middle come first, working outward, and the widest pair <c>(0, Length-1)</c> is
    /// guaranteed to be among them — which the old middle±offset/2 walk never achieved, since it produced <c>(1,1)</c> and
    /// <c>(1,2)</c> for a two-corner group and never reached <c>(0,3)</c> for a four-corner one. The enumeration is complete:
    /// every <c>i &lt; j</c> appears exactly once, so no inverted pair and no duplicate can reach the lattice, and the order is
    /// a total function of the indices, so two runs over the same corners produce the same sequence.
    /// </summary>
    /// <param name="corners">The group's corners, in ascending frequency.</param>
    /// <returns>The pairs as index pairs into <paramref name="corners"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="corners"/> is null.</exception>
    internal static (int Low, int High)[] SeparatePairsInOrder(IReadOnlyList<FilterSetting> corners)
    {
        ArgumentNullException.ThrowIfNull(corners);

        // The walk starts at the group's MIDDLE and works outward, exactly as the original sweep did: a pair whose corners
        // straddle the middle is the handover the two drivers actually share, and everything near it is where a junction's
        // candidates live. This order is preserved because a THD example depends on it — it needs candidates whose crossing
        // sits just above a dirty band a couple of kilohertz up, and an order that led with the extremes moved them out.
        //
        // What the original missed is the group's WIDEST pair, (0, last): its middle±offset/2 walk never reaches the ends of a
        // long group, and for a two-corner group it produced (1,1) and (1,2) and so never offered (0,1) at all. That pair is
        // appended last here, so it is always available to the round-robin while the middle keeps the first slots.
        var pairs = new List<(int Low, int High)>();
        int last = corners.Count - 1;
        int middle = corners.Count / 2;
        var emitted = new HashSet<(int, int)>();
        for (int offset = 0; offset <= corners.Count * 2; offset++)
        {
            int low = middle - offset / 2;
            int high = middle + (offset + 1) / 2;
            if (low < 0 || high > last || low >= high)
            {
                if (low < 0 && high > last)
                {
                    break;
                }

                continue;
            }

            if (emitted.Add((low, high)))
            {
                pairs.Add((low, high));
            }
        }

        // Any pair the outward walk skipped (it only walks one diagonal family) is added in index order, so every i < j is
        // eventually offered and the enumeration stays complete and deterministic.
        for (int i = 0; i <= last; i++)
        {
            for (int j = i + 1; j <= last; j++)
            {
                if (emitted.Add((i, j)))
                {
                    pairs.Add((i, j));
                }
            }
        }

        return pairs.ToArray();
    }

    // The value the DEVICE really dials for an edge the tuner proposed: its frequency on the profile's step and its family
    // and slope as the profile states them, never a hand-built copy (Req. 15.1, 15.13).
    // True when an edge's quantized corner lies inside the bound that applies to ITS side of the junction.
    private static bool WithinBounds(FilterSetting edge, (double Lo, double Hi) bounds) =>
        edge.FrequencyHz >= bounds.Lo - 1e-9 && edge.FrequencyHz <= bounds.Hi + 1e-9;

    private static FilterSetting Canonical(DeviceProfile profile, CrossoverEdge edge)
    {
        FilterSetting setting = new(edge.Family, edge.SlopeDbPerOctave, edge.FrequencyHz);
        return profile.Grid.CheckFilter(setting) is { IsAccepted: true } accepted ? accepted.Value : setting;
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

    // Scores one candidate on the plants themselves, through the FULL chain the junction hands over: the lower way runs
    // the edges the junctions below already chose and its own new low-pass, the upper way its new high-pass. The two
    // sides' scores are the junction's own ruler — the Margin of the Largura_30 below 1 kHz, the worst ear group's power
    // sum above it — never the nominal width for both (Req. 15.2, 15.5, 13.3, 13.11).
    private static UpperReading? ScoreUpper(
        UpperJunctionInputs inputs,
        JunctionClass junction,
        FilterSetting lowPass,
        FilterSetting highPass,
        FilterSetting? carriedLowerEdge,
        int rate,
        double besselCornerScale,
        DeviceGrid grid,
        double separationDb)
    {
        IPhaseRotationLaw law = HelixLaw.Instance;
        var lowerChain = new ChannelChain(HighPass: carriedLowerEdge, LowPass: lowPass);
        var upperChain = new ChannelChain(HighPass: highPass);

        var pairs = new List<(PointSpectrum Lower, PointSpectrum Upper)>();
        var sideCounts = new int[2];
        int side = 0;
        var simulatedByPhysicalPoint = new List<(string Canonical, PointSpectrum Lower, PointSpectrum Upper)>();
        foreach ((IReadOnlyList<UpperJunctionPoint> points, string name) in new[]
                 {
                     (inputs.Left, "esquerdo"), (inputs.Right, "direito")
                 })
        {
            var sidePairs = new List<(PointSpectrum Lower, PointSpectrum Upper)>(points.Count);
            foreach (UpperJunctionPoint point in points)
            {
                PointSpectrum lower = ChainSimulator.Simulate(point.Lower.Spectrum, lowerChain, rate, law, besselCornerScale);
                PointSpectrum upper = ChainSimulator.Simulate(point.Upper.Spectrum, upperChain, rate, law, besselCornerScale);
                sidePairs.Add((lower, upper));

                // The point's PHYSICAL position, when its id names one of the protocol's p1–p9. The ear groups below are
                // read from these, not from the channel, because an ear does not hear a channel.
                if (WizardPoints.TryCanonical(point.Lower.PointId, out string canonical))
                {
                    simulatedByPhysicalPoint.Add((canonical, lower, upper));
                }
            }

            sideCounts[side++] = sidePairs.Count;
            pairs.AddRange(sidePairs);
        }

        // The ear groups the design reads the power sum on (Req. 13.11): the left ear (p2–p4), the right ear (p6–p8) and the
        // centre (p1, p5, p9). Grouping by CHANNEL instead — which the earlier code did — merges the two cars' sides into one
        // "esquerdo" and one "direito" that each hold a full set of the OTHER ear's points, so a cancellation at the centre of
        // the head could never be seen: it is split across both channel groups and halves in each. A project whose points are
        // not the protocol's falls back to the channel grouping with an explicit name, never to an empty set.
        var earGroups = new List<PowerSumGroup>();
        if (simulatedByPhysicalPoint.Count > 0)
        {
            foreach ((string name, string[] members) in new[]
                     {
                         ("esquerdo", new[] { "p2", "p3", "p4" }),
                         ("direito", new[] { "p6", "p7", "p8" }),
                         ("central", new[] { "p1", "p5", "p9" })
                     })
            {
                var group = new List<(PointSpectrum Lower, PointSpectrum Upper)>();
                foreach ((string canonical, PointSpectrum lower, PointSpectrum upper) in simulatedByPhysicalPoint)
                {
                    if (Array.IndexOf(members, canonical) >= 0)
                    {
                        group.Add((lower, upper));
                    }
                }

                if (group.Count > 0)
                {
                    earGroups.Add(new PowerSumGroup(
                        name,
                        Array.AsReadOnly(group.Select(pair => ArrayOf(pair.Lower)).ToArray()),
                        Array.AsReadOnly(group.Select(pair => ArrayOf(pair.Upper)).ToArray())));
                }
            }
        }
        else
        {
            // No protocol point names: fall back to the channel sides, the explicit degradation the caller can see in the name.
            int fallbackCursor = 0;
            foreach ((int count, string name) in new[] { (sideCounts[0], "esquerdo"), (sideCounts[1], "direito") })
            {
                if (count > 0)
                {
                    var group = pairs.GetRange(fallbackCursor, count);
                    earGroups.Add(new PowerSumGroup(
                        name,
                        Array.AsReadOnly(group.Select(pair => ArrayOf(pair.Lower)).ToArray()),
                        Array.AsReadOnly(group.Select(pair => ArrayOf(pair.Upper)).ToArray())));
                }

                fallbackCursor += count;
            }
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

        IReadOnlyList<double> frequencies = pairs[0].Lower.FrequenciesHz;
        double crossing = InterpolatedCrossing(pairs, column);
        if (!SeparatedAt(pairs, crossing, separationDb, SeparationOctaves))
        {
            return null;
        }

        var widths = new List<double>(pairs.Count);
        var losses = new List<double>(pairs.Count);
        var leftWidths = new List<double>(sideCounts[0]);
        var rightWidths = new List<double>(sideCounts[1]);

        // The relative time alignment the pair really needs (Req. 15.2, 15.5): the two ways arrive with different times of
        // flight, and scoring them at a zero relative delay measures a junction nobody dials — a symmetric Linkwitz-Riley
        // pair whose upper way arrives 1.40 ms late reads a zero width and is thrown away, while an asymmetric pair that
        // happens to be deflected into phase at zero wins. The search walks the device's own delay grid and keeps the shift
        // that maximizes the worst-case Largura_30 across the points; the widths, the losses and the Margin are then read at
        // THAT shift, which is the alignment the sheet can actually dial.
        int alignmentTicks = BestAlignmentTicks(pairs, column, grid);
        double alignmentMs = grid.DelayMs(alignmentTicks);

        int cursor = 0;
        foreach ((PointSpectrum lowerSpectrum, PointSpectrum upperSpectrum) in pairs)
        {
            Complex[] lower = ValuesOf(lowerSpectrum);
            Complex[] upper = Shift(ValuesOf(upperSpectrum), frequencies, alignmentMs);
            double width = JunctionMetrics.Width30Oct(lower, upper, column);
            widths.Add(width);

            // The loss reads the pair as the capture has it, with the upper way shifted once by the alignment — the same
            // shift the width just read. A bin where either way is null is "no reading" and stays out of the window,
            // instead of counting as a zero that sums to a cancellation.
            losses.Add(JunctionMetrics.SumLossDb(
                ArrayOf(lowerSpectrum),
                ShiftNullable(upperSpectrum.Values, frequencies, alignmentMs),
                frequencies,
                crossing));
            (cursor < sideCounts[0] ? leftWidths : rightWidths).Add(width);
            cursor++;
        }

        // THE MARGIN of the Largura_30 over the junction's own reach (Req. 13.3), and the worst ear group's coherent power
        // sum at the SAME reach above 1 kHz (Req. 13.11). Both are read around the alignment found above.
        double margin = MarginOf(inputs, junction, lowerChain, upperChain, rate, column, besselCornerScale, grid, alignmentTicks);

        double powerSum = double.NaN;
        if (junction.PowerSum && earGroups.Count > 0)
        {
            // The power sum is read across the junction's whole reach, not at the alignment alone (Req. 13.11): the score
            // must report the WORST the head can move, so a cancellation that appears a tick either side is caught. The
            // reach is the junction's own (0.02 ms above 1 kHz) expressed in the profile's delay ticks, and the worst group
            // decides. The alignment found above is the centre of that reach, not a zero shift.
            int reachTicks = ReachTicks(junction.ReachMs, grid.DelayStepMs);
            double worstSum = double.PositiveInfinity;
            // The reach is walked inside the device's own delay range: a tick below zero or above the ceiling is not a delay
            // the sheet could dial, and reading one would report a worst case for a shift nobody can apply.
            int firstTick = Math.Max(-grid.MaxDelayTicks, alignmentTicks - reachTicks);
            int lastTick = Math.Min(grid.MaxDelayTicks, alignmentTicks + reachTicks);
            for (int ticks = firstTick; ticks <= lastTick; ticks++)
            {
                double shiftMs = grid.DelayMs(ticks);
                double atShift = JunctionMetrics.WorstGroupPowerSumDb(earGroups, frequencies, shiftMs, crossing);
                if (double.IsFinite(atShift))
                {
                    worstSum = Math.Min(worstSum, atShift);
                }
            }

            powerSum = double.IsFinite(worstSum) ? worstSum : double.NaN;
        }

        // The per-side score is the junction's own measure: the Margin on both seats below 1 kHz, the power sum above it.
        // The power sum is one number for the pair, so a power-sum junction scores both sides with it.
        double leftScore = junction.PowerSum && double.IsFinite(powerSum)
            ? powerSum
            : sideCounts[0] > 0
                ? MarginOfSide(inputs.Left, junction, lowerChain, upperChain, rate, column, besselCornerScale, grid, alignmentTicks)
                : margin;
        double rightScore = junction.PowerSum && double.IsFinite(powerSum)
            ? powerSum
            : sideCounts[1] > 0
                ? MarginOfSide(inputs.Right, junction, lowerChain, upperChain, rate, column, besselCornerScale, grid, alignmentTicks)
                : margin;

        // The predicted sum from that same full chain, on the decision grid, read at the SAME alignment the widths, the losses
        // and the Margin were read at: the sum the sheet publishes is the sum of the chain the sheet dials, not of a
        // zero-shift pair the candidate never was.
        IReadOnlyList<CurveValue> sum = MedianSumOf(pairs, alignmentMs);
        return new UpperReading(
            crossing, margin, Median(widths), Minimum(losses), Median(losses), powerSum, leftScore, rightScore, sum);
    }

    private static double MarginOf(
        UpperJunctionInputs inputs,
        JunctionClass junction,
        ChannelChain lowerChain,
        ChannelChain upperChain,
        int rate,
        int column,
        double besselCornerScale,
        DeviceGrid grid,
        int alignmentTicks)
    {
        double margin = double.PositiveInfinity;
        foreach ((IReadOnlyList<UpperJunctionPoint> points, _) in new[]
                 {
                     (inputs.Left, "esquerdo"), (inputs.Right, "direito")
                 })
        {
            if (points.Count == 0)
            {
                continue;
            }

            margin = Math.Min(margin,
                MarginOfSide(points, junction, lowerChain, upperChain, rate, column, besselCornerScale, grid, alignmentTicks));
        }

        return double.IsInfinity(margin) ? 0.0 : margin;
    }

    // The coarse step of the upper junction's time-alignment walk, in ms. The walk only has to land in the right lobe of the
    // width — a 0.25 ms step spans a 1.40 ms flight difference in a handful of reads — and the fine pass then lands on the
    // device's own tick.
    private const double AlignmentCoarseStepMs = 0.25;

    // One bin of the decision grid, in device ticks, AT THE CROSSING: the width metric's own resolution. A coarse step finer
    // than this cannot resolve a different width, and the fine pass around it would then be anchored on a plateau rather than
    // on the lobe's peak. The bin is measured at the crossing's own frequency — the grid is logarithmic, so a bin at 20 Hz is
    // a hundred times wider in time than one at 300 Hz, and reading the first bin would make the step useless where it matters.
    private static int BinStepTicks(IReadOnlyList<double> frequencies, int column, DeviceGrid grid)
    {
        if (frequencies.Count < 2 || column < 0 || column >= frequencies.Count || !(frequencies[column] > 0.0))
        {
            return 1;
        }

        // The grid's own ratio, read from the first pair, applied at the crossing: one bin is (ratio − 1)·f Hz there, which
        // is (ratio − 1)/(2π·f) ms of period.
        double ratio = frequencies[1] / frequencies[0];
        double binMs = 1000.0 * (ratio - 1.0) / (Math.Tau * frequencies[column]);
        return Math.Max(1, grid.ToDelayTicks(binMs));
    }

    // The audit's regression hook: the upper junction's own alignment, reachable so a test can pin that the search looks in
    // BOTH directions — a pair whose upper way arrives late needs the LOWER way delayed, and a search that only adds delay to
    // the upper one reports zero and publishes a sum for a chain nobody dials.
    internal static int BestAlignmentTicksForTest(
        IReadOnlyList<(PointSpectrum Lower, PointSpectrum Upper)> pairs, int column, DeviceGrid grid) =>
        BestAlignmentTicks(pairs, column, grid);

    // The same alignment read from the junction class's own crossing column: what `ScoreUpper` applies to the published sum,
    // reachable so a test can compare the curve against the SAME shift the planner scored it at.
    internal static int BestAlignmentTicksForTest(
        IReadOnlyList<(PointSpectrum Lower, PointSpectrum Upper)> pairs, JunctionClass junction, DeviceGrid grid)
    {
        int column = CrossingColumnOf(pairs, junction);
        return column < 0 ? 0 : BestAlignmentTicks(pairs, column, grid);
    }

    internal static int ReachTicks(double reachMs, double stepMs) =>
        reachMs <= 0.0 ? 0 : stepMs > reachMs ? 1 : (int)Math.Floor((reachMs + 1e-9) / stepMs);

    // The relative delay, in device ticks, that best aligns the upper way to the lower one (Req. 15.2, 15.5): the tick
    // within ±MaxDelayTicks that maximizes the worst Largura_30 across the points, then the worst measured sum loss,
    // then prefers the smaller shift. The search is a coarse walk over the whole grid followed by a fine walk around the best
    // coarse tick, so a 0.01 ms device is not walked tick by tick across 20 ms. Zero when no point carries a crossing.
    private static int BestAlignmentTicks(
        IReadOnlyList<(PointSpectrum Lower, PointSpectrum Upper)> pairs, int column, DeviceGrid grid)
    {
        if (pairs.Count == 0 || column < 0)
        {
            return 0;
        }

        IReadOnlyList<double> frequencies = pairs[0].Lower.FrequenciesHz;
        var lower = new Complex[pairs.Count][];
        var upper = new Complex[pairs.Count][];
        for (int i = 0; i < pairs.Count; i++)
        {
            lower[i] = ValuesOf(pairs[i].Lower);
            upper[i] = ValuesOf(pairs[i].Upper);
        }

        double WorstAt(int ticks)
        {
            double shiftMs = grid.DelayMs(ticks);
            double worst = double.PositiveInfinity;
            for (int i = 0; i < lower.Length; i++)
            {
                Complex[] shifted = Shift(upper[i], frequencies, shiftMs);
                worst = Math.Min(worst, JunctionMetrics.Width30Oct(lower[i], shifted, column));
                if (worst == 0.0)
                {
                    break;
                }
            }

            return worst;
        }

        // The walk is SIGNED over the device's whole range: a negative tick delays the LOWER way, which is the alignment a
        // junction whose upper way arrives LATE needs. Both directions are realizable — the sheet gives every front way its own
        // delay in [0, MaxDelayMs], so `WizardSheetEvaluation` factors the common UPPER delay out and the lower way keeps the
        // difference — and refusing the negative side scored a junction nobody dials: an upper way 1 ms late at 300 Hz needs
        // −100 ticks, and a positive-only walk lands a whole cycle away (+233 ticks at 0.01 ms), publishing a sum for a chain
        // the sheet cannot dial. The reach walks stay inside the device's own range, so a signed alignment never reads a tick
        // below −MaxDelayTicks.
        int maxTicks = grid.MaxDelayTicks;

        // The coarse step is clamped to the width metric's own resolution: `Width30Oct` moves in whole bins (one bin is
        // ~0.056 ms at 300 Hz on the 96-point grid), so a finer anchor buys nothing and can land the ±coarse fine pass off
        // the plateau that holds the true optimum. Stepping by one bin makes the fine walk span two bins either side of the
        // anchor, enough to slide onto the exact alignment whenever the grid resolves it.
        int coarse = Math.Max(1, Math.Min(grid.ToDelayTicks(AlignmentCoarseStepMs), BinStepTicks(frequencies, column, grid)));

        // The loss at the crossing, in dB, for the tie-break: the width metric is a whole number of bins, so a plateau of
        // ticks reads the SAME width (a 300 Hz pair 1 ms apart holds the 30° window from −95 to −105 ticks). Inside that
        // plateau the alignment that sums best is the one to dial, and the loss is the only reading that distinguishes them.
        double LossAt(int ticks)
        {
            double shiftMs = grid.DelayMs(ticks);
            double worst = double.PositiveInfinity;
            foreach (var (lowerSpectrum, upperSpectrum) in pairs)
            {
                var shifted = ShiftNullable(upperSpectrum.Values, frequencies, shiftMs);
                double loss = JunctionMetrics.SumLossDb(lowerSpectrum.Values, shifted, frequencies, frequencies[column]);
                if (double.IsFinite(loss))
                {
                    worst = Math.Min(worst, loss);
                }
            }

            return double.IsFinite(worst) ? worst : double.NegativeInfinity;
        }

        int best = 0;
        double bestWidth = double.NegativeInfinity;
        double bestLoss = double.NegativeInfinity;

        // The walk is CENTRED on zero and alternates outward — 0, +coarse, −coarse, +2·coarse, −2·coarse, … — so the
        // alignment that moves the two ways least is visited first and a plateau is settled by the loss, never by the order
        // the walk happens to reach a tick in.
        void Visit(int ticks)
        {
            double width = WorstAt(ticks);
            if (!double.IsFinite(width))
            {
                return;
            }

            if (width > bestWidth + 1e-12)
            {
                bestWidth = width;
                best = ticks;
                bestLoss = LossAt(ticks);
                return;
            }

            if (Math.Abs(width - bestWidth) > 1e-12)
            {
                return;
            }

            // The plateau: the better sum wins, then the smaller displacement, then the negative side.
            double loss = LossAt(ticks);
            if (loss > bestLoss + 1e-12 ||
                ((loss == bestLoss || Math.Abs(loss - bestLoss) <= 1e-12) &&
                 (Math.Abs(ticks) < Math.Abs(best) || (Math.Abs(ticks) == Math.Abs(best) && ticks < best))))
            {
                best = ticks;
                bestLoss = loss;
            }
        }

        for (int step = 0; step * coarse <= maxTicks; step++)
        {
            Visit(step * coarse);
            if (step > 0)
            {
                Visit(-step * coarse);
            }
        }

        // The fine walk around the coarse winner, on the device's own step: the coarse grid only has to land in the right
        // lobe, and the fine walk then finds the tick the sheet will dial.
        int low = Math.Max(-maxTicks, best - coarse);
        int high = Math.Min(maxTicks, best + coarse);
        for (int ticks = low; ticks <= high; ticks++)
        {
            Visit(ticks);
        }

        return best;
    }

    // The Margin of a single side: the smallest worst-case Largura_30 a delay within the reach of the ALIGNMENT reaches
    // (Req. 13.3). The reach is walked around the alignment the pair really needs, never around a zero shift.
    private static double MarginOfSide(
        IReadOnlyList<UpperJunctionPoint> points,
        JunctionClass junction,
        ChannelChain lowerChain,
        ChannelChain upperChain,
        int rate,
        int column,
        double besselCornerScale,
        DeviceGrid grid,
        int alignmentTicks)
    {
        // The reach is the junction's own — 0.10 ms below 1 kHz, 0.02 ms above (Req. 13.3, 13.11) — expressed in the PROFILE's
        // delay ticks. The earlier code hard-coded a 0.01 ms tick, which is the STEG's step but not every device's: on a
        // device with a coarser step the walk would land between the delays it can dial and report a margin for a shift no
        // sheet could apply.
        int reachTicks = ReachTicks(junction.ReachMs, grid.DelayStepMs);
        double margin = double.PositiveInfinity;

        // Every admissible tick within the reach, the alignment first: the reach is small (2 ticks at 0.02 ms on a 0.01 ms
        // grid) and the margin is the WORST of them, so a coarse sample could step over the delay that hurts. The walk stays
        // inside the device's own range — a tick the sheet cannot dial is not a margin it can lose.
        int firstTick = Math.Max(-grid.MaxDelayTicks, alignmentTicks - reachTicks);
        int lastTick = Math.Min(grid.MaxDelayTicks, alignmentTicks + reachTicks);
        for (int ticks = firstTick; ticks <= lastTick; ticks++)
        {
            double delayMs = grid.DelayMs(ticks);
            double worst = double.PositiveInfinity;
            foreach (UpperJunctionPoint point in points)
            {
                PointSpectrum lower = ChainSimulator.Simulate(point.Lower.Spectrum, lowerChain, rate, null, besselCornerScale);
                PointSpectrum upper = ChainSimulator.Simulate(point.Upper.Spectrum, upperChain, rate, null, besselCornerScale);
                Complex[] shifted = Shift(ValuesOf(upper), lower.FrequenciesHz, delayMs);
                worst = Math.Min(worst, JunctionMetrics.Width30Oct(ValuesOf(lower), shifted, column));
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

    // How much of the bass junction's Margin one midbass low-pass costs, in octaves, at the worst case AND the median. NaN
    // when the reference is missing or a re-read is not finite: the protection is then uncertified, never silently zero.
    //
    // The re-read applies the candidate's own LOW-PASS to the SAME filters the solver simulated, and it keeps the phase
    // control the winning candidate actually uses: the rotation is rebuilt from the degrees the solver dialled, and an
    // all-pass from the setting it delivered, so the re-read describes the chain the sheet will run (Req. 15.4).
    // The audit's regression hook: the same measurement the planner publishes, reachable so a test can prove the drop is
    // finite and that the re-read reproduced the delivered chain. Internal, not public: it is the planner's own arithmetic
    // and has no meaning outside it.
    internal static double BassMarginDropForTest(
        SubSolveRequest request, SubCandidate before, FilterSetting midbassLowPass, PlannerPorts ports) =>
        BassMarginDrop(request, before, midbassLowPass, ports, new PlannerOptions()).DropOct;

    // One side with the candidate's low-pass dialled. A side that states no filters of its own inherits the request's shared
    // pair — the same fallback the solver applies — so the re-read never dereferences a null.
    private static JunctionSide WithLowPass(
        JunctionSide side, SubFilters shared, FilterSetting midbassLowPass) =>
        side with
        {
            Filters = (side.Filters ?? new MidbassFilters(shared.MidbassHighPass, shared.MidbassLowPass)) with
            {
                LowPass = midbassLowPass
            }
        };

    private static (double DropOct, bool Preserved) BassMarginDrop(
        SubSolveRequest request, SubCandidate before, FilterSetting midbassLowPass, PlannerPorts ports, PlannerOptions options)
    {
        if (!double.IsFinite(before.MarginOct) || !double.IsFinite(before.MedianWidthOct))
        {
            return (double.NaN, false);
        }

        // The solver's simulation reads only RotationDegrees from the choice and takes the reference from the request, so
        // rebuilding it from the degrees reproduces exactly the chain the candidate was scored on.
        RotationChoice? rotation = before.RotationDegrees is { } degrees
            ? RotationChoice.Of(degrees)
            : null;

        // A delivered candidate that carries an ALL-PASS must be re-read WITH it: rebuilding the choice from the dialled
        // setting reproduces the same filter the solver simulated. Without the port that can carry it, the drop cannot be
        // certified and is reported as NaN rather than measured on a chain that omits the all-pass (Req. 15.4).
        AllPassChoice? allPass = null;
        if (before.AllPass is { } setting)
        {
            if (ports.BassEvaluateAllPass is null)
            {
                return (double.NaN, false);
            }

            var spec = new AllPassSpec(
                setting.Order == 1 ? AllPassType.FirstOrder : AllPassType.SecondOrder,
                setting.FrequencyHz,
                setting.Order == 1 ? 1.0 : setting.Q);
            allPass = new AllPassChoice(
                setting, spec, PhaseControlPolicy.CostMs(spec, request.Profile.Grid.ProcessorSampleRateHz));
        }

        try
        {
            // The low-pass goes into the SHARED pair and into each side's own pair, so the solver's preference for the
            // side's filters cannot drop the very edge this protection exists to evaluate. A side that carries NO filters of
            // its own inherits the shared pair, which is exactly what the solver does — reading it as null there crashed the
            // protection on every car whose sides were declared without their own crossover.
            var withLowPass = request with
            {
                Filters = request.Filters with { MidbassLowPass = midbassLowPass },
                Left = WithLowPass(request.Left, request.Filters, midbassLowPass),
                Right = WithLowPass(request.Right, request.Filters, midbassLowPass)
            };

            // The reference is the delivered candidate's own Margin and median width — the numbers the ranking used. The
            // low-pass delays the midbass, and the sheet's own solve re-times the front for it afterwards, so the re-read
            // does the same: at the delivered shift first, then around the shift that cancels the low-pass's delay at the
            // crossing. The first shift that keeps the bass junction ends the search; otherwise the smallest drop is reported.
            DeviceGrid grid = request.Profile.Grid;
            int maxShift = grid.MaxDelayTicks - Math.Max(0, grid.ToDelayTicks(request.Front.LargestInternalDelayMs));
            double delayMs = LowPassDelayMs(midbassLowPass, before.CrossingHz, request.Profile);
            var tried = new HashSet<int>();
            double best = double.NaN;
            foreach (double? offsetMs in new double?[] { null, 0.0, 0.1, -0.1, 0.2, -0.2 })
            {
                int ticks = offsetMs is { } offset
                    ? Math.Clamp(before.FrontShiftTicks - (int)Math.Round((delayMs + offset) / grid.DelayStepMs), 0, maxShift)
                    : before.FrontShiftTicks;
                if (!tried.Add(ticks))
                {
                    continue;
                }

                JunctionScore after = allPass is { } choice
                    ? ports.BassEvaluateAllPass!(withLowPass, ticks, before.SubInvert, before.SubLevelDb, rotation, choice)
                    : ports.BassEvaluate(withLowPass, ticks, before.SubInvert, before.SubLevelDb, rotation);
                if (!double.IsFinite(after.MarginOct) || !double.IsFinite(after.MedianWidthOct))
                {
                    continue;
                }

                double drop = Math.Max(0.0, Math.Max(
                    before.MarginOct - after.MarginOct, before.MedianWidthOct - after.MedianWidthOct));
                if (options.PreservesBass(after.MarginOct, after.MedianWidthOct, before.MarginOct, before.MedianWidthOct))
                {
                    return (drop, true);
                }

                best = double.IsNaN(best) ? drop : Math.Min(best, drop);
            }

            return (best, false);
        }
        catch (ArgumentException)
        {
            // A shift, an all-pass or a rotation the profile does not offer cannot be simulated: the protection is uncertified.
            return (double.NaN, false);
        }
    }

    // The low-pass's phase delay at one frequency, in ms. The phase is accumulated from near DC so a steep filter whose phase
    // passes 180° before the crossing is not read as an advance.
    private static double LowPassDelayMs(FilterSetting lowPass, double hz, DeviceProfile profile)
    {
        if (!(hz > 0.0) || !double.IsFinite(hz))
        {
            return 0.0;
        }

        Func<double, Complex> response = ChainSimulator.Response(
            new ChannelChain(LowPass: lowPass), profile.Grid.ProcessorSampleRateHz, null,
            ChainSimulator.BesselCornerScaleOf(profile));
        const int Steps = 32;
        double phase = 0.0;
        Complex previous = Complex.One;
        for (int i = 1; i <= Steps; i++)
        {
            Complex current = response(hz * i / Steps);
            phase += (current * Complex.Conjugate(previous)).Phase;
            previous = current;
        }

        return -phase / (2.0 * Math.PI * hz) * 1000.0;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The 130–250 Hz warning (Req. 15.9)
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// True when the midbass, filtered by its HIGH-PASS and — when the plan gives it one — its full LOW-PASS, falls more
    /// than the limit below the target's own shape in some third-octave band across the warning band (Req. 15.9). The
    /// target is levelled against the midbass's passband above the warning band, so a uniformly loud or quiet car is not
    /// "cut too much" and only the shape counts. A low-pass whose family, slope or corner the device would not dial is not
    /// applied: the check then reads the midbass as the plan really leaves it, on its high-pass alone.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static bool MidbassTooCut(
        FilterSetting midbassHighPass,
        FilterSetting? midbassLowPass,
        PlannerInputs inputs,
        DeviceProfile profile,
        PlannerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(midbassHighPass);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(profile);
        options ??= new PlannerOptions();

        FilterSetting? appliedLowPass = null;
        if (midbassLowPass is { } requested)
        {
            GridResult<FilterSetting> check = profile.Grid.CheckFilter(requested);
            if (check.IsAccepted)
            {
                appliedLowPass = check.Value;
            }
        }

        IReadOnlyList<double?>? response = MidbassResponseOn(
            new ChannelChain(HighPass: midbassHighPass, LowPass: appliedLowPass), inputs, profile);
        if (response is null)
        {
            return false;
        }

        // The offset between the response and the target over the passband above the warning band: the comparison is of
        // shape, never of how loud the car happens to be. The window's own level is the reference UNLESS the window sits
        // entirely on a ramp — a midbass low-passed at 250 Hz has nothing flat between 260 Hz and 1 kHz, and levelling on
        // that ramp's median reads the ramp itself as a cut. When no window bin is within 3 dB of the response's own
        // plateau, the plateau is the passband the driver really has, and only a band BELOW it by the limit counts.
        IReadOnlyList<double> grid = inputs.BassLeft.Points.Count > 0
            ? inputs.BassLeft.Points[0].Midbass.Spectrum.FrequenciesHz
            : JunctionReader.GridOf(JunctionClass.Bass);
        // The reference is read on the response WITHOUT the candidate's low-pass: the plateau is the driver's own passband
        // level, and a low-pass that legitimately rolls off the top of the band must not drag that reference down with it —
        // charging its own skirt to the high-pass is how a valid LR24 @ 250 Hz tripped the warning. The COMPARISON below
        // still uses the full response, so a low-pass that really guts the band (320–400 Hz over a 150 Hz high-pass) is
        // still seen (Req. 15.9).
        IReadOnlyList<double?>? withoutLowPass = appliedLowPass is null
            ? response
            : MidbassResponseOn(new ChannelChain(HighPass: midbassHighPass), inputs, profile) ?? response;
        var window = new List<double>();
        var whole = new List<double>();
        for (int i = 0; i < grid.Count && i < withoutLowPass.Count; i++)
        {
            if (withoutLowPass[i] is not { } db || TargetAt(inputs.TargetDb, i, grid.Count, grid, inputs.TargetFrequenciesHz) is not { } target)
            {
                continue;
            }

            double deviation = db - target;
            whole.Add(deviation);
            if (grid[i] >= options.MidbassReferenceLowHz && grid[i] <= options.MidbassReferenceHighHz)
            {
                window.Add(deviation);
            }
        }

        if (window.Count == 0 || whole.Count == 0)
        {
            return false;
        }

        // The plateau: the response's own passband level, read as a high percentile so a single peak does not set it.
        var sortedWhole = whole.ToArray();
        Array.Sort(sortedWhole);
        double plateau = sortedWhole[(int)Math.Min(sortedWhole.Length - 1, Math.Floor(sortedWhole.Length * 0.9))];

        // The reference is the window's OWN level only when the window really sits on the plateau. The test is the window's
        // MEDIAN, not its maximum: a low-pass at 320–400 Hz leaves the window's first bin almost untouched (so the maximum
        // still hugs the plateau) while dragging the median far down its ramp — taking that median would level the whole
        // comparison against the ramp and hide a genuine high-pass cut (Req. 15.9). When the median is more than 3 dB below
        // the plateau, the window is on a ramp and the plateau is the passband the driver really has.
        double windowMedian = Median(window.ToArray());
        double offset = Math.Abs(windowMedian - plateau) <= 3.0 ? windowMedian : plateau;

        // Every third-octave band whose CENTRE lies in the warning band, PLUS a band ending at its top edge: the centres of a
        // 1/3-octave ladder beginning at 130 Hz stop at 231.63 Hz, so 250 Hz itself would never be compared (Req. 15.9).
        //
        // The comparison is made on the driver's response WITHOUT the candidate's low-pass. That is the honest reading of
        // Req. 15.9: the rule asks whether the midbass is cut too much by its HIGH-PASS, and the low-pass's own skirt — an
        // LR24 at 250 Hz is already −3 dB there and −12 dB at 183 Hz — is the crossover doing its job, not a cut. Charging
        // that skirt to the warning made a perfectly valid LR24 @ 250 Hz read as a gutted midbass.
        foreach ((double low, double high) in ThirdOctaveBands(options.MidbassWarnLowHz, options.MidbassWarnHighHz))
        {
            var deviations = new List<double>();
            for (int i = 0; i < grid.Count && i < withoutLowPass.Count; i++)
            {
                if (grid[i] < low || grid[i] > high || withoutLowPass[i] is not { } db ||
                    TargetAt(inputs.TargetDb, i, grid.Count, grid, inputs.TargetFrequenciesHz) is not { } target)
                {
                    continue;
                }

                deviations.Add(db - target - offset);
            }

            if (deviations.Count > 0 && Median(deviations) < -options.MidbassWarnDb)
            {
                return true;
            }
        }

        return false;
    }

    // The third-octave bands the warning is read on: a ladder of centres a third of an octave apart from lowHz, and one
    // closing band centred exactly on highHz. Each band is the 2^(±1/6) window around its centre, so a band is a real
    // third-octave filter and its median sits at its own centre. Two properties are load-bearing (Req. 15.9):
    //   • no band reaches BELOW lowHz — a ladder whose first centre were lowHz itself would evaluate 130/2^(1/6) = 115.82 Hz,
    //     a region the warning is not about;
    //   • the closing band is centred ON highHz — clipped to [231.63, 250.00] its own median sat at 240.64 Hz, where a
    //     24 dB/oct low-pass at 250 Hz measures only −2.4 dB and slipped under the 3 dB limit. Centred at 250 Hz the same
    //     filter reads −3.01 dB, which the rule sees.
    private static IEnumerable<(double Low, double High)> ThirdOctaveBands(double lowHz, double highHz)
    {
        if (!(highHz > lowHz) || !(lowHz > 0.0))
        {
            yield break;
        }

        double ratio = Math.Pow(2.0, 1.0 / 3.0);
        double sixth = Math.Pow(2.0, 1.0 / 6.0);
        double center = lowHz;
        int guard = 0;
        while (center < highHz - 1e-9 && guard++ < 64)
        {
            // The lower edge is CLIPPED at the interval's own bottom, never allowed below it.
            double low = Math.Max(center / sixth, lowHz);
            double high = center * sixth;
            if (high > low)
            {
                yield return (low, high);
            }

            center *= ratio;
        }

        // The closing band, centred on the interval's top edge and evaluated both sides of it.
        double closingLow = highHz / sixth;
        if (closingLow < highHz)
        {
            yield return (closingLow, highHz * sixth);
        }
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
                PointSpectrum filtered = ChainSimulator.Simulate(point.Midbass.Spectrum, chain, rate, null, ChainSimulator.BesselCornerScaleOf(profile));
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

    // The target's level at <paramref name="index"/>, or null when the curve has no value there. A NULL CURVE (no target at
    // all) reads a flat 0 dB — the neutral choice the design states for a project without a Curva_Alvo. A curve of another
    // length than the response grid it is compared against is not indexed by raw position: its bins read null, and the
    // comparison is then unavailable rather than measured against the wrong curve. A null ENTRY of a correctly sized curve
    // stays null — "no target here" — and never becomes 0 dB, which would compare the midbass against a level the curve
    // does not state (Req. 15.9).
    private static double? TargetAt(
        IReadOnlyList<double?>? target, int index, int gridCount = -1, IReadOnlyList<double>? grid = null,
        IReadOnlyList<double>? targetFrequencies = null)
    {
        if (target is null)
        {
            return 0.0;
        }

        if (index < 0 || index >= target.Count || (gridCount >= 0 && gridCount != target.Count))
        {
            return null;
        }

        // A target that states its own grid is read only where that grid IS the response's: two grids of the same length
        // are not the same grid, and indexing one by the other's position compares a level at one frequency against a
        // reading at another. The comparison is then unavailable rather than wrong (Req. 13.8).
        if (targetFrequencies is { Count: > 0 } declared && !JunctionMetrics.TargetGridMatches(declared, grid))
        {
            return null;
        }

        return target[index] is { } value && double.IsFinite(value) ? value : null;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The left/right offsets (Req. 15.6)
    // ---------------------------------------------------------------------------------------------------------------

    // The role as the warning reads it, in Portuguese: "o midbass", "o midrange", "o tweeter".
    private static string OffsetLabel(ChannelRole role) => role switch
    {
        ChannelRole.Midbass => "o midbass",
        ChannelRole.Midrange => "o midrange",
        _ => "o tweeter"
    };

    // The closest feasible signed difference must reproduce the arrival offset within the L/R tolerance.
    private static RoleOffset? OffsetOf(PlannerInputs inputs, ChannelRole role, DeviceProfile profile)
    {
        (double leftMs, double rightMs) = MedianArrivals(inputs.Arrivals ?? [], role);
        if (!double.IsFinite(leftMs) || !double.IsFinite(rightMs))
        {
            return new RoleOffset(role, 0, double.NaN);
        }

        double targetMs = rightMs - leftMs;
        DeviceGrid grid = profile.Grid;
        double boundedMs = Math.Clamp(targetMs, -grid.MaxDelayMs, grid.MaxDelayMs);
        int ticks = grid.ToDelayTicks(boundedMs);
        if (Math.Abs(targetMs - grid.DelayMs(ticks)) > JunctionConstants.LrOffsetToleranceMs + 1e-9)
        {
            return null;
        }

        return new RoleOffset(role, ticks, profile.Grid.DelayMs(ticks));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // THD, restricted to the junction's own channels (Req. 15.10)
    // ---------------------------------------------------------------------------------------------------------------

    private static IReadOnlyList<string> BassChannels(PlannerInputs inputs)
    {
        var ids = new List<string>();
        if (inputs.SubChannelIds is { } sub)
        {
            ids.AddRange(sub);
        }

        if (inputs.MidbassChannelIds is { } midbass)
        {
            ids.AddRange(midbass);
        }

        return ids;
    }

    private static IReadOnlyList<string> JunctionChannels(UpperJunctionInputs inputs)
    {
        var ids = new List<string>();
        if (inputs.LowerChannelIds is { } lower)
        {
            ids.AddRange(lower);
        }

        if (inputs.UpperChannelIds is { } upper)
        {
            ids.AddRange(upper);
        }

        return ids;
    }

    private static bool IsBassDistorted(PlannerInputs inputs, BassCandidate candidate, PlannerOptions options)
    {
        double? value = JunctionThdAt(
            inputs.Thd, BassChannels(inputs), candidate.Planned.CrossingHz, JunctionClass.Bass);
        return value is { } percent && percent > options.ThdWarnPercentOf(JunctionClass.Bass);
    }

    // The LARGEST Fs among the ways a junction's upper side names: the floor protects every driver that shares the
    // high-pass, so the driver that resonates highest sets it — a pair of 50 Hz and 60 Hz drivers needs 2×60 Hz, not
    // 2×50 Hz, or the 60 Hz driver is driven below its own resonance. Null when none of the channels states an Fs.
    private static double? FsOf(PlannerInputs inputs, IReadOnlyList<string>? channelIds)
    {
        if (inputs.FsHzByChannel is not { Count: > 0 } fs || channelIds is not { Count: > 0 })
        {
            return null;
        }

        double? largest = null;
        foreach (string channelId in channelIds)
        {
            if (fs.TryGetValue(channelId, out double value) && value > 0.0 && double.IsFinite(value) &&
                (largest is null || value > largest))
            {
                largest = value;
            }
        }

        return largest;
    }

    // The audit's regression hook: the Fs floor the planner applies to a junction's upper side, reachable so a test can
    // pin that the LARGEST Fs of the ways governs it.
    internal static double? FsFloorOfForTest(PlannerInputs inputs, IReadOnlyList<string>? channelIds) =>
        FsOf(inputs, channelIds);

    // The audit's regression hook: the bass request the planner builds, reachable so a test can pin that the subsonic
    // high-pass the car declares really reaches SubFilters.
    internal static SubSolveRequest BassRequestForTest(
        PlannerInputs inputs, DeviceProfile profile, FilterSetting subLowPass, FilterSetting midbassHighPass) =>
        BassRequest(new Pair(subLowPass, midbassHighPass), inputs, profile, new PlannerOptions());

    // The worst THD, in percent, over the junction's band and ONLY the junction's own channels: a rear channel's 12 %
    // must never demote a clean junction (Req. 15.10). The band is centred on the candidate's own ACOUSTIC crossing. An
    // empty channel list falls back to every channel — the caller must then pass none only when it really means "any".
    private static double? JunctionThdAt(
        IReadOnlyList<ChannelThd>? thd,
        IReadOnlyList<string> channelIds,
        double crossingHz,
        JunctionClass junction)
    {
        if (thd is null || thd.Count == 0 || !double.IsFinite(crossingHz))
        {
            return null;
        }

        bool anyChannel = channelIds.Count > 0;
        double low = Math.Max(junction.CrossingWindow.Lo, crossingHz / Math.Sqrt(2.0));
        double high = Math.Min(junction.CrossingWindow.Hi, crossingHz * Math.Sqrt(2.0));
        double worst = double.NaN;
        foreach (ChannelThd channel in thd)
        {
            // Only a channel that really takes part in the junction is read; a channel id the caller did not name is the
            // rear door or another junction's driver and cannot demote this one.
            if (anyChannel && !channelIds.Contains(channel.ChannelId, StringComparer.Ordinal))
            {
                continue;
            }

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

    // ---------------------------------------------------------------------------------------------------------------
    // Small shared helpers
    // ---------------------------------------------------------------------------------------------------------------

    private static int CrossingColumnOf(
        IReadOnlyList<(PointSpectrum Lower, PointSpectrum Upper)> pairs, JunctionClass junction)
    {
        if (pairs.Count == 0 || pairs[0].Lower.Count == 0)
        {
            return -1;
        }

        return CrossingColumnOf(pairs, (junction.CrossingWindow.Lo, junction.CrossingWindow.Hi));
    }

    // The ONE crossing column every point reads: the RMS difference of the ways' magnitudes across the points, descending
    // through zero inside the window. −1 when the ways do not cross there.
    private static int CrossingColumnOf(
        IReadOnlyList<(PointSpectrum Lower, PointSpectrum Upper)> pairs, (double Lo, double Hi) window)
    {
        if (pairs.Count == 0 || pairs[0].Lower.Count == 0)
        {
            return -1;
        }

        IReadOnlyList<double> frequencies = pairs[0].Lower.FrequenciesHz;
        int count = frequencies.Count;
        var lowerPower = new double[count];
        var upperPower = new double[count];
        var seen = new int[count];
        foreach ((PointSpectrum lower, PointSpectrum upper) in pairs)
        {
            for (int i = 0; i < count && i < lower.Count && i < upper.Count; i++)
            {
                double a = lower.Values[i]?.Magnitude ?? double.NaN;
                double b = upper.Values[i]?.Magnitude ?? double.NaN;
                if (!(a > 0.0) || !(b > 0.0))
                {
                    continue;
                }

                // Summed POWERS, as the solver reads its crossing: the ratio of the summed |a|² and |b|², not the mean of
                // per-point dB ratios, which would weigh a quiet point's ratio like a loud one.
                lowerPower[i] += a * a;
                upperPower[i] += b * b;
                seen[i]++;
            }
        }

        var lowerDb = new double[count];
        var upperDb = new double[count];
        for (int i = 0; i < count; i++)
        {
            // CrossingIndex compares lowerDb against upperDb; carrying the summed-power ratio on the LOWER side and zero on
            // the upper keeps its "difference descends through zero" test reading exactly that ratio.
            lowerDb[i] = seen[i] > 0 && lowerPower[i] > 0.0 && upperPower[i] > 0.0
                ? 10.0 * Math.Log10(lowerPower[i] / upperPower[i])
                : double.NaN;
            upperDb[i] = 0.0;
        }

        int first = FirstAtOrAbove(frequencies, window.Lo);
        int last = LastAtOrBelow(frequencies, window.Hi);
        return JunctionMetrics.CrossingIndex(lowerDb, upperDb, Math.Max(0, first), Math.Min(count - 1, last)) ?? -1;
    }

    // A way's level at an arbitrary frequency, interpolated LINEARLY IN log(f) between the two valid neighbours that bracket
    // it. Reading the nearest bin instead put up to a sixth of an octave of grid error into both sides of the separation rule,
    // which reads at exactly fx/2 and 2·fx — the two frequencies furthest from a bin centre on a 1/6-octave grid. The
    // interpolation is on the dB values, which is how the display grid and the design's own reads treat level against log
    // frequency. Outside the spectrum's range the nearest end is returned unchanged; a null neighbour makes the reading NaN
    // rather than inventing a level.
    // The crossing's frequency interpolated in log(f) between the bin at `column` and the nearest valid bin before it, on the
    // SAME summed-power ratio the column was found with: the ratio of the summed |a|² to the summed |b|² across the points,
    // in dB. Building the interpolation on a different difference (a per-point mean, say) would place the crossing where no
    // crossing is — measured, the per-point form put an ideal LR24 pair's crossing at 2181 Hz instead of 2000 Hz, and the
    // separation rule then read its 24 dB at 1090/4362 Hz rather than 1000/4000 Hz. The bin's own frequency is returned when
    // no earlier valid bin exists or the reading there is exactly zero.
    private static double InterpolatedCrossing(
        IReadOnlyList<(PointSpectrum Lower, PointSpectrum Upper)> pairs, int column)
    {
        PointSpectrum first = pairs[0].Lower;
        IReadOnlyList<double> frequencies = first.FrequenciesHz;
        int count = frequencies.Count;

        // The exact quantity CrossingColumnOf ranks: 10·log10(sum|a|² / sum|b|²), NaN when a bin carries no usable energy.
        double RoundDifference(int index)
        {
            double lowerPower = 0.0;
            double upperPower = 0.0;
            foreach ((PointSpectrum lower, PointSpectrum upper) in pairs)
            {
                if (index < lower.Count && index < upper.Count &&
                    lower.Values[index] is { } a && upper.Values[index] is { } b)
                {
                    double am = a.Magnitude;
                    double bm = b.Magnitude;
                    if (am > 0.0 && bm > 0.0)
                    {
                        lowerPower += am * am;
                        upperPower += bm * bm;
                    }
                }
            }

            return lowerPower > 0.0 && upperPower > 0.0 ? 10.0 * Math.Log10(lowerPower / upperPower) : double.NaN;
        }

        double here = RoundDifference(column);
        if (!double.IsFinite(here))
        {
            return frequencies[Math.Min(column, count - 1)];
        }

        if (here == 0.0)
        {
            return frequencies[column];
        }

        for (int previous = column - 1; previous >= 0; previous--)
        {
            double there = RoundDifference(previous);
            if (!double.IsFinite(there))
            {
                continue;
            }

            if (there - here == 0.0)
            {
                return frequencies[column];
            }

            double logFx = Math.Log(frequencies[previous]) +
                           (there / (there - here)) * (Math.Log(frequencies[column]) - Math.Log(frequencies[previous]));
            return Math.Exp(logFx);
        }

        return frequencies[column];
    }

    private static double MagnitudeAt(PointSpectrum spectrum, double hz)
    {
        if (spectrum.Count == 0)
        {
            return double.NaN;
        }

        double logHz = Math.Log(hz);
        int after = -1;
        for (int i = 0; i < spectrum.Count; i++)
        {
            if (spectrum.FrequenciesHz[i] >= hz)
            {
                after = i;
                break;
            }
        }

        if (after < 0)
        {
            return spectrum[spectrum.Count - 1].MagnitudeDb;
        }

        if (after == 0)
        {
            return spectrum[0].MagnitudeDb;
        }

        int before = after - 1;
        double lowDb = spectrum[before].MagnitudeDb;
        double highDb = spectrum[after].MagnitudeDb;
        if (!double.IsFinite(lowDb) || !double.IsFinite(highDb))
        {
            return double.NaN;
        }

        double logLow = Math.Log(spectrum.FrequenciesHz[before]);
        double logHigh = Math.Log(spectrum.FrequenciesHz[after]);
        if (!(logHigh > logLow))
        {
            return lowDb;
        }

        double position = (logHz - logLow) / (logHigh - logLow);
        return lowDb + (highDb - lowDb) * position;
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

    // The nullable twin of Shift: a bin the capture has nothing at stays null, so the metrics that preserve nulls never see
    // it as a zero.
    private static IReadOnlyList<Complex?> ShiftNullable(IReadOnlyList<Complex?> values, IReadOnlyList<double> frequencies, double delayMs)
    {
        if (delayMs == 0.0)
        {
            return values;
        }

        var shifted = new Complex?[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            shifted[i] = values[i] is { } value
                ? value * Complex.FromPolarCoordinates(1.0, -Math.Tau * frequencies[i] * delayMs / 1000.0)
                : null;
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

    private static CrossoverEdge EdgeOf(FilterSetting filter, double scale) =>
        new(filter.Family, ChainSimulator.ScaledCorner(filter, scale), filter.SlopeDbPerOctave);

    private static double MagnitudeDbOf(CrossoverSpec spec, double frequencyHz, int processorSampleRateHz)
    {
        double magnitude = CrossoverFilter.Response(spec, frequencyHz, processorSampleRateHz).Magnitude;
        return magnitude > 0.0 ? 20.0 * Math.Log10(magnitude) : double.NegativeInfinity;
    }

    private static string KeyOf(Pair pair) => $"{KeyOf(pair.SubLp)}|{KeyOf(pair.MbHp)}";

    private static string KeyOf(FilterSetting filter) =>
        FormattableString.Invariant($"{filter.Family}|{filter.SlopeDbPerOctave}|{filter.FrequencyHz:F3}");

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

    private static int CompareScores(double left, double right)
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

    // The predicted sum of a junction as the plan DELIVERS it, on the decision grid (Req. 15.11): the way's two chains
    // summed at every point and both sides, then the SPATIAL MEDIAN of those magnitudes per bin. One point's sum alone
    // would present a single seat's answer as the junction's — the very defect this replaced. The median is taken on the
    // magnitude, not on the dB, so it is the level half the seats reach and never an average of two different shapes.
    // The audit's regression hook: the published sum's own arithmetic, reachable so a test can prove the sum moves with the
    // alignment instead of depending on a full plan certifying every junction first.
    internal static IReadOnlyList<CurveValue> MedianSumOfForTest(
        IReadOnlyList<(PointSpectrum Lower, PointSpectrum Upper)> pairs, double upperDelayMs) =>
        MedianSumOf(pairs, upperDelayMs);

    private static IReadOnlyList<CurveValue> MedianSumOf(
        IReadOnlyList<(PointSpectrum Lower, PointSpectrum Upper)> pairs, double upperDelayMs)
    {
        if (pairs.Count == 0)
        {
            return Array.AsReadOnly(Array.Empty<CurveValue>());
        }

        IReadOnlyList<double> frequencies = pairs[0].Lower.FrequenciesHz;
        var magnitudes = new double[pairs.Count];
        var points = new CurveValue[frequencies.Count];
        for (int bin = 0; bin < frequencies.Count; bin++)
        {
            int usable = 0;
            for (int p = 0; p < pairs.Count; p++)
            {
                PointSpectrum lower = pairs[p].Lower;
                PointSpectrum upper = pairs[p].Upper;
                if (bin >= lower.Count || bin >= upper.Count ||
                    lower.Values[bin] is not { } a || upper.Values[bin] is not { } b)
                {
                    continue;
                }

                // The upper way is shifted ONCE, by the alignment the candidate was scored at — the same delay the widths
                // and the loss were read with. A sum taken on the unshifted pair would publish a curve for a chain nobody
                // dials, and the sheet's prediction would then disagree with the junction's own numbers.
                Complex delayed = upperDelayMs == 0.0
                    ? b
                    : b * Complex.FromPolarCoordinates(
                        1.0, -Math.Tau * frequencies[bin] * upperDelayMs / 1000.0);
                magnitudes[usable++] = (a + delayed).Magnitude;
            }

            if (usable == 0)
            {
                points[bin] = new CurveValue(frequencies[bin], null);
                continue;
            }

            Array.Sort(magnitudes, 0, usable);
            int middle = usable / 2;
            double median = usable % 2 == 1
                ? magnitudes[middle]
                : 0.5 * (magnitudes[middle - 1] + magnitudes[middle]);
            points[bin] = new CurveValue(frequencies[bin], median > 0.0 ? 20.0 * Math.Log10(median) : null);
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