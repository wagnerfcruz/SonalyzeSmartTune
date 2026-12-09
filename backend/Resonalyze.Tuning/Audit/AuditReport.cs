using Resonalyze.Tuning.Sheets;

namespace Resonalyze.Tuning.Audit;

/// <summary>How one section of the audit came out. The order is the report's own: a section is worse than another when its
/// value is larger, so the report's overall status is the worst section's (Req. 24.2).</summary>
public enum AuditStatus
{
    /// <summary>Every check of the section ran and none fired.</summary>
    Passed = 0,

    /// <summary>The section ran and something should be looked at, but the configuration is usable.</summary>
    Warning = 1,

    /// <summary>The section ran and found a configuration error.</summary>
    Failed = 2,

    /// <summary>The section could not run: a reading is missing. Never a silent pass (Req. 19.13).</summary>
    NotEvaluated = 3
}

/// <summary>One line of an audit section (Req. 21.10): what was checked, the reading with its unit or the reason it is
/// unavailable, the detail in Portuguese and, when there is something to do, the action.</summary>
/// <param name="Key">A stable English key, unique inside the section, e.g. <c>worstLossDb</c>.</param>
/// <param name="Label">What the user reads, in Portuguese.</param>
/// <param name="Metric">The reading with its unit, or the reason it is unavailable.</param>
/// <param name="Detail">The conditions and the values behind the line, in Portuguese; never empty.</param>
/// <param name="Action">What to do about it, in Portuguese; null when there is nothing to do.</param>
public sealed record AuditItem(string Key, string Label, SheetMetric Metric, string Detail, string? Action = null);

/// <summary>One section of the audit (Req. 24.2): its stable key, its title in Portuguese, its status and its lines.</summary>
/// <param name="Key">A stable English key, e.g. <c>summability</c>.</param>
/// <param name="Title">The section as the user reads it, in Portuguese.</param>
/// <param name="Status">How the section came out.</param>
/// <param name="Items">Its lines, in a fixed order.</param>
public sealed record AuditSection(string Key, string Title, AuditStatus Status, IReadOnlyList<AuditItem> Items);

/// <summary>
/// The audit's structured result (Req. 24.2, 21.10), from which both formats are rendered: the subject, the sections in
/// their fixed order, and the context every reading was taken under — the base and candidate ids, the profile revision and
/// the measurement condition. It carries no date or time, so two audits of the same inputs render identical text
/// (Req. 24.5).
/// </summary>
/// <param name="Subject">What was audited, e.g. the project's name and the round.</param>
/// <param name="Sections">The sections, in the design's fixed order.</param>
public sealed record AuditReport(string Subject, IReadOnlyList<AuditSection> Sections)
{
    /// <summary>A stable string naming the profile the readings were computed with, e.g. <c>preset:steg-ss-dsp12</c>.</summary>
    public string ProfileRevision { get; init; } = string.Empty;

    /// <summary>The configuration version the audit derived from.</summary>
    public string? BaseConfigVersionId { get; init; }

    /// <summary>The candidate the sheet came from; null when the configuration is not one.</summary>
    public string? CandidateId { get; init; }

    /// <summary>The round, the point, the channel or group and the quantity the readings were taken under.</summary>
    public SheetCondition? Condition { get; init; }

    /// <summary>
    /// The report's own verdict: the worst status among the sections, by the report's precedence — a failure outranks a
    /// warning, which outranks a section nobody could evaluate, which outranks a clean pass. An unevaluated section never
    /// hides a failure, and a clean-looking report never passes on a missing reading.
    /// </summary>
    public AuditStatus Status
    {
        get
        {
            AuditStatus worst = AuditStatus.Passed;
            for (int i = 0; i < Sections.Count; i++)
            {
                if (Rank(Sections[i].Status) > Rank(worst))
                {
                    worst = Sections[i].Status;
                }
            }

            return worst;
        }
    }

    // The report's precedence: a failure outranks a warning, which outranks a section nobody could evaluate, which
    // outranks a clean pass. The enum's own order is the rendering's, not the verdict's.
    private static int Rank(AuditStatus status) => status switch
    {
        AuditStatus.Failed => 3,
        AuditStatus.Warning => 2,
        AuditStatus.NotEvaluated => 1,
        _ => 0
    };

    /// <summary>The section with <paramref name="key"/>; null when the report has none.</summary>
    public AuditSection? Section(string key) =>
        Sections.FirstOrDefault(section => string.Equals(section.Key, key, StringComparison.Ordinal));
}

/// <summary>The outcome of an audit run: a report, or the reason the inputs could not be audited.</summary>
public enum AuditRunStatus
{
    /// <summary>The report was produced.</summary>
    Completed = 0,

    /// <summary>The inputs are invalid or incomplete; <see cref="AuditRunResult.Message"/> says why, in Portuguese.</summary>
    InvalidInput = 1
}

/// <summary>What <see cref="AuditService.Run"/> answered (Req. 24.4): the report, or the reason the inputs are invalid or
/// incomplete.</summary>
/// <param name="Status">Whether the report was produced.</param>
/// <param name="Report">The report; null unless <paramref name="Status"/> is <see cref="AuditRunStatus.Completed"/>.</param>
/// <param name="Code">A stable English code of a refusal, e.g. <c>AUDIT_NO_ROUND</c>; null when the audit ran.</param>
/// <param name="Message">The reason for a refusal, in Portuguese; null when the audit ran.</param>
public sealed record AuditRunResult(
    AuditRunStatus Status,
    AuditReport? Report,
    string? Code = null,
    string? Message = null)
{
    /// <summary>The report was produced.</summary>
    public bool IsCompleted => Status == AuditRunStatus.Completed && Report is not null;

    /// <summary>The report of a completed run.</summary>
    public static AuditRunResult Completed(AuditReport report) => new(AuditRunStatus.Completed, report);

    /// <summary>A refused run, with the reason in Portuguese.</summary>
    public static AuditRunResult Invalid(string code, string message) =>
        new(AuditRunStatus.InvalidInput, null, code, message);
}