using System.Globalization;
using FsCheck.Xunit;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Synthetic;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Property 28 (Req. 16.4, 25.1): with the microphone points jittered by up to ±1 cm, the delay the front refiner
/// recommends relative to the subwoofer changes by at most 0.10 ms, and the recommended delays of the midrange and the
/// tweeter change by at most 0.02 ms, relative to the solution without jitter.
/// </summary>
/// <remarks>
/// The car is a real three-dimensional geometry: six front drivers at the car's own positions and five microphone points
/// around the head. Every way's plant carries the straight-line flight time from its driver to its point, recomputed
/// INDIVIDUALLY after the jitter, so the property moves the geometry the way a re-measurement does — never a shared scalar
/// applied to every way at once. The seed is the alignment the studio would find at p5 (design C4), re-derived from EACH
/// car's own p5 exactly as the pipeline does, and the refiner is run as the pipeline runs it: a mid per side against its
/// own midbass, a tweeter per side against its own mid. The reference is the un-jittered car; the only thing the property
/// varies is the geometry, which is what Req. 16.4 says must not move the answer.
///
/// Both bounds are read RELATIVE to the front's own zero, which is where Req. 16.4 puts them: 0.10 ms for the front
/// against the sub, and 0.02 ms for the midrange and the tweeter against the midbass. An absolute reading cannot hold:
/// 1 cm is 0.029 ms of flight time, so the seed itself moves more than 0.02 ms before the refiner tunes anything, and a
/// test that replayed one seed on both cars would pass while never measuring the jitter at all.
/// </remarks>
public sealed class FrontRefinerPropertyTests
{
    private static readonly DeviceProfile Profile = DeviceProfile.FromPreset("steg-ss-dsp12");

    private const double SpeedOfSoundMetersPerSecond = 343.2;

    // The car's front drivers, in metres: x forward, y to the car's left, z up, about one head's rest point.
    private static readonly (string ChannelId, ChannelRole Role, ChannelSide Side, double X, double Y, double Z)[] Drivers =
    {
        ("mb-l", ChannelRole.Midbass, ChannelSide.Left, 0.25, 0.82, 0.30),
        ("mb-r", ChannelRole.Midbass, ChannelSide.Right, 0.25, -0.82, 0.30),
        ("mid-l", ChannelRole.Midrange, ChannelSide.Left, 0.42, 0.80, 0.72),
        ("mid-r", ChannelRole.Midrange, ChannelSide.Right, 0.42, -0.80, 0.72),
        ("tw-l", ChannelRole.Tweeter, ChannelSide.Left, 0.45, 0.78, 0.78),
        ("tw-r", ChannelRole.Tweeter, ChannelSide.Right, 0.45, -0.78, 0.78)
    };

    // The trunk subwoofer: the longest path, which is why it becomes the zero of the sheet.
    private static readonly (double X, double Y, double Z) Subwoofer = (-2.45, 0.00, 0.30);

    // The microphone ring about the driver's head; the first five are p1–p5 (Req. 16.7).
    private static readonly (string PointId, double X, double Y, double Z)[] Ring =
    {
        ("p1", 0.00, 0.00, 0.02),
        ("p2", 0.10, 0.24, 0.00),
        ("p3", 0.00, 0.28, 0.00),
        ("p4", -0.12, 0.24, 0.00),
        ("p5", 0.00, 0.00, 0.00)
    };

