using FsCheck.Xunit;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Property 32 (Req. 17.2–17.4): the rear fill puts the rear a fixed offset after the front, clamped to the device's own
/// ceiling, and warns about a rear that can invade the stage. Every assertion is made through an INDEPENDENT oracle — the
/// device grid the test drives directly, and the arithmetic the requirement states on the arrivals the test built — never
/// by trusting a field the plan copied.
/// </summary>
/// <remarks>
/// The profile is not pinned to the STEG: the ceiling and the front's level are drawn per case, so the property exercises
/// the clamp and the gain relative to the front across the range a user's device can present. The acoustic offset is
/// recomputed here from the front's arrival and the rear's own, plus the delay the plan reports — never from the plan's own
/// offset field — so a planner that echoed its input back would fail.
/// </remarks>
public sealed class RearFillPropertyTests
{
    // Feature: car-audio-alignment-wizard, Property 32: Preenchimento traseiro
    // **Validates: Requirements 17.2, 17.3, 17.4**
    [Property(MaxTest = 100)]
    public void EveryRearPlan_FollowsTheFrontOnTheGridWithinTheCeiling(int seed)
    {
        // A drawn ceiling and a drawn front level: the property is about the device's own limits, not one preset's.
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12")
            .WithUserValue(DeviceFactKeys.MaxDelayMs, DrawCeilingMs(seed));
        Resonalyze.Tuning.Profiles.DeviceGrid grid = profile.Grid;

        // The front's arrival is COMPUTED from its own path, not drawn as a bare number: the rear plan follows whatever the
        // geometry hands it, so a property that invented the front would never exercise the arithmetic the pipeline feeds it.
        // The tape-measure distance between the front and the rears is drawn too, and the rears sit behind the front on it.
        double frontLevelDb = Draw(seed, 2) * 4.0 - 2.0;
        int channelCount = 1 + (int)(Draw(seed, 4) * 3.0);

        // The car's geometry, in metres, along the one axis this property needs: the sub-trunk's path is the front's own
        // reference and the rears are drawn behind it by a real distance that becomes the delay the planner must dial.
        double frontPathM = FrontPathMetres;
        double frontArrivalMs = FlightMs(frontPathM);

        var rears = new List<RearArrival>(channelCount);
        for (int i = 0; i < channelCount; i++)
        {
            // Each rear sits further back than the last along the car (0 to 1.7 m behind the front), so the plans are
            // distinguishable and their delays are the real path difference, not a seeded offset.
            double rearPathM = frontPathM + Draw(seed, 3 + i) * RearSpacingMetres;
            rears.Add(new RearArrival($"rear-{i}", FlightMs(rearPathM)));
        }

        RearFillReport report = RearFillPlanner.Plan(
            frontArrivalMs, frontLevelDb, rears, profile, new RearFillOptions());

        Assert.Equal(rears.Count, report.Channels.Count);

        foreach (RearChannelPlan plan in report.Channels)
        {
            RearArrival source = rears.Single(rear => rear.ChannelId == plan.ChannelId);

            // 1. The delay is the closest grid point to (front + 15 ms − rear), clamped to [0, ceiling] (Req. 17.2, 17.3).
            int wantedTicks = grid.ToDelayTicks(frontArrivalMs + new RearFillOptions().OffsetMs - source.ArrivalMs);
            int expectedTicks = Math.Clamp(wantedTicks, 0, grid.MaxDelayTicks);
            Assert.Equal(expectedTicks, plan.DelayTicks);
            Assert.Equal(grid.DelayMs(expectedTicks), plan.DelayMs, 6);
            Assert.True(plan.DelayMs >= 0.0 && plan.DelayMs <= grid.MaxDelayMs + 1e-9,
                $"the delay {plan.DelayMs:F3} ms left the device's range [0, {grid.MaxDelayMs:F3}]");

            // 2. The acoustic offset the user hears is the rear's own arrival PLUS the delay the device adds, minus the
            // front's arrival (Req. 17.3) — recomputed here from the arrivals the test built, not read off the plan.
            double independentOffset = source.ArrivalMs + plan.DelayMs - frontArrivalMs;
            Assert.True(Math.Abs(independentOffset - plan.EffectiveOffsetMs) <= 1e-9,
                $"the plan reports {plan.EffectiveOffsetMs:F9} ms of offset; the arrivals and the delay give {independentOffset:F9} ms");

            // 3. The stage-invasion warning appears if and only if that offset is below 10 ms (Req. 17.4).
            Assert.Equal(plan.EffectiveOffsetMs < new RearFillOptions().StageInvasionMs, plan.InvadesStage);

            // 4. A capped channel is exactly one whose wanted delay left the ceiling (Req. 17.3).
            Assert.Equal(wantedTicks > grid.MaxDelayTicks, plan.Capped);
            Assert.False(plan.Capped && wantedTicks < 0, "the ceiling is the only cap, never a negative delay");

            // 5. The gain is RELATIVE to the front's level, in [−15, −10] dB, and on the device's own gain grid (Req. 17.2).
            //    The plan's GainDb is the relative figure the requirement states; the absolute one is what the device takes.
            Assert.InRange(plan.GainDb, RearFillOptions.MinGainDb - 1e-9, RearFillOptions.MaxGainDb + 1e-9);
            Assert.Equal(grid.QuantizeGainDb(plan.AbsoluteGainDb), plan.AbsoluteGainDb, 9);
            Assert.Equal(plan.AbsoluteGainDb - frontLevelDb, plan.GainDb, 9);

            // 6. The protection high-pass is the design's own and the device accepts it (Req. 17.2).
            Assert.NotNull(plan.HighPass);
            Assert.True(grid.CheckFilter(plan.HighPass).IsAccepted,
                $"the protection high-pass {plan.HighPass.FrequencyHz} Hz / {plan.HighPass.SlopeDbPerOctave} dB/oct is off the grid");
        }

        // The rear never alters the front: the planner returns rear plans only, so no front value can change. Asserting
        // that the report carries no channel id but a rear one is the only check available to a caller that hands the
        // front in as a number.
        Assert.All(report.Channels, plan => Assert.StartsWith("rear-", plan.ChannelId, StringComparison.Ordinal));

        // Every capped channel warns, and every invasion warns (Req. 17.3, 17.4).
        Assert.Equal(
            report.Channels.Count(plan => plan.Capped),
            report.Warnings.Count(warning => warning.Code == RearFillPlanner.CappedCode));
        Assert.Equal(
            report.Channels.Count(plan => plan.InvadesStage),
            report.Warnings.Count(warning => warning.Code == RearFillPlanner.InvadesStageCode));
    }

