using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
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
/// difference at zero.</param>
/// <param name="Thd">Each channel's measured distortion, for the demotion of Req. 15.10; null skips it.</param>
/// <param name="TargetDb">The target curve on the bass decision grid; null reads a flat one. It only feeds the 130–250 Hz
/// warning (Req. 15.9).</param>
/// <param name="FrontLargestInternalDelayMs">The largest delay already dialled on the front block, in ms.</param>
/// <param name="SubChannelIds">The subwoofer's channel ids, so the bass junction's THD lookup reads only its own drivers
/// (Req. 15.10).</param>
/// <param name="MidbassChannelIds">The midbasses' channel ids.</param>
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
    IReadOnlyList<string>? MidbassChannelIds = null);

/// <summary>The planner's knobs, all of them the design's numbers (Req. 15).</summary>
/// <param name="TopN">How many candidates each junction delivers (Req. 15.11).</param>
/// <param name="ShortlistPerBand">How many bass pairs survive the short list per crossing band (Req. 15.2).</param>
/// <param name="ShortlistBandOct">The width of one crossing band of the short list, in octaves (Req. 15.2).</param>
/// <param name="BassFullEvaluations">How many short-listed pairs get the full solver run (Req. 15.2); null reads EVERY
/// survivor of the short list, which is the design's own bound — the short list, not an extra cap on top of it. A positive
/// value caps the run for a caller that wants a cheaper plan, and zero disables it: the plan then reports that it could not
/// certify the bass junction rather than pretending it did.</param>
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
    int? BassFullEvaluations = null,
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
/// <param name="BassMarginDropOct">How much of the bass junction's Margin this candidate costs, in octaves (Req. 15.4);
/// NaN when the bass junction could not be re-read and the protection is therefore uncertified.</param>
/// <param name="LeftMinusRightDelayTicks">The pair's left/right delay difference, delay_L − delay_R, in device ticks; the
/// design's rule is <c>delay_L − delay_R = −(arrival_L − arrival_R) ± 0.10 ms</c> (Req. 15.6).</param>
/// <param name="LeftMinusRightDelayMs">The same, in ms (Req. 15.6).</param>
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
    int LeftMinusRightDelayTicks,
    double LeftMinusRightDelayMs,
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

    /// <summary>The label a candidate carries when a driver's THD passes the limit (Req. 15.10).</summary>
    public const string ThdWarningLabel = "Distorção acima de 10 % na banda da junção.";

    /// <summary>The stable code of the THD demotion (Req. 15.10).</summary>
    public const string ThdWarningCode = "THD_DEMOTED";

    /// <summary>The code of a junction that lost every candidate (Req. 15.11).</summary>
    public const string NoCandidatesCode = "NO_CANDIDATES";

    /// <summary>The code of an upper junction whose bass protection could not be certified (Req. 15.4).</summary>
    public const string BassProtectionUncertifiedCode = "BASS_PROTECTION_UNCERTIFIED";

    /// <summary>How many of the device's corners the lattice fallback scores for an upper junction, evenly spread across the
    /// window: enough to cover the handover, few enough that the fallback stays cheaper than the tuner it replaces.</summary>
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

        var warnings = new List<WizardMessage>();
        var log = new List<string>();
        var junctions = new List<JunctionCandidates>();

        // Every front role the arrivals table carries gets its offset, in the protocol's order — including the tweeter, whose
        // pair belongs to the top junction and would otherwise be lost when that junction delivered nothing (Req. 15.6).
        var offsets = new List<RoleOffset>();
        foreach (ChannelRole role in new[] { ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter })
        {
            if ((inputs.Arrivals ?? []).Any(entry => entry is not null && entry.Role == role))
            {
                offsets.Add(OffsetOf(inputs, role, profile));
            }
        }

        // 1. sub↔midbass, alone and unconstrained: everything above it is judged by what it costs here (Req. 15.2).
        BassResolution bass = ResolveBass(inputs, profile, options, ports, warnings, log);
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
                midbassMid, JunctionClass.MidbassMid, MidbassMidrange, ChannelRole.Midbass, midbassHighPass,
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
        if (inputs.MidTweeter is { } midTweeter)
        {
            UpperResolution upper = ResolveUpper(
                midTweeter, JunctionClass.MidTweeter, MidrangeTweeter, ChannelRole.Midrange, midrangeHighPass,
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
    /// <exception cref="ArgumentNullException">An edge is null.</exception>
    public static bool MeetsSeparation(
        FilterSetting lowerLowPass,
        FilterSetting upperHighPass,
        int processorSampleRateHz,
        double db = 24.0,
        double octaves = SeparationOctaves,
        IReadOnlyList<UpperJunctionPoint>? left = null,
        IReadOnlyList<UpperJunctionPoint>? right = null)
    {
        ArgumentNullException.ThrowIfNull(lowerLowPass);
        ArgumentNullException.ThrowIfNull(upperHighPass);

        // The acoustic crossing, from the ways really measured, then the difference at ±octaves around it.
        if (AcousticSeparation(left, right, lowerLowPass, upperHighPass, processorSampleRateHz, db, octaves) is { } acoustic)
        {
            return acoustic;
        }

        // No plant at all: the rule reads the electrical edges, around their own geometric middle.
        double center = Math.Sqrt(lowerLowPass.FrequencyHz * upperHighPass.FrequencyHz);
        double span = Math.Pow(2.0, octaves);
        var lowPass = new CrossoverSpec(CrossoverKind.LowPass, LowPassEdge: EdgeOf(lowerLowPass));
        var highPass = new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: EdgeOf(upperHighPass));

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
        int processorSampleRateHz,
        double db,
        double octaves)
    {
        bool hasLeft = left is { Count: > 0 };
        bool hasRight = right is { Count: > 0 };
        if (!hasLeft && !hasRight)
        {
            return null;
        }

        var lowerChain = new ChannelChain(LowPass: lowerLowPass);
        var upperChain = new ChannelChain(HighPass: upperHighPass);
        var simulated = new List<(PointSpectrum Lower, PointSpectrum Upper)>();
        foreach (IReadOnlyList<UpperJunctionPoint> points in new[] { left ?? [], right ?? [] })
        {
            foreach (UpperJunctionPoint point in points)
            {
                simulated.Add((
                    ChainSimulator.Simulate(point.Lower.Spectrum, lowerChain, processorSampleRateHz),
                    ChainSimulator.Simulate(point.Upper.Spectrum, upperChain, processorSampleRateHz)));
            }
        }

        int column = CrossingColumnOf(simulated, LowerMidCrossingWindow(lowerLowPass, upperHighPass));
        if (column < 0)
        {
            // The filtered ways do not cross: there is no handover to separate, and the pair is refused.
            return false;
        }

        double crossing = simulated[0].Lower.FrequenciesHz[column];
        double span = Math.Pow(2.0, octaves);
        foreach (double hz in new[] { crossing / span, crossing * span })
        {
            double worst = double.PositiveInfinity;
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
            }

            if (double.IsFinite(worst) && worst < db)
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
        PlannerInputs inputs,
        DeviceProfile profile,
        PlannerOptions options,
        PlannerPorts ports,
        List<WizardMessage> warnings,
        List<string> log)
    {
        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> pairs = CrossoverCandidateSpace.BassPairs(profile);
        log.Add($"Junção do grave: {pairs.Count} par(es) de filtros na grade do perfil.");

        // The pre-cut is on the FILTERS' own shape alone — no plant, no isolation — and only to bound how many pairs pay for
        // the p5 read: the best 40 per 0.25-octave band of the filters' own crossing. The ORDER of this pre-cut matters
        // nothing to what survives; the band list is re-read at p5 below, which is where the ranking really happens.
        var preBanded = new List<Pair>();
        var preKeys = new HashSet<string>(StringComparer.Ordinal);
        var preCut = new List<(Pair Pair, double Crossing, double Deviation)>(pairs.Count);
        foreach ((FilterSetting subLp, FilterSetting mbHp) in pairs)
        {
            if (ShapeScoreFor(subLp, mbHp, profile.Grid.ProcessorSampleRateHz) is { } shape)
            {
                preCut.Add((new Pair(subLp, mbHp), shape.CrossingHz, shape.DeviationDb));
            }
        }

        foreach (IGrouping<long, (Pair Pair, double Crossing, double Deviation)> band in preCut
                     .GroupBy(entry => (long)Math.Floor(Math.Log2(entry.Crossing) / options.ShortlistBandOct)))
        {
            int taken = 0;
            foreach ((Pair pair, _, _) in band
                         .OrderBy(entry => entry.Deviation)
                         .ThenBy(entry => KeyOf(entry.Pair), StringComparer.Ordinal))
            {
                if (taken >= options.ShortlistPerBand)
                {
                    break;
                }

                if (preKeys.Add(KeyOf(pair)))
                {
                    preBanded.Add(pair);
                    taken++;
                }
            }
        }

        // The mandatory seeds are always in, even when the pre-cut put them last (Req. 15.3).
        foreach ((FilterSetting subLp, FilterSetting mbHp) in CrossoverCandidateSpace.BassSeeds(profile))
        {
            var seed = new Pair(subLp, mbHp);
            if (preKeys.Add(KeyOf(seed)))
            {
                preBanded.Add(seed);
            }
        }

        // The short list reads each surviving pair AT p5 with the real plants, band by band (Req. 15.2): the best 40 per
        // 0.25-octave band of the MEASURED crossing. A pair whose filtered ways do not cross at p5 is UNREADABLE there, not
        // a zero that would beat a real −0.1 dB reading, so it is dropped instead of ranked.
        var atP5 = new List<(Pair Pair, double Crossing, double Score)>(preBanded.Count);
        foreach (Pair pair in preBanded)
        {
            if (P5Reading(pair, inputs, profile) is { } reading)
            {
                atP5.Add((pair, reading.CrossingHz, reading.Score));
            }
        }

        // Per band of 0.25 octave, the best ShortlistPerBand pairs by p5 score; the bands are then walked in order of their
        // own best reading, so a strong band contributes before a weaker one.
        var banded = new List<Pair>();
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
                    taken++;
                }
            }
        }

        // The mandatory seeds are always among the short list, even when their reading put them last (Req. 15.3).
        foreach ((FilterSetting subLp, FilterSetting mbHp) in CrossoverCandidateSpace.BassSeeds(profile))
        {
            var seed = new Pair(subLp, mbHp);
            if (bandKeys.Add(KeyOf(seed)))
            {
                banded.Add(seed);
            }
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
                             profile, (leader.SubLp, leader.MbHp), BassBounds()))
                {
                    var candidate = new Pair(subLp, mbHp);
                    if (refinedKeys.Add(KeyOf(candidate)))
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
        int budget = options.BassFullEvaluations ?? shortlisted.Count;
        if (budget > 0)
        {
            foreach (Pair pair in shortlisted)
            {
                if (evaluated >= budget)
                {
                    break;
                }

                evaluated++;
                var request = BassRequest(pair, inputs, profile, options);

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
        }

        log.Add(budget > 0
            ? $"Solver completo sobre {evaluated} par(es); {candidates.Count} candidato(s) sem vazamento."
            : "Orçamento do solver completo zerado: a junção do grave não foi avaliada.");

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

                bestJunctionRequest = BassRequest(candidate.Pair, inputs, profile, options);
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

    private static SubSolveRequest BassRequest(
        Pair pair, PlannerInputs inputs, DeviceProfile profile, PlannerOptions options) =>
        new(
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

    // The cheap pre-cut, on the FILTERS' own shape and nothing else: a closed-form estimate of where the two corners cross
    // and how far their electrical sum falls from flat there. No plant, no isolation, no sweep over the lattice — the cut
    // exists only to bound how many pairs pay for the p5 read below, so a cheap estimate is exactly what it wants.
    private static (double CrossingHz, double DeviationDb)? ShapeScoreFor(
        FilterSetting subLowPass, FilterSetting midbassHighPass, int rate)
    {
        _ = rate;

        // The corners' geometric middle is where two identical slopes meet; two different ones shift it by half the log
        // ratio of their frequencies. That is the estimate, and it is enough to band the pair.
        double crossing = Math.Sqrt(subLowPass.FrequencyHz * midbassHighPass.FrequencyHz);

        // The sum's worst deviation read at the estimate: the same test the full ranking uses, on three points only.
        var lowPass = new CrossoverSpec(CrossoverKind.LowPass, LowPassEdge: EdgeOf(subLowPass));
        var highPass = new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: EdgeOf(midbassHighPass));
        double worst = 0.0;
        foreach (double hz in new[] { crossing / Math.Sqrt(2.0), crossing, crossing * Math.Sqrt(2.0) })
        {
            double magnitude = (CrossoverFilter.Response(lowPass, hz, rate) +
                                CrossoverFilter.Response(highPass, hz, rate)).Magnitude;
            if (magnitude > 0.0 && double.IsFinite(magnitude))
            {
                worst = Math.Max(worst, Math.Abs(20.0 * Math.Log10(magnitude)));
            }
        }

        return (crossing, worst);
    }

    // The short list's reading of one pair AT p5: where the filtered ways really cross and the pair's best summed loss
    // over the alignment league. Null when p5 holds no crossing — an unreadable pair, never a zero that wins.
    private static (double CrossingHz, double Score)? P5Reading(Pair pair, PlannerInputs inputs, DeviceProfile profile)
    {
        int rate = profile.Grid.ProcessorSampleRateHz;
        var lowPassChain = new ChannelChain(LowPass: pair.SubLp);
        var highPassChain = new ChannelChain(HighPass: pair.MbHp);

        var points = new List<(PointSpectrum Sub, PointSpectrum Mid)>(
            ShortlistPoints(inputs.BassLeft, inputs.BassRight).Select(point => (
                ChainSimulator.Simulate(point.Sub.Spectrum, lowPassChain, rate),
                ChainSimulator.Simulate(point.Midbass.Spectrum, highPassChain, rate))));
        if (points.Count == 0)
        {
            return null;
        }

        int column = CrossingColumnOf(points, JunctionClass.Bass);
        if (column < 0)
        {
            return null;
        }

        IReadOnlyList<double> frequencies = points[0].Sub.FrequenciesHz;
        double crossingHz = frequencies[column];

        var lower = new Complex[points.Count][];
        var upper = new Complex[points.Count][];
        for (int i = 0; i < points.Count; i++)
        {
            lower[i] = ValuesOf(points[i].Sub);
            upper[i] = ValuesOf(points[i].Mid);
        }

        // The score is the pair's WORST SUMMED LOSS over the alignment league, not the phase width. A width alone rewards
        // any coincident pair whose phase happens to hold while the real junction — a pair whose corners meet — is what
        // actually sums. The loss is the junction's own criterion (Req. 13.7).
        double best = double.NegativeInfinity;
        int coarseTicks = Math.Max(1, profile.Grid.ToDelayTicks(SubIntegrationSolver.CoarseStepMs));
        for (int ticks = 0; ticks <= profile.Grid.MaxDelayTicks; ticks += coarseTicks)
        {
            double delayMs = profile.Grid.DelayMs(ticks);
            foreach (bool invert in new[] { false, true })
            {
                double worst = double.PositiveInfinity;
                double total = 0.0;
                int counted = 0;
                for (int i = 0; i < points.Count; i++)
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
                    best = Math.Max(best, 0.5 * (worst + total / counted));
                }
            }
        }

        return double.IsNegativeInfinity(best) ? null : (crossingHz, best);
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
        ChannelRole lowerRole,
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

            // One octave either way each ACOUSTIC way must be 24 dB below the other, on both sides (Req. 15.8).
            if (!MeetsSeparation(
                    lowPass, highPass, rate, options.UpperSeparationDb, SeparationOctaves, inputs.Left, inputs.Right))
            {
                continue;
            }

            string key = $"{KeyOf(lowPass)}|{KeyOf(highPass)}";
            if (!keys.Add(key) ||
                ScoreUpper(inputs, junction, lowPass, highPass, carriedLowerEdge, rate) is not { } reading)
            {
                continue;
            }

            // The bass junction is recomputed with this candidate's own midbass low-pass; a candidate that costs it more
            // than 0.1 octave of Margin, in the worst case or in the median, is refused (Req. 15.4). A candidate whose cost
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

                drop = BassMarginDrop(bass.BestRequest!, bass.Best!, lowPass, ports);
                if (!double.IsFinite(drop))
                {
                    uncertified++;
                    continue;
                }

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

        if (junction == JunctionClass.MidbassMid && uncertified > 0)
        {
            warnings.Add(new WizardMessage(
                BassProtectionUncertifiedCode, WizardMessageSeverity.Warning,
                $"A proteção de 0,1 oitava da junção do grave não pôde ser conferida em {uncertified} candidato(s): " +
                "o grave não foi avaliado e a margem ficou indeterminada.", id));
        }

        // ONE order for both the log and the Top-3, on the junction's own channels: the minimax of the design's ruler
        // first — the Margin of the Largura_30 for midbass↔mid, the worst ear group's coherent power sum for mid↔tweeter —
        // then the THD demotion (Req. 15.2, 15.5, 15.10).
        ChannelRole upperRole = lowerRole == ChannelRole.Midbass ? ChannelRole.Midrange : ChannelRole.Tweeter;
        IReadOnlyList<string> junctionChannels = JunctionChannels(inputs);
        List<UpperScored> ordered = OrderUpper(accepted, plannerInputs, junction, junctionChannels, options);

        if (ordered.Count > 0)
        {
            SymmetricChoice leader = ChooseMinimax(ordered.Select(candidate => new SideScores(
                candidate.Key, candidate.LeftScore, candidate.RightScore)));
            log.Add($"Junção {junction.Name}: o candidato minimax é {leader.Key} (pior lado {leader.WorstSideScore:F3}).");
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
            (thd is { } value && value > options.ThdWarnPercent ? distorted : clean).Add(candidate);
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
            int byWorst = CompareScores(rightWorst, leftWorst);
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

                    FilterSetting lower = Canonical(profile, lowPass);
                    FilterSetting upper = Canonical(profile, highPass);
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

        // No tuner view: the device's own lattice is the candidate set, both corners alike — sampled evenly so a wide window
        // stays bounded. Scoring one candidate costs two simulated chains per point, so sweeping every corner of a 198-point
        // lattice would make the fallback the most expensive path in the planner.
        IReadOnlyList<FilterSetting> corners = CrossoverCandidateSpace.Lattice(profile, (lowHz, highHz));
        int stride = Math.Max(1, (int)Math.Ceiling(corners.Count / (double)UpperLatticeSample));
        var lattice = new List<(FilterSetting, FilterSetting)>(UpperLatticeSample);
        for (int i = 0; i < corners.Count; i += stride)
        {
            lattice.Add((corners[i], corners[i]));
        }

        if (lattice.Count == 0 && corners.Count > 0)
        {
            lattice.Add((corners[0], corners[0]));
        }

        log.Add($"Reticulado do perfil: {lattice.Count} par(es) de cantos (de {corners.Count}).");
        return lattice;
    }

    // The value the DEVICE really dials for an edge the tuner proposed: its frequency on the profile's step and its family
    // and slope as the profile states them, never a hand-built copy (Req. 15.1, 15.13).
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
        int rate)
    {
        IPhaseRotationLaw law = HelixLaw.Instance;
        var lowerChain = new ChannelChain(HighPass: carriedLowerEdge, LowPass: lowPass);
        var upperChain = new ChannelChain(HighPass: highPass);

        var pairs = new List<(PointSpectrum Lower, PointSpectrum Upper)>();
        var earGroups = new List<PowerSumGroup>();
        var sideCounts = new int[2];
        int side = 0;
        foreach ((IReadOnlyList<UpperJunctionPoint> points, string name) in new[]
                 {
                     (inputs.Left, "esquerdo"), (inputs.Right, "direito")
                 })
        {
            var sidePairs = new List<(PointSpectrum Lower, PointSpectrum Upper)>(points.Count);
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
                    Array.AsReadOnly(sidePairs.Select(pair => ArrayOf(pair.Lower)).ToArray()),
                    Array.AsReadOnly(sidePairs.Select(pair => ArrayOf(pair.Upper)).ToArray())));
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

        IReadOnlyList<double> frequencies = pairs[0].Lower.FrequenciesHz;
        double crossing = frequencies[column];
        var widths = new List<double>(pairs.Count);
        var losses = new List<double>(pairs.Count);
        var leftWidths = new List<double>(sideCounts[0]);
        var rightWidths = new List<double>(sideCounts[1]);
        int cursor = 0;
        foreach ((PointSpectrum lowerSpectrum, PointSpectrum upperSpectrum) in pairs)
        {
            Complex[] lower = ValuesOf(lowerSpectrum);
            Complex[] upper = ValuesOf(upperSpectrum);
            double width = JunctionMetrics.Width30Oct(lower, upper, column);
            widths.Add(width);
            losses.Add(JunctionMetrics.SumLossDb(lower, upper, frequencies, crossing));
            (cursor < sideCounts[0] ? leftWidths : rightWidths).Add(width);
            cursor++;
        }

        // THE MARGIN of the Largura_30 over the junction's own reach (Req. 13.3), and the worst ear group's coherent power
        // sum at the SAME reach above 1 kHz (Req. 13.11).
        double margin = MarginOf(inputs, junction, lowerChain, upperChain, rate, column);

        double powerSum = double.NaN;
        if (junction.PowerSum && earGroups.Count > 0)
        {
            powerSum = JunctionMetrics.WorstGroupPowerSumDb(earGroups, frequencies, 0.0, crossing);
        }

        // The per-side score is the junction's own measure: the Margin on both seats below 1 kHz, the power sum above it.
        // The power sum is one number for the pair, so a power-sum junction scores both sides with it.
        double leftScore = junction.PowerSum && double.IsFinite(powerSum)
            ? powerSum
            : sideCounts[0] > 0 ? MarginOfSide(inputs.Left, junction, lowerChain, upperChain, rate, column) : margin;
        double rightScore = junction.PowerSum && double.IsFinite(powerSum)
            ? powerSum
            : sideCounts[1] > 0 ? MarginOfSide(inputs.Right, junction, lowerChain, upperChain, rate, column) : margin;

        // The predicted sum from that same full chain, on the decision grid; it is resampled to the Grade_Log by the caller.
        IReadOnlyList<CurveValue> sum = DisplayOf(JunctionReader.Sum(pairs[0].Lower, pairs[0].Upper));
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

            margin = Math.Min(margin, MarginOfSide(points, junction, lowerChain, upperChain, rate, column));
        }

        return double.IsInfinity(margin) ? 0.0 : margin;
    }

    // The Margin of a single side: the smallest worst-case Largura_30 a delay within the reach reaches (Req. 13.3).
    private static double MarginOfSide(
        IReadOnlyList<UpperJunctionPoint> points,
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

            if (double.IsFinite(worst))
            {
                margin = Math.Min(margin, worst);
            }
        }

        return double.IsInfinity(margin) ? 0.0 : margin;
    }

    // How much of the bass junction's Margin one midbass low-pass costs, in octaves, at the worst case AND the median. NaN
    // when the reference is missing or the re-read is not finite: the protection is then uncertified, never silently zero.
    private static double BassMarginDrop(
        SubSolveRequest request, SubCandidate before, FilterSetting midbassLowPass, PlannerPorts ports)
    {
        if (!double.IsFinite(before.MarginOct) || !double.IsFinite(before.MedianWidthOct))
        {
            return double.NaN;
        }

        try
        {
            SubSolveRequest withLowPass = request with
            {
                Filters = request.Filters with { MidbassLowPass = midbassLowPass }
            };
            JunctionScore after = ports.BassEvaluate(
                withLowPass, before.FrontShiftTicks, before.SubInvert, before.SubLevelDb, null);
            if (!double.IsFinite(after.MarginOct) || !double.IsFinite(after.MedianWidthOct))
            {
                return double.NaN;
            }

            double worstDrop = before.MarginOct - after.MarginOct;
            double medianDrop = before.MedianWidthOct - after.MedianWidthOct;
            return Math.Max(0.0, Math.Max(worstDrop, medianDrop));
        }
        catch (ArgumentOutOfRangeException)
        {
            // A shift the grid refuses cannot be re-read: the protection is uncertified.
            return double.NaN;
        }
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
        // shape, never of how loud the car happens to be.
        var reference = new List<double>();
        IReadOnlyList<double> grid = inputs.BassLeft.Points.Count > 0
            ? inputs.BassLeft.Points[0].Midbass.Spectrum.FrequenciesHz
            : JunctionReader.GridOf(JunctionClass.Bass);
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

        // Every third-octave band whose CENTRE lies in the warning band, PLUS a band ending at its top edge: the centres of a
        // 1/3-octave ladder beginning at 130 Hz stop at 231.63 Hz, so 250 Hz itself would never be compared (Req. 15.9).
        foreach ((double low, double high) in ThirdOctaveBands(options.MidbassWarnLowHz, options.MidbassWarnHighHz))
        {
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

    // The third-octave bands covering [lowHz, highHz] completely: a ladder of centre frequencies a third of an octave
    // apart, each band centred on its own, and one final band clipped to the top edge when the ladder would stop short of
    // it. With 130–250 Hz the ladder gives 130.0, 163.8, 206.3 and a closing band up to 250 Hz.
    private static IEnumerable<(double Low, double High)> ThirdOctaveBands(double lowHz, double highHz)
    {
        double ratio = Math.Pow(2.0, 1.0 / 3.0);
        double center = lowHz;
        double lastHigh = lowHz;
        while (center < highHz)
        {
            double low = center / Math.Sqrt(ratio);
            double high = Math.Min(center * Math.Sqrt(ratio), highHz);
            yield return (low, high);
            lastHigh = high;
            center *= ratio;
        }

        // The ladder's last band may stop below the requested top edge; a closing band covers the rest.
        if (lastHigh < highHz - 1e-9)
        {
            yield return (lastHigh, highHz);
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
    // The left/right offsets (Req. 15.6)
    // ---------------------------------------------------------------------------------------------------------------

    private static RoleOffset OffsetOf(PlannerInputs inputs, ChannelRole role, DeviceProfile profile)
    {
        (double leftMs, double rightMs) = MedianArrivals(inputs.Arrivals ?? [], role);
        int ticks = LeftRightDifferenceTicks(leftMs, rightMs, profile.Grid);
        // A role whose arrivals are unavailable keeps ticks at zero but reports NaN in ms, so the caller knows the offset
        // was not certified rather than reading a zero it cannot trust.
        return double.IsFinite(leftMs) && double.IsFinite(rightMs)
            ? new RoleOffset(role, ticks, profile.Grid.DelayMs(ticks))
            : new RoleOffset(role, 0, double.NaN);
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
        return value is { } percent && percent > options.ThdWarnPercent;
    }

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
        var differences = new double[count];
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

                differences[i] += 20.0 * Math.Log10(a / b);
                seen[i]++;
            }
        }

        var lowerDb = new double[count];
        var upperDb = new double[count];
        for (int i = 0; i < count; i++)
        {
            lowerDb[i] = seen[i] > 0 ? differences[i] / seen[i] : double.NaN;
            upperDb[i] = 0.0;
        }

        int first = FirstAtOrAbove(frequencies, window.Lo);
        int last = LastAtOrBelow(frequencies, window.Hi);
        return JunctionMetrics.CrossingIndex(lowerDb, upperDb, Math.Max(0, first), Math.Min(count - 1, last)) ?? -1;
    }

    private static (double Lo, double Hi) LowerMidCrossingWindow(FilterSetting lowerLowPass, FilterSetting upperHighPass)
    {
        double center = Math.Sqrt(lowerLowPass.FrequencyHz * upperHighPass.FrequencyHz);
        // Two octaves around the edges' middle: enough for the measured crossing to sit anywhere near the electrical one.
        return (center / 4.0, Math.Min(center * 4.0, 20_000.0));
    }

    private static double MagnitudeAt(PointSpectrum spectrum, double hz)
    {
        int best = -1;
        double bestDistance = double.PositiveInfinity;
        for (int i = 0; i < spectrum.Count; i++)
        {
            double distance = Math.Abs(Math.Log(spectrum.FrequenciesHz[i] / hz));
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return best < 0 ? double.NaN : spectrum[best].MagnitudeDb;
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