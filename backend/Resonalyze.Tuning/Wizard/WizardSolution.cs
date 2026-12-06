using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Wizard;

/// <summary>What the wizard's request asks for (Req. 16.9): a brand new tuning, or the reference to one that already
/// exists. A reference must name the configuration version explicitly, independently of the round's raw version.</summary>
public enum PresetIntent
{
    /// <summary>A new tuning: the wizard starts from the round's own raw configuration.</summary>
    NewTuning = 0,

    /// <summary>An existing tuning, named by <see cref="WizardSolveRequest.PresetConfigVersionId"/>.</summary>
    ExistingPreset = 1
}

/// <summary>Whether the wizard solved, refused to start, or found no feasible configuration.</summary>
public enum SolveStatus
{
    /// <summary>A complete solution is available.</summary>
    Solved = 0,

    /// <summary>A required capture is missing or failed its gate; the list says which.</summary>
    Blocked = 1,

    /// <summary>The device's own limits admit no solution (Req. 14.6, 17.3).</summary>
    Infeasible = 2
}

/// <summary>Which listening position a preset was computed for.</summary>
public enum PresetKind
{
    /// <summary>The driver's own points p1–p9 (Req. 3.5).</summary>
    Driver = 0,

    /// <summary>The worst case over the driver's points and the passenger's pa1–pa3 (Req. 3.4).</summary>
    Both = 1
}

/// <summary>One channel as the sheet tells the user to dial it (design C4).</summary>
/// <param name="ChannelId">The channel's id.</param>
/// <param name="ChannelName">Its display name.</param>
/// <param name="DelayMs">The output delay, in ms, on the device's grid.</param>
/// <param name="DelayCm">The same delay as a distance, in cm.</param>
/// <param name="Invert">The polarity is at 180°.</param>
/// <param name="RotationDegrees">The phase rotation, when one is proposed; null for none.</param>
/// <param name="AllPass">The all-pass, when one is proposed; null for none.</param>
/// <param name="HighPass">The high-pass; null for none.</param>
/// <param name="LowPass">The low-pass; null for none.</param>
/// <param name="GainDb">The output gain, in dB.</param>
public sealed record SheetRow(
    string ChannelId,
    string ChannelName,
    double DelayMs,
    double DelayCm,
    bool Invert,
    double? RotationDegrees,
    AllPassSetting? AllPass,
    FilterSetting? HighPass,
    FilterSetting? LowPass,
    double GainDb, DeclaredPeqBank? PeqBank = null);

/// <summary>How much of the driver's own margin the "Ambos" preset costs, per junction (Req. 3.6).</summary>
/// <param name="Junction">The junction's id.</param>
/// <param name="MarginLossOct">The Margin (octaves) the driver loses at his own points.</param>
/// <param name="SumLossDeltaDb">The Perda_de_Soma (dB) he loses.</param>
public sealed record DriverLoss(string Junction, double MarginLossOct, double SumLossDeltaDb);

/// <summary>One junction's metrics as the result shows them (Req. 16.5).</summary>
/// <param name="Junction">The junction's id.</param>
/// <param name="Name">Its name as the user reads it.</param>
/// <param name="Score">Its score at the preset's own points.</param>
/// <param name="CrossingHz">The acoustic crossing, in Hz.</param>
/// <param name="Candidates">How many candidates the planner delivered for it.</param>
public sealed record JunctionReport(string Junction, string Name, JunctionScore Score, double CrossingHz, int Candidates, double? PowerSumDb = null);

/// <summary>One preset: the sheet, the junctions and, for the "Ambos" preset, what the driver loses.</summary>
/// <param name="Kind">The preset's listening position.</param>
/// <param name="Sheet">One row per channel, ordered by channel id.</param>
/// <param name="Junctions">The junctions the preset resolves.</param>
/// <param name="DriverLoss">For the "Ambos" preset, the driver's own loss per junction; null for the driver's preset.</param>
/// <param name="RearFill">The preset's rear fill; null when the car has no rear channel.</param>
/// <param name="Level">The preset's level report (Req. 18), read at the preset's own points; its gains are the sheet's.
/// Null when no gains were levelled.</param>
public sealed record Preset(
    PresetKind Kind,
    IReadOnlyList<SheetRow> Sheet,
    IReadOnlyList<JunctionReport> Junctions,
    IReadOnlyList<DriverLoss>? DriverLoss, RearFillReport? RearFill = null, LevelReport? Level = null);

/// <summary>A capture the wizard needs and does not have, or has and cannot use (Req. 16.2).</summary>
/// <param name="ChannelId">The channel whose capture it is.</param>
/// <param name="PointId">The physical point.</param>
/// <param name="Reason">Why it must be redone, in Portuguese.</param>
public sealed record CaptureIssue(string ChannelId, string PointId, string Reason, string Code);

/// <summary>The wizard's answer (design C4, Req. 16.5).</summary>
/// <param name="SolutionId">A stable id for this solution, derived from the inputs so two identical requests agree (Req.
/// 16.6).</param>
/// <param name="Status">Whether the solution was computed, blocked or infeasible.</param>
/// <param name="Presets">The presets, the driver's first; empty when blocked or infeasible.</param>
/// <param name="SubCandidates">The subwoofer junction's candidates, best first.</param>
/// <param name="Crossovers">Each junction's candidates, best first.</param>
/// <param name="RearFill">The rear fill; null when the car has no rear channel.</param>
/// <param name="Warnings">What the user should know, in Portuguese.</param>
/// <param name="Blocking">The captures to redo; empty unless the status is Blocked.</param>
/// <param name="DecisionLog">The decisions the engine took, in Portuguese, in the order it took them.</param>
/// <param name="SessionIntent">The session intent the request carried, echoed back (Req. 16.9).</param>
/// <param name="PresetConfigVersionId">The configuration version an existing preset refers to; null for a new tuning.</param>
/// <param name="RoundConfigVersionId">The configuration version the round was measured under, the raw v0.</param>
/// <param name="Level">The driver's preset's level report (Req. 18); null unless solved with levelled gains.</param>
public sealed record WizardSolution(
    string SolutionId,
    SolveStatus Status,
    IReadOnlyList<Preset> Presets,
    IReadOnlyList<SubCandidate> SubCandidates,
    IReadOnlyList<JunctionCandidates> Crossovers,
    RearFillReport? RearFill,
    IReadOnlyList<WizardMessage> Warnings,
    IReadOnlyList<CaptureIssue> Blocking,
    string DecisionLog,
    PresetIntent SessionIntent,
    string? PresetConfigVersionId,
    string? RoundConfigVersionId,
    LevelReport? Level = null)
{
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? PredictionGroups { get; init; }
    public string? VariantId { get; init; }
    public string? VariantBaseConfigVersionId { get; init; }
    public string? BaseConfigVersionId => VariantBaseConfigVersionId ??
        (SessionIntent == PresetIntent.ExistingPreset ? PresetConfigVersionId : RoundConfigVersionId);

    /// <summary>The preset of <paramref name="kind"/>, or null when the solution carries none.</summary>
    public Preset? PresetOf(PresetKind kind) =>
        Presets.FirstOrDefault(preset => preset.Kind == kind);
}
