using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Dsp;

namespace Resonalyze.Api.Services;

public sealed record StoredMeasurementRecord(
    string Id,
    string Name,
    int SampleRate,
    int PeakIndex,
    double[] ImpulseResponse,
    Complex[] ComplexImpulseResponse,
    double[]? Coherence,
    bool HasLoopbackReference,
    double LowFrequencyHz,
    double HighFrequencyHz,
    DateTime CreatedAtUtc,
    string? SuggestedRole = null,
    string? SuggestedSide = null,
    string? SuggestedZone = null,
    bool IsSyntheticDemo = false,
    double? MicPeakDbfs = null,
    double? LoopbackPeakDbfs = null,
    bool? ClippingDetected = null,
    string[]? QualityWarnings = null);

public sealed record MeasurementDisplayDto(
    string Id,
    string Name,
    int SampleRate,
    double PeakMs,
    double AcousticArrivalMs,
    double AcousticDistanceMeters,
    bool HasLoopbackReference,
    string PolarityEstimate,
    double DominantBandLowHz,
    double DominantBandHighHz,
    double DominantBandCenterHz,
    bool HasCrosstalkArtifact,
    double? CrosstalkTimeMs,
    double? CrosstalkPeakDb,
    string? SuggestedRole,
    string? SuggestedSide,
    string? SuggestedZone,
    List<double[]> Impulse,
    List<double[]> Magnitude,
    List<double[]> Coherence,
    List<double[]> Phase,
    List<double[]> PhaseWrapped,
    List<double[]> MinimumPhase,
    List<double[]> ExcessPhase,
    List<double[]> GroupDelay,
    List<double[]> MinimumGroupDelay,
    List<double[]> ExcessGroupDelay,
    List<double[]> Envelope,
    List<double[]> Step,
    bool IsSyntheticDemo = false,
    double? MicPeakDbfs = null,
    double? LoopbackPeakDbfs = null,
    bool? ClippingDetected = null,
    string[]? QualityWarnings = null);

public static class MeasurementSessionStore
{
    public const double SpeedOfSoundMetersPerSecond20C = 343.2;
    private static readonly ConcurrentDictionary<string, StoredMeasurementRecord> Store = new(StringComparer.OrdinalIgnoreCase);

    public static StoredMeasurementRecord Save(
        string name,
        int sampleRate,
        double[] impulseResponse,
        int peakIndex,
        double[]? coherence = null,
        bool hasLoopbackReference = true,
        double lowFrequencyHz = 20.0,
        double highFrequencyHz = 20000.0,
        string? id = null,
        string? suggestedRole = null,
        string? suggestedSide = null,
        string? suggestedZone = null,
        bool isSyntheticDemo = false,
        double? micPeakDbfs = null,
        double? loopbackPeakDbfs = null,
        bool? clippingDetected = null,
        string[]? qualityWarnings = null)
    {
        string recordId = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id;
        var complexIr = new Complex[impulseResponse.Length];
        for (int i = 0; i < impulseResponse.Length; i++)
        {
            complexIr[i] = new Complex(impulseResponse[i], 0.0);
        }

        double[]? resolvedCoherence = coherence is { Length: > 0 }
            ? coherence
            : EstimateSingleSweepCoherenceFromIr(impulseResponse, peakIndex, sampleRate, lowFrequencyHz, highFrequencyHz);

        var record = new StoredMeasurementRecord(
            Id: recordId,
            Name: name,
            SampleRate: sampleRate,
            PeakIndex: peakIndex,
            ImpulseResponse: impulseResponse,
            ComplexImpulseResponse: complexIr,
            Coherence: resolvedCoherence,
            HasLoopbackReference: hasLoopbackReference,
            LowFrequencyHz: lowFrequencyHz,
            HighFrequencyHz: highFrequencyHz,
            CreatedAtUtc: DateTime.UtcNow,
            SuggestedRole: suggestedRole,
            SuggestedSide: suggestedSide,
            SuggestedZone: suggestedZone,
            IsSyntheticDemo: isSyntheticDemo,
            MicPeakDbfs: micPeakDbfs,
            LoopbackPeakDbfs: loopbackPeakDbfs,
            ClippingDetected: clippingDetected,
            QualityWarnings: qualityWarnings);

        Store[recordId] = record;
        return record;
    }

