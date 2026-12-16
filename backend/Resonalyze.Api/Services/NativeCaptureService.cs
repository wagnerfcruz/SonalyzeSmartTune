using System.Numerics;
using Resonalyze.Audio;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Api.Services;

/// <summary>What one native capture is asked for: the devices, the sweep and where the capture belongs.</summary>
/// <param name="InputDeviceId">Microphone interface; −1 for the system default.</param>
/// <param name="OutputDeviceId">Playback interface; −1 for the system default.</param>
/// <param name="MicrophoneChannel">Input channel carrying the microphone.</param>
/// <param name="LoopbackChannel">Input channel carrying the loopback reference; null for none.</param>
/// <param name="OutputChannel">Output channel the sweep plays on.</param>
/// <param name="SampleRate">Requested rate; 0 for the device's.</param>
/// <param name="SweepLength">Samples in one sweep.</param>
/// <param name="SweepCount">Runs to average; 1 or more.</param>
/// <param name="SweepLevelDbfs">Digital level of the sweep.</param>
/// <param name="LowFrequencyHz">Low edge of the sweep.</param>
/// <param name="HighFrequencyHz">High edge of the sweep.</param>
/// <param name="ChannelId">Channel the capture belongs to, for Req. 8 and 10.</param>
/// <param name="PointId">Microphone point of the capture.</param>
/// <param name="RoundId">Round of the capture.</param>
/// <param name="Name">Display name.</param>
public sealed record NativeCaptureRequest(
    int InputDeviceId,
    int OutputDeviceId,
    int MicrophoneChannel,
    int? LoopbackChannel,
    int OutputChannel,
    int SampleRate,
    int SweepLength,
    int SweepCount,
    double SweepLevelDbfs,
    double LowFrequencyHz,
    double HighFrequencyHz,
    string? Name = null,
    string? SuggestedRole = null,
    string? SuggestedSide = null,
    string? SuggestedZone = null,
    string? ChannelId = null,
    string? PointId = null,
    string? RoundId = null,
    string ProtectiveHpfKind = "Off",
    double ProtectiveHpfFreqHz = 80.0,
    int ProtectiveHpfSlope = 24,
    CaptureKind Kind = CaptureKind.Acoustic,
    string? ProfileRevision = null,
    string? RotationLawRevision = null);

/// <summary>What an electrical capture is: the DSP's output wired straight to the interface's input (Req. 12.1), so
/// nothing acoustic sits between them.</summary>
public static class ElectricalCaptureDefaults
{
    /// <summary>The electrical sweep runs over this band: enough either side of the 500 Hz–1 kHz test corners.</summary>
    public const double LowFrequencyHz = 20.0;
    public const double HighFrequencyHz = 20_000.0;

    /// <summary>Coherence a cable connection is expected to hold: an electrical capture can be held to a stricter
    /// minimum than a microphone one, because nothing in the car can decorrelate it.</summary>
    public const double CoherenceMinimum = 0.95;

    /// <summary>Signal-to-noise an electrical capture must hold: with no room noise the only floor is the converter's
    /// own.</summary>
    public const double SignalToNoiseMinimumDb = 40.0;
}

/// <summary>What one native capture produced: the impulse, its coherence, the levels and the distortion when it could be
/// analyzed (Req. 8.2).</summary>
/// <param name="ImpulseResponse">The transfer impulse, t = 0 at the loopback.</param>
/// <param name="PeakIndex">The peak sample of the impulse.</param>
/// <param name="Coherence">γ² on a uniform grid, or null when the runs gave none.</param>
/// <param name="SampleRate">The rate the capture really ran at.</param>
/// <param name="HasLoopbackReference">Whether the capture had a loopback reference.</param>
/// <param name="MicPeakDbfs">Peak of the microphone channel, over every run.</param>
/// <param name="LoopbackPeakDbfs">Peak of the loopback channel, over every run, or null without one.</param>
/// <param name="ClippingDetected">Whether any run clipped, by the backend's flag or by the peak reaching the ceiling.</param>
/// <param name="Warnings">Warnings in Portuguese for the user.</param>
/// <param name="Distortion">The harmonic distortion, or null when the capture cannot carry one (no loopback-free sweep).</param>
/// <param name="MicPeakSample">Largest absolute value of the microphone channel, for the level gates of Req. 10.</param>
/// <param name="Kind">What the capture was of: an acoustic path or the DSP's own output (Req. 12.1).</param>
/// <param name="Processing">The electrical stages already removed from the impulse — the protective high-pass, when one was
/// compensated — so a later deembedding removes each stage once (Req. 11.12).</param>
public sealed record NativeCaptureResult(
    double[] ImpulseResponse,
    int PeakIndex,
    double[]? Coherence,
    int SampleRate,
    bool HasLoopbackReference,
    double MicPeakDbfs,
    double? LoopbackPeakDbfs,
    bool ClippingDetected,
    IReadOnlyList<string> Warnings,
    DistortionRecord? Distortion,
    double MicPeakSample,
    CaptureKind Kind = CaptureKind.Acoustic,
    CaptureProcessing? Processing = null);

