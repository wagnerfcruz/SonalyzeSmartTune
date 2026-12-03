using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Wizard;

/// <summary>What one preset's constructor is asked to produce: the front and the sub at a chosen point set.</summary>
/// <param name="Kind">The preset's listening position.</param>
/// <param name="Points">The microphone points the worst case is taken over.</param>
public sealed record PresetPlan(PresetKind Kind, IReadOnlyList<string> Points);

/// <summary>The input of the whole solution: the round, the profile, the intent and the two presets to compute.</summary>
/// <param name="Inputs">The round's record and the profile.</param>
/// <param name="Intent">A new tuning, or an existing preset's version (Req. 16.9).</param>
/// <param name="PresetVersionId">The configuration version an existing preset names; required when the intent says so.</param>
/// <param name="Crossovers">The planner's answer, already resolved bottom-up (Req. 16.1).</param>
/// <param name="FrontWays">The front channels, read from the round.</param>
/// <param name="SubWay">The subwoofer channel, read from the round.</param>
/// <param name="RearWays">The rear channels, read from the round; empty when the car has none or they are excluded.</param>
/// <param name="Plans">The presets to compute, the driver's first.</param>
public sealed record WizardSolvePlan(
    WizardInputs Inputs,
    PresetIntent Intent,
    string? PresetVersionId,
    CrossoverPlan Crossovers,
    IReadOnlyList<WizardWay> FrontWays,
    WizardWay? SubWay,
    IReadOnlyList<WizardWay> RearWays,
    IReadOnlyList<PresetPlan> Plans);

/// <summary>What the solution builder returns: the presets, the sub candidates, the rear fill and the diagnostics.</summary>
/// <param name="Presets">The presets, the driver's first.</param>
/// <param name="SubCandidates">The subwoofer junction's candidates at the driver's points.</param>
/// <param name="RearFill">The rear fill; null without rear channels.</param>
/// <param name="Warnings">What the user should know.</param>
/// <param name="Infeasible">True when the profile's own limits admit no solution.</param>
/// <param name="Log">The decisions, in Portuguese.</param>
public sealed record WizardPresetResult(
    IReadOnlyList<Preset> Presets,
    IReadOnlyList<SubCandidate> SubCandidates,
    RearFillReport? RearFill,
    IReadOnlyList<WizardMessage> Warnings,
    bool Infeasible,
    string Log);

