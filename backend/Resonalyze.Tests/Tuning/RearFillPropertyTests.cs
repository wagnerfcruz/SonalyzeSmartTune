using FsCheck.Xunit;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Property 32 (Req. 17.2–17.4): the rear fill puts the rear a fixed offset after the front, clamped to the device's own
/// ceiling, and warns about a rear that can invade the stage. Every assertion is made through an INDEPENDENT oracle — the
/// device grid the test drives directly, and the arithmetic the requirement states — never by trusting a field the plan
/// copied.
/// </summary>
public sealed class RearFillPropertyTests
{
    // Feature: car-audio-alignment-wizard, Property 32: Preenchimento traseiro
    // **Validates: Requirements 17.2, 17.3, 17.4**
    [Property(MaxTest = 100)]
    public void EveryRearPlan_FollowsTheFrontOnTheGridWithinTheCeiling(int seed)
    {
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        Resonalyze.Tuning.Profiles.DeviceGrid grid = profile.Grid;

        // Drawn over the whole range the requirement describes: arrivals well below and above the ceiling, several rear
        // channels, and a requested offset/gain inside the design's own band.
        double frontArrivalMs = Draw(seed, 0, 400) * 0.1;
        double rearArrivalMs = Draw(seed / 3, 0, 400) * 0.1;
        int channelCount = 1 + Math.Abs(seed % 3);
        double offsetMs = 15.0;
        double stageInvasionMs = 10.0;

        var rears = new List<RearArrival>(channelCount);
        for (int i = 0; i < channelCount; i++)
        {
            double arrival = rearArrivalMs + (i * 0.37);
            rears.Add(new RearArrival($"rear-{i}", arrival));
        }

        RearFillReport report = RearFillPlanner.Plan(
            frontArrivalMs, frontLevelDb: 0.0, rears, profile,
            new RearFillOptions(OffsetMs: offsetMs, StageInvasionMs: stageInvasionMs));

        Assert.Equal(rears.Count, report.Channels.Count);

        foreach (RearChannelPlan plan in report.Channels)
        {
            RearArrival source = rears.Single(rear => rear.ChannelId == plan.ChannelId);

            // 1. The delay is the closest grid point to (front + offset − rear), clamped to [0, ceiling] (Req. 17.2, 17.3).
            int wantedTicks = grid.ToDelayTicks(frontArrivalMs + offsetMs - source.ArrivalMs);
            int expectedTicks = Math.Clamp(wantedTicks, 0, grid.MaxDelayTicks);
            Assert.Equal(expectedTicks, plan.DelayTicks);
            Assert.Equal(grid.DelayMs(expectedTicks), plan.DelayMs, 6);
            Assert.True(plan.DelayMs >= 0.0 && plan.DelayMs <= grid.MaxDelayMs + 1e-9,
                $"the delay {plan.DelayMs:F3} ms left the device's range");

            // 2. The delivered offset is the result minus the front (Req. 17.3) — computed independently here. A tolerance
            // is used because the oracle repeats the same floating-point sum in a different order; at the exact 10 ms
            // boundary the last bit may differ and the warning's own condition is checked against the REPORTED offset.
            double expectedOffset = source.ArrivalMs + plan.DelayMs - frontArrivalMs;
            Assert.True(Math.Abs(expectedOffset - plan.EffectiveOffsetMs) <= 1e-9,
                $"the reported offset {plan.EffectiveOffsetMs:F9} ms is not the arithmetic's {expectedOffset:F9} ms");

            // 3. The stage-invasion warning appears if and only if that offset is below 10 ms (Req. 17.4).
            Assert.Equal(plan.EffectiveOffsetMs < stageInvasionMs, plan.InvadesStage);

            // 4. A capped channel is exactly one whose wanted delay left the ceiling (Req. 17.3).
            Assert.Equal(wantedTicks > grid.MaxDelayTicks, plan.Capped);
            Assert.False(plan.Capped && wantedTicks < 0, "the ceiling is the only cap, never a negative delay");

            // 5. The gain stays in [−15, −10] relative to the front (Req. 17.2) and on the device's own gain grid.
            Assert.InRange(plan.GainDb, RearFillOptions.MinGainDb - 1e-9, RearFillOptions.MaxGainDb + 1e-9);
            Assert.Equal(grid.QuantizeGainDb(plan.GainDb), plan.GainDb, 9);

            // 6. There is always a protection high-pass (Req. 17.2).
            Assert.NotNull(plan.HighPass);
        }

        // The rear never alters the front: the planner returns rear plans only, so no front value can change. Asserting
        // that the report carries no channel id but a rear one is the only check available to a caller that hands the
        // front in as a number.
        foreach (RearChannelPlan plan in report.Channels)
        {
            Assert.StartsWith("rear-", plan.ChannelId, StringComparison.Ordinal);
        }

        // Every capped channel warns, and every invasion warns (Req. 17.3, 17.4).
        Assert.Equal(
            report.Channels.Count(plan => plan.Capped),
            report.Warnings.Count(warning => warning.Code == RearFillPlanner.CappedCode));
        Assert.Equal(
            report.Channels.Count(plan => plan.InvadesStage),
            report.Warnings.Count(warning => warning.Code == RearFillPlanner.InvadesStageCode));
    }

    // A deterministic draw in [0, modulus): the repeatability property needs no random source either. The multiply is done
    // in ulong so it cannot overflow into a negative int before the modulus.
    private static int Draw(int seed, int low, int modulus)
    {
        int baseValue = (int)(((ulong)(uint)seed * 2654435761ul) % (ulong)modulus);
        return low + baseValue;
    }
}
