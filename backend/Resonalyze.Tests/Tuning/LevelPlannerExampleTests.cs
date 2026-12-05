using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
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
