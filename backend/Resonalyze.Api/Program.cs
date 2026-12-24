using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Resonalyze.Dsp;
using Resonalyze.Audio;
using Resonalyze.Audio.Mac;
using Resonalyze;
using Resonalyze.Api;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Synthetic;
using Resonalyze.Tuning.Quality;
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
        // Only the app itself: with a provider key stored, any open web page could otherwise spend it.
        policy => policy.SetIsOriginAllowed(origin => Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri) &&
                            uri.Host is "localhost" or "127.0.0.1" or "tauri.localhost")
                        .AllowAnyHeader()
                        .AllowAnyMethod());
});

builder.Services.AddControllers();

// Projects live in Projects:Root, or in ~/Documents/SonalyzeSmartTune/Projetos when it is blank; the directory is created
// on the first save.
builder.Services.AddSingleton(new ProjectRepository(
    ProjectRepository.ResolveRootDirectory(builder.Configuration["Projects:Root"])));
builder.Services.AddApiJson();
builder.Services.AddSingleton<WizardSessionState>();
builder.Services.AddSingleton<CopilotComparisonRegistry>();
builder.Services.AddSingleton<ICopilotProviderRegistry>(_ => CopilotProviderRegistry.Default);

// The native capture over the real audio backend; the tests hand the service a fake one instead (Req. 26.1). The probe
// reads the host's device table so the capture can refuse a device or a channel that does not exist BEFORE the sweep.
builder.Services.AddSingleton<IAudioBackend, MacAudioBackend>();
builder.Services.AddSingleton<IAudioDeviceProbe, PortAudioDeviceProbe>();
builder.Services.AddSingleton<NativeCaptureService>();
builder.Services.AddSingleton<IRewBridgeFactory, RewBridgeFactory>();

try { PortAudioSharp.PortAudio.Initialize(); } catch { }
var app = builder.Build();
app.UseCors("AllowFrontend");
app.MapControllers();
app.MapProfileEndpoints();
app.MapProjectEndpoints();
app.MapAnalysisEndpoints();
app.MapImportEndpoints();
app.MapQualityEndpoints();
app.MapMmmEndpoints();
app.MapPerceptualEndpoints();
app.MapFingerprintEndpoints();
app.MapWizardEndpoints();
app.MapCrossoverEndpoints();
app.MapSolveEndpoints();
app.MapSheetEndpoints();
app.MapVerifyEndpoints();
app.MapVerificationRoundEndpoints();
app.MapTargetEndpoints();
app.MapDiagnosisEndpoints();
app.MapFineTuneEndpoints();
app.MapEnvelopeEndpoints();
app.MapProductEqEndpoints();
app.MapMeasureEndpoints();
app.MapRewEndpoints();
app.MapRefinementEndpoints();
app.MapCopilotEndpoints();
app.MapDspExportEndpoints();
app.MapPythonReviewEndpoints();
app.MapGuidedDecisionEndpoints();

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

