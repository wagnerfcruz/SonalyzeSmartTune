using FsCheck.Xunit;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Level;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>Properties 34–36 of the level planner and the target curve. Every expected value is derived from the generated
/// case by an independent oracle (<see cref="LevelAcoustics"/>); no property returns early.</summary>
public class LevelPlannerPropertyTests
{
    private static readonly ChannelRole[] PairedRoles = [ChannelRole.Tweeter, ChannelRole.Midrange, ChannelRole.Midbass];

    // Feature: car-audio-alignment-wizard, Property 34: Ganhos só de corte, na faixa e equilibrados
    // **Validates: Requirements 18.4, 18.5, 18.6, 18.11**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(LevelGenerators) })]
    public void Gains_AreCutOnly_Dialable_LandOnTheAnchoredTarget_AndKeepPairsBalanced(GainCase sample)
    {
        DeviceGrid grid = LevelAcoustics.Grid(sample.MinDb, sample.MaxDb, sample.StepDb);
        GainPlan plan = LevelPlanner.PlanGains(sample.Levels, sample.SubAdjustDb, grid, sample.DeadThresholdDb);
        double step = sample.StepDb;
        double half = step / 2.0;
        double floor = Math.Ceiling((sample.MinDb / step) - 1e-9) * step;
        var byId = plan.Decisions.ToDictionary(d => d.ChannelId, StringComparer.Ordinal);
        Assert.Equal(sample.Levels.Length, byId.Count);

        // Headroom and dialability: cut-only, the loudest gain exactly 0 dB, every gain on the step inside the range.
        Assert.Equal(0.0, plan.Decisions.Max(d => d.GainDb));
        foreach (GainDecision decision in plan.Decisions)
        {
            Assert.InRange(decision.GainDb, floor - 1e-9, 0.0);
            double steps = decision.GainDb / step;
            Assert.InRange(steps - Math.Round(steps), -1e-6, 1e-6);
        }

        // The specification's anchor, computed here from the levels: the lowest (level − adjustment) among live channels.
        double applied = Math.Clamp(sample.SubAdjustDb, -6.0, 6.0);
        double loudest = sample.Levels.Max(l => l.LevelOverTargetDb);
        var dead = sample.Levels.Where(l => l.LevelOverTargetDb < loudest - sample.DeadThresholdDb)
            .Select(l => l.ChannelId).ToHashSet(StringComparer.Ordinal);
        double Offset(ChannelLevel l) => l.Role == ChannelRole.Subwoofer ? applied : 0.0;
        double reference = sample.Levels.Where(l => !dead.Contains(l.ChannelId)).Min(l => l.LevelOverTargetDb - Offset(l));
        Assert.InRange(plan.ReferenceLevelDb - reference, -1e-9, 1e-9);
        Assert.Equal(applied, plan.SubAdjustAppliedDb);
        Assert.Equal(Math.Abs(sample.SubAdjustDb) > 6.0, plan.Messages.Any(m => m.Code == LevelCodes.SubAdjustClamped));
        if (sample.DeadId is { } deadId)
        {
            Assert.Contains(deadId, dead);
        }

        bool Paired(ChannelLevel l) =>
            PairedRoles.Contains(l.Role) && l.Side != ChannelSide.Mono &&
            sample.Levels.Count(o => o.Role == l.Role && o.Side == ChannelSide.Left && !dead.Contains(o.ChannelId)) == 1 &&
            sample.Levels.Count(o => o.Role == l.Role && o.Side == ChannelSide.Right && !dead.Contains(o.ChannelId)) == 1;

        // Every live channel lands on the anchored target within quantization, or is clamped at the floor and said so.
        foreach (ChannelLevel level in sample.Levels)
        {
            GainDecision decision = byId[level.ChannelId];
            if (dead.Contains(level.ChannelId))
            {
                Assert.True(decision.Excluded);
                Assert.Equal(0.0, decision.GainDb);
                Assert.Contains(plan.Messages, m => m.Code == LevelCodes.ChannelDead && m.Message.Contains(level.ChannelId));
                continue;
            }

            Assert.False(decision.Excluded);
            double desired = reference + Offset(level) - level.LevelOverTargetDb;
            bool clamp = desired < floor - half - 1e-9;
            Assert.Equal(clamp, decision.Clamped);
            if (clamp)
            {
                Assert.InRange(decision.GainDb - floor, -1e-9, 1e-9);
                Assert.Contains(plan.Messages, m => m.Code == LevelCodes.CutBeyondRange && m.Message.Contains(level.ChannelId));
            }
            else
            {
                double landing = level.LevelOverTargetDb + decision.GainDb - (reference + Offset(level));
                double bound = Paired(level) ? step : half;
                Assert.InRange(landing, -bound - 1e-9, bound + 1e-9);
                Assert.InRange(decision.PostGainOffsetDb!.Value - landing, -1e-9, 1e-9);
            }
        }

        // Stereo balance at the listening seat: an unclamped pair ends within half a step. Its quieter side lands within half a
        // step of R, or, when the louder side sits at the range's floor, up to a step above R: raised to keep the balance.
        foreach (ChannelRole role in PairedRoles)
        {
            ChannelLevel[] left = sample.Levels.Where(l => l.Role == role && l.Side == ChannelSide.Left && !dead.Contains(l.ChannelId)).ToArray();
            ChannelLevel[] right = sample.Levels.Where(l => l.Role == role && l.Side == ChannelSide.Right && !dead.Contains(l.ChannelId)).ToArray();
            if (left.Length != 1 || right.Length != 1 || byId[left[0].ChannelId].Clamped || byId[right[0].ChannelId].Clamped)
            {
                continue;
            }

            double leftLanding = left[0].LevelOverTargetDb + byId[left[0].ChannelId].GainDb;
            double rightLanding = right[0].LevelOverTargetDb + byId[right[0].ChannelId].GainDb;
            Assert.InRange(leftLanding - rightLanding, -half - 1e-9, half + 1e-9);
            bool leftIsQuiet = left[0].LevelOverTargetDb <= right[0].LevelOverTargetDb;
            ChannelLevel quiet = leftIsQuiet ? left[0] : right[0];
            ChannelLevel loud = leftIsQuiet ? right[0] : left[0];
            bool loudAtFloor = Math.Abs(byId[loud.ChannelId].GainDb - floor) < 1e-9;
            Assert.InRange(
                quiet.LevelOverTargetDb + byId[quiet.ChannelId].GainDb - reference,
                -half - 1e-9,
                (loudAtFloor ? step : half) + 1e-9);
        }

        // The subwoofer on the target plus the user's adjustment, within half a step, as the report says.
        ChannelLevel[] subs = sample.Levels.Where(l => l.Role == ChannelRole.Subwoofer && !dead.Contains(l.ChannelId)).ToArray();
        if (subs.Length == 1 && !byId[subs[0].ChannelId].Clamped)
        {
            double over = subs[0].LevelOverTargetDb + byId[subs[0].ChannelId].GainDb - reference;
            Assert.InRange(over - applied, -half - 1e-9, half + 1e-9);
            Assert.InRange(plan.SubLevelOverTargetDb!.Value - over, -1e-9, 1e-9);
        }
        else if (subs.Length == 0)
        {
            Assert.Null(plan.SubLevelOverTargetDb);
        }

        if (sample.ForcedClamp)
        {
            Assert.Contains(plan.Decisions, d => d.Clamped);
        }

        // The order of the channels changes nothing.
        GainPlan reversed = LevelPlanner.PlanGains(sample.Levels.Reverse().ToArray(), sample.SubAdjustDb, grid, sample.DeadThresholdDb);
        Assert.Equal(plan.Decisions, reversed.Decisions);
        Assert.Equal(plan.Messages, reversed.Messages);
    }