/// <summary>
/// The native capture (Req. 8.1, 26.1): it owns the sweep, the runs and the deconvolution, and leaves the device to an
/// <see cref="IAudioBackend"/>. In the app that backend is CoreAudio through PortAudio; in the tests it is
/// <c>FakeAudioBackend</c>, so the whole path — sweep, capture, deconvolution, distortion — runs without hardware.
/// </summary>
/// <remarks>
/// The devices and the channels are validated against <see cref="IAudioDeviceProbe"/> BEFORE the sweep (Req. 8.1): a
/// request naming a channel the interface does not have is refused with a reason, never served by another channel. The
/// levels are aggregated over EVERY run, because a single clipped repetition is a clipped capture even when the average
/// looks clean.
/// </remarks>
public sealed class NativeCaptureService(IAudioBackend backend, IAudioDeviceProbe? probe = null)
{
    /// <summary>One capture runs at a time: a second sweep while the first is playing would record the first's tail.</summary>
    private static readonly SemaphoreSlim CaptureGate = new(1, 1);

    public IAudioBackend Backend { get; } = backend ?? throw new ArgumentNullException(nameof(backend));

    /// <summary>The host's device table, read before the sweep; a host that cannot be asked refuses every named device.</summary>
    public IAudioDeviceProbe Probe { get; } = probe ?? UnavailableAudioDeviceProbe.Instance;

    /// <summary>True while a capture holds the gate (Req. 8.1's busy refusal).</summary>
    public static bool IsBusy => CaptureGate.CurrentCount == 0;

    public async Task<NativeCaptureResult> CaptureAsync(NativeCaptureRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validate(request);
        ValidateDevices(request);

        if (!await CaptureGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            throw CaptureException.Busy();
        }

        try
        {
            return await RunAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CaptureGate.Release();
        }
    }