/// <summary>
/// Builds one preset's sheet from the planner's junctions and the subwoofer's solution (design C4, Req. 16.1, 16.4, 16.5):
/// the crossover edges become the filters, the subwoofer's candidate becomes its delay, polarity, level and rotation, the
/// front's delays are the refiner's, and every value is checked against the profile's grid before it is emitted. A value the
/// device cannot dial makes the preset infeasible rather than silently clamped to a setting the user did not ask for.
/// </summary>
public static class WizardSheetBuilder
{
    /// <summary>Builds one preset.</summary>
    /// <param name="plan">The solved plan.</param>
    /// <param name="preset">Which preset to build.</param>
    /// <param name="refiner">The front delays, already refined for this preset's points.</param>
    /// <param name="sub">The subwoofer's winning candidate at this preset's points.</param>
    /// <param name="log">The decision log to append to.</param>
    public static (Preset Preset, bool Infeasible) Build(
        WizardSolvePlan plan,
        PresetPlan preset,
        FrontRefinement refiner,
        SubCandidate? sub,
        WizardDecisionLog log,
        IReadOnlyList<DriverLoss>? driverLossOverride = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(refiner);
        ArgumentNullException.ThrowIfNull(log);

        DeviceGrid grid = plan.Inputs.Profile.Grid;
        bool infeasible = false;
        var rows = new List<SheetRow>();
        var junctions = new List<JunctionReport>();

        // Each junction's edges, applied to the way above it. The plan resolves them bottom-up, so every midbass and
        // midrange has its low-pass from the junction it is the LOWER way of and its high-pass from the one it is the UPPER
        // way of; the tweeter only has a high-pass and the sub only a low-pass (Req. 16.1).
        var lowPassOf = new Dictionary<string, FilterSetting>(StringComparer.Ordinal);
        var highPassOf = new Dictionary<string, FilterSetting>(StringComparer.Ordinal);

        foreach (JunctionCandidates junction in plan.Crossovers.Junctions)
        {
            CrossoverCandidate? best = junction.Top.Count > 0 ? junction.Top[0] : null;
            if (best is null)
            {
                junctions.Add(new JunctionReport(
                    junction.Junction, junction.Name,
                    new JunctionScore(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, false, double.NaN, double.NaN, Array.Empty<CurveValue>()),
                    double.NaN, 0));
                continue;
            }

            ApplyEdges(plan, junction.Junction, best, lowPassOf, highPassOf, grid, log, ref infeasible);

            // The candidate records the values the planner really scored; a field the planner did not deliver stays NaN
            // (the dip, the robust null) rather than being filled with a number nobody measured.
            junctions.Add(new JunctionReport(
                junction.Junction,
                junction.Name,
                new JunctionScore(
                    best.WorstMarginOct, best.WorstMarginOct, best.MedianWidthOct, best.WorstLossDb, best.MedianLossDb,
                    double.NaN, best.Bass?.MeetsDipLimit ?? false, best.Bass?.RobustNullDb ?? double.NaN,
                    best.CrossingHz, best.PredictedSum),
                best.CrossingHz,
                junction.Top.Count));
        }

        // The subwoofer's own row: the design puts the sub at 0 ms and shifts the front instead (Req. 25.5), so its delay is
        // zero and the front's rows carry the candidate's common shift. Its polarity, rotation, all-pass and level are the
        // candidate's, with the level already realized on the device's own gain grid (Req. 14.1).
        SubCandidate? subCandidate = sub;
        int frontShiftTicks = subCandidate?.FrontShiftTicks ?? 0;
        double frontCutDb = subCandidate?.FrontGainDb ?? 0.0;

        foreach (WizardWay way in plan.FrontWays.OrderBy(way => way.ChannelId, StringComparer.Ordinal))
        {
            FrontWayDelay? delay = refiner.WayOf(way.ChannelId);
            int ticks = delay?.DelayTicks ?? grid.ToDelayTicks(way.DelayMs);

            // The sub's candidate shifts the whole front; the shift is added on top of the refined delay.
            int shifted = ticks + frontShiftTicks;
            GridResult<int> check = grid.CheckDelayTicks(shifted);
            if (!check.IsAccepted)
            {
                infeasible = true;
                log.Add($"O delay de '{way.ChannelId}' ficou inviável: {check.Message}");
                shifted = Math.Clamp(shifted, 0, grid.MaxDelayTicks);
            }

            rows.Add(new SheetRow(
                way.ChannelId,
                way.Channel.DisplayName,
                grid.DelayMs(shifted),
                grid.DelayCm(shifted),
                way.Config?.Invert ?? false,
                null,
                null,
                highPassOf.TryGetValue(way.Role.ToString(), out FilterSetting? hp) ? hp : way.Config?.HighPass,
                lowPassOf.TryGetValue(way.Role.ToString(), out FilterSetting? lp) ? lp : way.Config?.LowPass,
                QuantizeGain(grid, (way.Config?.GainDb ?? 0.0) + frontCutDb)));
        }

        if (plan.SubWay is { } subWay)
        {
            rows.Add(new SheetRow(
                subWay.ChannelId,
                subWay.Channel.DisplayName,
                grid.DelayMs(0),
                grid.DelayCm(0),
                subCandidate?.SubInvert ?? subWay.Config?.Invert ?? false,
                subCandidate?.RotationDegrees,
                subCandidate?.AllPass,
                subWay.Config?.HighPass,
                lowPassOf.TryGetValue(nameof(ChannelRole.Subwoofer), out FilterSetting? subLp) ? subLp : subWay.Config?.LowPass,
                QuantizeGain(grid, subCandidate?.SubGainDb ?? subWay.Config?.GainDb ?? 0.0)));
        }

        rows.Sort((left, right) => string.CompareOrdinal(left.ChannelId, right.ChannelId));

        // The driver's loss is only meaningful where the bass junction was solved: it compares, per junction, the driver's
        // own reading under his preset with his reading under "Ambos" (Req. 3.6). The caller supplies both readings; when it
        // cannot, the loss is omitted rather than fabricated as zero.
        IReadOnlyList<DriverLoss>? driverLoss = preset.Kind == PresetKind.Both
            ? driverLossOverride
            : null;

        return (
            new Preset(preset.Kind, Array.AsReadOnly(rows.ToArray()), Array.AsReadOnly(junctions.ToArray()), driverLoss),
            infeasible);
    }

    // The junction's edges, mapped onto the roles: sub-midbass's low-pass is the sub's, its high-pass the midbasses'; and
    // so on up. A filter the profile does not offer makes the preset infeasible (Req. 15.1, 2.8).
    private static void ApplyEdges(
        WizardSolvePlan plan,
        string junction,
        CrossoverCandidate best,
        Dictionary<string, FilterSetting> lowPassOf,
        Dictionary<string, FilterSetting> highPassOf,
        DeviceGrid grid,
        WizardDecisionLog log,
        ref bool infeasible)
    {
        GridResult<FilterSetting> lower = grid.CheckFilter(best.LowerLowPass);
        GridResult<FilterSetting> upper = grid.CheckFilter(best.UpperHighPass);
        if (!lower.IsAccepted || !upper.IsAccepted)
        {
            infeasible = true;
            log.Add($"O filtro de '{junction}' saiu da grade: {lower.Message} {upper.Message}".Trim());
        }

        FilterSetting lowPass = lower.IsAccepted ? lower.Value : best.LowerLowPass;
        FilterSetting highPass = upper.IsAccepted ? upper.Value : best.UpperHighPass;

        switch (junction)
        {
            case CrossoverPlanner.SubMidbass:
                lowPassOf[nameof(ChannelRole.Subwoofer)] = lowPass;
                highPassOf[nameof(ChannelRole.Midbass)] = highPass;
                break;
            case CrossoverPlanner.MidbassMidrange:
                lowPassOf[nameof(ChannelRole.Midbass)] = lowPass;
                highPassOf[nameof(ChannelRole.Midrange)] = highPass;
                break;
            case CrossoverPlanner.MidrangeTweeter:
                lowPassOf[nameof(ChannelRole.Midrange)] = lowPass;
                highPassOf[nameof(ChannelRole.Tweeter)] = highPass;
                break;
        }
    }

    private static double QuantizeGain(DeviceGrid grid, double db) => grid.QuantizeGainDb(db);
}
