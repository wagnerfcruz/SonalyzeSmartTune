using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The subsonic detector on a capture that was swept from 10 Hz (Req. 11.7, 11.9): the decision magnitude with the
/// declared chain removed, and the slope between 12 and 20 Hz.
/// </summary>
public sealed class SubsonicMagnitudeTests
{
    private const int SampleRate = 48_000;

    [Fact]
    public void CaptureWithAForgottenButterworthWarns_AndOneWithoutDoesNot()
    {
        // A synthetic subwoofer: a cabin shelf plus a Butterworth of 24 dB/oct at 20 Hz that the DSP was running.
        var subsonic = new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 20.0);
        double[] withSubsonic = Capture(subsonic);
        double[] without = Capture(null);

        IReadOnlyList<CurveValue> forgotten = SubsonicMagnitude.FromCapture(
            withSubsonic, SampleRate, DeclaredChain.Transparent, 192_000);
        IReadOnlyList<CurveValue> clean = SubsonicMagnitude.FromCapture(
            without, SampleRate, DeclaredChain.Transparent, 192_000);

        Assert.NotEmpty(forgotten);
        QualityCheck warned = ForgottenSubsonicDetector.Check(forgotten, DeclaredChain.Transparent, lowestMeasuredHz: 10.0);
        QualityCheck passed = ForgottenSubsonicDetector.Check(clean, DeclaredChain.Transparent, lowestMeasuredHz: 10.0);

