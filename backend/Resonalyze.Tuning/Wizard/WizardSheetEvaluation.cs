using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Wizard;

public static class WizardSheetEvaluation
{
    // Replay the dialled rows. Factor the common upper delay out before EvaluateAt so its margin
    // sweep uses the same finite device range and the centre reproduces the sheet exactly.
    public static JunctionReport? Read(JunctionCandidates junction, IReadOnlyList<SheetRow> sheet, IReadOnlyList<WizardWay> ways,
        IReadOnlyList<string> points, DeviceProfile profile, int frontShiftTicks)
    {
        var (lowerRole, upperRole, band) = WizardChains.Roles(junction.Junction);
        var rows = sheet.ToDictionary(r => r.ChannelId);
        var uppers = ways.Where(w => w.Role == upperRole).ToArray();
        if (uppers.Length == 0) return null;
        var grid = profile.Grid;
        int common = uppers.Min(w => grid.ToDelayTicks(rows[w.ChannelId].DelayMs));
        var shiftedWays = uppers;
        if (band == JunctionClass.Bass)
        {
            common = frontShiftTicks;
            shiftedWays = ways.Where(w => w.Role is not (ChannelRole.Subwoofer or ChannelRole.Rear)).ToArray();
        }
        int spread = shiftedWays.Max(w => grid.ToDelayTicks(rows[w.ChannelId].DelayMs)) - common;

        JunctionSide Side(ChannelSide side)
        {
            var upper = uppers.FirstOrDefault(w => w.Side == side);
            var lower = ways.FirstOrDefault(w => w.Role == lowerRole && (lowerRole == ChannelRole.Subwoofer || w.Side == side));
            if (lower is null || upper is null) return JunctionSide.Empty;
            var pairs = new List<JunctionPoint>();
            foreach (string point in points)
            {
                if (!lower.Measurements.ContainsKey(point) || !upper.Measurements.ContainsKey(point)) continue;
                pairs.Add(new JunctionPoint(point, Simulated(lower, point, 0), Simulated(upper, point, common)));
            }
            return new JunctionSide(pairs);
        }

        WayPlant Simulated(WizardWay way, string point, int omitTicks)
        {
            var row = rows[way.ChannelId];
            double reference = WizardLevels.RotationReferenceOf(row.HighPass, row.LowPass, way.Role);
            var chain = new ChannelChain(row.HighPass, row.LowPass, row.PeqBank, row.Invert, row.GainDb,
                row.DelayMs - grid.DelayMs(omitTicks), row.RotationDegrees, reference, row.AllPass);
            var plant = WizardChains.Simulate(way.Measurements[point].Spectra[band], chain, profile);
            return new WayPlant(point, way.ArrivalAt(point), plant);
        }

        var left = Side(ChannelSide.Left);
        var right = Side(ChannelSide.Right);
        if (left.Points.Count == 0 || right.Points.Count == 0) return null;
        var request = new SubSolveRequest(left, right, new SubFilters(null, null, null, null), profile,
            new FrontBlock(grid.DelayMs(spread)), band);
        var score = SubIntegrationSolver.EvaluateAt(request, common, false, 0, null);
        if (!double.IsFinite(score.CrossingHz) || !double.IsFinite(score.MarginOct) ||
            !double.IsFinite(score.WorstLossDb) || !double.IsFinite(score.MedianWidthOct)) return null;

        double? power = null;
        if (band.PowerSum)
        {
            var readings = left.Points.Concat(right.Points)
                .Select(p => RefinementPoint.Read(p.PointId, p.Sub.Spectrum, p.Midbass.Spectrum, band))
                .OfType<RefinementPoint>().ToArray();
            if (readings.Length == 0) return null;
            var powerAt = RefinementPoint.GroupPower(readings);
            int radius = CrossoverPlanner.ReachTicks(band.ReachMs, grid.DelayStepMs);
            double worst = double.PositiveInfinity;
            for (int tick = Math.Max(0, common - radius); tick <= Math.Min(grid.MaxDelayTicks - spread, common + radius); tick++)
                worst = Math.Min(worst, powerAt(grid.DelayMs(tick)));
            if (!double.IsFinite(worst)) return null;
            power = worst;
        }
        return new JunctionReport(junction.Junction, junction.Name, score, score.CrossingHz, junction.Top.Count, power);
    }

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Groups(IReadOnlyList<WizardWay> ways)
    {
        string[] Ids(Func<WizardWay, bool> predicate) => ways.Where(predicate).Select(w => w.ChannelId)
            .Order(StringComparer.Ordinal).ToArray();
        return new Dictionary<string, IReadOnlyList<string>>
        {
            [nameof(SumKind.SubMidbassLeft)] = Ids(w => w.Role == ChannelRole.Subwoofer || w.Role == ChannelRole.Midbass && w.Side == ChannelSide.Left),
            [nameof(SumKind.SubMidbassRight)] = Ids(w => w.Role == ChannelRole.Subwoofer || w.Role == ChannelRole.Midbass && w.Side == ChannelSide.Right),
            [nameof(SumKind.FrontLeftRight)] = Ids(w => w.Role is not (ChannelRole.Rear or ChannelRole.Subwoofer)),
            // The system's sum is the front block plus the subwoofer — the same composition MembersOf(SumKind.System) states
            // (Req. 16.5, 23.5). Including the rear fill here made the sheet's "System" group hold channels the verification
            // never sums, so a rear channel's level could move a group the user compares against the front stage.
            [nameof(SumKind.System)] = Ids(w => w.Role != ChannelRole.Rear)
        };
    }
}
