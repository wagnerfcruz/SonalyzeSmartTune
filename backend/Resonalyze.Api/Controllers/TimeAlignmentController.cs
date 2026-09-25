using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Resonalyze.Dsp;

namespace Resonalyze.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class TimeAlignmentController : ControllerBase
    {
        public class TimeAlignmentRequest
        {
            public List<double[]> MainImpulseResponse { get; set; } = new();
            public List<double[]> CompareImpulseResponse { get; set; } = new();
            public double MainAbsolutePeakMs { get; set; } = 0;
            public double CompareAbsolutePeakMs { get; set; } = 0;
            public int SampleRate { get; set; } = 48000;
            public string BandMode { get; set; } = "Auto"; // Full, Auto, Manual
            public double ManualCenterHz { get; set; } = 1000;
            public double ManualPassOctaves { get; set; } = 1;
            public double ManualFadeOctaves { get; set; } = 0.5;
        }

        [HttpPost("analyze")]
        public IActionResult AnalyzeTimeAlignment([FromBody] TimeAlignmentRequest request)
        {
            try
            {
                if (request.MainImpulseResponse == null || !request.MainImpulseResponse.Any())
                {
                    return BadRequest("Main impulse response data is missing.");
                }

                double[] mainIr = request.MainImpulseResponse.Select(p => p[1]).ToArray();
                double[]? compareIr = request.CompareImpulseResponse?.Any() == true 
                    ? request.CompareImpulseResponse.Select(p => p[1]).ToArray() 
                    : null;

                DominantBand? detectedBand = null;
                bool isSharedBand = false;

                var options = new TimeAlignmentAnalysisOptions();

                if (request.BandMode == "Manual")
                {
                    options = new TimeAlignmentAnalysisOptions { UseBandpassWindow = true, BandpassCenterHz = request.ManualCenterHz, BandpassPassOctaves = request.ManualPassOctaves, BandpassFadeOctaves = request.ManualFadeOctaves };
                }
                else if (request.BandMode == "Auto")
                {
                    var mainBand = TransferIrDiagnostics.DetectDominantBand(mainIr, request.SampleRate);
                    detectedBand = mainBand;

                    if (compareIr != null)
                    {
                        var compareBand = TransferIrDiagnostics.DetectDominantBand(compareIr, request.SampleRate);
                        double overlapLow = Math.Max(mainBand.LowHz, compareBand.LowHz);
                        double overlapHigh = Math.Min(mainBand.HighHz, compareBand.HighHz);

                        if (overlapHigh > overlapLow)
                        {
                            detectedBand = new DominantBand(overlapLow, overlapHigh, (overlapLow + overlapHigh) / 2);
                            isSharedBand = true;
                        }
                    }

                    if (detectedBand.HasValue)
                    {
                        options = new TimeAlignmentAnalysisOptions { UseBandpassWindow = true, BandpassCenterHz = Math.Sqrt(detectedBand.Value.LowHz * detectedBand.Value.HighHz), BandpassPassOctaves = Math.Log2(detectedBand.Value.HighHz / detectedBand.Value.LowHz), BandpassFadeOctaves = 0.5 };
                    }
                }
                else
                {
                    options = new TimeAlignmentAnalysisOptions { UseBandpassWindow = false };
                }

                var mainResult = TimeAlignmentAnalysis.Analyze(mainIr, request.SampleRate, options, null);
                
                if (!mainResult.IsValid)
                {
                    return Ok(new { success = false, message = "Time alignment could not find a valid peak." });
                }

                // Normaliza o gráfico de Envelopes para que o pico principal de Main fique em 0 dB. (Regra do projeto original)
                double mainDbShift = -20 * Math.Log10(Math.Max(1e-10, mainResult.StrongestEnvelopePeak));

                // Envelope curve
                var envelopePoints = new List<double[]>();
                int step = Math.Max(1, mainResult.EnvelopeSamples.Length / 3000);
                for (int i = 0; i < mainResult.EnvelopeSamples.Length; i += step)
                {
                    int end = Math.Min(mainResult.EnvelopeSamples.Length, i + step);
                    double maxEnv = 0;
                    for (int j = i; j < end; j++)
                    {
                        if (double.IsFinite(mainResult.EnvelopeSamples[j]) && mainResult.EnvelopeSamples[j] > maxEnv)
                        {
                            maxEnv = mainResult.EnvelopeSamples[j];
                        }
                    }

                    if (maxEnv > 0)
                    {
                        double ms = (i * 1000.0) / request.SampleRate;
                        double db = 20 * Math.Log10(Math.Max(1e-10, maxEnv)) + mainDbShift;
                        envelopePoints.Add(new double[] { Math.Round(ms, 3), Math.Max(-80, db) });
                    }
                }

                TimeAlignmentAnalysisResult? compareResult = null;
                var compareEnvelopePoints = new List<double[]>();
                TimeAlignmentArrivalProbe? mainProbe = TimeAlignmentAnalysis.ProbeArrivalHonesty(mainIr, request.SampleRate, options, mainResult, null);
                TimeAlignmentArrivalProbe? compareProbe = null;

                bool recommendInvertPolarity = false;

                if (compareIr != null)
                {
                    var res = TimeAlignmentAnalysis.Analyze(compareIr, request.SampleRate, options, null);
                    if (res.IsValid)
                    {
                        compareResult = res;
                        compareProbe = TimeAlignmentAnalysis.ProbeArrivalHonesty(compareIr, request.SampleRate, options, res, null);
                        int cStep = Math.Max(1, res.EnvelopeSamples.Length / 2000);
                        for (int i = 0; i < res.EnvelopeSamples.Length; i += cStep)
                        {
                            if (double.IsFinite(res.EnvelopeSamples[i]))
                            {
                                double ms = (i * 1000.0) / request.SampleRate;
                                double db = 20 * Math.Log10(Math.Max(1e-10, res.EnvelopeSamples[i])) + mainDbShift;
                                compareEnvelopePoints.Add(new double[] { Math.Round(ms, 3), Math.Max(-80, db) });
                            }
                        }

                        try
                        {
                            var complexMain = mainIr.Select(x => new System.Numerics.Complex(x, 0)).ToArray();
                            var complexCompare = compareIr.Select(x => new System.Numerics.Complex(x, 0)).ToArray();
                            double centerHz = options.UseBandpassWindow ? options.BandpassCenterHz : 1000.0;
                            double passOct = options.UseBandpassWindow ? options.BandpassPassOctaves : 2.0;
                            
                            var phatResult = VirtualCrossoverAnalysis.FindBandLimitedCorrelationDelay(
                                complexMain,
                                complexCompare,
                                request.SampleRate,
                                centerFrequencyHz: centerHz,
                                passOctaves: passOct,
                                searchRangeMs: 15.0,
                                centerLagMs: 0.0,
                                phaseTransform: true
                            );
                            recommendInvertPolarity = phatResult.BestByMagnitude.InvertPolarity;
                        }
                        catch { }
                    }
                }

                
                // Mathematical Fix for Time Alignment:
                // Because the frontend cropped the data around the peak, "EnvelopePeakIndex" points to the start of the crop.
                // We must add the original Absolute Peak Ms (and subtract the artificial crop offset) to get the true Acoustic Time.
                // The frontend 'data.impulse' has its X-axis (p[0]) as the relative time, and it starts at -20ms.
                // It's easier: just use the X-axis from the frontend to reconstruct the true time!
                double mainOffsetMs = request.MainAbsolutePeakMs - 20.0; // The crop starts 20ms before the peak
                double compareOffsetMs = request.CompareAbsolutePeakMs - 20.0;

                var responseObj = new
                {
                    success = true,
                    band = detectedBand.HasValue ? new { 
                        lowHz = Math.Round(detectedBand.Value.LowHz, 1), 
                        highHz = Math.Round(detectedBand.Value.HighHz, 1),
                        shared = isSharedBand
                    } : null,
                    main = new {
                        strongestPeakMs = Math.Round(mainOffsetMs + (mainResult.StrongestEnvelopePeakIndex * 1000.0) / request.SampleRate, 3),
                        firstArrivalMs = Math.Round(mainOffsetMs + (mainResult.EnvelopePeakIndex * 1000.0) / request.SampleRate, 3),
                        energyOnsetMs = Math.Round(mainOffsetMs + (mainResult.EnergyOnsetSample * 1000.0) / request.SampleRate, 3),
                        snrDb = Math.Round(mainResult.SignalToNoiseDecibels, 1),
                        confidence = Math.Round(mainResult.FirstArrivalConfidence * 100, 1),
                        refinedByPhat = mainResult.FirstArrivalRefinedByPhat,
                        isModalLatch = mainProbe?.Certificate == AutoAlignmentEngine.ArrivalCertificate.Latched,
                        isRecommendable = mainResult.SignalToNoiseDecibels >= 12 && mainProbe?.Certificate != AutoAlignmentEngine.ArrivalCertificate.Latched,
                        envelope = envelopePoints
                    },
                    compare = compareResult.HasValue ? new {
                        strongestPeakMs = Math.Round(compareOffsetMs + (compareResult.Value.StrongestEnvelopePeakIndex * 1000.0) / request.SampleRate, 3),
                        firstArrivalMs = Math.Round(compareOffsetMs + (compareResult.Value.EnvelopePeakIndex * 1000.0) / request.SampleRate, 3),
                        energyOnsetMs = Math.Round(compareOffsetMs + (compareResult.Value.EnergyOnsetSample * 1000.0) / request.SampleRate, 3),
                        snrDb = Math.Round(compareResult.Value.SignalToNoiseDecibels, 1),
                        confidence = Math.Round(compareResult.Value.FirstArrivalConfidence * 100, 1),
                        refinedByPhat = compareResult.Value.FirstArrivalRefinedByPhat,
                        isModalLatch = compareProbe?.Certificate == AutoAlignmentEngine.ArrivalCertificate.Latched,
                        isRecommendable = compareResult.Value.SignalToNoiseDecibels >= 12 && compareProbe?.Certificate != AutoAlignmentEngine.ArrivalCertificate.Latched,
                        envelope = compareEnvelopePoints,
                        invertPolarity = recommendInvertPolarity,
                        deltaArrivalMs = Math.Round(
                            (mainOffsetMs + (mainResult.EnvelopePeakIndex * 1000.0) / request.SampleRate) - 
                            (compareOffsetMs + (compareResult.Value.EnvelopePeakIndex * 1000.0) / request.SampleRate), 3),
                        deltaEnergyOnsetMs = Math.Round(
                            (mainOffsetMs + (mainResult.EnergyOnsetSample * 1000.0) / request.SampleRate) - 
                            (compareOffsetMs + (compareResult.Value.EnergyOnsetSample * 1000.0) / request.SampleRate), 3),
                        deltaPeakMs = Math.Round(
                            (mainOffsetMs + (mainResult.StrongestEnvelopePeakIndex * 1000.0) / request.SampleRate) - 
                            (compareOffsetMs + (compareResult.Value.StrongestEnvelopePeakIndex * 1000.0) / request.SampleRate), 3)
                    } : null
                };

                return Ok(responseObj);

            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }
    }
}
