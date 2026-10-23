using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Resonalyze.Dsp;
using Resonalyze.Audio;
using Resonalyze.Audio.Mac;
using Resonalyze;
using Resonalyze.Api;
using Resonalyze.Api.Services;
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

static ExcitationBandGate BuildExcitationGate(ExponentialSineSweep sweep, int effectiveSampleRate)
{
    double nyquist = (effectiveSampleRate > 0 ? effectiveSampleRate : sweep.SampleRate) / 2.0;
    if (!(nyquist > 0))
    {
        return ExcitationBandGate.FullBand;
    }

    ExpSweepSpec spec = sweep.Spec;
    double lowZero = Math.Clamp(sweep.LowFrequencyHz / nyquist, 0.0, 1.0);
    double highZero = Math.Clamp(sweep.HighFrequencyHz / nyquist, 0.0, 1.0);
    double lowFull = Math.Clamp(spec.FullAmplitudeLowFrequencyHz / nyquist, lowZero, 1.0);
    double highFull = Math.Clamp(spec.FullAmplitudeHighFrequencyHz / nyquist, 0.0, highZero);
    if (!(highFull > lowFull))
    {
        lowFull = lowZero;
        highFull = highZero;
    }

    return new ExcitationBandGate(lowZero, lowFull, highFull, highZero);
}

static double ComputePeakDbfs(float[]? samples)
{
    if (samples is null || samples.Length == 0)
    {
        return -120.0;
    }

    float maxAbs = 0f;
    for (int i = 0; i < samples.Length; i++)
    {
        float a = Math.Abs(samples[i]);
        if (a > maxAbs)
        {
            maxAbs = a;
        }
    }

    return maxAbs <= 1e-6f ? -120.0 : Math.Round(20.0 * Math.Log10(maxAbs), 1);
}

static double ComputeRmsDbfs(float[]? samples)
{
    if (samples is null || samples.Length == 0)
    {
        return -120.0;
    }

    double sumSq = 0.0;
    for (int i = 0; i < samples.Length; i++)
    {
        double s = samples[i];
        sumSq += s * s;
    }

    double rms = Math.Sqrt(sumSq / samples.Length);
    return rms <= 1e-6 ? -120.0 : Math.Round(20.0 * Math.Log10(rms), 1);
}