    private async Task<NativeCaptureResult> RunAsync(NativeCaptureRequest request, CancellationToken cancellationToken)
    {
        int requestedRate = request.SampleRate > 0 ? request.SampleRate : 48_000;
        int length = request.SweepLength > 0 ? request.SweepLength : 262_144;
        int sweepCount = Math.Clamp(request.SweepCount > 0 ? request.SweepCount : 1, 1, 8);
        double sweepLevelDbfs = double.IsFinite(request.SweepLevelDbfs) && request.SweepLevelDbfs <= 0.0
            ? Math.Clamp(request.SweepLevelDbfs, -48.0, 0.0)
            : ExponentialSineSweep.DefaultPlaybackLevelDbfs;
        double duration = (double)length / requestedRate;

        using var sweep = new ExponentialSineSweep();
        sweep.FillData(request.LowFrequencyHz, request.HighFrequencyHz, duration, 24, requestedRate, sweepLevelDbfs);

        var signal = new AudioPlaybackSignal(sweep.SweepData, requestedRate, 32, PlaybackChannel.Left, false);
        var sessionRequest = new AudioSessionRequest(
            Backend: Backend.Descriptor.Id,
            SampleRate: requestedRate,
            BitsPerSample: 32,
            Routing: new AudioCaptureRouting(request.MicrophoneChannel, request.LoopbackChannel),
            WaveInputDeviceNumber: request.InputDeviceId,
            WaveOutputDeviceNumber: request.OutputDeviceId,
            PlaybackChannel: (PlaybackChannel)request.OutputChannel,
            ExpectedCaptureSamples: length + requestedRate);

        var captures = new List<AudioCaptureResult>(sweepCount);
        for (int run = 0; run < sweepCount; run++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await using IAudioDuplexSession session = await Backend
                    .OpenDuplexAsync(sessionRequest, signal, cancellationToken)
                    .ConfigureAwait(false);
                captures.Add(await session.PlayAndCaptureAsync(requestedRate, cancellationToken).ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                // The client's own cancellation is not a hardware failure: it propagates untouched, and the gate is
                // released by the caller's finally so the next capture can start.
                throw;
            }
            catch (CaptureException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw CaptureException.Hardware(
                    $"A captura falhou na repetição {run + 1} de {sweepCount}: {exception.Message} " +
                    "Confira a interface, o cabo de loopback e as permissões do CoreAudio e repita a medição.");
            }
        }

        AudioCaptureResult last = captures[^1];
        int sampleRate = last.Diagnostics?.CaptureFormat.SampleRate > 0
            ? last.Diagnostics!.CaptureFormat.SampleRate
            : requestedRate;

        int micChannel = Math.Clamp(last.MicrophoneChannel, 0, last.Channels.Length - 1);
        bool hasLoopback = last.Channels.Length > 1 &&
                           last.LoopbackChannel is { } loopChannel &&
                           loopChannel >= 0 &&
                           loopChannel != micChannel;

        float[] lastMic = last.Channels[micChannel];
        float[]? lastLoop = hasLoopback
            ? last.Channels[Math.Clamp(last.LoopbackChannel!.Value, 0, last.Channels.Length - 1)]
            : null;

        // The levels are aggregated over EVERY run (Req. 10.3): two sweeps peaking at −0,05 dBFS and −18 dBFS are a clipped
        // capture, and reading only the last one would report the quiet repetition and pass it.
        double micPeakDbfs = PeakDbfs(lastMic, out double micPeakSample);
        double? loopbackPeakDbfs = hasLoopback ? PeakDbfs(lastLoop!, out _) : null;
        bool hasSignalClippingAnomaly = false;
        for (int i = 0; i < captures.Count; i++)
        {
            AudioCaptureResult capture = captures[i];
            int runMic = Math.Clamp(capture.MicrophoneChannel, 0, capture.Channels.Length - 1);
            double runMicPeak = PeakDbfs(capture.Channels[runMic], out double runMicSample);
            if (runMicPeak > micPeakDbfs)
            {
                micPeakDbfs = runMicPeak;
                micPeakSample = runMicSample;
            }

            if (hasLoopback && capture.LoopbackChannel is { } runLoop && runLoop >= 0 && runLoop < capture.Channels.Length)
            {
                double runLoopPeak = PeakDbfs(capture.Channels[runLoop], out _);
                if (loopbackPeakDbfs is not { } known || runLoopPeak > known)
                {
                    loopbackPeakDbfs = runLoopPeak;
                }
            }

            if ((capture.Anomalies & AudioCaptureAnomalies.SignalClipping) != 0)
            {
                hasSignalClippingAnomaly = true;
            }
        }

        // The ceiling is the gate's own (Req. 10.3), so the capture's flag and the gate's check can never disagree about
        // what "clipped" means.
        bool clipping = hasSignalClippingAnomaly ||
                        micPeakDbfs >= QualityGates.ClippingCeilingDbfs ||
                        loopbackPeakDbfs >= QualityGates.ClippingCeilingDbfs;

        var warnings = new List<string>();
        bool electrical = request.Kind == CaptureKind.Electrical;
        if (!hasLoopback)
        {
            warnings.Add(electrical
                ? "Sem referência de Loopback: a impressão elétrica precisa da saída do DSP na Entrada 1 e da referência " +
                  "na Entrada 2 para tirar a latência do buffer da resposta medida."
                : "Sem referência de Loopback: o tempo de chegada reflete a latência do buffer de áudio, não o tempo de voo absoluto (t=0). Conecte o Loopback na Entrada 2 para alinhamento temporal entre vias.");
        }
        else if (loopbackPeakDbfs is { } loopPeak && loopPeak < -45.0)
        {
            warnings.Add($"Sinal de Loopback muito fraco ({PtBr.Number(loopPeak, 1)} dBFS): verifique o cabo/roteamento entre a Saída e a Entrada de referência.");
        }

        if (clipping)
        {
            warnings.Add(
                $"Clipping detectado na captura (Mic: {PtBr.Number(micPeakDbfs, 1)} dBFS" +
                (loopbackPeakDbfs is { } lp ? $", Loopback: {PtBr.Number(lp, 1)} dBFS" : string.Empty) +
                "). Reduza o ganho da interface de áudio e repita a medição.");
        }
        else if (electrical && micPeakDbfs < -20.0)
        {
            // An electrical capture is a cable, not a microphone in a room: anything this far down is a routing mistake,
            // not a quiet driver.
            warnings.Add(
                $"Sinal elétrico muito baixo ({PtBr.Number(micPeakDbfs, 1)} dBFS): confira se a saída do DSP está mesmo ligada à " +
                "entrada da interface e se o crossover de teste está ativo.");
        }
        else if (!electrical && micPeakDbfs < -55.0)
        {
            warnings.Add($"Sinal do microfone muito baixo ({PtBr.Number(micPeakDbfs, 1)} dBFS): baixa relação sinal-ruído (SNR). Aumente o ganho do pré-amplificador ou o volume do sistema.");
        }

        double[] impulse;
        double[]? coherence;
        int peakIndex;
        DistortionRecord? distortion;
        var compensatedStages = new List<string>(1);

        if (hasLoopback)
        {
            var frames = new TransferFunctionFrame[captures.Count];
            for (int i = 0; i < captures.Count; i++)
            {
                AudioCaptureResult capture = captures[i];
                float[] micSamples = capture.Channels[Math.Clamp(capture.MicrophoneChannel, 0, capture.Channels.Length - 1)];
                float[] loopSamples = capture.Channels[Math.Clamp(capture.LoopbackChannel!.Value, 0, capture.Channels.Length - 1)];
                frames[i] = new TransferFunctionFrame(ToDoubles(loopSamples), ToDoubles(micSamples));
            }

            TransferEstimateResult transfer = TransferFunction.ComputeAveragedRelativeIr(frames, BuildExcitationGate(sweep, sampleRate));
            impulse = transfer.ImpulseResponse;
            coherence = transfer.Coherence;
            peakIndex = transfer.PeakIndex;

            if (!electrical &&
                !string.IsNullOrEmpty(request.ProtectiveHpfKind) &&
                !string.Equals(request.ProtectiveHpfKind, "Off", StringComparison.OrdinalIgnoreCase))
            {
                var hpfEdge = new CrossoverEdge(
                    request.ProtectiveHpfKind.Contains("Butterworth", StringComparison.OrdinalIgnoreCase)
                        ? CrossoverFilterFamily.Butterworth
                        : CrossoverFilterFamily.LinkwitzRiley,
                    request.ProtectiveHpfFreqHz,
                    request.ProtectiveHpfSlope);

                var irComplex = new Complex[impulse.Length];
                for (int i = 0; i < impulse.Length; i++)
                {
                    irComplex[i] = new Complex(impulse[i], 0.0);
                }

                ProtectiveHighPassCompensationResult compResult =
                    ProtectiveHighPassCompensation.RemoveFromImpulseResponse(irComplex, hpfEdge, sampleRate, 20);
                for (int i = 0; i < impulse.Length; i++)
                {
                    impulse[i] = compResult.ImpulseResponse[i].Real;
                }

                peakIndex = VirtualCrossoverAnalysis.FindPeakIndex(compResult.ImpulseResponse);

                // The protective high-pass was compensated off the impulse, so a later deembedding must not divide it out
                // again: the stage is recorded with the rate it was realized at (Req. 11.12).
                compensatedStages.Add(StageIds.ProtectiveHighPass);
            }

            distortion = TryAnalyzeDistortion(lastMic, sweep, sampleRate, preDeconvolved: null, warnings);
        }
        else
        {
            SweepDeconvolutionResult result = SweepAnalysis.DeconvolveWithInverseFilter(
                lastMic,
                sweep.InverseFilter,
                DistortionAnalyzer.DefaultNormalization(sweep.InverseFilter.Length));
            impulse = result.ImpulseResponse;
            coherence = null;
            peakIndex = result.PeakIndex;

            // Reuse the inverse-filter deconvolution we just ran instead of running a second full FFT/IFFT pair.
            distortion = TryAnalyzeDistortion(lastMic, sweep, sampleRate, (impulse, peakIndex), warnings);
        }

        return new NativeCaptureResult(
            ImpulseResponse: impulse,
            PeakIndex: peakIndex,
            Coherence: coherence,
            SampleRate: sampleRate,
            HasLoopbackReference: hasLoopback,
            MicPeakDbfs: micPeakDbfs,
            LoopbackPeakDbfs: loopbackPeakDbfs,
            ClippingDetected: clipping,
            Warnings: warnings,
            Distortion: distortion,
            MicPeakSample: micPeakSample,
            Kind: request.Kind,
            Processing: new CaptureProcessing(
                Array.AsReadOnly(compensatedStages.ToArray()),
                sampleRate,
                ProfileRevision: ProfileRevision(request),
                RotationLawRevision: request.RotationLawRevision));
    }

