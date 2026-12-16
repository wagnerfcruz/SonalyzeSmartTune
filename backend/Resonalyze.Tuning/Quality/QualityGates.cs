using System.Numerics;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Quality;

/// <summary>
/// What the gate reads from a capture as numbers, before any threshold is applied (Req. 10.1): the loopback and
/// microphone peaks, the clipping flag the backend set, the signal-to-noise ratio and the median coherence in the driver's
/// band, the drift against an earlier repetition and whether the round declared the channel's filters. Every measurement
/// is nullable: a capture that carries none of them, as a REW import does, leaves the check not evaluated (Req. 10.7).
/// </summary>
/// <param name="HasLoopbackReference">t = 0 is the loopback reference.</param>
/// <param name="LoopbackPeakDbfs">Peak of the loopback channel; null when there is none or it is unknown.</param>
/// <param name="MicPeakDbfs">Peak of the microphone channel; null when unknown.</param>
/// <param name="Clipping">The audio backend reported clipping; null when it reported nothing.</param>
/// <param name="SnrDb">Signal-to-noise ratio in the driver's band; null when it could not be read.</param>
/// <param name="CoherenceMedian">Median γ² in the driver's band; null without coherence (Req. 10.7).</param>
/// <param name="DriftMs">Time difference against an earlier repetition of the same channel, point and round, in ms;
/// null when there is no earlier repetition.</param>
/// <param name="FiltersDeclared">Whether the round's configuration version declares this channel's filters; null when the
/// project does not say.</param>
public sealed record CaptureMeasurements(
    bool HasLoopbackReference,
    double? LoopbackPeakDbfs,
    double? MicPeakDbfs,
    bool? Clipping,
    double? SnrDb,
    double? CoherenceMedian,
    double? DriftMs,
    bool? FiltersDeclared);

/// <summary>
/// The thresholds the gate holds a capture against, so an electrical capture can be judged by its own (Req. 12.1): a
/// cable has neither room noise nor cabin reflections, so it can be asked for a higher coherence and signal-to-noise
/// than a microphone in a car. The defaults are the acoustic ones of Req. 10.4–10.6.
/// </summary>
/// <param name="SignalToNoiseMinimumDb">Below this the capture fails.</param>
/// <param name="SignalToNoiseWarningDb">Below this it passes with a warning.</param>
/// <param name="CoherenceMinimum">Below this it fails.</param>
public sealed record GateThresholds(
    double SignalToNoiseMinimumDb,
    double SignalToNoiseWarningDb,
    double CoherenceMinimum)
{
    /// <summary>The acoustic thresholds of Req. 10.4–10.6.</summary>
    public static GateThresholds Acoustic { get; } = new(
        QualityGates.SignalToNoiseMinimumDb,
        QualityGates.SignalToNoiseWarningDb,
        QualityGates.CoherenceMinimum);

    /// <summary>The thresholds of an electrical capture: the DSP's output wired to the interface's input (Req. 12.1).</summary>
    public static GateThresholds Electrical { get; } = new(
        SignalToNoiseMinimumDb: 40.0,
        SignalToNoiseWarningDb: 50.0,
        CoherenceMinimum: 0.95);
}

/// <summary>
/// The quality gate of a capture (Req. 10.1–10.9, 11.5): it turns the capture's measurements into one check per
/// question — loopback, clipping, signal-to-noise, coherence, drift against a repetition, declared filters — and one
/// verdict, the worst check that was evaluated. The thresholds live in <see cref="Classify"/>, so the same pure model
/// answers <see cref="Evaluate"/> and the tests; a check with no measurement is
/// <see cref="CheckStatus.NotEvaluated"/> and never fails the capture (Req. 10.7).
/// </summary>
public static class QualityGates
{
    /// <summary>Loopback peaks below this fail the capture (Req. 10.2).</summary>
    public const double LoopbackMinimumDbfs = -45.0;

    /// <summary>Peaks at or above this fail the capture (Req. 10.3).</summary>
    public const double ClippingCeilingDbfs = -0.1;

    /// <summary>Signal-to-noise ratios below this fail the capture (Req. 10.4).</summary>
    public const double SignalToNoiseMinimumDb = 20.0;

