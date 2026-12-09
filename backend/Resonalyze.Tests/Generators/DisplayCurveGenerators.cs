using FsCheck;
using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;

namespace Resonalyze.Tests.Generators;

/// <summary>Synthetic captures for the curve tests: a circular impulse response whose spectrum is a chosen complex
/// response, plus the coherence array the session keeps beside it. Nothing here opens audio hardware.</summary>
internal static class DisplayCurveGenerators
{
    public const int DefaultLength = 32_768;

    /// <summary>A pure delay τ (ms) between <paramref name="lowCutHz"/> and <paramref name="highCutHz"/>: the response is
    /// e^(−j2πfτ) times a Butterworth band-pass, so it is a physically realizable minimum-phase band with a known
    /// arrival.</summary>
    public static (double[] Impulse, int PeakIndex) DelayedBandImpulse(
        double delayMs,
        int sampleRate = 48_000,
        double lowCutHz = 40.0,
        double highCutHz = 16_000.0,
        int length = DefaultLength,
        double gainDb = 0.0)
    {
        var band = new CrossoverSpec(
            CrossoverKind.BandPass,
            LowPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, highCutHz, 12),
            HighPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, lowCutHz, 12));

        var spectrum = new Complex[length];
        int half = length / 2;
        double delaySeconds = delayMs / 1000.0;
        double gain = Math.Pow(10.0, gainDb / 20.0);
        for (int bin = 1; bin <= half; bin++)
        {
            double hz = (double)bin * sampleRate / length;
            Complex value = CrossoverFilter.Response(band, hz, sampleRate) * gain *
                Complex.FromPolarCoordinates(1.0, -2.0 * Math.PI * hz * delaySeconds);
            if (bin == half)
            {
                spectrum[bin] = new Complex(value.Real, 0.0);
            }
            else
            {
                spectrum[bin] = value;
                spectrum[length - bin] = Complex.Conjugate(value);
            }
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);
        var impulse = new double[length];
        int peakIndex = 0;
        double peak = 0.0;
        for (int i = 0; i < length; i++)
        {
            impulse[i] = spectrum[i].Real;
            if (Math.Abs(impulse[i]) > peak)
            {
                peak = Math.Abs(impulse[i]);
                peakIndex = i;
            }
        }

        return (impulse, peakIndex);
    }

    /// <summary>A band-pass of the given family, slope and corners, times a pure delay τ (ms). The band-pass is
    /// minimum phase by construction, so this is the response Property 6 draws from: random order, random corners and a
    /// random arrival, with the whole occupied band inside what the capture declares as measured.</summary>
    public static (double[] Impulse, int PeakIndex) BandPassDelay(
        CrossoverFilterFamily family,
        int slopeDbPerOctave,
        double lowCutHz,
        double highCutHz,
        double delayMs,
        int sampleRate = 48_000,
        int length = DefaultLength)
    {
        var band = new CrossoverSpec(
            CrossoverKind.BandPass,
            LowPassEdge: new CrossoverEdge(family, highCutHz, slopeDbPerOctave),
            HighPassEdge: new CrossoverEdge(family, lowCutHz, slopeDbPerOctave));

        var spectrum = new Complex[length];
        int half = length / 2;
        double delaySeconds = delayMs / 1000.0;
        for (int bin = 1; bin <= half; bin++)
        {
            double hz = (double)bin * sampleRate / length;
            Complex value = CrossoverFilter.Response(band, hz, sampleRate) *
                Complex.FromPolarCoordinates(1.0, -2.0 * Math.PI * hz * delaySeconds);
            if (bin == half)
            {
                spectrum[bin] = new Complex(value.Real, 0.0);
            }
            else
            {
                spectrum[bin] = value;
                spectrum[length - bin] = Complex.Conjugate(value);
            }
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);
        var impulse = new double[length];
        int peakIndex = 0;
        double peak = 0.0;
        for (int i = 0; i < length; i++)
        {
            impulse[i] = spectrum[i].Real;
            if (Math.Abs(impulse[i]) > peak)
            {
                peak = Math.Abs(impulse[i]);
                peakIndex = i;
            }
        }

        return (impulse, peakIndex);
    }

    /// <summary>A pure delay with a flat magnitude inside the band, and nothing outside it.</summary>
    public static (double[] Impulse, int PeakIndex) PureDelay(
        double delayMs,
        int sampleRate = 48_000,
        double lowCutHz = 100.0,
        double highCutHz = 8_000.0,
        int length = DefaultLength) =>
        DelayedBandImpulse(delayMs, sampleRate, lowCutHz, highCutHz, length);

    /// <summary>An ideal delay τ (ms): flat magnitude and e^(−j2πfτ) across the whole band, so the only phase is the
    /// arrival's. The fractional part is carried in the circular buffer.</summary>
    public static (double[] Impulse, int PeakIndex) FlatPureDelay(
        double delayMs,
        int sampleRate = 48_000,
        int length = DefaultLength)
    {
        var spectrum = new Complex[length];
        int half = length / 2;
        double delaySeconds = delayMs / 1000.0;
        for (int bin = 1; bin <= half; bin++)
        {
            double hz = (double)bin * sampleRate / length;
            Complex value = Complex.FromPolarCoordinates(1.0, -2.0 * Math.PI * hz * delaySeconds);
            if (bin == half)
            {
                spectrum[bin] = new Complex(value.Real, 0.0);
            }
            else
            {
                spectrum[bin] = value;
                spectrum[length - bin] = Complex.Conjugate(value);
            }
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);
        var impulse = new double[length];
        int peakIndex = 0;
        double peak = 0.0;
        for (int i = 0; i < length; i++)
        {
            impulse[i] = spectrum[i].Real;
            if (Math.Abs(impulse[i]) > peak)
            {
                peak = Math.Abs(impulse[i]);
                peakIndex = i;
            }
        }

        return (impulse, peakIndex);
    }

    /// <summary>Coherence on the half spectrum 0…Nyquist, constant at <paramref name="gammaSquared"/>.</summary>
    public static double[] ConstantCoherence(double gammaSquared, int length = DefaultLength)
    {
        int halfLength = length / 2 + 1;
        var coherence = new double[halfLength];
        for (int bin = 1; bin < halfLength; bin++)
        {
            coherence[bin] = gammaSquared;
        }

        coherence[0] = gammaSquared;
        return coherence;
    }

    /// <summary>A band-pass measurement from a synthetic impulse, the shape <see cref="DisplayCurveBuilder"/> reads.</summary>
    public static MeasurementView View(double[] impulse, int peakIndex, int sampleRate, double low = 20.0, double high = 20_000.0) =>
        new(impulse, peakIndex, sampleRate, low, high);
}

