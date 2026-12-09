using System.Globalization;
using System.Text;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Sheets;

/// <summary>
/// Writes and reads a Folha_STEG as CSV (Req. 21.9): the separator is <c>;</c>, the decimal point is invariant, and a
/// field that carries the separator, a quote, a line break or leading/trailing space is written between quotes with its
/// own quotes doubled. An empty text is written as <c>""</c> and an absent value as an empty field, so a name that is the
/// empty string and a name that is absent never read back the same. The table keeps the design's fixed header; the
/// structured result of Req. 21.10 follows it as a block of <c>#</c>-prefixed lines after one empty line, so a reader
/// that only wants the table stops at the blank line and the full sheet still round-trips.
/// </summary>
public static class DspSheetCsv
{
    /// <summary>The fixed header of the table, as the design states it.</summary>
    public const string Header =
        "canal;nome;delay_ms;delay_cm;polaridade;rotacao_graus;allpass;hp_familia;hp_inclinacao;hp_hz;lp_familia;" +
        "lp_inclinacao;lp_hz;ganho_db";

    private const char Separator = ';';
    private const string ContextPrefix = "#";

    /// <summary>The sheet as CSV, ordered by channel id.</summary>
    public static string Write(DspSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        DspSheet ordered = sheet.Ordered();
        var builder = new StringBuilder();
        builder.Append(Header).Append('\n');
        foreach (DspSheetRow row in ordered.Rows)
        {
            builder
                .Append(Field(row.ChannelId)).Append(Separator)
                .Append(Field(row.ChannelName)).Append(Separator)
                .Append(Number(row.DelayMs)).Append(Separator)
                .Append(Number(row.DelayCm)).Append(Separator)
                .Append(row.PolarityDegrees.ToString(CultureInfo.InvariantCulture)).Append(Separator)
                .Append(row.RotationDegrees is { } rotation ? Number(rotation) : string.Empty).Append(Separator)
                .Append(row.AllPass is { } allPass ? AllPassText(allPass) : string.Empty).Append(Separator)
                .Append(row.HighPass is { } highPass ? FilterFields(highPass) : EmptyFilter).Append(Separator)
                .Append(row.LowPass is { } lowPass ? FilterFields(lowPass) : EmptyFilter).Append(Separator)
                .Append(Number(row.GainDb))
                .Append('\n');
        }

        AppendContext(builder, ordered.Context);
        return builder.ToString();
    }

    /// <summary>The sheet read back from <paramref name="csv"/>.</summary>
    /// <exception cref="SheetFormatException">The text lacks the header, a record has the wrong number of fields, a number
    /// does not parse, or the polarity is not 0 or 180. The message is in Portuguese.</exception>
    public static DspSheet Read(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            throw new SheetFormatException(SheetFormatException.CorruptCode, "O texto da folha está vazio.");
        }

        IReadOnlyList<string> records = SplitRecords(csv);
        int index = 0;
        while (index < records.Count && records[index].Length == 0)
        {
            index++;
        }

        if (index >= records.Count || !string.Equals(records[index], Header, StringComparison.Ordinal))
        {
            throw new SheetFormatException(
                SheetFormatException.CorruptCode,
                "O texto da folha não começa com o cabeçalho esperado: " + Header);
        }

        index++;
        var rows = new List<DspSheetRow>();
        while (index < records.Count)
        {
            string record = records[index];
            if (record.Length == 0 || record.StartsWith(ContextPrefix, StringComparison.Ordinal))
            {
                break;
            }

            rows.Add(ParseRow(Split(record), index + 2));
            index++;
        }

