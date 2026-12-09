using FsCheck;
using FsCheck.Xunit;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Synthetic;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Properties 12 and 13 of the distortion analyzer and the filtered IR: the levels a known non-linearity puts in the
/// harmonics are recovered, and a band-passed pure delay keeps its arrival.
/// </summary>
public sealed class DistortionPropertyTests
{
    // The sweep is generated per test, not per case: its geometry is the same for every level, and regenerating it
    // would dominate the run time. 100 runs at these resolutions stay under a minute on the target machine.
    private const int Properties = 100;

    private const int SampleRate = 32_000;

    private const double SweepSeconds = 1.0;

    // Feature: car-audio-alignment-wizard, Property 12: Recuperação da distorção
    // **Validates: Requirements 8.1, 8.6, 8.7**
    [Property(MaxTest = Properties)]
    public void DistortionAnalyzer_RecoversTheKnownHarmonicLevels(NonEmptyArray<int> levels)
    {
        // HD2 and HD3 between −50 and −15 dB, which is the range the design states.
        int[] picked = levels.Get;
        double hd2 = -50.0 + Math.Abs(picked[0] % 36);
        double hd3 = -50.0 + Math.Abs(picked[^1] % 36);

        SweepSignal sweep = SyntheticCabin.Sweep(100.0, 8_000.0, SampleRate, SweepSeconds);
        var driver = new SyntheticDriver("caso", 4.0, 10.0, 23_000.0, 0.0, hd2, hd3, "Midbass", "Left", "Front");
        SyntheticCapture capture = SyntheticCabin.Capture(driver, sweep);

        DistortionRecord record = DistortionAnalyzer.Analyze(
            capture.Microphone,
            sweep.ToInverseFilterSamples(),
            sweep.Geometry,
            normalization: 2.0 / sweep.InverseFilter.Length);

        int judged = 0;
        for (int order = 2; order <= 3; order++)
        {
            double expected = order == 2 ? hd2 : hd3;
            double?[] ratio = record.HarmonicRatio[order];
            double?[] floor = record.NoiseFloorRatio;
            for (int i = 0; i < ratio.Length; i++)
            {
                if (ratio[i] is not { } value || value <= 0.0)
                {
                    continue;
                }

                double measuredDb = 20.0 * Math.Log10(value);
                double floorDb = floor.Length > i && floor[i] is { } limit && limit > 0.0
                    ? 20.0 * Math.Log10(limit)
                    : double.NegativeInfinity;

                // The property is stated only where the harmonic sits at least 20 dB above the measured noise floor.
                if (measuredDb - floorDb < 20.0)
                {
                    continue;
                }

                judged++;
                Assert.True(
                    Math.Abs(measuredDb - expected) <= 1.0,
                    $"HD{order} em {record.FrequenciesHz[i]:0} Hz: esperado {expected:0.0} dB, medido {measuredDb:0.00} dB.");
            }
        }

        // The band the analyzer trusts is wide enough to be worth the run: a few hundred points per order.
        Assert.True(judged >= 200, $"Poucos pontos julgados: {judged}.");
    }

    // Feature: car-audio-alignment-wizard, Property 13: IR filtrada preserva a chegada
    // **Validates: Requirements 8.5, 8.8**
    [Property(MaxTest = 100)]
    public void FilteredImpulse_KeepsTheArrivalOfAPureDelay(PositiveInt delayTenthMs, PositiveInt centerHz, int widthIndex)
    {
        const int sampleRate = 48_000;
        double delayMs = Math.Clamp(delayTenthMs.Get % 120, 5, 120) / 10.0;
        double[] widths = [1.0, 0.5, 1.0 / 3.0];
        double width = widths[Math.Abs(widthIndex) % widths.Length];

        // The central frequency must stay inside the measurable band, and the band edges inside Nyquist.
        double center = Math.Clamp(centerHz.Get % 4_000 + 200, 300, 4_000);

        // A pure delay: flat magnitude and nothing but the arrival's phase, which is what the property states. A
        // band-limited driver would add its own phase and its peak need not sit on the arrival.
        (double[] impulse, _) = DisplayCurveGenerators.FlatPureDelay(delayMs, sampleRate, length: 32_768);

        IReadOnlyList<CurveValue> filtered = FilteredImpulse.Compute(
            impulse,
            sampleRate,
            center,
            width,
            maxPoints: 32_768);

        // The peak of the filtered impulse is the arrival, and it must be within one sample of the true delay.
        CurveValue peak = filtered[0];
        foreach (CurveValue point in filtered)
        {
            if (!peak.HasValue || (point.HasValue && Math.Abs(point.Y!.Value) > Math.Abs(peak.Y!.Value)))
            {
                peak = point;
            }
        }

        double sampleMs = 1000.0 / sampleRate;
        Assert.True(peak.HasValue, "A IR filtrada não tinha pico.");
        Assert.True(
            Math.Abs(peak.X - delayMs) <= sampleMs,
            $"Atraso {delayMs:0.0} ms: o pico da IR filtrada ficou em {peak.X:0.000} ms.");
    }
}
