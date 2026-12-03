using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Wizard;

/// <summary>
/// Builds what the crossover planner reads (Req. 15.1, 15.2, 16.1) from the ways <see cref="WizardPlantReader"/> already
/// read: the bass junction's two sides, the upper junctions' plants and tune sides, each role's p1/p5/p9 arrivals, the
/// channels' distortion and the front block's largest internal delay. It is the same construction the crossovers endpoint
/// performs, in one place so the endpoint and the whole solution can never read a different car.
/// </summary>
public static class WizardPlannerInputs
{
    /// <summary>The planner's input over the round's ways.</summary>
    public static PlannerInputs Build(
        WizardInputs inputs,
        IReadOnlyList<WizardWay> front,
        WizardWay? subWay,
        IReadOnlyList<WizardWay> allWays,
        IReadOnlyList<CaptureDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(front);
        ArgumentNullException.ThrowIfNull(allWays);
        ArgumentNullException.ThrowIfNull(documents);

        DeviceProfile profile = inputs.Profile;
        WizardWay? leftMidbass = WayOf(front, ChannelRole.Midbass, ChannelSide.Left);
        WizardWay? rightMidbass = WayOf(front, ChannelRole.Midbass, ChannelSide.Right);
        WizardWay? leftMidrange = WayOf(front, ChannelRole.Midrange, ChannelSide.Left);
        WizardWay? rightMidrange = WayOf(front, ChannelRole.Midrange, ChannelSide.Right);
        WizardWay? leftTweeter = WayOf(front, ChannelRole.Tweeter, ChannelSide.Left);
        WizardWay? rightTweeter = WayOf(front, ChannelRole.Tweeter, ChannelSide.Right);

        JunctionSide empty = JunctionSide.Empty;
        JunctionSide bassLeft = subWay is not null && leftMidbass is not null
            ? BassSide(subWay, leftMidbass)
            : empty;
        JunctionSide bassRight = subWay is not null && rightMidbass is not null
            ? BassSide(subWay, rightMidbass)
            : empty;

        UpperJunctionInputs? midbassMid = leftMidbass is not null && rightMidbass is not null &&
                                         leftMidrange is not null && rightMidrange is not null
            ? Upper(JunctionClass.MidbassMid, leftMidbass, rightMidbass, leftMidrange, rightMidrange)
            : null;
        UpperJunctionInputs? midTweeter = leftMidrange is not null && rightMidrange is not null &&
                                         leftTweeter is not null && rightTweeter is not null
            ? Upper(JunctionClass.MidTweeter, leftMidrange, rightMidrange, leftTweeter, rightTweeter)
            : null;

        var roleWays = new[] { leftMidbass, rightMidbass, leftMidrange, rightMidrange, leftTweeter, rightTweeter };

        return new PlannerInputs(
            BassLeft: bassLeft,
            BassRight: bassRight,
            MidbassMid: midbassMid,
            MidTweeter: midTweeter,
            Arrivals: ArrivalsOf(leftMidbass, rightMidbass, leftMidrange, rightMidrange, leftTweeter, rightTweeter),
            Thd: DistortionOf(documents, inputs.RoundId, roleWays),
            TargetDb: null,
            FrontLargestInternalDelayMs: LargestInternalDelayMs(front),
            SubChannelIds: subWay is null ? null : Array.AsReadOnly(new[] { subWay.ChannelId }),
            MidbassChannelIds: leftMidbass is null || rightMidbass is null
                ? null
                : Array.AsReadOnly(new[] { leftMidbass.ChannelId, rightMidbass.ChannelId }));
    }

    /// <summary>
    /// The bass junction's own request at prescribed points, rebuilt from the planner's inputs so the solver and the
    /// planner rank the very same junction. Null when the round has no subwoofer or no midbasses.
    /// </summary>
    /// <param name="inputs">The round's inputs, for the profile and the tape prior.</param>
    /// <param name="front">The front ways.</param>
    /// <param name="subWay">The subwoofer.</param>
    /// <param name="plannerInputs">What the planner read.</param>
    /// <param name="crossovers">The plan's own bass edges, when it has them.</param>
    public static SubSolveRequest? BassRequest(
        WizardInputs inputs,
        IReadOnlyList<WizardWay> front,
        WizardWay subWay,
        PlannerInputs plannerInputs,
        CrossoverPlan crossovers)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(front);
        ArgumentNullException.ThrowIfNull(subWay);
        ArgumentNullException.ThrowIfNull(plannerInputs);

        WizardWay? leftMidbass = WayOf(front, ChannelRole.Midbass, ChannelSide.Left);
        WizardWay? rightMidbass = WayOf(front, ChannelRole.Midbass, ChannelSide.Right);
        if (leftMidbass is null || rightMidbass is null)
        {
            return null;
        }

