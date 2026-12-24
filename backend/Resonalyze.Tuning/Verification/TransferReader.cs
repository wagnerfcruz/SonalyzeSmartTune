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
/// Evaluate the whole impulse at the requested frequencies by the DTFT of the record read as the circular record it is.
/// The transform is linear in the signal — T(a·x + b·y) = a·T(x) + b·T(y) — so a sum and its members are read on the same
/// time base: sample 0 is t = 0 at the loopback reference, and a sample past the record's middle is the negative time it
/// wraps to, exactly as <see cref="DspMath.ToSignedLag"/> reads it everywhere else in the engine. That fold is what keeps a
/// deconvolved sweep's pre-roll at negative time instead of at the end of the record, where reading it as a late arrival
/// lifts the bass by a fraction of a decibel and bends the phase of every sum compared against it.
/// <para>
/// The fold's boundary is the record's own middle, never the largest peak. Re-centring the record on its peak would make
/// the time origin a function of the signal: a sum whose peak falls on a different sample than its members' would then be
/// read on a different time base than they were, and T(a·x + b·y) would no longer equal a·T(x) + b·T(y).
/// </para>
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

        double[] samples = impulse as double[] ?? impulse.ToArray();
        int first = Array.FindIndex(samples, x => x != 0);
        int last = Array.FindLastIndex(samples, x => x != 0);
        if (first < 0)
        {
            first = 0;
            last = -1;
        }

        // Sample 0 is t = 0 at the loopback reference, and a sample past N/2 is read at a NEGATIVE time: the record is
        // circular, so its tail is what arrived before the reference. The fold depends on the length alone, so the reading
        // stays linear in the signal and a sum and its members share one time base. Re-centring the record on its own largest peak would make the time origin a
        // function of the signal: a sum whose peak falls on a different sample than its members' would then be read on a
        // different time base than they were, and T(a·x + b·y) would no longer equal a·T(x) + b·T(y).
        double nyquist = sampleRateHz / 2.0;
        var values = new Complex?[frequenciesHz.Count];
        for (int i = 0; i < frequenciesHz.Count; i++)
        {
            double hz = frequenciesHz[i];
            if (!(hz > 0.0) || hz >= nyquist)
            {
                continue;
            }

            double angle = -Math.Tau * hz / sampleRateHz;
            // No bin is zeroed for having empty native neighbours: that depends on the signal, so a sum and its members
            // would be cut at different places and stop adding up.
            values[i] = Sample(samples, first, last, angle);
        }

        return new PointSpectrum(frequenciesHz, Array.AsReadOnly(values), sampleRateHz);
    }

    /// <summary>
    /// Which of <paramref name="frequenciesHz"/> the record holds nothing at: the six native bins around them are all empty
    /// to the precision of a stored capture, so what <see cref="Read"/> returns there is only the leakage of the rest of the
    /// record. It is evidence about the capture and never edits the reading, which has to stay linear.
    /// </summary>
    /// <param name="impulse">The impulse response.</param>
    /// <param name="sampleRateHz">Its rate.</param>
    /// <param name="frequenciesHz">The frequencies to ask about.</param>
    internal static bool[] EmptyBins(IReadOnlyList<double> impulse, int sampleRateHz, IReadOnlyList<double> frequenciesHz)
    {
        var empty = new bool[frequenciesHz.Count];
        if (impulse.Count < 12)
        {
            return empty;
        }

        Complex[] native = impulse.Select(x => new Complex(x, 0)).ToArray();
        Fourier.Forward(native, FourierOptions.Matlab);

        // Stored captures are Float32. A native bin above the verification floor is never called empty.
        double precision = impulse.All(x => x == (float)x) ? Math.ScaleB(1, -23) : 1e-12;
        double roundoff = Math.Min(
            Math.Pow(10, VerificationErrorReader.FrameworkFloorDb / 20), native.Max(x => x.Magnitude) * precision);
        for (int i = 0; i < empty.Length; i++)
        {
            int bin = (int)Math.Floor(frequenciesHz[i] * native.Length / sampleRateHz);
            int start = Math.Clamp(bin - 2, 0, native.Length / 2 - 5);
            empty[i] = AllBelow(native, start, roundoff);
        }

        return empty;

        static bool AllBelow(Complex[] native, int start, double limit)
        {
            for (int k = start; k < start + 6; k++)
            {
                if (native[k].Magnitude > limit)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// The grid every verification reading shares: the app's own log grid, 20 Hz–20 kHz, so a plant, a prediction and a
    /// measurement need no resampling to be compared (Req. 5.1, 23.1).
    /// </summary>
    public static IReadOnlyList<double> Grid => SpatialAverage.BuildGrid();

    /// <summary>
    /// The DTFT of the record at <paramref name="angle"/> (radians per sample), read as the circular record it is: a sample
    /// past the record's middle is the negative time it wraps to, so its phasor is the one of <c>n − length</c>. The two
    /// halves are walked apart because the fold makes the index non-monotonic in the record's own order.
    /// </summary>
    private static Complex Sample(double[] samples, int first, int last, double angle)
    {
        int half = samples.Length / 2;
        Complex sum = Complex.Zero;

        // The record's first half is its positive time, sample for sample.
        int headLast = Math.Min(last, half);
        if (first <= headLast)
        {
            sum += Walk(samples, first, headLast, angle, offset: 0);
        }

        // Past the middle the record wraps: sample n is the lag n − length, which is negative time.
        int tailFirst = Math.Max(first, half + 1);
        if (tailFirst <= last)
        {
            sum += Walk(samples, tailFirst, last, angle, offset: -samples.Length);
        }

        return sum;
    }

    /// <summary>The phasor sum of <paramref name="samples"/>[<paramref name="first"/>..<paramref name="last"/>] at
    /// <paramref name="angle"/>, every index shifted by <paramref name="offset"/>.</summary>
    private static Complex Walk(double[] samples, int first, int last, double angle, int offset)
    {
        // Absolute sample indices keep the loopback time origin. Restart the phasor periodically to bound drift.
        Complex step = Complex.FromPolarCoordinates(1, angle);
        Complex sum = Complex.Zero;
        for (int start = first; start <= last; start += 256)
        {
            Complex phase = Complex.FromPolarCoordinates(1, angle * (start + offset));
            int end = Math.Min(start + 255, last);
            for (int n = start; n <= end; n++)
            {
                sum += samples[n] * phase;
                phase *= step;
            }
        }
        return sum;
    }
}
