using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Resonalyze.Tuning.Sheets;

namespace Resonalyze.Tuning.Audit;

/// <summary>
/// Renders an <see cref="AuditReport"/> as Markdown and as JSON (Req. 24.2, 24.5): a fixed section order, invariant
/// culture and no date or time in the body, so two audits of the same inputs render identical text.
/// </summary>
/// <remarks>
/// The numbers keep the metric's own display precision — two decimals for the quantities on a fine grid, whole units for
/// hertz and degrees — written with a decimal POINT so the report is the same on any machine's culture. The Portuguese
/// labels and details come from the report itself, which is where the texts live.
/// </remarks>
public static class AuditReportWriter
{
    /// <summary>The JSON format version this writer emits.</summary>
    public const int CurrentFormatVersion = 1;

    /// <summary>The Markdown file name the CLI writes.</summary>
    public const string MarkdownFileName = "auditoria.md";

    /// <summary>The JSON file name the CLI writes.</summary>
    public const string JsonFileName = "auditoria.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,

        // The Portuguese text stays readable in the file: accents are written as themselves, never as \uXXXX escapes.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>The report as Markdown.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is null.</exception>
    public static string ToMarkdown(AuditReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var builder = new StringBuilder();
        builder.Append("# Auditoria — ").Append(report.Subject).Append('\n').Append('\n');

        builder.Append("- Veredito: ").Append(StatusText(report.Status)).Append('\n');
        if (report.ProfileRevision.Length > 0)
        {
            builder.Append("- Revisão do perfil: ").Append(report.ProfileRevision).Append('\n');
        }

        if (report.BaseConfigVersionId is { Length: > 0 } baseId)
        {
            builder.Append("- Versão base: ").Append(baseId).Append('\n');
        }

        if (report.CandidateId is { Length: > 0 } candidateId)
        {
            builder.Append("- Candidato: ").Append(candidateId).Append('\n');
        }

        if (report.Condition is { } condition)
        {
            builder
                .Append("- Condição de medição: rodada ").Append(condition.RoundId)
                .Append(", ponto ").Append(condition.PointId)
                .Append(", grandeza ").Append(condition.Quantity);
            if (condition.ChannelOrGroupId is { Length: > 0 } group)
            {
                builder.Append(", canal ou grupo ").Append(group);
            }

            builder.Append('\n');
        }

        builder.Append('\n');
        foreach (AuditSection section in report.Sections)
        {
            builder
                .Append("## ").Append(section.Title).Append('\n').Append('\n')
                .Append("Status: ").Append(StatusText(section.Status)).Append('\n').Append('\n');
            if (section.Items.Count == 0)
            {
                builder.Append("_Nenhuma leitura._").Append('\n').Append('\n');
                continue;
            }

            builder.Append("| Item | Valor | Detalhe | Ação |").Append('\n');
            builder.Append("| --- | --- | --- | --- |").Append('\n');
            foreach (AuditItem item in section.Items)
            {
                builder
                    .Append("| ").Append(Escape(item.Label))
                    .Append(" | ").Append(Escape(ValueText(item.Metric)))
                    .Append(" | ").Append(Escape(item.Detail))
                    .Append(" | ").Append(Escape(item.Action ?? "—"))
                    .Append(" |").Append('\n');
            }

            builder.Append('\n');
        }

        // Exactly one newline at the end: the file is a text document, not a trailing blank line.
        return builder.ToString().TrimEnd('\n') + "\n";
    }

    /// <summary>The report as JSON, with the same content and the same order as the Markdown.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is null.</exception>
    public static string ToJson(AuditReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var document = new ReportDocument(
            CurrentFormatVersion,
            report.Subject,
            report.Status.ToString(),
            report.ProfileRevision,
            report.BaseConfigVersionId,
            report.CandidateId,
            report.Condition is { } condition
                ? new ConditionDocument(condition.RoundId, condition.PointId, condition.ChannelOrGroupId, condition.Quantity)
                : null,
            Array.AsReadOnly(report.Sections
                .Select(section => new SectionDocument(
                    section.Key,
                    section.Title,
                    section.Status.ToString(),
                    Array.AsReadOnly(section.Items
                        .Select(item => new ItemDocument(
                            item.Key,
                            item.Label,
                            item.Metric.Unit,
                            item.Metric.IsAvailable ? item.Metric.Value : null,
                            item.Metric.Reason,
                            item.Metric.ReasonCode,
                            ValueText(item.Metric),
                            item.Detail,
                            item.Action))
                        .ToArray())))
                .ToArray()));

        return JsonSerializer.Serialize(document, Options) + "\n";
    }

    /// <summary>The status as the user reads it, in Portuguese.</summary>
    public static string StatusText(AuditStatus status) => status switch
    {
        AuditStatus.Passed => "aprovado",
        AuditStatus.Warning => "aviso",
        AuditStatus.Failed => "reprovado",
        _ => "não avaliado"
    };

    // The metric with its unit, in the report's own invariant form: the same precision Display() uses, with a decimal
    // point instead of the Brazilian comma, so the file is byte-identical on any machine.
    private static string ValueText(SheetMetric metric)
    {
        if (!metric.IsAvailable)
        {
            return SheetMetric.UnavailableMarker +
                   (metric.Reason is { Length: > 0 } reason ? " — " + reason : string.Empty);
        }

        double value = metric.Value!.Value;
        string number = metric.Unit switch
        {
            "Hz" => value.ToString("F0", CultureInfo.InvariantCulture),
            "graus" or "°" => value.ToString("F0", CultureInfo.InvariantCulture),
            "pontos" => value.ToString("F0", CultureInfo.InvariantCulture),
            "divergências" => value.ToString("F0", CultureInfo.InvariantCulture),
            _ => value.ToString("F2", CultureInfo.InvariantCulture)
        };
        return metric.Unit is null ? number : number + " " + metric.Unit;
    }

    // A Markdown table cell: the pipe would end the cell, so it is escaped, and a newline would end the row.
    private static string Escape(string text) =>
        text.Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\n', ' ')
            .Replace('\r', ' ');

    private sealed record ReportDocument(
        int FormatVersion,
        string Subject,
        string Status,
        string ProfileRevision,
        string? BaseConfigVersionId,
        string? CandidateId,
        ConditionDocument? Condition,
        IReadOnlyList<SectionDocument> Sections);

    private sealed record ConditionDocument(
        string RoundId, string PointId, string? ChannelOrGroupId, string Quantity);

    private sealed record SectionDocument(
        string Key, string Title, string Status, IReadOnlyList<ItemDocument> Items);

    private sealed record ItemDocument(
        string Key,
        string Label,
        string? Unit,
        double? Value,
        string? Reason,
        string? ReasonCode,
        string Display,
        string Detail,
        string? Action);
}