app.MapPost("/api/measure/check-level", async (MeasureRequest req, CancellationToken ct) =>
{
    try
    {
        int inputDevice = req.InputDeviceId >= 0 ? req.InputDeviceId : PortAudioSharp.PortAudio.DefaultInputDevice;
        var inInfo = PortAudioSharp.PortAudio.GetDeviceInfo(inputDevice);
        int sampleRate = req.SampleRate > 0 ? req.SampleRate : (int)inInfo.defaultSampleRate;
        if (sampleRate <= 0) sampleRate = 48000;

        double sweepLevelDbfs = double.IsFinite(req.SweepLevelDbfs) && req.SweepLevelDbfs <= 0.0
            ? Math.Clamp(req.SweepLevelDbfs, -48.0, 0.0)
            : ExponentialSineSweep.DefaultPlaybackLevelDbfs;

        double fLow = req.LowFrequencyHz > 0 ? req.LowFrequencyHz : 20.0;
        if (!string.IsNullOrEmpty(req.ProtectiveHpfKind) && req.ProtectiveHpfKind != "Off" && req.ProtectiveHpfFreqHz > fLow)
        {
            fLow = req.ProtectiveHpfFreqHz;
        }
        if (string.Equals(req.SuggestedRole, "Tweeter", StringComparison.OrdinalIgnoreCase) && fLow < 1000.0)
        {
            fLow = 1000.0;
        }
        double fHigh = Math.Max(fLow * 2.0, req.HighFrequencyHz > 0 ? req.HighFrequencyHz : 20000.0);

        // Use a real fast Exponential Sine Sweep (0.75s) at the exact configured dBFS level (e.g. 0 dBFS = 1.0 peak)
        // so the speaker's passband receives 100% of the configured sweep amplitude, matching REW's Check Levels.
        const double probeDurationSeconds = 0.75;
        using var probeSweep = new ExponentialSineSweep();
        probeSweep.FillData(fLow, fHigh, probeDurationSeconds, 24, sampleRate, sweepLevelDbfs);
        float[] probeSignal = probeSweep.SweepData;
        int probeLength = probeSignal.Length;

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

app.MapPost("/api/measure/simulate-car", ([FromBody] SimulateCarRequest? req, WizardSessionState state) =>
{
    int sr = req?.SampleRate is > 0 ? req.SampleRate : 48000;
    bool rhd = req?.RightHandDrive ?? false;
    if (req?.Variant == SyntheticSuiteVariant.StegTrunkCar)
    {
        var demo = MeasurementSessionStore.CreateTrunkRound(sr, rhd, includePassenger: req.IncludePassenger);
        if (!state.TryInstallTrunkRound(demo)) return Results.Conflict("Abra um projeto novo para carregar o carro sintético.");
        return Results.Ok(new { success = true, isSyntheticDemo = true, roundId = demo.Round.Id,
            configVersionId = demo.Baseline.Id, measurements = demo.Captures.Select(c => MeasurementSessionStore.BuildDisplayDto(c.Record)) });
    }
    List<MeasurementDisplayDto> suite = MeasurementSessionStore.GenerateAutomotiveSuite(sr, rhd);
    return Results.Ok(new { success = true, isSyntheticDemo = true, measurements = suite });
});

// /api/measure/sessions and /api/analysis/curves were registered with the other endpoint modules above (Req. 5.9, 5.13).

app.Run("http://127.0.0.1:5050");

public class MeasureRequest
{
    public string? Name { get; set; }
    public string? SuggestedRole { get; set; }
    public string? SuggestedSide { get; set; }
    public string? SuggestedZone { get; set; }
    public int SweepLength { get; set; } = 262144;
    public int SweepCount { get; set; } = 1;
    public double SweepLevelDbfs { get; set; } = 0.0;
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

    /// <summary>The channel the capture belongs to, e.g. "sub" (Req. 8.1, field <c>Canal</c>).</summary>
    public string? Canal { get; set; }

    /// <summary>The microphone point of the capture, e.g. "p5" (field <c>Ponto</c>).</summary>
    public string? Ponto { get; set; }

    /// <summary>The round of the capture, e.g. "r1" (field <c>Rodada</c>).</summary>
    public string? Rodada { get; set; }

    /// <summary>
    /// What the capture is of: an acoustic path (the default) or a verification sum — the channels playing together
    /// (Req. 23.1). A sum is identified by <see cref="Soma"/> and <see cref="Membros"/>, and is stored with the kind the
    /// verification reads.
    /// </summary>
    public CaptureKind Kind { get; set; } = CaptureKind.Acoustic;

    /// <summary>The predefined sum a verification capture measured, e.g. "System"; null for a channel or group by id.</summary>
    public SumKind? Soma { get; set; }

    /// <summary>The channels that played together in a verification sum, e.g. ["sub", "mb-l"].</summary>
    public string[]? Membros { get; set; }

    /// <summary>The group a sum by id belongs to, when it is not one of the four predefined sums.</summary>
    public string? Grupo { get; set; }
}

public class SimulateCarRequest
{
    public SyntheticSuiteVariant Variant { get; set; }
    public bool IncludePassenger { get; set; }
    public int SampleRate { get; set; } = 48000;
    public bool RightHandDrive { get; set; } = false;
}