    // Feature: car-audio-alignment-wizard, Property 28: Repetibilidade sob jitter
    // **Validates: Requirements 16.4, 25.1**
    [Property(MaxTest = 100)]
    public void TheRefinedDelaysDoNotMoveByMoreThanTheJitterTolerance(int seed)
    {
        var jitter = new MicJitter(seed);

        // The nominal car and the same car with every microphone moved by up to ±1 cm.
        IReadOnlyDictionary<string, (double X, double Y, double Z)> nominal = MicPositions(jitter, move: false);
        IReadOnlyDictionary<string, (double X, double Y, double Z)> moved = MicPositions(jitter, move: true);

        IReadOnlyList<FrontWay> referenceWays = Ways(nominal);
        IReadOnlyList<FrontWay> jitteredWays = Ways(moved);

        // The seed is the studio's p5 alignment, which the pipeline hands the refiner (design C4). It is read from EACH car's
        // own p5: the pipeline re-derives it from the measurements of the round it is solving, so handing the moved car the
        // reference's seed would compare two refinements of different seeds and hide the very move the property bounds.
        IReadOnlyDictionary<string, int> nominalSeeds = SeedTicks(nominal);
        IReadOnlyDictionary<string, int> movedSeeds = SeedTicks(moved);

        FrontRefinement reference = FrontJunctionRefiner.Refine(
            WithSeeds(referenceWays, nominalSeeds), Profile);
        FrontRefinement jittered = FrontJunctionRefiner.Refine(
            WithSeeds(jitteredWays, movedSeeds), Profile);

        // Req. 16.4 bounds TWO things, and they are the two the refiner itself controls: the FRONT relative to the sub moves
        // at most 0.10 ms, and each of the midrange and the tweeter moves at most 0.02 ms. The second figure is a bound
        // WITHIN the front, not an absolute one: 1 cm of microphone travel is 0.029 ms of flight time all by itself, so an
        // absolute 0.02 ms bound would be physically unreachable by any engine that honours the measurement — the old test
        // passed only because it replayed the reference's seed on the moved car, which hid the measurement entirely.
        // The relative reading is also the one the design states: 0.10 ms is the junction reach below 1 kHz and 0.02 ms
        // above it, exactly the two rulers the refiner searches with.
        double SubReference(FrontRefinement refinement, ChannelSide side) =>
            refinement.Ways.Single(way => way.Role == ChannelRole.Midbass && way.Side == side).DelayMs;

        double RelativeToMidbass(FrontRefinement refinement, ChannelRole role, ChannelSide side) =>
            refinement.Ways.Single(way => way.Role == role && way.Side == side).DelayMs - SubReference(refinement, side);

        foreach (ChannelSide side in new[] { ChannelSide.Left, ChannelSide.Right })
        {
            // The front's own delay against the sub: the midbass is the zero the rest of the front is measured from, so its
            // seed's move IS the front's move against the sub. 0.10 ms is the whole tolerance Req. 16.4 grants it.
            double frontShiftMs = Math.Abs(SubReference(jittered, side) - SubReference(reference, side));
            Assert.True(frontShiftMs <= JunctionConstants.DelayToleranceMs + 1e-9,
                Invariant($"the front ({side}) moved {frontShiftMs:F4} ms against the sub, above {JunctionConstants.DelayToleranceMs} ms"));

            foreach (ChannelRole role in new[] { ChannelRole.Midrange, ChannelRole.Tweeter })
            {
                double changeMs = Math.Abs(
                    RelativeToMidbass(jittered, role, side) - RelativeToMidbass(reference, role, side));
                Assert.True(changeMs <= JunctionConstants.UpperDelayToleranceMs + 1e-9,
                    Invariant($"the {role} ({side}) moved {changeMs:F4} ms against the midbass with ±1 cm of microphone jitter, above {JunctionConstants.UpperDelayToleranceMs} ms"));
            }
        }

        // Every delivered delay is on the device's grid and inside its range.
        foreach (FrontWayDelay way in jittered.Ways)
        {
            Assert.True(way.DelayMs >= 0.0 && way.DelayMs <= Profile.Grid.MaxDelayMs + 1e-9);
            Assert.Equal(Profile.Grid.DelayMs(way.DelayTicks), way.DelayMs, 9);
        }

        // The midbass pair does not move OFF ITS SEED: the studio already centred the front on it and the refiner only refines
        // the ways ABOVE it. The seed itself is re-derived from each car's own p5, so it may follow the geometry by the
        // 0.10 ms Req. 16.4 allows the front relative to the sub — what must not happen is the midbass being dragged away
        // from its own seed, which would make the mid's and the tweeter's bound meaningless.
        foreach (ChannelSide side in new[] { ChannelSide.Left, ChannelSide.Right })
        {
            FrontWayDelay? before = reference.Ways.FirstOrDefault(way => way.Role == ChannelRole.Midbass && way.Side == side);
            FrontWayDelay? after = jittered.Ways.FirstOrDefault(way => way.Role == ChannelRole.Midbass && way.Side == side);
            Assert.NotNull(before);
            Assert.NotNull(after);

            Assert.Equal(nominalSeeds[before!.ChannelId], before.DelayTicks);
            Assert.Equal(movedSeeds[after!.ChannelId], after.DelayTicks);

            // And the seed's own move stays inside the front-vs-sub tolerance (Req. 16.4).
            double seedMoveMs = Math.Abs(after.DelayMs - before.DelayMs);
            Assert.True(seedMoveMs <= JunctionConstants.DelayToleranceMs + 1e-9,
                Invariant($"the midbass ({side}) seed moved {seedMoveMs:F4} ms with ±1 cm of jitter, above {JunctionConstants.DelayToleranceMs} ms"));
        }
    }

