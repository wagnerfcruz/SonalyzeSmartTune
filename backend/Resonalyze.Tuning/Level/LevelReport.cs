using System.Text.Json.Serialization;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Level;

/// <summary>One channel's line in the level report (Req. 18.4–18.6).</summary>
/// <param name="ChannelId">The channel.</param>
/// <param name="Role">What it plays.</param>
/// <param name="Side">Where it plays from.</param>
/// <param name="Band">The band its level was read on; null when nothing of its passband is left.</param>
/// <param name="LevelOverTargetDb">Its level over the target before the gain; null without data.</param>
/// <param name="PeakBiasDb">How far the energy level sits above the median level, in dB: a large value is a level pulled up
/// by peaks; null without data.</param>
/// <param name="DesiredGainDb">The cut that puts it on the anchored target, before the range and the step.</param>
/// <param name="GainDb">The dialable gain.</param>
/// <param name="PostGainOffsetDb">Where it lands relative to its anchored target after the gain; null without data.</param>
/// <param name="Clamped">The cut needed was beyond the profile's range.</param>
/// <param name="Excluded">It was left out of the levelling and kept at 0 dB.</param>
/// <param name="ExclusionCode">Why it was left out (<see cref="LevelCodes.ChannelDead"/>, <see cref="LevelCodes.NoData"/>,
/// <see cref="LevelCodes.NoSignal"/>); null when it was levelled.</param>
/// <param name="PointsUsed">How many mic points had enough data in its band.</param>
public sealed record ChannelGain(
    string ChannelId,
    ChannelRole Role,
    ChannelSide Side,
    LevelBand? Band,
    double? LevelOverTargetDb,
    double? PeakBiasDb,
    double DesiredGainDb,
    double GainDb,
    double? PostGainOffsetDb,
    bool Clamped,
    bool Excluded,
    string? ExclusionCode,
    int PointsUsed);

/// <summary>The residual deviation from the target per ISO third-octave band (Req. 18.9), the input of the Phase 2 EQ.</summary>
/// <param name="BandCentersHz">The 31 bands' nominal centres, 20 Hz to 20 kHz.</param>
/// <param name="DeviationDbByChannel">Per channel, in ordinal id order, one value per band; null where the channel has no
/// data or the band is not its own.</param>
/// <param name="SystemDeviationDb">The summed system (front and subwoofer), one value per band; null without data.</param>
public sealed record ResidualTable(
    IReadOnlyList<double> BandCentersHz,
    IReadOnlyDictionary<string, IReadOnlyList<double?>> DeviationDbByChannel,
    IReadOnlyList<double?> SystemDeviationDb);

/// <summary>The level planner's report (Req. 18, design C5).</summary>
/// <param name="Gains">One line per front and subwoofer channel, in ordinal id order; rear fill is the rear planner's.</param>
/// <param name="SubLevelOverTargetDb">Where the subwoofer lands over the anchored target; null without a live one.</param>
/// <param name="SuggestedSubAdjustDb">The subwoofer adjustment that would put the subwoofer's bands at the front's level in
/// the summed system: each channel alone is on the target, but at the seat the front sums its two sides and the subwoofer
/// is one. It is the adjustment applied plus the median of the system's front bands less the median of its subwoofer
/// bands, limited to ±6 dB and on the profile's gain step. A suggestion only: the plan keeps the adjustment it was given.
/// Null without a live subwoofer, or without system data in its bands or in the front's.</param>
/// <param name="Rechecks">The junctions before and after the gains; empty when no evaluator was given.</param>
/// <param name="Residual">The residual deviation table.</param>
public sealed record LevelReport(
    IReadOnlyList<ChannelGain> Gains,
    double? SubLevelOverTargetDb,
    double? SuggestedSubAdjustDb,
    IReadOnlyList<JunctionRecheck> Rechecks,
    ResidualTable Residual);

/// <summary>Whether the level planner could plan. Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LevelPlanStatus>))]
public enum LevelPlanStatus
{
    /// <summary>The gains were planned.</summary>
    Planned = 0,

    /// <summary>No front or subwoofer channel had data in its level band: nothing was planned.</summary>
    NoData = 1
}

/// <summary>What the level planner delivers.</summary>
/// <param name="Status">Whether it could plan.</param>
/// <param name="Report">The report; null when nothing was planned.</param>
/// <param name="ReferenceLevelDb">R, the level the target is anchored at; null when nothing was planned.</param>
/// <param name="Messages">What the user must know, in Portuguese, in a stable order.</param>
/// <param name="Log">The decisions, in Portuguese, one per line.</param>
public sealed record LevelPlanResult(
    LevelPlanStatus Status,
    LevelReport? Report,
    double? ReferenceLevelDb,
    IReadOnlyList<WizardMessage> Messages,
    string Log);

/// <summary>The stable codes of the level planner's messages (Req. 18); the text the user reads is in Portuguese.</summary>
public static class LevelCodes
{
    public const string SubAdjustClamped = "SUB_ADJUST_CLAMPED";
    public const string SubAdjustSuggested = "LEVEL_SUB_ADJUST_SUGGESTED";
    public const string CutBeyondRange = "LEVEL_CUT_BEYOND_RANGE";
    public const string ChannelDead = "LEVEL_CHANNEL_DEAD";
    public const string NoData = "LEVEL_NO_DATA";
    public const string NoSignal = "LEVEL_NO_SIGNAL";
    public const string BandNarrow = "LEVEL_BAND_NARROW";
    public const string PeakDominated = "LEVEL_PEAK_DOMINATED";
    public const string RearExcluded = "LEVEL_REAR_EXCLUDED";
    public const string Unpaired = "LEVEL_UNPAIRED";
    public const string SystemLayout = "LEVEL_SYSTEM_LAYOUT";
    public const string SystemNoCommonPoint = "LEVEL_SYSTEM_NO_COMMON_POINT";
    public const string RateMismatch = "LEVEL_RATE_MISMATCH";
    public const string InvalidImpulse = "LEVEL_INVALID_IMPULSE";
    public const string ChainUnsimulable = "LEVEL_CHAIN_UNSIMULABLE";

    /// <summary>A PEQ bank nobody declared: the same code the wizard's plant reader refuses a capture with (Req. 11.11).</summary>
    public const string PeqUnknown = "PEQ_UNKNOWN";
    public const string NoChain = "LEVEL_NO_CHAIN";
    public const string RecheckMargin = "LEVEL_RECHECK_MARGIN";
    public const string RecheckDip = "LEVEL_RECHECK_DIP";
    public const string RecheckDipAlreadyBelow = "LEVEL_RECHECK_DIP_ALREADY";
    public const string RecheckUnavailable = "LEVEL_RECHECK_UNAVAILABLE";
}
