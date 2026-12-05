using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// Reads an impulse response as a transfer function on the app's common frequency grid (Req. 23.1).
/// </summary>
/// <remarks>
/// The verification compares a prediction with a measurement, so the two MUST be read the same way. The engine's junction
/// reader windows each junction differently — a short 4 ms window above 1 kHz to reject room reflections — and that window is
/// right for a junction METRIC, where reflections are noise, but wrong for comparing two transfer functions: a window that
/// truncates a late subwoofer out of the measurement while the prediction keeps it reports a difference the DSP never made.
/// This reader therefore takes the whole record, which is circular at its own loopback reference, with no taper, and samples
/// it by FFT with linear interpolation between neighbouring bins in log frequency. The same arithmetic runs on both sides, so
/// the difference is the DSP's and the room's, never the reader's.
/// </remarks>
public static class TransferReader
{
    /// <summary>
    /// The response of <paramref name="impulse"/> on <paramref name="frequenciesHz"/>, from the whole record. Frequencies at or
    /// above the record's own Nyquist are null: the capture never measured there.
    /// </summary>
    /// <param name="impulse">The impulse response, t = 0 at the loopback reference.</param>
    /// <param name="sampleRateHz">Its rate.</param>
    /// <param name="frequenciesHz">The grid to read, ascending.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The rate is not positive.</exception>
    public static PointSpectrum Read(IReadOnlyList<double> impulse, int sampleRateHz, IReadOnlyList<double> frequenciesHz)
    {
        ArgumentNullException.ThrowIfNull(impulse);
        ArgumentNullException.ThrowIfNull(frequenciesHz);
        if (sampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRateHz), sampleRateHz, "The reading needs a positive rate.");
        }

        // A power-of-two record is FFT'd exactly; a record of another length is zero-padded to the next power of two, which
        // only refines the sampling of the same continuous response and never moves a peak.
        int length = NextPowerOfTwo(impulse.Count);
        var spectrum = new Complex[length];
        for (int i = 0; i < impulse.Count; i++)
        {
            spectrum[i] = new Complex(impulse[i], 0.0);
        }

        if (length > 1)
        {
            Fourier.Forward(spectrum, FourierOptions.Matlab);
        }

        double binWidth = (double)sampleRateHz / length;
        double nyquist = sampleRateHz / 2.0;
        var values = new Complex?[frequenciesHz.Count];
        for (int i = 0; i < frequenciesHz.Count; i++)
        {
            double hz = frequenciesHz[i];
            if (!(hz > 0.0) || hz >= nyquist)
            {
                continue;
            }

            values[i] = Sample(spectrum, binWidth, hz, nyquist);
        }

        return new PointSpectrum(frequenciesHz, Array.AsReadOnly(values), sampleRateHz);
    }

    /// <summary>
    /// The grid every verification reading shares: the app's own log grid, 20 Hz–20 kHz, so a plant, a prediction and a
    /// measurement need no resampling to be compared (Req. 5.1, 23.1).
    /// </summary>
    public static IReadOnlyList<double> Grid => SpatialAverage.BuildGrid();

    /// <summary>
    /// The transform's value at <paramref name="hz"/>, interpolated linearly between the two bins that surround it. Linear in
    /// the complex plane is the honest choice here: the grid is dense (1024 bins over three decades) and the result is divided
    /// by another result read the same way, so the interpolation's error largely cancels between the two.
    /// </summary>
    private static Complex Sample(Complex[] spectrum, double binWidth, double hz, double nyquist)
    {
        double position = hz / binWidth;
        int lower = (int)Math.Floor(position);
        if (lower < 1)
        {
            // Below the first bin there is nothing to interpolate against; the DC-adjacent bin is the closest reading the
            // record carries, and a verification band never starts that low (Req. 23.1 reads from 20 Hz up).
            return spectrum[Math.Min(1, spectrum.Length - 1)];
        }

        int upper = Math.Min(lower + 1, spectrum.Length - 1);
        double fraction = position - lower;
        Complex a = spectrum[lower];
        Complex b = spectrum[upper];
        Complex value = a + (b - a) * fraction;

        // The transform is of a real signal: above the record's midpoint the positive half has no bins, so a frequency there is
        // a mirror of its twin rather than a reading of its own.
        if (hz >= nyquist)
        {
            return Complex.Zero;
        }

        return value;
    }

    private static int NextPowerOfTwo(int length)
    {
        if (length <= 1)
        {
            return length;
        }

        int power = 1;
        while (power < length)
        {
            power <<= 1;
        }

        return power;
    }
}