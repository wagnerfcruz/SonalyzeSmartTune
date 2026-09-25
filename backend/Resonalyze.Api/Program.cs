using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Resonalyze.Dsp;
using Resonalyze.Audio;
using Resonalyze.Audio.Mac;
using Resonalyze;
using Resonalyze.Api;
using System.Collections.Generic;
using System.Numerics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend",
        policy => policy.AllowAnyOrigin()
                        .AllowAnyHeader()
                        .AllowAnyMethod());
});

builder.Services.AddControllers();


try { PortAudioSharp.PortAudio.Initialize(); } catch { }
var app = builder.Build();
app.UseCors("AllowFrontend");
app.MapControllers();

app.MapPost("/api/measure", async ( MeasureRequest req, CancellationToken ct) =>
{
    try 
    {
        
        
        
        // Audio Engineering Fix (V3 - THE REW METHOD):
        // To absolutely guarantee no pitch shifting (Vooou vs Piii), we must generate the Sweep 
        // at the EXACT sample rate that the Input Device dictates, and force the Output to match it.
        // CoreAudio will handle resampling the output if needed, but the clock will be stable!
        int inputDevice = req.InputDeviceId >= 0 ? req.InputDeviceId : PortAudioSharp.PortAudio.DefaultInputDevice;
        var inInfo = PortAudioSharp.PortAudio.GetDeviceInfo(inputDevice);
        int sampleRate = (int)inInfo.defaultSampleRate;
        if (sampleRate <= 0) sampleRate = 48000; // Safe fallback for Mac

        
        int length = req.SweepLength;
        double duration = (double)length / sampleRate;
        Console.WriteLine($"Generating Sweep from {req.LowFrequencyHz}Hz to {req.HighFrequencyHz}Hz over {duration}s at {sampleRate}Hz...");
        
        using var sweep = new ExponentialSineSweep();
        sweep.FillData(req.LowFrequencyHz, req.HighFrequencyHz, duration, 24, sampleRate);

        var signal = new AudioPlaybackSignal(sweep.SweepData, sampleRate, 32, PlaybackChannel.Left, false);

        var request = new AudioSessionRequest(
            Backend: AudioBackend.PortAudioMac,
            SampleRate: sampleRate,
            BitsPerSample: 32,
            Routing: new AudioCaptureRouting(req.MicChannel, req.LoopbackChannel),
            WaveInputDeviceNumber: req.InputDeviceId,
            WaveOutputDeviceNumber: req.OutputDeviceId,
            PlaybackChannel: (PlaybackChannel)req.OutputChannel,
            ExpectedCaptureSamples: length + sampleRate
        );

        var backend = new MacAudioBackend();
        var sessionTask = backend.OpenDuplexAsync(request, signal, ct);
        await using var session = await sessionTask;

        Console.WriteLine("Playing Sweep and Capturing Audio via PortAudio...");
        var capture = await session.PlayAndCaptureAsync(sampleRate, ct);

        Console.WriteLine("Deconvolving Captured Audio into Impulse Response...");
        
        SweepDeconvolutionResult result;
        double[] irData;
        int pIndex;
        
        if (capture.Channels.Length > 1 && request.Routing.LoopbackChannel != null)
        {
            Console.WriteLine("Loopback channel detected! Using Transfer Deconvolution (H1 Estimator)...");
            
            float[] micSamples = capture.Channels[request.Routing.MicrophoneChannel];
            float[] loopSamples = capture.Channels[request.Routing.LoopbackChannel.Value];
            
            // Replicate the exact way Windows app builds the relative IR
            var frames = new[] { new TransferFunctionFrame(
                loopSamples.Select(x => (double)x).ToArray(),
                micSamples.Select(x => (double)x).ToArray()
            )};
            
            var gate = new ExcitationBandGate(
                (req.LowFrequencyHz * 0.5) / (sampleRate * 0.5),
                req.LowFrequencyHz / (sampleRate * 0.5),
                req.HighFrequencyHz / (sampleRate * 0.5),
                Math.Min(1.0, (req.HighFrequencyHz * 2.0) / (sampleRate * 0.5))
            );
            
            var transferResult = TransferFunction.ComputeAveragedRelativeIr(frames, gate);
            irData = transferResult.ImpulseResponse;
            pIndex = transferResult.PeakIndex;
            
            if (!string.IsNullOrEmpty(req.ProtectiveHpfKind) && req.ProtectiveHpfKind != "Off")
            {
                var hpfEdge = new CrossoverEdge(
                    req.ProtectiveHpfKind.Contains("Butterworth") ? CrossoverFilterFamily.Butterworth : CrossoverFilterFamily.LinkwitzRiley, 
                    req.ProtectiveHpfFreqHz, 
                    req.ProtectiveHpfSlope
                );
                
                var compIr = req.ProtectiveHpfKind.Contains("Butterworth") ? transferResult.ImpulseResponse : transferResult.ImpulseResponse;
                // We must format it as Complex[]
                Complex[] irComplex = new Complex[irData.Length];
                for(int i = 0; i < irData.Length; i++) irComplex[i] = new Complex(irData[i], 0);
                
                var compResult = ProtectiveHighPassCompensation.RemoveFromImpulseResponse(irComplex, hpfEdge, sampleRate, 20);
                for(int i = 0; i < irData.Length; i++) irData[i] = compResult.ImpulseResponse[i].Real;
            }
        }
        else
        {
            Console.WriteLine("Warning: Loopback not found. Using standard single-channel deconvolution...");
            result = SweepAnalysis.DeconvolveWithInverseFilter(
                capture.Channels[0], sweep.InverseFilter);
            irData = result.ImpulseResponse;
            pIndex = result.PeakIndex;
        }
        
        var measurement = new MeasurementAdapter(irData, pIndex, sampleRate);
        double peakMs = (pIndex * 1000.0) / sampleRate;

        // Impulse Points
        var irPoints = new List<double[]>();
        
        // REW-style exact sinusoidal rendering: 
        // Instead of decimating the whole 2-second file (which creates triangles/blocks),
        // we extract the exact raw samples around the peak (-20ms to +180ms).
        // At 96kHz, this is 19,200 points, which ECharts handles smoothly and renders as perfect sine waves.
        int prePeakSamples = (int)(sampleRate * 0.02); // 20ms pre-ringing
        int postPeakSamples = (int)(sampleRate * 0.18); // 180ms tail
        
        int startIdx = Math.Max(0, pIndex - prePeakSamples);
        int endIdx = Math.Min(irData.Length, pIndex + postPeakSamples);
        
        for (int i = startIdx; i < endIdx; i++)
        {
            if (double.IsFinite(irData[i]))
            {
                double timeMs = Math.Round(((i * 1000.0) / sampleRate) - peakMs, 4); // 4 decimal places for smooth time steps
                irPoints.Add(new double[] { timeMs, irData[i] * 100 });
            }
        }

        // Frequency Response Points
        var freqOptions = new FrequencyResponseOptions { SmoothingInverseOctaves = 6 };
        var primarySpectrum = DataHelper.GetPrimarySpectrum(measurement, freqOptions, null);
        var magPoints = primarySpectrum.Points.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 2) }).ToList();

        
        // Phase Points
        var phaseSettings = new PhaseAnalysisSettings(PhaseWindowMode.Fixed, 6, PhaseDetrendMode.Auto, 0, 0, 5, 200, 5, true, 6);
        var phaseCurve = DataHelper.GetPhase(measurement, phaseSettings, null);
        var phasePoints = phaseCurve.Points.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 2) }).ToList();

        var minPhaseCurve = DataHelper.GetMinimumPhase(measurement, phaseSettings);
        var minPhasePoints = minPhaseCurve.Points.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 2) }).ToList();

        var excessPhaseCurve = DataHelper.GetExcessPhase(measurement, phaseSettings, null);
        var excessPhasePoints = excessPhaseCurve.Points.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 2) }).ToList();

        // Group Delay
        var gdCurves = DataHelper.GetGroupDelayCurves(measurement, 0, 5, 0, 200, 6, -30, true);
        var gdPoints = gdCurves.Measured.Points.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 3) }).ToList();
        var minGdPoints = gdCurves.Minimum?.Points.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 3) }).ToList() ?? new List<double[]>();
        var excessGdPoints = gdCurves.Excess?.Points.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).Select(p => new double[] { Math.Round(p.X, 1), Math.Round(p.Y, 3) }).ToList() ?? new List<double[]>();

        // Impulse, Envelope, Step
        var irOptions = new ImpulseResponseOptions { ShowEnvelope = true, ShowStep = true, TimeUnit = ImpulseTimeUnit.Milliseconds };
        var irCurves = DataHelper.GetImpulseCurves(measurement, irOptions, new ImpulseRenderFrame(measurement.PeakIndex));
        
        var envelopePoints = irCurves.Envelope?.Points.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).Select(p => new double[] { Math.Round(p.X, 3), Math.Round(p.Y, 2) }).ToList() ?? new List<double[]>();
        var stepPoints = irCurves.Step?.Points.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).Select(p => new double[] { Math.Round(p.X, 3), Math.Round(p.Y, 2) }).ToList() ?? new List<double[]>();


        Console.WriteLine("Measurement Complete!");
        return Results.Ok(new {
            peakMs = Math.Round(peakMs, 3), 
            message = "Sweep played and recorded successfully via Mac CoreAudio",
            impulse = irPoints,
            magnitude = magPoints,
            phase = phasePoints,
            minimumPhase = minPhasePoints,
            excessPhase = excessPhasePoints,
            groupDelay = gdPoints,
            minimumGroupDelay = minGdPoints,
            excessGroupDelay = excessGdPoints,
            envelope = envelopePoints,
            step = stepPoints
        });
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Error: {ex}");
        return Results.Problem(ex.Message);
    }
});

app.Run("http://127.0.0.1:5050");


public class MeasureRequest
{
    public int SweepLength { get; set; } = 262144;
    public double LowFrequencyHz { get; set; } = 20;
    public double HighFrequencyHz { get; set; } = 20000;
    public string ProtectiveHpfKind { get; set; } = "Off";
    public double ProtectiveHpfFreqHz { get; set; } = 80;
    public int ProtectiveHpfSlope { get; set; } = 24;
    
    // Audio device selection added to please the user
    public int InputDeviceId { get; set; } = -1;
    public int OutputDeviceId { get; set; } = -1;
    public int MicChannel { get; set; } = 0;
    public int? LoopbackChannel { get; set; } = 1;
    public int OutputChannel { get; set; } = 0;
    public int SampleRate { get; set; } = 96000;
}