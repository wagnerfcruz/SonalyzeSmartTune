using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Audio;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The capture's refusals and its level aggregation (Req. 8.1, 10.3), through the real entry points: the capture service
/// over the <see cref="FakeAudioBackend"/> and the <c>POST /api/measure</c> handler called directly, without a server.
/// </summary>
/// <remarks>
/// Every case here is a defect the audit confirmed on the base: a channel the interface does not have was served by
/// physical input 0, the levels were read from the last repetition alone, a stream was left open when the sweep failed,
/// and a wizard capture was stored without checking the round's rate or whether the project had changed meanwhile.
/// </remarks>
[Collection(CaptureCollection.Name)]
public sealed class Onda3CaptureRegressionTests
{
    private const int SampleRate = 48_000;

    private static NativeCaptureRequest Request(int mic = 0, int? loopback = 1, int sampleRate = SampleRate) => new(
        InputDeviceId: 0,
        OutputDeviceId: 0,
        MicrophoneChannel: mic,
        LoopbackChannel: loopback,
        OutputChannel: 0,
        SampleRate: sampleRate,
        SweepLength: sampleRate,
        SweepCount: 1,
        SweepLevelDbfs: 0.0,
        LowFrequencyHz: 100.0,
        HighFrequencyHz: 8_000.0,
        Name: "regressão",
        ChannelId: "sub",
        PointId: "p5",
        RoundId: "r1");

