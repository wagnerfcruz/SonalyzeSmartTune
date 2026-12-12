using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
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
            ? BassSide(subWay, leftMidbass, profile)
            : empty;
        JunctionSide bassRight = subWay is not null && rightMidbass is not null
            ? BassSide(subWay, rightMidbass, profile)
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
            TargetDb: TargetOnBassGrid(inputs.Target, bassLeft, bassRight),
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
        CrossoverPlan crossovers, int topN = 3, double maxMarginDropOct = 0.1)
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

        var bass = crossovers.Junctions.FirstOrDefault(j => j.Junction == CrossoverPlanner.SubMidbass)?.Top.FirstOrDefault();
        if (bass?.Bass is null || !CertifiedBass(bass.Bass)) return null;
        var upper = crossovers.Junctions.FirstOrDefault(j => j.Junction == CrossoverPlanner.MidbassMidrange)?.Top.FirstOrDefault();
        if (plannerInputs.MidbassMid is not null && (upper is null || !double.IsFinite(upper.BassMarginDropOct) ||
            upper.BassMarginDropOct > maxMarginDropOct)) return null;

        var filters = new SubFilters(subWay.Config?.HighPass, bass.LowerLowPass, bass.UpperHighPass,
            upper?.LowerLowPass, inputs.Profile.Grid.Gain.MaxDb);

        return new SubSolveRequest(
            Left: FinalSide(leftMidbass),
            Right: FinalSide(rightMidbass),
            Filters: filters,
            Profile: inputs.Profile,
            Front: new FrontBlock(LargestInternalDelayMs(front)),
            JunctionClass: JunctionClass.Bass,
            Tape: null,
            TargetDb: plannerInputs.TargetDb,
            TopN: topN,
            SubArrival: SubArrivalOf(subWay));

        JunctionSide FinalSide(WizardWay midbass) => BassSideOf(subWay, midbass, bass.UpperHighPass,
            upper?.LowerLowPass ?? midbass.Config?.LowPass, inputs.Profile);
    }

    private static ArrivalReading SubArrivalOf(WizardWay sub)
    {
        var measured = sub.Measurements.GetValueOrDefault("p5") ?? sub.Measurements.Values.FirstOrDefault();
        if (measured is null || measured.Capture.SampleRateHz / 2.0 <= ArrivalTriangulation.Band.Hi)
            return ArrivalReading.Unavailable("Não há impulso do sub na banda de leitura da chegada.");
        return ArrivalTriangulation.Read(Float32Base64.DecodeToDoubles(measured.Capture.ImpulseFloat32Base64),
            measured.Capture.SampleRateHz);
    }

    public static bool CertifiedBass(SubCandidate candidate) =>
        double.IsFinite(candidate.CrossingHz) && double.IsFinite(candidate.MarginOct) &&
        double.IsFinite(candidate.MedianWidthOct) && candidate.Leak is { Leaks: false } leak &&
        double.IsFinite(leak.PointDb) && leak.PointDb <= JunctionConstants.LeakDb &&
        double.IsFinite(leak.WorstBandDb) && leak.WorstBandDb <= JunctionConstants.UpperLeakDb;

    private static JunctionSide BassSideOf(
        WizardWay subWay, WizardWay midbass, FilterSetting? highPass, FilterSetting? lowPass, DeviceProfile profile)
    {
        var points = new List<JunctionPoint>(midbass.Measurements.Count);
        foreach ((string pointId, PointSpectrum midPlant) in midbass.Spectra(JunctionClass.Bass).OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!subWay.Measurements.TryGetValue(pointId, out var subMeasurement))
            {
                continue;
            }

            points.Add(new JunctionPoint(
                pointId,
                new WayPlant(pointId, subMeasurement.ArrivalMs, WizardChains.Simulate(subMeasurement.Spectra[JunctionClass.Bass],
                    new ChannelChain(PeqBank: subWay.Config?.PeqBank), profile)),
                new WayPlant(pointId, midbass.ArrivalAt(pointId), WizardChains.Simulate(midPlant,
                    WizardChains.FixedFrontStages(midbass), profile))));
        }

        return new JunctionSide(
            Array.AsReadOnly(points.ToArray()),
            SideDelayMs: midbass.DelayMs,
            Filters: highPass is null && lowPass is null ? null : new MidbassFilters(highPass, lowPass));
    }

    private static JunctionSide BassSide(WizardWay subWay, WizardWay midbass, DeviceProfile profile) =>
        BassSideOf(subWay, midbass, midbass.Config?.HighPass, midbass.Config?.LowPass, profile);

    private static UpperJunctionInputs Upper(
        JunctionClass junction, WizardWay lowerLeft, WizardWay lowerRight, WizardWay upperLeft, WizardWay upperRight)
    {
        var left = new List<UpperJunctionPoint>();
        foreach ((string pointId, PointSpectrum lowerPlant) in lowerLeft.Spectra(junction).OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (upperLeft.Measurements.TryGetValue(pointId, out var upperMeasurement))
            {
                left.Add(new UpperJunctionPoint(
                    new WayPlant(pointId, lowerLeft.ArrivalAt(pointId), lowerPlant),
                    new WayPlant(pointId, upperLeft.ArrivalAt(pointId), upperMeasurement.Spectra[junction])));
            }
        }

        var right = new List<UpperJunctionPoint>();
        foreach ((string pointId, PointSpectrum lowerPlant) in lowerRight.Spectra(junction).OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (upperRight.Measurements.TryGetValue(pointId, out var upperMeasurement))
            {
                right.Add(new UpperJunctionPoint(
                    new WayPlant(pointId, lowerRight.ArrivalAt(pointId), lowerPlant),
                    new WayPlant(pointId, upperRight.ArrivalAt(pointId), upperMeasurement.Spectra[junction])));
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
            if (left.Measurements.ContainsKey(point))
            {
                leftArrivals[point] = left.Measurements[point].OffsetArrivalMs;
            }
        }

        var rightArrivals = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string point in CrossoverPlanner.ArrivalPoints)
        {
            if (right.Measurements.ContainsKey(point))
            {
                rightArrivals[point] = right.Measurements[point].OffsetArrivalMs;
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

    private static IReadOnlyList<double?>? TargetOnBassGrid(
        TargetSpec? spec,
        JunctionSide bassLeft,
        JunctionSide bassRight)
    {
        if (spec is null)
        {
            return null;
        }

        JunctionPoint? firstPoint = bassLeft.Points.FirstOrDefault() ?? bassRight.Points.FirstOrDefault();
        if (firstPoint is null)
        {
            return null;
        }

        TargetCurveResult read = TargetCurve.FromSpec(spec);
        if (!read.IsSuccess || read.Curve is null)
        {
            return null;
        }

        return read.Curve.Sample(firstPoint.Sub.Spectrum.FrequenciesHz);
    }

    private static WizardWay? WayOf(IReadOnlyList<WizardWay> ways, ChannelRole role, ChannelSide side) =>
        ways.FirstOrDefault(way => way.Role == role && way.Side == side);
}
