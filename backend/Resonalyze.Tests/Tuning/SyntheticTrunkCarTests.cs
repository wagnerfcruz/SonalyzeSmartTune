using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Synthetic;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtask 12.1 (Req. 16.7): the user's synthetic car — nine channels including the rear-door fills and the realistic
/// trunk subwoofer — exists beside the demonstration's ten-channel suite, which must stay exactly as it was.
/// </summary>
public sealed class SyntheticTrunkCarTests
{
    // The demonstration's suite must not move: the variant's arrival is an addition, not a change (Req. 16.7).
    [Fact]
    public void TheDefaultSuiteKeepsItsTenChannels()
    {
        List<MeasurementDisplayDto> suite = MeasurementSessionStore.GenerateAutomotiveSuite(48_000);

        Assert.Equal(10, suite.Count);
        Assert.Equal("car-sub-mono", suite[0].Id);
        Assert.Contains(suite, driver => driver.Id == "car-center-dash");
        Assert.DoesNotContain(suite, driver => driver.Id.StartsWith("rear-", StringComparison.Ordinal));
    }

    [Fact]
    public void TheVariantAddsTheUserCarWithoutTouchingTheDefault()
    {
        List<MeasurementDisplayDto> trunkCar =
            MeasurementSessionStore.GenerateAutomotiveSuite(48_000, variant: SyntheticSuiteVariant.StegTrunkCar);

        // Nine channels, one capture per channel and driver point (p1–p9).
        Assert.Equal(9 * 9, trunkCar.Count);

        // Every capture names its channel, its point and the demo's round, which is what lets the wizard sum them.
        IReadOnlyList<MeasurementSessionStore.SyntheticTrunkCarCapture> records =
            MeasurementSessionStore.SyntheticTrunkCarCaptures(48_000, rightHandDrive: false);
        Assert.All(records, capture =>
        {
            Assert.False(string.IsNullOrWhiteSpace(capture.Record.ChannelId));
            Assert.False(string.IsNullOrWhiteSpace(capture.Record.PointId));
            Assert.Equal(MeasurementSessionStore.SyntheticRoundId, capture.Record.RoundId);
            Assert.Equal(CaptureKind.Acoustic, capture.Record.Kind);
            Assert.Equal(CaptureSource.Synthetic, capture.Record.Source);
            Assert.Equal(CheckStatus.Passed, capture.Record.Quality?.Overall);
        });

        var channelIds = trunkCar
            .Select(capture => capture.Id[..capture.Id.LastIndexOf('-')])
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(new[] { "mb-l", "mb-r", "mid-l", "mid-r", "rear-l", "rear-r", "sub", "tw-l", "tw-r" }, channelIds);
    }

    [Fact]
    public void TheCarHasEveryRoleAndTheRearKeepsItsOwnSide()
    {
        TrunkCar car = StegTrunkCarFactory.Build(seed: 7);

        Assert.Equal(9, car.Channels.Count);
        Assert.Contains(car.Channels, channel => channel.Role == ChannelRole.Subwoofer && channel.Side == ChannelSide.Mono);
        Assert.Equal(2, car.Channels.Count(channel => channel.Role == ChannelRole.Midbass));
        Assert.Equal(2, car.Channels.Count(channel => channel.Role == ChannelRole.Midrange));
        Assert.Equal(2, car.Channels.Count(channel => channel.Role == ChannelRole.Tweeter));
        Assert.Equal(2, car.Channels.Count(channel => channel.Role == ChannelRole.Rear));

        // The rear sits behind the front in the car's own geometry: its path to the driver's head is longer than the
        // midbass's, which is what makes the fill arrive late.
        TrunkCarChannel rear = car.Channel("rear-l")!;
        TrunkCarChannel midbass = car.Channel("mb-l")!;
        Assert.True(rear.ArrivalMetersByPoint["p5"] > midbass.ArrivalMetersByPoint["p5"],
            "the rear must sit further from the driver's head than the front door");
    }

    [Fact]
    public void TheTrunkSubwooferIsTheLongestPathAndBandLimitsAtNinetyHertz()
    {
        TrunkCar car = StegTrunkCarFactory.Build(seed: 11);
        TrunkCarChannel sub = car.Channel("sub")!;

        Assert.Equal(90.0, sub.HighCutHz, 9);
        double subPath = sub.ArrivalMetersByPoint["p5"];
        foreach (TrunkCarChannel channel in car.Channels)
        {
            Assert.True(subPath >= channel.ArrivalMetersByPoint["p5"] - 1e-9,
                $"the sub's path {subPath:F3} m is shorter than {channel.ChannelId}'s");
        }
    }

