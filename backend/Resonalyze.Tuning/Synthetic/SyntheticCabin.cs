using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Distortion;

namespace Resonalyze.Tuning.Synthetic;

/// <summary>
/// A driver of the synthetic cabin: a band-limited transfer function arriving at a known time, with the harmonic levels
/// a non-linear capture of it produces. HD2 and HD3 are amplitudes relative to the fundamental, dB below it.
/// </summary>
/// <param name="Name">Display name, in Portuguese, e.g. "Subwoofer 12&quot; (Porta-Malas)".</param>
/// <param name="ArrivalMs">Flight time from the driver to the microphone, in ms.</param>
/// <param name="LowCutHz">Acoustic high-pass corner of the driver.</param>
/// <param name="HighCutHz">Acoustic low-pass corner of the driver.</param>
/// <param name="GainDb">Level of the fundamental, dB.</param>
/// <param name="Hd2Db">Second harmonic, dB relative to the fundamental.</param>
/// <param name="Hd3Db">Third harmonic, dB relative to the fundamental.</param>
/// <param name="Role">Suggested role of the channel.</param>
/// <param name="Side">Suggested side of the channel.</param>
/// <param name="Zone">Suggested zone of the channel.</param>
public sealed record SyntheticDriver(
    string Name,
    double ArrivalMs,
    double LowCutHz,
    double HighCutHz,
    double GainDb,
    double Hd2Db,
    double Hd3Db,
    string Role,
    string Side,
    string Zone);

/// <summary>One run of a synthetic capture: the microphone and loopback signals the fake backend would hand up.</summary>
/// <param name="Microphone">The microphone channel of one sweep run.</param>
/// <param name="Loopback">The loopback reference of the same run: the played sweep, delayed by the buffer.</param>
/// <param name="ArrivalMs">The driver's flight time, positive after the loopback's t = 0.</param>
public sealed record SyntheticCapture(
    float[] Microphone,
    float[] Loopback,
    double ArrivalMs);

/// <summary>
/// The synthetic cabin of the test suite and of the demonstration (Req. 8.6): drivers whose harmonic levels are known, in
/// two modes. The IR mode returns the transfer impulse the charts and the display read; the sweep mode plays a real
/// exponential sweep through a polynomial non-linearity and returns the recorded microphone signal, which is what the
/// distortion analyzer has to be able to invert.
/// </summary>
/// <remarks>
/// The non-linearity is <c>y = x + a₂x² + a₃x³</c>, and the levels the analyzer recovers are those it puts in the
/// harmonic packets: the exponential-sweep method maps a constant aₙ to a harmonic n−1 orders below the fundamental in
/// the deconvolution's time axis. Keeping the model analytic in the frequency domain would hide the very step the
/// analyzer performs, so the sweep mode convolves in the time domain instead.
/// </remarks>
public static class SyntheticCabin
{
    /// <summary>The exponential sweep the demonstration plays; the same generator the app capture uses.</summary>
    /// <param name="lowHz">Low edge of the sweep.</param>
    /// <param name="highHz">High edge of the sweep.</param>
    /// <param name="sampleRate">Rate to play at.</param>
    /// <param name="durationSeconds">Duration of one run, which fixes the resolution of the analysis.</param>
    public static SweepSignal Sweep(double lowHz, double highHz, int sampleRate, double durationSeconds = 3.0) =>
        SweepSignal.Generate(lowHz, highHz, sampleRate, durationSeconds);

    /// <summary>
    /// The band-limited transfer impulse of a driver on a circular record, t = 0 at the loopback and the arrival at
    /// <see cref="SyntheticDriver.ArrivalMs"/>. A fractional arrival is carried by the circular buffer, so the peak lands
    /// on the sample nearest the true one.
    /// </summary>
    public static (double[] Impulse, int PeakIndex) TransferImpulse(
        SyntheticDriver driver,
        int sampleRate,
        int length = 65_536)
    {
        ArgumentNullException.ThrowIfNull(driver);
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }
        if (length < 4 || (length & (length - 1)) != 0)
        {
            throw new ArgumentException("The record length must be a power of two.", nameof(length));
        }

