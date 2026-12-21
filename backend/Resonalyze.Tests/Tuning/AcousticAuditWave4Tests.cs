using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests for Wave 4 of the independent acoustic engine audit (M11, M12, M13, M17).
/// </summary>
public sealed class AcousticAuditWave4Tests
{
    [Fact]
    public void M11_JunctionReaderSum_ThrowsWhenGridsHaveSameLengthButDifferentFrequencies()
    {
        var freqsA = new double[] { 40.0, 80.0, 160.0 };
        var freqsB = new double[] { 50.0, 100.0, 200.0 };
        var ones = new Complex?[] { Complex.One, Complex.One, Complex.One };

        var specA = new PointSpectrum(freqsA, ones, 48_000);
        var specB = new PointSpectrum(freqsB, ones, 48_000);

        Assert.Throws<ArgumentException>(() => JunctionReader.Sum(specA, specB));

        PointSpectrum valid = JunctionReader.Sum(specA, new PointSpectrum(freqsA, ones, 48_000));
        Assert.Equal(2.0, valid.Values[0]!.Value.Real, 9);
    }

    [Fact]
    public void M11_SumPredictorSum_ThrowsWhenChannelPlantsHaveMismatchedFrequencyGrids()
    {
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        var freqsA = new double[] { 40.0, 80.0, 160.0 };
        var freqsB = new double[] { 50.0, 100.0, 200.0 };
        var ones = new Complex?[] { Complex.One, Complex.One, Complex.One };

        var plants = new[]
        {
            new ChannelPlant("sub", "p5", new PointSpectrum(freqsA, ones, 48_000)),
            new ChannelPlant("mb-l", "p5", new PointSpectrum(freqsB, ones, 48_000))
        };
        var chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal)
        {
            ["sub"] = new ChannelChain(),
            ["mb-l"] = new ChannelChain()
        };

        Assert.Throws<ArgumentException>(() =>
            SumPredictor.Sum(profile, plants, chains, new[] { "sub", "mb-l" }, "p5"));
    }

    [Fact]
    public void M12_CrossoverCandidateSpace_UsesProfileProcessorSampleRateInsteadOfHardcoded192k()
    {
        DeviceProfile steg = DeviceProfile.FromPreset("steg-ss-dsp12");
        DeviceProfile profile48k = steg with
        {
            Grid = steg.Grid with { ProcessorSampleRateHz = 48_000 }
        };

        IReadOnlyList<JunctionTuneOptions> groups =
            CrossoverCandidateSpace.TuneOptionGroups(profile48k, 200.0, 500.0);
        Assert.NotEmpty(groups);
        Assert.All(groups, g => Assert.Equal(48_000, g.ProcessorSampleRateHz));

        CrossoverAutoSetupOptions setup = CrossoverCandidateSpace.AutoSetupOptions(profile48k, 48_000);
        Assert.Equal(48_000, setup.ProcessorSampleRateHz);
    }

    [Fact]
    public void M13_BassRefinement_PreservesSubLowPassAbove125HzUpTo200HzWhileCappingMidbassHighPassAt125Hz()
    {
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        var subLp160 = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 160.0);
        var mbHp100 = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 100.0);

        // Passing bounds: null (as CrossoverPlanner now does) refines subLp in [40, 200] and mbHp in [40, 125].
        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> refined =
            CrossoverCandidateSpace.Refine(profile, (subLp160, mbHp100));

        Assert.NotEmpty(refined);
        Assert.Contains(refined, p => p.SubLp.FrequencyHz > 160.0 && p.SubLp.FrequencyHz <= 200.0);
        Assert.All(refined, p => Assert.InRange(p.SubLp.FrequencyHz, 40.0, 200.0));
        Assert.All(refined, p => Assert.InRange(p.MbHp.FrequencyHz, 40.0, 125.0));
    }

    [Fact]
    public void M17_PolarityCheck_PairCheck_ReturnsNotEvaluatedForNaNInfinityAndOutOfRangeConfidence()
    {
        Assert.Equal(CheckStatus.NotEvaluated, PolarityCheck.PairCheck(
            PolarityEstimate.Positive, PolarityEstimate.Negative, double.NaN, 0.9).Status);
        Assert.Equal(CheckStatus.NotEvaluated, PolarityCheck.PairCheck(
            PolarityEstimate.Positive, PolarityEstimate.Negative, 0.9, double.NaN).Status);
        Assert.Equal(CheckStatus.NotEvaluated, PolarityCheck.PairCheck(
            PolarityEstimate.Positive, PolarityEstimate.Negative, double.PositiveInfinity, 0.9).Status);
        Assert.Equal(CheckStatus.NotEvaluated, PolarityCheck.PairCheck(
            PolarityEstimate.Positive, PolarityEstimate.Negative, -0.1, 0.9).Status);
        Assert.Equal(CheckStatus.NotEvaluated, PolarityCheck.PairCheck(
            PolarityEstimate.Positive, PolarityEstimate.Negative, 1.5, 0.9).Status);

        // Valid confidences still raise Warning when opposite and Passed when coherent.
        Assert.Equal(CheckStatus.Warning, PolarityCheck.PairCheck(
            PolarityEstimate.Positive, PolarityEstimate.Negative, 0.85, 0.85).Status);
        Assert.Equal(CheckStatus.Passed, PolarityCheck.PairCheck(
            PolarityEstimate.Positive, PolarityEstimate.Positive, 0.85, 0.85).Status);
    }
}
