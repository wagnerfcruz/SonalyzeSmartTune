using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Microsoft.AspNetCore.Mvc;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;

namespace Resonalyze.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class TimeAlignmentController : ControllerBase
    {
        private const double AutoBandFadeOctaves = 0.5;
        private const double CurveFloorDb = 80.0;

        public class TimeAlignmentRequest
        {
            public string? MainMeasurementId { get; set; }
            public string? CompareMeasurementId { get; set; }
            public List<double[]> MainImpulseResponse { get; set; } = new();
            public List<double[]> CompareImpulseResponse { get; set; } = new();
            public double MainAbsolutePeakMs { get; set; } = 0;
            public double CompareAbsolutePeakMs { get; set; } = 0;
            public int SampleRate { get; set; } = 48000;
            public string BandMode { get; set; } = "Auto"; // Full, Auto, Manual
            public double ManualCenterHz { get; set; } = 1000;
            public double ManualPassOctaves { get; set; } = 1;
            public double ManualFadeOctaves { get; set; } = 0.5;
            public double? CustomLowHz { get; set; }
            public double? CustomHighHz { get; set; }
        }

        [HttpPost("analyze")]
        public IActionResult AnalyzeTimeAlignment([FromBody] TimeAlignmentRequest request)
        {
            try
            {
                double[]? fallbackMainIr = request.MainImpulseResponse?.Count > 0
                    ? request.MainImpulseResponse.Select(p => p[1]).ToArray()
                    : null;
                double[]? fallbackMainTimes = request.MainImpulseResponse?.Count > 0
                    ? request.MainImpulseResponse.Select(p => p[0] + request.MainAbsolutePeakMs).ToArray()
                    : null;

                (double[] rawMainIr, _, double[]? mainCoherence, int mainSampleRate, bool mainIsCircular, double mainResidualOffsetMs) =
                    MeasurementSessionStore.ResolveForDsp(
                        request.MainMeasurementId,
                        fallbackMainIr,
                        fallbackMainTimes,
                        request.SampleRate);

                if (rawMainIr.Length == 0)
                {
                    return BadRequest("Main impulse response data is missing.");
                }

                bool hasCompare = !string.IsNullOrWhiteSpace(request.CompareMeasurementId) ||
                                  (request.CompareImpulseResponse != null && request.CompareImpulseResponse.Count > 0);

                double[]? rawCompareIr = null;
                double[]? compareCoherence = null;
                int compareSampleRate = mainSampleRate;
                double compareResidualOffsetMs = 0.0;

                if (hasCompare)
                {
                    double[]? fallbackCompIr = request.CompareImpulseResponse?.Count > 0
                        ? request.CompareImpulseResponse.Select(p => p[1]).ToArray()
                        : null;
                    double[]? fallbackCompTimes = request.CompareImpulseResponse?.Count > 0
                        ? request.CompareImpulseResponse.Select(p => p[0] + request.CompareAbsolutePeakMs).ToArray()
                        : null;

                    (rawCompareIr, _, compareCoherence, compareSampleRate, _, compareResidualOffsetMs) =
                        MeasurementSessionStore.ResolveForDsp(
                            request.CompareMeasurementId,
                            fallbackCompIr,
                            fallbackCompTimes,
                            mainSampleRate);
                }

                // 1. Crosstalk Head Hygiene (100% faithful to TimeAlignmentRead.cs)
                CrosstalkHeadGate? mainCrosstalk = TransferIrDiagnostics.DetectCrosstalkHead(rawMainIr, mainSampleRate);
                double[] cleanMainIr = mainCrosstalk is { } mainGate
                    ? TransferIrDiagnostics.CleanCrosstalkHead(rawMainIr, mainSampleRate, mainGate)
                    : rawMainIr;

                CrosstalkHeadGate? compareCrosstalk = rawCompareIr != null
                    ? TransferIrDiagnostics.DetectCrosstalkHead(rawCompareIr, compareSampleRate)
                    : null;
                double[]? cleanCompareIr = rawCompareIr != null && compareCrosstalk is { } compGate
                    ? TransferIrDiagnostics.CleanCrosstalkHead(rawCompareIr, compareSampleRate, compGate)
                    : rawCompareIr;

                bool isFullBand = string.Equals(request.BandMode, "Full", StringComparison.OrdinalIgnoreCase);
                bool isManualBand = string.Equals(request.BandMode, "Manual", StringComparison.OrdinalIgnoreCase);

                double[] mainForRead = isFullBand ? rawMainIr : cleanMainIr;
                double[]? compareForRead = isFullBand ? rawCompareIr : cleanCompareIr;

                // 2. Band Selection (100% faithful to TimeAlignmentBand.cs)
                DominantBand? mainDominantBand = null;
                DominantBand? compareDominantBand = null;
                DominantBand? activeBand = null;
                bool sharedOverlapFound = true;
                string? compareWarning = null;

                TimeAlignmentAnalysisOptions options;

                if (isManualBand)
                {
                    double centerHz = request.ManualCenterHz;
                    double passOct = request.ManualPassOctaves;
                    double fadeOct = request.ManualFadeOctaves;

                    if (request.CustomLowHz is > 0 && request.CustomHighHz is > 0 && request.CustomHighHz > request.CustomLowHz)
                    {
                        double low = request.CustomLowHz.Value;
                        double high = request.CustomHighHz.Value;
                        centerHz = Math.Sqrt(low * high);
                        passOct = Math.Log2(high / low);
                        activeBand = new DominantBand(low, high, centerHz);
                    }
                    else
                    {
                        double halfFactor = Math.Pow(2.0, passOct * 0.5);
                        activeBand = new DominantBand(centerHz / halfFactor, centerHz * halfFactor, centerHz);
                    }

                    options = new TimeAlignmentAnalysisOptions
                    {
                        UseBandpassWindow = true,
                        BandpassCenterHz = centerHz,
                        BandpassPassOctaves = Math.Max(0.1, passOct),
                        BandpassFadeOctaves = Math.Max(0.05, fadeOct),
                        WrapPeakPositions = mainIsCircular
                    };
                }
                else if (!isFullBand) // Auto Band
                {
                    mainDominantBand = TransferIrDiagnostics.DetectDominantBand(cleanMainIr, mainSampleRate);
                    activeBand = mainDominantBand;

                    if (cleanCompareIr != null)
                    {
                        if (compareSampleRate != mainSampleRate)
                        {
                            compareWarning = $"Compare sample rate ({compareSampleRate} Hz) differs from Main ({mainSampleRate} Hz).";
                        }
                        else
                        {
                            compareDominantBand = TransferIrDiagnostics.DetectDominantBand(cleanCompareIr, compareSampleRate);
                            double overlapLow = Math.Max(mainDominantBand.Value.LowHz, compareDominantBand.Value.LowHz);
                            double overlapHigh = Math.Min(mainDominantBand.Value.HighHz, compareDominantBand.Value.HighHz);

                            // Exact rule from TimeAlignmentBand.SharedBand:
                            if (overlapHigh >= overlapLow * VirtualCrossoverAnalysis.MinimumArrivalBandRatio)
                            {
                                activeBand = new DominantBand(
                                    overlapLow,
                                    overlapHigh,
                                    Math.Sqrt(overlapLow * overlapHigh));
                                sharedOverlapFound = true;
                            }
                            else
                            {
                                // Fallback to Main's dominant band, NOT FullBand!
                                activeBand = mainDominantBand;
                                sharedOverlapFound = false;
                                compareWarning =
                                    $"Os alto-falantes não possuem banda acústica compartilhada suficiente " +
                                    $"(Main: {mainDominantBand.Value.LowHz:0}–{mainDominantBand.Value.HighHz:0} Hz vs " +
                                    $"Compare: {compareDominantBand.Value.LowHz:0}–{compareDominantBand.Value.HighHz:0} Hz). " +
                                    $"Para alinhar vias distantes (ex: Sub e Tweeter), utilize o Estúdio Multi-Vias com caminhada pelas junções.";
                            }
                        }
                    }

                    double lowHz = activeBand.Value.LowHz;
                    double highHz = activeBand.Value.HighHz;
                    options = new TimeAlignmentAnalysisOptions
                    {
                        UseBandpassWindow = true,
                        BandpassCenterHz = Math.Sqrt(lowHz * highHz),
                        BandpassPassOctaves = Math.Log2(highHz / lowHz),
                        BandpassFadeOctaves = AutoBandFadeOctaves,
                        WrapPeakPositions = mainIsCircular
                    };
                }
                else
                {
                    options = new TimeAlignmentAnalysisOptions
                    {
                        UseBandpassWindow = false,
                        WrapPeakPositions = mainIsCircular
                    };
                }

                // 3. Run TimeAlignmentAnalysis & ProbeArrivalHonesty on Main
                TimeAlignmentAnalysisResult mainResult = TimeAlignmentAnalysis.Analyze(
                    mainForRead, mainSampleRate, options, mainCoherence);

                if (!mainResult.IsValid)
                {
                    return Ok(new { success = false, message = "Time alignment could not find a valid peak." });
                }

                TimeAlignmentArrivalProbe? mainProbe = TimeAlignmentAnalysis.ProbeArrivalHonesty(
                    mainForRead, mainSampleRate, options, mainResult, mainCoherence);

                // 4. Run TimeAlignmentAnalysis & ProbeArrivalHonesty on Compare
                TimeAlignmentAnalysisResult? compareResult = null;
                TimeAlignmentArrivalProbe? compareProbe = null;
                bool recommendInvertPolarity = false;
                double phatCorrelation = 0.0;

                if (compareForRead != null && compareSampleRate == mainSampleRate)
                {
                    // Even when sharedOverlapFound is false, if user wants to see Compare in its own band or active band:
                    TimeAlignmentAnalysisOptions compOptions = options;
                    if (!sharedOverlapFound && compareDominantBand.HasValue)
                    {
                        compOptions = new TimeAlignmentAnalysisOptions
                        {
                            UseBandpassWindow = true,
                            BandpassCenterHz = Math.Sqrt(compareDominantBand.Value.LowHz * compareDominantBand.Value.HighHz),
                            BandpassPassOctaves = Math.Log2(compareDominantBand.Value.HighHz / compareDominantBand.Value.LowHz),
                            BandpassFadeOctaves = AutoBandFadeOctaves,
                            WrapPeakPositions = mainIsCircular
                        };
                    }

                    TimeAlignmentAnalysisResult cRes = TimeAlignmentAnalysis.Analyze(
                        compareForRead, compareSampleRate, compOptions, compareCoherence);
                    if (cRes.IsValid)
                    {
                        compareResult = cRes;
                        compareProbe = TimeAlignmentAnalysis.ProbeArrivalHonesty(
                            compareForRead, compareSampleRate, compOptions, cRes, compareCoherence);

                        try
                        {
                            Complex[] complexMain = mainForRead.Select(x => new Complex(x, 0)).ToArray();
                            Complex[] complexCompare = compareForRead.Select(x => new Complex(x, 0)).ToArray();
                            double centerHz = compOptions.UseBandpassWindow ? compOptions.BandpassCenterHz : 1000.0;
                            double passOct = compOptions.UseBandpassWindow ? compOptions.BandpassPassOctaves : 2.0;

                            CorrelationAlignmentResult phatResult = VirtualCrossoverAnalysis.FindBandLimitedCorrelationDelay(
                                complexMain,
                                complexCompare,
                                mainSampleRate,
                                centerFrequencyHz: centerHz,
                                passOctaves: passOct,
                                searchRangeMs: 20.0,
                                centerLagMs: cRes.FirstArrivalDelayMilliseconds - mainResult.FirstArrivalDelayMilliseconds,
                                phaseTransform: true);
                            recommendInvertPolarity = phatResult.BestByMagnitude.InvertPolarity;
                            phatCorrelation = phatResult.BestByMagnitude.Coefficient;
                        }
                        catch
                        {
                            // Ignore correlation fallback error
                        }
                    }
                }

                // 5. Build Bandpass Window Preview Curve (20 Hz - 20 kHz, 240 log points, identical to TimeAlignmentPreviews.Bandpass)
                var bandpassCurve = new List<double[]>();
                if (options.UseBandpassWindow)
                {
                    double maxFreq = Math.Min(20000.0, mainSampleRate * 0.5);
                    (double f1, double f2, double f3, double f4) = BandpassWindow.BandAround(
                        options.BandpassCenterHz,
                        options.BandpassPassOctaves,
                        options.BandpassFadeOctaves);
                    const int pointCount = 240;
                    double minLog = Math.Log10(20.0);
                    double maxLog = Math.Log10(maxFreq);
                    for (int i = 0; i < pointCount; i++)
                    {
                        double t = i / (double)(pointCount - 1);
                        double freq = Math.Pow(10.0, minLog + (maxLog - minLog) * t);
                        double weight = BandpassWindow.Weight(freq, f1, f2, f3, f4);
                        double db = weight > 0 ? DataHelper.AmplitudeToDecibels(weight) : -80.0;
                        bandpassCurve.Add([Math.Round(freq, 1), Math.Round(Math.Max(-80.0, db), 2)]);
                    }
                }

                // 6. Build Envelope Around Peak with Min/Max Bucket Pooling & Markers (identical to TimeAlignmentPreviews.Envelope)
                double referenceAmplitude = Math.Max(1e-12, mainResult.StrongestEnvelopePeak);
                int radius = Math.Min(
                    mainResult.EnvelopeSamples.Length / 2,
                    Math.Max(1, (int)Math.Round(mainSampleRate * 0.025)));
                int step = Math.Max(1, radius * 2 / 600);

                List<double[]> mainEnvelopePooled = BuildPooledEnvelope(
                    mainResult,
                    referenceAmplitude,
                    mainSampleRate,
                    radius,
                    step,
                    xOffsetMilliseconds: mainResult.FirstArrivalDelayMilliseconds + mainResidualOffsetMs);

                List<double[]> compareEnvelopePooled = compareResult.HasValue
                    ? BuildPooledEnvelope(
                        compareResult.Value,
                        referenceAmplitude,
                        compareSampleRate,
                        radius,
                        step,
                        xOffsetMilliseconds: compareResult.Value.FirstArrivalDelayMilliseconds + compareResidualOffsetMs)
                    : [];

                // Exact sub-sample refined delays in ms, samples, and meters at 20°C (343.2 m/s)
                double mainFirstMs = mainResult.FirstArrivalDelayMilliseconds + mainResidualOffsetMs;
                double mainPeakMs = mainResult.StrongestDelayMilliseconds + mainResidualOffsetMs;
                double mainOnsetMs = mainResult.EnergyOnsetDelayMilliseconds + mainResidualOffsetMs;

                object BuildChannelDto(
                    TimeAlignmentAnalysisResult res,
                    TimeAlignmentArrivalProbe? probe,
                    CrosstalkHeadGate? crosstalk,
                    List<double[]> env,
                    double offsetMs,
                    TimeAlignmentAnalysisResult? refRes = null,
                    double refOffsetMs = 0.0)
                {
                    double firstMs = res.FirstArrivalDelayMilliseconds + offsetMs;
                    double peakMs = res.StrongestDelayMilliseconds + offsetMs;
                    double onsetMs = res.EnergyOnsetDelayMilliseconds + offsetMs;

                    double firstSamples = firstMs * mainSampleRate / 1000.0;
                    double peakSamples = peakMs * mainSampleRate / 1000.0;
                    double onsetSamples = onsetMs * mainSampleRate / 1000.0;

                    double firstMeters = firstMs / 1000.0 * MeasurementSessionStore.SpeedOfSoundMetersPerSecond20C;
                    double peakMeters = peakMs / 1000.0 * MeasurementSessionStore.SpeedOfSoundMetersPerSecond20C;
                    double onsetMeters = onsetMs / 1000.0 * MeasurementSessionStore.SpeedOfSoundMetersPerSecond20C;

                    bool snrOk = res.SignalToNoiseDecibels >= 12.0;
                    bool isLatched = probe?.Certificate == AutoAlignmentEngine.ArrivalCertificate.Latched;
                    bool isVerified = probe?.Certificate == AutoAlignmentEngine.ArrivalCertificate.Verified;
                    bool crosstalkDisqualified = isFullBand && crosstalk != null;
                    bool isRecommendable = snrOk && !isLatched && !crosstalkDisqualified;

                    string signalGrade = !snrOk
                        ? "Unmeasurable"
                        : res.SignalToNoiseDecibels >= 25.0
                            ? "High"
                            : res.SignalToNoiseDecibels >= 15.0
                                ? "Medium"
                                : "Low";

                    double? refFirstMs = refRes.HasValue ? refRes.Value.FirstArrivalDelayMilliseconds + refOffsetMs : null;
                    double? refPeakMs = refRes.HasValue ? refRes.Value.StrongestDelayMilliseconds + refOffsetMs : null;
                    double? refOnsetMs = refRes.HasValue ? refRes.Value.EnergyOnsetDelayMilliseconds + refOffsetMs : null;

                    // Notice: delta is (Main - Compare) or (Compare - Main):
                    // We provide both:
                    // - deltaVsMainMs = Compare - Main (exact upstream DelayTableText convention)
                    // - delayToAddMs = Main - Compare (if positive, Compare arrived earlier and needs delay)
                    return new
                    {
                        firstArrivalMs = Math.Round(firstMs, 3),
                        strongestPeakMs = Math.Round(peakMs, 3),
                        energyOnsetMs = Math.Round(onsetMs, 3),
                        firstArrivalSamples = Math.Round(firstSamples, 1),
                        strongestPeakSamples = Math.Round(peakSamples, 1),
                        energyOnsetSamples = Math.Round(onsetSamples, 1),
                        firstArrivalMeters = Math.Round(firstMeters, 3),
                        strongestPeakMeters = Math.Round(peakMeters, 3),
                        energyOnsetMeters = Math.Round(onsetMeters, 3),
                        firstArrivalCm = Math.Round(firstMeters * 100.0, 1),
                        strongestPeakCm = Math.Round(peakMeters * 100.0, 1),
                        energyOnsetCm = Math.Round(onsetMs / 1000.0 * MeasurementSessionStore.SpeedOfSoundMetersPerSecond20C * 100.0, 1),
                        snrDb = Math.Round(res.SignalToNoiseDecibels, 1),
                        signalGrade,
                        prominenceDb = Math.Round(res.FirstArrivalProminenceDecibels, 1),
                        strongestPeakIsSeparate = res.StrongestPeakIsSeparateArrival,
                        strongestPeakSeparationMs = Math.Round(res.StrongestPeakSeparationMilliseconds, 2),
                        confidence = Math.Round(res.FirstArrivalConfidence * 100.0, 1),
                        refinedByPhat = res.FirstArrivalRefinedByPhat,
                        probeCertificate = probe?.Certificate.ToString() ?? (isFullBand ? "Bypassed" : "Unverified"),
                        probeLowHz = probe.HasValue ? Math.Round(probe.Value.ProbeLowHz, 0) : (double?)null,
                        probeHighHz = probe.HasValue ? Math.Round(probe.Value.ProbeHighHz, 0) : (double?)null,
                        probeUpperHalfArrivalMs = probe.HasValue
                            ? Math.Round(probe.Value.ProbeResult.FirstArrivalDelayMilliseconds + offsetMs, 3)
                            : (double?)null,
                        isModalLatch = isLatched,
                        isVerified,
                        hasCrosstalk = crosstalk != null,
                        crosstalkTimeMs = crosstalk is { } cg1 ? Math.Round(cg1.BurstTimeMs, 2) : (double?)null,
                        crosstalkPeakDb = crosstalk is { } cg2 ? Math.Round(cg2.BurstPeakDbReMax, 1) : (double?)null,
                        isRecommendable,
                        recommendedMethod = isRecommendable ? "First Arrival" : "None (Verify Band/Measurement)",
                        envelope = env,
                        invertPolarity = refRes.HasValue && recommendInvertPolarity,
                        phatCorrelation = refRes.HasValue ? Math.Round(phatCorrelation, 3) : (double?)null,
                        // Backward-compatible delta fields (Main - Compare)
                        deltaArrivalMs = refFirstMs.HasValue ? Math.Round(refFirstMs.Value - firstMs, 3) : 0.0,
                        deltaEnergyOnsetMs = refOnsetMs.HasValue ? Math.Round(refOnsetMs.Value - onsetMs, 3) : 0.0,
                        deltaPeakMs = refPeakMs.HasValue ? Math.Round(refPeakMs.Value - peakMs, 3) : 0.0,
                        // Upstream DelayTableText delta fields (Compare - Main)
                        compareMinusMainArrivalMs = refFirstMs.HasValue ? Math.Round(firstMs - refFirstMs.Value, 3) : 0.0,
                        compareMinusMainOnsetMs = refOnsetMs.HasValue ? Math.Round(onsetMs - refOnsetMs.Value, 3) : 0.0,
                        compareMinusMainPeakMs = refPeakMs.HasValue ? Math.Round(peakMs - refPeakMs.Value, 3) : 0.0,
                        deltaArrivalCm = refFirstMs.HasValue
                            ? Math.Round((refFirstMs.Value - firstMs) / 1000.0 * MeasurementSessionStore.SpeedOfSoundMetersPerSecond20C * 100.0, 1)
                            : 0.0
                    };
                }

                // Callout markers for the Envelope plot
                var markers = new List<object>
                {
                    new
                    {
                        label = "M First",
                        timeMs = Math.Round(mainFirstMs, 3),
                        db = Math.Round(GetPeakMarkerDecibels(mainResult, referenceAmplitude, mainResult.EnvelopePeakIndex), 1),
                        kind = "FirstArrival",
                        channel = "Main"
                    },
                    new
                    {
                        label = "M Onset",
                        timeMs = Math.Round(mainOnsetMs, 3),
                        db = Math.Round(GetPeakMarkerDecibels(mainResult, referenceAmplitude, GetEnergyOnsetIndex(mainResult)), 1),
                        kind = "EnergyOnset",
                        channel = "Main"
                    }
                };

                if (Math.Abs(mainPeakMs - mainFirstMs) > 0.005)
                {
                    markers.Add(new
                    {
                        label = "M Peak",
                        timeMs = Math.Round(mainPeakMs, 3),
                        db = Math.Round(GetPeakMarkerDecibels(mainResult, referenceAmplitude, mainResult.StrongestEnvelopePeakIndex), 1),
                        kind = "StrongestPeak",
                        channel = "Main"
                    });
                }

                if (compareResult.HasValue)
                {
                    var cVal = compareResult.Value;
                    double cFirstMs = cVal.FirstArrivalDelayMilliseconds + compareResidualOffsetMs;
                    double cPeakMs = cVal.StrongestDelayMilliseconds + compareResidualOffsetMs;
                    double cOnsetMs = cVal.EnergyOnsetDelayMilliseconds + compareResidualOffsetMs;

                    markers.Add(new
                    {
                        label = "C First",
                        timeMs = Math.Round(cFirstMs, 3),
                        db = Math.Round(GetPeakMarkerDecibels(cVal, referenceAmplitude, cVal.EnvelopePeakIndex), 1),
                        kind = "FirstArrival",
                        channel = "Compare"
                    });
                    markers.Add(new
                    {
                        label = "C Onset",
                        timeMs = Math.Round(cOnsetMs, 3),
                        db = Math.Round(GetPeakMarkerDecibels(cVal, referenceAmplitude, GetEnergyOnsetIndex(cVal)), 1),
                        kind = "EnergyOnset",
                        channel = "Compare"
                    });
                    if (Math.Abs(cPeakMs - cFirstMs) > 0.005)
                    {
                        markers.Add(new
                        {
                            label = "C Peak",
                            timeMs = Math.Round(cPeakMs, 3),
                            db = Math.Round(GetPeakMarkerDecibels(cVal, referenceAmplitude, cVal.StrongestEnvelopePeakIndex), 1),
                            kind = "StrongestPeak",
                            channel = "Compare"
                        });
                    }
                }

                return Ok(new
                {
                    success = true,
                    sampleRate = mainSampleRate,
                    speedOfSoundMetersPerSec = MeasurementSessionStore.SpeedOfSoundMetersPerSecond20C,
                    bandMode = request.BandMode,
                    band = activeBand.HasValue
                        ? new
                        {
                            lowHz = Math.Round(activeBand.Value.LowHz, 1),
                            highHz = Math.Round(activeBand.Value.HighHz, 1),
                            centerHz = Math.Round(Math.Sqrt(activeBand.Value.LowHz * activeBand.Value.HighHz), 1),
                            shared = sharedOverlapFound,
                            mainDominantLowHz = mainDominantBand.HasValue ? Math.Round(mainDominantBand.Value.LowHz, 1) : (double?)null,
                            mainDominantHighHz = mainDominantBand.HasValue ? Math.Round(mainDominantBand.Value.HighHz, 1) : (double?)null,
                            compareDominantLowHz = compareDominantBand.HasValue ? Math.Round(compareDominantBand.Value.LowHz, 1) : (double?)null,
                            compareDominantHighHz = compareDominantBand.HasValue ? Math.Round(compareDominantBand.Value.HighHz, 1) : (double?)null
                        }
                        : null,
                    compareWarning,
                    bandpassWindowCurve = bandpassCurve,
                    markers,
                    main = BuildChannelDto(mainResult, mainProbe, mainCrosstalk, mainEnvelopePooled, mainResidualOffsetMs),
                    compare = compareResult.HasValue
                        ? BuildChannelDto(
                            compareResult.Value,
                            compareProbe,
                            compareCrosstalk,
                            compareEnvelopePooled,
                            compareResidualOffsetMs,
                            mainResult,
                            mainResidualOffsetMs)
                        : null
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }

        private static List<double[]> BuildPooledEnvelope(
            TimeAlignmentAnalysisResult result,
            double referenceAmplitude,
            int sampleRate,
            int radius,
            int step,
            double xOffsetMilliseconds)
        {
            double[] envelope = result.EnvelopeSamples;
            var rawPoints = new List<(double X, double Y)>();
            double localMaxDb = -10000.0;

            void AddOffsetPoint(int offset)
            {
                int index = DspMath.WrapIndex(result.EnvelopePeakIndex + offset, envelope.Length);
                double milliseconds = offset * 1000.0 / sampleRate + xOffsetMilliseconds;
                double relativeAmplitude = Math.Max(1e-12, envelope[index]) / referenceAmplitude;
                double decibels = DataHelper.AmplitudeToDecibels(relativeAmplitude);
                if (double.IsFinite(decibels))
                {
                    rawPoints.Add((milliseconds, decibels));
                    localMaxDb = Math.Max(localMaxDb, decibels);
                }
            }

            // Min/max pooling per bucket so narrow reflections are never missed
            for (int bucketStart = -radius; bucketStart <= radius; bucketStart += step)
            {
                int bucketEnd = Math.Min(radius, bucketStart + step - 1);
                int minOffset = bucketStart;
                int maxOffset = bucketStart;
                double minValue = double.PositiveInfinity;
                double maxValue = double.NegativeInfinity;

                for (int offset = bucketStart; offset <= bucketEnd; offset++)
                {
                    double value = envelope[DspMath.WrapIndex(result.EnvelopePeakIndex + offset, envelope.Length)];
                    if (value < minValue)
                    {
                        minValue = value;
                        minOffset = offset;
                    }
                    if (value > maxValue)
                    {
                        maxValue = value;
                        maxOffset = offset;
                    }
                }

                AddOffsetPoint(Math.Min(minOffset, maxOffset));
                if (minOffset != maxOffset)
                {
                    AddOffsetPoint(Math.Max(minOffset, maxOffset));
                }
            }

            double floorDb = localMaxDb - CurveFloorDb;
            return rawPoints
                .Select(pt => new double[] { Math.Round(pt.X, 3), Math.Round(Math.Max(floorDb, pt.Y), 2) })
                .ToList();
        }

        private static int GetEnergyOnsetIndex(TimeAlignmentAnalysisResult result)
        {
            int length = result.EnvelopeSamples.Length;
            if (length == 0) return 0;
            long rounded = (long)Math.Round(result.EnergyOnsetSample);
            return (int)(((rounded % length) + length) % length);
        }

        private static double GetPeakMarkerDecibels(
            TimeAlignmentAnalysisResult result,
            double referenceAmplitude,
            int peakIndex)
        {
            if ((uint)peakIndex >= (uint)result.EnvelopeSamples.Length || referenceAmplitude <= 0)
            {
                return 0.0;
            }

            double peakDecibels = DataHelper.AmplitudeToDecibels(result.StrongestEnvelopePeak / referenceAmplitude);
            double relativeAmplitude = Math.Max(1e-12, result.EnvelopeSamples[peakIndex]) / referenceAmplitude;
            return Math.Max(peakDecibels - CurveFloorDb, DataHelper.AmplitudeToDecibels(relativeAmplitude));
        }
    }
}
