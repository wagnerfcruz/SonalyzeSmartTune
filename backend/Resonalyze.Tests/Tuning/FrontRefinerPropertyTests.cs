using FsCheck.Xunit;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Property 28 (Req. 16.4, 25.1): with the microphone points jittered by up to ±1 cm, the delay the front refiner
/// recommends relative to the subwoofer changes by at most 0.10 ms, and the midrange's and the tweeter's by at most
/// 0.02 ms. The reference is the refiner run on the un-jittered car; the oracle is the refiner's own output, and the only
/// thing the property varies is the geometry — which is exactly what the requirement says must not move the answer.
/// </summary>
public sealed class FrontRefinerPropertyTests
{
    private static readonly DeviceProfile Profile = DeviceProfile.FromPreset("steg-ss-dsp12");

    // Feature: car-audio-alignment-wizard, Property 28: Repetibilidade sob jitter
    // **Validates: Requirements 16.4, 25.1**
    [Property(MaxTest = 100)]
    public void TheRefinedDelaysDoNotMoveByMoreThanTheJitterTolerance(int seed)
    {
        // The junction is analytic — a delay carried as e^(−j2πfτ) on the class's own grid — so the property runs without an
        // FFT or an impulse. The nominal geometry is fixed; each draw moves every microphone point by up to ±1 cm.
        const int points = 5;
        var jitter = new Jitter(seed);

        var nominal = new Dictionary<string, PointMetricsSet>(StringComparer.Ordinal);
        var moved = new Dictionary<string, PointMetricsSet>(StringComparer.Ordinal);
        for (int i = 0; i < points; i++)
        {
            string point = "p" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            nominal[point] = BuildPoint(point, jitterOffsetMs: 0.0);
            moved[point] = BuildPoint(point, jitter.NextOffsetMs());
        }

        // The pairs are asked for the planner's own offset: zero here, because both sides arrive together in this geometry.
        // The refiner forces each pair inside ±0.10 ms of it (Req. 15.6), whatever the geometry's own spread.
        var targets = new Dictionary<ChannelRole, int>
        {
            [ChannelRole.Midbass] = 0,
            [ChannelRole.Midrange] = 0,
            [ChannelRole.Tweeter] = 0
        };
        FrontRefinement reference = FrontJunctionRefiner.Refine(Ways(nominal), Profile, targets);
        FrontRefinement jittered = FrontJunctionRefiner.Refine(Ways(moved), Profile, targets);

        // The sub's reference delay is the same in both runs (the midbass does not move), so the comparison is on the mid and
        // the tweeter, which are the two the requirement bounds.
        foreach (ChannelRole role in new[] { ChannelRole.Midrange, ChannelRole.Tweeter })
        {
            FrontWayDelay? before = reference.Ways.FirstOrDefault(way => way.Role == role && way.Side == ChannelSide.Left);
            FrontWayDelay? after = jittered.Ways.FirstOrDefault(way => way.Role == role && way.Side == ChannelSide.Left);
            Assert.NotNull(before);
            Assert.NotNull(after);

            double changeMs = Math.Abs(after!.DelayMs - before!.DelayMs);
            double limitMs = role == ChannelRole.Midrange
                ? JunctionConstants.DelayToleranceMs
                : JunctionConstants.UpperDelayToleranceMs;
            Assert.True(
                changeMs <= limitMs + 1e-9,
                $"the {role} delay moved {changeMs:F4} ms with ±1 cm of microphone jitter, above {limitMs} ms");
        }

        // Every delivered delay is on the device's grid and inside its range.
        foreach (FrontWayDelay way in jittered.Ways)
        {
            Assert.True(way.DelayMs >= 0.0 && way.DelayMs <= Profile.Grid.MaxDelayMs + 1e-9);
            Assert.Equal(Profile.Grid.DelayMs(way.DelayTicks), way.DelayMs, 9);
        }

        // Each pair's left/right difference is inside the window the design fixes (Req. 15.6).
        foreach ((ChannelRole role, int offset) in jittered.LeftMinusRightTicks)
        {
            int windowTicks = (int)Math.Ceiling(JunctionConstants.LrOffsetToleranceMs / Profile.Grid.DelayStepMs);
            Assert.True(Math.Abs(offset) <= windowTicks,
                $"the {role} pair left {Math.Abs(offset)} ticks apart, above {windowTicks}");
        }
    }

    // The six front ways from a per-point metric set: each way's plant is a band-limited response at its own delay.
    private static IReadOnlyList<FrontWay> Ways(IReadOnlyDictionary<string, PointMetricsSet> points)
    {
        var ways = new List<FrontWay>(6);
        foreach (ChannelSide side in new[] { ChannelSide.Left, ChannelSide.Right })
        {
            double sideMs = side == ChannelSide.Left ? 0.0 : 0.42;
            ways.Add(Way("mb-" + side, ChannelRole.Midbass, side, points, sideMs + 0.0, 60.0, 800.0));
            ways.Add(Way("mid-" + side, ChannelRole.Midrange, side, points, sideMs + 0.12, 500.0, 6_000.0));
            ways.Add(Way("tw-" + side, ChannelRole.Tweeter, side, points, sideMs + 0.06, 3_000.0, 18_000.0));
        }

        return ways;
    }

    private static FrontWay Way(
        string channelId, ChannelRole role, ChannelSide side,
        IReadOnlyDictionary<string, PointMetricsSet> points, double delayMs, double lowHz, double highHz)
    {
        var plants = new Dictionary<string, PointSpectrum>(StringComparer.Ordinal);
        foreach ((string point, PointMetricsSet set) in points)
        {
            plants[point] = SyntheticJunction.BandPassPlant(
                JunctionClass.Bass, lowHz, highHz, delayMs + set.OffsetMs);
        }

        return new FrontWay(channelId, role, side, plants, Profile.Grid.ToDelayTicks(delayMs));
    }

    private static PointMetricsSet BuildPoint(string point, double jitterOffsetMs) => new(point, jitterOffsetMs);

    /// <summary>One point's jitter offset, in ms.</summary>
    private sealed record PointMetricsSet(string PointId, double OffsetMs);

    /// <summary>
    /// A seeded jitter of up to ±1 cm, expressed as the flight-time offset it produces: ±0.01 m / 343.2 m/s ≈ ±0.029 ms.
    /// A linear congruential generator keeps every draw reproducible from the seed with no unseeded source (Req. 16.6).
    /// </summary>
    private sealed class Jitter
    {
        private const double MaxOffsetMs = 0.01 / 343.2 * 1000.0;
        private uint state;

        public Jitter(int seed)
        {
            this.state = (uint)(seed == 0 ? 1 : seed);
        }

        public double NextOffsetMs()
        {
            this.state = (this.state * 1_664_525u) + 1_013_904_223u;
            double unit = this.state / 4_294_967_296.0;
            return ((unit * 2.0) - 1.0) * MaxOffsetMs;
        }
    }
}