    [Fact]
    public async Task AChannelTheInterfaceDoesNotHave_IsRefusedBeforeTheSweep()
    {
        // The mandatory case of the audit: a two-input interface, the microphone on input 1 and the loopback asked for on
        // input 3. The old capture copied physical input 0 into the missing slot and swept anyway.
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        CaptureException refusal = await Assert.ThrowsAsync<CaptureException>(
            () => service.CaptureAsync(Request(mic: 0, loopback: 2), CancellationToken.None));

        Assert.Equal(CaptureException.InvalidInputCode, refusal.Code);
        Assert.Equal(StatusCodes.Status400BadRequest, refusal.StatusCode);
        Assert.Contains("Interface de teste", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("2 entrada(s)", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("loopback na entrada 3", refusal.Message, StringComparison.Ordinal);

        // Nothing was played: the refusal happens before the hardware is touched.
        Assert.Empty(backend.Runs);
        Assert.Null(backend.LastRequest);
    }

    [Fact]
    public async Task TheSecondInputAsLoopback_StaysValid()
    {
        // The control of the same case: input 2 exists, so the capture runs and asks the device for exactly that routing.
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        NativeCaptureResult result = await service.CaptureAsync(Request(mic: 0, loopback: 1), CancellationToken.None);

        Assert.True(result.HasLoopbackReference);
        Assert.NotEmpty(result.ImpulseResponse);
        Assert.NotNull(backend.LastRequest);
        Assert.Equal(0, backend.LastRequest!.Routing.MicrophoneChannel);
        Assert.Equal(1, backend.LastRequest.Routing.LoopbackChannel);
    }

    [Fact]
    public async Task ADeviceTheHostDoesNotHave_IsRefusedWithItsOwnReason()
    {
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        CaptureException refusal = await Assert.ThrowsAsync<CaptureException>(
            () => service.CaptureAsync(Request() with { InputDeviceId = 7 }, CancellationToken.None));

        Assert.Equal(CaptureException.InvalidInputCode, refusal.Code);
        Assert.Contains("dispositivo de entrada 7 não existe", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(backend.Runs);
    }

    [Fact]
    public async Task ThePeaksAreAggregatedOverEveryRepetition()
    {
        // Two sweeps, one at −0,05 dBFS and one at −18 dBFS, with no clipping flag from the hardware. Reading only the last
        // repetition reported the quiet one and passed a capture that clipped.
        var backend = new FakeAudioBackend().WithRuns(
            new FakeCaptureSpec(MicPeakDbfs: -0.05, LoopbackPeakDbfs: -0.05),
            new FakeCaptureSpec(MicPeakDbfs: -18.0, LoopbackPeakDbfs: -18.0));
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        NativeCaptureResult result = await service.CaptureAsync(
            Request() with { SweepCount = 2 }, CancellationToken.None);

        Assert.Equal(2, backend.Runs.Count);
        Assert.True(result.ClippingDetected);
        Assert.True(result.MicPeakDbfs >= QualityGates.ClippingCeilingDbfs);
        Assert.Contains(result.Warnings, warning => warning.Contains("Clipping", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AStrongLoopbackPeakInTheFirstRepetition_StillFailsTheCapture()
    {
        // The same aggregation, on the other channel: the microphone is quiet in both runs and the loopback only clips in
        // the first one.
        var backend = new FakeAudioBackend().WithRuns(
            new FakeCaptureSpec(MicPeakDbfs: -18.0, LoopbackPeakDbfs: -0.05),
            new FakeCaptureSpec(MicPeakDbfs: -18.0, LoopbackPeakDbfs: -18.0));
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        NativeCaptureResult result = await service.CaptureAsync(
            Request() with { SweepCount = 2 }, CancellationToken.None);

        Assert.True(result.ClippingDetected);
        Assert.True(result.LoopbackPeakDbfs >= QualityGates.ClippingCeilingDbfs);
        Assert.True(result.MicPeakDbfs < QualityGates.ClippingCeilingDbfs);
    }

    [Fact]
    public async Task AQuietCapture_IsNotReportedAsClipped()
    {
        // The control: the same two repetitions, both below the ceiling, must not be clipped.
        var backend = new FakeAudioBackend().WithRuns(
            new FakeCaptureSpec(MicPeakDbfs: -18.0, LoopbackPeakDbfs: -18.0),
            new FakeCaptureSpec(MicPeakDbfs: -24.0, LoopbackPeakDbfs: -24.0));
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        NativeCaptureResult result = await service.CaptureAsync(
            Request() with { SweepCount = 2 }, CancellationToken.None);

        Assert.False(result.ClippingDetected);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("Clipping", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACancelledCapture_ReleasesTheDeviceForTheNextOne()
    {
        // The client cancels mid-sweep: the cancellation propagates untouched, the gate is released, and the next capture
        // starts. The old path left the stream open and the gate held.
        var backend = new GatedAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());
        using var cancellation = new CancellationTokenSource();

        Task<NativeCaptureResult> first = service.CaptureAsync(Request(), cancellation.Token);
        await backend.WaitForSweepAsync();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(NativeCaptureService.IsBusy);

        backend.Release();
        NativeCaptureResult second = await service.CaptureAsync(Request(), CancellationToken.None);
        Assert.NotEmpty(second.ImpulseResponse);
    }

    [Fact]
    public async Task AHardwareFailure_ReleasesTheDeviceAndCarriesItsOwnCode()
    {
        var backend = new GatedAudioBackend { FailWith = new InvalidOperationException("o driver parou") };
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        Task<NativeCaptureResult> pending = service.CaptureAsync(Request(), CancellationToken.None);
        await backend.WaitForSweepAsync();
        backend.Release();

        CaptureException failure = await Assert.ThrowsAsync<CaptureException>(() => pending);

        Assert.Equal(CaptureException.HardwareCode, failure.Code);
        Assert.Equal(StatusCodes.Status502BadGateway, failure.StatusCode);
        Assert.Contains("o driver parou", failure.Message, StringComparison.Ordinal);
        Assert.False(NativeCaptureService.IsBusy);

        // The next capture can start: the failure did not leave the gate held.
        backend.FailWith = null;
        NativeCaptureResult next = await service.CaptureAsync(Request(), CancellationToken.None);
        Assert.NotEmpty(next.ImpulseResponse);
    }

    [Fact]
    public async Task ASecondCaptureWhileOneRuns_IsRefusedAsBusy()
    {
        var backend = new GatedAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        Task<NativeCaptureResult> first = service.CaptureAsync(Request(), CancellationToken.None);
        await backend.WaitForSweepAsync();

        CaptureException busy = await Assert.ThrowsAsync<CaptureException>(
            () => service.CaptureAsync(Request(), CancellationToken.None));
        Assert.Equal(CaptureException.BusyCode, busy.Code);
        Assert.Equal(StatusCodes.Status409Conflict, busy.StatusCode);

        backend.Release();
        await first;
    }

    [Fact]
    public async Task TheMeasureEndpoint_AnswersARefusedChannelWithAProblemAndACode()
    {
        var state = ProjectState(roundRateHz: SampleRate);
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        IResult result = await MeasureEndpoints.Measure(
            MeasureRequestFor(loopback: 2), CancellationToken.None, service, state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(CaptureException.InvalidInputCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Contains("2 entrada(s)", problem.ProblemDetails.Detail!, StringComparison.Ordinal);
        Assert.Empty(backend.Runs);
        Assert.Empty(state.GetSnapshot().Captures);
    }

    [Fact]
    public async Task TheMeasureEndpoint_RefusesACaptureAtAnotherRateThanTheRound()
    {
        // A round declared at 48 kHz cannot receive a capture taken at 44,1 kHz: every delay and filter of the round is
        // stated at the round's own rate. The refusal happens before the sweep and nothing is stored.
        var state = ProjectState(roundRateHz: SampleRate);
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        IResult result = await MeasureEndpoints.Measure(
            MeasureRequestFor(sampleRate: 44_100), CancellationToken.None, service, state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(CaptureException.InvalidInputCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Contains($"{PtBr.Number(SampleRate, 0)} Hz", problem.ProblemDetails.Detail!, StringComparison.Ordinal);
        Assert.Contains($"{PtBr.Number(44_100, 0)} Hz", problem.ProblemDetails.Detail!, StringComparison.Ordinal);
        Assert.Empty(backend.Runs);
        Assert.Empty(state.GetSnapshot().Captures);
    }

    [Fact]
    public async Task TheMeasureEndpoint_StoresAWizardCaptureInItsRound()
    {
        // The control of the two refusals above: the same request at the round's rate is captured and committed.
        var state = ProjectState(roundRateHz: SampleRate);
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        IResult result = await MeasureEndpoints.Measure(
            MeasureRequestFor(), CancellationToken.None, service, state);

        Assert.IsType<Ok<MeasurementDisplayDto>>(result);
        StoredMeasurementRecord stored = Assert.Single(state.GetSnapshot().Captures);
        Assert.Equal("sub", stored.ChannelId);
        Assert.Equal("p5", stored.PointId);
        Assert.Equal("r1", stored.RoundId);
    }

    [Fact]
    public async Task TheMeasureEndpoint_DoesNotStoreIntoAProjectThatChangedDuringTheSweep()
    {
        // The project is replaced while the sweep runs: the capture was resolved against the old round and channel, so it
        // must not be committed into the new project.
        var state = ProjectState(roundRateHz: SampleRate);
        var backend = new GatedAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        Task<IResult> pending = MeasureEndpoints.Measure(
            MeasureRequestFor(), CancellationToken.None, service, state);
        await backend.WaitForSweepAsync();

        // A new topology replaces the channel instances the capture was resolved against.
        state.SetCarSetup(new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[]
        {
            new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null)
        })));
        backend.Release();

        IResult result = await pending;
        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        Assert.Equal(MeasureEndpoints.DestinationChangedCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Empty(state.GetSnapshot().Captures);
    }

    [Fact]
    public async Task AStandaloneMeasurement_IsStillStoredWithoutAProject()
    {
        // A request naming no channel, point or round is the standalone measurement the app always had: it is captured and
        // kept in the session, not bound to any round.
        var state = ProjectState(roundRateHz: SampleRate);
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        MeasureRequest request = MeasureRequestFor();
        request.Canal = null;
        request.Ponto = null;
        request.Rodada = null;
        IResult result = await MeasureEndpoints.Measure(request, CancellationToken.None, service, state);

        var ok = Assert.IsType<Ok<MeasurementDisplayDto>>(result);
        // A standalone measurement is kept in the session store the app always had, not in the project.
        StoredMeasurementRecord stored = Assert.IsType<StoredMeasurementRecord>(
            MeasurementSessionStore.TryGet(ok.Value!.Id));
        Assert.Null(stored.ChannelId);
        Assert.Null(stored.RoundId);
        Assert.Empty(state.GetSnapshot().Captures);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("pt-BR")]
    public async Task TheWarningNumbers_UseTheProjectCulture(string cultureName)
    {
        // The warnings are read by the user, so their numbers are formatted by the project's own helper and not by the
        // host's culture: the same capture says "−60,4 dBFS" under en-US and under pt-BR.
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var backend = new FakeAudioBackend(new FakeCaptureSpec(MicPeakDbfs: -60.4, LoopbackPeakDbfs: -12.0));
            var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

            NativeCaptureResult result = await service.CaptureAsync(Request(), CancellationToken.None);

            Assert.Contains(result.Warnings, warning => warning.Contains("-60,4 dBFS", StringComparison.Ordinal));
            Assert.DoesNotContain(result.Warnings, warning => warning.Contains("-60.4 dBFS", StringComparison.Ordinal));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static MeasureRequest MeasureRequestFor(
        int mic = 0, int? loopback = 1, int sampleRate = SampleRate) => new()
    {
        InputDeviceId = 0,
        OutputDeviceId = 0,
        MicChannel = mic,
        LoopbackChannel = loopback,
        OutputChannel = 0,
        SampleRate = sampleRate,
        SweepLength = sampleRate,
        SweepCount = 1,
        SweepLevelDbfs = 0.0,
        LowFrequencyHz = 100.0,
        HighFrequencyHz = 8_000.0,
        Name = "regressão",
        Canal = "sub",
        Ponto = "p5",
        Rodada = "r1"
    };

    /// <summary>A project with one subwoofer channel and one round at <paramref name="roundRateHz"/>.</summary>
    private static WizardSessionState ProjectState(int roundRateHz)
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
        state.AddRound(new RoundDocument("r1", "v0", roundRateHz, CaptureSource.Native, DateTimeOffset.UtcNow));
        return state;
    }

    /// <summary>
    /// A backend whose sweep waits for the test: it is what lets a case hold a capture in flight, to cancel it, to fail it
    /// or to change the project underneath it.
    /// </summary>
    private sealed class GatedAudioBackend : IAudioBackend
    {
        private readonly TaskCompletionSource sweepStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>When set, the sweep throws this instead of returning a capture.</summary>
        public Exception? FailWith { get; set; }

        public AudioBackendDescriptor Descriptor { get; } = new(
            AudioBackend.PortAudioMac,
            "Backend de áudio falso com portão",
            AudioBackendCapabilities.MultiChannelInput | AudioBackendCapabilities.PersistentSession);

        public Task WaitForSweepAsync() => sweepStarted.Task;

        public void Release() => release.TrySetResult();

        public ValueTask<IAudioDuplexSession> OpenDuplexAsync(
            AudioSessionRequest request,
            AudioPlaybackSignal signal,
            CancellationToken cancellationToken) =>
            new(new GatedSession(this, request, signal));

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
                if (owner.FailWith is { } failure)
                {
                    throw failure;
                }

                // The same synthesized capture the plain fake hands up, so the rest of the path is the real one.
                var backend = new FakeAudioBackend();
                await using IAudioDuplexSession inner = await backend
                    .OpenDuplexAsync(request, signal, cancellationToken)
                    .ConfigureAwait(false);
                AudioCaptureResult result = await inner
                    .PlayAndCaptureAsync(captureTailSamples, cancellationToken)
                    .ConfigureAwait(false);
                InputLevelsAvailable?.Invoke(new AudioInputLevels(
                    new AudioChannelLevel(-6.0, -12.0, false),
                    new AudioChannelLevel(-6.0, -12.0, false)));
                return result;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