app.MapPost("/api/measure", async (MeasureRequest req, CancellationToken ct) =>
{
    try
    {
        int inputDevice = req.InputDeviceId >= 0 ? req.InputDeviceId : PortAudioSharp.PortAudio.DefaultInputDevice;
        var inInfo = PortAudioSharp.PortAudio.GetDeviceInfo(inputDevice);
        int sampleRate = req.SampleRate > 0 ? req.SampleRate : (int)inInfo.defaultSampleRate;
        if (sampleRate <= 0) sampleRate = 48000;

        int length = req.SweepLength > 0 ? req.SweepLength : 262144;
        int sweepCount = Math.Clamp(req.SweepCount > 0 ? req.SweepCount : 1, 1, 8);
        double sweepLevelDbfs = double.IsFinite(req.SweepLevelDbfs) && req.SweepLevelDbfs < 0
            ? Math.Clamp(req.SweepLevelDbfs, -48.0, -0.5)
            : ExponentialSineSweep.DefaultPlaybackLevelDbfs;
        double duration = (double)length / sampleRate;
        Console.WriteLine($"Generating Sweep from {req.LowFrequencyHz}Hz to {req.HighFrequencyHz}Hz over {duration:0.00}s at {sampleRate}Hz (Level={sweepLevelDbfs:0.0}dBFS, Sweeps={sweepCount})...");

        using var sweep = new ExponentialSineSweep();
        sweep.FillData(req.LowFrequencyHz, req.HighFrequencyHz, duration, 24, sampleRate, sweepLevelDbfs);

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
        var captures = new List<AudioCaptureResult>(sweepCount);
        for (int run = 0; run < sweepCount; run++)
        {
            await using var session = await backend.OpenDuplexAsync(request, signal, ct);
            Console.WriteLine($"Playing Sweep {run + 1}/{sweepCount} and Capturing Audio via PortAudio...");
            var cap = await session.PlayAndCaptureAsync(sampleRate, ct);
            captures.Add(cap);
        }

        AudioCaptureResult lastCapture = captures[^1];
        sampleRate = lastCapture.Diagnostics.CaptureFormat.SampleRate;
        Console.WriteLine($"Deconvolving Captured Audio into Impulse Response at True Rate: {sampleRate} Hz...");

        double[] irData;
        double[]? coherence = null;
        int pIndex;
        bool hasLoopback = lastCapture.Channels.Length > 1 &&
                           request.Routing.LoopbackChannel != null &&
                           request.Routing.LoopbackChannel.Value >= 0 &&
                           request.Routing.LoopbackChannel.Value != request.Routing.MicrophoneChannel;

        float[] lastMic = lastCapture.Channels[Math.Clamp(request.Routing.MicrophoneChannel, 0, lastCapture.Channels.Length - 1)];
        float[]? lastLoop = hasLoopback
            ? lastCapture.Channels[Math.Clamp(request.Routing.LoopbackChannel!.Value, 0, lastCapture.Channels.Length - 1)]
            : null;

        double micPeakDbfs = ComputePeakDbfs(lastMic);
        double? loopbackPeakDbfs = hasLoopback ? ComputePeakDbfs(lastLoop) : null;
        bool clippingDetected = captures.Any(c => (c.Anomalies & AudioCaptureAnomalies.SignalClipping) != 0) ||
                                micPeakDbfs >= -0.1 ||
                                (loopbackPeakDbfs.HasValue && loopbackPeakDbfs.Value >= -0.1);

        var warnings = new List<string>();
        if (!hasLoopback)
        {
            warnings.Add("Sem referência de Loopback: o tempo de chegada reflete a latência do buffer de áudio, não o tempo de voo absoluto (t=0). Conecte o Loopback na Entrada 2 para alinhamento temporal entre vias.");
        }
        else if (loopbackPeakDbfs.HasValue && loopbackPeakDbfs.Value < -45.0)
        {
            warnings.Add($"Sinal de Loopback muito fraco ({loopbackPeakDbfs.Value:0.0} dBFS): verifique o cabo/roteamento entre a Saída e a Entrada de referência.");
        }

        if (clippingDetected)
        {
            warnings.Add($"Clipping detectado na captura (Mic: {micPeakDbfs:0.0} dBFS{(loopbackPeakDbfs.HasValue ? $", Loopback: {loopbackPeakDbfs.Value:0.0} dBFS" : "")}). Reduza o ganho da interface de áudio e repita a medição.");
        }
        else if (micPeakDbfs < -55.0)
        {
            warnings.Add($"Sinal do microfone muito baixo ({micPeakDbfs:0.0} dBFS): baixa relação sinal-ruído (SNR). Aumente o ganho do pré-amplificador ou o volume do sistema.");
        }

        if (hasLoopback)
        {
            Console.WriteLine($"Loopback channel detected! Using Transfer Deconvolution (H1 Estimator, {captures.Count} frame(s))...");

            var frames = captures.Select(c =>
            {
                float[] micSamples = c.Channels[request.Routing.MicrophoneChannel];
                float[] loopSamples = c.Channels[request.Routing.LoopbackChannel!.Value];
                return new TransferFunctionFrame(
                    loopSamples.Select(x => (double)x).ToArray(),
                    micSamples.Select(x => (double)x).ToArray());
            }).ToArray();

            ExcitationBandGate gate = BuildExcitationGate(sweep, sampleRate);

            var transferResult = TransferFunction.ComputeAveragedRelativeIr(frames, gate);
            irData = transferResult.ImpulseResponse;
            coherence = transferResult.Coherence;
            pIndex = transferResult.PeakIndex;

            if (!string.IsNullOrEmpty(req.ProtectiveHpfKind) && req.ProtectiveHpfKind != "Off")
            {
                var hpfEdge = new CrossoverEdge(
                    req.ProtectiveHpfKind.Contains("Butterworth") ? CrossoverFilterFamily.Butterworth : CrossoverFilterFamily.LinkwitzRiley,
                    req.ProtectiveHpfFreqHz,
                    req.ProtectiveHpfSlope
                );

                Complex[] irComplex = new Complex[irData.Length];
                for (int i = 0; i < irData.Length; i++) irComplex[i] = new Complex(irData[i], 0);

                var compResult = ProtectiveHighPassCompensation.RemoveFromImpulseResponse(irComplex, hpfEdge, sampleRate, 20);
                for (int i = 0; i < irData.Length; i++) irData[i] = compResult.ImpulseResponse[i].Real;
                pIndex = VirtualCrossoverAnalysis.FindPeakIndex(compResult.ImpulseResponse);
            }
        }
        else
        {
            Console.WriteLine("Warning: Loopback not found. Using single-channel deconvolution...");
            SweepDeconvolutionResult result = SweepAnalysis.DeconvolveWithInverseFilter(
                lastMic, sweep.InverseFilter, 2.0 / sweep.InverseFilter.Length);
            irData = result.ImpulseResponse;
            pIndex = result.PeakIndex;
        }

        string measurementName = string.IsNullOrWhiteSpace(req.Name)
            ? $"Medição {DateTime.Now:HH:mm:ss}"
            : req.Name;

        StoredMeasurementRecord stored = MeasurementSessionStore.Save(
            name: measurementName,
            sampleRate: sampleRate,
            impulseResponse: irData,
            peakIndex: pIndex,
            coherence: coherence,
            hasLoopbackReference: hasLoopback,
            lowFrequencyHz: req.LowFrequencyHz,
            highFrequencyHz: req.HighFrequencyHz,
            suggestedRole: req.SuggestedRole,
            suggestedSide: req.SuggestedSide,
            suggestedZone: req.SuggestedZone,
            isSyntheticDemo: false,
            micPeakDbfs: micPeakDbfs,
            loopbackPeakDbfs: loopbackPeakDbfs,
            clippingDetected: clippingDetected,
            qualityWarnings: warnings.Count > 0 ? warnings.ToArray() : null);

        MeasurementDisplayDto display = MeasurementSessionStore.BuildDisplayDto(
            stored,
            smoothingInverseOctaves: req.SmoothingInverseOctaves > 0 ? req.SmoothingInverseOctaves : 6,
            fdwCycles: req.FdwCycles > 0 ? req.FdwCycles : 15.0);

        Console.WriteLine($"Measurement Complete! ID={stored.Id}, Arrival={display.AcousticArrivalMs:0.00}ms ({display.AcousticDistanceMeters:0.00}m)");
        return Results.Ok(display);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Error: {ex}");
        return Results.Problem(ex.Message);
    }
});

