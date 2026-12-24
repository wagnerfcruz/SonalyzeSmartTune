using System.Globalization;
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
/// <param name="PeqBank">The channel's EQ bank, which the sheet leaves as it is: it travels to the recorded version and is not
/// written to the files. Null when it is not known.</param>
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
    double GainDb,
    DeclaredPeqBank? PeqBank = null)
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
    /// <summary>A copy ordered by channel id, which is the order both formats write and read.</summary>
    public DspSheet Ordered() => this with
    {
        Rows = Array.AsReadOnly(Rows.OrderBy(row => row.ChannelId, StringComparer.Ordinal).ToArray())
    };
}

/// <summary>
/// One reading of the structured result the sheet, the fine-tune, the verification and the audit share (Req. 21.10): a
/// quantity with its unit and either a finite value or the reason it is unavailable. A metric never carries a made-up
/// number: when the value is null, <see cref="Reason"/> says, in Portuguese, why it could not be read.
/// </summary>
/// <param name="Key">The stable key of the quantity, e.g. <c>marginOct</c>.</param>
/// <param name="Label">The quantity as the user reads it, in Portuguese.</param>
/// <param name="Unit">The unit, or null for a dimensionless quantity.</param>
/// <param name="Value">The reading; null when unavailable.</param>
/// <param name="Reason">Why the reading is unavailable, in Portuguese; null when <paramref name="Value"/> is present.</param>
public sealed record SheetMetric(string Key, string Label, string? Unit, double? Value, string? Reason)
{
    /// <summary>A stable English code naming why the reading is unavailable, e.g. <see cref="LawNotVerifiedCode"/>.
    /// Null when the reading is available or the reason carries no code. The Portuguese <see cref="Reason"/> is what the
    /// user reads; the code is what a screen or a reader branches on, so no view ever parses the Portuguese text to decide
    /// whether a phase law was verified (Req. 21.5).</summary>
    public string? ReasonCode { get; init; }

    /// <summary>The profile's own law for this control is not verified, so no value may be proposed (Req. 1.5).</summary>
    public const string LawNotVerifiedCode = "LAW_NOT_VERIFIED";

    /// <summary>The law is verified, but this solution proposes no value for the control.</summary>
    public const string NotProposedCode = "NOT_PROPOSED";

    /// <summary>True when the metric has a finite reading.</summary>
    public bool IsAvailable => Value is { } value && double.IsFinite(value);

    /// <summary>A metric with a reading.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a finite number.</exception>
    public static SheetMetric Read(string key, string label, string? unit, double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "A available metric needs a finite value.");
        }

        return new SheetMetric(key, label, unit, value, null);
    }

    /// <summary>A metric without a reading, with the reason it is unavailable.</summary>
    /// <exception cref="ArgumentException">The reason is blank.</exception>
    public static SheetMetric Unavailable(string key, string label, string? unit, string reason) =>
        Unavailable(key, label, unit, reason, reasonCode: null);

    /// <summary>A metric without a reading, with the reason it is unavailable and the stable code that says why.</summary>
    /// <exception cref="ArgumentException">The reason is blank.</exception>
    public static SheetMetric Unavailable(string key, string label, string? unit, string reason, string? reasonCode)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("An unavailable metric needs a reason.", nameof(reason));
        }

        return new SheetMetric(key, label, unit, null, reason) { ReasonCode = reasonCode };
    }

    /// <summary>The value with its unit for the user, in Brazilian Portuguese: "0,02 oct", "-3,5 dB", "95 Hz"; the
    /// unavailable marker when there is no reading.</summary>
    public string Display()
    {
        if (!IsAvailable)
        {
            return UnavailableMarker;
        }

        string number = PtBr.Number(Value!.Value, Decimals);
        return Unit is null ? number : $"{number} {Unit}";
    }

    /// <summary>What the sheet shows for a metric that has no reading.</summary>
    public const string UnavailableMarker = "indisponível";

    // Two decimals for the quantities that live on a fine grid (ms, dB, oct), none for whole-hertz readings.
    private int Decimals => Unit switch
    {
        "Hz" => 0,
        "graus" => 0,
        "°" => 0,
        _ => 2
    };

    /// <summary>The invariant text of the value, for the CSV: a decimal point and no unit, or an empty field when the
    /// reading is unavailable. A reader rebuilds the metric from this text and <see cref="Reason"/>.</summary>
    public string InvariantValue() =>
        IsAvailable ? Value!.Value.ToString("R", CultureInfo.InvariantCulture) : string.Empty;
}