    /// <summary>
    /// The front's coherence with the sub under the same jitter: the refined front's own spread at p5 against the sub's
    /// arrival does not move, and every pair's L−R difference stays inside the design's ±0.10 ms window (Req. 15.6).
    /// </summary>
    // Feature: car-audio-alignment-wizard, Property 28: Repetibilidade sob jitter
    // **Validates: Requirements 16.4, 25.1**
    [Property(MaxTest = 100)]
    public void TheFrontStaysCoherentWithTheSubAndThePairsStayInsideTheWindow(int seed)
    {
        var jitter = new MicJitter(seed);
        IReadOnlyDictionary<string, (double X, double Y, double Z)> moved = MicPositions(jitter, move: true);

        IReadOnlyDictionary<string, int> seedTicks = SeedTicks(moved);

        // The planner asks the refiner for the L−R difference its own arrivals imply; here that request is the one the
        // arrival geometry itself states, so the projection has something real to enforce.
        var targets = new Dictionary<ChannelRole, int>();
        foreach (ChannelRole role in new[] { ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter })
        {
            double leftArrival = ArrivalMs(moved, "p5", DriverOf(role, ChannelSide.Left));
            double rightArrival = ArrivalMs(moved, "p5", DriverOf(role, ChannelSide.Right));
            targets[role] = Profile.Grid.ToDelayTicks(leftArrival - rightArrival);
        }

        FrontRefinement refined = FrontJunctionRefiner.Refine(
            WithSeeds(Ways(moved), seedTicks), Profile, targets);

        int windowTicks = (int)Math.Ceiling(JunctionConstants.LrOffsetToleranceMs / Profile.Grid.DelayStepMs);
        foreach ((ChannelRole role, int offset) in refined.LeftMinusRightTicks)
        {
            // The delivered offset is what the user hears, so it must sit within the window around the arrival difference.
            double residualMs = Math.Abs(Profile.Grid.DelayMs(offset) - Profile.Grid.DelayMs(targets[role]));
            Assert.True(residualMs <= JunctionConstants.LrOffsetToleranceMs + 1e-9,
                Invariant($"the {role} pair ended {residualMs:F4} ms from the arrivals' own offset, above {JunctionConstants.LrOffsetToleranceMs:F2} ms"));
            Assert.True(Math.Abs(offset) <= Profile.Grid.MaxDelayTicks);
        }

        // The delivered offset is delay_L − delay_R of the sheet, checked against the rows themselves.
        foreach (ChannelRole role in new[] { ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter })
        {
            FrontWayDelay? left = refined.Ways.FirstOrDefault(way => way.Role == role && way.Side == ChannelSide.Left);
            FrontWayDelay? right = refined.Ways.FirstOrDefault(way => way.Role == role && way.Side == ChannelSide.Right);
            Assert.NotNull(left);
            Assert.NotNull(right);
            Assert.Equal(left!.DelayTicks - right!.DelayTicks, refined.LeftMinusRightTicks[role]);
        }
    }

    /// <summary>
    /// The offset request the planner can state: a pair that starts with L = 0 and R = 0 and is asked for a positive
    /// L−R difference of +40 ticks ends with L = 40 and R = 0 (Req. 15.6) — the projection moves the left output, never
    /// inventing a negative delay on the right.
    /// </summary>
    [Fact]
    public void APositiveOffsetRequestedFromBothZeroTicksMovesTheLeftOutput()
    {
        // The microphone ring on the car's centre plane: with the drivers mirrored only in y, every left driver is exactly
        // as far from every point as its right twin. The refinement is then identical on both sides and cannot create an
        // offset by itself, so the projection is the only thing that can — which is what this test is about.
        IReadOnlyDictionary<string, (double X, double Y, double Z)> positions = CentredMicPositions();
        var seeds = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach ((string channelId, _, _, _, _, _) in Drivers)
        {
            seeds[channelId] = 0;
        }

        const int requestedTicks = 40;
        var targets = new Dictionary<ChannelRole, int>
        {
            [ChannelRole.Midbass] = requestedTicks,
            [ChannelRole.Midrange] = requestedTicks,
            [ChannelRole.Tweeter] = requestedTicks
        };

        // The reach is set to zero so the search cannot move a way off its seed: the pair really starts at L = 0, R = 0,
        // which is the state the brief states, and the projection is then the ONLY stage that can create the offset. This
        // uses the production options record and the production projection; it isolates the stage rather than weakening it.
        FrontRefinement refined = FrontJunctionRefiner.Refine(
            WithSeeds(Ways(positions), seeds), Profile, targets,
            new FrontRefineOptions(MidReachMs: 0.0, TweeterReachMs: 0.0));

        foreach (ChannelRole role in new[] { ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter })
        {
            int offset = refined.LeftMinusRightTicks[role];
            Assert.Equal(requestedTicks, offset);

            FrontWayDelay left = refined.Ways.Single(way => way.Role == role && way.Side == ChannelSide.Left);
            FrontWayDelay right = refined.Ways.Single(way => way.Role == role && way.Side == ChannelSide.Right);
            Assert.Equal(requestedTicks, left.DelayTicks);
            Assert.Equal(0, right.DelayTicks);
        }

        // No pair is reported as unavailable: the projection reached the requested offset exactly, inside the window.
        Assert.DoesNotContain(refined.Warnings, warning => warning.Code == FrontJunctionRefiner.OffsetsUnavailableCode);
    }