/// <summary>The smallest <see cref="IImpulseMeasurement"/> the curve tests need.</summary>
internal sealed class MeasurementView : IImpulseMeasurement
{
    public MeasurementView(double[] impulse, int peakIndex, int sampleRate, double lowestHz, double highestHz)
    {
        ImpulseResponse = impulse.Select(sample => new Complex(sample, 0.0)).ToArray();
        PeakIndex = peakIndex;
        SampleRate = sampleRate;
        LowestMeasuredFrequencyHz = lowestHz;
        HighestMeasuredFrequencyHz = highestHz;
    }

    public Complex[] ImpulseResponse { get; }

    public int PeakIndex { get; }

    public int SampleRate { get; }

    public double LowestMeasuredFrequencyHz { get; }

    public double HighestMeasuredFrequencyHz { get; }

    public double HarmonicIROffset(double harmonic) => 0.0;
}

/// <summary>A fractional delay τ for Property 8, in the design's domain: 0,10 to 15,00 ms, quantized to 0,01 ms.</summary>
public readonly record struct PureDelayGenerator(double DelayMs)
{
    public override string ToString() => $"{DelayMs:0.00} ms";
}

/// <summary>A band-pass of random family, order and corners, with a delay τ: the response Property 6 draws from.</summary>
public readonly record struct BandPassCase(
    CrossoverFilterFamily Family,
    int SlopeDbPerOctave,
    double LowCutHz,
    double HighCutHz,
    double DelayMs)
{
    public override string ToString() =>
        $"{Family} {SlopeDbPerOctave} dB/oct, {LowCutHz:0.#}–{HighCutHz:0.#} Hz, τ = {DelayMs:0.##} ms";
}

/// <summary>The FsCheck arbitraries of the display-curve tests. The seeds come from <see cref="Gen.Choose"/>, not from
/// <c>PositiveInt</c>: that generator stays in a small range and would never reach the wide, low-cornered band-passes
/// the properties need.</summary>
public static class DisplayCurveArbitraries
{
    /// <summary>A delay over the design's whole domain, 0,10 to 15,00 ms at 0,01 ms resolution.</summary>
    public static Arbitrary<PureDelayGenerator> PureDelays() =>
        Arb.From(
            from hundredths in Gen.Choose(10, 1_500)
            select new PureDelayGenerator(hundredths / 100.0));

    /// <summary>A band-pass with its occupied band inside the declared coverage, corners over the whole rectangle
    /// 60–700 Hz by 2x–30x, drawn independently so the domain is not a single curve through it.</summary>
    public static Arbitrary<BandPassCase> BandPasses() =>
        Arb.From(
            from familyIndex in Gen.Choose(0, 2)
            from slopeIndex in Gen.Choose(0, 7)
            from lowHundredths in Gen.Choose(600, 7_000)
            from spanTenths in Gen.Choose(20, 300)
            from delayHundredths in Gen.Choose(0, 2_000)
            let family = familyIndex switch
            {
                0 => CrossoverFilterFamily.Butterworth,
                1 => CrossoverFilterFamily.LinkwitzRiley,
                _ => CrossoverFilterFamily.Bessel
            }
            let slopes = CrossoverFilter.SupportedSlopes(family)
            let lowCut = lowHundredths / 10.0
            let highCut = Math.Min(lowCut * spanTenths / 10.0, 20_000.0)
            select new BandPassCase(
                family,
                slopes[slopeIndex % slopes.Count],
                lowCut,
                highCut,
                delayHundredths / 100.0));
}