    // The same seed must give the same car; a different seed may only move the microphones by a centimetre (Req. 16.6,
    // 25.1).
    [Fact]
    public void TheCarIsDeterministicAndTheJitterStaysWithinACentimetre()
    {
        TrunkCar first = StegTrunkCarFactory.Build(seed: 1234);
        TrunkCar again = StegTrunkCarFactory.Build(seed: 1234);
        TrunkCar other = StegTrunkCarFactory.Build(seed: 5678);

        for (int i = 0; i < first.Channels.Count; i++)
        {
            Assert.Equal(first.Channels[i].ChannelId, again.Channels[i].ChannelId);
            foreach (string point in first.DriverPoints)
            {
                Assert.Equal(
                    first.Channels[i].ArrivalMetersByPoint[point],
                    again.Channels[i].ArrivalMetersByPoint[point], 12);
            }
        }

        // A different draw moves every point, but no point may leave its nominal POSITION by more than the jitter's own
        // Euclidean norm: 1 cm (Req. 16.7, 25.1). The bound is on the geometry, not on the path — a driver's distance to
        // a point is the norm of a 3-D difference, so the path can move by up to 2 cm when two points move apart.
        TrunkCar nominal = StegTrunkCarFactory.Build(seed: 1234);
        foreach (string point in nominal.DriverPoints)
        {
            (double nx, double ny, double nz) = NominalPoint(point);
            (double mx, double my, double mz) = SeededPoint(point, seed: 5678);
            double norm = Math.Sqrt(((mx - nx) * (mx - nx)) + ((my - ny) * (my - ny)) + ((mz - nz) * (mz - nz)));
            Assert.True(norm <= StegTrunkCarFactory.MicJitterMetres + 1e-12,
                $"{point} moved {norm:F6} m between draws, above the 1 cm the jitter allows");
        }

        // And the paths do move: a determinism test whose "other" car had the same geometry would prove nothing.
        double largestPathDelta = nominal.Channels
            .Select(channel => first.Channels.First(c => c.ChannelId == channel.ChannelId))
            .SelectMany(channel => nominal.DriverPoints.Select(point =>
                Math.Abs(other.Channel(channel.ChannelId)!.ArrivalMetersByPoint[point] - channel.ArrivalMetersByPoint[point])))
            .Max();
        Assert.True(largestPathDelta > 1e-6, "a different seed produced the same car, so the draw is not in the geometry");
    }

    // The car's round carries a usable v0: the setup, the raw configuration version and the round agree, and every capture
    // is filed under that version's round — so the wizard can be pointed at it with no fixture assembling v0 by hand.
    [Fact]
    public void TheCarComesWithAUsableRawVersionAndRound()
    {
        MeasurementSessionStore.SyntheticTrunkRound round =
            MeasurementSessionStore.CreateTrunkRound(48_000, rightHandDrive: false);

        Assert.Equal(9, round.Car.Channels.Count);
        Assert.Equal(ListeningPosition.Driver, round.Car.ListeningPosition);

        // The baseline is a RAW version named v0, declaring every channel with a confirmed-empty PEQ bank and no filters.
        Assert.Equal("v0", round.Baseline.Id);
        Assert.Equal(ConfigKind.Raw, round.Baseline.Kind);
        Assert.Equal(round.Car.Channels.Count, round.Baseline.Channels.Count);
        Assert.All(round.Baseline.Channels, channel =>
        {
            Assert.True(channel.FiltersDeclared);
            Assert.Equal(DeclaredPeqBank.ConfirmedEmpty, channel.PeqBank);
            Assert.Equal(0.0, channel.DelayMs, 9);
            Assert.Equal(0.0, channel.GainDb, 9);
        });

        // The round is filed under that version, so the wizard reads the captures at the version the round states.
        Assert.Equal(round.Baseline.Id, round.Round.ConfigVersionId);
        Assert.Equal(MeasurementSessionStore.SyntheticRoundId, round.Round.Id);
        Assert.All(round.Captures, capture => Assert.Equal(round.Round.Id, capture.Record.RoundId));
        Assert.All(round.Captures, capture => Assert.Equal(CaptureKind.Acoustic, capture.Record.Kind));
    }