    /// <summary>
    /// The distortion of the run that was captured last, from the microphone signal and the sweep's inverse filter.
    /// A failure here never loses the capture: the record comes back without distortion and says why.
    /// </summary>
    private static DistortionRecord? TryAnalyzeDistortion(
        float[] microphone,
        ExponentialSineSweep sweep,
        int sampleRate,
        (double[] Impulse, int PeakIndex)? preDeconvolved,
        List<string> warnings)
    {
        try
        {
            ExpSweepSpec spec = sweep.Spec;
            SweepGeometry geometry = SweepGeometry.FromSweepSpec(
                new ExpSweepSpecLike(
                    spec.LowFrequencyHz,
                    Math.Min(spec.HighFrequencyHz, sampleRate / 2.0),
                    spec.SampleCount,
                    spec.SampleCount / (double)sampleRate,
                    spec.FullAmplitudeLowFrequencyHz,
                    spec.FullAmplitudeHighFrequencyHz),
                sampleRate);

            if (preDeconvolved is { } existing)
            {
                return DistortionAnalyzer.AnalyzeDeconvolved(
                    existing.Impulse,
                    existing.PeakIndex,
                    geometry);
            }

            SweepDeconvolutionResult deconvolved = SweepAnalysis.DeconvolveWithInverseFilter(
                microphone,
                sweep.InverseFilter,
                DistortionAnalyzer.DefaultNormalization(sweep.InverseFilter.Length));

            return DistortionAnalyzer.AnalyzeDeconvolved(
                deconvolved.ImpulseResponse,
                deconvolved.PeakIndex,
                geometry);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            warnings.Add($"Não foi possível analisar a distorção desta captura: {exception.Message}");
            return null;
        }
    }

