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
/// The subwoofer's arrival as four independent estimators read it (Req. 14.4): the peak of the band-limited waveform, the
/// leading edge at −20 dB, the leading edge at −30 dB and the peak of the analytic envelope, all in the 30–100 Hz band
/// through a 30 ms gate. The spread between them — the largest minus the smallest of these very four numbers — decides the
/// verdict; a "mal-posto" reading keeps the estimators empty, because a disagreement that large means none of them is the
/// sub's arrival.
/// </summary>
/// <param name="Verdict">Whether the estimators are trustworthy.</param>
/// <param name="PeakMs">The band-limited waveform peak's time, in ms; NaN when unavailable.</param>
/// <param name="Edge20Ms">The −20 dB leading edge's time, in ms; NaN when unavailable.</param>
/// <param name="Edge30Ms">The −30 dB leading edge's time, in ms; NaN when unavailable.</param>
/// <param name="EnvelopeMs">The analytic envelope's peak's time, in ms; NaN when unavailable.</param>
/// <param name="SpreadMs">The largest difference between these four estimators, in ms; NaN when fewer than two exist.</param>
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
/// The subwoofer's arrival read (Req. 14.4): 30–100 Hz, a 30 ms gate, and four INDEPENDENT estimators of where the impulse
/// starts — the peak of the band-limited waveform, the leading edge where it first reaches −20 dB of that peak, the leading
/// edge at −30 dB, and the peak of its analytic envelope. The spread is the difference between the largest and the smallest
/// of those four published numbers, so the verdict can always be reproduced from the reading itself. "Confiável" within
/// 0.15 ms, "mal-posto" above it, in which case the estimators carry no value. This is information only: the solver never
/// uses it to place a delay (Req. 14.3).
/// </summary>
/// <remarks>
/// Inside a 30–100 Hz band a band-limited impulse is a slow lobe, so its leading edges sit milliseconds before its crest:
/// the four estimators of a clean sub typically spread several milliseconds and the reading is "mal-posto". That is the
/// honest answer the method wants — for a subwoofer the question "where does this impulse start" is ill-posed, and the
/// delay is decided by summation, not by an onset. A broad-band capture read with the same code does agree to a fraction
/// of a millisecond, which is what makes the four estimators a measurement rather than a constant.
/// </remarks>
public static class ArrivalTriangulation
{
    /// <summary>The band the arrival is read in, in Hz (Req. 14.4).</summary>
    public static (double Lo, double Hi) Band { get; } = (30.0, 100.0);

    /// <summary>The gate the arrival is read through, in ms — the TOTAL window, centred on the peak (Req. 14.4).</summary>
    public const double GateMs = 30.0;

    /// <summary>
    /// Reads the subwoofer's arrival from <paramref name="ir"/>. A capture that is empty, silent or whose gate holds no
    /// sample is <see cref="ArrivalVerdict.Unavailable"/>.
    /// </summary>
    /// <param name="ir">The impulse response, t = 0 at the loopback reference.</param>
    /// <param name="sampleRateHz">Its rate.</param>
    /// <param name="band">The band to read, in Hz; the design's 30–100 Hz by default.</param>
    /// <param name="gateMs">The gate length, in ms — the total window; 30 by default.</param>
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
        // arrival does not move (Req. 5.11). The four estimators are read on it, inside one 30 ms gate centred on the
        // band-limited peak and clipped to the record.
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

        int gateSamples = Math.Max(4, (int)Math.Round(sampleRateHz * gateMs / 1000.0));
        int gateStart = Math.Max(0, peak - gateSamples / 2);
        int gateEnd = Math.Min(bandLimited.Count - 1, gateStart + gateSamples - 1);

        // The four estimators of Req. 14.4, each an independent reading of where the impulse starts: the crest of the
        // band-limited waveform, the first sample that reaches −20 dB of that crest, the first that reaches −30 dB, and
        // the crest of the analytic envelope. Their spread is taken over exactly these four published numbers.
        double peakMs = peak * 1000.0 / sampleRateHz;
        double edge20Ms = LeadingEdgeMs(bandLimited, gateStart, gateEnd, peakValue, -20.0, sampleRateHz);
        double edge30Ms = LeadingEdgeMs(bandLimited, gateStart, gateEnd, peakValue, -30.0, sampleRateHz);
        double envelopeMs = EnvelopePeakMs(bandLimited, gateStart, gateEnd, sampleRateHz);

        double[] estimates = { peakMs, edge20Ms, edge30Ms, envelopeMs };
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

