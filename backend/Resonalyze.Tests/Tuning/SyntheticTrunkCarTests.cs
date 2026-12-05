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

        // Every point's jitter, read straight off the geometry the factory EMITTED: the distance between the position the
        // car really uses and the nominal spot the factory placed the point on before the draw. Requiring both hands shows
        // the car's jitter is real AND bounded — either half alone would pass on a factory that ignored the seed.
        Assert.NotNull(other.MicPositionMeters);
        Assert.NotNull(other.NominalMicPositionMeters);
        foreach (string point in other.AllPoints)
        {
            double jitterNorm = Distance(
                other.MicPositionMeters![point], other.NominalMicPositionMeters![point]);
            Assert.True(jitterNorm <= StegTrunkCarFactory.MicJitterMetres + 1e-12,
                $"{point} sits {jitterNorm:F6} m from its nominal spot, above the 1 cm the jitter allows");
        }

        // The jitter DOES move the points: if every point sat exactly on its nominal spot the bound above would be vacuous.
        double totalJitter = other.AllPoints
            .Sum(point => Distance(other.MicPositionMeters![point], other.NominalMicPositionMeters![point]));
        Assert.True(totalJitter > 0.01, $"the whole car moved only {totalJitter:F6} m in total, so the draw is not real");

        // p1 specifically: it is displaced from its nominal spot (0, +0.37, +0.02 — the driver's head, centre-left of a LHD
        // car) and stays inside the cap, both read from the emitted coordinates rather than reconstructed here.
        var nominalP1 = (X: 0.00, Y: 0.37, Z: 0.02);
        (double px, double py, double pz) = other.MicPositionMeters!["p1"];
        Assert.Equal(nominalP1.X, other.NominalMicPositionMeters!["p1"].X, 12);
        Assert.Equal(nominalP1.Y, other.NominalMicPositionMeters!["p1"].Y, 12);
        Assert.Equal(nominalP1.Z, other.NominalMicPositionMeters!["p1"].Z, 12);
        double p1Offset = Distance(other.MicPositionMeters!["p1"], nominalP1);
        Assert.True(p1Offset > 0.0, "p1 was not moved at all, so the seeded jitter never reached the geometry");
        Assert.True(p1Offset <= StegTrunkCarFactory.MicJitterMetres + 1e-12,
            $"p1 sits {p1Offset:F6} m from its nominal spot, above the 1 cm the jitter allows");

        // p1 is also exactly as far from a driver as the emitted position says: the path and the geometry are one story, so
        // a factory that jittered the microphone and then read paths off the nominal ring could not pass this.
        TrunkCarChannel midbass = other.Channel("mb-l")!;
        double expectedPath = Math.Sqrt(
            ((px - 0.25) * (px - 0.25)) + ((py - 0.82) * (py - 0.82)) + ((pz - 0.30) * (pz - 0.30)));
        Assert.Equal(expectedPath, midbass.ArrivalMetersByPoint["p1"], 12);

        // Two draws differ: with every point re-drawn independently, requiring the same position twice would be a factory
        // that ignored the seed.
        double largestDrawDelta = other.AllPoints
            .Max(point => Distance(other.MicPositionMeters![point], first.MicPositionMeters![point]));
        Assert.True(largestDrawDelta > 1e-6, "two seeds produced the same microphone positions, so the draw is not seeded");

        // And the paths do move: a determinism test whose "other" car had the same geometry would prove nothing.
        double largestPathDelta = first.Channels
            .Select(channel => first.Channels.First(c => c.ChannelId == channel.ChannelId))
            .SelectMany(channel => first.DriverPoints.Select(point =>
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


    // The straight-line distance between two points in the car's own coordinates.
    private static double Distance(
        (double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
        Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)) + ((a.Z - b.Z) * (a.Z - b.Z)));
}