    private static void Validate(NativeCaptureRequest request)
    {
        if (request.MicrophoneChannel < 0)
        {
            throw CaptureException.Invalid("O canal do microfone não pode ser negativo.");
        }
        if (request.LoopbackChannel is < 0)
        {
            throw CaptureException.Invalid("O canal de loopback não pode ser negativo; use nulo para não ter loopback.");
        }
        if (request.LoopbackChannel is { } loopback && loopback == request.MicrophoneChannel)
        {
            throw CaptureException.Invalid(
                "O canal de loopback precisa ser diferente do canal do microfone: a referência e a medição não podem " +
                "sair da mesma entrada.");
        }
        if (!(request.LowFrequencyHz > 0.0) || !(request.HighFrequencyHz > request.LowFrequencyHz))
        {
            throw CaptureException.Invalid("A varredura precisa de uma faixa com a frequência alta acima da baixa.");
        }
    }

    /// <summary>
    /// Refuses a request whose devices or channels the host does not have, BEFORE the sweep (Req. 8.1). A channel the
    /// interface does not carry is refused rather than replaced by the physical input 0: substituting one channel for
    /// another records a different signal under the name the user asked for, and nothing downstream can tell.
    /// </summary>
    private void ValidateDevices(NativeCaptureRequest request)
    {
        if (!Probe.TryDescribe(request.InputDeviceId, AudioEndpointDirection.Capture, out AudioDeviceDescription input))
        {
            throw CaptureException.Invalid(
                request.InputDeviceId < 0
                    ? "O sistema não tem um dispositivo de entrada padrão. Escolha a interface de áudio nas configurações."
                    : $"O dispositivo de entrada {request.InputDeviceId} não existe. Escolha a interface de áudio nas configurações.");
        }

        if (!Probe.TryDescribe(request.OutputDeviceId, AudioEndpointDirection.Render, out AudioDeviceDescription output))
        {
            throw CaptureException.Invalid(
                request.OutputDeviceId < 0
                    ? "O sistema não tem um dispositivo de saída padrão. Escolha a interface de áudio nas configurações."
                    : $"O dispositivo de saída {request.OutputDeviceId} não existe. Escolha a interface de áudio nas configurações.");
        }

        int requiredInputs = request.LoopbackChannel is { } loopback
            ? Math.Max(request.MicrophoneChannel, loopback) + 1
            : request.MicrophoneChannel + 1;
        if (input.MaxInputChannels < requiredInputs)
        {
            string channels = request.LoopbackChannel is { } loop
                ? $"o microfone na entrada {request.MicrophoneChannel + 1} e o loopback na entrada {loop + 1}"
                : $"o microfone na entrada {request.MicrophoneChannel + 1}";
            throw CaptureException.Invalid(
                $"A interface '{input.Name}' tem {input.MaxInputChannels} entrada(s) e a captura pede {requiredInputs}: " +
                $"{channels}. Escolha canais que existam na interface ou conecte o loopback em outra entrada.");
        }

        // A selection below zero is not a channel but the dual/stereo routing the audio layer resolves by itself — the
        // app's own default — and it is valid whenever the interface has the pair to play on. A named index, on the other
        // hand, must sit inside the channels the stream REALLY opens: the backend clamps to eight, so an interface that
        // announces twelve does not carry an index the opened stream has no slot for, and serving it by the stereo pair
        // would play the sweep on a channel the user did not ask for.
        if (!AudioStreamLimits.CarriesOutput(request.OutputChannel, output.MaxOutputChannels))
        {
            // The three refusals are different problems and get different reasons: an interface with nothing to play on,
            // a negative selection the backend does not know, and an index the opened stream has no slot for.
            if (output.MaxOutputChannels <= 0)
            {
                throw CaptureException.Invalid(
                    $"A interface '{output.Name}' não anuncia nenhuma saída, então não há onde tocar o sweep. " +
                    "Escolha uma interface de saída nas configurações.");
            }

            if (request.OutputChannel < 0)
            {
                throw CaptureException.Invalid(
                    $"A saída {request.OutputChannel} não é uma seleção de reprodução conhecida. Use a seleção " +
                    "estéreo dupla ou o número da saída da interface.");
            }

            int opened = AudioStreamLimits.OpenedOutputChannels(
                (PlaybackChannel)request.OutputChannel, output.MaxOutputChannels);
            throw CaptureException.Invalid(
                $"A interface '{output.Name}' abre {opened} saída(s) e a captura pede a saída " +
                $"{request.OutputChannel + 1}. Escolha uma saída que o stream abra.");
        }
    }