        var band = new CrossoverSpec(
            CrossoverKind.BandPass,
            LowPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, driver.HighCutHz, 12),
            HighPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, driver.LowCutHz, 12));

        var spectrum = new Complex[length];
        int half = length / 2;
        double delaySeconds = driver.ArrivalMs / 1000.0;
        double gain = Math.Pow(10.0, driver.GainDb / 20.0);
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
            double magnitude = Math.Abs(impulse[i]);
            if (magnitude > peak)
            {
                peak = magnitude;
                peakIndex = i;
            }
        }

        return (impulse, peakIndex);
    }

    /// <summary>
    /// The coefficients of the polynomial non-linearity that produces <see cref="SyntheticDriver.Hd2Db"/> and
    /// <see cref="SyntheticDriver.Hd3Db"/> against a unit sine. With x = sin θ, x² = ½(1 − cos 2θ) puts a₂/2 in the
    /// second harmonic, and x³ = ¼(3 sin θ − sin 3θ) puts a₃/4 in the third — but also 3a₃/4 back into the
    /// fundamental, so the fundamental's gain is 1 + 3a₃/4, not 1. The ratios the analyzer reads are relative to that
    /// gain, so the coefficients are solved against it rather than approximated; ignoring it put both levels about
    /// 1.4 dB low at −25 dB.
    /// </summary>
    public static (double A2, double A3) NonlinearityCoefficients(double hd2Db, double hd3Db)
    {
        double r2 = Math.Pow(10.0, hd2Db / 20.0);
        double r3 = Math.Pow(10.0, hd3Db / 20.0);

        double a3 = 4.0 * r3 / (1.0 - 3.0 * r3);
        double fundamentalGain = 1.0 + 3.0 * a3 / 4.0;
        double a2 = 2.0 * r2 * fundamentalGain;
        return (a2, a3);
    }

    /// <summary>
    /// Plays the sweep through the driver and its non-linearity, and returns the signals one capture run hands up. The
    /// loopback is the played sweep delayed by <paramref name="bufferDelaySamples"/>; the microphone is the non-linear
    /// response of the driver's impulse delayed by the same buffer, plus optional noise.
    /// </summary>
    /// <param name="driver">The driver being measured.</param>
    /// <param name="signal">The sweep to play.</param>
    /// <param name="bufferDelaySamples">The buffer latency the loopback shares with the microphone.</param>
    /// <param name="noiseAmplitude">Peak of the uniform noise added to the microphone, absolute.</param>
    /// <param name="clippingLevel">Full-scale ceiling; null for no clipping.</param>
    public static SyntheticCapture Capture(
        SyntheticDriver driver,
        SweepSignal signal,
        int bufferDelaySamples = 0,
        double noiseAmplitude = 0.0,
        double? clippingLevel = null)
    {
        ArgumentNullException.ThrowIfNull(driver);
        ArgumentNullException.ThrowIfNull(signal);
        if (bufferDelaySamples < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bufferDelaySamples));
        }

        (double[] impulse, _) = TransferImpulse(driver, signal.SampleRate, signal.RecordLength);
        (double a2, double a3) = NonlinearityCoefficients(driver.Hd2Db, driver.Hd3Db);

        // The driver's linear response to the played sweep, in the time domain.
        double[] linear = FastConvolution.Convolve(signal.Samples, impulse);

        int total = Math.Max(linear.Length, signal.Samples.Length) + bufferDelaySamples;
        var microphone = new float[total];
        var loopback = new float[total];
        var rng = noiseAmplitude > 0.0 ? new Random(17) : null;

        for (int i = 0; i < total; i++)
        {
            int write = i - bufferDelaySamples;
            double played = write >= 0 && write < signal.Samples.Length ? signal.Samples[write] : 0.0;
            loopback[i] = (float)played;

            double x = write >= 0 && write < linear.Length ? linear[write] : 0.0;
            // The non-linearity alone turns the excitation into its harmonics; the fundamental stays as it was.
            double shaped = x + a2 * x * x + a3 * x * x * x;
            double sample = shaped;
            if (rng is not null)
            {
                sample += (rng.NextDouble() * 2.0 - 1.0) * noiseAmplitude;
            }
            if (clippingLevel is { } ceiling)
            {
                sample = Math.Clamp(sample, -ceiling, ceiling);
            }

            microphone[i] = (float)sample;
        }

        return new SyntheticCapture(microphone, loopback, driver.ArrivalMs);
    }

    /// <summary>
    /// The distortion record a driver's known harmonics produce, on the Grade_Log, for a capture that was generated
    /// without playing a sweep (the demonstration suite of Req. 8.6). Every point outside what the driver's band and
    /// the harmonic's own product can reach is a null, exactly as the analyzer leaves it, and the noise floor is set
    /// well below the harmonics so the view has a real floor to fade against.
    /// </summary>
    /// <param name="driver">The driver whose harmonic levels are known.</param>
    /// <param name="floorDb">The noise floor, dB below the fundamental.</param>
    public static DistortionRecord KnownDistortionRecord(SyntheticDriver driver, double floorDb = -78.0)
    {
        ArgumentNullException.ThrowIfNull(driver);

        double[] frequencies = [.. LogGrid.Default];
        int count = frequencies.Length;
        double hd2 = Math.Pow(10.0, driver.Hd2Db / 20.0);
        double hd3 = Math.Pow(10.0, driver.Hd3Db / 20.0);
        double thd = Math.Sqrt(hd2 * hd2 + hd3 * hd3);
        double floor = Math.Pow(10.0, floorDb / 20.0);

        var fundamental = new double?[count];
        var second = new double?[count];
        var third = new double?[count];
        var total = new double?[count];
        var noise = new double?[count];

        for (int i = 0; i < count; i++)
        {
            double frequency = frequencies[i];
            if (frequency < driver.LowCutHz || frequency > driver.HighCutHz)
            {
                continue;
            }

            // The fundamental is a flat level inside the driver's band; the harmonics only exist where their product
            // stays inside it, which is the same rule the analyzer applies to the sweep's flat part.
            fundamental[i] = driver.GainDb;
            second[i] = frequency * 2.0 <= driver.HighCutHz ? hd2 : null;
            third[i] = frequency * 3.0 <= driver.HighCutHz ? hd3 : null;
            total[i] = (second[i] is not null || third[i] is not null) ? thd : null;
            noise[i] = floor;
        }

        return new DistortionRecord(
            FrequenciesHz: frequencies,
            FundamentalDb: fundamental,
            HarmonicRatio: new Dictionary<int, double?[]>
            {
                [2] = second,
                [3] = third
            },
            ThdRatio: total,
            NoiseFloorRatio: noise,
            UnreliableOrders: [],
            Warnings: []);
    }
}

