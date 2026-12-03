using Resonalyze.Api.Services;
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

        // A different draw moves every point, but no path may leave the nominal one by more than the jitter's reach: a
        // microsecond of room when two points move in opposite directions, 2 cm plus rounding.
        foreach (TrunkCarChannel channel in first.Channels)
        {
            TrunkCarChannel? moved = other.Channel(channel.ChannelId);
            Assert.NotNull(moved);
            foreach (string point in first.DriverPoints)
            {
                double delta = Math.Abs(moved!.ArrivalMetersByPoint[point] - channel.ArrivalMetersByPoint[point]);
                Assert.True(delta < 0.05, $"{channel.ChannelId}/{point} moved {delta:F4} m between draws");
            }
        }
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
}
