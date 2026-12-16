using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Audio;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The stereo playback selection and the fingerprint's busy refusal (Req. 8.1), through the real entry points: the capture
/// service over the <see cref="FakeAudioBackend"/> and the two handlers called directly, without a server.
/// </summary>
/// <remarks>
/// Both defects the revalidation confirmed on <c>e49f627</c>. The capture validated the playback channel against the
/// interface's ANNOUNCED output count while the stream opens a smaller one, and it refused <see cref="PlaybackChannel.DualStereo"/>
/// (<c>-1</c>) outright — the value <c>App.tsx</c> uses by default — so a stereo interface could not sweep at all. And
/// <c>POST /api/fingerprint/measure</c> still caught the audio layer's old <c>InvalidOperationException("CAPTURE_BUSY")</c>
/// while the capture service had long since started throwing <see cref="CaptureException"/>, so a fingerprint measured
/// during another sweep came back as a 502 hardware failure instead of the busy refusal.
/// </remarks>
[Collection(CaptureCollection.Name)]
public sealed class Onda3RevalidationCaptureTests
{
    private const int SampleRate = 48_000;

    private static NativeCaptureRequest Request(int mic = 0, int? loopback = 1, int outputChannel = 0) => new(
        InputDeviceId: 0,
        OutputDeviceId: 0,
        MicrophoneChannel: mic,
        LoopbackChannel: loopback,
        OutputChannel: outputChannel,
        SampleRate: SampleRate,
        SweepLength: SampleRate,
        SweepCount: 1,
        SweepLevelDbfs: 0.0,
        LowFrequencyHz: 100.0,
        HighFrequencyHz: 8_000.0,
        Name: "revalidação",
        ChannelId: "sub",
        PointId: "p5",
        RoundId: "r1");

    [Fact]
    public async Task TheDualStereoSelection_IsAcceptedAndReachesTheStream()
    {
        // -1 is the app's own default ("Saída 1 do carro + Saída 2 do loopback"). It used to be refused as a negative
        // channel index before the sweep, so a stereo interface could not measure at all.
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        NativeCaptureResult result = await service.CaptureAsync(
            Request(outputChannel: (int)PlaybackChannel.DualStereo), CancellationToken.None);

        Assert.NotEmpty(result.ImpulseResponse);

        // The selection reaches the audio layer unchanged, and the stereo device really opens both of its outputs.
        Assert.NotNull(backend.LastRequest);
        Assert.Equal(PlaybackChannel.DualStereo, backend.LastRequest!.PlaybackChannel);
        Assert.Equal(2, AudioStreamLimits.OpenedOutputChannels(backend.LastRequest.PlaybackChannel, outputs: 2));
    }

    [Fact]
    public async Task AnExplicitFirstOutput_IsStillAccepted()
    {
        // The control: output 1 named explicitly keeps working, and it opens exactly one channel.
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        await service.CaptureAsync(Request(outputChannel: 0), CancellationToken.None);

        Assert.NotNull(backend.LastRequest);
        Assert.Equal((PlaybackChannel)0, backend.LastRequest!.PlaybackChannel);
        // The stream always opens at least the stereo pair; output 1 is simply the channel the sample goes to.
        Assert.Equal(2, AudioStreamLimits.OpenedOutputChannels(backend.LastRequest.PlaybackChannel, outputs: 2));
    }

