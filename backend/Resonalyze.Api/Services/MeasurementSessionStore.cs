using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Synthetic;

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
    string[]? QualityWarnings = null,
    string? ChannelId = null,
    string? PointId = null,
    string? RoundId = null,
    CaptureSource Source = CaptureSource.Native,
    CaptureKind Kind = CaptureKind.Acoustic,
    bool IsMinimumPhase = false,
    DistortionRecord? Distortion = null,
    QualityVerdict? Quality = null,
    SumKind? Sum = null,
    bool CalibrationApplied = false,
    CaptureProcessing? Processing = null,
    string? Quantity = null,
    string? GroupId = null,
    IReadOnlyList<string>? MemberChannelIds = null);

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
    List<double?[]> Impulse,
    List<double?[]> Magnitude,
    List<double?[]> Coherence,
    List<double?[]> Phase,
    List<double?[]> PhaseWrapped,
    List<double?[]> MinimumPhase,
    List<double?[]> ExcessPhase,
    List<double?[]> GroupDelay,
    List<double?[]> MinimumGroupDelay,
    List<double?[]> ExcessGroupDelay,
    List<double?[]> Envelope,
    List<double?[]> Step,
    bool IsSyntheticDemo = false,
    double? MicPeakDbfs = null,
    double? LoopbackPeakDbfs = null,
    bool? ClippingDetected = null,
    string[]? QualityWarnings = null,
    // Arrival time removed from the phase slope, in ms (Req. 5.3).
    double PhaseDetrendMs = 0.0,
    // The display smoothing the curves were built with, as a SpectrumSmoothing code (Req. 5.9).
    int SmoothingCode = DisplayOptions.DefaultSmoothingCode,
    // The absolute peak of the impulse, in the capture's own units, and its time (Req. 5.12).
    double ImpulsePeakValue = 0.0,
    double ImpulseRefMs = 0.0);


