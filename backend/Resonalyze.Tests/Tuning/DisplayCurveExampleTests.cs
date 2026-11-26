using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Distortion;
using Xunit;
namespace Resonalyze.Tests.Tuning;

/// <summary>Example tests of the display curves (Req. 5.3, 5.6, 5.9, 5.13): smoothing codes, constant coherence, JSON
/// nulls, the detrend reading of a pure delay and the system curves of a studio run.</summary>
public sealed class DisplayCurveExampleTests
{
    // A pure delay must read back through the phase detrend (Req. 5.3). The reader is an energy centroid of the excess
    // response inside the Tukey gate, so it lands close to the arrival rather than exactly on it.
    private const double PureDelayMs = 2.5;
    private const double DetrendToleranceMs = 0.5;

    [Fact]
    public void SmoothingCodes_MapToOneOfNOclaiveWithSixAsDefault()
    {
        Assert.Equal(6, DisplayOptions.DefaultSmoothingCode);
        Assert.Equal(6, new DisplayOptions().ResolvedSmoothingCode);
        Assert.Equal(1.0 / 6.0, new DisplayOptions().SmoothingOctaves, 1e-12);

        foreach (int code in new[] { 1, 3, 6, 12, 24, 48 })
        {
            var options = new DisplayOptions(SmoothingCode: code);
            Assert.Equal(1.0 / code, options.SmoothingOctaves, 1e-12);
            Assert.True(options.HasAcceptedSmoothingCode);
        }

        // 0 is no smoothing; the psychoacoustic code keeps its own width below 100 Hz.
        Assert.Equal(0.0, new DisplayOptions(SmoothingCode: 0).SmoothingOctaves);
        var psychoacoustic = new DisplayOptions(SmoothingCode: SpectrumSmoothing.PsychoacousticCode);
        Assert.True(psychoacoustic.HasAcceptedSmoothingCode);
        Assert.Equal(1.0 / 3.0, SpectrumSmoothing.PsychoacousticOctaves(80.0), 1e-12);

        // Codes outside the list are refused rather than silently quantized.
        Assert.False(new DisplayOptions(SmoothingCode: 7).HasAcceptedSmoothingCode);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => DisplayCurveBuilder.Shared.Build(
                BuildView(), DisplayCurveGenerators.ConstantCoherence(0.9), new DisplayOptions(SmoothingCode: 7)));