    // Feature: car-audio-alignment-wizard, Property 35: Curva-alvo paramétrica e texto do REW
    // **Validates: Requirements 18.1, 18.3, 18.10, 18.12**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(LevelGenerators) })]
    public void TargetCurve_IsAnchoredAt1kHz_FollowsItsPhysics_AndSurvivesTheRewRoundTrip(TargetCase sample)
    {
        TargetCurveResult built = sample.Parametric
            ? TargetCurve.CreateParametric(sample.BoostDb, sample.TiltDbPerDecade, 100.0, sample.Name)
            : TargetCurve.FromRewText(LevelAcoustics.RewText(sample.PointsHz, sample.PointsDb), sample.Name);
        Assert.True(built.IsSuccess, built.Message);
        TargetCurve curve = built.Curve!;

        // The anchor: every target is 0 dB at 1 kHz.
        Assert.InRange(curve.LevelAt(1_000.0)!.Value, -1e-9, 1e-9);

        if (sample.Parametric)
        {
            // Above 2 kHz the shelf has died out: the tilt alone shapes the curve.
            double rise = curve.LevelAt(sample.HighF2Hz)!.Value - curve.LevelAt(sample.HighF1Hz)!.Value;
            double expected = sample.TiltDbPerDecade * Math.Log10(sample.HighF2Hz / sample.HighF1Hz);
            Assert.InRange(rise - expected, -0.05, 0.05);

            // At 20 Hz the shelf has reached its plateau: boost plus the tilt over 1.7 decades.
            double plateau = sample.BoostDb + (sample.TiltDbPerDecade * Math.Log10(20.0 / 1_000.0));
            Assert.InRange(curve.LevelAt(20.0)!.Value - plateau, -1.0, 1.0);
        }
        else
        {
            // Import fidelity: the file interpolated in ln f, less its own value at 1 kHz; nothing outside its span.
            double anchor = LevelAcoustics.InterpolateLogF(sample.PointsHz, sample.PointsDb, 1_000.0)!.Value;
            foreach (CurveValue point in curve.OnLogGrid())
            {
                double? raw = LevelAcoustics.InterpolateLogF(sample.PointsHz, sample.PointsDb, point.X);
                if (raw is { } value)
                {
                    Assert.InRange(point.Y!.Value - (value - anchor), -1e-9, 1e-9);
                }
                else
                {
                    Assert.Null(point.Y);
                }
            }
        }

        // The REW round trip, written and read under a decimal-comma culture.
        TargetCurveResult back;
        using (LevelAcoustics.Culture("pt-BR"))
        {
            back = TargetCurve.FromRewText(curve.ToRewText());
        }

        Assert.True(back.IsSuccess, back.Message);
        Assert.Equal(curve.Name, back.Curve!.Name);
        IReadOnlyList<CurveValue> before = curve.OnLogGrid();
        IReadOnlyList<CurveValue> after = back.Curve.OnLogGrid();
        for (int i = 0; i < before.Count; i++)
        {
            Assert.Equal(before[i].HasValue, after[i].HasValue);
            if (before[i].Y is { } original)
            {
                Assert.InRange(after[i].Y!.Value - original, -0.01, 0.01);
            }
        }
    }
}
