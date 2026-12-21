using System.Numerics;

namespace Resonalyze.Tuning.Fingerprint;

/// <summary>
/// One electrical capture of the DSP's output wired straight to the audio interface's input (Req. 12.1): the impulse the
/// transfer estimate recovered and the rate it runs at. Two of them — a test setting and the bypass it is compared with —
/// are all a fit needs, because the ratio removes the converters and the buffer latency both share.
/// </summary>
/// <param name="ImpulseResponse">The transfer impulse, t = 0 wherever the estimate put it; never empty.</param>
/// <param name="SampleRateHz">The rate of the impulse.</param>
public sealed record ElectricalCapture(IReadOnlyList<double> ImpulseResponse, int SampleRateHz)
{
    /// <summary>The sample of the largest absolute value, or 0 for a silent capture.</summary>
    public int PeakIndex()
    {
        int peak = 0;
        double magnitude = 0.0;
        for (int i = 0; i < ImpulseResponse.Count; i++)
        {
            double sample = Math.Abs(ImpulseResponse[i]);
            if (sample > magnitude)
            {
                magnitude = sample;
                peak = i;
            }
        }

        return peak;
    }
}

/// <summary>
/// A response sampled on a frequency grid, as a fit reads it: the frequencies ascending and one complex value per
/// frequency. A value may be non-finite or NaN where the capture carries nothing, and every fit skips those bins.
/// </summary>
public sealed class ElectricalResponse
{
    private readonly double[] frequencies;
    private readonly Complex[] values;

    private ElectricalResponse(double[] frequencies, Complex[] values)
    {
        this.frequencies = frequencies;
        this.values = values;
    }

    /// <summary>The grid, ascending, in Hz.</summary>
    public IReadOnlyList<double> FrequenciesHz => frequencies;

    /// <summary>One value per frequency.</summary>
    public IReadOnlyList<Complex> Values => values;

    public int Count => frequencies.Length;

