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

    /// <summary>
    /// The sheet of the candidate the user applied (Req. 21.3): the preset's sheet rebased onto
    /// <paramref name="candidate"/>, so the values the user dials are the ones the candidate proposes. The front's delays
    /// move by the difference between the candidate's shift and the best one's, and the subwoofer takes the candidate's
    /// polarity and phase controls; the gains stay the level planner's, which are the ones the preset was levelled with.
    /// </summary>
    /// <remarks>
    /// The shift is rebased on the solution's first candidate, which is the one every preset's sheet was built from: the
    /// bass selection builds each preset from its own first applicable candidate, and the solution carries the driver's.
    /// For "Ambos", whose solve reads extra points, a differently ordered candidate set would shift the front by that
    /// difference; the preset's own sheet does not record its reference shift, so this is the honest approximation.
    /// The rebased delay stays inside the grid: the solver keeps each candidate's shift within the ceiling less the
    /// front's own largest delay, and the row is quantized back on the grid, so no value the device refuses is written.
    /// </remarks>
    /// <param name="solution">The solution the candidate came from.</param>
    /// <param name="kind">Which preset's sheet to rebase.</param>
    /// <param name="profile">The device profile.</param>
    /// <param name="roundId">The round the readings came from.</param>
    /// <param name="candidate">The candidate the user chose.</param>
    /// <param name="rank">Its 1-based rank, as the result and the application name it.</param>
    /// <param name="car">The project's channels, so the shift reaches the front and the subwoofer takes the candidate's
    /// polarity and phase; null leaves the rows as the preset built them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="solution"/>, <paramref name="profile"/> or
    /// <paramref name="candidate"/> is null.</exception>
    public static DspSheet? Applied(
        WizardSolution solution,
        PresetKind kind,
        DeviceProfile profile,
        string roundId,
        SubCandidate candidate,
        int rank,
        CarSetup? car)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        DspSheet? sheet = Build(solution, kind, profile, roundId);
        if (sheet is null)
        {
            return null;
        }

        SheetContext context = sheet.Context with { CandidateId = CandidateIdOf(solution, candidate, rank) };
        string? subwooferChannelId = SubwooferChannelOf(car);
        if (subwooferChannelId is null)
        {
            return new DspSheet(context, sheet.Rows);
        }

        int reference = solution.SubCandidates.Count > 0
            ? solution.SubCandidates[0].FrontShiftTicks
            : candidate.FrontShiftTicks;
        int delta = candidate.FrontShiftTicks - reference;

        var rows = new List<DspSheetRow>(sheet.Rows.Count);
        foreach (DspSheetRow row in sheet.Rows)
        {
            if (string.Equals(row.ChannelId, subwooferChannelId, StringComparison.Ordinal))
            {
                rows.Add(row with
                {
                    Invert = candidate.SubInvert,
                    RotationDegrees = profile.CanProposeRotation ? candidate.RotationDegrees : null,
                    AllPass = profile.CanProposeAllPass ? candidate.AllPass : null
                });
                continue;
            }

            // The candidate's shift belongs to the front block: the rear fill keeps the delay the rear planner gave it
            // (Req. 17), and a channel the project does not have stays as the preset built it.
            if (delta == 0 || RoleOf(car, row.ChannelId) is not (ChannelRole.Tweeter or ChannelRole.Midrange
                or ChannelRole.Midbass))
            {
                rows.Add(row);
                continue;
            }

            // The front's own delay plus the candidate's shift, back on the device's grid.
            int ticks = profile.Grid.ToDelayTicks(row.DelayMs) + delta;
            rows.Add(row with { DelayMs = profile.Grid.DelayMs(ticks), DelayCm = profile.Grid.DelayCm(ticks) });
        }

        return new DspSheet(context, Array.AsReadOnly(rows.OrderBy(row => row.ChannelId, StringComparer.Ordinal).ToArray()));
    }

    /// <summary>The stable id of the candidate at <paramref name="rank"/>, as the application route accepts it.</summary>
    public static string CandidateIdOf(WizardSolution solution, SubCandidate candidate, int rank)
    {
        ArgumentNullException.ThrowIfNull(solution);
        ArgumentNullException.ThrowIfNull(candidate);
        return string.Create(
            CultureInfo.InvariantCulture, $"{solution.SolutionId}/sub-{rank}/shift{candidate.FrontShiftTicks}");
    }

    /// <summary>The channel id of the car's subwoofer, or null when the car has none.</summary>
    public static string? SubwooferChannelOf(CarSetup? car)
    {
        if (car is null)
        {
            return null;
        }

        foreach (ChannelSetup channel in car.Channels)
        {
            if (channel.Role == ChannelRole.Subwoofer)
            {
                return channel.ChannelId;
            }
        }

        return null;
    }

    /// <summary>The role of <paramref name="channelId"/> in <paramref name="car"/>, or null when the car has no such
    /// channel.</summary>
    private static ChannelRole? RoleOf(CarSetup? car, string channelId)
    {
        if (car is null)
        {
            return null;
        }

        foreach (ChannelSetup channel in car.Channels)
        {
            if (string.Equals(channel.ChannelId, channelId, StringComparison.Ordinal))
            {
                return channel.Role;
            }
        }

        return null;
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
                : "A lei de rotação deste perfil não está verificada; nenhuma rotação é proposta.",
            profile.CanProposeRotation ? SheetMetric.NotProposedCode : SheetMetric.LawNotVerifiedCode));
        metrics.Add(SheetMetric.Unavailable(
            AllPassKey, "All-pass", null,
            profile.CanProposeAllPass
                ? "Nenhum all-pass foi proposto para esta solução."
                : "A lei de all-pass deste perfil não está verificada; nenhum all-pass é proposto.",
            profile.CanProposeAllPass ? SheetMetric.NotProposedCode : SheetMetric.LawNotVerifiedCode));

        return Array.AsReadOnly(metrics.ToArray());
    }
}