using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Curves;

/// <summary>The band widths the filtered IR accepts, in octaves (Req. 8.5): 1/1, 1/2 and 1/3, the last the default.</summary>
public static class FilteredImpulseWidths
{
    /// <summary>The widths a request may name, in the order the interface lists them.</summary>
    public static IReadOnlyList<double> Accepted { get; } = [1.0, 0.5, 1.0 / 3.0];

    /// <summary>1/3 octave: the default width (Req. 8.5).</summary>
    public const double Default = 1.0 / 3.0;

    /// <summary>True when <paramref name="widthOctaves"/> is one of the accepted widths, with a small tolerance for the
    /// decimal form the interface sends (0.333…).</summary>
    public static bool IsAccepted(double widthOctaves)
    {
        if (!double.IsFinite(widthOctaves) || widthOctaves <= 0.0)
        {
            return false;
        }

        foreach (double width in Accepted)
        {
            if (Math.Abs(width - widthOctaves) <= 1e-3 * width)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// The filtered impulse response of a capture (IR_Filtrada, Req. 8.5): the capture's impulse passed through a zero-phase
/// band-pass centred on one frequency, on the loopback-referenced time axis.
/// </summary>
/// <remarks>
/// The band is a mask on the spectrum, so the filter moves no arrival: the peak of the filtered impulse sits where the
/// capture's arrival is, which is what lets a band's arrival be read as the capture's own (Property 13). The band is
/// circular, exactly like <see cref="BandpassWindow.Apply"/>, so the caller passes a record that already wraps.
/// </remarks>
public static class FilteredImpulse
{
    /// <summary>Fade on each side of the pass band, in octaves, so the mask never steps.</summary>
    public const double FadeOctaves = 0.5;

    /// <summary>
    /// The band-pass of <paramref name="centerHz"/>, <paramref name="widthOctaves"/> wide, applied to the capture's
    /// impulse on the Grade_Log time axis. The returned points are (ms, amplitude % of the capture peak), the same
    /// convention the impulse view uses.
    /// </summary>
    /// <param name="impulse">The capture's impulse, t = 0 at the loopback.</param>
    /// <param name="sampleRate">The capture's rate.</param>
    /// <param name="centerHz">Centre of the band.</param>
    /// <param name="widthOctaves">The pass width; 1/3 octave when null.</param>
    /// <param name="peakIndex">The capture's peak sample, which the amplitude is scaled to.</param>
    /// <param name="maxPoints">Decimation ceiling of the time axis; 4000 when null.</param>
    public static IReadOnlyList<CurveValue> Compute(
        IReadOnlyList<double> impulse,
        int sampleRate,
        double centerHz,
        double? widthOctaves = null,
        int? peakIndex = null,
        int? maxPoints = null)
    {
        ArgumentNullException.ThrowIfNull(impulse);
        if (impulse.Count == 0)
        {
            throw new ArgumentException("The impulse is empty.", nameof(impulse));
        }
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }
        if (!double.IsFinite(centerHz) || centerHz <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(centerHz));
        }

        double width = widthOctaves ?? FilteredImpulseWidths.Default;
        if (!FilteredImpulseWidths.IsAccepted(width))
        {
            throw new ArgumentOutOfRangeException(
                nameof(widthOctaves),
                widthOctaves,
                "A largura da IR filtrada precisa ser 1/1, 1/2 ou 1/3 de oitava.");
        }

        int length = impulse.Count;
        double[] window = BandpassWindow.Create(
            length,
            sampleRate,
            centerHz,
            width,
            FadeOctaves);

        // One transform pair in each direction: forward the record, mask it, inverse it back to time.
        var spectrum = new Complex[length];
        for (int i = 0; i < length; i++)
        {
            spectrum[i] = new Complex(impulse[i], 0.0);
        }

        Fourier.Forward(spectrum, FourierOptions.Matlab);
        for (int i = 0; i < length; i++)
        {
            spectrum[i] *= window[i];
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);

        int resolvedPeak = peakIndex is { } p && p >= 0 && p < length
            ? p
            : FindPeakIndex(impulse);
        double peakValue = Math.Abs(impulse[resolvedPeak]);
        double scale = peakValue > 0.0 ? 100.0 / peakValue : 0.0;

        var samples = new List<CurveValue>(length);
        for (int i = 0; i < length; i++)
        {
            double timeMs = DspMath.ToSignedLag(i, length) * 1000.0 / sampleRate;
            samples.Add(new CurveValue(timeMs, spectrum[i].Real * scale));
        }

        // Time order of the signed axis, so the chart draws it left to right.
        samples.Sort(static (a, b) => a.X.CompareTo(b.X));

        int ceiling = maxPoints ?? DisplayCurveBuilder.MaxImpulsePoints;
        return DisplayCurveBuilder.DecimateMinMax(samples, ceiling);
    }

    /// <summary>The index of the largest magnitude in a circular record; 0 for an all-zero one.</summary>
    public static int FindPeakIndex(IReadOnlyList<double> impulse)
    {
        ArgumentNullException.ThrowIfNull(impulse);
        int peak = 0;
        double largest = -1.0;
        for (int i = 0; i < impulse.Count; i++)
        {
            double magnitude = Math.Abs(impulse[i]);
            if (magnitude > largest)
            {
                largest = magnitude;
                peak = i;
            }
        }

        return peak;
    }
}
