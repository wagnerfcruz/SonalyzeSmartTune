using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Microsoft.AspNetCore.Mvc;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;

namespace Resonalyze.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class VirtualDspController : ControllerBase
{
    public class CrossoverAnalysisRequest
    {
        public string? VariableMeasurementId { get; set; }
        public string? FixedMeasurementId { get; set; }
        public List<double[]> VariableImpulse { get; set; } = new();
        public List<double[]> FixedImpulse { get; set; } = new();
        public int SampleRate { get; set; } = 48000;
        public int ProcessorSampleRate { get; set; } = 0;
        public double MinFrequencyHz { get; set; } = 20;
        public double MaxFrequencyHz { get; set; } = 20000;
        public double MinDelayMs { get; set; } = -20;
        public double MaxDelayMs { get; set; } = 20;
        public bool LevelMatch { get; set; } = false;
        public string FilterType { get; set; } = "Linkwitz-Riley 24dB/oct";
        public double FilterFreqHz { get; set; } = 80;
        public string FixedRole { get; set; } = "Subwoofer";
        public string VariableRole { get; set; } = "Midbass";
        public bool AllPassEnabled { get; set; } = false;
        public int AllPassOrder { get; set; } = 2;
        public double AllPassFreqHz { get; set; } = 80;
        public double AllPassQ { get; set; } = 0.7071;
        public double PhaseRotationDeg { get; set; } = 0;
    }

