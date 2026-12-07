using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Sheets;

/// <summary>What a reading was taken under (Req. 21.10): the round, the microphone point, the channel or group and the
/// quantity. The sheet, the fine-tune, the A/B and the audit all carry it, so a number is never read without the
/// conditions that produced it.</summary>
/// <param name="RoundId">The measurement round the captures came from.</param>
/// <param name="PointId">The microphone point the reading is at, e.g. <c>p5</c>.</param>
/// <param name="ChannelOrGroupId">The channel or group the reading belongs to; null when it covers the whole system.</param>
/// <param name="Quantity">The quantity read, e.g. <c>soma prevista</c>.</param>
public sealed record SheetCondition(string RoundId, string PointId, string? ChannelOrGroupId, string Quantity);

/// <summary>
/// The structured result behind every formatted view (Req. 21.10): the intent, the current preset's configuration
/// version when the intent references one, the base and candidate ids, the profile revision, the measurement condition
/// and each metric with its unit and either a value or the reason it is unavailable. The sheet, the fine-tune, the
/// verification and the audit read this before formatting; rounding belongs to the presentation.
/// </summary>
/// <param name="Intent">A brand new tuning or a reference to an existing preset (Req. 16.9).</param>
/// <param name="PresetConfigVersionId">The existing preset's version; null for a new tuning.</param>
/// <param name="BaseConfigVersionId">The version the sheet derives from.</param>
/// <param name="CandidateId">The candidate the sheet was built from; null when the sheet is not from one.</param>
/// <param name="ProfileRevision">A stable string naming the profile the sheet was computed with.</param>
/// <param name="SolutionId">The wizard solution the sheet came from; null when it came from elsewhere.</param>
/// <param name="Condition">What the readings were taken under.</param>
/// <param name="Metrics">Each reading, with its unit and its value or the reason it is unavailable.</param>
public sealed record SheetContext(
    PresetIntent Intent,
    string? PresetConfigVersionId,
    string? BaseConfigVersionId,
    string? CandidateId,
    string ProfileRevision,
    string? SolutionId,
    SheetCondition Condition,
    IReadOnlyList<SheetMetric> Metrics)
{
    /// <summary>The metric with <paramref name="key"/>; null when the context carries none.</summary>
    public SheetMetric? Metric(string key) =>
        Metrics.FirstOrDefault(metric => string.Equals(metric.Key, key, StringComparison.Ordinal));
}

/// <summary>One channel's line of the sheet, ready to dial: the delay in ms and as a distance, the polarity, the phase
/// controls only when they were verified, the crossover and the gain (Req. 21.5).</summary>
/// <param name="ChannelId">The channel's id.</param>
/// <param name="ChannelName">Its display name as the user reads it.</param>
/// <param name="DelayMs">The output delay, in ms, on the device's grid.</param>
/// <param name="DelayCm">The same delay as a distance, in cm.</param>
/// <param name="Invert">The polarity is at 180°.</param>
/// <param name="RotationDegrees">The phase rotation, only when the profile's rotation law is verified; null for none.</param>
/// <param name="AllPass">The all-pass, only when the profile's all-pass law is verified; null for none.</param>
/// <param name="HighPass">The high-pass; null for none.</param>
/// <param name="LowPass">The low-pass; null for none.</param>
/// <param name="GainDb">The output gain, in dB.</param>
public sealed record DspSheetRow(
    string ChannelId,
    string ChannelName,
    double DelayMs,
    double DelayCm,
    bool Invert,
    double? RotationDegrees,
    AllPassSetting? AllPass,
    FilterSetting? HighPass,
    FilterSetting? LowPass,
    double GainDb)
{
    /// <summary>The polarity as the sheet writes it: 0 or 180.</summary>
    public int PolarityDegrees => Invert ? 180 : 0;
}

/// <summary>
/// The Folha_STEG (Req. 21.5): one line per channel, ordered by channel id, with the structured result behind it. The
/// same sheet is written as JSON and as CSV and read back to the same sheet (Req. 21.8, 21.9); formatting for the user
/// belongs to the presentation, so the numbers here keep their full precision.
/// </summary>
/// <param name="Context">The intent, the ids, the profile revision, the condition and the metrics.</param>
/// <param name="Rows">One line per channel, ordered by channel id.</param>
public sealed record DspSheet(SheetContext Context, IReadOnlyList<DspSheetRow> Rows)
{
    /// <summary>The line for <paramref name="channelId"/>; null when the sheet has none.</summary>
    public DspSheetRow? Row(string? channelId) =>
        string.IsNullOrWhiteSpace(channelId)
            ? null
            : Rows.FirstOrDefault(row => string.Equals(row.ChannelId, channelId, StringComparison.Ordinal));

    /// <summary>A copy ordered by channel id, which is the order both formats write and read.</summary>
    public DspSheet Ordered() => this with
    {
        Rows = Array.AsReadOnly(Rows.OrderBy(row => row.ChannelId, StringComparer.Ordinal).ToArray())
    };
}