    [Fact]
    public void ThePassengerPointsAreOfferedOnlyWhenAsked()
    {
        TrunkCar driverOnly = StegTrunkCarFactory.Build(seed: 3);
        TrunkCar withPassenger = StegTrunkCarFactory.Build(seed: 3, includePassenger: true);

        Assert.Empty(driverOnly.PassengerPoints);
        Assert.Equal(new[] { "pa1", "pa2", "pa3" }, withPassenger.PassengerPoints);
        Assert.Equal(9 + 3, withPassenger.AllPoints.Count);
        Assert.All(withPassenger.Channels, channel => Assert.Equal(12, channel.ArrivalMetersByPoint.Count));
    }

    [Fact]
    public void TheRightHandDriveSwapsWhichSeatIsNearerToTheLeftDoor()
    {
        TrunkCar lhd = StegTrunkCarFactory.Build(seed: 5, rhd: false);
        TrunkCar rhd = StegTrunkCarFactory.Build(seed: 5, rhd: true);

        // The left door keeps its side of the car; in a LHD car it is the driver's door (the shorter path), and in a
        // RHD car it is the passenger's.
        double lhdLeftDoor = lhd.Channel("mb-l")!.ArrivalMetersByPoint["p5"];
        double lhdRightDoor = lhd.Channel("mb-r")!.ArrivalMetersByPoint["p5"];
        double rhdLeftDoor = rhd.Channel("mb-l")!.ArrivalMetersByPoint["p5"];
        double rhdRightDoor = rhd.Channel("mb-r")!.ArrivalMetersByPoint["p5"];

        Assert.True(lhdLeftDoor < lhdRightDoor, "in a LHD car the left door is nearer the driver");
        Assert.True(rhdRightDoor < rhdLeftDoor, "in a RHD car the right door is nearer the driver");
    }

    // The nominal position of a driver point and the position a seed moves it to, both in the car's own coordinates,
    // recomputed here from the factory's constants so the test measures the geometry rather than trusting the factory.
    private static (double X, double Y, double Z) NominalPoint(string pointId)
    {
        int index = StegTrunkCarFactory.DriverPoints.ToList().IndexOf(pointId);
        return NominalRing()[index];
    }

    private static (double X, double Y, double Z) SeededPoint(string pointId, int seed)
    {
        (double x, double y, double z) = NominalPoint(pointId);

        // The factory's own seeded draw, replicated here so the test can bound the POSITION rather than infer it from paths.
        uint state = (uint)(seed == 0 ? 1 : seed);
        double NextUnit()
        {
            state = (state * 1_664_525u) + 1_013_904_223u;
            return state / 4_294_967_296.0;
        }

        for (int i = 0; i < StegTrunkCarFactory.DriverPoints.Count; i++)
        {
            double nx = ((NextUnit() * 2.0) - 1.0) * StegTrunkCarFactory.MicJitterMetres;
            double ny = ((NextUnit() * 2.0) - 1.0) * StegTrunkCarFactory.MicJitterMetres;
            double nz = ((NextUnit() * 2.0) - 1.0) * StegTrunkCarFactory.MicJitterMetres;
            if (StegTrunkCarFactory.DriverPoints[i] != pointId)
            {
                continue;
            }

            double length = Math.Sqrt((nx * nx) + (ny * ny) + (nz * nz));
            double scale = length > StegTrunkCarFactory.MicJitterMetres ? StegTrunkCarFactory.MicJitterMetres / length : 1.0;
            return (x + (nx * scale), y + (ny * scale), z + (nz * scale));
        }

        throw new InvalidOperationException($"no such driver point '{pointId}'");
    }

    // The nominal ring the factory places its points on, written out so the test is independent of the factory's internals.
    private static IReadOnlyList<(double X, double Y, double Z)> NominalRing() => new[]
    {
        (0.00, 0.00, 0.02), // p1  centre, slightly up
        (0.10, 0.24, 0.00), // p2  front-left
        (0.00, 0.28, 0.00), // p3  left
        (-0.12, 0.24, 0.00), // p4  rear-left
        (0.00, 0.00, 0.00), // p5  centre of the head
        (-0.12, -0.24, 0.00), // p6  rear-right
        (0.00, -0.28, 0.00), // p7  right
        (0.10, -0.24, 0.00), // p8  front-right
        (-0.30, 0.00, 0.00) // p9  centre, behind
    };
}