    /// <summary>
    /// A rear that already arrives past the front's offset wants no delay: it is clamped to zero, NOT reported as capped,
    /// and its offset is still the rear's own — the arithmetic the requirement fixes, not a special case (Req. 17.2, 17.3).
    /// </summary>
    // Feature: car-audio-alignment-wizard, Property 32: Preenchimento traseiro
    // **Validates: Requirements 17.2, 17.3**
    [Property(MaxTest = 100)]
    public void ALateRearWantsNoDelayAndIsNotCapped(int seed)
    {
        // A late rear is a real geometric fact, not a drawn number: it sits further from the front than the offset the design
        // asks for, so its own path already delivers the delay the planner cannot take back.
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12")
            .WithUserValue(DeviceFactKeys.MaxDelayMs, DrawCeilingMs(seed));
        Resonalyze.Tuning.Profiles.DeviceGrid grid = profile.Grid;

        var options = new RearFillOptions();
        double frontArrivalMs = FlightMs(FrontPathMetres);

        // The rear's path is LONGER than the front's by more than the design's offset, so nothing the device can dial brings
        // it back in time: the geometry itself says the rear arrives late.
        double rearArrivalMs = frontArrivalMs + options.OffsetMs + 1.0 + (Draw(seed, 6) * 20.0);

        RearFillReport report = RearFillPlanner.Plan(
            frontArrivalMs, 0.0, [new RearArrival("rear-late", rearArrivalMs)], profile, options);

        RearChannelPlan plan = Assert.Single(report.Channels);
        Assert.Equal(0, plan.DelayTicks);
        Assert.False(plan.Capped);
        Assert.Equal(rearArrivalMs - frontArrivalMs, plan.EffectiveOffsetMs, 9);
        Assert.False(plan.InvadesStage);
    }

    // A drawn ceiling inside the range a real device presents, on the grid's own step.
    private static double DrawCeilingMs(int seed) => 2.0 + (Draw(seed, 7) * 38.0);

    /// <summary>The front's path to the driver's head, in metres: the left door's own straight line, the shortest front way
    /// of the car (<see cref="StegTrunkCarFactory"/>'s own geometry). The property starts from a real path and converts it,
    /// so the arrival it hands the planner is one the car could actually produce.</summary>
    private const double FrontPathMetres = 0.895;

    /// <summary>How far behind the front's path a rear may sit, in metres: up to 1.7 m back along the car, which is the
    /// range a rear door or a trunk-mounted fill really occupies.</summary>
    private const double RearSpacingMetres = 1.7;

    /// <summary>The flight time of <paramref name="metres"/> at the same speed of sound the device grid converts delays
    /// with, in ms — the geometry's own arithmetic, so the property never invents a number the car cannot produce.</summary>
    private static double FlightMs(double metres) =>
        metres / DeviceGrid.SpeedOfSoundMetersPerSecond * 1000.0;

    // A deterministic draw in [0, 1): the property needs no random source of its own, so the same seed is the same case.
    private static double Draw(int seed, int stream)
    {
        ulong hash = (ulong)(uint)seed;
        hash = (hash ^ (ulong)stream) * 1_099_511_628_211UL;
        hash ^= hash >> 33;
        return (hash % 1_000_003UL) / 1_000_003.0;
    }
}