    /// <summary>
    /// A coarse grid at a high crossing must NOT disable the lobe confinement (Req. 16.4, 25.1). Half a period at 4 kHz is
    /// 0.125 ms, which a 0.20 ms delay step cannot express: the TICK COUNT of half a period floors to zero. A guard that
    /// only confined the search when that count was positive would reopen the whole ±1 ms reach exactly there — and since
    /// 0.20 ms is four fifths of a period, the reopened search has other lobes to land on. That is the cycle slip the
    /// confinement exists to prevent.
    /// </summary>
    [Fact]
    public void ACoarseGridAtFourKilohertzCannotJumpACycle()
    {
        DeviceProfile coarse = Profile.WithUserValue(DeviceFactKeys.DelayStepMs, 0.20);
        Assert.Equal(0.20, coarse.Grid.DelayStepMs, 9);

        const double crossingHz = 4_000.0;
        const double halfPeriodMs = 500.0 / crossingHz;

        // The tweeter sits 0.10 ms EARLY against the mid: the pair's best alignment is +0.10 ms of tweeter delay, inside the
        // seed's own lobe (0.10 < 0.125 ms). Only the tweeter's search can move: the midbass's reach is zero and the mid is
        // the tweeter's own lower way.
        FrontWay midbass = new(
            "mb-l", ChannelRole.Midbass, ChannelSide.Left,
            Plants(JunctionClass.MidbassMid, lowHz: 55.0, highHz: 650.0, delayMs: 0.0), SeedDelayTicks: 0);
        FrontWay mid = new(
            "mid-l", ChannelRole.Midrange, ChannelSide.Left,
            Plants(JunctionClass.MidTweeter, lowHz: 400.0, highHz: crossingHz, delayMs: 0.0), SeedDelayTicks: 0);
        FrontWay tweeter = new(
            "tw-l", ChannelRole.Tweeter, ChannelSide.Left,
            Plants(JunctionClass.MidTweeter, lowHz: crossingHz, highHz: 19_500.0, delayMs: -0.10), SeedDelayTicks: 0);

        FrontRefinement refined = FrontJunctionRefiner.Refine(
            [midbass, mid, tweeter], coarse, targetOffsets: null,
            new FrontRefineOptions(MidReachMs: 0.0, TweeterReachMs: 1.0));

        FrontWayDelay way = Assert.Single(refined.Ways, candidate => candidate.Role == ChannelRole.Tweeter);

        // On a 0.20 ms grid the only dialable delay inside ±0.125 ms of the seed is the seed itself, so 0 ms is what the
        // refiner must deliver. Without the confinement it walks the whole ±1 ms and lands on 0.20/0.40 ms — another lobe.
        Assert.True(Math.Abs(way.DelayMs) <= halfPeriodMs + 1e-12,
            Invariant($"the tweeter moved to {way.DelayMs:F2} ms, past the {halfPeriodMs:F3} ms half period of the crossing"));
        Assert.Equal(0, way.DelayTicks);

        // The refinement is not inert: on a grid fine enough to hold the lobe, the same seed moves the tweeter to the
        // alignment the crossing's own ruler prefers — still inside the half period, never onto another lobe.
        FrontRefinement fine = FrontJunctionRefiner.Refine(
            [midbass, mid, tweeter], Profile, targetOffsets: null,
            new FrontRefineOptions(MidReachMs: 0.0, TweeterReachMs: 1.0));
        FrontWayDelay fineWay = Assert.Single(fine.Ways, candidate => candidate.Role == ChannelRole.Tweeter);
        Assert.True(fineWay.DelayMs > 0.0,
            Invariant($"on the fine grid the tweeter stayed at {fineWay.DelayMs:F3} ms instead of following its lobe"));
        Assert.True(fineWay.DelayMs <= halfPeriodMs + 1e-12,
            Invariant($"on the fine grid the tweeter went to {fineWay.DelayMs:F3} ms, past the {halfPeriodMs:F3} ms half period"));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Geometry
    // ---------------------------------------------------------------------------------------------------------------

    // The microphone positions: the ring about the driver's head, and, when the draw says so, each moved by a seeded
    // displacement whose EUCLIDEAN norm is at most 1 cm (Req. 16.7, 25.1).
    private static IReadOnlyDictionary<string, (double X, double Y, double Z)> MicPositions(MicJitter jitter, bool move)
    {
        var positions = new Dictionary<string, (double X, double Y, double Z)>(Ring.Length, StringComparer.Ordinal);
        foreach ((string pointId, double x, double y, double z) in Ring)
        {
            (double dx, double dy, double dz) = move ? jitter.Next() : (0.0, 0.0, 0.0);
            if (move)
            {
                double norm = Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
                Assert.True(norm <= StegTrunkCarFactory.MicJitterMetres + 1e-12,
                    Invariant($"the draw moved {pointId} by {norm:F4} m, above the 1 cm the property allows"));
            }

            positions[pointId] = (x + dx, y + dy, z + dz);
        }

        return positions;
    }

    // Every point on the centre line (y = 0), so each left driver mirrors its right twin exactly and the two sides read
    // the same geometry. Used by the projection test, whose claim is about the projection and nothing else.
    private static IReadOnlyDictionary<string, (double X, double Y, double Z)> CentredMicPositions()
    {
        var positions = new Dictionary<string, (double X, double Y, double Z)>(Ring.Length, StringComparer.Ordinal);
        foreach ((string pointId, double x, _, double z) in Ring)
        {
            positions[pointId] = (x, 0.0, z);
        }

        return positions;
    }

    private static (double X, double Y, double Z) DriverOf(ChannelRole role, ChannelSide side) =>
        Drivers.First(driver => driver.Role == role && driver.Side == side) is var (_, _, _, x, y, z)
            ? (x, y, z)
            : throw new InvalidOperationException($"no {role} on the {side}");

    // The straight-line flight time from a driver to a point, in ms: the path recomputed individually for this geometry.
    private static double ArrivalMs(
        IReadOnlyDictionary<string, (double X, double Y, double Z)> mics, string pointId,
        (double X, double Y, double Z) driver)
    {
        (double mx, double my, double mz) = mics[pointId];
        double dx = mx - driver.X;
        double dy = my - driver.Y;
        double dz = mz - driver.Z;
        return Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz)) / SpeedOfSoundMetersPerSecond * 1000.0;
    }

    // The sheet's seed: the studio's p5 alignment, which sets the sub to zero and every front way to its own flight-time
    // difference from the sub at p5 (design C4: sub at 0 ms, the front carrying the offset).
    private static IReadOnlyDictionary<string, int> SeedTicks(IReadOnlyDictionary<string, (double X, double Y, double Z)> mics)
    {
        double subArrival = ArrivalMs(mics, "p5", Subwoofer);
        var seeds = new Dictionary<string, int>(Drivers.Length, StringComparer.Ordinal);
        foreach ((string channelId, _, _, double x, double y, double z) in Drivers)
        {
            double arrival = ArrivalMs(mics, "p5", (x, y, z));
            seeds[channelId] = Profile.Grid.ToDelayTicks(subArrival - arrival);
        }

        return seeds;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The six front ways, each on its junction's own grid
    // ---------------------------------------------------------------------------------------------------------------

    private static IReadOnlyList<FrontWay> Ways(IReadOnlyDictionary<string, (double X, double Y, double Z)> mics)
    {
        var ways = new List<FrontWay>(Drivers.Length);
        foreach ((string channelId, ChannelRole role, ChannelSide side, double x, double y, double z) in Drivers)
        {
            // Each way carries two plant sets: the one its own junction reads it on, and — for the mid, which sits under
            // the tweeter — the one the tweeter's junction reads it on. Getting these classes right is the point: a mid
            // read on the bass grid and a tweeter read on the bass grid never meet, and a property that accepted that
            // would pass without exercising the refiner at all.
            JunctionClass own = role == ChannelRole.Tweeter ? JunctionClass.MidTweeter : JunctionClass.MidbassMid;
            var ownPlants = Plants(mics, own, role, x, y, z);
            var tweeterPlants = role == ChannelRole.Midrange ? Plants(mics, JunctionClass.MidTweeter, role, x, y, z) : null;

            ways.Add(new FrontWay(channelId, role, side, ownPlants, 0, tweeterPlants));
        }

        return ways;
    }

    // One way's plant per point on a junction's grid: a band-pass at the role's own acoustic band, delayed by the flight
    // time from its driver to that point.
    private static IReadOnlyDictionary<string, PointSpectrum> Plants(
        IReadOnlyDictionary<string, (double X, double Y, double Z)> mics, JunctionClass junction,
        ChannelRole role, double x, double y, double z)
    {
        var (lowHz, highHz) = BandOf(role);
        var plants = new Dictionary<string, PointSpectrum>(mics.Count, StringComparer.Ordinal);
        foreach ((string pointId, _, _, _) in Ring)
        {
            double arrivalMs = ArrivalMs(mics, pointId, (x, y, z));
            plants[pointId] = SyntheticJunction.BandPassPlant(junction, lowHz, highHz, arrivalMs);
        }

        return plants;
    }

    // The acoustic band each front role is modelled with, from the car's own drivers (Req. 16.7).
    private static (double LowHz, double HighHz) BandOf(ChannelRole role) => role switch
    {
        ChannelRole.Midbass => (55.0, 650.0),
        ChannelRole.Midrange => (220.0, 5_200.0),
        _ => (1_800.0, 19_500.0)
    };

    // A way's plant at every microphone point of a junction's grid, delayed by ONE fixed flight time: the geometry-free
    // form the cycle-slip test needs, where the only thing under test is how far the search is allowed to move.
    private static IReadOnlyDictionary<string, PointSpectrum> Plants(
        JunctionClass junction, double lowHz, double highHz, double delayMs)
    {
        var plants = new Dictionary<string, PointSpectrum>(Ring.Length, StringComparer.Ordinal);
        foreach ((string pointId, _, _, _) in Ring)
        {
            plants[pointId] = SyntheticJunction.BandPassPlant(junction, lowHz, highHz, delayMs);
        }

        return plants;
    }

    // A failure message formatted with the invariant culture, so a locale that writes 0,10 instead of 0.10 never changes
    // what a broken property reports — and never breaks the formatting itself.
    private static string Invariant(FormattableString message) => message.ToString(CultureInfo.InvariantCulture);

    private static IReadOnlyList<FrontWay> WithSeeds(
        IReadOnlyList<FrontWay> ways, IReadOnlyDictionary<string, int> seeds) =>
        Array.AsReadOnly(ways.Select(way => way with { SeedDelayTicks = seeds[way.ChannelId] }).ToArray());

    /// <summary>
    /// A seeded displacement of up to ±1 cm, expressed as the three coordinates it moves the point by, with the Euclidean
    /// norm capped at 1 cm — a linear congruential generator keeps every draw reproducible from the seed with no unseeded
    /// source (Req. 16.6). The cap is the same one <see cref="StegTrunkCarFactory"/> applies to its own microphones.
    /// </summary>
    private sealed class MicJitter
    {
        private uint state;

        public MicJitter(int seed)
        {
            this.state = (uint)(seed == 0 ? 1 : seed);
        }

        public (double Dx, double Dy, double Dz) Next()
        {
            double x = ((NextUnit() * 2.0) - 1.0) * StegTrunkCarFactory.MicJitterMetres;
            double y = ((NextUnit() * 2.0) - 1.0) * StegTrunkCarFactory.MicJitterMetres;
            double z = ((NextUnit() * 2.0) - 1.0) * StegTrunkCarFactory.MicJitterMetres;
            double length = Math.Sqrt((x * x) + (y * y) + (z * z));
            double scale = length > StegTrunkCarFactory.MicJitterMetres ? StegTrunkCarFactory.MicJitterMetres / length : 1.0;
            return (x * scale, y * scale, z * scale);
        }

        private double NextUnit()
        {
            this.state = (this.state * 1_664_525u) + 1_013_904_223u;
            return this.state / 4_294_967_296.0;
        }
    }
}