public static class MeasurementSessionStore
{
    public const double SpeedOfSoundMetersPerSecond20C = 343.2;
    private static readonly ConcurrentDictionary<string, StoredMeasurementRecord> Store = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object SessionMutationLock = new();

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
        string[]? qualityWarnings = null,
        string? channelId = null,
        string? pointId = null,
        string? roundId = null,
        CaptureSource source = CaptureSource.Native,
        CaptureKind kind = CaptureKind.Acoustic,
        bool isMinimumPhase = false,
        DistortionRecord? distortion = null,
        QualityVerdict? quality = null,
        SumKind? sum = null,
        bool calibrationApplied = false,
        DateTime? createdAtUtc = null,
        CaptureProcessing? processing = null,
        string? quantity = null,
        string? groupId = null,
        IReadOnlyList<string>? memberChannelIds = null,
        bool storeInSession = true)
    {
        string recordId = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id;
        Complex[] complexIr = ToComplexImpulseResponse(impulseResponse);

        double[]? resolvedCoherence = coherence is { Length: > 0 }
            ? coherence
            : source == CaptureSource.Rew
                ? null
                : EstimateSingleSweepCoherenceFromIr(impulseResponse, peakIndex, sampleRate, lowFrequencyHz, highFrequencyHz);

        DateTime timestampUtc = createdAtUtc switch
        {
            null => DateTime.UtcNow,
            { Kind: DateTimeKind.Utc } utc => utc,
            { Kind: DateTimeKind.Local } local => local.ToUniversalTime(),
            DateTime unspecified => DateTime.SpecifyKind(unspecified, DateTimeKind.Utc)
        };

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
            CreatedAtUtc: timestampUtc,
            SuggestedRole: suggestedRole,
            SuggestedSide: suggestedSide,
            SuggestedZone: suggestedZone,
            IsSyntheticDemo: isSyntheticDemo,
            MicPeakDbfs: micPeakDbfs,
            LoopbackPeakDbfs: loopbackPeakDbfs,
            ClippingDetected: clippingDetected,
            QualityWarnings: qualityWarnings,
            ChannelId: channelId,
            PointId: pointId,
            RoundId: roundId,
            Source: source,
            Kind: kind,
            IsMinimumPhase: isMinimumPhase,
            Distortion: distortion,
            Quality: quality,
            Sum: sum,
            CalibrationApplied: calibrationApplied,
            Processing: processing,
            Quantity: quantity,
            GroupId: groupId,
            MemberChannelIds: memberChannelIds);

        if (storeInSession) AddOrUpdate(record);
        return record;
    }

    internal static Complex[] ToComplexImpulseResponse(double[] impulseResponse)
    {
        var complexIr = new Complex[impulseResponse.Length];
        for (int i = 0; i < impulseResponse.Length; i++)
        {
            complexIr[i] = new Complex(impulseResponse[i], 0.0);
        }

        return complexIr;
    }

    internal static void AddOrUpdate(StoredMeasurementRecord record)
    {
        lock (SessionMutationLock)
        {
            Store[record.Id] = record;
        }
    }

    /// <summary>
    /// Replaces the entire measurement session atomically with <paramref name="records"/> (for example when loading
    /// a saved project in Req. 4.2), preserving each record's exact identifiers, coherence nullability and metadata.
    /// </summary>
    public static void ReplaceAll(IEnumerable<StoredMeasurementRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        List<StoredMeasurementRecord> snapshot = records.ToList();

        lock (SessionMutationLock)
        {
            Store.Clear();
            foreach (StoredMeasurementRecord record in snapshot)
            {
                ArgumentNullException.ThrowIfNull(record);
                Store[record.Id] = record;
            }
        }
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

    /// <summary>
    /// The capture as the charts read it: every frequency curve on the Grade_Log with a null where nothing was measured,
    /// the phase with the arrival slope removed and the FDW window, and the impulse decimated (Req. 5.1–5.9, 5.12).
    /// <paramref name="smoothingInverseOctaves"/> is the display smoothing only and never reaches a decision (Req. 5.10).
    /// </summary>
    public static MeasurementDisplayDto BuildDisplayDto(
        StoredMeasurementRecord record,
        int smoothingInverseOctaves = DisplayOptions.DefaultSmoothingCode,
        double fdwCycles = DisplayOptions.DefaultFdwCycles,
        CalibrationFile? calibration = null)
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

        var displayOptions = new DisplayOptions(
            SmoothingCode: smoothingInverseOctaves,
            FdwCycles: (int)Math.Round(fdwCycles));
        DisplayCurves curves = Curves.Value.Build(measurement, record.Coherence, displayOptions);

        // Impulse Envelope (ETC) and Step Response, still read from the gated impulse of the record.
        var irOptions = new ImpulseResponseOptions
        {
            ShowEnvelope = true,
            ShowStep = true,
            TimeUnit = ImpulseTimeUnit.Milliseconds
        };
        ImpulseCurveSet irCurves = DataHelper.GetImpulseCurves(
            measurement, irOptions, new ImpulseRenderFrame(measurement.PeakIndex));

        List<double?[]> envelopePoints = irCurves.Envelope?.Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= -25 && p.X <= 180)
            .Select(p => new double?[] { Math.Round(p.X + peakMs, 3), Math.Round(p.Y, 2) })
            .ToList() ?? [];

        List<double?[]> stepPoints = irCurves.Step?.Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= -25 && p.X <= 180)
            .Select(p => new double?[] { Math.Round(p.X + peakMs, 3), Math.Round(p.Y, 2) })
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
            Impulse: CurveValue.ToPairs(curves.Impulse),
            // A loaded microphone calibration corrects the displayed magnitude and nothing else (Req. 10.11); with no
            // calibration the pairs are the builder's own, unchanged.
            Magnitude: CurveValue.ToPairs(
                new CalibrationApplication(calibration).ApplyToMagnitude(curves.Magnitude)),
            Coherence: CurveValue.ToPairs(curves.Coherence),
            Phase: CurveValue.ToPairs(curves.Phase),
            PhaseWrapped: CurveValue.ToPairs(curves.PhaseWrapped),
            MinimumPhase: CurveValue.ToPairs(curves.MinimumPhase),
            ExcessPhase: CurveValue.ToPairs(curves.ExcessPhase),
            GroupDelay: CurveValue.ToPairs(curves.GroupDelay),
            MinimumGroupDelay: CurveValue.ToPairs(curves.MinimumGroupDelay),
            ExcessGroupDelay: CurveValue.ToPairs(curves.ExcessGroupDelay),
            Envelope: envelopePoints,
            Step: stepPoints,
            IsSyntheticDemo: record.IsSyntheticDemo,
            MicPeakDbfs: record.MicPeakDbfs,
            LoopbackPeakDbfs: record.LoopbackPeakDbfs,
            ClippingDetected: record.ClippingDetected,
            QualityWarnings: record.QualityWarnings,
            PhaseDetrendMs: Math.Round(curves.PhaseDetrendMs, 4),
            SmoothingCode: curves.SmoothingCode,
            ImpulsePeakValue: curves.ImpulsePeakValue,
            ImpulseRefMs: Math.Round(curves.ImpulseRefMs, 4));
    }

    // The display curves read the same measurement at several gates; one builder serves every record.
    private static readonly Lazy<DisplayCurveBuilder> Curves = new(() => new DisplayCurveBuilder());

    /// <summary>
    /// Generates a physically realistic 10-channel automotive acoustic measurement suite (65,536-sample circular IRs at 48 kHz)
    /// with true fractional flight times, natural driver acoustic roll-offs, cabin early reflections, modal resonances, and coherence.
    /// </summary>
    /// <param name="sampleRate">Rate to synthesise at.</param>
    /// <param name="rightHandDrive">Whether the steering wheel is on the right.</param>
    /// <param name="variant">Which suite to build. <see cref="SyntheticSuiteVariant.Default"/> is the ten-channel
    /// demonstration, unchanged; <see cref="SyntheticSuiteVariant.StegTrunkCar"/> is the user's own nine-channel car with
    /// the rear-door fills and the trunk subwoofer (Req. 16.7).</param>
    public static List<MeasurementDisplayDto> GenerateAutomotiveSuite(
        int sampleRate = 48000,
        bool rightHandDrive = false,
        SyntheticSuiteVariant variant = SyntheticSuiteVariant.Default)
    {
        if (variant == SyntheticSuiteVariant.StegTrunkCar)
        {
            return GenerateStegTrunkCarSuite(sampleRate, rightHandDrive);
        }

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

            // The demonstration carries a known distortion on the drivers that would show one: the sub and the front
            // mid-basses, which is where a real car's harmonics are audible (Req. 8.6). A driver without known harmonics
            // gets none, so the view distinguishes "not analyzed" from "clean".
            DistortionRecord? distortion = spec.Role is "Subwoofer" or "Midbass"
                ? SyntheticCabin.KnownDistortionRecord(new SyntheticDriver(
                    spec.Name,
                    spec.DistanceMeters / SpeedOfSoundMetersPerSecond20C * 1000.0,
                    spec.AcousticHpfHz,
                    spec.AcousticLpfHz,
                    spec.GainDb,
                    spec.Role == "Subwoofer" ? -24.0 : -36.0,
                    spec.Role == "Subwoofer" ? -30.0 : -42.0,
                    spec.Role,
                    spec.Side,
                    spec.Zone))
                : null;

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
                isSyntheticDemo: true,
                source: CaptureSource.Synthetic,
                distortion: distortion);
            results.Add(BuildDisplayDto(record));
        }

        return results;
    }

    /// <summary>
    /// The user's own synthetic car (Req. 16.7): nine channels — tweeters, mids and midbasses left and right, a realistic
    /// trunk subwoofer and the two rear-door fills — measured at p1–p9 and at the passenger's pa1–pa3 when the listening
    /// position offers them. Each channel keeps one record per microphone point, so a round's captures can be summed
    /// physically. The geometry, band limits and harmonics come from <see cref="StegTrunkCarFactory"/>; this method only
    /// turns them into the same circular IRs the demonstration suite produces.
    /// </summary>
    /// <param name="sampleRate">Rate to synthesise at.</param>
    /// <param name="rightHandDrive">Whether the steering wheel is on the right.</param>
    public static List<MeasurementDisplayDto> GenerateStegTrunkCarSuite(int sampleRate, bool rightHandDrive)
    {
        // The wizard's rounds declare the configuration version their captures run under (Req. 4.5); the generated suite
        // is measured with nothing dialled yet, so every capture belongs to the demonstration's own round and v0.
        var results = new List<MeasurementDisplayDto>();
        foreach (SyntheticTrunkCarCapture capture in SyntheticTrunkCarCaptures(sampleRate, rightHandDrive))
        {
            results.Add(BuildDisplayDto(capture.Record));
        }

        return results;
    }

    /// <summary>The round id the demo's synthetic car is measured under.</summary>
    public const string SyntheticRoundId = "synthetic-demo";

    /// <summary>The configuration version the demo's synthetic car was measured under (Req. 4.5).</summary>
    public const string SyntheticConfigVersionId = "v0";

    /// <summary>One synthetic capture of the user's car, tied to its channel and point.</summary>
    /// <param name="Record">The session record the suite hands back.</param>
    public sealed record SyntheticTrunkRound(CarSetup Car, ConfigVersion Baseline, RoundDocument Round,
        IReadOnlyList<SyntheticTrunkCarCapture> Captures);

    public sealed record SyntheticTrunkCarCapture(StoredMeasurementRecord Record);

    /// <summary>
    /// The user's car as <see cref="StoredMeasurementRecord"/>s, one per channel and microphone point (Req. 16.7): the
    /// source the demo suite and the wizard's end-to-end tests both read. Each record carries its channel, its point, the
    /// demo's round and v0, the known distortion of the drivers that would show one, and a quality verdict a passing gate
    /// would give it — so a test that runs the wizard does not have to pretend the captures passed.
    /// </summary>
    /// <param name="sampleRate">Rate to synthesise at.</param>
    /// <param name="rightHandDrive">Whether the steering wheel is on the right.</param>
    /// <param name="seed">Seed of the microphone jitter; the default is the factory's own.</param>
    /// <param name="includePassenger">Whether the passenger's pa1–pa3 are measured.</param>
    public static IReadOnlyList<SyntheticTrunkCarCapture> SyntheticTrunkCarCaptures(
        int sampleRate,
        bool rightHandDrive,
        int seed = StegTrunkCarFactory.DefaultSeed,
        bool includePassenger = false)
    {
        var result = CreateTrunkRound(sampleRate, rightHandDrive, seed, includePassenger);
        foreach (var capture in result.Captures) AddOrUpdate(capture.Record);
        return result.Captures;
    }

    public static SyntheticTrunkRound CreateTrunkRound(int sampleRate, bool rightHandDrive,
        int seed = StegTrunkCarFactory.DefaultSeed, bool includePassenger = false)
    {
        TrunkCar car = StegTrunkCarFactory.Build(seed, rightHandDrive, includePassenger);
        var captures = new List<SyntheticTrunkCarCapture>(car.Channels.Count * car.AllPoints.Count);

        foreach (TrunkCarChannel channel in car.Channels)
        {
            foreach (string point in car.AllPoints)
            {
                SyntheticDriver driver = channel.DriverAt(point);
                (double[] ir, int peakIndex) = SyntheticCabin.TransferImpulse(driver, sampleRate);

                // A driver with known harmonics carries them; one without carries none, so the view distinguishes "not
                // analysed" from "clean" (Req. 8.6).
                DistortionRecord? distortion = channel.Hd2Db is not null
                    ? SyntheticCabin.KnownDistortionRecord(driver)
                    : null;

                StoredMeasurementRecord record = Save(
                    name: $"{channel.Name} · {point}",
                    sampleRate: sampleRate,
                    impulseResponse: ir,
                    peakIndex: peakIndex,
                    coherence: null,
                    hasLoopbackReference: true,
                    lowFrequencyHz: 20.0,
                    highFrequencyHz: 20000.0,
                    id: $"{channel.ChannelId}-{point}",
                    suggestedRole: channel.Role.ToString(),
                    suggestedSide: channel.Side.ToString(),
                    suggestedZone: channel.Zone,
                    isSyntheticDemo: true,
                    channelId: channel.ChannelId,
                    pointId: point,
                    roundId: SyntheticRoundId,
                    source: CaptureSource.Synthetic,
                    kind: CaptureKind.Acoustic,
                    distortion: distortion,
                    quality: PassingVerdict(), createdAtUtc: DateTime.UnixEpoch, storeInSession: false);

                captures.Add(new SyntheticTrunkCarCapture(record));
            }
        }

        var channels = car.Channels.Select((c, i) => new ChannelSetup(c.ChannelId, c.Name, i + 1, c.Role, c.Side, null)).ToArray();
        var setup = new CarSetup(includePassenger ? Tuning.ListeningPosition.Both : Tuning.ListeningPosition.Driver,
            rightHandDrive ? SteeringSide.Rhd : SteeringSide.Lhd, channels);
        var baseline = new ConfigVersion(SyntheticConfigVersionId, 0, ConfigKind.Raw, DateTimeOffset.UnixEpoch,
            "Medição sintética sem processamento elétrico.", null, channels.Select(c =>
                new ChannelConfig(c.ChannelId, 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)).ToArray());
        var round = new RoundDocument(SyntheticRoundId, baseline.Id, sampleRate, CaptureSource.Synthetic, baseline.CreatedUtc);
        return new SyntheticTrunkRound(setup, baseline, round, captures);
    }

    // The verdict an accepted capture carries: every gate's own code at the passing status, so the protocol and the
    // wizard read a capture the user really took rather than one with an empty verdict.
    private static QualityVerdict PassingVerdict()
    {
        var checks = new List<QualityCheck>(QualityGates.Codes.Count);
        foreach (string code in QualityGates.Codes)
        {
            checks.Add(new QualityCheck(code, CheckStatus.Passed, string.Empty, Value: null, Limit: null));
        }

        return new QualityVerdict(CheckStatus.Passed, Array.AsReadOnly(checks.ToArray()));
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
