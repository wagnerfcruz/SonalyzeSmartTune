using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Wizard;

public sealed record WizardBassSelection(IReadOnlyList<SubCandidate> Candidates, IReadOnlyList<SheetRow> Sheet,
    IReadOnlyList<JunctionReport> ReportsForPreset)
{
    public static WizardBassSelection? Select(SubSolveRequest request, CrossoverPlan plan, IReadOnlyList<WizardWay> front,
        WizardWay sub, IReadOnlyList<WizardWay> measured, IReadOnlyList<string> points, PlannerOptions options, PlannerPorts ports)
    {
        var bassJunction = plan.Junctions.First(j => j.Junction == CrossoverPlanner.SubMidbass);
        var baseline = bassJunction.Top[0];
        var originalMidbass = measured.Where(w => w.Role == ChannelRole.Midbass).ToDictionary(w => w.ChannelId, w => w.Config?.LowPass);
        var candidates = ports.BassSolve(request).Top.Where(WizardPlannerInputs.CertifiedBass)
            .Where(c => c.FrontShiftTicks >= 0 && c.FrontShiftTicks <= request.Profile.Grid.MaxDelayTicks -
                request.Profile.Grid.ToDelayTicks(request.Front.LargestInternalDelayMs))
            .Where(c => PreservesMargin(c.MarginOct, c.MedianWidthOct, baseline, options)).ToArray();
        var applicable = new List<SubCandidate>();
        IReadOnlyList<SheetRow>? sheet = null;
        IReadOnlyList<JunctionReport>? reports = null;
        foreach (var candidate in candidates)
        {
            var rows = WizardSheetBuilder.Build(request.Profile.Grid, front, sub, candidate);
            if (rows is null) continue;
            var readings = Reports(plan, rows, measured, points, request.Profile, candidate.FrontShiftTicks);
            if (readings is null) continue;
            var bass = readings.First(r => r.Junction == CrossoverPlanner.SubMidbass).Score;
            if (!PreservesMargin(bass.MarginOct, bass.MedianWidthOct, baseline, options)) continue;
            if (plan.Junctions.Any(j => j.Junction == CrossoverPlanner.MidbassMidrange))
            {
                // Isolate the cost of the midbass LP on this very candidate, including its phase controls.
                var priorRows = rows.Select(row => originalMidbass.TryGetValue(row.ChannelId, out var lp)
                    ? row with { LowPass = lp } : row).ToArray();
                var before = WizardSheetEvaluation.Read(bassJunction, priorRows, measured, points, request.Profile,
                    candidate.FrontShiftTicks)?.Score;
                if (before is null || before.MarginOct - bass.MarginOct > options.BassMarginDropOct + 1e-9 ||
                    before.MedianWidthOct - bass.MedianWidthOct > options.BassMarginDropOct + 1e-9) continue;
            }
            applicable.Add(candidate);
            sheet ??= rows;
            reports ??= readings;
        }
        return sheet is null || reports is null ? null : new(applicable, sheet, reports);
    }

    private static bool PreservesMargin(double margin, double median, CrossoverCandidate reference, PlannerOptions options) =>
        reference.WorstMarginOct - margin <= options.BassMarginDropOct + 1e-9 &&
        reference.MedianWidthOct - median <= options.BassMarginDropOct + 1e-9;

    public static IReadOnlyList<JunctionReport>? Reports(CrossoverPlan plan, IReadOnlyList<SheetRow> sheet,
        IReadOnlyList<WizardWay> measured, IReadOnlyList<string> points, DeviceProfile profile, int frontShiftTicks)
    {
        var reports = new List<JunctionReport>();
        foreach (var junction in plan.Junctions)
        {
            var score = WizardSheetEvaluation.Read(junction, sheet, measured, points, profile, frontShiftTicks);
            if (score is null) return null;
            reports.Add(score);
        }
        return reports;
    }
}
