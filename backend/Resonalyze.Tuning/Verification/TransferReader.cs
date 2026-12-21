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

        if (impulse.Count == 0)
        {
            return new PointSpectrum(frequenciesHz, Array.AsReadOnly(new Complex?[frequenciesHz.Count]), sampleRateHz);
        }

        // Find the bulk arrival peak and circularly advance it to sample 0 before the FFT so the spectrum has no
        // rapid linear phase ramp across adjacent bins; linear interpolation then preserves magnitude and phase, and
        // the exact continuous-frequency propagation phase e^(-j2πf·peak/fs) is restored after interpolation.
        int peakIndex = 0;
        double peakMagnitude = 0.0;
        for (int i = 0; i < impulse.Count; i++)
        {
            double mag = Math.Abs(impulse[i]);
            if (mag > peakMagnitude)
            {
                peakMagnitude = mag;
                peakIndex = i;
            }
        }

        int length = NextPowerOfTwo(impulse.Count);
        var spectrum = new Complex[length];
        for (int i = 0; i < length; i++)
        {
            int source = (i + peakIndex) % length;
            spectrum[i] = source < impulse.Count ? new Complex(impulse[source], 0.0) : Complex.Zero;
        }

        if (length > 1)
        {
            Fourier.Forward(spectrum, FourierOptions.Matlab);
        }

        double binWidth = (double)sampleRateHz / length;
        double nyquist = sampleRateHz / 2.0;
        double peakSeconds = peakIndex / (double)sampleRateHz;
        var values = new Complex?[frequenciesHz.Count];
        for (int i = 0; i < frequenciesHz.Count; i++)
        {
            double hz = frequenciesHz[i];
            if (!(hz > 0.0) || hz >= nyquist)
            {
                continue;
            }

            Complex sampled = Sample(spectrum, binWidth, hz, nyquist);
            values[i] = peakIndex == 0
                ? sampled
                : sampled * Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * peakSeconds);
        }

        return new PointSpectrum(frequenciesHz, Array.AsReadOnly(values), sampleRateHz);
    }

    /// <summary>
    /// The grid every verification reading shares: the app's own log grid, 20 Hz–20 kHz, so a plant, a prediction and a
    /// measurement need no resampling to be compared (Req. 5.1, 23.1).
    /// </summary>
    public static IReadOnlyList<double> Grid => SpatialAverage.BuildGrid();

    /// <summary>
    /// The transform's value at <paramref name="hz"/>, interpolated linearly between the two bins that surround it on the
    /// delay-removed spectrum.
    /// </summary>
    private static Complex Sample(Complex[] spectrum, double binWidth, double hz, double nyquist)
    {
        if (hz >= nyquist || spectrum.Length == 0)
        {
            return Complex.Zero;
        }

        if (spectrum.Length == 1)
        {
            return spectrum[0];
        }

        double position = hz / binWidth;
        int lower = Math.Clamp((int)Math.Floor(position), 0, spectrum.Length - 2);
        int upper = lower + 1;
        double fraction = Math.Clamp(position - lower, 0.0, 1.0);
        Complex a = spectrum[lower];
        Complex b = spectrum[upper];
        return a + (b - a) * fraction;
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