    [Fact]
    public async Task AnOutputBeyondWhatTheStreamOpens_IsRefusedBeforeTheSweep()
    {
        // The interface announces 12 outputs but the stream opens 8: index 8 does not exist in the stream that is really
        // opened, so it is refused before the sweep instead of falling back to the stereo pair.
        var backend = new FakeAudioBackend();
        var probe = new FakeAudioDeviceProbe().With(0, "Interface de 12 saídas", inputs: 2, outputs: 12);
        var service = new NativeCaptureService(backend, probe);

        CaptureException refusal = await Assert.ThrowsAsync<CaptureException>(
            () => service.CaptureAsync(Request(outputChannel: 8), CancellationToken.None));

        Assert.Equal(CaptureException.InvalidInputCode, refusal.Code);
        Assert.Equal(StatusCodes.Status400BadRequest, refusal.StatusCode);
        Assert.Contains("8 saída(s)", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("saída 9", refusal.Message, StringComparison.Ordinal);

        // Nothing was played: the refusal is not a fallback to the stereo pair.
        Assert.Empty(backend.Runs);
        Assert.Null(backend.LastRequest);
    }

    [Fact]
    public async Task AnOutputInsideTheOpenedStream_IsStillAccepted()
    {
        // The control of the case above: the seventh output exists in the eight-channel stream and is captured.
        var backend = new FakeAudioBackend();
        var probe = new FakeAudioDeviceProbe().With(0, "Interface de 12 saídas", inputs: 2, outputs: 12);
        var service = new NativeCaptureService(backend, probe);

        await service.CaptureAsync(Request(outputChannel: 7), CancellationToken.None);

        Assert.NotNull(backend.LastRequest);
        Assert.Equal((PlaybackChannel)7, backend.LastRequest!.PlaybackChannel);
        Assert.Equal(8, AudioStreamLimits.OpenedOutputChannels(backend.LastRequest.PlaybackChannel, outputs: 12));
    }

    [Fact]
    public async Task AChannelTheInterfaceDoesNotHave_IsStillRefusedBeforeTheSweep()
    {
        // The correction of the first round stays: the stereo selection being valid does not make a missing input exist.
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        CaptureException refusal = await Assert.ThrowsAsync<CaptureException>(
            () => service.CaptureAsync(Request(mic: 0, loopback: 2), CancellationToken.None));

        Assert.Equal(CaptureException.InvalidInputCode, refusal.Code);
        Assert.Contains("2 entrada(s)", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(backend.Runs);
    }

    [Fact]
    public async Task AnInterfaceWithNoOutputAtAll_CarriesNoSelection()
    {
        // O item 4: uma interface que não anuncia nenhuma saída não carrega seleção nenhuma. Antes, `outputs <= 0` era
        // aceito por qualquer seleção negativa e a captura seguia até o stream, onde não havia onde tocar.
        Assert.False(AudioStreamLimits.CarriesOutput((int)PlaybackChannel.DualStereo, outputs: 0));
        Assert.False(AudioStreamLimits.CarriesOutput(0, outputs: 0));
        Assert.False(AudioStreamLimits.CarriesOutput((int)PlaybackChannel.DualStereo, outputs: -1));

        var backend = new FakeAudioBackend();
        var probe = new FakeAudioDeviceProbe().With(0, "Interface sem saída", inputs: 2, outputs: 0);
        var service = new NativeCaptureService(backend, probe);

        CaptureException refusal = await Assert.ThrowsAsync<CaptureException>(
            () => service.CaptureAsync(
                Request(outputChannel: (int)PlaybackChannel.DualStereo), CancellationToken.None));

        Assert.Equal(CaptureException.InvalidInputCode, refusal.Code);
        Assert.Contains("nenhuma saída", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(backend.Runs);
    }

    [Fact]
    public async Task ANegativeSelectionOtherThanTheDualStereo_IsRefusedBeforeTheSweep()
    {
        // -2 não é uma seleção que o backend saiba resolver: o antigo `outputChannel < 0` lia toda seleção negativa como
        // "o backend decide" e deixava passar, então a amostra não saía em lugar nenhum.
        Assert.False(AudioStreamLimits.CarriesOutput(-2, outputs: 2));
        Assert.True(AudioStreamLimits.CarriesOutput((int)PlaybackChannel.DualStereo, outputs: 2));

        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        CaptureException refusal = await Assert.ThrowsAsync<CaptureException>(
            () => service.CaptureAsync(Request(outputChannel: -2), CancellationToken.None));

        Assert.Equal(CaptureException.InvalidInputCode, refusal.Code);
        Assert.Contains("não é uma seleção de reprodução conhecida", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(backend.Runs);
        Assert.Null(backend.LastRequest);
    }

    [Fact]
    public async Task TheMeasureEndpoint_AcceptsTheDualStereoSelection()
    {
        // The same case through POST /api/measure, which is where App.tsx's default selection arrives.
        WizardSessionState state = ProjectState();
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        MeasureRequest request = MeasureRequestFor();
        request.OutputChannel = (int)PlaybackChannel.DualStereo;
        IResult result = await MeasureEndpoints.Measure(request, CancellationToken.None, service, state);

        Assert.IsType<Ok<MeasurementDisplayDto>>(result);
        Assert.Single(state.GetSnapshot().Captures);
    }

    [Fact]
    public async Task AFingerprintMeasuredDuringAnotherSweep_IsRefusedAsBusy()
    {
        // A sweep is in flight; the fingerprint endpoint is asked for an electrical capture. It must answer the busy
        // refusal the capture service throws — HTTP 409 with its own code — and start no second capture.
        var backend = new GatedAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());
        WizardSessionState state = ProjectState();

        Task<NativeCaptureResult> inFlight = service.CaptureAsync(Request(), CancellationToken.None);
        await backend.WaitForSweepAsync();

        Results<JsonHttpResult<FingerprintMeasureDto>, ProblemHttpResult> result = await FingerprintEndpoints.Measure(
            new FingerprintMeasureRequest(FingerprintPlan.BypassId), state, service, CancellationToken.None);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        Assert.Equal(CaptureException.BusyCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);

        // The refusal came from the gate, not from a second capture: the fake opened exactly one session.
        Assert.Equal(1, backend.OpenedSessions);

        backend.Release();
        await inFlight;
    }

    [Fact]
    public async Task TheFingerprintCancellation_StaysTheClientsOwnCancellation()
    {
        // The client cancelling is not a busy capture and not a hardware failure: it stays a cancellation.
        var backend = new GatedAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());
        WizardSessionState state = ProjectState();
        using var cancellation = new CancellationTokenSource();

        Task<Results<JsonHttpResult<FingerprintMeasureDto>, ProblemHttpResult>> pending = FingerprintEndpoints.Measure(
            new FingerprintMeasureRequest(FingerprintPlan.BypassId), state, service, cancellation.Token);
        await backend.WaitForSweepAsync();
        cancellation.Cancel();
        backend.Release();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    private static MeasureRequest MeasureRequestFor() => new()
    {
        InputDeviceId = 0,
        OutputDeviceId = 0,
        MicChannel = 0,
        LoopbackChannel = 1,
        OutputChannel = 0,
        SampleRate = SampleRate,
        SweepLength = SampleRate,
        SweepCount = 1,
        SweepLevelDbfs = 0.0,
        LowFrequencyHz = 100.0,
        HighFrequencyHz = 8_000.0,
        Name = "revalidação",
        Canal = "sub",
        Ponto = "p5",
        Rodada = "r1"
    };

    /// <summary>A project with one subwoofer channel and one round at the capture rate.</summary>
    private static WizardSessionState ProjectState()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetCarSetup(new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[]
        {
            new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null)
        })));
        state.AppendConfigVersion(new ConfigVersion("v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, null, null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
            })));
        state.AddRound(new RoundDocument("r1", "v0", SampleRate, CaptureSource.Native, DateTimeOffset.UtcNow));
        return state;
    }

    /// <summary>
    /// A backend whose sweep waits for the test, so a capture can be held in flight while another entry point is called.
    /// </summary>
    private sealed class GatedAudioBackend : IAudioBackend
    {
        private readonly TaskCompletionSource sweepStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public AudioBackendDescriptor Descriptor { get; } = new(
            AudioBackend.PortAudioMac,
            "Backend de áudio falso com portão",
            AudioBackendCapabilities.MultiChannelInput | AudioBackendCapabilities.PersistentSession);

        /// <summary>The sessions opened so far, so a test can prove the refusal started no second capture.</summary>
        public List<CapturedRun> Runs { get; } = [];

        /// <summary>How many duplex sessions were opened, counted when they open rather than when they finish.</summary>
        public int OpenedSessions { get; private set; }

        public Task WaitForSweepAsync() => sweepStarted.Task;

        public void Release() => release.TrySetResult();

        public ValueTask<IAudioDuplexSession> OpenDuplexAsync(
            AudioSessionRequest request,
            AudioPlaybackSignal signal,
            CancellationToken cancellationToken)
        {
            OpenedSessions++;
            return new ValueTask<IAudioDuplexSession>(new GatedSession(this, request, signal));
        }

        public ValueTask<IAudioStreamingSession> OpenStreamingAsync(
            AudioSessionRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("O backend falso não abre sessões de fluxo contínuo.");

        public ValueTask<IAudioPlaybackSession> OpenPlaybackAsync(
            AudioSessionRequest request,
            AudioPlaybackSignal signal,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("O backend falso não abre sessões só de reprodução.");

        public Task WarmUpAsync(AudioSessionRequest request, CancellationToken cancellationToken) => Task.CompletedTask;

        private sealed class GatedSession(
            GatedAudioBackend owner,
            AudioSessionRequest request,
            AudioPlaybackSignal signal) : IAudioDuplexSession
        {
            public event Action<AudioInputLevels>? InputLevelsAvailable;

            public async Task<AudioCaptureResult> PlayAndCaptureAsync(
                int captureTailSamples, CancellationToken cancellationToken)
            {
                owner.sweepStarted.TrySetResult();
                await owner.release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

                var backend = new FakeAudioBackend();
                await using IAudioDuplexSession inner = await backend
                    .OpenDuplexAsync(request, signal, cancellationToken)
                    .ConfigureAwait(false);
                AudioCaptureResult result = await inner
                    .PlayAndCaptureAsync(captureTailSamples, cancellationToken)
                    .ConfigureAwait(false);
                owner.Runs.Add(new CapturedRun(request, signal, result));
                return result;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        /// <summary>One run this backend produced, with what it was asked for.</summary>
        public sealed record CapturedRun(AudioSessionRequest Request, AudioPlaybackSignal Signal, AudioCaptureResult Result);
    }
}