/// <summary>
/// A generated exponential sweep, in double precision, together with the inverse filter that undoes it at the same
/// normalization the app's capture uses.
/// </summary>
public sealed record SweepSignal(
    double[] Samples,
    double[] InverseFilter,
    double LowFrequencyHz,
    double HighFrequencyHz,
    int SampleRate,
    int RecordLength)
{
    /// <summary>Fraction of the run each fade occupies. A fixed sample count would click at low frequencies, where a
    /// handful of milliseconds is a fraction of one cycle; 2 % of the run is several cycles even at 20 Hz.</summary>
    private const double FadeFraction = 0.02;

    /// <summary>An exponential (log) sweep from <paramref name="lowHz"/> to <paramref name="highHz"/>, and its inverse.</summary>
    public static SweepSignal Generate(double lowHz, double highHz, int sampleRate, double durationSeconds)
    {
        if (!(lowHz > 0.0) || !(highHz > lowHz))
        {
            throw new ArgumentOutOfRangeException(nameof(highHz));
        }
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }
        if (!(durationSeconds > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(durationSeconds));
        }

        int n = (int)Math.Round(sampleRate * durationSeconds);
        int recordLength = DspMath.NextPowerOfTwo(n + sampleRate / 4);

        double beta = Math.Log(highHz / lowHz);
        double startPhase = 2.0 * Math.PI * lowHz * n / (sampleRate * beta);
        var samples = new double[n];
        int fade = Math.Max(1, (int)Math.Round(n * FadeFraction));
        int fadeIn = fade;
        int fadeOut = fade;
        int fadeOutStart = n - fadeOut;
        for (int i = 0; i < n; i++)
        {
            double phase = startPhase * Math.Exp(i / (double)n * beta);
            double envelope = 1.0;
            if (i < fadeIn)
            {
                envelope = i / (double)fadeIn;
            }
            else if (i >= fadeOutStart)
            {
                envelope = (n - 1 - i) / (double)fadeOut;
            }

            samples[i] = Math.Sin(phase) * envelope;
        }

        // The inverse filter the app uses: the reversed sweep, compensated for the sweep's per-octave energy, scaled so
        // the deconvolution lands at unit peak with the capture's normalization.
        double octaves = beta / Math.Log(2.0);
        double inverseScale = 2.0 * beta * highHz / sampleRate;
        double perSampleDecay = Math.Pow(2.0, octaves / n);
        var inverse = new double[n];
        for (int i = 0; i < n; i++)
        {
            inverse[i] = samples[n - i - 1] * Math.Pow(perSampleDecay, -i) * inverseScale;
        }

        return new SweepSignal(samples, inverse, lowHz, highHz, sampleRate, recordLength);
    }

    /// <summary>
    /// A signal that was already played, with the inverse filter and geometry of the sweep it came from. The sweep's
    /// edges are read back from the signal's own phase trajectory, so a caller that only has the played samples (the
    /// fake backend, an archived capture) produces the same deconvolution as the generator did.
    /// </summary>
    /// <param name="samples">The played sweep, sample for sample.</param>
    /// <param name="sampleRate">The rate it was played at.</param>
    public static SweepSignal FromPlayedSweep(IReadOnlyList<double> samples, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Count < 2)
        {
            throw new ArgumentException("A varredura precisa de pelo menos duas amostras.", nameof(samples));
        }
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        var copy = new double[samples.Count];
        for (int i = 0; i < samples.Count; i++)
        {
            copy[i] = samples[i];
        }

        (double low, double high) = EstimateEdges(copy, sampleRate);
        double beta = Math.Log(high / low);
        int n = copy.Length;
        double octaves = beta / Math.Log(2.0);
        double inverseScale = 2.0 * beta * high / sampleRate;
        double perSampleDecay = Math.Pow(2.0, octaves / n);
        var inverse = new double[n];
        for (int i = 0; i < n; i++)
        {
            inverse[i] = copy[n - i - 1] * Math.Pow(perSampleDecay, -i) * inverseScale;
        }

        return new SweepSignal(
            copy,
            inverse,
            low,
            high,
            sampleRate,
            DspMath.NextPowerOfTwo(n + sampleRate / 4));
    }

    /// <summary>
    /// The band edges of an exponential sweep read back from its samples: the instantaneous frequency at both ends,
    /// with the pale edges of the fade ignored. The estimator is deliberately simple and only has to agree with what the
    /// generator achieved, which it does to well under a percent.
    /// </summary>
    public static (double LowHz, double HighHz) EstimateEdges(IReadOnlyList<double> samples, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Count < 4 || sampleRate <= 0)
        {
            throw new ArgumentException("A varredura não tem amostras suficientes.", nameof(samples));
        }

        int n = samples.Count;
        int window = Math.Max(2, n / 100);
        double At(int start)
        {
            double crossings = 0.0;
            for (int i = Math.Max(1, start); i < Math.Min(n, start + window); i++)
            {
                if ((samples[i - 1] <= 0.0 && samples[i] > 0.0) || (samples[i - 1] >= 0.0 && samples[i] < 0.0))
                {
                    crossings += 0.5;
                }
            }

            return crossings * sampleRate / Math.Max(1, Math.Min(n, start + window) - Math.Max(1, start));
        }

        // The first and last 2 % are the fades; read just inside each.
        double low = At((int)Math.Round(n * 0.03));
        double high = Math.Max(low * 1.0001, At((int)Math.Round(n * 0.95)));
        return (low, high);
    }

    /// <summary>The geometry the distortion analyzer places its packets with: the sweep's real edges and rate, and the
    /// frequencies its fades reach.</summary>
    public SweepGeometry Geometry
    {
        get
        {
            // An exponential sweep's frequency is a function of the sample: f(i) = low·exp(i/n·ln(high/low)).
            double beta = Math.Log(HighFrequencyHz / LowFrequencyHz);
            double AtSample(int index) =>
                LowFrequencyHz * Math.Exp(Math.Clamp(index, 0, Samples.Length) / (double)Samples.Length * beta);

            return new SweepGeometry(
                LowFrequencyHz,
                HighFrequencyHz,
                Samples.Length / (double)SampleRate,
                SampleRate,
                Samples.Length,
                FullAmplitudeLowFrequencyHz: AtSample((int)Math.Round(Samples.Length * FadeFraction)),
                FullAmplitudeEndFrequencyHz: AtSample(Samples.Length - (int)Math.Round(Samples.Length * FadeFraction)));
        }
    }

    /// <summary>The played sweep as the capture hands it to the analyzer (single precision, the audio layer's samples).</summary>
    public float[] ToPlaybackSamples()
    {
        var samples = new float[Samples.Length];
        for (int i = 0; i < Samples.Length; i++)
        {
            samples[i] = (float)Samples[i];
        }

        return samples;
    }

    /// <summary>The inverse filter as the capture hands it to the analyzer.</summary>
    public float[] ToInverseFilterSamples()
    {
        var samples = new float[InverseFilter.Length];
        for (int i = 0; i < InverseFilter.Length; i++)
        {
            samples[i] = (float)InverseFilter[i];
        }

        return samples;
    }
}