    /// <summary>
    /// When a measurement is taken with a single sweep (K = 1), raw cross-spectral MSC is identically 1.0,
    /// so <see cref="TransferFunction.ComputeAveragedRelativeIr"/> returns null. This method estimates
    /// single-sweep frequency-dependent coherence γ²(f) = SNR(f) / (1 + SNR(f)) by comparing the windowed
    /// direct+early impulse power spectrum against the late-tail/pre-arrival noise power spectrum.
    /// </summary>
    public static double[] EstimateSingleSweepCoherenceFromIr(
        double[] ir,
        int peakIndex,
        int sampleRate,
        double lowFrequencyHz,
        double highFrequencyHz)
    {
        int n = ir.Length;
        if (n < 256 || sampleRate <= 0)
        {
            return Array.Empty<double>();
        }

        var sigBuf = new Complex[n];
        var noiseBuf = new Complex[n];

        int preSamples = Math.Max(8, (int)Math.Round(sampleRate * 0.005));
        int postSamples = Math.Max(64, (int)Math.Round(sampleRate * 0.120));
        int winLen = Math.Min(n / 2, preSamples + postSamples);
        int sigStart = ((peakIndex - preSamples) % n + n) % n;

        // Tail noise window placed well after reverberant decay (around N/2 away from peak)
        int noiseStart = (peakIndex + n / 2) % n;

        for (int i = 0; i < winLen; i++)
        {
            double tukey = 1.0;
            int edge = Math.Max(4, winLen / 10);
            if (i < edge)
            {
                tukey = 0.5 * (1.0 - Math.Cos(Math.PI * i / edge));
            }
            else if (i >= winLen - edge)
            {
                tukey = 0.5 * (1.0 - Math.Cos(Math.PI * (winLen - 1 - i) / edge));
            }

            int sIdx = (sigStart + i) % n;
            int nIdx = (noiseStart + i) % n;
            sigBuf[sIdx] = new Complex(ir[sIdx] * tukey, 0.0);
            noiseBuf[i] = new Complex(ir[nIdx] * tukey, 0.0);
        }

        Fourier.Forward(sigBuf, FourierOptions.Matlab);
        Fourier.Forward(noiseBuf, FourierOptions.Matlab);

        var coh = new double[n];
        int half = n / 2;
        const int smoothRadius = 3;

        for (int k = 1; k <= half; k++)
        {
            double hz = (double)k * sampleRate / n;
            if (hz < lowFrequencyHz * 0.7 || hz > Math.Min(highFrequencyHz * 1.15, sampleRate * 0.49))
            {
                coh[k] = 0.02;
                if (k < half) coh[n - k] = 0.02;
                continue;
            }

            double sigPow = 0.0;
            double noisePow = 0.0;
            int k0 = Math.Max(1, k - smoothRadius);
            int k1 = Math.Min(half, k + smoothRadius);
            for (int j = k0; j <= k1; j++)
            {
                double sm = sigBuf[j].Magnitude;
                double nm = noiseBuf[j].Magnitude;
                sigPow += sm * sm;
                noisePow += nm * nm;
            }

            // Include a small baseline floor so stopbands with near-zero signal drop cleanly
            double baselineFloor = 1e-9;
            double denom = sigPow + noisePow * 2.0 + baselineFloor;
            double gammaSq = denom > 0.0 ? sigPow / denom : 0.0;
            gammaSq = Math.Clamp(gammaSq, 0.02, 0.998);
            coh[k] = gammaSq;
            if (k < half)
            {
                coh[n - k] = gammaSq;
            }
        }

        coh[0] = coh[1];
        return coh;
    }

    public static StoredMeasurementRecord? TryGet(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return Store.TryGetValue(id, out StoredMeasurementRecord? record) ? record : null;
    }

    public static IReadOnlyList<StoredMeasurementRecord> GetAll() =>
        Store.Values.OrderBy(r => r.CreatedAtUtc).ToList();

