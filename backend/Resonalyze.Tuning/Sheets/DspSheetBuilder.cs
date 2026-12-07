using Resonalyze.Tuning.Projects;
using System.Globalization;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Sheets;

/// <summary>
/// Builds the Folha_STEG from the wizard's structured result (Req. 21.5, 21.10): the sheet of one preset, its intent, the
/// base and candidate ids, the profile revision, the measurement condition and the junction metrics. The phase controls
/// are carried only when the profile's own laws are verified (Req. 21.5): a rotation or all-pass the device cannot realize
/// is never written into the sheet, and its metric says why it is unavailable.
/// </summary>
public static class DspSheetBuilder
{
    /// <summary>The metric keys the sheet carries.</summary>
    public const string CrossingHzKey = "crossingHz";
    public const string MarginOctKey = "marginOct";
    public const string MedianWidthOctKey = "medianWidthOct";
    public const string WorstLossDbKey = "worstLossDb";
    public const string MedianLossDbKey = "medianLossDb";
    public const string PowerSumDbKey = "powerSumDb";
    public const string RotationKey = "rotationDegrees";
    public const string AllPassKey = "allPass";

    /// <summary>
    /// The sheet of <paramref name="kind"/> from <paramref name="solution"/>, or null when the solution has no such
    /// preset. The condition is the preset's own points: p1–p9 for the driver, plus pa1–pa3 for "Ambos".
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="solution"/> or <paramref name="profile"/> is null.</exception>
    public static DspSheet? Build(WizardSolution solution, PresetKind kind, DeviceProfile profile, string roundId)
    {
        ArgumentNullException.ThrowIfNull(solution);
        ArgumentNullException.ThrowIfNull(profile);

        Preset? preset = solution.PresetOf(kind);
        if (preset is null)
        {
            return null;
        }

        string conditionPoint = kind == PresetKind.Both
            ? ListeningPresetEvaluator.DriverPoints[^1] + "–" + ListeningPresetEvaluator.PassengerPoints[^1]
            : ListeningPresetEvaluator.DriverPoints[0] + "–" + ListeningPresetEvaluator.DriverPoints[^1];

        var rows = new List<DspSheetRow>(preset.Sheet.Count);
        foreach (SheetRow row in preset.Sheet)
        {
            rows.Add(new DspSheetRow(
                row.ChannelId,
                row.ChannelName,
                row.DelayMs,
                row.DelayCm,
                row.Invert,
                profile.CanProposeRotation ? row.RotationDegrees : null,
                profile.CanProposeAllPass ? row.AllPass : null,
                row.HighPass,
                row.LowPass,
                row.GainDb));
        }

        var context = new SheetContext(
            solution.SessionIntent,
            solution.PresetConfigVersionId,
            solution.BaseConfigVersionId,
            CandidateId(solution, kind),
            "preset:" + profile.PresetId,
            solution.SolutionId,
            new SheetCondition(roundId, conditionPoint, null, "soma prevista na junção"),
            Metrics(preset, profile));

        return new DspSheet(context, Array.AsReadOnly(rows.OrderBy(row => row.ChannelId, StringComparer.Ordinal).ToArray()));
    }

    /// <summary>A stable id for the candidate a preset was built from: the solution id and the preset's kind, so the same
    /// candidate always has the same id and the driver's and "Ambos" presets never share one.</summary>
    public static string CandidateId(WizardSolution solution, PresetKind kind)
    {
        ArgumentNullException.ThrowIfNull(solution);
        return string.Create(
            CultureInfo.InvariantCulture, $"{solution.SolutionId}/{kind.ToString().ToLowerInvariant()}");
    }

    /// <summary>The metrics of <paramref name="preset"/>: the worst junction's readings with their units, or the reason a
    /// reading is unavailable.</summary>
    public static IReadOnlyList<SheetMetric> Metrics(Preset preset, DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(profile);

        var metrics = new List<SheetMetric>();
        JunctionReport? worst = preset.Junctions
            .Where(junction => double.IsFinite(junction.CrossingHz))
            .OrderBy(junction => junction.Score.MarginOct)
            .ThenBy(junction => junction.Junction, StringComparer.Ordinal)
            .FirstOrDefault();

        if (worst is null)
        {
            metrics.Add(SheetMetric.Unavailable(
                CrossingHzKey, "Cruzamento acústico", "Hz", "Nenhuma junção teve cruzamento certificado."));
            metrics.Add(SheetMetric.Unavailable(
                MarginOctKey, "Margem da Largura_30", "oct", "Nenhuma junção teve margem certificada."));
        }
        else
        {
            metrics.Add(SheetMetric.Read(CrossingHzKey, "Cruzamento acústico", "Hz", worst.CrossingHz));
            metrics.Add(SheetMetric.Read(MarginOctKey, "Margem da Largura_30", "oct", worst.Score.MarginOct));
            metrics.Add(SheetMetric.Read(
                MedianWidthOctKey, "Largura_30 mediana", "oct", worst.Score.MedianWidthOct));
            metrics.Add(SheetMetric.Read(WorstLossDbKey, "Perda de soma pior", "dB", worst.Score.WorstLossDb));
            metrics.Add(SheetMetric.Read(MedianLossDbKey, "Perda de soma mediana", "dB", worst.Score.MedianLossDb));
            metrics.Add(worst.PowerSumDb is { } power && double.IsFinite(power)
                ? SheetMetric.Read(PowerSumDbKey, "Soma de potência", "dB", power)
                : SheetMetric.Unavailable(
                    PowerSumDbKey, "Soma de potência", "dB",
                    "A junção do grave é pontuada pela largura; não há soma de potência a ler."));
        }

        // The phase controls are shown only when the profile's own laws are verified (Req. 21.5); the metric says why the
        // sheet carries none instead of inventing a value.
        metrics.Add(SheetMetric.Unavailable(
            RotationKey, "Rotação de fase", "graus",
            profile.CanProposeRotation
                ? "Nenhuma rotação foi proposta para esta solução."
                : "A lei de rotação deste perfil não está verificada; nenhuma rotação é proposta."));
        metrics.Add(SheetMetric.Unavailable(
            AllPassKey, "All-pass", null,
            profile.CanProposeAllPass
                ? "Nenhum all-pass foi proposto para esta solução."
                : "A lei de all-pass deste perfil não está verificada; nenhum all-pass é proposto."));

        return Array.AsReadOnly(metrics.ToArray());
    }

    /// <summary>The sheet of the driver's preset, the one the user exports by default.</summary>
    public static DspSheet? Driver(WizardSolution solution, DeviceProfile profile, string roundId) =>
        Build(solution, PresetKind.Driver, profile, roundId);
}