    /// <summary>
    /// The response of <paramref name="capture"/> on a logarithmic grid from <paramref name="lowHz"/> to
    /// <paramref name="highHz"/>, evaluated as the discrete-time Fourier transform at each grid frequency. The transform
    /// advances by a complex multiply instead of a sine and cosine per sample, skips the zero samples, and runs over the
    /// record's live region only, so a long record of a short electrical impulse costs what the impulse costs.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="capture"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The band or the point count is invalid, with the reason in
    /// Portuguese.</exception>
    public static ElectricalResponse FromCapture(
        ElectricalCapture capture, double lowHz, double highHz, int points = 320)
    {
        ArgumentNullException.ThrowIfNull(capture);
        int sampleRateHz = capture.SampleRateHz;
        double nyquist = sampleRateHz / 2.0;
        if (sampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(capture), sampleRateHz, "A captura elétrica precisa ter uma taxa de amostragem positiva.");
        }
        if (!(double.IsFinite(lowHz) && lowHz > 0.0) || !(double.IsFinite(highHz) && highHz > lowHz))
        {
            throw new ArgumentOutOfRangeException(
                nameof(highHz), highHz, "A banda da captura elétrica precisa ficar acima de 0 Hz e ter a alta acima da baixa.");
        }
        if (points < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(points), points, "A grade da leitura precisa de pelo menos dois pontos.");
        }

        double top = Math.Min(highHz, nyquist * 0.99);
        double bottom = Math.Min(lowHz, top / 2.0);
        var grid = new double[points];
        var spectrum = new Complex[points];
        double ratio = Math.Pow(top / bottom, 1.0 / (points - 1));
        double cursor = bottom;

        // The transform is taken over the record's live region only: an electrical impulse decays into the converter's
        // own noise within a few times its corner's time constant, and what those samples still add to a bin is below the
        // −90 dB the fits are read at. Transforming the whole 32 k record for each of hundreds of frequencies is what made
        // the property tests take minutes.
        IReadOnlyList<double> live = LiveRegion(capture.ImpulseResponse);

        for (int i = 0; i < points; i++)
        {
            grid[i] = cursor;
            spectrum[i] = DiscreteTimeFourier(live, cursor, sampleRateHz);
            cursor *= ratio;
        }

        return new ElectricalResponse(grid, spectrum);
    }

    /// <summary>A response over a grid that was measured elsewhere, such as a synthetic law in a test.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The lists differ in length or the grid is not ascending.</exception>
    public static ElectricalResponse FromGrid(IReadOnlyList<double> frequenciesHz, IReadOnlyList<Complex> values)
    {
        ArgumentNullException.ThrowIfNull(frequenciesHz);
        ArgumentNullException.ThrowIfNull(values);
        if (frequenciesHz.Count != values.Count)
        {
            throw new ArgumentException(
                "A grade e os valores da resposta elétrica precisam ter o mesmo tamanho.", nameof(values));
        }

        var grid = new double[frequenciesHz.Count];
        var copy = new Complex[values.Count];
        for (int i = 0; i < grid.Length; i++)
        {
            grid[i] = frequenciesHz[i];
            copy[i] = values[i];
            if (i > 0 && !(grid[i] > grid[i - 1]))
            {
                throw new ArgumentException(
                    "A grade da resposta elétrica precisa estar em ordem crescente.", nameof(frequenciesHz));
            }
        }

        return new ElectricalResponse(grid, copy);
    }

    /// <summary>
    /// This response divided by <paramref name="baseline"/> frequency by frequency — the test setting with the bypass's
    /// converters and latency removed. A bin where the baseline carries next to nothing (−40 dB below its peak) or the
    /// division is not finite becomes NaN, so no fit ever reads a ratio of noise.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="baseline"/> is null.</exception>
    /// <exception cref="ArgumentException">The grids differ.</exception>
    public ElectricalResponse RelativeTo(ElectricalResponse baseline)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        if (baseline.Count != Count)
        {
            throw new ArgumentException(
                "As duas respostas elétricas precisam estar na mesma grade de frequências.", nameof(baseline));
        }

        for (int i = 0; i < Count; i++)
        {
            double tolerance = Math.Max(1e-6, 1e-4 * Math.Max(Math.Abs(frequencies[i]), Math.Abs(baseline.frequencies[i])));
            if (Math.Abs(frequencies[i] - baseline.frequencies[i]) > tolerance)
            {
                throw new ArgumentException(
                    "As duas respostas elétricas precisam estar na mesma grade de frequências.", nameof(baseline));
            }
        }

        double peak = 0.0;
        for (int i = 0; i < baseline.Count; i++)
        {
            double magnitude = baseline.values[i].Magnitude;
            if (double.IsFinite(magnitude) && magnitude > peak)
            {
                peak = magnitude;
            }
        }

        double floor = peak * Math.Pow(10.0, -40.0 / 20.0);
        var ratio = new Complex[Count];
        for (int i = 0; i < Count; i++)
        {
            Complex divisor = baseline.values[i];
            double magnitude = divisor.Magnitude;
            if (!(magnitude >= floor) || !(peak > 0.0) || !double.IsFinite(magnitude) || magnitude <= 0.0)
            {
                ratio[i] = new Complex(double.NaN, double.NaN);
                continue;
            }

            Complex value = values[i] / divisor;
            ratio[i] = double.IsFinite(value.Real) && double.IsFinite(value.Imaginary)
                ? value
                : new Complex(double.NaN, double.NaN);
        }

        return new ElectricalResponse((double[])frequencies.Clone(), ratio);
    }

    /// <summary>One value of the grid by index; NaN when the response has no value there.</summary>
    public Complex this[int index] => index >= 0 && index < values.Length
        ? values[index]
        : new Complex(double.NaN, double.NaN);

    /// <summary>
    /// The part of <paramref name="impulse"/> that still carries the response: everything up to the last sample above
    /// the converter noise, plus a hundred samples of margin. The noise is read from the record's last eighth, where an
    /// electrical impulse has long decayed; a sample below a hundredth of it adds nothing to any bin, and transforming the
    /// whole record for each of hundreds of frequencies is what made the property tests take minutes. A record that never
    /// rises above its own tail is returned whole.
    /// </summary>
    private static IReadOnlyList<double> LiveRegion(IReadOnlyList<double> impulse)
    {
        double peak = 0.0;
        for (int i = 0; i < impulse.Count; i++)
        {
            double magnitude = Math.Abs(impulse[i]);
            if (magnitude > peak)
            {
                peak = magnitude;
            }
        }

        if (!(peak > 0.0) || impulse.Count < 64)
        {
            return impulse;
        }

        // The tail's RMS is the noise the record sits on; the impulse is over where it is within 1 % of that noise.
        int tailStart = impulse.Count - impulse.Count / 8;
        double energy = 0.0;
        for (int i = tailStart; i < impulse.Count; i++)
        {
            energy += impulse[i] * impulse[i];
        }

        double noise = Math.Sqrt(energy / (impulse.Count - tailStart));
        double ceiling = Math.Max(noise, peak * Math.Pow(10.0, -120.0 / 20.0)) * 0.01;
        int last = impulse.Count - 1;
        while (last > 0 && Math.Abs(impulse[last]) <= ceiling)
        {
            last--;
        }

        int end = Math.Min(impulse.Count, last + 1 + 100);
        if (end >= impulse.Count)
        {
            return impulse;
        }

        var region = new double[end];
        for (int i = 0; i < end; i++)
        {
            region[i] = impulse[i];
        }

        return region;
    }

    /// <summary>
    /// The DTFT of <paramref name="samples"/> at <paramref name="hz"/>: Σ x[n]·e^(−j2πfn/fs). One complex multiply-add per
    /// non-zero sample, no allocation, and the rotation is reset from the exact angle every 256 samples so its magnitude
    /// cannot drift over a long record.
    /// </summary>
    private static Complex DiscreteTimeFourier(IReadOnlyList<double> samples, double hz, int sampleRateHz)
    {
        double angle = -2.0 * Math.PI * hz / sampleRateHz;
        Complex step = Complex.FromPolarCoordinates(1.0, angle);
        Complex rotation = Complex.One;
        Complex sum = Complex.Zero;

        int length = samples.Count;
        for (int i = 0; i < length; i++)
        {
            double sample = samples[i];
            if (sample != 0.0)
            {
                sum += sample * rotation;
            }

            rotation *= step;
            if ((i & 0xFF) == 0xFF)
            {
                rotation = Complex.FromPolarCoordinates(1.0, angle * (i + 1));
            }
        }

        return sum;
    }
}
