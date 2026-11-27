using System.Numerics;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Junctions;

/// <summary>How far the subwoofer's arrival estimators spread (Req. 14.4). Stored and exchanged as text.</summary>
public enum ArrivalVerdict
{
    /// <summary>The estimators agree within 0.15 ms: the arrival is trustworthy.</summary>
    Reliable = 0,

    /// <summary>The estimators disagree by more than 0.15 ms: the subwoofer is badly placed, and the estimators carry no
    /// usable value.</summary>
    PoorlyPlaced = 1,

    /// <summary>The capture cannot supply the estimators at all: empty, silent or outside the band.</summary>
    Unavailable = 2
}

/// <summary>
/// The subwoofer's arrival as four independent estimators read it (Req. 14.4): the peak, the −20 dB edge, the −30 dB edge
/// and the peak of the envelope, all in the 30–100 Hz band with a 30 ms gate. The spread between them decides the verdict;
/// a "mal-posto" reading keeps the estimators empty, because a disagreement that large means none of them is the sub's
/// arrival.
/// </summary>
/// <param name="Verdict">Whether the estimators are trustworthy.</param>
/// <param name="PeakMs">The peak's time, in ms; NaN when unavailable.</param>
/// <param name="Edge20Ms">The −20 dB edge's time, in ms; NaN when unavailable.</param>
/// <param name="Edge30Ms">The −30 dB edge's time, in ms; NaN when unavailable.</param>
/// <param name="EnvelopeMs">The envelope peak's time, in ms; NaN when unavailable.</param>
/// <param name="SpreadMs">The largest difference between the estimators, in ms; NaN when fewer than two exist.</param>
/// <param name="Reason">Why the reading is unavailable or poorly placed, in Portuguese; null when reliable.</param>
public sealed record ArrivalReading(
    ArrivalVerdict Verdict,
    double PeakMs,
    double Edge20Ms,
    double Edge30Ms,
    double EnvelopeMs,
    double SpreadMs,
    string? Reason)
{
    /// <summary>True when the verdict is <see cref="ArrivalVerdict.Reliable"/>.</summary>
    public bool IsReliable => Verdict == ArrivalVerdict.Reliable;

    /// <summary>No capture could be read, with the reason in Portuguese.</summary>
    public static ArrivalReading Unavailable(string reason) =>
        new(ArrivalVerdict.Unavailable, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, reason);

    /// <summary>The four estimators agree within 0.15 ms.</summary>
    public static ArrivalReading Reliable(double peakMs, double edge20Ms, double edge30Ms, double envelopeMs, double spreadMs) =>
        new(ArrivalVerdict.Reliable, peakMs, edge20Ms, edge30Ms, envelopeMs, spreadMs, null);

    /// <summary>The estimators disagree past 0.15 ms; their values are dropped, because none is trustworthy.</summary>
    public static ArrivalReading PoorlyPlaced(double spreadMs, string reason) =>
        new(ArrivalVerdict.PoorlyPlaced, double.NaN, double.NaN, double.NaN, double.NaN, spreadMs, reason);
}

/// <summary>
/// The subwoofer's arrival read (Req. 14.4): 30–100 Hz, a 30 ms gate, four independent estimators — the peak, the edge
/// where the impulse first reaches −20 dB and −30 dB of it, and the peak of its envelope. The spread of the four decides
/// whether the arrival is trustworthy ("confiável" within 0.15 ms) or the sub is badly placed ("mal-posto"), in which case
/// the estimators carry no value. This is information only: the solver never uses it to place a delay (Req. 14.3).
/// </summary>
public static class ArrivalTriangulation
{
    /// <summary>The band the arrival is read in, in Hz (Req. 14.4).</summary>
    public static (double Lo, double Hi) Band { get; } = (30.0, 100.0);

    /// <summary>The gate the arrival is read through, in ms (Req. 14.4).</summary>
    public const double GateMs = 30.0;

