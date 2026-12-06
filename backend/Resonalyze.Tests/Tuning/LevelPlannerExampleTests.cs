using System.Numerics;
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
    public void LevelBand_FollowsItsDefinition_OnAGridOfCornersRolesAndCoverages()
    {
        // A target that covers 50 Hz–5 kHz, whose own ends are its coverage, and one that covers the whole Grade_Log.
        TargetCurve narrow = TargetCurve.FromRewText(LevelAcoustics.RewText([50.0, 1_000.0, 5_000.0], [3.0, 0.0, -2.0])).Curve!;
        TargetCurve flat = TargetCurve.CreateParametric(0.0, 0.0).Curve!;
        double?[] highPasses = [null, 25.0, 40.0, 70.0, 100.0, 250.0, 1_000.0, 3_000.0, 10_000.0, 16_000.0];
        double?[] lowPasses = [null, 35.0, 50.0, 70.0, 80.0, 125.0, 400.0, 2_000.0, 5_000.0, 18_000.0];
        int fallbacks = 0;
        int empty = 0;
        foreach ((TargetCurve target, double low, double high) in new[] { (flat, 20.0, 20_000.0), (narrow, 50.0, 5_000.0) })
        {
            foreach (ChannelRole role in new[] { ChannelRole.Midrange, ChannelRole.Subwoofer })
            {
                foreach (double? hp in highPasses)
                {
                    foreach (double? lp in lowPasses)
                    {
                        LevelBandChoice actual = LevelBands.For(role, hp is { } h ? Lr24(h) : null, lp is { } l ? Lr24(l) : null, target);
                        ((double LowHz, double HighHz)? band, bool fallback) =
                            LevelAcoustics.LevelBandOf(role == ChannelRole.Subwoofer, hp, lp, low, high);
                        Assert.Equal(fallback, actual.Fallback);
                        Assert.Equal(band.HasValue, actual.Band.HasValue);
                        if (band is { } expected)
                        {
                            Assert.InRange(actual.Band!.Value.LowHz / expected.LowHz, 1.0 - 1e-12, 1.0 + 1e-12);
                            Assert.InRange(actual.Band!.Value.HighHz / expected.HighHz, 1.0 - 1e-12, 1.0 + 1e-12);
                        }

                        fallbacks += fallback ? 1 : 0;
                        empty += band is null ? 1 : 0;
                    }
                }
            }
        }

        // The grid reaches every branch of the definition: guarded bands, corner fallbacks and nothing left.
        Assert.InRange(fallbacks, 1, 399);
        Assert.InRange(empty, 1, 399);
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
    public void PairWhoseLouderSideReachesTheFloor_GivesTheQuieterSideBackWhatTheFloorTook()
    {
        ChannelLevel[] levels =
        [
            Level("mid-l", ChannelRole.Midrange, ChannelSide.Left, 0.0),
            Level("tw-l", ChannelRole.Tweeter, ChannelSide.Left, 20.2),
            Level("tw-r", ChannelRole.Tweeter, ChannelSide.Right, 17.76),
        ];

        GainPlan plan = LevelPlanner.PlanGains(levels, 0.0, Steg);
        var byId = plan.Decisions.ToDictionary(d => d.ChannelId);

        // R = 0. The quieter side first, −17.76 → −18.0, then the difference, Q(−2.44) = −2.5, would ask −20.5 of the left: the
        // floor gives −20.0 and the left would end 0.44 dB louder at the seat. The left's own −20.2 dB is dialable (it rounds
        // to the floor), so no needed cut passes the range and the right gives the half step back: −17.5.
        Assert.Equal(-20.0, byId["tw-l"].GainDb);
        Assert.Equal(-17.5, byId["tw-r"].GainDb);
        Assert.False(byId["tw-l"].Clamped);
        double balance = (20.2 + byId["tw-l"].GainDb) - (17.76 + byId["tw-r"].GainDb);
        Assert.InRange(balance + 0.06, -1e-9, 1e-9);
        Assert.InRange(byId["tw-l"].PostGainOffsetDb!.Value - 0.2, -1e-9, 1e-9);
        Assert.InRange(byId["tw-r"].PostGainOffsetDb!.Value - 0.26, -1e-9, 1e-9);
        Assert.Equal(0.0, byId["mid-l"].GainDb);
        Assert.Empty(plan.Messages);
    }

    [Fact]
    public void PairWhoseLouderSideIsBeyondTheFloor_KeepsTheQuieterSideOnItsTarget_AndSaysSo()
    {
        ChannelLevel[] levels =
        [
            Level("mid-l", ChannelRole.Midrange, ChannelSide.Left, 0.0),
            Level("tw-l", ChannelRole.Tweeter, ChannelSide.Left, 21.0),
            Level("tw-r", ChannelRole.Tweeter, ChannelSide.Right, 17.76),
        ];

        GainPlan plan = LevelPlanner.PlanGains(levels, 0.0, Steg);
        var byId = plan.Decisions.ToDictionary(d => d.ChannelId);

        // −21 dB is past the floor: the left is clamped and reported; raising the right would only spread the shortfall.
        Assert.True(byId["tw-l"].Clamped);
        Assert.Equal(-20.0, byId["tw-l"].GainDb);
        Assert.Equal(-18.0, byId["tw-r"].GainDb);
        Assert.Equal(LevelCodes.CutBeyondRange, Assert.Single(plan.Messages).Code);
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
    public void ChannelExactlyThirtyDbBelowTheLoudest_IsLeftOut_AndOneAHundredthCloserIsLevelled()
    {
        // 2.01 − 30 is −27.990000000000002 in binary: a −27.99 dB channel is exactly 30 dB below only up to the representation,
        // and a plain "≤" would keep it. The threshold is inclusive, with 1e-9 dB of tolerance for exactly this.
        ChannelLevel[] atThreshold =
        [
            Level("tw-l", ChannelRole.Tweeter, ChannelSide.Left, 2.01),
            Level("mid-l", ChannelRole.Midrange, ChannelSide.Left, 0.0),
            Level("mid-c", ChannelRole.Midrange, ChannelSide.Mono, -27.99),
        ];
        ChannelLevel[] closer = [atThreshold[0], atThreshold[1], atThreshold[2] with { LevelOverTargetDb = -27.98 }];
        Assert.False(-27.99 <= 2.01 - 30.0, "the binary trap this case is about");

        GainPlan dead = LevelPlanner.PlanGains(atThreshold, 0.0, Steg);
        GainPlan live = LevelPlanner.PlanGains(closer, 0.0, Steg);

        GainDecision excluded = dead.Decisions.Single(d => d.ChannelId == "mid-c");
        Assert.True(excluded.Excluded);
        Assert.Equal(0.0, excluded.GainDb);
        Assert.Equal(0.0, dead.ReferenceLevelDb);
        Assert.Equal(-2.0, dead.Decisions.Single(d => d.ChannelId == "tw-l").GainDb);
        WizardMessage message = Assert.Single(dead.Messages);
        Assert.Equal(LevelCodes.ChannelDead, message.Code);
        Assert.Contains("mid-c está 30 dB abaixo", message.Message);

        // 29.99 dB below is still a channel: it anchors the target, and the others are cut as far as the range goes.
        Assert.False(live.Decisions.Single(d => d.ChannelId == "mid-c").Excluded);
        Assert.Equal(-27.98, live.ReferenceLevelDb);
        Assert.DoesNotContain(live.Messages, m => m.Code == LevelCodes.ChannelDead);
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

/// <summary>How a channel's level over the target is read (design C5): the 1/f-weighted energy mean, against oracles that
/// integrate the analytic response over ln f.</summary>
public class LevelPlannerMeasureTests
{
    private static readonly TargetCurve Flat = TargetCurve.CreateParametric(0.0, 0.0).Curve!;
    private static readonly LevelPlanOptions Options = new();

    private static FilterSetting Lr24(double hz) => new(CrossoverFilterFamily.LinkwitzRiley, 24, hz);

    private static LevelChannelInput Channel(
        string id, ChannelRole role, FilterSetting? hp, FilterSetting? lp, params LevelSpectrum[] spectra) =>
        new(id, role, role == ChannelRole.Subwoofer ? ChannelSide.Mono : ChannelSide.Left, hp, lp, 0.0,
            spectra.Select((s, i) => new LevelPointResponse($"p{i + 1}", s)).ToArray());

    [Fact]
    public void ResponseShiftedFromTheTarget_ReadsExactlyTheShift_WhateverItsPhase()
    {
        TargetCurve target = TargetCurve.CreateParametric(8.0, -2.0).Curve!;
        LevelSpectrum shifted = LevelAcoustics.Spectrum(0.5, 4_001, hz => target.LevelAt(hz) + 3.7, hz => hz / 37.0);

        ChannelLevelReading reading = LevelPlanner.MeasureLevel(
            Channel("mb-l", ChannelRole.Midbass, Lr24(70.0), Lr24(300.0), shifted), target, Options);

        Assert.Null(reading.ExclusionCode);
        Assert.InRange(reading.EnergyLevelDb!.Value - 3.7, -1e-9, 1e-9);
        Assert.InRange(reading.MedianLevelDb!.Value - 3.7, -1e-9, 1e-9);
        Assert.Equal(1, reading.PointsUsed);
    }

    [Fact]
    public void ModalPeakInTheSub_RaisesTheEnergyLevel_AndIsToldApartByTheMedian()
    {
        // A +10 dB cabin mode at 50 Hz, Q 5, on a sub 4 dB over the target, read over 30–80 Hz.
        Func<double, double> response = hz => 4.0 + LevelAcoustics.PeakingDb(hz, 50.0, 10.0, 5.0);
        LevelSpectrum spectrum = LevelAcoustics.Spectrum(0.25, 4_001, hz => response(hz));

        ChannelLevelReading reading = LevelPlanner.MeasureLevel(
            Channel("sub", ChannelRole.Subwoofer, null, Lr24(125.0), spectrum), Flat, Options);

        double oracle = LevelAcoustics.EnergyMeanDb(hz => Math.Pow(10.0, response(hz) / 10.0), 30.0, 80.0);
        Assert.Equal(new LevelBand(30.0, 80.0), reading.Band);
        Assert.InRange(reading.EnergyLevelDb!.Value - oracle, -0.02, 0.02);
        Assert.InRange(oracle, 7.9, 8.1);
        Assert.InRange(reading.MedianLevelDb!.Value, 5.5, 5.7);
        Assert.True(reading.EnergyLevelDb.Value - reading.MedianLevelDb.Value > Options.PeakBiasInfoDb);
    }

    [Fact]
    public void NarrowCancellationNotch_BarelyMovesTheEnergyLevel()
    {
        // A cancellation that reaches zero at 160 Hz, Q 25, in a midbass 1.5 dB over the target (band 99–212 Hz).
        Func<double, double> power = hz => Math.Pow(10.0, 1.5 / 10.0) * LevelAcoustics.NotchPower(hz, 160.0, 25.0);
        LevelSpectrum spectrum = LevelAcoustics.PowerSpectrum(0.25, 4_001, power);

        ChannelLevelReading reading = LevelPlanner.MeasureLevel(
            Channel("mb-l", ChannelRole.Midbass, Lr24(70.0), Lr24(300.0), spectrum), Flat, Options);

        double oracle = LevelAcoustics.EnergyMeanDb(power, 70.0 * Math.Sqrt(2.0), 300.0 / Math.Sqrt(2.0));
        Assert.InRange(reading.EnergyLevelDb!.Value - oracle, -0.02, 0.02);
        Assert.InRange(1.5 - reading.EnergyLevelDb.Value, 0.0, 0.5);
    }

    [Fact]
    public void EnergyMean_IsGainBalanceEngineWeightedBandLevel_WhenNoBinIsMissing()
    {
        const double width = 48_000.0 / 32_768.0;
        LevelSpectrum spectrum = LevelAcoustics.Spectrum(width, 16_385, hz => 3.0 * Math.Sin(Math.Log(hz)));
        var power = spectrum.Bins.Select(b => b is { } v ? (v.Real * v.Real) + (v.Imaginary * v.Imaginary) : 0.0).ToArray();

        ChannelLevelReading reading = LevelPlanner.MeasureLevel(
            Channel("mid-l", ChannelRole.Midrange, Lr24(300.0), Lr24(3_500.0), spectrum), Flat, Options);

        LevelBand band = reading.Band!.Value;
        double engine = GainBalanceEngine.WeightedBandLevelDb(power, width, band.LowHz, band.HighHz);
        Assert.InRange(reading.EnergyLevelDb!.Value - engine, -1e-9, 1e-9);
    }

    [Fact]
    public void MissingBins_AreLeftOut_UntilLessThanHalfTheBandCarriesData()
    {
        // Band 99–212 Hz: bins at 100–130 Hz missing is a third of the 1/f weight; 100–180 Hz missing is most of it.
        LevelSpectrum someMissing = LevelAcoustics.Spectrum(0.25, 4_001, hz => hz is > 100.0 and < 130.0 ? null : 2.0);
        LevelSpectrum mostMissing = LevelAcoustics.Spectrum(0.25, 4_001, hz => hz is > 100.0 and < 180.0 ? null : 2.0);

        ChannelLevelReading some = LevelPlanner.MeasureLevel(
            Channel("mb-l", ChannelRole.Midbass, Lr24(70.0), Lr24(300.0), someMissing), Flat, Options);
        ChannelLevelReading most = LevelPlanner.MeasureLevel(
            Channel("mb-l", ChannelRole.Midbass, Lr24(70.0), Lr24(300.0), mostMissing), Flat, Options);

        Assert.InRange(some.EnergyLevelDb!.Value - 2.0, -1e-9, 1e-9);
        Assert.Null(most.EnergyLevelDb);
        Assert.Equal(LevelCodes.NoData, most.ExclusionCode);
    }

    [Fact]
    public void SilentPointsAndPointsWithoutData_GiveNoLevel_AndSaySo()
    {
        LevelSpectrum silent = LevelAcoustics.PowerSpectrum(0.25, 4_001, _ => 0.0);
        LevelSpectrum empty = LevelAcoustics.Spectrum(0.25, 4_001, _ => null);

        ChannelLevelReading quiet = LevelPlanner.MeasureLevel(
            Channel("sub", ChannelRole.Subwoofer, null, Lr24(80.0), silent), Flat, Options);
        ChannelLevelReading none = LevelPlanner.MeasureLevel(
            Channel("sub", ChannelRole.Subwoofer, null, Lr24(80.0), empty), Flat, Options);

        Assert.Equal(LevelCodes.NoSignal, quiet.ExclusionCode);
        Assert.Equal(LevelCodes.NoData, none.ExclusionCode);
        Assert.Null(quiet.EnergyLevelDb);
        Assert.Equal(0, none.PointsUsed);
    }

    [Fact]
    public void LevelIsTheMedianOverThePoints_SoOnePointInAModeDoesNotSetIt()
    {
        ChannelLevelReading reading = LevelPlanner.MeasureLevel(
            Channel("mb-l", ChannelRole.Midbass, Lr24(70.0), Lr24(300.0),
                LevelAcoustics.Spectrum(0.25, 4_001, _ => 1.0),
                LevelAcoustics.Spectrum(0.25, 4_001, _ => 2.0),
                LevelAcoustics.Spectrum(0.25, 4_001, _ => 9.0)),
            Flat, Options);

        Assert.InRange(reading.EnergyLevelDb!.Value - 2.0, -1e-9, 1e-9);
        Assert.Equal(3, reading.PointsUsed);
    }

    [Fact]
    public void NarrowSubBand_IsReadOnTheCornersAndFlagged()
    {
        ChannelLevelReading reading = LevelPlanner.MeasureLevel(
            Channel("sub", ChannelRole.Subwoofer, null, Lr24(45.0), LevelAcoustics.Spectrum(0.25, 4_001, _ => 0.0)),
            Flat, Options);

        Assert.True(reading.BandFallback);
        Assert.Equal(new LevelBand(30.0, 45.0), reading.Band);
        Assert.InRange(reading.EnergyLevelDb!.Value, -1e-9, 1e-9);
    }

    [Fact]
    public void MalformedPoints_AreProgrammingErrors()
    {
        LevelSpectrum spectrum = LevelAcoustics.Spectrum(0.25, 4_001, _ => 0.0);
        var duplicate = new LevelChannelInput("mb-l", ChannelRole.Midbass, ChannelSide.Left, null, null, 0.0,
            [new LevelPointResponse("p1", spectrum), new LevelPointResponse("p1", spectrum)]);
        var badWidth = new LevelChannelInput("mb-l", ChannelRole.Midbass, ChannelSide.Left, null, null, 0.0,
            [new LevelPointResponse("p1", spectrum with { BinWidthHz = 0.0 })]);

        Assert.Throws<ArgumentException>(() => LevelPlanner.MeasureLevel(duplicate, Flat, Options));
        Assert.Throws<ArgumentException>(() => LevelPlanner.MeasureLevel(badWidth, Flat, Options));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            LevelPlanner.MeasureLevel(duplicate, Flat, Options with { MinWeightCoverage = 0.0 }));
    }
}

/// <summary>The residual table of a channel and of the system (Req. 18.9), against band energies integrated over ln f.</summary>
public class LevelPlannerResidualTests
{
    private static readonly TargetCurve Flat = TargetCurve.CreateParametric(0.0, 0.0).Curve!;
    private const double Width = 48_000.0 / 32_768.0;
    private const int Count = 16_385;

    private static FilterSetting Lr24(double hz) => new(CrossoverFilterFamily.LinkwitzRiley, 24, hz);

    private static LevelChannelInput Channel(
        string id, ChannelRole role, FilterSetting? hp, FilterSetting? lp, params (string Point, LevelSpectrum Spectrum)[] points) =>
        new(id, role, ChannelSide.Left, hp, lp, 0.0, points.Select(p => new LevelPointResponse(p.Point, p.Spectrum)).ToArray());

    private static (double From, double To) ReadOn(int n, LevelBand band)
    {
        (_, double low, double high) = LevelAcoustics.IsoBand(n);
        return (Math.Max(Math.Max(low, 20.0), band.LowHz), Math.Min(Math.Min(high, 20_000.0), band.HighHz));
    }

    [Fact]
    public void ShiftedChannel_ReadsZeroOnItsOwnBands_AndNothingOnTheOthers()
    {
        LevelBand band = LevelBands.For(ChannelRole.Midbass, Lr24(70.0), Lr24(300.0), Flat).Band!.Value;
        LevelChannelInput channel = Channel("mb-l", ChannelRole.Midbass, Lr24(70.0), Lr24(300.0),
            ("p1", LevelAcoustics.Spectrum(0.25, 4_001, _ => 6.5)));

        IReadOnlyList<double?> residual = ResidualDeviation.ChannelBands(channel, band, Flat);

        // 99–212 Hz holds at least half of the 100, 125, 160 and 200 Hz bands.
        int[] own = [7, 8, 9, 10];
        for (int n = 0; n < ThirdOctaveBands.Count; n++)
        {
            Assert.Equal(own.Contains(n), residual[n].HasValue);
        }

        Assert.All(own, n => Assert.InRange(residual[n]!.Value, -1e-9, 1e-9));
    }

    [Fact]
    public void ModalPeakInTheSub_ShowsInItsBand_AsTheIntegratedEnergySays()
    {
        Func<double, double> power = hz => Math.Pow(10.0, (4.0 + LevelAcoustics.PeakingDb(hz, 50.0, 10.0, 5.0)) / 10.0);
        LevelBand band = new(30.0, 80.0);

        // 0.02 Hz bins read the narrow sub bands (5.5 Hz wide at 31.5 Hz) to within 0.002 dB of the integral; at 0.25 Hz the
        // bin edges alone move the 40 and 63 Hz bands by about 0.03 dB, which is the reader's grid and not the table's rule.
        LevelChannelInput sub = Channel("sub", ChannelRole.Subwoofer, null, Lr24(125.0),
            ("p1", LevelAcoustics.PowerSpectrum(0.02, 5_001, power)));

        IReadOnlyList<double?> residual = ResidualDeviation.ChannelBands(sub, band, Flat);

        int[] own = [2, 3, 4, 5, 6];
        double[] oracle = own.Select(n =>
        {
            (double from, double to) = ReadOn(n, band);
            return LevelAcoustics.EnergyMeanDb(power, from, to);
        }).ToArray();
        double leveling = LevelAcoustics.Median(oracle);
        for (int i = 0; i < own.Length; i++)
        {
            Assert.InRange(residual[own[i]]!.Value - (oracle[i] - leveling), -0.02, 0.02);
        }

        Assert.True(residual[4]!.Value > 3.0, "the 50 Hz band carries the mode");
        Assert.Equal(residual[4], own.Select(n => residual[n]).Max());
    }

    [Fact]
    public void NarrowCancellation_ReadsASmallBoundedDip_NotAHoleToFill()
    {
        Func<double, double> power = hz => Math.Pow(10.0, 1.5 / 10.0) * LevelAcoustics.NotchPower(hz, 160.0, 25.0);
        LevelBand band = LevelBands.For(ChannelRole.Midbass, Lr24(70.0), Lr24(300.0), Flat).Band!.Value;
        LevelChannelInput midbass = Channel("mb-l", ChannelRole.Midbass, Lr24(70.0), Lr24(300.0),
            ("p1", LevelAcoustics.PowerSpectrum(0.25, 4_001, power)));

        IReadOnlyList<double?> residual = ResidualDeviation.ChannelBands(midbass, band, Flat);

        int[] own = [7, 8, 9, 10];
        double[] oracle = own.Select(n =>
        {
            (double from, double to) = ReadOn(n, band);
            return LevelAcoustics.EnergyMeanDb(power, from, to);
        }).ToArray();
        double expected160 = oracle[2] - LevelAcoustics.Median(oracle);
        Assert.InRange(residual[9]!.Value - expected160, -0.05, 0.05);
        Assert.InRange(residual[9]!.Value, -3.0, 0.0);
    }

    private static Complex Lr24Response(CrossoverKind kind, double hz) =>
        CrossoverFilter.Response(
            new CrossoverSpec(
                kind,
                LowPassEdge: kind == CrossoverKind.LowPass ? new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, 2_000.0, 24) : null,
                HighPassEdge: kind == CrossoverKind.HighPass ? new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, 2_000.0, 24) : null),
            hz,
            192_000);

    private static LevelChannelInput[] Lr24Pair(bool invertUpper, string upperPoint = "p1") =>
    [
        Channel("mid-l", ChannelRole.Midrange, null, Lr24(2_000.0),
            ("p1", LevelAcoustics.ComplexSpectrum(Width, Count, hz => Lr24Response(CrossoverKind.LowPass, hz)))),
        Channel("tw-l", ChannelRole.Tweeter, Lr24(2_000.0), null,
            (upperPoint, LevelAcoustics.ComplexSpectrum(Width, Count,
                hz => (invertUpper ? -1.0 : 1.0) * Lr24Response(CrossoverKind.HighPass, hz)))),
    ];

    private static readonly Dictionary<string, double> ZeroGains = new() { ["mid-l"] = 0.0, ["tw-l"] = 0.0 };

    [Fact]
    public void AlignedLr24Pair_SumsFlat_AndAnInvertedOneOpensAHoleAtTheCrossing()
    {
        var messages = new List<WizardMessage>();

        IReadOnlyList<double?> aligned = ResidualDeviation.SystemBands(Lr24Pair(false), ZeroGains, Flat, new LevelPlanOptions(), messages);
        IReadOnlyList<double?> inverted = ResidualDeviation.SystemBands(Lr24Pair(true), ZeroGains, Flat, new LevelPlanOptions(), messages);

        Assert.All(aligned, value => Assert.InRange(value!.Value, -0.05, 0.05));
        Assert.True(inverted[20]!.Value < -6.0, $"2 kHz band read {inverted[20]} dB");
        Assert.Empty(messages);
    }

    [Fact]
    public void SystemSum_AppliesEachChannelsGain()
    {
        var gains = new Dictionary<string, double> { ["mid-l"] = 0.0, ["tw-l"] = -6.02 };

        IReadOnlyList<double?> residual = ResidualDeviation.SystemBands(Lr24Pair(false), gains, Flat, new LevelPlanOptions(), []);

        // The tweeter's half of the sum is 6.02 dB down: 10 kHz against 300 Hz.
        Assert.InRange(residual[27]!.Value - residual[12]!.Value + 6.02, -0.1, 0.1);
    }

    [Fact]
    public void SystemWithoutACommonPointOrWithMixedReads_IsLeftEmptyAndSaidSo()
    {
        var noCommon = new List<WizardMessage>();
        IReadOnlyList<double?> apart = ResidualDeviation.SystemBands(
            Lr24Pair(false, upperPoint: "p9"), ZeroGains, Flat, new LevelPlanOptions(), noCommon);

        LevelChannelInput[] mixed = Lr24Pair(false);
        mixed[1] = mixed[1] with
        {
            Points = [new LevelPointResponse("p1", LevelAcoustics.Spectrum(Width * 2.0, Count, _ => 0.0))]
        };
        var layout = new List<WizardMessage>();
        IReadOnlyList<double?> mixedRead = ResidualDeviation.SystemBands(mixed, ZeroGains, Flat, new LevelPlanOptions(), layout);

        Assert.All(apart, value => Assert.Null(value));
        Assert.Equal(LevelCodes.SystemNoCommonPoint, Assert.Single(noCommon).Code);
        Assert.All(mixedRead, value => Assert.Null(value));
        WizardMessage warning = Assert.Single(layout);
        Assert.Equal(LevelCodes.SystemLayout, warning.Code);
        Assert.Contains("p1", warning.Message);
    }
}
