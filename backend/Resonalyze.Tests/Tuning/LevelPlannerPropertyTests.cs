using FsCheck.Xunit;
using Resonalyze.Dsp;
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
        var dead = sample.Levels.Where(l => l.LevelOverTargetDb <= loudest - sample.DeadThresholdDb + 1e-9)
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

    // Feature: car-audio-alignment-wizard, Property 36: Tabela de desvio residual
    // **Validates: Requirements 18.9**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(LevelGenerators) })]
    public void Residual_ShowsOnlyShape_KeepsAMovedBandToItself_AndInventsNoData(ResidualCase sample)
    {
        TargetCurve target = (sample.ImportedTarget
            ? TargetCurve.FromRewText(LevelAcoustics.RewText(sample.TargetHz, sample.TargetDb))
            : TargetCurve.CreateParametric(sample.BoostDb, sample.TiltDbPerDecade)).Curve!;
        FilterSetting? highPass = sample.HighPassHz is { } hp ? new(CrossoverFilterFamily.LinkwitzRiley, 24, hp) : null;
        FilterSetting? lowPass = sample.LowPassHz is { } lp ? new(CrossoverFilterFamily.LinkwitzRiley, 24, lp) : null;

        // The level band from its own definition, not from the production code. Both targets cover the whole Grade_Log: the
        // parametric one by construction, the imported one because its file runs from 15 Hz to 24 kHz.
        double coverageLow = sample.ImportedTarget ? Math.Max(20.0, sample.TargetHz[0]) : 20.0;
        double coverageHigh = sample.ImportedTarget ? Math.Min(20_000.0, sample.TargetHz[^1]) : 20_000.0;
        (double LowHz, double HighHz) definition = LevelAcoustics.LevelBandOf(
            false, sample.HighPassHz, sample.LowPassHz, coverageLow, coverageHigh).Band!.Value;
        var band = new LevelBand(definition.LowHz, definition.HighHz);
        double width = sample.SampleRateHz / (double)sample.FftSize;
        int count = (sample.FftSize / 2) + 1;

        // The ISO bands from their own formula, clipped to the Grade_Log; a band is the channel's when half its weight is in.
        (double Low, double High) Support(int n)
        {
            (_, double low, double high) = LevelAcoustics.IsoBand(n);
            return (Math.Max(low, 20.0), Math.Min(high, 20_000.0));
        }

        (double From, double To) ReadOn(int n)
        {
            (double low, double high) = Support(n);
            return (Math.Max(low, band.LowHz), Math.Min(high, band.HighHz));
        }

        bool Member(int n)
        {
            (double low, double high) = Support(n);
            (double from, double to) = ReadOn(n);
            return to > from && Math.Log(to / from) >= (0.5 * Math.Log(high / low)) - 1e-12;
        }

        int BinsIn(int n)
        {
            (double from, double to) = ReadOn(n);
            int first = Math.Max(1, (int)Math.Ceiling(from / width));
            int last = Math.Min(count - 1, (int)Math.Floor(to / width));
            return Math.Max(0, last - first + 1);
        }

        bool InSupport(int n, double hz)
        {
            (_, double low, double high) = LevelAcoustics.IsoBand(n);
            return hz >= low && hz < high;
        }

        int[] candidates = Enumerable.Range(0, 31).Where(n => Member(n) && BinsIn(n) >= 1).ToArray();
        Assert.NotEmpty(candidates);
        int moved = candidates[sample.MovedChoice % candidates.Length];
        var blanked = sample.BlankChoices.Select(c => candidates[c % candidates.Length]).Where(n => n != moved).ToHashSet();
        var partial = sample.PartialChoices.Select(c => candidates[c % candidates.Length])
            .Where(n => n != moved && !blanked.Contains(n) && BinsIn(n) >= 20 && ReadOn(n) == Support(n))
            .ToHashSet();

        bool Missing(double hz) =>
            blanked.Any(n => InSupport(n, hz)) ||
            partial.Any(n =>
            {
                (_, double low, double high) = LevelAcoustics.IsoBand(n);
                return hz >= low && hz < low * Math.Pow(high / low, 0.25);
            });

        LevelChannelInput Channel(double moveDb) => new(
            "mid-l", ChannelRole.Midrange, ChannelSide.Left, highPass, lowPass, 0.0,
            sample.OffsetsDb.Select((offset, p) => new LevelPointResponse(
                $"p{p + 1}",
                LevelAcoustics.Spectrum(
                    width,
                    count,
                    hz => Missing(hz) || target.LevelAt(hz) is not { } t ? null : t + offset + (InSupport(moved, hz) ? moveDb : 0.0),
                    hz => -2.0 * Math.PI * hz * sample.DelayMs / 1_000.0))).ToArray());

        IReadOnlyList<double?> still = ResidualDeviation.ChannelBands(Channel(0.0), band, target);
        IReadOnlyList<double?> moving = ResidualDeviation.ChannelBands(Channel(sample.MoveDb), band, target);

        // What each band must read: the points' median offset, plus the move in the moved band, levelled by the median.
        int[] withData = candidates.Where(n => !blanked.Contains(n)).ToArray();
        double centre = LevelAcoustics.Median(sample.OffsetsDb);
        double leveling = LevelAcoustics.Median(withData.Select(n => n == moved ? centre + sample.MoveDb : centre));
        for (int n = 0; n < ThirdOctaveBands.Count; n++)
        {
            bool has = withData.Contains(n);
            Assert.Equal(has, still[n].HasValue);
            Assert.Equal(has, moving[n].HasValue);
            if (has)
            {
                Assert.InRange(still[n]!.Value, -0.01, 0.01);
                double expected = (n == moved ? centre + sample.MoveDb : centre) - leveling;
                Assert.InRange(moving[n]!.Value - expected, -0.01, 0.01);
            }
        }

        if (withData.Length >= 3)
        {
            Assert.InRange(moving[moved]!.Value - sample.MoveDb, -0.01, 0.01);
            Assert.All(withData.Where(n => n != moved), n => Assert.InRange(moving[n]!.Value, -0.01, 0.01));
        }
    }
}