    /// <summary>Signal-to-noise ratios below this pass with a warning (Req. 10.5).</summary>
    public const double SignalToNoiseWarningDb = 30.0;

    /// <summary>Median coherence below this fails the capture (Req. 10.6).</summary>
    public const double CoherenceMinimum = 0.8;

    /// <summary>Drifts above this fail the capture (Req. 10.8).</summary>
    public const double DriftMaximumMs = 0.05;

    /// <summary>Drifts at or above this pass with a warning (Req. 10.9).</summary>
    public const double DriftWarningMs = 0.02;

    /// <summary>Stable English code of the loopback check.</summary>
    public const string LoopbackCode = "LOOPBACK";

    /// <summary>Stable English code of the clipping check.</summary>
    public const string ClippingCode = "CLIPPING";

    /// <summary>Stable English code of the signal-to-noise check.</summary>
    public const string SignalToNoiseCode = "SNR";

    /// <summary>Stable English code of the coherence check.</summary>
    public const string CoherenceCode = "COHERENCE";

    /// <summary>Stable English code of the drift check.</summary>
    public const string DriftCode = "DRIFT";

    /// <summary>Stable English code of the declared-filters check.</summary>
    public const string FiltersDeclaredCode = "FILTERS_DECLARED";

    /// <summary>The checks <see cref="Evaluate(CaptureEvidence, GateContext)"/> returns, in this order.</summary>
    public static IReadOnlyList<string> Codes { get; } = Array.AsReadOnly(new[]
    {
        LoopbackCode,
        ClippingCode,
        SignalToNoiseCode,
        CoherenceCode,
        DriftCode,
        FiltersDeclaredCode
    });

    /// <summary>The band and the comparison window of the drift search, in ms either side of zero.</summary>
    public const double DriftSearchRangeMs = 2.0;

    /// <summary>The threshold model (Req. 10.2–10.6, 10.8, 10.9): the status of <paramref name="code"/> for
    /// <paramref name="value"/>. A null value, or a code the gate does not run, is <see cref="CheckStatus.NotEvaluated"/>.
    /// The signal-to-noise and coherence thresholds come from <paramref name="thresholds"/>, the acoustic ones by
    /// default.</summary>
    public static CheckStatus Classify(string code, double? value, GateThresholds? thresholds = null)
    {
        if (value is not { } measured || !double.IsFinite(measured))
        {
            return CheckStatus.NotEvaluated;
        }

        GateThresholds limits = thresholds ?? GateThresholds.Acoustic;
        return code switch
        {
            LoopbackCode => measured < LoopbackMinimumDbfs ? CheckStatus.Failed : CheckStatus.Passed,
            ClippingCode => measured >= ClippingCeilingDbfs ? CheckStatus.Failed : CheckStatus.Passed,
            SignalToNoiseCode => measured < limits.SignalToNoiseMinimumDb
                ? CheckStatus.Failed
                : measured < limits.SignalToNoiseWarningDb ? CheckStatus.Warning : CheckStatus.Passed,
            CoherenceCode => measured < limits.CoherenceMinimum ? CheckStatus.Failed : CheckStatus.Passed,
            DriftCode => Math.Abs(measured) > DriftMaximumMs
                ? CheckStatus.Failed
                : Math.Abs(measured) >= DriftWarningMs ? CheckStatus.Warning : CheckStatus.Passed,
            FiltersDeclaredCode => measured > 0.0 ? CheckStatus.Passed : CheckStatus.Failed,
            _ => CheckStatus.NotEvaluated
        };
    }

    /// <summary>
    /// The worst status among <paramref name="checks"/>, counting neither the checks not evaluated nor the informational
    /// ones; the verdict of a capture whose every threshold check was not evaluated is itself not evaluated.
    /// </summary>
    public static CheckStatus Overall(IReadOnlyList<QualityCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);

        // Ranked explicitly rather than relying on the numeric order of CheckStatus, where NotEvaluated sits above Warning.
        CheckStatus overall = CheckStatus.NotEvaluated;
        int worstSeverity = 0;
        for (int i = 0; i < checks.Count; i++)
        {
            QualityCheck check = checks[i];
            if (check.Informational)
            {
                continue;
            }

            int severity = SeverityOf(check.Status);
            if (severity > worstSeverity)
            {
                worstSeverity = severity;
                overall = check.Status;
            }
        }