        SheetContext context = index < records.Count ? ReadContext(records, index) : EmptyContext();
        return new DspSheet(context, Array.AsReadOnly(rows.ToArray()));
    }

    private static DspSheetRow ParseRow(IReadOnlyList<CsvField> fields, int lineNumber)
    {
        if (fields.Count != 14)
        {
            throw new SheetFormatException(
                SheetFormatException.CorruptCode,
                $"O registro {lineNumber.ToString(CultureInfo.InvariantCulture)} da folha tem " +
                $"{fields.Count.ToString(CultureInfo.InvariantCulture)} campos; esperava 14.");
        }

        string channelId = fields[0].Text ?? string.Empty;
        string channelName = fields[1].Text ?? string.Empty;
        double delayMs = ParseNumber(fields[2], "delay_ms", lineNumber);
        double delayCm = ParseNumber(fields[3], "delay_cm", lineNumber);
        int polarity = fields[4].Text switch
        {
            "0" => 0,
            "180" => 180,
            _ => throw new SheetFormatException(
                SheetFormatException.CorruptCode,
                $"A polaridade de '{channelId}' no registro {lineNumber.ToString(CultureInfo.InvariantCulture)} precisa ser " +
                "0 ou 180 graus.")
        };
        double? rotation = fields[5].Text is { Length: > 0 } rotationText
            ? ParseNumber(rotationText, "rotacao_graus", lineNumber)
            : null;
        AllPassSetting? allPass = fields[6].Text is { Length: > 0 } allPassText
            ? ParseAllPass(allPassText, lineNumber)
            : null;
        FilterSetting? highPass = fields[7].Text is { Length: > 0 } ? ParseFilter(fields, 7, lineNumber) : null;
        FilterSetting? lowPass = fields[10].Text is { Length: > 0 } ? ParseFilter(fields, 10, lineNumber) : null;
        double gainDb = ParseNumber(fields[13], "ganho_db", lineNumber);

        return new DspSheetRow(
            channelId, channelName, delayMs, delayCm, polarity == 180, rotation, allPass, highPass, lowPass, gainDb);
    }

    private static AllPassSetting ParseAllPass(string text, int lineNumber)
    {
        string[] parts = text.Split(':');
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int order) ||
            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double frequencyHz) ||
            !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double q))
        {
            throw new SheetFormatException(
                SheetFormatException.CorruptCode,
                $"O all-pass do registro {lineNumber.ToString(CultureInfo.InvariantCulture)} precisa ser ordem:frequência:Q, " +
                "por exemplo 2:120:0.7.");
        }

        return new AllPassSetting(order, frequencyHz, q);
    }

    private static FilterSetting ParseFilter(IReadOnlyList<CsvField> fields, int offset, int lineNumber)
    {
        string family = fields[offset].Text ?? string.Empty;
        if (!Enum.TryParse(family, ignoreCase: false, out Resonalyze.Dsp.CrossoverFilterFamily parsed) ||
            !Enum.IsDefined(parsed))
        {
            throw new SheetFormatException(
                SheetFormatException.CorruptCode,
                $"A família de filtro '{family}' do registro {lineNumber.ToString(CultureInfo.InvariantCulture)} não é conhecida.");
        }

        if (!int.TryParse(fields[offset + 1].Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int slope))
        {
            throw new SheetFormatException(
                SheetFormatException.CorruptCode,
                $"A inclinação do filtro do registro {lineNumber.ToString(CultureInfo.InvariantCulture)} não é um número inteiro.");
        }

        return new FilterSetting(parsed, slope, ParseNumber(fields[offset + 2], "hp_hz/lp_hz", lineNumber));
    }

    private static double ParseNumber(CsvField field, string name, int lineNumber) =>
        ParseNumber(field.Text ?? string.Empty, name, lineNumber);

    private static double ParseNumber(string text, string name, int lineNumber)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) &&
            double.IsFinite(value))
        {
            return value;
        }

        throw new SheetFormatException(
            SheetFormatException.CorruptCode,
            $"O campo '{name}' do registro {lineNumber.ToString(CultureInfo.InvariantCulture)} não é um número finito.");
    }

    private static void AppendContext(StringBuilder builder, SheetContext context)
    {
        builder.Append('\n');
        Line("intencao", context.Intent.ToString());
        Line("preset", context.PresetConfigVersionId);
        Line("base", context.BaseConfigVersionId);
        Line("candidato", context.CandidateId);
        Line("revisao_perfil", context.ProfileRevision);
        Line("solucao", context.SolutionId);
        Line("rodada", context.Condition.RoundId);
        Line("ponto", context.Condition.PointId);
        Line("canal_ou_grupo", context.Condition.ChannelOrGroupId);
        Line("grandeza", context.Condition.Quantity);
        foreach (SheetMetric metric in context.Metrics)
        {
            builder
                .Append(ContextPrefix).Append("metrica").Append(Separator)
                .Append(Field(metric.Key)).Append(Separator)
                .Append(Field(metric.Label)).Append(Separator)
                .Append(Field(metric.Unit)).Append(Separator)
                .Append(metric.InvariantValue()).Append(Separator)
                .Append(Field(metric.Reason)).Append(Separator)
                .Append(Field(metric.ReasonCode))
                .Append('\n');
        }

        void Line(string key, string? value) =>
            builder.Append(ContextPrefix).Append(key).Append(Separator).Append(Field(value)).Append('\n');
    }

    private static SheetContext ReadContext(IReadOnlyList<string> records, int start)
    {
        var values = new Dictionary<string, CsvField>(StringComparer.Ordinal);
        var metrics = new List<SheetMetric>();
        for (int i = start; i < records.Count; i++)
        {
            string record = records[i];
            if (record.Length == 0 || !record.StartsWith(ContextPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            IReadOnlyList<CsvField> fields = Split(record[ContextPrefix.Length..]);
            if (fields.Count == 0 || fields[0].Text is not { } key)
            {
                continue;
            }

            if (string.Equals(key, "metrica", StringComparison.Ordinal))
            {
                if (fields.Count != 7)
                {
                    throw new SheetFormatException(
                        SheetFormatException.CorruptCode, "Um registro de métrica da folha precisa ter sete campos.");
                }

                string metricKey = fields[1].Text ?? throw Corrupt("metrics[].key");
                string label = fields[2].Text ?? throw Corrupt("metrics[].label");
                string? unit = fields[3].Text;
                double? value = fields[4].Text is { Length: > 0 } valueText
                    ? double.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedValue)
                        ? parsedValue
                        : throw new SheetFormatException(
                            SheetFormatException.CorruptCode, $"O valor da métrica '{metricKey}' não é um número.")
                    : null;
                string? reason = fields[5].Text;
                string? reasonCode = fields[6].Text;
                if (value is null && string.IsNullOrWhiteSpace(reason))
                {
                    throw new SheetFormatException(
                        SheetFormatException.CorruptCode,
                        $"A métrica '{metricKey}' não tem valor nem motivo de indisponibilidade.");
                }

                metrics.Add(new SheetMetric(metricKey, label, unit, value, reason) { ReasonCode = reasonCode });
                continue;
            }

            if (fields.Count >= 2)
            {
                values[key] = fields[1];
            }
        }

        PresetIntent intent = values.TryGetValue("intencao", out CsvField intentField) &&
            Enum.TryParse(intentField.Text, ignoreCase: false, out PresetIntent parsedIntent) &&
            Enum.IsDefined(parsedIntent)
            ? parsedIntent
            : PresetIntent.NewTuning;

        CsvField Get(string key) => values.TryGetValue(key, out CsvField value) ? value : default;

        return new SheetContext(
            intent,
            Get("preset").Text,
            Get("base").Text,
            Get("candidato").Text,
            Get("revisao_perfil").Text ?? string.Empty,
            Get("solucao").Text,
            new SheetCondition(
                Get("rodada").Text ?? string.Empty,
                Get("ponto").Text ?? string.Empty,
                Get("canal_ou_grupo").Text,
                Get("grandeza").Text ?? string.Empty),
            Array.AsReadOnly(metrics.ToArray()));
    }

    private static SheetContext EmptyContext() => new(
        PresetIntent.NewTuning, null, null, null, string.Empty, null,
        new SheetCondition(string.Empty, string.Empty, null, string.Empty), Array.Empty<SheetMetric>());

    private static SheetFormatException Corrupt(string member) =>
        new(SheetFormatException.CorruptCode, $"A folha não tem o campo obrigatório '{member}'.");

    // Round-trip formatting: the value read back is the value written, bit for bit, and the decimal point is invariant.
    private static string Number(double value) =>
        value.ToString("R", CultureInfo.InvariantCulture);

    private static string AllPassText(AllPassSetting allPass) =>
        $"{allPass.Order.ToString(CultureInfo.InvariantCulture)}:{Number(allPass.FrequencyHz)}:{Number(allPass.Q)}";

    private static string FilterFields(FilterSetting filter) =>
        $"{filter.Family}{Separator}{filter.SlopeDbPerOctave.ToString(CultureInfo.InvariantCulture)}{Separator}" +
        Number(filter.FrequencyHz);

    // A filter that is not set occupies its three columns with two empty separators.
    private const string EmptyFilter = ";;";

    // An absent value is an empty unquoted field; the empty string is a quoted one, so the two never read back alike.
    private static string Field(string? text)
    {
        if (text is null)
        {
            return string.Empty;
        }

        bool quoted = text.Length == 0 ||
                      text.IndexOfAny([Separator, '"', '\n', '\r']) >= 0 ||
                      char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]);
        return quoted ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }

    /// <summary>One CSV field: its text, or null when the field was empty and unquoted.</summary>
    private readonly record struct CsvField(string? Text);

    // Splits the text into records: a newline outside quotes ends a record, and a newline inside them is part of the field.
    private static IReadOnlyList<string> SplitRecords(string text)
    {
        var records = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                quoted = !quoted;
                current.Append(c);
                continue;
            }

            if (!quoted && (c == '\n' || c == '\r'))
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                records.Add(current.ToString());
                current.Clear();
                continue;
            }

            current.Append(c);
        }

        records.Add(current.ToString());
        return records;
    }

    // Splits one record on the separator, honouring quotes and doubled quotes inside them.
    private static IReadOnlyList<CsvField> Split(string record)
    {
        var fields = new List<CsvField>();
        var current = new StringBuilder();
        bool quoted = false;
        bool wasQuoted = false;
        for (int i = 0; i < record.Length; i++)
        {
            char c = record[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < record.Length && record[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    current.Append(c);
                }

                continue;
            }

            if (c == '"' && current.Length == 0 && !wasQuoted)
            {
                quoted = true;
                wasQuoted = true;
                continue;
            }

            if (c == Separator)
            {
                fields.Add(new CsvField(wasQuoted || current.Length > 0 ? current.ToString() : null));
                current.Clear();
                wasQuoted = false;
                continue;
            }

            current.Append(c);
        }

        fields.Add(new CsvField(wasQuoted || current.Length > 0 ? current.ToString() : null));
        return fields;
    }
}