    /// <summary>
    /// Resolves a measurement from the full-resolution session store by ID, or reconstructs a full-length 65,536-sample
    /// Transfer IR from a fallback array so DSP algorithms never run on a truncated 200ms buffer.
    /// </summary>
    public static (double[] ImpulseResponse, Complex[] ComplexImpulseResponse, double[]? Coherence, int SampleRate, bool IsFullCircularIr, double BaseOffsetMs)
        ResolveForDsp(
            string? measurementId,
            double[]? fallbackIr,
            double[]? fallbackTimeMs,
            int fallbackSampleRate)
    {
        if (TryGet(measurementId) is { } stored)
        {
            return (
                stored.ImpulseResponse,
                stored.ComplexImpulseResponse,
                stored.Coherence,
                stored.SampleRate,
                true,
                0.0);
        }

        int sr = fallbackSampleRate > 0 ? fallbackSampleRate : 48000;
        if (fallbackIr == null || fallbackIr.Length == 0)
        {
            var empty = new double[65536];
            var emptyComplex = new Complex[65536];
            return (empty, emptyComplex, null, sr, true, 0.0);
        }

        // If the fallback array is already a full power-of-two circular IR (>= 32768 samples) and has no shifted time axis:
        if (fallbackIr.Length >= 32768 && (fallbackTimeMs == null || fallbackTimeMs.Length == 0))
        {
            var complex = new Complex[fallbackIr.Length];
            for (int i = 0; i < fallbackIr.Length; i++)
            {
                complex[i] = new Complex(fallbackIr[i], 0.0);
            }
            return (fallbackIr, complex, null, sr, true, 0.0);
        }

        // Reconstruct a 65,536-sample Transfer IR placing the truncated wave at its true arrival index.
        int targetLength = 65536;
        while (targetLength < fallbackIr.Length * 2)
        {
            targetLength *= 2;
        }

        double startMs = fallbackTimeMs is { Length: > 0 } ? fallbackTimeMs[0] : 0.0;
        // If startMs is negative (e.g., relative to peak at 0ms), place peak at 20ms into the buffer;
        // if startMs is positive (absolute loopback time), place sample 0 of fallbackIr at startMs!
        int writeOffsetSamples = startMs >= 0.0
            ? (int)Math.Round(startMs * sr / 1000.0)
            : (int)Math.Round(20.0 * sr / 1000.0);

        double maxAbs = 0.0;
        for (int i = 0; i < fallbackIr.Length; i++)
        {
            double abs = Math.Abs(fallbackIr[i]);
            if (abs > maxAbs) maxAbs = abs;
        }
        // Undo *100 UI scaling if present
        double scale = maxAbs > 2.0 ? 0.01 : 1.0;

        var reconstructed = new double[targetLength];
        var reconstructedComplex = new Complex[targetLength];
        for (int i = 0; i < fallbackIr.Length; i++)
        {
            int dst = ((writeOffsetSamples + i) % targetLength + targetLength) % targetLength;
            double val = fallbackIr[i] * scale;
            reconstructed[dst] = val;
            reconstructedComplex[dst] = new Complex(val, 0.0);
        }

        double residualOffsetMs = startMs < 0.0 ? startMs - 20.0 : 0.0;
        return (reconstructed, reconstructedComplex, null, sr, true, residualOffsetMs);
    }