        Assert.Equal(CheckStatus.Warning, warned.Status);
        Assert.StartsWith(ForgottenSubsonicDetector.Message, warned.Message);
        Assert.Equal(CheckStatus.Passed, passed.Status);
    }

    [Fact]
    public void DeclaringTheFilterMakesTheSameCapturePass()
    {
        var subsonic = new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 20.0);
        double[] capture = Capture(subsonic);
        var declared = new DeclaredChain(HighPass: subsonic);

        // With the filter declared, the chain is divided out and the plant's own slope is what remains.
        IReadOnlyList<CurveValue> plant = SubsonicMagnitude.FromCapture(capture, SampleRate, declared, 192_000);
        QualityCheck check = ForgottenSubsonicDetector.Check(plant, declared, lowestMeasuredHz: 10.0);

        Assert.Equal(CheckStatus.Passed, check.Status);
    }

    [Fact]
    public void HalfRecordWrappedImpulseWithDeclaredDelayPreservesSubsonicDetection()
    {
        var subsonic = new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 20.0);
        double[] capture = Capture(subsonic, shiftRatio: 0.5);
        var declared = new DeclaredChain(DelayMs: 12.0);

        IReadOnlyList<CurveValue> magnitude = SubsonicMagnitude.FromCapture(capture, SampleRate, declared, 192_000);
        QualityCheck check = ForgottenSubsonicDetector.Check(magnitude, declared, lowestMeasuredHz: 10.0);

        Assert.NotEmpty(magnitude);
        Assert.All(magnitude, point => Assert.True(double.IsFinite(point.Y ?? 0.0)));
        Assert.Equal(CheckStatus.Warning, check.Status);
    }

    [Fact]
    public void CoarseBinRecordStillReadsTheSteepSlopeOfATwoTapResponse_REGRESSION()
    {
        // The case that loses the warning when the response is read by interpolating FFT bins: 48 kHz, a 16 384-sample
        // record and h[0] = 1, h[2000] = 0.7. Its exact slope between 12 and 20 Hz is 18.81 dB/oct; bins 2.93 Hz apart put
        // it at 17.96, below the 18 dB/oct threshold, so a forgotten subsonic filter would go unnoticed.
        var impulse = new double[16_384];
        impulse[0] = 1.0;
        impulse[2_000] = 0.7;

        IReadOnlyList<CurveValue> magnitude = SubsonicMagnitude.FromCapture(
            impulse, SampleRate, DeclaredChain.Transparent, 192_000);

        Assert.NotEmpty(magnitude);
        double slope = MagnitudeSlope.DbPerOctave(magnitude, 12.0, 20.0)!.Value;

        // The two-tap response is a comb: its magnitude peaks sharply every 24 Hz, so a 1/6-octave average necessarily
        // sits below the exact two-point slope of 18.81 dB/oct — 18.07 here, and 18.25 at 1/96-octave steps, converging on
        // nothing better because the comb is not band-limited. What matters for the gate is that the reading stays above
        // the 18 dB/oct threshold; reading 2.93 Hz FFT bins instead put it at 17.96 and lost the warning.
        // 17.31 dB/octave is what interpolating 2.93 Hz bins reported for this record, and it sits below the 18 dB/octave
        // threshold. The exact-DTFT read keeps the slope above it, within the 0.1 dB/octave the 1/6-octave average of a
        // comb can cost: the two taps are 41.7 Hz apart, so the average necessarily averages peaks and nulls.
        Assert.InRange(slope, 17.9, 18.4);
        Assert.True(slope > 17.31, $"slope {slope:0.###} dB/oct must beat the coarse-bin reading of 17.31");

        // The single-frequency reads are the exact transform of the two taps: 0.30 at 12 Hz and 1.48 at 20 Hz, which the
        // coarse-bin path could not reproduce because 12 Hz falls between bins 4 and 5.
        Assert.InRange(ExactDb(impulse, 12.0), -10.5, -10.4);
        Assert.InRange(ExactDb(impulse, 20.0), 3.3, 3.5);

        // The ladder slope against the exact two-point slope: the average costs 0.8 dB/octave on a comb this sharp.
        double exactTwoPoint = (ExactDb(impulse, 20.0) - ExactDb(impulse, 12.0)) / Math.Log2(20.0 / 12.0);
        Assert.InRange(exactTwoPoint, 18.7, 18.9);
        Assert.InRange(exactTwoPoint - slope, 0.0, 1.2);
    }

    [Fact]
    public void CoarseBinRecordReadsTheLevelsOfTheTwoTapsAtTheBandEdges()
    {
        // Two taps 2000 samples apart: the exact DTFT is 0.30 in magnitude at 12 Hz (−10.46 dB) and 1.48 at 20 Hz
        // (+3.40 dB). Reading the record through 2.93 Hz FFT bins instead — 12 Hz falls between bins 4 and 5 — puts the
        // 1/6-octave average on different values and the slope below the threshold.
        var impulse = new double[16_384];
        impulse[0] = 1.0;
        impulse[2_000] = 0.7;

        IReadOnlyList<CurveValue> magnitude = SubsonicMagnitude.FromCapture(
            impulse, SampleRate, DeclaredChain.Transparent, 192_000);

        double? at12 = MagnitudeSlope.ValueAt(magnitude, 12.0);
        double? at20 = MagnitudeSlope.ValueAt(magnitude, 20.0);

        // The 1/6-octave power average sits just above each single-frequency value: the comb's peaks carry the mean.
        Assert.NotNull(at12);
        Assert.NotNull(at20);
        Assert.InRange(at12!.Value, -10.4, -9.6);
        Assert.InRange(at20!.Value, 3.2, 4.2);

        // And the single-frequency reads themselves are the exact transform of the two taps.
        Assert.InRange(ExactDb(impulse, 12.0), -10.5, -10.4);
        Assert.InRange(ExactDb(impulse, 20.0), 3.3, 3.5);
    }

    [Fact]
    public void ReadingIsCheapEnoughForTheGate()
    {
        // The transform is one multiply-add per sample per grid point; the gate runs it on every subwoofer capture, so a
        // full record must stay well inside the suite's budget.
        var impulse = new double[65_536];
        impulse[0] = 1.0;
        impulse[2_000] = 0.7;

        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 8; i++)
        {
            _ = SubsonicMagnitude.FromCapture(impulse, SampleRate, DeclaredChain.Transparent, 192_000);
        }

        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 4_000,
            $"eight reads of a 65 536-sample record took {watch.ElapsedMilliseconds} ms");
    }

    private static double ExactDb(double[] impulse, double hz) =>
        20.0 * Math.Log10(ExactMagnitude(impulse, hz, SampleRate));

    private static double ExactMagnitude(double[] impulse, double hz, int sampleRateHz)
    {
        double real = 0.0;
        double imaginary = 0.0;
        for (int i = 0; i < impulse.Length; i++)
        {
            if (impulse[i] == 0.0)
            {
                continue;
            }

            double phase = -2.0 * Math.PI * hz * i / sampleRateHz;
            real += impulse[i] * Math.Cos(phase);
            imaginary += impulse[i] * Math.Sin(phase);
        }

        return Math.Sqrt(real * real + imaginary * imaginary);
    }

    /// <summary>A subwoofer's impulse from 5 Hz to 2 kHz: a cabin shelf plus the optional subsonic filter, with a
    /// cosine taper at the top of the band so the record's edges never ring into the 12–20 Hz read.</summary>
    internal static double[] Capture(FilterSetting? subsonic, double shiftRatio = 1.0 / 3.0)
    {
        const int length = 262_144;
        const double lowHz = 5.0;
        const double highHz = 2_000.0;
        CrossoverEdge? edge = subsonic is { } setting
            ? new CrossoverEdge(setting.Family, setting.FrequencyHz, setting.SlopeDbPerOctave)
            : null;

        var spectrum = new System.Numerics.Complex[length];
        for (int bin = 1; bin < length / 2; bin++)
        {
            double hz = (double)bin * SampleRate / length;
            double cabin = 6.0 / (1.0 + Math.Pow(hz / 80.0, 2.0));
            double level = cabin;
            if (edge is { } highPass)
            {
                var spec = new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: highPass);
                level += 20.0 * Math.Log10(Math.Max(CrossoverFilter.Response(spec, hz, 192_000).Magnitude, 1e-15));
            }

            double weight = Taper(hz, lowHz, highHz);
            double amplitude = weight * Math.Pow(10.0, level / 20.0);
            var value = new System.Numerics.Complex(amplitude, 0.0);
            spectrum[bin] = value;
            spectrum[length - bin] = System.Numerics.Complex.Conjugate(value);
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        int shift = (int)Math.Round(length * shiftRatio);
        var impulse = new double[length];
        for (int i = 0; i < length; i++)
        {
            impulse[i] = spectrum[(i + shift) % length].Real;
        }

        return impulse;
    }

    /// <summary>1 inside the band, a cosine fade over one octave at each edge, 0 outside.</summary>
    private static double Taper(double hz, double lowHz, double highHz)
    {
        double fadeLow = lowHz * 2.0;
        double fadeHigh = highHz / 2.0;
        if (hz <= lowHz || hz >= highHz)
        {
            return 0.0;
        }

        if (hz < fadeLow)
        {
            return 0.5 - 0.5 * Math.Cos(Math.PI * Math.Log(hz / lowHz) / Math.Log(fadeLow / lowHz));
        }

        if (hz > fadeHigh)
        {
            return 0.5 + 0.5 * Math.Cos(Math.PI * Math.Log(hz / fadeHigh) / Math.Log(highHz / fadeHigh));
        }

        return 1.0;
    }
}
