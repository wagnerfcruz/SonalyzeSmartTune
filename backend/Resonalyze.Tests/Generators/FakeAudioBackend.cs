using Resonalyze.Audio;
using Resonalyze.Tuning.Synthetic;

namespace Resonalyze.Tests.Generators;

/// <summary>What the fake backend's loopback and microphone look like for one run.</summary>
/// <param name="ArrivalMs">Flight time of the driver, positive after the loopback's t = 0.</param>
/// <param name="BufferDelaySamples">Latency the loopback shares with the microphone.</param>
/// <param name="Hd2Db">Second harmonic of the driver's non-linearity, dB below the fundamental.</param>
/// <param name="Hd3Db">Third harmonic, dB below the fundamental.</param>
/// <param name="NoiseAmplitude">Peak of the uniform noise added to the microphone.</param>
/// <param name="ClippingLevel">Full-scale ceiling of the microphone; null for none.</param>
/// <param name="LowCutHz">High-pass corner of the driver.</param>
/// <param name="HighCutHz">Low-pass corner of the driver.</param>
public sealed record FakeCaptureSpec(
    double ArrivalMs = 3.0,
    int BufferDelaySamples = 0,
    double Hd2Db = -40.0,
    double Hd3Db = -45.0,
    double NoiseAmplitude = 0.0,
    double? ClippingLevel = null,
    double LowCutHz = 10.0,
    double HighCutHz = 23_000.0);

/// <summary>
/// The Backend_de_Audio_Falso of the design (Req. 26.1): an <see cref="IAudioBackend"/> that synthesizes what a real
/// interface would hand up, with no hardware. The loopback is the played signal delayed by L samples; the microphone is
/// the driver's non-linear response of that signal, delayed by the same L, with optional noise and clipping.
/// </summary>
/// <remarks>
/// It records the request and the signal it was opened with, so a test can assert on what the capture asked the
/// hardware for — the routing, the rate, the expected length — without a device.
/// </remarks>
public sealed class FakeAudioBackend(FakeCaptureSpec? spec = null) : IAudioBackend
{
    private FakeCaptureSpec options = spec ?? new FakeCaptureSpec();

    public AudioBackendDescriptor Descriptor { get; } = new(
        AudioBackend.PortAudioMac,
        "Backend de áudio falso",
        AudioBackendCapabilities.MultiChannelInput | AudioBackendCapabilities.PersistentSession);

    /// <summary>The last request a session was opened with; null until one is.</summary>
    public AudioSessionRequest? LastRequest { get; private set; }

    /// <summary>The last signal a session was opened with.</summary>
    public AudioPlaybackSignal? LastSignal { get; private set; }

    /// <summary>The sessions that were opened, in order.</summary>
    public List<CapturedRun> Runs { get; } = [];

    /// <summary>Replaces the capture options, so one backend serves several cases of a test.</summary>
    public FakeAudioBackend With(FakeCaptureSpec updated)
    {
        options = updated;
        return this;
    }

    public ValueTask<IAudioDuplexSession> OpenDuplexAsync(
        AudioSessionRequest request,
        AudioPlaybackSignal signal,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LastRequest = request;
        LastSignal = signal;
        return new ValueTask<IAudioDuplexSession>(new FakeDuplexSession(this, request, signal));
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

    private sealed class FakeDuplexSession : IAudioDuplexSession
    {
        private readonly FakeAudioBackend owner;
        private readonly AudioSessionRequest request;
        private readonly AudioPlaybackSignal signal;

        public FakeDuplexSession(FakeAudioBackend owner, AudioSessionRequest request, AudioPlaybackSignal signal)
        {
            this.owner = owner;
            this.request = request;
            this.signal = signal;
        }

        public event Action<AudioInputLevels>? InputLevelsAvailable;

        public Task<AudioCaptureResult> PlayAndCaptureAsync(int captureTailSamples, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FakeCaptureSpec spec = owner.options;

            // The played signal and its own inverse filter: the capture deconvolves with the generator's filter, so the
            // fake backend has to hand the microphone the response to THAT sweep, not an unrelated signal.
            SweepSignal sweep = SweepSignal.FromPlayedSweep(
                ToDoubles(signal.MonoSamples),
                signal.SampleRate > 0 ? signal.SampleRate : 48_000);

            var driver = new SyntheticDriver(
                "falso",
                spec.ArrivalMs,
                spec.LowCutHz,
                spec.HighCutHz,
                0.0,
                spec.Hd2Db,
                spec.Hd3Db,
                "Midbass",
                "Left",
                "Front");

            SyntheticCapture captured = SyntheticCabin.Capture(
                driver,
                sweep,
                spec.BufferDelaySamples,
                spec.NoiseAmplitude,
                spec.ClippingLevel);

            int loopback = request.Routing.LoopbackChannel ?? -1;
            int mic = request.Routing.MicrophoneChannel;
            int channels = Math.Max(Math.Max(mic, loopback) + 1, 1);
            var capturedChannels = new float[channels][];
            int length = Math.Max(captured.Loopback.Length, signal.MonoSamples.Length + captureTailSamples);
            for (int channel = 0; channel < channels; channel++)
            {
                capturedChannels[channel] = new float[length];
            }

            Array.Copy(captured.Loopback, capturedChannels[Math.Max(loopback, 0)], Math.Min(length, captured.Loopback.Length));
            Array.Copy(captured.Microphone, capturedChannels[mic], Math.Min(length, captured.Microphone.Length));

            bool clipped = spec.ClippingLevel is { } ceiling && captured.Microphone.Any(sample => Math.Abs(sample) >= ceiling - 1e-9);
            var anomalies = clipped ? AudioCaptureAnomalies.SignalClipping : AudioCaptureAnomalies.None;

            var format = new AudioFormat(request.SampleRate, 32, channels, AudioSampleEncoding.IeeeFloat);
            var diagnostics = new AudioSessionDiagnostics(
                "Fake",
                request.WaveInputDeviceNumber.ToString(),
                request.WaveOutputDeviceNumber.ToString(),
                format,
                format,
                request.BufferMilliseconds,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0);

            var result = new AudioCaptureResult(
                capturedChannels,
                MicrophoneChannel: mic,
                LoopbackChannel: loopback >= 0 ? loopback : null,
                StereoSeparationExpected: loopback >= 0,
                Anomalies: anomalies,
                Diagnostics: diagnostics);

            owner.Runs.Add(new CapturedRun(request, signal, result));
            InputLevelsAvailable?.Invoke(new AudioInputLevels(
                new AudioChannelLevel(-6.0, -12.0, false),
                loopback >= 0 ? new AudioChannelLevel(-6.0, -12.0, false) : null));

            return Task.FromResult(result);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>One run the fake backend produced, with what it was asked for.</summary>
    public sealed record CapturedRun(AudioSessionRequest Request, AudioPlaybackSignal Signal, AudioCaptureResult Result);

    private static double[] ToDoubles(float[] samples)
    {
        var result = new double[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            result[i] = samples[i];
        }

        return result;
    }
}