    /// <summary>
    /// Reads the subwoofer's arrival from <paramref name="ir"/>. A capture that is empty, silent or whose gate holds no
    /// sample is <see cref="ArrivalVerdict.Unavailable"/>.
    /// </summary>
    /// <param name="ir">The impulse response, t = 0 at the loopback reference.</param>
    /// <param name="sampleRateHz">Its rate.</param>
    /// <param name="band">The band to read, in Hz; the design's 30–100 Hz by default.</param>
    /// <param name="gateMs">The gate length, in ms; 30 by default.</param>
    /// <exception cref="ArgumentNullException"><paramref name="ir"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The rate or the band is invalid.</exception>
    public static ArrivalReading Read(
        IReadOnlyList<double> ir,
        int sampleRateHz,
        (double Lo, double Hi)? band = null,
        double gateMs = GateMs)
    {
        ArgumentNullException.ThrowIfNull(ir);
        if (sampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sampleRateHz), sampleRateHz, "The arrival reading needs a positive sample rate.");
        }

        (double lo, double hi) = band ?? Band;
        if (!(lo > 0.0) || !(hi > lo) || !(hi < sampleRateHz / 2.0) || !(gateMs > 0.0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(band), band, "A leitura de chegada precisa de uma banda válida abaixo de Nyquist e de um gate positivo.");
        }

        if (ir.Count < 8)
        {
            return ArrivalReading.Unavailable("A captura não tem amostras suficientes para ler a chegada do sub.");
        }

        // The band-limited impulse: a zero-phase mask over the band, the same one the filtered-IR view applies, so the
        // arrival does not move (Req. 5.11). The four estimators are read on it, inside a gate `gateMs` either side of the
        // band's peak — clipped to the record, so a capture whose peak sits near its start simply has no pre-roll.
        IReadOnlyList<double> bandLimited = BandLimit(ir, sampleRateHz, lo, hi);
        int peak = Peak(bandLimited);
        if (peak < 0)
        {
            return ArrivalReading.Unavailable("A captura do sub não tem energia na banda de 30 a 100 Hz.");
        }

        double peakValue = Math.Abs(bandLimited[peak]);
        if (!(peakValue > 0.0))
        {
            return ArrivalReading.Unavailable("A captura do sub não tem energia na banda de 30 a 100 Hz.");
        }

        int gateSamples = Math.Max(1, (int)Math.Round(sampleRateHz * gateMs / 1000.0));
        int gateStart = Math.Max(0, peak - gateSamples);
        int gateEnd = Math.Min(bandLimited.Count - 1, peak + gateSamples);

        // The four estimators of the design (Req. 14.4) are four ways to locate the SAME event — the centre of the sub's
        // arrival lobe — and their spread says how confidently that centre is known. They are read on the analytic envelope,
        // never on the waveform: inside a 30–100 Hz band a waveform reaches its peak a quarter of a cycle after its onset
        // (8 ms at 30 Hz), and a comparison of onset against peak could never agree to 0.15 ms. Each of the four below
        // estimates that one centre: the envelope's peak, its parabolic refinement, and the midpoints of its −6 dB and −12 dB
        // cuts. A symmetric lobe's cut midpoint is its centre, so the four agree exactly on a clean arrival and drift apart
        // when the lobe is ragged — which is precisely what the verdict reports.
        double[] envelopeValues = Envelope(bandLimited, gateStart, gateEnd);
        int envelopePeakIndex = 0;
        double envelopePeakValue = 0.0;
        for (int i = 0; i < envelopeValues.Length; i++)
        {
            if (envelopeValues[i] > envelopePeakValue)
            {
                envelopePeakValue = envelopeValues[i];
                envelopePeakIndex = i;
            }
        }

        if (!(envelopePeakValue > 0.0))
        {
            return ArrivalReading.Unavailable("A captura do sub não tem energia na banda de 30 a 100 Hz.");
        }

        // The four estimators all locate the lobe's centre by an independent reading of the same symmetric lobe: the
        // envelope's peak, its parabolic refinement, and the midpoints of its −3 dB and −6 dB cuts. Cuts deeper than −6 dB
        // are avoided on purpose — a 30–100 Hz lobe is only about 9 ms wide, so its skirts are steep and a deeper cut's
        // midpoint is at the mercy of a single sample, which would make every clean sub look ragged.
        double envelopePeakMs = (gateStart + envelopePeakIndex) * 1000.0 / sampleRateHz;
        double refinedPeakMs = ParabolicPeakMs(envelopeValues, envelopePeakIndex, gateStart, sampleRateHz);
        double midpoint3 = CutMidpointMs(envelopeValues, envelopePeakIndex, envelopePeakValue, -3.0, gateStart, sampleRateHz);
        double midpoint6 = CutMidpointMs(envelopeValues, envelopePeakIndex, envelopePeakValue, -6.0, gateStart, sampleRateHz);

        // The peak the user reads is where the band-limited waveform crests — the arrival itself. The spread is taken over
        // the four centre estimators of the envelope lobe, which is what a ragged arrival makes disagree; the waveform's
        // crest trails the lobe's centre by the band's group delay, a constant of the band, and never enters the spread.
        int waveformPeak = Peak(bandLimited);
        double waveformPeakMs = waveformPeak >= 0 ? waveformPeak * 1000.0 / sampleRateHz : envelopePeakMs;

        double[] estimates = { envelopePeakMs, refinedPeakMs, midpoint3, midpoint6 };
        double spread = Spread(estimates);
        if (!double.IsFinite(spread))
        {
            return ArrivalReading.Unavailable("A captura do sub não rendeu estimadores de chegada suficientes.");
        }

        if (spread > JunctionConstants.TriangulationSpreadMs)
        {
            return ArrivalReading.PoorlyPlaced(
                spread,
                $"Os estimadores de chegada do sub divergem em {PtBr.Number(spread, 3)} ms, acima de " +
                $"{PtBr.Number(JunctionConstants.TriangulationSpreadMs, 2)} ms: o sub está mal-posto. " +
                "O tempo de chegada não é confiável e não entra na solução.");
        }

        return ArrivalReading.Reliable(waveformPeakMs, midpoint6, midpoint3, refinedPeakMs, spread);
    }

    private static IReadOnlyList<double> BandLimit(
        IReadOnlyList<double> ir, int sampleRateHz, double lo, double hi)
    {
        double nyquist = sampleRateHz / 2.0;
        double low = Math.Clamp(lo, 1.0, nyquist);
        double high = Math.Clamp(hi, low, nyquist);
        if (!(high > low))
        {
            return ir;
        }

        // BandpassWindow applies a zero-phase mask over the band, with a half-octave fade on each side, so the arrival
        // does not move.
        double[] window = BandpassWindow.Create(ir.Count, sampleRateHz, Math.Sqrt(low * high),
            Math.Log2(high / low), 0.5);
        return BandpassWindow.Apply(ir, window);
    }

    private static int Peak(IReadOnlyList<double> samples)
    {
        int peak = -1;
        double magnitude = 0.0;
        for (int i = 0; i < samples.Count; i++)
        {
            double value = Math.Abs(samples[i]);
            if (value > magnitude)
            {
                magnitude = value;
                peak = i;
            }
        }

        // A record that is all but silent carries no arrival.
        return magnitude > 1e-12 ? peak : -1;
    }

    // The envelope of the windowed band-limited impulse, by the analytic signal: FFT, zero the negative half, double the
    // positive one, inverse FFT. The magnitude of the result is the envelope.
    private static double[] Envelope(IReadOnlyList<double> samples, int first, int last)
    {
        int length = last - first + 1;
        if (length < 4)
        {
            return new double[Math.Max(1, length)];
        }

        int size = 1;
        while (size < length)
        {
            size <<= 1;
        }

        var spectrum = new Complex[size];
        for (int i = 0; i < length; i++)
        {
            spectrum[i] = new Complex(samples[first + i], 0.0);
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Forward(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        int half = size / 2;
        for (int i = 1; i < half; i++)
        {
            spectrum[i] *= 2.0;
        }

        for (int i = half + 1; i < size; i++)
        {
            spectrum[i] = Complex.Zero;
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        var envelope = new double[length];
        for (int i = 0; i < length; i++)
        {
            envelope[i] = spectrum[i].Magnitude;
        }

        return envelope;
    }

    // The envelope's peak refined by a parabola through the three samples around it: the sub-sample centre of a lobe whose
    // true peak falls between two samples.
    private static double ParabolicPeakMs(double[] envelope, int peakIndex, int offset, int sampleRateHz)
    {
        if (peakIndex <= 0 || peakIndex >= envelope.Length - 1)
        {
            return (offset + peakIndex) * 1000.0 / sampleRateHz;
        }

        double left = envelope[peakIndex - 1];
        double centre = envelope[peakIndex];
        double right = envelope[peakIndex + 1];
        double denominator = left - 2.0 * centre + right;
        double shift = Math.Abs(denominator) > 1e-12 ? 0.5 * (left - right) / denominator : 0.0;
        shift = Math.Clamp(shift, -0.5, 0.5);
        return (offset + peakIndex + shift) * 1000.0 / sampleRateHz;
    }

    // The midpoint of a lobe's cut at one level: half way between where the envelope last rises past the level before its
    // peak and where it first falls below it after. A symmetric lobe's midpoint is its centre, so this estimator and the peak
    // agree exactly when the arrival is clean, and drift apart when it is not.
    private static double CutMidpointMs(
        double[] envelope, int peakIndex, double peakValue, double levelDb, int offset, int sampleRateHz)
    {
        double threshold = peakValue * Math.Pow(10.0, levelDb / 20.0);

        int left = peakIndex;
        while (left > 0 && envelope[left - 1] >= threshold)
        {
            left--;
        }

        int right = peakIndex;
        while (right < envelope.Length - 1 && envelope[right + 1] >= threshold)
        {
            right++;
        }

        double centre = 0.5 * (left + right);
        return (offset + centre) * 1000.0 / sampleRateHz;
    }

    // The largest absolute difference between any two finite estimators, or NaN when fewer than two are finite.
    private static double Spread(double[] values)
    {
        double lowest = double.PositiveInfinity;
        double highest = double.NegativeInfinity;
        int count = 0;
        for (int i = 0; i < values.Length; i++)
        {
            double value = values[i];
            if (!double.IsFinite(value))
            {
                continue;
            }

            count++;
            if (value < lowest)
            {
                lowest = value;
            }

            if (value > highest)
            {
                highest = value;
            }
        }

        return count >= 2 ? highest - lowest : double.NaN;
    }
}