    private static ExcitationBandGate BuildExcitationGate(ExponentialSineSweep sweep, int effectiveSampleRate)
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

    /// <summary>
    /// A stable name for the processor profile the capture was taken under, so a later prediction can tell whether the
    /// stages it removes were realized by the same profile (Req. 11.12). The request carries the device's own id and rate;
    /// a capture without one names the profile it was realized with as unknown rather than empty.
    /// </summary>
    private static string ProfileRevision(NativeCaptureRequest request) =>
        string.IsNullOrWhiteSpace(request.ProfileRevision) ? "unknown" : request.ProfileRevision;

    private static double[] ToDoubles(float[] samples)
    {
        var result = new double[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            result[i] = samples[i];
        }

        return result;
    }

    /// <summary>Peak of one channel in dBFS, and its absolute value for the level gates.</summary>
    internal static double PeakDbfs(float[]? samples, out double peakSample)
    {
        peakSample = 0.0;
        if (samples is null || samples.Length == 0)
        {
            return -120.0;
        }

        float maxAbs = 0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float magnitude = Math.Abs(samples[i]);
            if (magnitude > maxAbs)
            {
                maxAbs = magnitude;
            }
        }

        peakSample = maxAbs;
        return maxAbs <= 1e-6f ? -120.0 : Math.Round(20.0 * Math.Log10(maxAbs), 1);
    }
}
