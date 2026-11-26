using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;

namespace Resonalyze.Tests.Tuning;

/// <summary>Synthetic driver captures for service tests: a band-limited impulse arriving at a known time, referenced to
/// the loopback, saved in the measurement session under the caller's id. Each test uses its own ids, so tests that run
/// in parallel never read each other's records.</summary>
internal static class SyntheticDriverIr
{
    public const int SampleRate = 48_000;

    private const int Length = 65_536;

    /// <summary>Saves a capture whose response is a 12 dB/oct Butterworth band-pass from <paramref name="lowCutHz"/> to
    /// <paramref name="highCutHz"/> delayed by <paramref name="arrivalMs"/>, and returns <paramref name="id"/>.</summary>
    public static string Save(string id, double arrivalMs, double lowCutHz, double highCutHz)
    {
        var band = new CrossoverSpec(
            CrossoverKind.BandPass,
            LowPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, highCutHz, 12),
            HighPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, lowCutHz, 12));

        var spectrum = new Complex[Length];
        int half = Length / 2;
        for (int bin = 1; bin <= half; bin++)
        {
            double hz = (double)bin * SampleRate / Length;
            Complex value = CrossoverFilter.Response(band, hz, SampleRate) *
                Complex.FromPolarCoordinates(1.0, -2.0 * Math.PI * hz * arrivalMs / 1000.0);
            if (bin == half)
            {
                // The Nyquist bin of a real signal is real.
                spectrum[bin] = new Complex(value.Real, 0.0);
            }
            else
            {
                spectrum[bin] = value;
                spectrum[Length - bin] = Complex.Conjugate(value);
            }
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);
        double[] impulse = spectrum.Select(sample => sample.Real).ToArray();
        int peakIndex = 0;
        for (int i = 1; i < impulse.Length; i++)
        {
            if (Math.Abs(impulse[i]) > Math.Abs(impulse[peakIndex]))
            {
                peakIndex = i;
            }
        }

        MeasurementSessionStore.Save(
            name: id,
            sampleRate: SampleRate,
            impulseResponse: impulse,
            peakIndex: peakIndex,
            hasLoopbackReference: true,
            id: id,
            isSyntheticDemo: true);
        return id;
    }
}
