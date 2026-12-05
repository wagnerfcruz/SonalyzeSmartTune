using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>The residual table's ISO bands and the level band of each channel (design C5).</summary>
public class LevelPlannerBandTests
{
    private static readonly TargetCurve FullTarget = TargetCurve.CreateParametric(0.0, 0.0).Curve!;

    private static FilterSetting Lr24(double hz) => new(CrossoverFilterFamily.LinkwitzRiley, 24, hz);

    [Fact]
    public void IsoBands_FollowTheBase10Formula_TouchEachOther_AndCarryTheNominalLabels()
    {
        double[] nominal =
        [
            20, 25, 31.5, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800,
            1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500, 16000, 20000
        ];

        Assert.Equal(31, ThirdOctaveBands.All.Count);
        Assert.Equal(nominal, ThirdOctaveBands.NominalCentersHz);
        for (int i = 0; i < ThirdOctaveBands.Count; i++)
        {
            ThirdOctaveBand band = ThirdOctaveBands.All[i];
            (double center, double low, double high) = LevelAcoustics.IsoBand(i);
            Assert.Equal(i, band.Index);
            Assert.Equal(nominal[i], band.NominalHz);
            Assert.InRange(band.CenterHz / center, 1 - 1e-12, 1 + 1e-12);
            Assert.InRange(band.LowHz / low, 1 - 1e-12, 1 + 1e-12);
            Assert.InRange(band.HighHz / high, 1 - 1e-12, 1 + 1e-12);
            if (i > 0)
            {
                Assert.InRange(band.LowHz / ThirdOctaveBands.All[i - 1].HighHz, 1 - 1e-12, 1 + 1e-12);
            }
        }
    }

    [Fact]
    public void Support_ClipsTheEndBandsToTheGrade_Log()
    {
        (double low0, double high0) = ThirdOctaveBands.Support(ThirdOctaveBands.All[0]);
        (double low30, double high30) = ThirdOctaveBands.Support(ThirdOctaveBands.All[30]);

        Assert.Equal(20.0, low0);
        Assert.InRange(high0, 22.38, 22.39);
        Assert.InRange(low30, 17_782.0, 17_783.0);
        Assert.Equal(20_000.0, high30);
    }

    [Fact]
    public void LevelBand_IsThePassbandHalfAnOctaveInsideEachCorner()
    {
        LevelBandChoice midbass = LevelBands.For(ChannelRole.Midbass, Lr24(70.0), Lr24(300.0), FullTarget);
        LevelBandChoice tweeter = LevelBands.For(ChannelRole.Tweeter, Lr24(3_500.0), null, FullTarget);
        LevelBandChoice fullRange = LevelBands.For(ChannelRole.Midrange, null, null, FullTarget);

        Assert.False(midbass.Fallback);
        Assert.InRange(midbass.Band!.Value.LowHz, 98.99, 99.0);
        Assert.InRange(midbass.Band!.Value.HighHz, 212.13, 212.14);
        Assert.InRange(tweeter.Band!.Value.LowHz, 4_949.74, 4_949.75);
        Assert.InRange(tweeter.Band!.Value.HighHz, 19_999.99, 20_000.01);
        Assert.False(fullRange.Fallback);
        Assert.InRange(fullRange.Band!.Value.LowHz, 20.0, 20.0001);
        Assert.InRange(fullRange.Band!.Value.HighHz, 19_999.99, 20_000.01);
    }

    [Fact]
    public void SubLevelBand_StaysInside30To80Hz()
    {
        LevelBandChoice wideLowPass = LevelBands.For(ChannelRole.Subwoofer, null, Lr24(125.0), FullTarget);
        LevelBandChoice lowPass80 = LevelBands.For(
            ChannelRole.Subwoofer, new FilterSetting(CrossoverFilterFamily.Butterworth, 12, 20.0), Lr24(80.0), FullTarget);

        Assert.Equal(new LevelBand(30.0, 80.0), wideLowPass.Band);
        Assert.False(lowPass80.Fallback);
        Assert.Equal(30.0, lowPass80.Band!.Value.LowHz);
        Assert.InRange(lowPass80.Band!.Value.HighHz, 56.56, 56.58);
    }

    [Fact]
    public void NarrowGuardedBand_FallsBackToTheCorners_AndTheSubKeeps30To80Hz()
    {
        // Sub low-passed at 45 Hz: the guarded band is 30–31.8 Hz, so the corners are used, still from 30 Hz up.
        LevelBandChoice sub45 = LevelBands.For(
            ChannelRole.Subwoofer, new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 20.0), Lr24(45.0), FullTarget);
        LevelBandChoice midbass = LevelBands.For(ChannelRole.Midbass, Lr24(200.0), Lr24(250.0), FullTarget);
        LevelBandChoice sub25 = LevelBands.For(ChannelRole.Subwoofer, null, Lr24(25.0), FullTarget);

