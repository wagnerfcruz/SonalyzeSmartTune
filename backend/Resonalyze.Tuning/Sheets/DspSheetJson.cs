using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Profiles;
using System.Text.Json;
using System.Text.Json.Serialization;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Sheets;

/// <summary>The reason a sheet could not be read, with a stable English code for tests and the CLI.</summary>
/// <param name="Code">The stable code, e.g. <c>SHEET_CORRUPT</c>.</param>
/// <param name="Message">The reason in Portuguese.</param>
public sealed class SheetFormatException(string code, string message) : Exception(message)
{
    /// <summary>The JSON does not parse or lacks a required member.</summary>
    public const string CorruptCode = "SHEET_CORRUPT";

    /// <summary>The sheet was written by a format version this reader does not know.</summary>
    public const string FormatUnknownCode = "SHEET_FORMAT_UNKNOWN";

    /// <summary>The stable English code.</summary>
    public string Code { get; } = code;
}

/// <summary>
/// Writes and reads a Folha_STEG as JSON (Req. 21.8): the same sheet written and read back is the same sheet, down to
/// the unavailable reasons and the identifiers. Numbers keep their full precision; rounding is the presentation's job.
/// </summary>
public static class DspSheetJson
{
    /// <summary>The JSON format version this writer emits and this reader accepts.</summary>
    public const int CurrentFormatVersion = 1;

    private static readonly JsonSerializerOptions Options = CreateOptions();

    /// <summary>The sheet as JSON, ordered by channel id.</summary>
    public static string Write(DspSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        DspSheet ordered = sheet.Ordered();
        var document = new SheetDocument(
            CurrentFormatVersion,
            ordered.Context.Intent.ToString(),
            ordered.Context.PresetConfigVersionId,
            ordered.Context.BaseConfigVersionId,
            ordered.Context.CandidateId,
            ordered.Context.ProfileRevision,
            ordered.Context.SolutionId,
            new ConditionDocument(
                ordered.Context.Condition.RoundId,
                ordered.Context.Condition.PointId,
                ordered.Context.Condition.ChannelOrGroupId,
                ordered.Context.Condition.Quantity),
            Array.AsReadOnly(ordered.Context.Metrics
                .Select(metric => new MetricDocument(
                    metric.Key, metric.Label, metric.Unit, metric.Value, metric.Reason, metric.ReasonCode))
                .ToArray()),
            Array.AsReadOnly(ordered.Rows
                .Select(row => new RowDocument(
                    row.ChannelId,
                    row.ChannelName,
                    row.DelayMs,
                    row.DelayCm,
                    row.PolarityDegrees,
                    row.RotationDegrees,
                    row.AllPass is { } allPass
                        ? new AllPassDocument(allPass.Order, allPass.FrequencyHz, allPass.Q)
                        : null,
                    row.HighPass is { } highPass
                        ? new FilterDocument(highPass.Family.ToString(), highPass.SlopeDbPerOctave, highPass.FrequencyHz)
                        : null,
                    row.LowPass is { } lowPass
                        ? new FilterDocument(lowPass.Family.ToString(), lowPass.SlopeDbPerOctave, lowPass.FrequencyHz)
                        : null,
                    row.GainDb))
                .ToArray()));

        return JsonSerializer.Serialize(document, Options);
    }

    /// <summary>The sheet read back from <paramref name="json"/>.</summary>
    /// <exception cref="SheetFormatException">The text does not parse, is of another format version, or lacks a member.
    /// The message is in Portuguese.</exception>
    public static DspSheet Read(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new SheetFormatException(SheetFormatException.CorruptCode, "O texto da folha está vazio.");
        }

        SheetDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<SheetDocument>(json, Options);
        }
        catch (JsonException exception)
        {
            throw new SheetFormatException(
                SheetFormatException.CorruptCode, $"O texto da folha não é um JSON válido: {exception.Message}");
        }

        if (document is null)
        {
            throw new SheetFormatException(SheetFormatException.CorruptCode, "O texto da folha não contém uma folha.");
        }

        if (document.FormatVersion != CurrentFormatVersion)
        {
            throw new SheetFormatException(
                SheetFormatException.FormatUnknownCode,
                $"A folha foi gravada na versão {document.FormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)} " +
                $"e este leitor entende a versão {CurrentFormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)}.");
        }

        if (!Enum.TryParse(document.Intent, ignoreCase: false, out PresetIntent intent) || !Enum.IsDefined(intent))
        {
            throw new SheetFormatException(
                SheetFormatException.CorruptCode, $"A intenção '{document.Intent}' não é conhecida.");
        }

        ConditionDocument condition = document.Condition ?? throw Missing("condition");
        IReadOnlyList<MetricDocument> metrics = document.Metrics ?? throw Missing("metrics");
        IReadOnlyList<RowDocument> rows = document.Rows ?? throw Missing("rows");

        var context = new SheetContext(
            intent,
            document.PresetConfigVersionId,
            document.BaseConfigVersionId,
            document.CandidateId,
            document.ProfileRevision ?? throw Missing("profileRevision"),
            document.SolutionId,
            new SheetCondition(
                condition.RoundId ?? throw Missing("condition.roundId"),
                condition.PointId ?? throw Missing("condition.pointId"),
                condition.ChannelOrGroupId,
                condition.Quantity ?? throw Missing("condition.quantity")),
            Array.AsReadOnly(metrics.Select(ToMetric).ToArray()));

        var sheetRows = new List<DspSheetRow>(rows.Count);
        foreach (RowDocument row in rows)
        {
            if (row is null) throw Missing("rows[]");
            sheetRows.Add(new DspSheetRow(
                row.ChannelId ?? throw Missing("rows[].channelId"),
                row.ChannelName ?? throw Missing("rows[].channelName"),
                row.DelayMs,
                row.DelayCm,
                row.PolarityDegrees switch
                {
                    0 => false,
                    180 => true,
                    _ => throw new SheetFormatException(
                        SheetFormatException.CorruptCode,
                        $"A polaridade de '{row.ChannelId}' precisa ser 0 ou 180 graus.")
                },
                row.RotationDegrees,
                row.AllPass is { } allPass ? new AllPassSetting(allPass.Order, allPass.FrequencyHz, allPass.Q) : null,
                row.HighPass is { } highPass ? ToFilter(highPass) : null,
                row.LowPass is { } lowPass ? ToFilter(lowPass) : null,
                row.GainDb));
        }

        return new DspSheet(context, Array.AsReadOnly(sheetRows.ToArray()));
    }

    private static FilterSetting ToFilter(FilterDocument filter)
    {
        if (!Enum.TryParse(filter.Family, ignoreCase: false, out Resonalyze.Dsp.CrossoverFilterFamily family) ||
            !Enum.IsDefined(family))
        {
            throw new SheetFormatException(
                SheetFormatException.CorruptCode, $"A família de filtro '{filter.Family}' não é conhecida.");
        }

        return new FilterSetting(family, filter.SlopeDbPerOctave, filter.FrequencyHz);
    }

    private static SheetMetric ToMetric(MetricDocument metric)
    {
        if (metric is null) throw Missing("metrics[]");
        string key = metric.Key ?? throw Missing("metrics[].key");
        string label = metric.Label ?? throw Missing("metrics[].label");

        if (metric.Value is { } value)
        {
            return new SheetMetric(key, label, metric.Unit, value, metric.Reason) { ReasonCode = metric.ReasonCode };
        }

        if (string.IsNullOrWhiteSpace(metric.Reason))
        {
            throw new SheetFormatException(
                SheetFormatException.CorruptCode,
                $"A métrica '{key}' não tem valor nem motivo de indisponibilidade.");
        }

        return SheetMetric.Unavailable(key, label, metric.Unit, metric.Reason, metric.ReasonCode);
    }

    private static SheetFormatException Missing(string member) =>
        new(SheetFormatException.CorruptCode, $"A folha não tem o campo obrigatório '{member}'.");

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };
        return options;
    }

    private sealed record SheetDocument(
        int FormatVersion,
        string? Intent,
        string? PresetConfigVersionId,
        string? BaseConfigVersionId,
        string? CandidateId,
        string? ProfileRevision,
        string? SolutionId,
        ConditionDocument? Condition,
        IReadOnlyList<MetricDocument>? Metrics,
        IReadOnlyList<RowDocument>? Rows);

    private sealed record ConditionDocument(
        string? RoundId, string? PointId, string? ChannelOrGroupId, string? Quantity);

    private sealed record MetricDocument(
        string? Key, string? Label, string? Unit, double? Value, string? Reason, string? ReasonCode);

    private sealed record RowDocument(
        string? ChannelId,
        string? ChannelName,
        double DelayMs,
        double DelayCm,
        int PolarityDegrees,
        double? RotationDegrees,
        AllPassDocument? AllPass,
        FilterDocument? HighPass,
        FilterDocument? LowPass,
        double GainDb);

    private sealed record AllPassDocument(int Order, double FrequencyHz, double Q);

    private sealed record FilterDocument(string? Family, int SlopeDbPerOctave, double FrequencyHz);
}