app.MapPost("/api/measure/check-level", async (MeasureRequest req, CancellationToken ct) =>
{
    try
    {
        int inputDevice = req.InputDeviceId >= 0 ? req.InputDeviceId : PortAudioSharp.PortAudio.DefaultInputDevice;
        var inInfo = PortAudioSharp.PortAudio.GetDeviceInfo(inputDevice);
        int sampleRate = req.SampleRate > 0 ? req.SampleRate : (int)inInfo.defaultSampleRate;
        if (sampleRate <= 0) sampleRate = 48000;

        double sweepLevelDbfs = double.IsFinite(req.SweepLevelDbfs) && req.SweepLevelDbfs < 0
            ? Math.Clamp(req.SweepLevelDbfs, -48.0, -0.5)
            : ExponentialSineSweep.DefaultPlaybackLevelDbfs;
        double targetPeakAmp = Math.Pow(10.0, sweepLevelDbfs / 20.0);

        double fLow = req.LowFrequencyHz > 0 ? req.LowFrequencyHz : 20.0;
        if (!string.IsNullOrEmpty(req.ProtectiveHpfKind) && req.ProtectiveHpfKind != "Off" && req.ProtectiveHpfFreqHz > fLow)
        {
            fLow = req.ProtectiveHpfFreqHz;
        }
        double fHigh = Math.Max(fLow + 20.0, req.HighFrequencyHz > 0 ? req.HighFrequencyHz : 20000.0);

        // Choose safe in-band probe frequencies (protects tweeters and excites subwoofers accurately)
        double f1 = 100.0, f2 = 1000.0, f3 = 3500.0;
        if (string.Equals(req.SuggestedRole, "Subwoofer", StringComparison.OrdinalIgnoreCase) || fHigh <= 300.0)
        {
            f1 = Math.Clamp(45.0, fLow, fHigh);
            f2 = Math.Clamp(65.0, fLow, fHigh);
            f3 = Math.Clamp(90.0, fLow, fHigh);
        }
        else if (string.Equals(req.SuggestedRole, "Tweeter", StringComparison.OrdinalIgnoreCase) || fLow >= 600.0)
        {
            double safeLow = Math.Max(fLow, 1500.0);
            f1 = Math.Clamp(safeLow * 1.3, safeLow, fHigh);
            f2 = Math.Clamp(4000.0, safeLow, fHigh);
            f3 = Math.Clamp(8000.0, safeLow, fHigh);
        }
        else
        {
            f1 = Math.Clamp(100.0, fLow, fHigh);
            f2 = Math.Clamp(1000.0, fLow, fHigh);
            f3 = Math.Clamp(3500.0, fLow, fHigh);
        }

        int probeLength = Math.Max(8192, (int)(sampleRate * 0.45));
        float[] probeSignal = new float[probeLength];
        int fadeSamples = Math.Max(256, probeLength / 10);
        for (int i = 0; i < probeLength; i++)
        {
            double t = (double)i / sampleRate;
            double env = 1.0;
            if (i < fadeSamples) env = 0.5 * (1.0 - Math.Cos(Math.PI * i / fadeSamples));
            else if (i > probeLength - fadeSamples) env = 0.5 * (1.0 - Math.Cos(Math.PI * (probeLength - 1 - i) / fadeSamples));

            double wave = 0.35 * Math.Sin(2.0 * Math.PI * f1 * t)
                        + 0.35 * Math.Sin(2.0 * Math.PI * f2 * t)
                        + 0.30 * Math.Sin(2.0 * Math.PI * f3 * t);
            probeSignal[i] = (float)(targetPeakAmp * env * wave);
        }

        var signal = new AudioPlaybackSignal(probeSignal, sampleRate, 32, PlaybackChannel.Left, false);
        var request = new AudioSessionRequest(
            Backend: AudioBackend.PortAudioMac,
            SampleRate: sampleRate,
            BitsPerSample: 32,
            Routing: new AudioCaptureRouting(req.MicChannel, req.LoopbackChannel),
            WaveInputDeviceNumber: req.InputDeviceId,
            WaveOutputDeviceNumber: req.OutputDeviceId,
            PlaybackChannel: (PlaybackChannel)req.OutputChannel,
            ExpectedCaptureSamples: probeLength + (sampleRate / 4)
        );

        var backend = new MacAudioBackend();
        await using var session = await backend.OpenDuplexAsync(request, signal, ct);
        var cap = await session.PlayAndCaptureAsync(sampleRate / 4, ct);

        bool hasLoopback = cap.Channels.Length > 1 &&
                           request.Routing.LoopbackChannel != null &&
                           request.Routing.LoopbackChannel.Value >= 0 &&
                           request.Routing.LoopbackChannel.Value != request.Routing.MicrophoneChannel;
        float[] micSamples = cap.Channels[Math.Clamp(request.Routing.MicrophoneChannel, 0, cap.Channels.Length - 1)];
        float[]? loopSamples = hasLoopback
            ? cap.Channels[Math.Clamp(request.Routing.LoopbackChannel!.Value, 0, cap.Channels.Length - 1)]
            : null;

        double micPeakDbfs = ComputePeakDbfs(micSamples);
        double micRmsDbfs = ComputeRmsDbfs(micSamples);
        double? loopbackPeakDbfs = hasLoopback ? ComputePeakDbfs(loopSamples) : null;
        double? loopbackRmsDbfs = hasLoopback ? ComputeRmsDbfs(loopSamples) : null;

        bool clippingDetected = (cap.Anomalies & AudioCaptureAnomalies.SignalClipping) != 0 ||
                                micPeakDbfs >= -0.3 ||
                                (loopbackPeakDbfs.HasValue && loopbackPeakDbfs.Value >= -0.3);

        string status = "ok";
        string message = "Nível ideal para medição (Headroom seguro e boa relação sinal-ruído).";
        if (clippingDetected)
        {
            status = "clip";
            message = "CLIPPING DETECTADO! Reduza o ganho da interface de áudio antes de medir.";
        }
        else if (micPeakDbfs >= -3.0 || (loopbackPeakDbfs.HasValue && loopbackPeakDbfs.Value >= -3.0))
        {
            status = "hot";
            message = "Nível alto (próximo de 0 dBFS). Recomendado reduzir 3 a 6 dB no ganho.";
        }
        else if (micPeakDbfs < -50.0)
        {
            status = "low";
            message = "Sinal do microfone muito baixo (< -50 dBFS). Aumente o volume ou ganho do pré.";
        }
        else if (hasLoopback && loopbackPeakDbfs.HasValue && loopbackPeakDbfs.Value < -45.0)
        {
            status = "low";
            message = "Loopback muito fraco (< -45 dBFS). Verifique o cabo entre Saída 2 e Entrada 2.";
        }

        return Results.Ok(new
        {
            micPeakDbfs,
            micRmsDbfs,
            loopbackPeakDbfs,
            loopbackRmsDbfs,
            hasLoopback,
            clippingDetected,
            status,
            message
        });
    }
    catch (Exception ex)
    {
        return Results.Problem(ex.Message);
    }
});

