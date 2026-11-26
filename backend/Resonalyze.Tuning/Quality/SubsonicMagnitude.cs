using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;

namespace Resonalyze.Tuning.Quality;

/// <summary>
/// The magnitude the subsonic detector reads (Req. 11.7): the capture's spectrum with its declared chain divided out,
/// averaged as a vector over a 1/6-octave window and sampled on a log grid from <see cref="LowestHz"/> up. This is the
/// decision read of the method — a fixed window and a vector average of 1/6 octave — not the display smoothing, which
/// never feeds a decision (Req. 5.10).
/// </summary>
public static class SubsonicMagnitude
{
    /// <summary>The lowest frequency the read starts at, so the 12–20 Hz band is inside the capture when the sweep
    /// starts at 10 Hz (Req. 11.9).</summary>
    public const double LowestHz = 5.0;

    /// <summary>Ratio between neighbouring grid points: 1/24 octave, fine enough for the 12–20 Hz read.</summary>
    public static readonly double GridRatio = Math.Pow(2.0, 1.0 / 24.0);

    /// <summary>Window of the vector average, in octaves.</summary>
    public const double AverageOctaves = 1.0 / 6.0;

    /// <summary>
    /// The capture's magnitude in dB per grid frequency, the declared chain removed. A bin where the chain carries
    /// almost nothing is skipped, so the nulls <see cref="ChainDeembedder"/> marks never reach the average.
    /// </summary>
    /// <param name="impulse">The capture's impulse, t = 0 at the loopback.</param>
    /// <param name="sampleRateHz">Its rate.</param>
    /// <param name="declared">The chain the DSP was running; transparent for none.</param>
    /// <param name="processorSampleRateHz">The rate the chain's filters run at.</param>
    /// <param name="highestHz">Where the read stops; the detector's 20 Hz plus a margin is enough.</param>
    public static IReadOnlyList<CurveValue> FromCapture(
        IReadOnlyList<double> impulse,
        int sampleRateHz,
        DeclaredChain declared,
        int processorSampleRateHz,
        double highestHz = 40.0)
    {
        ArgumentNullException.ThrowIfNull(impulse);
        ArgumentNullException.ThrowIfNull(declared);
        if (impulse.Count < 4 || sampleRateHz <= 0 || processorSampleRateHz <= 0)
        {
            return Array.Empty<CurveValue>();
        }

        int length = impulse.Count;
        var spectrum = new Complex[length];
        for (int i = 0; i < length; i++)
        {
            spectrum[i] = new Complex(impulse[i], 0.0);
        }

        Fourier.Forward(spectrum, FourierOptions.Matlab);

        int half = length / 2;
        var frequencies = new double[half + 1];
        for (int bin = 0; bin <= half; bin++)
        {
            frequencies[bin] = (double)bin * sampleRateHz / length;
        }

        DeembedResult plant = ChainDeembedder.Deembed(
            new ArraySegment<Complex>(spectrum, 0, half + 1), frequencies, declared, processorSampleRateHz);

        double top = Math.Min(Math.Min(highestHz, sampleRateHz / 2.0 * 0.95),
            frequencies[half]);
        if (!(top > LowestHz))
        {
            return Array.Empty<CurveValue>();
        }

        // The 1/6-octave window at 12–20 Hz is narrower than an FFT bin of a one-second record, so the plant is read by
        // interpolating it in log frequency and averaging samples across the window: a window that took whole bins would
        // jump from one bin to the next instead of measuring the slope.
        const int samplesPerOctave = 24;
        int samplesPerWindow = Math.Max(3, (int)Math.Round(AverageOctaves * samplesPerOctave) | 1);
        int halfWindow = samplesPerWindow / 2;

        // The capture carries the arrival's linear phase. A vector average over a frequency window would cancel it out —
        // the window is seconds wide in phase — so the plant is time-referenced at its own peak first, exactly as a level
        // read of the method does. What remains is the response's shape.
        double arrivalSeconds = ArrivalSeconds(impulse, sampleRateHz);

        var points = new List<CurveValue>(64);
        for (double hz = LowestHz; hz <= top; hz *= GridRatio)
        {
            Complex sum = Complex.Zero;
            int count = 0;
            for (int step = -halfWindow; step <= halfWindow; step++)
            {
                double sampleHz = hz * Math.Pow(2.0, step / (double)samplesPerOctave);
                if (sampleHz < frequencies[1] || sampleHz > top)
                {
                    continue;
                }

                if (Interpolate(plant.Plant, frequencies, sampleHz) is not { } value)
                {
                    continue;
                }

                sum += value * Complex.FromPolarCoordinates(1.0, 2.0 * Math.PI * sampleHz * arrivalSeconds);
                count++;
            }

            double magnitude = count > 0 ? sum.Magnitude / count : double.NaN;
            points.Add(new CurveValue(
                hz, magnitude > 0.0 ? 20.0 * Math.Log10(magnitude) : double.NaN));
        }

        return Array.AsReadOnly(points.ToArray());
    }

    /// <summary>The arrival the capture's linear phase carries: the signed time of its largest sample, in seconds.</summary>
    private static double ArrivalSeconds(IReadOnlyList<double> impulse, int sampleRateHz)
    {
        int peak = 0;
        double magnitude = 0.0;
        for (int i = 0; i < impulse.Count; i++)
        {
            double sample = Math.Abs(impulse[i]);
            if (sample > magnitude)
            {
                magnitude = sample;
                peak = i;
            }
        }

        return DspMath.ToSignedLag(peak, impulse.Count) / (double)sampleRateHz;
    }

    /// <summary>The plant at <paramref name="hz"/>, interpolated linearly in log frequency between its two neighbouring
    /// bins; null when either neighbour is null, so the chain's floors never leak into the average.</summary>
    private static Complex? Interpolate(IReadOnlyList<Complex?> plant, IReadOnlyList<double> frequencies, double hz)
    {
        int above = -1;
        for (int bin = 1; bin < frequencies.Count; bin++)
        {
            if (frequencies[bin] >= hz)
            {
                above = bin;
                break;
            }
        }

        if (above <= 0)
        {
            return null;
        }

        Complex? lower = plant[above - 1];
        Complex? upper = plant[above];
        if (lower is not { } a || upper is not { } b)
        {
            return null;
        }

        double span = Math.Log(frequencies[above]) - Math.Log(frequencies[above - 1]);
        double fraction = span > 0.0 ? (Math.Log(hz) - Math.Log(frequencies[above - 1])) / span : 0.0;
        fraction = Math.Clamp(fraction, 0.0, 1.0);
        return a * (1.0 - fraction) + b * fraction;
    }
}