    public static MeasurementDisplayDto BuildDisplayDto(
        StoredMeasurementRecord record,
        int smoothingInverseOctaves = 6,
        double fdwCycles = 15.0)
    {
        int sampleRate = record.SampleRate;
        double[] irData = record.ImpulseResponse;
        int pIndex = record.PeakIndex;

        var measurement = new MeasurementAdapter(
            irData,
            pIndex,
            sampleRate,
            record.LowFrequencyHz,
            record.HighFrequencyHz);

        double peakMs = DspMath.ToSignedLag(pIndex, irData.Length) * 1000.0 / sampleRate;

        // Detect dominant band and crosstalk head using original DIMOSUS/Resonalyze diagnostics
        DominantBand dominantBand = TransferIrDiagnostics.DetectDominantBand(irData, sampleRate);
        double dominantCenterHz = Math.Sqrt(dominantBand.LowHz * dominantBand.HighHz);
        CrosstalkHeadGate? crosstalk = TransferIrDiagnostics.DetectCrosstalkHead(irData, sampleRate);
        PolarityEstimate polarity = VirtualCrossoverAnalysis.EstimatePolarity(record.ComplexImpulseResponse);

        // Run a quick single-record FirstArrival read in its dominant band for accurate acoustic arrival display
        double[] cleanIr = crosstalk is { } convicted
            ? TransferIrDiagnostics.CleanCrosstalkHead(irData, sampleRate, convicted)
            : irData;
        var selfOptions = new TimeAlignmentAnalysisOptions
        {
            UseBandpassWindow = true,
            BandpassCenterHz = dominantCenterHz,
            BandpassPassOctaves = Math.Max(0.25, Math.Log2(dominantBand.HighHz / dominantBand.LowHz)),
            BandpassFadeOctaves = 0.5,
            WrapPeakPositions = true
        };
        TimeAlignmentAnalysisResult selfRead = TimeAlignmentAnalysis.Analyze(
            cleanIr,
            sampleRate,
            selfOptions,
            record.Coherence);

        double acousticArrivalMs = selfRead.FirstArrivalDelayMilliseconds;
        double acousticDistanceMeters = acousticArrivalMs / 1000.0 * SpeedOfSoundMetersPerSecond20C;

        // Extract [-20ms, +180ms] around peak for smooth ECharts waveform display,
        // but preserve the TRUE absolute loopback time on the X axis so time alignment is never lost!
        int prePeakSamples = (int)(sampleRate * 0.02);
        int postPeakSamples = (int)(sampleRate * 0.18);
        int startIdx = Math.Max(0, pIndex - prePeakSamples);
        int endIdx = Math.Min(irData.Length, pIndex + postPeakSamples);

        var irPoints = new List<double[]>(endIdx - startIdx);
        for (int i = startIdx; i < endIdx; i++)
        {
            if (double.IsFinite(irData[i]))
            {
                double signedSamples = DspMath.ToSignedLag(i, irData.Length);
                double timeMs = Math.Round((signedSamples * 1000.0) / sampleRate, 4);
                irPoints.Add([timeMs, Math.Round(irData[i] * 100.0, 5)]);
            }
        }

        // Frequency Response (SPL)
        var freqOptions = new FrequencyResponseOptions { SmoothingInverseOctaves = smoothingInverseOctaves };
        AnalysisCurve primarySpectrum = DataHelper.GetPrimarySpectrum(measurement, freqOptions, null);
        List<double[]> magPoints = primarySpectrum.Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= 15 && p.X <= 22000)
            .Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 2) })
            .ToList();

        // Coherence curve mapped onto the magnitude frequency points
        var coherencePoints = new List<double[]>(magPoints.Count);
        if (record.Coherence is { Length: > 0 } coh)
        {
            int fftLength = irData.Length;
            foreach (double[] pt in magPoints)
            {
                double hz = pt[0];
                int bin = (int)Math.Round(hz * fftLength / sampleRate);
                bin = Math.Clamp(bin, 0, coh.Length - 1);
                double gammaSq = double.IsFinite(coh[bin]) ? Math.Clamp(coh[bin], 0.0, 1.0) : 0.0;
                coherencePoints.Add([hz, Math.Round(gammaSq, 4)]);
            }
        }

        // Phase Points using Frequency-Dependent Window (FDW) — the gold standard in DIMOSUS/Resonalyze for car audio!
        var phaseSettingsUnwrapped = new PhaseAnalysisSettings(
            WindowMode: PhaseWindowMode.FrequencyDependent,
            FdwCycles: (int)Math.Round(fdwCycles),
            DetrendMode: PhaseDetrendMode.Auto,
            ManualDetrendMilliseconds: 0.0,
            GateOffsetMs: 0.0,
            LeftMs: 5.0,
            PlateauMs: 10.0,
            RightMs: 200.0,
            Unwrap: true,
            SmoothingInverseOctaves: smoothingInverseOctaves);

        AnalysisCurve phaseCurve = DataHelper.GetPhase(measurement, phaseSettingsUnwrapped, null);
        List<double[]> phasePoints = phaseCurve.Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= 15 && p.X <= 22000)
            .Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 2) })
            .ToList();

        var phaseSettingsWrapped = phaseSettingsUnwrapped with { Unwrap = false };
        AnalysisCurve phaseWrappedCurve = DataHelper.GetPhase(measurement, phaseSettingsWrapped, null);
        List<double[]> phaseWrappedPoints = phaseWrappedCurve.Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= 15 && p.X <= 22000)
            .Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 2) })
            .ToList();

        AnalysisCurve minPhaseCurve = DataHelper.GetMinimumPhase(measurement, phaseSettingsUnwrapped);
        List<double[]> minPhasePoints = minPhaseCurve.Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= 15 && p.X <= 22000)
            .Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 2) })
            .ToList();

        AnalysisCurve excessPhaseCurve = DataHelper.GetExcessPhase(measurement, phaseSettingsUnwrapped, null);
        List<double[]> excessPhasePoints = excessPhaseCurve.Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= 15 && p.X <= 22000)
            .Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 2) })
            .ToList();

        // Group Delay
        GroupDelayCurveSet gdCurves = DataHelper.GetGroupDelayCurves(
            measurement, 0, 5, 0, 200, smoothingInverseOctaves, -30, true);
        List<double[]> gdPoints = gdCurves.Measured.Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= 15 && p.X <= 22000)
            .Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 3) })
            .ToList();
        List<double[]> minGdPoints = gdCurves.Minimum?.Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= 15 && p.X <= 22000)
            .Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 3) })
            .ToList() ?? [];
        List<double[]> excessGdPoints = gdCurves.Excess?.Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= 15 && p.X <= 22000)
            .Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 3) })
            .ToList() ?? [];

        // Impulse Envelope (ETC) and Step Response
        var irOptions = new ImpulseResponseOptions
        {
            ShowEnvelope = true,
            ShowStep = true,
            TimeUnit = ImpulseTimeUnit.Milliseconds
        };
        ImpulseCurveSet irCurves = DataHelper.GetImpulseCurves(
            measurement, irOptions, new ImpulseRenderFrame(measurement.PeakIndex));

        List<double[]> envelopePoints = irCurves.Envelope?.Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= -25 && p.X <= 180)
            .Select(p => new double[] { Math.Round(p.X + peakMs, 3), Math.Round(p.Y, 2) })
            .ToList() ?? [];

        List<double[]> stepPoints = irCurves.Step?.Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= -25 && p.X <= 180)
            .Select(p => new double[] { Math.Round(p.X + peakMs, 3), Math.Round(p.Y, 2) })
            .ToList() ?? [];

        return new MeasurementDisplayDto(
            Id: record.Id,
            Name: record.Name,
            SampleRate: sampleRate,
            PeakMs: Math.Round(peakMs, 3),
            AcousticArrivalMs: Math.Round(acousticArrivalMs, 3),
            AcousticDistanceMeters: Math.Round(acousticDistanceMeters, 3),
            HasLoopbackReference: record.HasLoopbackReference,
            PolarityEstimate: polarity.ToString(),
            DominantBandLowHz: Math.Round(dominantBand.LowHz, 1),
            DominantBandHighHz: Math.Round(dominantBand.HighHz, 1),
            DominantBandCenterHz: Math.Round(dominantCenterHz, 1),
            HasCrosstalkArtifact: crosstalk != null,
            CrosstalkTimeMs: crosstalk is { } c1 ? Math.Round(c1.BurstTimeMs, 3) : null,
            CrosstalkPeakDb: crosstalk is { } c2 ? Math.Round(c2.BurstPeakDbReMax, 1) : null,
            SuggestedRole: record.SuggestedRole,
            SuggestedSide: record.SuggestedSide,
            SuggestedZone: record.SuggestedZone,
            Impulse: irPoints,
            Magnitude: magPoints,
            Coherence: coherencePoints,
            Phase: phasePoints,
            PhaseWrapped: phaseWrappedPoints,
            MinimumPhase: minPhasePoints,
            ExcessPhase: excessPhasePoints,
            GroupDelay: gdPoints,
            MinimumGroupDelay: minGdPoints,
            ExcessGroupDelay: excessGdPoints,
            Envelope: envelopePoints,
            Step: stepPoints,
            IsSyntheticDemo: record.IsSyntheticDemo,
            MicPeakDbfs: record.MicPeakDbfs,
            LoopbackPeakDbfs: record.LoopbackPeakDbfs,
            ClippingDetected: record.ClippingDetected,
            QualityWarnings: record.QualityWarnings);
    }

    /// <summary>
    /// Generates a physically realistic 10-channel automotive acoustic measurement suite (65,536-sample circular IRs at 48 kHz)
    /// with true fractional flight times, natural driver acoustic roll-offs, cabin early reflections, modal resonances, and coherence.
    /// </summary>
    public static List<MeasurementDisplayDto> GenerateAutomotiveSuite(int sampleRate = 48000, bool rightHandDrive = false)
    {
        // Distances in meters from microphone at driver's headrest (LHD default; swapped for RHD)
        double nearDoorMeters = 1.12;
        double farDoorMeters = 1.54;
        double nearPillarMidMeters = 0.89;
        double farPillarMidMeters = 1.34;
        double nearPillarTwMeters = 0.84;
        double farPillarTwMeters = 1.30;
        double nearRearMeters = 1.18;
        double farRearMeters = 1.48;

        double leftDoorM = rightHandDrive ? farDoorMeters : nearDoorMeters;
        double rightDoorM = rightHandDrive ? nearDoorMeters : farDoorMeters;
        double leftMidM = rightHandDrive ? farPillarMidMeters : nearPillarMidMeters;
        double rightMidM = rightHandDrive ? nearPillarMidMeters : farPillarMidMeters;
        double leftTwM = rightHandDrive ? farPillarTwMeters : nearPillarTwMeters;
        double rightTwM = rightHandDrive ? nearPillarTwMeters : farPillarTwMeters;
        double leftRearM = rightHandDrive ? farRearMeters : nearRearMeters;
        double rightRearM = rightHandDrive ? nearRearMeters : farRearMeters;

        var specs = new[]
        {
            new DriverSimSpec(
                Id: "car-sub-mono",
                Name: "Subwoofer 12\" (Porta-Malas)",
                DistanceMeters: 2.45,
                AcousticHpfHz: 24.0,
                AcousticLpfHz: 115.0,
                GainDb: 3.5,
                InvertPolarity: false,
                ReflectionDelayMs: 4.8,
                ReflectionGain: 0.38,
                ModalFreqHz: 52.0,
                ModalQ: 5.5,
                ModalGainDb: 5.0,
                Role: "Subwoofer",
                Side: "Mono",
                Zone: "Sub",
                Seed: 101),
            new DriverSimSpec(
                Id: "car-midbass-fl",
                Name: "Midbass 6.5\" FL (Porta Esq)",
                DistanceMeters: leftDoorM,
                AcousticHpfHz: 52.0,
                AcousticLpfHz: 650.0,
                GainDb: 0.5,
                InvertPolarity: false,
                ReflectionDelayMs: 1.65,
                ReflectionGain: 0.28,
                ModalFreqHz: 125.0,
                ModalQ: 4.2,
                ModalGainDb: 3.2,
                Role: "Midbass",
                Side: "Left",
                Zone: "Front",
                Seed: 202),
            new DriverSimSpec(
                Id: "car-midbass-fr",
                Name: "Midbass 6.5\" FR (Porta Dir)",
                DistanceMeters: rightDoorM,
                AcousticHpfHz: 52.0,
                AcousticLpfHz: 650.0,
                GainDb: -1.0,
                InvertPolarity: false,
                ReflectionDelayMs: 1.95,
                ReflectionGain: 0.30,
                ModalFreqHz: 118.0,
                ModalQ: 4.0,
                ModalGainDb: 3.0,
                Role: "Midbass",
                Side: "Right",
                Zone: "Front",
                Seed: 203),
            new DriverSimSpec(
                Id: "car-midrange-fl",
                Name: "Midrange 3\" FL (Coluna Esq)",
                DistanceMeters: leftMidM,
                AcousticHpfHz: 220.0,
                AcousticLpfHz: 5200.0,
                GainDb: 1.2,
                InvertPolarity: false,
                ReflectionDelayMs: 0.65,
                ReflectionGain: 0.22,
                ModalFreqHz: 850.0,
                ModalQ: 3.5,
                ModalGainDb: 2.2,
                Role: "Midrange",
                Side: "Left",
                Zone: "Front",
                Seed: 304),
            new DriverSimSpec(
                Id: "car-midrange-fr",
                Name: "Midrange 3\" FR (Coluna Dir)",
                DistanceMeters: rightMidM,
                AcousticHpfHz: 220.0,
                AcousticLpfHz: 5200.0,
                GainDb: -0.4,
                InvertPolarity: false,
                ReflectionDelayMs: 0.78,
                ReflectionGain: 0.20,
                ModalFreqHz: 820.0,
                ModalQ: 3.5,
                ModalGainDb: 2.0,
                Role: "Midrange",
                Side: "Right",
                Zone: "Front",
                Seed: 305),
            new DriverSimSpec(
                Id: "car-tweeter-fl",
                Name: "Tweeter 1\" FL (Coluna Esq)",
                DistanceMeters: leftTwM,
                AcousticHpfHz: 1800.0,
                AcousticLpfHz: 19500.0,
                GainDb: 1.8,
                InvertPolarity: false,
                ReflectionDelayMs: 0.42,
                ReflectionGain: 0.18,
                ModalFreqHz: 4200.0,
                ModalQ: 4.0,
                ModalGainDb: 1.8,
                Role: "Tweeter",
                Side: "Left",
                Zone: "Front",
                Seed: 406),
            new DriverSimSpec(
                Id: "car-tweeter-fr",
                Name: "Tweeter 1\" FR (Coluna Dir)",
                DistanceMeters: rightTwM,
                AcousticHpfHz: 1800.0,
                AcousticLpfHz: 19500.0,
                GainDb: 0.2,
                InvertPolarity: false,
                ReflectionDelayMs: 0.50,
                ReflectionGain: 0.16,
                ModalFreqHz: 4100.0,
                ModalQ: 4.0,
                ModalGainDb: 1.6,
                Role: "Tweeter",
                Side: "Right",
                Zone: "Front",
                Seed: 407),
            new DriverSimSpec(
                Id: "car-center-dash",
                Name: "Center 3.5\" (Painel Central)",
                DistanceMeters: 1.06,
                AcousticHpfHz: 240.0,
                AcousticLpfHz: 9500.0,
                GainDb: -1.5,
                InvertPolarity: false,
                ReflectionDelayMs: 0.48,
                ReflectionGain: 0.24,
                ModalFreqHz: 920.0,
                ModalQ: 3.2,
                ModalGainDb: 2.0,
                Role: "Center",
                Side: "Mono",
                Zone: "Center",
                Seed: 508),
            new DriverSimSpec(
                Id: "car-rear-l",
                Name: "Rear Fill L (Porta Tras Esq)",
                DistanceMeters: leftRearM,
                AcousticHpfHz: 130.0,
                AcousticLpfHz: 4200.0,
                GainDb: -3.5,
                InvertPolarity: false,
                ReflectionDelayMs: 1.40,
                ReflectionGain: 0.26,
                ModalFreqHz: 320.0,
                ModalQ: 3.5,
                ModalGainDb: 2.5,
                Role: "Rear",
                Side: "Left",
                Zone: "Rear",
                Seed: 609),
            new DriverSimSpec(
                Id: "car-rear-r",
                Name: "Rear Fill R (Porta Tras Dir)",
                DistanceMeters: rightRearM,
                AcousticHpfHz: 130.0,
                AcousticLpfHz: 4200.0,
                GainDb: -4.2,
                InvertPolarity: false,
                ReflectionDelayMs: 1.55,
                ReflectionGain: 0.26,
                ModalFreqHz: 310.0,
                ModalQ: 3.5,
                ModalGainDb: 2.4,
                Role: "Rear",
                Side: "Right",
                Zone: "Rear",
                Seed: 610)
        };

        var results = new List<MeasurementDisplayDto>(specs.Length);
        foreach (DriverSimSpec spec in specs)
        {
            (double[] ir, double[] coherence, int peakIdx) = SynthesizeDriverTransferIr(spec, sampleRate);
            StoredMeasurementRecord record = Save(
                name: spec.Name,
                sampleRate: sampleRate,
                impulseResponse: ir,
                peakIndex: peakIdx,
                coherence: coherence,
                hasLoopbackReference: true,
                lowFrequencyHz: 20.0,
                highFrequencyHz: 20000.0,
                id: spec.Id,
                suggestedRole: spec.Role,
                suggestedSide: spec.Side,
                suggestedZone: spec.Zone,
                isSyntheticDemo: true);
            results.Add(BuildDisplayDto(record));
        }

        return results;
    }

    private sealed record DriverSimSpec(
        string Id,
        string Name,
        double DistanceMeters,
        double AcousticHpfHz,
        double AcousticLpfHz,
        double GainDb,
        bool InvertPolarity,
        double ReflectionDelayMs,
        double ReflectionGain,
        double ModalFreqHz,
        double ModalQ,
        double ModalGainDb,
        string Role,
        string Side,
        string Zone,
        int Seed);

    private static (double[] ImpulseResponse, double[] Coherence, int PeakIndex) SynthesizeDriverTransferIr(
        DriverSimSpec spec,
        int sampleRate)
    {
        int scale = Math.Max(1, DspMath.NextPowerOfTwo((int)Math.Ceiling(sampleRate / 48000.0)));
        int N = 65536 * scale;
        int half = N / 2;
        var spectrum = new Complex[N];
        var coherence = new double[N];

        double delaySec = spec.DistanceMeters / SpeedOfSoundMetersPerSecond20C;
        double reflDelaySec = delaySec + (spec.ReflectionDelayMs / 1000.0);
        double linearGain = Math.Pow(10.0, spec.GainDb / 20.0) * (spec.InvertPolarity ? -1.0 : 1.0);

        var hpfEdge = new CrossoverEdge(CrossoverFilterFamily.Butterworth, spec.AcousticHpfHz, 12);
        var lpfEdge = new CrossoverEdge(CrossoverFilterFamily.Butterworth, spec.AcousticLpfHz, 12);
        var acousticCrossover = new CrossoverSpec(CrossoverKind.BandPass, lpfEdge, hpfEdge);

        var modalBand = new PeqBand(spec.ModalFreqHz, spec.ModalQ, spec.ModalGainDb, PeqBandType.Peaking);
        BiquadCoefficients modalCoeffs = PeqBiquad.Compute(modalBand, sampleRate);

        for (int k = 1; k <= half; k++)
        {
            double hz = (double)k * sampleRate / N;
            if (hz < 10.0 || hz > sampleRate * 0.48)
            {
                coherence[k] = 0.05;
                continue;
            }

            // Acoustic bandpass response (causal minimum-phase IIR model)
            Complex H = CrossoverFilter.Response(acousticCrossover, hz, sampleRate);
            H *= BiquadResponse.Evaluate(modalCoeffs, hz, sampleRate);

            // Direct propagation phase + early cabin reflection
            double omega = 2.0 * Math.PI * hz;
            Complex directArrival = Complex.FromPolarCoordinates(1.0, -omega * delaySec);
            Complex earlyReflection = Complex.FromPolarCoordinates(spec.ReflectionGain, -omega * reflDelaySec);

            // Low-pass the reflection slightly so high frequencies are more directional
            double reflHfRoll = 1.0 / Math.Sqrt(1.0 + Math.Pow(hz / (spec.AcousticLpfHz * 0.7), 2.0));
            Complex totalH = H * linearGain * (directArrival + earlyReflection * reflHfRoll);

            spectrum[k] = totalH;
            if (k < half)
            {
                spectrum[N - k] = Complex.Conjugate(totalH);
            }

            // Realistic coherence gamma^2: high inside driver passband, drops in stopbands
            double magSq = H.Magnitude * H.Magnitude;
            double snrRatio = magSq / (magSq + 0.0025);
            coherence[k] = Math.Clamp(0.992 * snrRatio, 0.05, 0.998);
            if (k < half)
            {
                coherence[N - k] = coherence[k];
            }
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);

        var rng = new Random(spec.Seed);
        var ir = new double[N];
        double maxAbs = 0.0;
        int peakIndex = 0;

        for (int i = 0; i < N; i++)
        {
            // Very low measurement noise floor (-82 dB)
            double noise = (rng.NextDouble() * 2.0 - 1.0) * 0.00004;
            double val = spectrum[i].Real + noise;
            ir[i] = val;
            double abs = Math.Abs(val);
            if (abs > maxAbs)
            {
                maxAbs = abs;
                peakIndex = i;
            }
        }

        // Normalize peak to ~0.5 so all DSP routines operate in a clean numerical range while preserving relative gains
        double normScale = 0.35 * Math.Pow(10.0, spec.GainDb / 20.0) / Math.Max(maxAbs, 1e-9);
        for (int i = 0; i < N; i++)
        {
            ir[i] *= normScale;
        }

        return (ir, coherence, peakIndex);
    }
}