    [HttpPost("align")]
    public IActionResult FindAlignmentCandidates([FromBody] CrossoverAnalysisRequest request)
    {
        try
        {
            int sampleRate = request.SampleRate > 0 ? request.SampleRate : 48000;
            double[]? varFallbackIr = request.VariableImpulse?.Count > 0 ? request.VariableImpulse.Select(p => p[1]).ToArray() : null;
            double[]? varFallbackTime = request.VariableImpulse?.Count > 0 ? request.VariableImpulse.Select(p => p[0]).ToArray() : null;
            double[]? fixFallbackIr = request.FixedImpulse?.Count > 0 ? request.FixedImpulse.Select(p => p[1]).ToArray() : null;
            double[]? fixFallbackTime = request.FixedImpulse?.Count > 0 ? request.FixedImpulse.Select(p => p[0]).ToArray() : null;

            var resolvedVar = MeasurementSessionStore.ResolveForDsp(
                request.VariableMeasurementId,
                varFallbackIr,
                varFallbackTime,
                sampleRate);
            var resolvedFix = MeasurementSessionStore.ResolveForDsp(
                request.FixedMeasurementId,
                fixFallbackIr,
                fixFallbackTime,
                sampleRate);

            sampleRate = resolvedVar.SampleRate;
            int processorRate = request.ProcessorSampleRate > 0 ? request.ProcessorSampleRate : sampleRate;
            Complex[] variableIr = resolvedVar.ComplexImpulseResponse;
            Complex[] fixedIr = resolvedFix.ComplexImpulseResponse;

            var varCrosstalk = TransferIrDiagnostics.DetectCrosstalkHead(resolvedVar.ImpulseResponse, sampleRate);
            if (varCrosstalk.HasValue)
            {
                variableIr = TransferIrDiagnostics.CleanCrosstalkHead(variableIr, sampleRate, varCrosstalk.Value);
            }
            var fixCrosstalk = TransferIrDiagnostics.DetectCrosstalkHead(resolvedFix.ImpulseResponse, sampleRate);
            if (fixCrosstalk.HasValue)
            {
                fixedIr = TransferIrDiagnostics.CleanCrosstalkHead(fixedIr, sampleRate, fixCrosstalk.Value);
            }

            int rateScale = Math.Max(1, DspMath.NextPowerOfTwo((int)Math.Ceiling(sampleRate / 48000.0)));
            Complex[][] cropped = VirtualCrossoverAnalysis.CropSharedDirectSoundWindow(
                new[] { fixedIr, variableIr },
                65536 * rateScale,
                8192 * rateScale);
            fixedIr = cropped[0];
            variableIr = cropped[1];

            ValidSampleRange fixedValid = default;
            ValidSampleRange varValid = default;

            if (!string.IsNullOrEmpty(request.FilterType) && request.FilterType != "None")
            {
                CrossoverFilterFamily family = CrossoverFilterFamily.LinkwitzRiley;
                int slope = 24;

                if (request.FilterType.Contains("12")) slope = 12;
                else if (request.FilterType.Contains("18")) slope = 18;
                else if (request.FilterType.Contains("24")) slope = 24;
                else if (request.FilterType.Contains("36")) slope = 36;
                else if (request.FilterType.Contains("48")) slope = 48;

                if (request.FilterType.Contains("Butterworth", StringComparison.OrdinalIgnoreCase))
                    family = CrossoverFilterFamily.Butterworth;
                else if (request.FilterType.Contains("Bessel", StringComparison.OrdinalIgnoreCase))
                    family = CrossoverFilterFamily.Bessel;

                var edge = new CrossoverEdge(family, Math.Clamp(request.FilterFreqHz, 20, 20000), slope);
                CrossoverKind fixedKind = (request.FixedRole == "Tweeter" || request.FixedRole == "Midrange")
                    ? CrossoverKind.HighPass
                    : CrossoverKind.LowPass;
                CrossoverKind varKind = request.VariableRole == "Subwoofer"
                    ? CrossoverKind.LowPass
                    : CrossoverKind.HighPass;

                var fixedChain = new DspChannelChain(Crossover: new CrossoverSpec(fixedKind, edge, edge));
                fixedIr = VirtualCrossoverAnalysis.ApplyChain(fixedIr, fixedChain, sampleRate, processorRate, out fixedValid);

                EqualizationCurve? peq = request.AllPassEnabled
                    ? new EqualizationCurve(new[]
                    {
                        new PeqBand(
                            Math.Clamp(request.AllPassFreqHz, 20, 20000),
                            Math.Clamp(request.AllPassQ, 0.1, 10.0),
                            0,
                            request.AllPassOrder == 1 ? PeqBandType.AllPassFirstOrder : PeqBandType.AllPassSecondOrder)
                    })
                    : null;
                var phaseRot = request.PhaseRotationDeg > 0
                    ? new PhaseRotationSpec(
                        Math.Clamp(request.PhaseRotationDeg, 0, 180),
                        Math.Clamp(request.FilterFreqHz, 20, 20000),
                        varKind == CrossoverKind.LowPass)
                    : default;
                var varChain = new DspChannelChain(
                    Crossover: new CrossoverSpec(varKind, edge, edge),
                    Peq: peq,
                    PhaseRotation: phaseRot);
                variableIr = VirtualCrossoverAnalysis.ApplyChain(variableIr, varChain, sampleRate, processorRate, out varValid);
            }

            double fc = Math.Clamp(request.FilterFreqHz, 20, 20000);
            double bandLow = request.MinFrequencyHz > 20 ? request.MinFrequencyHz : Math.Max(20, fc / 2.0);
            double bandHigh = request.MaxFrequencyHz < 20000 ? request.MaxFrequencyHz : Math.Min(20000, fc * 2.0);

            var fixedList = new List<Complex[]> { fixedIr };
            var fixedRanges = new List<ValidSampleRange> { fixedValid };

            var results = VirtualCrossoverAnalysis.FindAlignmentCandidates(
                variableIr,
                fixedList,
                sampleRate,
                bandLow,
                bandHigh,
                request.MinDelayMs,
                request.MaxDelayMs,
                priorDelayMs: 0,
                priorSigmaMs: 0,
                forcedPolarity: null,
                levelMatch: request.LevelMatch,
                out var allOptima,
                gateAnchorSample: null,
                variableValidRange: varValid,
                fixedValidRanges: fixedRanges);

            if (results == null || !results.Any())
            {
                return Ok(new { success = false, message = "Nenhum candidato de alinhamento válido encontrado na banda selecionada." });
            }

            var best = results.First();
            double delayCm = Math.Round((best.DelayMs / 1000.0) * 343.2 * 100.0, 2);
            double delaySamples = Math.Round((best.DelayMs / 1000.0) * processorRate, 2);

            // Band-limited correlation analysis
            var corr = VirtualCrossoverAnalysis.FindBandLimitedCorrelationDelay(
                fixedIr,
                variableIr,
                sampleRate,
                fc,
                passOctaves: 1.0,
                searchRangeMs: Math.Max(Math.Abs(request.MinDelayMs), Math.Abs(request.MaxDelayMs)),
                centerLagMs: 0.0,
                phaseTransform: false);

            // JunctionPhaseAlignment before & after applying best candidate
            var phaseBefore = JunctionPhaseAlignment.Analyze(
                fixedIr, variableIr, sampleRate, fc, bandLow, bandHigh, processorRate);

            var alignedVarChain = new DspChannelChain(DelayMs: best.DelayMs, InvertPolarity: best.InvertPolarity);
            Complex[] alignedVarIr = VirtualCrossoverAnalysis.ApplyChain(variableIr, alignedVarChain, sampleRate, processorRate);
            var phaseAfter = JunctionPhaseAlignment.Analyze(
                fixedIr, alignedVarIr, sampleRate, fc, bandLow, bandHigh, processorRate);

            // Build Before & After Summed SPL curves
            int sharedAnchor = Math.Min(
                VirtualCrossoverAnalysis.FindPeakIndex(fixedIr),
                VirtualCrossoverAnalysis.FindPeakIndex(variableIr));
            var freqOpts = new FrequencyResponseOptions { SmoothingInverseOctaves = 6 };

            Complex[] sumBeforeIr = VirtualCrossoverAnalysis.SumImpulseResponses(new[] { fixedIr, variableIr });
            Complex[] sumAfterIr = VirtualCrossoverAnalysis.SumImpulseResponses(new[] { fixedIr, alignedVarIr });

            var fixedCurve = DataHelper.GetPrimarySpectrum(new MeasurementAdapter(fixedIr, sharedAnchor, sampleRate), freqOpts, null);
            var varCurve = DataHelper.GetPrimarySpectrum(new MeasurementAdapter(alignedVarIr, sharedAnchor, sampleRate), freqOpts, null);
            var sumBeforeCurve = DataHelper.GetPrimarySpectrum(new MeasurementAdapter(sumBeforeIr, sharedAnchor, sampleRate), freqOpts, null);
            var sumAfterCurve = DataHelper.GetPrimarySpectrum(new MeasurementAdapter(sumAfterIr, sharedAnchor, sampleRate), freqOpts, null);

            return Ok(new
            {
                success = true,
                optimalDelayMs = Math.Round(best.DelayMs, 3),
                optimalDelayCm = delayCm,
                optimalDelaySamples = delaySamples,
                invertPolarity = best.InvertPolarity,
                scoreDb = Math.Round(best.ScoreDb, 2),
                lossDb = Math.Round(best.LossDb, 2),
                dipDb = Math.Round(best.DipDb, 2),
                crossoverHz = Math.Round(fc, 1),
                bandLowHz = Math.Round(bandLow, 1),
                bandHighHz = Math.Round(bandHigh, 1),
                correlationPeak = new
                {
                    delayMs = Math.Round(corr.BestByMagnitude.DelayMs, 3),
                    coefficient = Math.Round(corr.BestByMagnitude.Coefficient, 3),
                    invertPolarity = corr.BestByMagnitude.InvertPolarity,
                    confidence = Math.Round(corr.Confidence, 3)
                },
                junctionPhaseBefore = phaseBefore == null ? null : new
                {
                    score = Math.Round(phaseBefore.CurrentScore, 3),
                    phaseAtCrossoverDeg = Math.Round(phaseBefore.PhaseAtCrossoverDeg, 1),
                    consistency = Math.Round(phaseBefore.PhaseConsistency, 3)
                },
                junctionPhaseAfter = phaseAfter == null ? null : new
                {
                    score = Math.Round(phaseAfter.CurrentScore, 3),
                    phaseAtCrossoverDeg = Math.Round(phaseAfter.PhaseAtCrossoverDeg, 1),
                    consistency = Math.Round(phaseAfter.PhaseConsistency, 3),
                    fitDelayMs = Math.Round(phaseAfter.FitDelayMs, 3)
                },
                fixedMagnitude = fixedCurve.Points.Where(p => double.IsFinite(p.Y)).Select(p => new[] { Math.Round(p.X, 2), Math.Round(p.Y, 2) }).ToList(),
                variableMagnitude = varCurve.Points.Where(p => double.IsFinite(p.Y)).Select(p => new[] { Math.Round(p.X, 2), Math.Round(p.Y, 2) }).ToList(),
                sumMagnitudeBefore = sumBeforeCurve.Points.Where(p => double.IsFinite(p.Y)).Select(p => new[] { Math.Round(p.X, 2), Math.Round(p.Y, 2) }).ToList(),
                sumMagnitudeAfter = sumAfterCurve.Points.Where(p => double.IsFinite(p.Y)).Select(p => new[] { Math.Round(p.X, 2), Math.Round(p.Y, 2) }).ToList(),
                candidates = results.Take(5).Select(c => new
                {
                    delayMs = Math.Round(c.DelayMs, 3),
                    delayCm = Math.Round((c.DelayMs / 1000.0) * 343.2 * 100.0, 2),
                    invertPolarity = c.InvertPolarity,
                    scoreDb = Math.Round(c.ScoreDb, 2),
                    lossDb = Math.Round(c.LossDb, 2),
                    dipDb = Math.Round(c.DipDb, 2)
                }).ToList()
            });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = ex.Message });
        }
    }

    [HttpPost("auto-align")]
    public IActionResult RunAutoAlignmentStudio([FromBody] AutoAlignStudioRequest request)
    {
        try
        {
            var response = AutoAlignmentService.RunAutoAlign(request);
            return Ok(response);
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = ex.Message });
        }
    }

    [HttpPost("simulate")]
    public IActionResult SimulateDspChain([FromBody] AutoAlignStudioRequest request)
    {
        try
        {
            var response = AutoAlignmentService.SimulateCurrentState(request);
            return Ok(response);
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = ex.Message });
        }
    }

    [HttpPost("auto-setup")]
    public IActionResult RunAutoSetupCrossovers([FromBody] AutoSetupCrossoverRequest request)
    {
        try
        {
            var response = AutoAlignmentService.RunAutoSetupCrossovers(request);
            return Ok(response);
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = ex.Message });
        }
    }

    [HttpPost("tune-junction")]
    public IActionResult RunTuneJunction([FromBody] TuneJunctionRequest request)
    {
        try
        {
            var response = AutoAlignmentService.RunTuneJunction(request);
            return Ok(response);
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = ex.Message });
        }
    }
}
