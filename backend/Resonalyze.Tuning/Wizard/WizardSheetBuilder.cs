using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Wizard;

public static class WizardSheetBuilder
{
    public static IReadOnlyList<SheetRow>? Build(DeviceGrid grid, IReadOnlyList<WizardWay> front,
        WizardWay sub, SubCandidate candidate, IReadOnlyDictionary<string, double>? fsHzByChannel)
    {
        var rows = new List<SheetRow>();
        foreach (var way in front)
        {
            var config = way.Config!;
            int ticks = grid.ToDelayTicks(config.DelayMs) + candidate.FrontShiftTicks;
            double gain = config.GainDb + candidate.FrontGainDb;
            if (!grid.CheckDelayTicks(ticks).IsAccepted || !DialableGain(grid, gain)) return null;
            if (!DriverProtection.IsSafeHighPass(config.HighPass, FsOf(fsHzByChannel, way), way.Role)) return null;
            rows.Add(Row(way, grid, ticks, config with { GainDb = grid.QuantizeGainDb(gain) }));
        }
        var subConfig = sub.Config! with
        {
            Invert = candidate.SubInvert, GainDb = candidate.SubGainDb,
            RotationDegrees = candidate.RotationDegrees, AllPass = candidate.AllPass
        };
        rows.Add(Row(sub, grid, 0, subConfig));
        if (!DialableGain(grid, subConfig.GainDb) ||
            rows.SelectMany(r => new[] { r.HighPass, r.LowPass }).OfType<FilterSetting>()
                .Any(f => !grid.CheckFilter(f).IsAccepted || grid.CheckFilter(f).Value != f)) return null;
        return rows.OrderBy(r => r.ChannelId, StringComparer.Ordinal).ToArray();
    }

    public static RearFillReport RearFillFor(IReadOnlyList<SheetRow> sheet, IReadOnlyList<WizardWay> front,
        IReadOnlyList<WizardWay> rears, DeviceProfile profile, IReadOnlyDictionary<string, double>? fsHzByChannel)
    {
        var arrivals = (from way in front where way.Role != ChannelRole.Subwoofer
                        join row in sheet on way.ChannelId equals row.ChannelId
                        select (Arrival: way.ArrivalAt("p5") + row.DelayMs, row.GainDb)).ToArray();
        if (arrivals.Any(a => !double.IsFinite(a.Arrival)) || rears.Any(r => !double.IsFinite(r.ArrivalAt("p5"))))
            return new([], [new("REAR_ARRIVAL_UNAVAILABLE", WizardMessageSeverity.Warning,
                "A chegada acústica em p5 não pôde ser confirmada para o preenchimento traseiro.")]);
        return RearFillPlanner.Plan(arrivals.Min(a => a.Arrival), arrivals.Max(a => a.GainDb),
            rears.Select(r => new RearArrival(r.ChannelId, r.ArrivalAt("p5"), FsOf(fsHzByChannel, r))).ToArray(), profile);
    }

    public static IReadOnlyList<SheetRow> WithRear(IReadOnlyList<SheetRow> sheet, IReadOnlyList<WizardWay> rears,
        RearFillReport fill, DeviceGrid grid)
    {
        var rows = new List<SheetRow>(sheet);
        foreach (var way in rears)
        {
            var plan = fill.PlanOf(way.ChannelId)!;
            var config = way.Config! with { GainDb = plan.AbsoluteGainDb, HighPass = plan.HighPass };
            rows.Add(Row(way, grid, plan.DelayTicks, config));
        }
        return rows.OrderBy(r => r.ChannelId, StringComparer.Ordinal).ToArray();
    }

    private static double? FsOf(IReadOnlyDictionary<string, double>? fsHzByChannel, WizardWay way) =>
        fsHzByChannel is not null && fsHzByChannel.TryGetValue(way.ChannelId, out double fs) ? fs : null;

    private static bool DialableGain(DeviceGrid grid, double gain) =>
        double.IsFinite(gain) && Math.Abs(gain - grid.QuantizeGainDb(gain)) < 1e-8;

    private static SheetRow Row(WizardWay way, DeviceGrid grid, int ticks, ChannelConfig config) =>
        new(way.ChannelId, way.Channel.DisplayName, grid.DelayMs(ticks), grid.DelayCm(ticks),
            config.Invert, config.RotationDegrees, config.AllPass, config.HighPass, config.LowPass, config.GainDb, config.PeqBank);
}
