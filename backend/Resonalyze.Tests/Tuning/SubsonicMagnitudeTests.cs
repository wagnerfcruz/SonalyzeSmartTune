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