        Assert.True(sub45.Fallback);
        Assert.Equal(new LevelBand(30.0, 45.0), sub45.Band);
        Assert.True(midbass.Fallback);
        Assert.Equal(new LevelBand(200.0, 250.0), midbass.Band);
        Assert.True(sub25.Fallback);
        Assert.Null(sub25.Band);
    }

    [Fact]
    public void LevelBand_IsCutToTheTargetCoverage()
    {
        TargetCurve partial = TargetCurve.FromRewText("100 3\n1000 0\n10000 -3\n").Curve!;

        LevelBandChoice tweeter = LevelBands.For(ChannelRole.Tweeter, Lr24(3_500.0), null, partial);
        LevelBandChoice sub = LevelBands.For(ChannelRole.Subwoofer, null, Lr24(80.0), partial);

        Assert.InRange(tweeter.Band!.Value.LowHz, 4_949.74, 4_949.75);
        Assert.Equal(10_000.0, tweeter.Band!.Value.HighHz);
        Assert.Null(sub.Band);
    }
}

/// <summary>Cut-only gains on hand-computed levels (Req. 18.4–18.6): every expected gain is worked out in the comment.</summary>
public class LevelPlannerGainTests
{
    private static readonly DeviceGrid Steg = DeviceProfile.FromPreset("steg-ss-dsp12").Grid;

    private static ChannelLevel Level(string id, ChannelRole role, ChannelSide side, double db) => new(id, role, side, db);

    private static ChannelLevel[] Car() =>
    [
        Level("tw-l", ChannelRole.Tweeter, ChannelSide.Left, 3.2),
        Level("tw-r", ChannelRole.Tweeter, ChannelSide.Right, 1.0),
        Level("mid-l", ChannelRole.Midrange, ChannelSide.Left, 0.4),
        Level("mid-r", ChannelRole.Midrange, ChannelSide.Right, -0.6),
        Level("mb-l", ChannelRole.Midbass, ChannelSide.Left, 2.3),
        Level("mb-r", ChannelRole.Midbass, ChannelSide.Right, 0.0),
        Level("sub", ChannelRole.Subwoofer, ChannelSide.Mono, 5.0),
    ];

    [Fact]
    public void QuietestChannelStaysAt0Db_AndEveryOtherIsCutOntoTheAnchoredTarget()
    {
        GainPlan plan = LevelPlanner.PlanGains(Car(), 0.0, Steg);
        var gains = plan.Decisions.ToDictionary(d => d.ChannelId, d => d.GainDb);

        // R = −0.6 dB (mid-r). Pairs are quantized quieter side first, then the difference, on 0.5 dB steps:
        // tw-r −1.6 → −1.5, tw-l −1.5 + Q(−2.2) = −3.5; mid-r 0, mid-l Q(−1.0) = −1.0; mb-r −0.6 → −0.5, mb-l −0.5 + Q(−2.3) = −3.0;
        // sub −5.6 → −5.5.
        Assert.InRange(plan.ReferenceLevelDb + 0.6, -1e-12, 1e-12);
        Assert.Equal(-3.5, gains["tw-l"]);
        Assert.Equal(-1.5, gains["tw-r"]);
        Assert.Equal(-1.0, gains["mid-l"]);
        Assert.Equal(0.0, gains["mid-r"]);
        Assert.Equal(-3.0, gains["mb-l"]);
        Assert.Equal(-0.5, gains["mb-r"]);
        Assert.Equal(-5.5, gains["sub"]);
        Assert.InRange(plan.SubLevelOverTargetDb!.Value - 0.1, -1e-9, 1e-9);
        Assert.DoesNotContain(plan.Decisions, d => d.Clamped || d.Excluded);
        Assert.Empty(plan.Messages);
    }

    [Fact]
    public void PairIsQuantizedTogether_SoTheDriverSeatBalanceStaysWithinHalfAStep()
    {
        ChannelLevel[] levels =
        [
            Level("tw-l", ChannelRole.Tweeter, ChannelSide.Left, 0.0),
            Level("tw-r", ChannelRole.Tweeter, ChannelSide.Right, 0.0),
            Level("mb-l", ChannelRole.Midbass, ChannelSide.Left, 2.24),
            Level("mb-r", ChannelRole.Midbass, ChannelSide.Right, 0.26),
        ];

        GainPlan plan = LevelPlanner.PlanGains(levels, 0.0, Steg);
        var gains = plan.Decisions.ToDictionary(d => d.ChannelId, d => d.GainDb);
        double joint = (2.24 + gains["mb-l"]) - (0.26 + gains["mb-r"]);

        // Each side rounded alone (−2.24 → −2.0, −0.26 → −0.5) would leave the left 0.48 dB louder at the seat.
        double alone = (2.24 + Steg.QuantizeGainDb(-2.24)) - (0.26 + Steg.QuantizeGainDb(-0.26));
        Assert.InRange(alone, 0.47, 0.49);
        Assert.Equal(-0.5, gains["mb-r"]);
        Assert.Equal(-2.5, gains["mb-l"]);
        Assert.InRange(joint, -0.25, 0.25);
    }

