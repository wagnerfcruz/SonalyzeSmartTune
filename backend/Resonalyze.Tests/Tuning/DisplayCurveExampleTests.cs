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
        const double Low = 40.0;
        const double High = 16_000.0;
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.DelayedBandImpulse(PureDelayMs);
        double[] coherence = DisplayCurveGenerators.ConstantCoherence(0.83);

        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, peakIndex, 48_000, Low, High),
            coherence,
            new DisplayOptions());

        // Inside the capture's coverage it stays constant; outside it is a null, like every other frequency curve
        // (Req. 5.6, 5.7).
        int inside = 0;
        foreach (CurveValue point in curves.Coherence)
        {
            if (point.X < Low || point.X > High)
            {
                Assert.False(point.HasValue, $"A coerência tem valor fora da cobertura em {point.X} Hz.");
                continue;
            }

            inside++;
            Assert.True(point.HasValue, $"A coerência ficou nula em {point.X} Hz, dentro da cobertura.");
            Assert.Equal(0.83, point.Y!.Value, 3);
        }

        Assert.True(inside > LogGrid.Count / 2, $"Só {inside} pontos de coerência dentro da cobertura.");

        // Every accepted smoothing width keeps it constant, including the widest and the psychoacoustic code (Req. 5.6).
        foreach (int code in DisplayCurveBuilder.AcceptedSmoothingCodes)
        {
            DisplayCurves smoothed = DisplayCurveBuilder.Shared.Build(
                new MeasurementView(impulse, peakIndex, 48_000, Low, High),
                coherence,
                new DisplayOptions(SmoothingCode: code));

            foreach (CurveValue point in smoothed.Coherence)
            {
                if (point.X < Low || point.X > High)
                {
                    continue;
                }

                Assert.True(point.HasValue, $"Código {code}: coerência nula em {point.X} Hz.");
                Assert.Equal(0.83, point.Y!.Value, 3);
            }
        }

        // And it stays inside [0, 1] for a value that starts outside it.
        DisplayCurves clamped = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, peakIndex, 48_000, Low, High),
            DisplayCurveGenerators.ConstantCoherence(1.4),
            new DisplayOptions());

        foreach (CurveValue point in clamped.Coherence)
        {
            if (point.HasValue)
            {
                Assert.InRange(point.Y!.Value, 0.0, 1.0);
            }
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

        // The forbidden encodings never appear: a missing point is null, not 0 or NaN (Req. 5.16).
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);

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

        // A null point is never written as the number zero: count the nulls in the JSON text and match them to the
        // curve, so a zero could not masquerade as "no data".
        int nullsInCurve = curves.Magnitude.Count(point => !point.HasValue);
        Assert.Equal(nullsInCurve, CountJsonNulls(json));

        // The grid itself never disappears: one point per Grade_Log frequency, in order.
        Assert.Equal(LogGrid.Count, curves.Magnitude.Count);
        Assert.Equal(LogGrid.Count, curves.Phase.Count);

        // Every frequency curve of the same capture survives the same round trip with its nulls in place.
        foreach (IReadOnlyList<CurveValue> curve in new[]
        {
            curves.Phase, curves.GroupDelay, curves.Coherence, curves.MinimumPhase, curves.ExcessPhase
        })
        {
            List<double?[]> roundTrip = JsonSerializer.Deserialize<List<double?[]>>(
                JsonSerializer.Serialize(CurveValue.ToPairs(curve)))!;
            Assert.Equal(curve.Count, roundTrip.Count);
            for (int i = 0; i < curve.Count; i++)
            {
                Assert.Equal(curve[i].HasValue, roundTrip[i][1] is not null);
            }
        }
    }

    private static int CountJsonNulls(string json)
    {
        int count = 0;
        int index = 0;
        while ((index = json.IndexOf("null", index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += 4;
        }

        return count;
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

        // The delay is removed from the slope, so the delivered phase no longer grows with frequency: between 1 and
        // 4 kHz it must stay inside a couple of turns instead of the ~27 turns the raw delay alone would add.
        CurveValue atOneKilohertz = curves.Phase.First(point => point.X >= 1_000.0);
        CurveValue atFourKilohertz = curves.Phase.First(point => point.X >= 4_000.0);
        Assert.NotNull(atOneKilohertz.Y);
        Assert.NotNull(atFourKilohertz.Y);
        double drift = Math.Abs(atFourKilohertz.Y!.Value - atOneKilohertz.Y!.Value);
        Assert.True(
            drift < 720.0,
            $"A fase derivou {drift:0}° de 1 a 4 kHz: o tempo de chegada não foi removido.");

        // The same reading holds at another rate and another delay, so it is not a coincidence of 2,5 ms at 48 kHz.
        foreach ((double delayMs, int rate) in new[] { (1.25, 96_000), (7.3, 48_000) })
        {
            (double[] other, int otherPeak) = DisplayCurveGenerators.FlatPureDelay(delayMs, rate);
            DisplayCurves otherCurves = DisplayCurveBuilder.Shared.Build(
                new MeasurementView(other, otherPeak, rate, 20.0, 20_000.0),
                null,
                new DisplayOptions());

            Assert.InRange(otherCurves.PhaseDetrendMs, delayMs - DetrendToleranceMs, delayMs + DetrendToleranceMs);
        }
    }

    [Fact]
    public void PhaseBeforeTheFirstReliableBin_StaysInvalidInsteadOfPublishingAWrongBranch()
    {
        // Req. 5.4/5.7/5.15: a bin the DSP has not yet anchored is not a reading. Before the first reliable bin the
        // unwrap has no anchor to place the branch, so publishing the wrapped value there invents phase whose 2π branch
        // is arbitrary; the resampling then bridges two of those bins and the delivered curve jumps more than 180°
        // between neighbours that were never measured. Butterworth 48 dB/oct, corners 371.6 Hz and 11412.3 Hz, τ = 2 ms.
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.BandPassDelay(
            CrossoverFilterFamily.Butterworth, 48, 371.6, 11412.3, 2.0, 48_000, 32_768);

        // Full declared band: the failure is in the unwrap itself, not in the masking of unmeasured bands.
        var view = new MeasurementView(impulse, peakIndex, 48_000, 20.0, 20_000.0);
        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            view,
            null,
            new DisplayOptions(SmoothingCode: 0));

        double worstStep = 0.0;
        double worstAtHz = 0.0;
        for (int i = 1; i < curves.Phase.Count; i++)
        {
            CurveValue before = curves.Phase[i - 1];
            CurveValue current = curves.Phase[i];
            if (!before.HasValue || !current.HasValue)
            {
                continue;
            }

            double step = Math.Abs(current.Y!.Value - before.Y!.Value);
            if (step > worstStep)
            {
                worstStep = step;
                worstAtHz = current.X;
            }
        }

        Assert.True(
            worstStep < 180.0,
            $"A fase saltou {worstStep:0.000}° em {worstAtHz:0.###} Hz, antes da primeira âncora confiável.");

        // The measured part still carries phase: the fix may not empty the curve.
        Assert.True(
            curves.Phase.Count(point => point.HasValue) > LogGrid.Count / 4,
            "A fase ficou quase toda nula na banda medida.");
    }

    [Fact]
    public void CurvesOutsideTheDeclaredCoverage_AreNullOnEveryFrequencyCurve()
    {
        // Req. 5.7: a band the capture did not cover carries no reading, whatever the internal curve holds. The
        // magnitude was already masked; every other frequency curve has to follow the same rule.
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.BandPassDelay(
            CrossoverFilterFamily.Butterworth, 48, 371.6, 11412.3, 2.0, 48_000, 32_768);

        const double Low = 371.6;
        const double High = 11_412.3;
        var view = new MeasurementView(impulse, peakIndex, 48_000, Low, High);
        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            view,
            DisplayCurveGenerators.ConstantCoherence(0.95),
            new DisplayOptions(SmoothingCode: 0));

        foreach ((string name, IReadOnlyList<CurveValue> curve) in new (string, IReadOnlyList<CurveValue>)[]
        {
            ("magnitude", curves.Magnitude),
            ("phase", curves.Phase),
            ("minimum phase", curves.MinimumPhase),
            ("excess phase", curves.ExcessPhase),
            ("group delay", curves.GroupDelay),
            ("minimum group delay", curves.MinimumGroupDelay),
            ("excess group delay", curves.ExcessGroupDelay),
            ("coherence", curves.Coherence)
        })
        {
            foreach (CurveValue point in curve)
            {
                if (point.X < Low || point.X > High)
                {
                    Assert.False(
                        point.HasValue,
                        $"{name} tem {point.Y:0.###} em {point.X:0.###} Hz, fora da cobertura {Low}–{High} Hz.");
                }
            }
        }

        // Inside the coverage the curves keep their readings.
        Assert.Contains(curves.Phase, point => point.HasValue && point.X > 1_000.0 && point.X < 5_000.0);
        Assert.Contains(curves.GroupDelay, point => point.HasValue && point.X > 1_000.0 && point.X < 5_000.0);

        // The wrapped phase follows the same rule: no break point carries a value outside the coverage either.
        foreach (CurveValue point in curves.PhaseWrapped)
        {
            if (point.X < Low || point.X > High)
            {
                Assert.False(point.HasValue, $"A fase embrulhada tem valor fora da cobertura em {point.X:0.###} Hz.");
            }
        }
    }

    [Fact]
    public void CoverageEdge_ForgivesOnlyFloatingPointRounding()
    {
        // The Grade_Log's first and last frequencies come out as 20.000000000000004 and 20000.000000000004 Hz, so a
        // capture declaring 20 Hz to 20 kHz keeps its edge points: the tolerance exists for that rounding alone. A
        // capture declaring even slightly less — 19999.95 Hz, a whole grid step below — must not publish the points
        // above it (Req. 5.7). A flat pure delay fills the whole grid, so the only thing that can null a point here is
        // the coverage.
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.FlatPureDelay(PureDelayMs);

        DisplayCurves atTheEdge = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, peakIndex, 48_000, 20.0, 20_000.0),
            null,
            new DisplayOptions());
        Assert.True(atTheEdge.Magnitude[0].HasValue, "O ponto de 20 Hz caiu numa captura declarada desde 20 Hz.");
        Assert.True(
            atTheEdge.Magnitude[^2].HasValue,
            $"O ponto de {atTheEdge.Magnitude[^2].X:0.###} Hz caiu numa captura declarada até 20 kHz.");

        // The top edge pins the tolerance down, read on the coherence: that curve comes straight from the stored γ²
        // array and is masked only by the coverage rule, so nothing else can null it. Declaring 19999.95 Hz leaves the
        // top grid point at 20000.000000000004 Hz outside the coverage by 0,05 Hz — vastly more than IEEE-754
        // rounding (about 2e-11 Hz here), yet still inside half a grid step (0,0678 Hz). A tolerance of half a step
        // would publish it; only a rounding-sized tolerance keeps it null.
        double[] gamma = DisplayCurveGenerators.ConstantCoherence(0.9);
        DisplayCurves belowTheTop = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, peakIndex, 48_000, 20.0, 19_999.95),
            gamma,
            new DisplayOptions());
        Assert.False(
            belowTheTop.Coherence[^1].HasValue,
            $"A coerência em {belowTheTop.Coherence[^1].X:0.############} Hz foi publicada numa captura declarada " +
            "até 19999.95 Hz.");

        // And with the full 20 kHz coverage the same point is kept, so the tolerance still forgives the rounding.
        DisplayCurves atTheTop = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, peakIndex, 48_000, 20.0, 20_000.0),
            gamma,
            new DisplayOptions());
        Assert.True(
            atTheTop.Coherence[^1].HasValue,
            $"A coerência em {atTheTop.Coherence[^1].X:0.############} Hz caiu numa captura declarada até 20 kHz.");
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

        // The per-channel curves of the run carry the same grid, with the run's own smoothing.
        Assert.NotEmpty(response.ChannelCurvesAfter);
        foreach (ProcessedChannelCurveDto channel in response.ChannelCurvesAfter)
        {
            Assert.Equal(LogGrid.Count, channel.Magnitude.Count);
            Assert.Equal(LogGrid.Count, channel.Phase.Count);
            Assert.Equal(LogGrid.Count, channel.GroupDelay.Count);

            for (int i = 0; i < LogGrid.Count; i++)
            {
                Assert.Equal(LogGrid.Default[i], channel.Magnitude[i][0]!.Value, 12);
                Assert.Equal(LogGrid.Default[i], channel.Phase[i][0]!.Value, 12);
                Assert.Equal(LogGrid.Default[i], channel.GroupDelay[i][0]!.Value, 12);
            }
        }

        // The system curves carry nulls where nothing was measured, in the [f, y | null] shape the frontend reads
        // (Req. 5.13 inherits 5.7): no NaN and no Infinity may leak into the pairs.
        foreach (List<double?[]> curve in new[]
        {
            response.SumMagnitudeBefore, response.SumMagnitudeAfter,
            response.SumPhaseBefore, response.SumPhaseAfter
        })
        {
            string json = JsonSerializer.Serialize(curve);
            Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
            Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
            Assert.Equal(LogGrid.Count, curve.Count);
        }

        // The sums are real curves: at least some points carry a value in the band the channels cover.
        Assert.Contains(response.SumMagnitudeAfter, pair => pair[1] is not null);
        Assert.Contains(response.SumPhaseAfter, pair => pair[1] is not null);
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