        return overall;
    }

    private static int SeverityOf(CheckStatus status) => status switch
    {
        CheckStatus.Failed => 3,
        CheckStatus.Warning => 2,
        CheckStatus.Passed => 1,
        _ => 0
    };

    /// <summary>
    /// Evaluates one capture (Req. 10.1): reads what the evidence and its context carry and returns one check per
    /// question, in <see cref="Codes"/> order, with the reason in Portuguese.
    /// </summary>
    public static QualityVerdict Evaluate(CaptureEvidence capture, GateContext context)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(context);

        DriverBand band = context.Band ?? new DriverBand(
            capture.LowFrequencyHz > 0 ? capture.LowFrequencyHz : DriverBand.Midbass.LowHz,
            capture.HighFrequencyHz > capture.LowFrequencyHz ? capture.HighFrequencyHz : DriverBand.Midbass.HighHz);

        CaptureMeasurements measurements = Measure(capture, context, band);
        QualityVerdict verdict = Evaluate(measurements, band, context.Thresholds, HasSignal(capture.ImpulseResponse));

        // The driver's absolute polarity is reported as information on every capture (Req. 10.12): it never fails one,
        // and the engine takes relative polarities from the sum of the ways only (Req. 10.14).
        var checks = new List<QualityCheck>(verdict.Checks.Count + 1);
        checks.AddRange(verdict.Checks);
        checks.Add(PolarityCheck.Absolute(EstimatePolarity(capture.ImpulseResponse)));
        return new QualityVerdict(verdict.Overall, checks);
    }

    /// <summary>The absolute polarity the first lobe reads positive or negative; indeterminate for an empty or silent
    /// capture.</summary>
    public static PolarityEstimate EstimatePolarity(IReadOnlyList<double> impulseResponse)
    {
        ArgumentNullException.ThrowIfNull(impulseResponse);

        var samples = new Complex[impulseResponse.Count];
        for (int i = 0; i < impulseResponse.Count; i++)
        {
            samples[i] = new Complex(impulseResponse[i], 0.0);
        }

        return VirtualCrossoverAnalysis.EstimatePolarity(samples);
    }

    /// <summary>The absolute polarity and how strongly the first lobe reads: the amplitude of the first sample reaching a
    /// quarter of the peak, over the peak, from 0 to 1. A weak lobe reads near 0.25 and an indeterminate capture 0.
    /// </summary>
    public static (PolarityEstimate Polarity, double Confidence) EstimatePolarityWithConfidence(
        IReadOnlyList<double> impulseResponse)
    {
        ArgumentNullException.ThrowIfNull(impulseResponse);

        double peak = 0.0;
        for (int i = 0; i < impulseResponse.Count; i++)
        {
            double magnitude = Math.Abs(impulseResponse[i]);
            if (magnitude > peak)
            {
                peak = magnitude;
            }
        }

        if (!(peak > 0.0))
        {
            return (PolarityEstimate.Unknown, 0.0);
        }

        double threshold = peak * 0.25;
        for (int i = 0; i < impulseResponse.Count; i++)
        {
            double value = impulseResponse[i];
            if (Math.Abs(value) >= threshold)
            {
                double confidence = Math.Clamp(Math.Abs(value) / peak, 0.0, 1.0);
                return (value > 0 ? PolarityEstimate.Positive : PolarityEstimate.Negative, confidence);
            }
        }

        return (PolarityEstimate.Unknown, 0.0);
    }

    /// <summary>Evaluates measurements that were read elsewhere, such as a project's stored ones.</summary>
    /// <param name="measurements">The numbers the checks read.</param>
    /// <param name="band">The driver's band; the midbass's when null.</param>
    /// <param name="thresholds">The limits; the acoustic ones when null.</param>
    public static QualityVerdict Evaluate(
        CaptureMeasurements measurements,
        DriverBand? band = null,
        GateThresholds? thresholds = null) =>
        Evaluate(measurements, band, thresholds, hasSignal: null);

    /// <param name="hasSignal">Whether the impulse the measurements came from holds any energy at all. False fails the
    /// signal-to-noise check with the reason that there is no signal, whatever the other measurements say: a capture of
    /// digital silence carries no measurement of the driver, so no decision may rest on it. Null leaves the check to the
    /// measured ratio alone.</param>
    private static QualityVerdict Evaluate(
        CaptureMeasurements measurements,
        DriverBand? band,
        GateThresholds? thresholds,
        bool? hasSignal)
    {
        ArgumentNullException.ThrowIfNull(measurements);

        DriverBand resolvedBand = band ?? DriverBand.Midbass;
        GateThresholds limits = thresholds ?? GateThresholds.Acoustic;
        var checks = new List<QualityCheck>(Codes.Count)
        {
            Loopback(measurements),
            Clipping(measurements),
            hasSignal == false
                ? NoSignal(resolvedBand, limits)
                : SignalToNoise(measurements.SnrDb, resolvedBand, limits),
            Coherence(measurements.CoherenceMedian, resolvedBand, limits),
            Drift(measurements.DriftMs),
            FiltersDeclared(measurements.FiltersDeclared)
        };

        return new QualityVerdict(Overall(checks), checks);
    }

    /// <summary>True when <paramref name="impulse"/> holds at least one finite sample that is not zero: a capture of
    /// digital silence, such as an all-zero REW export, holds none.</summary>
    public static bool HasSignal(IReadOnlyList<double> impulse)
    {
        ArgumentNullException.ThrowIfNull(impulse);

        for (int i = 0; i < impulse.Count; i++)
        {
            if (impulse[i] != 0.0 && double.IsFinite(impulse[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads the numbers the gate needs from <paramref name="capture"/> (Req. 10.4, 10.6, 10.8).</summary>
    public static CaptureMeasurements Measure(CaptureEvidence capture, GateContext context, DriverBand band)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(band);

        IReadOnlyList<double> impulse = capture.ImpulseResponse;
        double? loopbackPeak = capture.HasLoopbackReference ? capture.LoopbackPeakDbfs : null;

        double? snrDb = impulse.Count > 0 && capture.SampleRateHz > 0
            ? SignalToNoiseDb(impulse, capture.SampleRateHz, band)
            : null;
        double? coherenceMedian = CoherenceMedian(capture.Coherence, impulse.Count, capture.SampleRateHz, band);
        double? driftMs = context.PreviousRepetition is { Count: > 0 } previous && impulse.Count > 0 &&
                          capture.SampleRateHz > 0
            ? DriftMs(impulse, previous, capture.SampleRateHz, band)
            : null;

        return new CaptureMeasurements(
            HasLoopbackReference: capture.HasLoopbackReference,
            LoopbackPeakDbfs: loopbackPeak,
            MicPeakDbfs: capture.MicPeakDbfs,
            Clipping: capture.Clipping,
            SnrDb: snrDb,
            CoherenceMedian: coherenceMedian,
            DriftMs: driftMs,
            FiltersDeclared: context.FiltersDeclared);
    }

    /// <summary>
    /// The signal-to-noise ratio in <paramref name="band"/> (Req. 10.4): the energy of the direct window, from 1 ms
    /// before the band-limited arrival to 20 ms after it, against the noise window of the same length opening half a
    /// record past the peak.
    /// </summary>
    public static double? SignalToNoiseDb(IReadOnlyList<double> impulse, int sampleRateHz, DriverBand band)
    {
        ArgumentNullException.ThrowIfNull(impulse);
        ArgumentNullException.ThrowIfNull(band);

        int length = impulse.Count;
        if (length < 8 || sampleRateHz <= 0)
        {
            return null;
        }

        double[] limited = BandLimit(impulse, sampleRateHz, band);
        if (limited.Length == 0)
        {
            return null;
        }

        int peak = 0;
        double peakValue = 0.0;
        for (int i = 0; i < limited.Length; i++)
        {
            double magnitude = Math.Abs(limited[i]);
            if (magnitude > peakValue)
            {
                peakValue = magnitude;
                peak = i;
            }
        }

        if (peakValue <= 0.0)
        {
            return null;
        }

        int preSamples = Math.Max(1, (int)Math.Round(sampleRateHz * 0.001));
        int postSamples = Math.Max(1, (int)Math.Round(sampleRateHz * 0.020));
        int windowLength = preSamples + postSamples;
        int noiseStart = peak + limited.Length / 2;

        double direct = 0.0;
        double noise = 0.0;
        for (int offset = -preSamples; offset < postSamples; offset++)
        {
            double sample = limited[DspMath.WrapIndex(peak + offset, limited.Length)];
            direct += sample * sample;
        }

        for (int offset = 0; offset < windowLength; offset++)
        {
            double sample = limited[DspMath.WrapIndex(noiseStart + offset, limited.Length)];
            noise += sample * sample;
        }

        if (!(direct > 0.0))
        {
            return null;
        }

        if (!(noise > 0.0))
        {
            // A noiseless capture: the ratio is bounded by the record's own dynamic range rather than infinite.
            return 120.0;
        }

        return 10.0 * Math.Log10(direct / noise);
    }

    /// <summary>The median γ² over the bins of <paramref name="band"/>; null when the capture carries no coherence
    /// (Req. 10.7) or the band holds no finite bin.</summary>
    public static double? CoherenceMedian(double[]? coherence, int impulseLength, int sampleRateHz, DriverBand band)
    {
        ArgumentNullException.ThrowIfNull(band);

        if (coherence is not { Length: > 1 } gamma || sampleRateHz <= 0)
        {
            return null;
        }

        // The store keeps coherence either as the whole symmetric transform or as the half spectrum 0…Nyquist; the
        // length tells which, exactly as the display builder reads it.
        bool fullSpectrum = impulseLength > 2 && gamma.Length == impulseLength;
        int lastBin = fullSpectrum ? gamma.Length / 2 : gamma.Length - 1;
        double binWidthHz = fullSpectrum
            ? (double)sampleRateHz / gamma.Length
            : sampleRateHz / 2.0 / lastBin;
        if (!(binWidthHz > 0.0) || lastBin < 1)
        {
            return null;
        }

        int first = Math.Max(1, (int)Math.Floor(band.LowHz / binWidthHz));
        int last = Math.Min(lastBin, (int)Math.Ceiling(band.HighHz / binWidthHz));
        if (first > last)
        {
            return null;
        }

        var values = new List<double>(last - first + 1);
        for (int bin = first; bin <= last; bin++)
        {
            double value = gamma[bin];
            if (double.IsFinite(value))
            {
                values.Add(Math.Clamp(value, 0.0, 1.0));
            }
        }

        if (values.Count == 0)
        {
            return null;
        }

        values.Sort();
        int middle = values.Count / 2;
        return values.Count % 2 == 1 ? values[middle] : 0.5 * (values[middle - 1] + values[middle]);
    }

    /// <summary>The band-limited cross-correlation delay between <paramref name="impulse"/> and an earlier repetition,
    /// in ms; its magnitude is the drift (Req. 10.8).</summary>
    public static double? DriftMs(
        IReadOnlyList<double> impulse, IReadOnlyList<double> previous, int sampleRateHz, DriverBand band)
    {
        ArgumentNullException.ThrowIfNull(impulse);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(band);

        if (impulse.Count == 0 || previous.Count == 0 || sampleRateHz <= 0)
        {
            return null;
        }

        var current = new Complex[impulse.Count];
        for (int i = 0; i < impulse.Count; i++)
        {
            current[i] = new Complex(impulse[i], 0.0);
        }

        var earlier = new Complex[previous.Count];
        for (int i = 0; i < previous.Count; i++)
        {
            earlier[i] = new Complex(previous[i], 0.0);
        }

        CorrelationAlignmentResult alignment = VirtualCrossoverAnalysis.FindBandLimitedCorrelationDelay(
            current,
            earlier,
            sampleRateHz,
            band.CenterHz,
            passOctaves: Math.Max(1.0, band.Octaves),
            searchRangeMs: DriftSearchRangeMs,
            centerLagMs: 0.0,
            phaseTransform: true);

        double drift = alignment.BestByMagnitude.DelayMs;
        return double.IsFinite(drift) ? drift : null;
    }

    /// <summary>The impulse passed through a zero-phase mask covering <paramref name="band"/> with half an octave of
    /// fade on each side.</summary>
    private static double[] BandLimit(IReadOnlyList<double> impulse, int sampleRateHz, DriverBand band)
    {
        int length = impulse.Count;
        double nyquist = sampleRateHz / 2.0;
        double low = Math.Clamp(band.LowHz, 1.0, nyquist);
        double high = Math.Clamp(band.HighHz, low, nyquist);
        if (!(high > low))
        {
            return [.. impulse];
        }

        double[] window = BandpassWindow.Create(length, sampleRateHz, Math.Sqrt(low * high), Math.Log2(high / low),
            FadeOctaves);
        return BandpassWindow.Apply(impulse, window);
    }

    /// <summary>Fade on each side of the driver band's mask, in octaves, so the band never steps.</summary>
    public const double FadeOctaves = 0.5;

    private static QualityCheck Loopback(CaptureMeasurements measurements)
    {
        double? value = measurements.LoopbackPeakDbfs;
        if (!measurements.HasLoopbackReference)
        {
            return new QualityCheck(
                LoopbackCode,
                CheckStatus.Failed,
                "Captura sem referência de Loopback: o tempo de chegada não é absoluto. Conecte o loopback e refaça a medição.",
                null,
                LoopbackMinimumDbfs);
        }

        if (value is not { } peak || !double.IsFinite(peak))
        {
            return new QualityCheck(
                LoopbackCode,
                CheckStatus.NotEvaluated,
                "O nível do Loopback não foi informado nesta captura.",
                null,
                LoopbackMinimumDbfs);
        }

        CheckStatus status = Classify(LoopbackCode, peak);
        string message = status == CheckStatus.Failed
            ? $"Sinal de Loopback muito fraco ({Fr(peak)} dBFS, abaixo de {Fr(LoopbackMinimumDbfs)} dBFS): " +
              "verifique o cabo e o roteamento entre a saída e a entrada de referência."
            : $"Loopback com pico de {Fr(peak)} dBFS.";
        return new QualityCheck(LoopbackCode, status, message, peak, LoopbackMinimumDbfs);
    }

    private static QualityCheck Clipping(CaptureMeasurements measurements)
    {
        double? mic = measurements.MicPeakDbfs;
        double? loop = measurements.LoopbackPeakDbfs;
        double? peak = mic is { } m && loop is { } l ? Math.Max(m, l) : mic ?? loop;
        bool reported = measurements.Clipping == true;

        if (reported)
        {
            return new QualityCheck(
                ClippingCode,
                CheckStatus.Failed,
                peak is { } reportedPeak
                    ? $"O backend de áudio informou clipping (pico de {Fr(reportedPeak)} dBFS). Reduza o ganho da " +
                      "interface e repita a medição."
                    : "O backend de áudio informou clipping. Reduza o ganho da interface e repita a medição.",
                peak,
                ClippingCeilingDbfs);
        }

        if (peak is not { } value || !double.IsFinite(value))
        {
            return new QualityCheck(
                ClippingCode,
                CheckStatus.NotEvaluated,
                "Os níveis da captura não foram informados, então o clipping não pôde ser avaliado.",
                null,
                ClippingCeilingDbfs);
        }

        CheckStatus status = Classify(ClippingCode, value);
        string message = status == CheckStatus.Failed
            ? $"Clipping: pico de {Fr(value)} dBFS alcança o teto de {Fr(ClippingCeilingDbfs)} dBFS. " +
              "Reduza o ganho da interface e repita a medição."
            : $"Sem clipping: pico de {Fr(value)} dBFS.";
        return new QualityCheck(ClippingCode, status, message, value, ClippingCeilingDbfs);
    }

    // A capture of digital silence: the ratio is not low, it does not exist. Failing it keeps the verdict from resting on
    // a capture that measured nothing (Req. 10.4).
    private static QualityCheck NoSignal(DriverBand band, GateThresholds thresholds) =>
        new(
            SignalToNoiseCode,
            CheckStatus.Failed,
            $"A captura não tem sinal em {Fr(band.LowHz)} a {Fr(band.HighHz)} Hz: a resposta ao impulso é silêncio " +
            "digital. Verifique o roteamento, o nível do canal e a referência de loopback e refaça a medição.",
            null,
            thresholds.SignalToNoiseMinimumDb);

    private static QualityCheck SignalToNoise(double? snrDb, DriverBand band, GateThresholds thresholds)
    {
        string inBand = $"{Fr(band.LowHz)} a {Fr(band.HighHz)} Hz";
        if (snrDb is not { } value || !double.IsFinite(value))
        {
            return new QualityCheck(
                SignalToNoiseCode,
                CheckStatus.NotEvaluated,
                $"A relação sinal-ruído em {inBand} não pôde ser medida.",
                null,
                thresholds.SignalToNoiseMinimumDb);
        }

        CheckStatus status = Classify(SignalToNoiseCode, value, thresholds);
        string message = status switch
        {
            CheckStatus.Failed =>
                $"Relação sinal-ruído de {Fr(value)} dB em {inBand}, abaixo de " +
                $"{Fr(thresholds.SignalToNoiseMinimumDb)} dB: aproxime o microfone, aumente o nível do canal e refaça " +
                "a medição.",
            CheckStatus.Warning =>
                $"Relação sinal-ruído de {Fr(value)} dB em {inBand}, entre {Fr(thresholds.SignalToNoiseMinimumDb)} e " +
                $"{Fr(thresholds.SignalToNoiseWarningDb)} dB: a captura serve, com pouca folga.",
            _ => $"Relação sinal-ruído de {Fr(value)} dB em {inBand}."
        };
        return new QualityCheck(SignalToNoiseCode, status, message, value, thresholds.SignalToNoiseMinimumDb);
    }

    private static QualityCheck Coherence(double? median, DriverBand band, GateThresholds thresholds)
    {
        string inBand = $"{Fr(band.LowHz)} a {Fr(band.HighHz)} Hz";
        if (median is not { } value || !double.IsFinite(value))
        {
            return new QualityCheck(
                CoherenceCode,
                CheckStatus.NotEvaluated,
                "A coerência não foi medida nesta captura (a exportação do REW não a carrega): a verificação não se aplica.",
                null,
                thresholds.CoherenceMinimum);
        }

        CheckStatus status = Classify(CoherenceCode, value, thresholds);
        string message = status == CheckStatus.Failed
            ? $"Coerência mediana de {Fr(value, 2)} em {inBand}, abaixo de {Fr(thresholds.CoherenceMinimum, 2)}: " +
              "refaça a medição com menos ruído."
            : $"Coerência mediana de {Fr(value, 2)} em {inBand}.";
        return new QualityCheck(CoherenceCode, status, message, value, thresholds.CoherenceMinimum);
    }

    private static QualityCheck Drift(double? driftMs)
    {
        if (driftMs is not { } value || !double.IsFinite(value))
        {
            return new QualityCheck(
                DriftCode,
                CheckStatus.NotEvaluated,
                "Não há repetição anterior do mesmo canal, ponto e rodada para comparar a deriva.",
                null,
                DriftMaximumMs);
        }

        double magnitude = Math.Abs(value);
        CheckStatus status = Classify(DriftCode, magnitude);
        string message = status switch
        {
            CheckStatus.Failed =>
                $"Deriva de {Fr(magnitude, 3)} ms em relação à repetição anterior, acima de " +
                $"{Fr(DriftMaximumMs, 3)} ms: algo mudou entre as medições; refaça a captura.",
            CheckStatus.Warning =>
                $"Deriva de {Fr(magnitude, 3)} ms em relação à repetição anterior, entre {Fr(DriftWarningMs, 3)} e " +
                $"{Fr(DriftMaximumMs, 3)} ms: a repetição vale, com aviso.",
            _ => $"Deriva de {Fr(magnitude, 3)} ms em relação à repetição anterior."
        };
        return new QualityCheck(DriftCode, status, message, magnitude, DriftMaximumMs);
    }

    private static QualityCheck FiltersDeclared(bool? declared)
    {
        if (declared is not { } value)
        {
            return new QualityCheck(
                FiltersDeclaredCode,
                CheckStatus.NotEvaluated,
                "A rodada não informa se os filtros ativos no DSP foram declarados.",
                null,
                null);
        }

        return value
            ? new QualityCheck(
                FiltersDeclaredCode,
                CheckStatus.Passed,
                "Os filtros ativos no DSP foram declarados para esta rodada.",
                1.0,
                null)
            : new QualityCheck(
                FiltersDeclaredCode,
                CheckStatus.Failed,
                "Declare os filtros ativos no DSP durante esta captura.",
                0.0,
                null);
    }

    private static string Fr(double value, int decimals = 1) => PtBr.Number(value, decimals);
}