    [Fact]
    public void SubAdjustment_CutsEveryOtherChannel_InsteadOfBoostingTheSub()
    {
        ChannelLevel[] levels = Car().Select(l => l with { LevelOverTargetDb = 0.0 }).ToArray();

        GainPlan plan = LevelPlanner.PlanGains(levels, 4.0, Steg);

        Assert.All(plan.Decisions, d => Assert.Equal(d.ChannelId == "sub" ? 0.0 : -4.0, d.GainDb));
        Assert.InRange(plan.SubLevelOverTargetDb!.Value - 4.0, -1e-9, 1e-9);
        Assert.Empty(plan.Messages);
    }

    [Fact]
    public void SubAdjustmentBeyondSixDb_IsLimitedAndSaidSo()
    {
        ChannelLevel[] levels = Car().Select(l => l with { LevelOverTargetDb = 0.0 }).ToArray();

        GainPlan plan = LevelPlanner.PlanGains(levels, 9.0, Steg);

        Assert.Equal(6.0, plan.SubAdjustAppliedDb);
        Assert.InRange(plan.SubLevelOverTargetDb!.Value - 6.0, -1e-9, 1e-9);
        WizardMessage message = Assert.Single(plan.Messages);
        Assert.Equal(LevelCodes.SubAdjustClamped, message.Code);
        Assert.Contains("+9 dB", message.Message);
        Assert.Contains("+6 dB", message.Message);
    }

    [Fact]
    public void ProfileThatAllowsBoost_StillPeaksAt0Db()
    {
        GainPlan plan = LevelPlanner.PlanGains(Car(), 0.0, LevelAcoustics.Grid(-20.0, 6.0, 0.5));

        Assert.Equal(0.0, plan.Decisions.Max(d => d.GainDb));
        Assert.All(plan.Decisions, d => Assert.True(d.GainDb <= 0.0));
    }

    [Fact]
    public void CutBeyondTheRange_StaysAtTheFloor_AndTheShortfallIsReported()
    {
        ChannelLevel[] levels =
        [
            Level("tw-l", ChannelRole.Tweeter, ChannelSide.Left, 25.0),
            Level("mid-l", ChannelRole.Midrange, ChannelSide.Left, 0.0),
        ];

        GainPlan plan = LevelPlanner.PlanGains(levels, 0.0, Steg);
        GainDecision tweeter = plan.Decisions.Single(d => d.ChannelId == "tw-l");

        Assert.True(tweeter.Clamped);
        Assert.Equal(-20.0, tweeter.GainDb);
        Assert.InRange(tweeter.PostGainOffsetDb!.Value - 5.0, -1e-9, 1e-9);
        WizardMessage message = Assert.Single(plan.Messages);
        Assert.Equal(LevelCodes.CutBeyondRange, message.Code);
        Assert.Contains("tw-l", message.Message);
        Assert.Contains("-25 dB", message.Message);
        Assert.Contains("5 dB acima do alvo", message.Message);
    }

    [Fact]
    public void DeadChannel_StaysAt0Db_AndDoesNotDragTheOthers()
    {
        ChannelLevel[] alive = Car();
        ChannelLevel[] withDead = [.. alive, Level("mid-c", ChannelRole.Midrange, ChannelSide.Mono, -40.0)];

        GainPlan without = LevelPlanner.PlanGains(alive, 0.0, Steg);
        GainPlan with = LevelPlanner.PlanGains(withDead, 0.0, Steg);

        GainDecision dead = with.Decisions.Single(d => d.ChannelId == "mid-c");
        Assert.True(dead.Excluded);
        Assert.Equal(0.0, dead.GainDb);
        Assert.Equal(without.Decisions, with.Decisions.Where(d => d.ChannelId != "mid-c"));
        Assert.Contains(with.Messages, m => m.Code == LevelCodes.ChannelDead && m.Message.Contains("mid-c"));
    }

    [Fact]
    public void ProgrammingErrors_AreRefusedLoudly()
    {
        ChannelLevel[] car = Car();

        Assert.Throws<ArgumentException>(() => LevelPlanner.PlanGains([], 0.0, Steg));
        Assert.Throws<ArgumentException>(() => LevelPlanner.PlanGains([.. car, car[0]], 0.0, Steg));
        Assert.Throws<ArgumentException>(() =>
            LevelPlanner.PlanGains([Level("tw-l", ChannelRole.Tweeter, ChannelSide.Left, double.NaN)], 0.0, Steg));
        Assert.Throws<ArgumentException>(() =>
            LevelPlanner.PlanGains([Level("rear-l", ChannelRole.Rear, ChannelSide.Left, 0.0)], 0.0, Steg));
        Assert.Throws<ArgumentOutOfRangeException>(() => LevelPlanner.PlanGains(car, double.NaN, Steg));
        Assert.Throws<ArgumentException>(() => LevelPlanner.PlanGains(car, 0.0, LevelAcoustics.Grid(-20.0, -1.0, 0.5)));
    }
}