        Assert.Equal(
            DisplayCurveBuilder.AcceptedSmoothingCodes,
            AnalysisEndpoints.AcceptedSmoothingCodes);
    }

    [Fact]
    public void ConstantCoherence_StaysConstantOnTheGrid()
    {
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.DelayedBandImpulse(PureDelayMs);
        double[] coherence = DisplayCurveGenerators.ConstantCoherence(0.83);

        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, peakIndex, 48_000, 40.0, 16_000.0),
            coherence,
            new DisplayOptions());

        foreach (CurveValue point in curves.Coherence)
        {
            Assert.True(point.HasValue, $"A coerência ficou nula em {point.X} Hz.");
            Assert.Equal(0.83, point.Y!.Value, 3);
        }
    }

    [Fact]
    public void Curves_SerializeNullsInsteadOfDroppingPoints()
    {
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.DelayedBandImpulse(PureDelayMs);

        // The measured band is 300 Hz…3 kHz: every grid point outside it must be a serialized null.
        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, peakIndex, 48_000, 300.0, 3_000.0),
            DisplayCurveGenerators.ConstantCoherence(0.95),
            new DisplayOptions());

        string json = JsonSerializer.Serialize(CurveValue.ToPairs(curves.Magnitude));
        Assert.Contains("null", json, StringComparison.Ordinal);

        List<double?[]> pairs = JsonSerializer.Deserialize<List<double?[]>>(json)!;
        Assert.Equal(curves.Magnitude.Count, pairs.Count);
        for (int i = 0; i < pairs.Count; i++)
        {
            Assert.Equal(curves.Magnitude[i].X, pairs[i][0]!.Value, 12);
            if (curves.Magnitude[i].Y is null)
            {
                Assert.Null(pairs[i][1]);
            }
            else
            {
                Assert.Equal(curves.Magnitude[i].Y!.Value, pairs[i][1]!.Value, 9);
            }
        }

        // The grid itself never disappears: one point per Grade_Log frequency, in order.
        Assert.Equal(LogGrid.Count, curves.Magnitude.Count);
        Assert.Equal(LogGrid.Count, curves.Phase.Count);
    }

    [Fact]
    public void PhaseDetrend_ReadsTheArrivalOfAPureDelay()
    {
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.FlatPureDelay(PureDelayMs);

        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, peakIndex, 48_000, 20.0, 20_000.0),
            null,
            new DisplayOptions());

        Assert.InRange(curves.PhaseDetrendMs, PureDelayMs - DetrendToleranceMs, PureDelayMs + DetrendToleranceMs);
    }

    [Fact]
    public void DemonstrationSuite_CarriesKnownDistortionOnTheSubAndTheMidbasses()
    {
        // The suite's sub and front mid-basses carry a known harmonic analysis (Req. 8.6), so the distortion view has
        // something real to show without playing a sweep.
        MeasurementSessionStore.GenerateAutomotiveSuite();

        StoredMeasurementRecord sub = MeasurementSessionStore.TryGet("car-sub-mono")!;
        DistortionRecord distortion = Assert.IsType<DistortionRecord>(sub.Distortion);
        Assert.Equal(LogGrid.Count, distortion.FrequenciesHz.Length);
        Assert.True(distortion.HarmonicRatio.ContainsKey(2));
        Assert.True(distortion.HarmonicRatio.ContainsKey(3));

        // Every point is null outside the driver's band and above the harmonic's own product, never zero.
        Assert.Contains(distortion.HarmonicRatio[2], value => value is null);
        Assert.Contains(distortion.HarmonicRatio[2], value => value is not null);

        Assert.NotNull(MeasurementSessionStore.TryGet("car-midbass-fl")!.Distortion);
        Assert.NotNull(MeasurementSessionStore.TryGet("car-midbass-fr")!.Distortion);

        // A driver outside the two gets none, which the view reads as "not analyzed".
        Assert.Null(MeasurementSessionStore.TryGet("car-tweeter-fl")!.Distortion);
    }

    [Fact]
    public void SystemCurvesOfAStudioRun_ComeOffTheGradeLog()
    {
        List<MeasurementDisplayDto> suite = MeasurementSessionStore.GenerateAutomotiveSuite();
        Assert.NotEmpty(suite);

        foreach (MeasurementDisplayDto dto in suite)
        {
            Assert.Equal(LogGrid.Count, dto.Magnitude.Count);
            Assert.Equal(LogGrid.Count, dto.Phase.Count);
            Assert.Equal(LogGrid.Count, dto.GroupDelay.Count);

            // The X values are the Grade_Log itself, unrounded (Req. 5.8).
            for (int i = 0; i < LogGrid.Count; i++)
            {
                Assert.Equal(LogGrid.Default[i], dto.Magnitude[i][0]!.Value, 12);
                Assert.Equal(LogGrid.Default[i], dto.Phase[i][0]!.Value, 12);
            }

            Assert.Equal(DisplayOptions.DefaultSmoothingCode, dto.SmoothingCode);
            Assert.True(dto.ImpulsePeakValue > 0.0);
        }
    }

    [Fact]
    public void SystemCurvesOfAnAutoAlignRun_AreOnTheGradeLogToo()
    {
        // The same shape the app posts: the synthetic suite's channels, then a run of the studio engine.
        List<MeasurementDisplayDto> suite = MeasurementSessionStore.GenerateAutomotiveSuite();
        var request = new AutoAlignStudioRequest
        {
            Channels = suite.Select(ToVirtualChannel).ToList(),
            TuneBothSides = true,
            BalanceGains = true,
            ProcessorSampleRate = 48_000,
            SmoothingInverseOctaves = 12
        };

        AutoAlignStudioResponse response = AutoAlignmentService.RunAutoAlign(request);
        Assert.True(response.Success);

        // Before and after sums, both on the Grade_Log (Req. 5.13).
        foreach (List<double?[]> curve in new[]
        {
            response.SumMagnitudeBefore, response.SumMagnitudeAfter,
            response.SumPhaseBefore, response.SumPhaseAfter,
            response.LeftSumMagnitudeAfter, response.RightSumMagnitudeAfter
        })
        {
            Assert.Equal(LogGrid.Count, curve.Count);
            for (int i = 0; i < LogGrid.Count; i++)
            {
                Assert.Equal(LogGrid.Default[i], curve[i][0]!.Value, 12);
            }
        }

        // The per-channel curves of the run carry the same grid.
        foreach (ProcessedChannelCurveDto channel in response.ChannelCurvesAfter)
        {
            Assert.Equal(LogGrid.Count, channel.Magnitude.Count);
            Assert.Equal(LogGrid.Count, channel.Phase.Count);
            Assert.Equal(LogGrid.Count, channel.GroupDelay.Count);
        }
    }

    private static VirtualChannelDto ToVirtualChannel(MeasurementDisplayDto dto) => new()
    {
        Id = dto.Id,
        Name = dto.Name,
        MeasurementId = dto.Id,
        SampleRate = dto.SampleRate,
        ProcessorSampleRate = 48_000,
        Role = dto.SuggestedRole ?? "Midbass",
        Side = dto.SuggestedSide ?? "Left",
        Zone = dto.SuggestedZone == "Sub" ? "Subwoofer" : dto.SuggestedZone ?? "Front",
        Enabled = true
    };

    private static MeasurementView BuildView()
    {
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.DelayedBandImpulse(PureDelayMs);
        return new MeasurementView(impulse, peakIndex, 48_000, 40.0, 16_000.0);
    }
}
