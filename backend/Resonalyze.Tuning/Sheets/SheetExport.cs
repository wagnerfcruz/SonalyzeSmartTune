using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Sheets;

/// <summary>
/// The result of exporting a Folha_STEG (Req. 21.7): both files as text and the configuration the sheet becomes. The
/// caller records <see cref="ConfigDraft"/> through the version log, which numbers it v{n+1} and keeps every earlier
/// version unchanged; the draft's own id and sequence are therefore placeholders.
/// </summary>
/// <param name="Json">The sheet as JSON.</param>
/// <param name="Csv">The same sheet as CSV.</param>
/// <param name="Sheet">The sheet the files were written from.</param>
/// <param name="ConfigDraft">The sheet as a configuration version draft.</param>
/// <param name="FileNameStem">The suggested file name without extension, e.g. <c>folha-steg-motorista</c>.</param>
public sealed record SheetExport(
    string Json,
    string Csv,
    DspSheet Sheet,
    ConfigVersion ConfigDraft,
    string FileNameStem)
{
    /// <summary>The JSON file name.</summary>
    public string JsonFileName => FileNameStem + ".json";

    /// <summary>The CSV file name.</summary>
    public string CsvFileName => FileNameStem + ".csv";
}

/// <summary>
/// Turns a Folha_STEG into the two files the user downloads and into the configuration version the project records
/// (Req. 21.7). The version's channels carry exactly what the sheet tells the user to dial, with the filters marked
/// declared, so a round measured under it can be read back against the sheet.
/// </summary>
public static class SheetExporter
{
    /// <summary>Exports <paramref name="sheet"/> as JSON and CSV and builds the configuration draft.</summary>
    /// <param name="sheet">The sheet to export.</param>
    /// <param name="presetKind">Which preset the sheet is, for the file name and the note.</param>
    /// <param name="nowUtc">When the version is recorded; the caller passes the session's clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="sheet"/> is null.</exception>
    public static SheetExport Export(DspSheet sheet, Wizard.PresetKind presetKind, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        string stem = "folha-steg-" + (presetKind == Wizard.PresetKind.Both ? "ambos" : "motorista");
        string note = presetKind == Wizard.PresetKind.Both
            ? "Folha do STEG exportada do preset Ambos."
            : "Folha do STEG exportada do preset Motorista.";

        var channels = new ChannelConfig[sheet.Rows.Count];
        for (int i = 0; i < sheet.Rows.Count; i++)
        {
            DspSheetRow row = sheet.Rows[i];
            channels[i] = new ChannelConfig(
                row.ChannelId,
                row.DelayMs,
                row.Invert,
                row.GainDb,
                row.HighPass,
                row.LowPass,
                row.RotationDegrees,
                row.AllPass,
                FiltersDeclared: true,
                PeqBank: row.PeqBank);
        }

        var draft = new ConfigVersion(
            Id: "v0",
            Sequence: 0,
            Kind: ConfigKind.Solution,
            CreatedUtc: nowUtc,
            Note: note,
            SourceSolutionId: sheet.Context.SolutionId,
            Channels: Array.AsReadOnly(channels));

        return new SheetExport(
            DspSheetJson.Write(sheet),
            DspSheetCsv.Write(sheet),
            sheet,
            draft,
            stem);
    }
}