app.MapPost("/api/measure/simulate-car", ([FromBody] SimulateCarRequest? req) =>
{
    int sr = req?.SampleRate is > 0 ? req.SampleRate : 48000;
    bool rhd = req?.RightHandDrive ?? false;
    List<MeasurementDisplayDto> suite = MeasurementSessionStore.GenerateAutomotiveSuite(sr, rhd);
    return Results.Ok(new { success = true, isSyntheticDemo = true, measurements = suite });
});

app.MapGet("/api/measure/sessions", () =>
{
    var list = MeasurementSessionStore.GetAll()
        .Select(r => MeasurementSessionStore.BuildDisplayDto(r))
        .ToList();
    return Results.Ok(list);
});

app.Run("http://127.0.0.1:5050");

public class MeasureRequest
{
    public string? Name { get; set; }
    public string? SuggestedRole { get; set; }
    public string? SuggestedSide { get; set; }
    public string? SuggestedZone { get; set; }
    public int SweepLength { get; set; } = 262144;
    public int SweepCount { get; set; } = 1;
    public double SweepLevelDbfs { get; set; } = -12.0;
    public double LowFrequencyHz { get; set; } = 20;
    public double HighFrequencyHz { get; set; } = 20000;
    public string ProtectiveHpfKind { get; set; } = "Off";
    public double ProtectiveHpfFreqHz { get; set; } = 80;
    public int ProtectiveHpfSlope { get; set; } = 24;

    public int InputDeviceId { get; set; } = -1;
    public int OutputDeviceId { get; set; } = -1;
    public int MicChannel { get; set; } = 0;
    public int? LoopbackChannel { get; set; } = 1;
    public int OutputChannel { get; set; } = 0;
    public int SampleRate { get; set; } = 48000;
    public int SmoothingInverseOctaves { get; set; } = 6;
    public double FdwCycles { get; set; } = 15.0;
}

public class SimulateCarRequest
{
    public int SampleRate { get; set; } = 48000;
    public bool RightHandDrive { get; set; } = false;
}
