using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Microsoft.AspNetCore.Mvc;
using Resonalyze.Dsp;

namespace Resonalyze.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class VirtualDspController : ControllerBase
    {
        public class CrossoverAnalysisRequest
        {
            public List<double[]> VariableImpulse { get; set; } = new();
            public List<double[]> FixedImpulse { get; set; } = new();
            public int SampleRate { get; set; } = 48000;
            public double MinFrequencyHz { get; set; } = 20;
            public double MaxFrequencyHz { get; set; } = 20000;
            public double MinDelayMs { get; set; } = -20;
            public double MaxDelayMs { get; set; } = 20;
            public bool LevelMatch { get; set; } = false;
            public string FilterType { get; set; } = "None";
            public double FilterFreqHz { get; set; } = 80;
            public string FixedRole { get; set; } = "Subwoofer";
            public string VariableRole { get; set; } = "Midbass";
        }

        [HttpPost("align")]
        public IActionResult FindAlignmentCandidates([FromBody] CrossoverAnalysisRequest request)
        {
            try
            {
                if (request.VariableImpulse == null || request.FixedImpulse == null ||
                    !request.VariableImpulse.Any() || !request.FixedImpulse.Any())
                {
                    return BadRequest("Impulse response data is missing.");
                }

                Complex[] variableIr = request.VariableImpulse.Select(p => new Complex(p[1], 0)).ToArray();
                Complex[] fixedIr = request.FixedImpulse.Select(p => new Complex(p[1], 0)).ToArray();

                // Apply proper Crossover Filters based on Role
                if (!string.IsNullOrEmpty(request.FilterType) && request.FilterType != "None")
                {
                    CrossoverFilterFamily family = CrossoverFilterFamily.LinkwitzRiley;
                    int slope = 24;

                    if (request.FilterType.Contains("Linkwitz-Riley 24dB")) { family = CrossoverFilterFamily.LinkwitzRiley; slope = 24; }
                    else if (request.FilterType.Contains("Linkwitz-Riley 12dB")) { family = CrossoverFilterFamily.LinkwitzRiley; slope = 12; }
                    else if (request.FilterType.Contains("Linkwitz-Riley 36dB")) { family = CrossoverFilterFamily.LinkwitzRiley; slope = 36; }
                    else if (request.FilterType.Contains("Linkwitz-Riley 48dB")) { family = CrossoverFilterFamily.LinkwitzRiley; slope = 48; }
                    else if (request.FilterType.Contains("Butterworth 24dB")) { family = CrossoverFilterFamily.Butterworth; slope = 24; }
                    else if (request.FilterType.Contains("Butterworth 12dB")) { family = CrossoverFilterFamily.Butterworth; slope = 12; }
                    
                    var edge = new CrossoverEdge(family, request.FilterFreqHz, slope);

                    // Fixed is usually the lower frequency driver (Subwoofer)
                    CrossoverKind fixedKind = CrossoverKind.LowPass;
                    if (request.FixedRole == "Tweeter" || request.FixedRole == "Midrange") fixedKind = CrossoverKind.HighPass;
                    
                    var fixedChain = new DspChannelChain(Crossover: new CrossoverSpec(fixedKind, edge));
                    fixedIr = VirtualCrossoverAnalysis.ApplyChain(fixedIr, fixedChain, request.SampleRate, request.SampleRate);

                    // Variable is usually the higher frequency driver (Midbass)
                    CrossoverKind varKind = CrossoverKind.HighPass;
                    if (request.VariableRole == "Subwoofer") varKind = CrossoverKind.LowPass;

                    var varChain = new DspChannelChain(Crossover: new CrossoverSpec(varKind, edge));
                    variableIr = VirtualCrossoverAnalysis.ApplyChain(variableIr, varChain, request.SampleRate, request.SampleRate);
                }

                var fixedList = new List<Complex[]> { fixedIr };

                var results = VirtualCrossoverAnalysis.FindAlignmentCandidates(
                    variableIr,
                    fixedList,
                    request.SampleRate,
                    request.MinFrequencyHz,
                    request.MaxFrequencyHz,
                    request.MinDelayMs,
                    request.MaxDelayMs,
                    null);

                if (results == null || !results.Any())
                {
                    return Ok(new { success = false, message = "No valid alignment found." });
                }

                var best = results.First();

                return Ok(new {
                    success = true,
                    optimalDelayMs = Math.Round(best.DelayMs, 3),
                    invertPolarity = best.InvertPolarity,
                    scoreDb = Math.Round(best.ScoreDb, 2),
                    lossDb = Math.Round(best.LossDb, 2),
                    dipDb = Math.Round(best.DipDb, 2),
                    candidates = results.Take(3).Select(c => new {
                        delayMs = Math.Round(c.DelayMs, 3),
                        invertPolarity = c.InvertPolarity,
                        scoreDb = Math.Round(c.ScoreDb, 2)
                    }).ToList()
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }
    }
}