        // The bass junction's own best edges, when the plan resolved them, are the filters the sub's solution must run in;
        // without them the channels' declared filters are used, which is the raw configuration.
        FilterSetting? subLowPass = null;
        FilterSetting? midbassHighPass = null;
        foreach (JunctionCandidates junction in crossovers.Junctions)
        {
            if (junction.Junction != CrossoverPlanner.SubMidbass || junction.Top.Count == 0)
            {
                continue;
            }

            subLowPass = junction.Top[0].LowerLowPass;
            midbassHighPass = junction.Top[0].UpperHighPass;
            break;
        }

        var filters = new SubFilters(
            SubHighPass: subWay.Config?.HighPass,
            SubLowPass: subLowPass ?? subWay.Config?.LowPass,
            MidbassHighPass: midbassHighPass ?? leftMidbass.Config?.HighPass,
            MidbassLowPass: leftMidbass.Config?.LowPass,
            SubLevelHighDb: inputs.Profile.Grid.Gain.MaxDb);

        return new SubSolveRequest(
            Left: BassSideOf(subWay, leftMidbass, filters.MidbassHighPass, filters.MidbassLowPass),
            Right: BassSideOf(subWay, rightMidbass, filters.MidbassHighPass, filters.MidbassLowPass),
            Filters: filters,
            Profile: inputs.Profile,
            Front: new FrontBlock(plannerInputs.FrontLargestInternalDelayMs),
            JunctionClass: JunctionClass.Bass,
            Tape: null,
            TargetDb: plannerInputs.TargetDb,
            TopN: 3);
    }

    private static JunctionSide BassSideOf(
        WizardWay subWay, WizardWay midbass, FilterSetting? highPass, FilterSetting? lowPass)
    {
        var points = new List<JunctionPoint>(midbass.PlantsByPoint.Count);
        foreach ((string pointId, PointSpectrum midPlant) in midbass.PlantsByPoint.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!subWay.PlantsByPoint.TryGetValue(pointId, out PointSpectrum? subPlant))
            {
                continue;
            }

            points.Add(new JunctionPoint(
                pointId,
                new WayPlant(pointId, ArrivalOf(midbass, pointId), subPlant),
                new WayPlant(pointId, ArrivalOf(midbass, pointId), midPlant)));
        }

        return new JunctionSide(
            Array.AsReadOnly(points.ToArray()),
            SideDelayMs: midbass.DelayMs,
            Filters: highPass is null && lowPass is null ? null : new MidbassFilters(highPass, lowPass));
    }

    private static JunctionSide BassSide(WizardWay subWay, WizardWay midbass) =>
        BassSideOf(subWay, midbass, midbass.Config?.HighPass, midbass.Config?.LowPass);

    private static UpperJunctionInputs Upper(
        JunctionClass junction, WizardWay lowerLeft, WizardWay lowerRight, WizardWay upperLeft, WizardWay upperRight)
    {
        var left = new List<UpperJunctionPoint>();
        foreach ((string pointId, PointSpectrum lowerPlant) in lowerLeft.PlantsByPoint.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (upperLeft.PlantsByPoint.TryGetValue(pointId, out PointSpectrum? upperPlant))
            {
                left.Add(new UpperJunctionPoint(
                    new WayPlant(pointId, ArrivalOf(lowerLeft, pointId), lowerPlant),
                    new WayPlant(pointId, ArrivalOf(upperLeft, pointId), upperPlant)));
            }
        }

        var right = new List<UpperJunctionPoint>();
        foreach ((string pointId, PointSpectrum lowerPlant) in lowerRight.PlantsByPoint.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (upperRight.PlantsByPoint.TryGetValue(pointId, out PointSpectrum? upperPlant))
            {
                right.Add(new UpperJunctionPoint(
                    new WayPlant(pointId, ArrivalOf(lowerRight, pointId), lowerPlant),
                    new WayPlant(pointId, ArrivalOf(upperRight, pointId), upperPlant)));
            }
        }

        return new UpperJunctionInputs(
            junction,
            Array.AsReadOnly(left.ToArray()),
            Array.AsReadOnly(right.ToArray()),
            Array.AsReadOnly(new[] { lowerLeft.ChannelId, lowerRight.ChannelId }),
            Array.AsReadOnly(new[] { upperLeft.ChannelId, upperRight.ChannelId }),
            TuneSides: null);
    }

    private static WayPlant Plant(WizardWay way, string pointId) =>
        new(pointId, ArrivalOf(way, pointId), way.PlantsByPoint[pointId]);

    // A way's arrival at one point, in ms: the plant's phase slope at the bottom of its band. The planner uses it only for
    // the left/right offset and the symmetry, never as a decision about the junction itself.
    private static double ArrivalOf(WizardWay way, string pointId) =>
        way.PlantsByPoint.TryGetValue(pointId, out PointSpectrum? plant) ? ArrivalFromPlant(plant) : double.NaN;

    private static double ArrivalFromPlant(PointSpectrum plant)
    {
        int count = Math.Min(plant.Count, 8);
        if (count < 3)
        {
            return double.NaN;
        }

        double firstHz = plant.FrequenciesHz[1];
        double lastHz = plant.FrequenciesHz[count - 1];
        if (!(lastHz > firstHz) || plant.Values[0] is not { } first || plant.Values[count - 1] is not { } last)
        {
            return double.NaN;
        }

        double phase0 = Math.Atan2(first.Imaginary, first.Real);
        double phaseN = Math.Atan2(last.Imaginary, last.Real);
        double slope = (phaseN - phase0) / (lastHz - firstHz);
        return -slope / (2.0 * Math.PI) * 1000.0;
    }

    private static IReadOnlyList<RoleArrivals> ArrivalsOf(
        WizardWay? leftMidbass, WizardWay? rightMidbass,
        WizardWay? leftMidrange, WizardWay? rightMidrange,
        WizardWay? leftTweeter, WizardWay? rightTweeter)
    {
        var roles = new List<RoleArrivals>(3);
        AddRole(roles, ChannelRole.Midbass, leftMidbass, rightMidbass);
        AddRole(roles, ChannelRole.Midrange, leftMidrange, rightMidrange);
        AddRole(roles, ChannelRole.Tweeter, leftTweeter, rightTweeter);
        return Array.AsReadOnly(roles.ToArray());
    }

    private static void AddRole(List<RoleArrivals> roles, ChannelRole role, WizardWay? left, WizardWay? right)
    {
        if (left is null || right is null)
        {
            return;
        }

        var leftArrivals = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string point in CrossoverPlanner.ArrivalPoints)
        {
            if (left.PlantsByPoint.ContainsKey(point))
            {
                leftArrivals[point] = ArrivalOf(left, point);
            }
        }

        var rightArrivals = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string point in CrossoverPlanner.ArrivalPoints)
        {
            if (right.PlantsByPoint.ContainsKey(point))
            {
                rightArrivals[point] = ArrivalOf(right, point);
            }
        }

        if (leftArrivals.Count > 0 && rightArrivals.Count > 0)
        {
            roles.Add(new RoleArrivals(role, leftArrivals, rightArrivals));
        }
    }

    // Each channel's THD in percent, from the distortion its captures recorded (Req. 15.10) — only for the channels that
    // take part in a junction, so a rear channel's harmonics never demote a front candidate.
    private static IReadOnlyList<ChannelThd>? DistortionOf(
        IReadOnlyList<CaptureDocument> documents, string roundId, IReadOnlyList<WizardWay?> ways)
    {
        var channelIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (WizardWay? way in ways)
        {
            if (way is not null)
            {
                channelIds.Add(way.ChannelId);
            }
        }

        var byChannel = new Dictionary<string, List<SignalPoint>>(StringComparer.Ordinal);
        foreach (CaptureDocument capture in documents)
        {
            if (!string.Equals(capture.RoundId, roundId, StringComparison.Ordinal) ||
                !channelIds.Contains(capture.ChannelId) ||
                capture.Distortion is not { } record)
            {
                continue;
            }

            if (!byChannel.TryGetValue(capture.ChannelId, out List<SignalPoint>? points))
            {
                points = [];
                byChannel[capture.ChannelId] = points;
            }

            int count = Math.Min(record.FrequenciesHz.Length, record.ThdRatio.Length);
            for (int i = 0; i < count; i++)
            {
                if (record.ThdRatio[i] is { } ratio && double.IsFinite(ratio))
                {
                    points.Add(new SignalPoint(record.FrequenciesHz[i], ratio * 100.0));
                }
            }
        }

        if (byChannel.Count == 0)
        {
            return null;
        }

        var result = new List<ChannelThd>(byChannel.Count);
        foreach (string channelId in byChannel.Keys.OrderBy(key => key, StringComparer.Ordinal))
        {
            List<SignalPoint> points = byChannel[channelId];
            points.Sort((left, right) => left.X.CompareTo(right.X));
            result.Add(new ChannelThd(channelId, Array.AsReadOnly(points.ToArray())));
        }

        return Array.AsReadOnly(result.ToArray());
    }

    // The largest delay already dialled on the FRONT block, every front channel included (Req. 14.1, 14.6).
    private static double LargestInternalDelayMs(IReadOnlyList<WizardWay> front)
    {
        double largest = 0.0;
        foreach (WizardWay way in front)
        {
            if (way.DelayMs > largest)
            {
                largest = way.DelayMs;
            }
        }

        return largest;
    }

    private static WizardWay? WayOf(IReadOnlyList<WizardWay> ways, ChannelRole role, ChannelSide side) =>
        ways.FirstOrDefault(way => way.Role == role && way.Side == side);
}