        return ArrivalReading.Reliable(peakMs, edge20Ms, edge30Ms, envelopeMs, spread);
    }

    /// <summary>
    /// The band's own crest of one capture, in ms, on the same zero-phase mask <see cref="Read"/> band-limits with —
    /// read through the caller's band and a gate of that length around the crest. NaN when the capture cannot supply
    /// one, exactly as <see cref="Read"/>'s own <see cref="ArrivalReading.Unavailable"/> would report.
    /// </summary>
    /// <remarks>
    /// This is the arrival a role reads in its OWN band (Req. 15.6): the crest of the direct sound, which a zero-phase
    /// mask does not move (Req. 5.11). It is deliberately NOT the triangulation's verdict: the four estimators of
    /// Req. 14.4 span the crest AND the two leading edges, so in a narrow band their spread measures the width of the
    /// band's own lobe — about 1/Δf, roughly 1.7 ms over 200–800 Hz — and not the trustworthiness of the capture. The
    /// spread verdict belongs to the subwoofer's 30–100 Hz reading, where the onset genuinely is ill-posed; a front
    /// way's arrival in its own band is well posed, and <see cref="Read"/> would wrongly withhold it. A caller that
    /// needs the sub's verdict calls <see cref="Read"/>; a caller that needs a role's arrival calls this.
    /// </remarks>
    public static double ReadBandPeakMs(
        IReadOnlyList<double> ir,
        int sampleRateHz,
        (double LowHz, double HighHz) band,
        double gateMs)
    {
        ArgumentNullException.ThrowIfNull(ir);
        if (sampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sampleRateHz), sampleRateHz, "The arrival reading needs a positive sample rate.");
        }

        (double lo, double hi) = band;
        if (!(lo > 0.0) || !(hi > lo) || !(hi < sampleRateHz / 2.0) || !(gateMs > 0.0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(band), band, "A leitura de chegada precisa de uma banda válida abaixo de Nyquist e de um gate positivo.");
        }

        if (ir.Count < 8)
        {
            return double.NaN;
        }

        IReadOnlyList<double> bandLimited = BandLimit(ir, sampleRateHz, lo, hi);
        int peak = Peak(bandLimited);
        if (peak < 0)
        {
            return double.NaN;
        }

        // The gate is applied exactly as Read applies its own: Read centres it on this very crest, so the crest always
        // lies inside it and clipping cannot move it. Only a record that carries no crest at all has no arrival.
        int gateSamples = Math.Max(4, (int)Math.Round(sampleRateHz * gateMs / 1000.0));
        int gateStart = Math.Max(0, peak - gateSamples / 2);
        int gateEnd = Math.Min(bandLimited.Count - 1, gateStart + gateSamples - 1);
        if (gateEnd < gateStart)
        {
            return double.NaN;
        }

        return peak * 1000.0 / sampleRateHz;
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

    // The first sample inside the gate whose magnitude reaches `levelDb` of the peak — the leading edge of the direct
    // sound, which is what "where does the impulse start" means in this band. NaN when the gate holds none.
    private static double LeadingEdgeMs(
        IReadOnlyList<double> samples, int first, int last, double peakValue, double levelDb, int sampleRateHz)
    {
        double threshold = peakValue * Math.Pow(10.0, levelDb / 20.0);
        for (int i = first; i <= last; i++)
        {
            if (Math.Abs(samples[i]) >= threshold)
            {
                return i * 1000.0 / sampleRateHz;
            }
        }

        return double.NaN;
    }

    // The peak of the analytic envelope of the gated samples: FFT, zero the negative half, double the positive one,
    // inverse FFT, take the magnitude. The envelope's crest is the lobe's centre, independent of the carrier's phase.
    private static double EnvelopePeakMs(IReadOnlyList<double> samples, int first, int last, int sampleRateHz)
    {
        double[] envelope = Envelope(samples, first, last);
        if (envelope.Length == 0)
        {
            return double.NaN;
        }

        int peakIndex = 0;
        double peakValue = 0.0;
        for (int i = 0; i < envelope.Length; i++)
        {
            if (envelope[i] > peakValue)
            {
                peakValue = envelope[i];
                peakIndex = i;
            }
        }

        return peakValue > 0.0 ? (first + peakIndex) * 1000.0 / sampleRateHz : double.NaN;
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

    // The largest absolute difference between any two finite estimators — the spread of exactly the values published — or
    // NaN when fewer than two are finite.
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
