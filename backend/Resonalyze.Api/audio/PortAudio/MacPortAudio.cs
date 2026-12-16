using System;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using PortAudioSharp;
using Resonalyze.Api.Services;
using Resonalyze.Audio;

namespace Resonalyze.Audio.Mac;

public class MacAudioBackend : IAudioBackend
{
    public AudioBackendDescriptor Descriptor => new AudioBackendDescriptor(
        AudioBackend.PortAudioMac, "CoreAudio (PortAudio)",
        AudioBackendCapabilities.MultiChannelInput | AudioBackendCapabilities.PersistentSession);

    public ValueTask<IAudioDuplexSession> OpenDuplexAsync(AudioSessionRequest request, AudioPlaybackSignal signal, CancellationToken cancellationToken)
    {
        return new ValueTask<IAudioDuplexSession>(new PortAudioDuplexSession(request, signal));
    }

    public ValueTask<IAudioStreamingSession> OpenStreamingAsync(AudioSessionRequest request, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }

    public ValueTask<IAudioPlaybackSession> OpenPlaybackAsync(AudioSessionRequest request, AudioPlaybackSignal signal, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }

    public Task WarmUpAsync(AudioSessionRequest request, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}

public class PortAudioDuplexSession : IAudioDuplexSession
{
    private static readonly int[] StandardSampleRates = { 44100, 48000, 88200, 96000, 176400, 192000 };
    private readonly AudioSessionRequest _request;
    private readonly AudioPlaybackSignal _signal;
    public event Action<AudioInputLevels>? InputLevelsAvailable;

    public PortAudioDuplexSession(AudioSessionRequest request, AudioPlaybackSignal signal)
    {
        _request = request;
        _signal = signal;
    }

    public async Task<AudioCaptureResult> PlayAndCaptureAsync(int captureTailSamples, CancellationToken cancellationToken)
    {
        int totalSamplesToPlay = _signal.MonoSamples.Length;
        int totalFramesToRecord = totalSamplesToPlay + captureTailSamples;

        int inputDevice = _request.WaveInputDeviceNumber >= 0 ? _request.WaveInputDeviceNumber : PortAudio.DefaultInputDevice;
        int outputDevice = _request.WaveOutputDeviceNumber >= 0 ? _request.WaveOutputDeviceNumber : PortAudio.DefaultOutputDevice;

        var inInfo = PortAudio.GetDeviceInfo(inputDevice);
        var outInfo = PortAudio.GetDeviceInfo(outputDevice);

        int hardwareChannelsToOpen = Math.Clamp(inInfo.maxInputChannels, 1, 8);
        int numInputChannels = hardwareChannelsToOpen;

        int targetOutputChannel = (int)_request.PlaybackChannel;
        // The same rule the capture validates with, so a selection it accepts is one this stream can play: the stream opens
        // the dual pair for a negative selection, the named channel plus everything below it otherwise, and never more than
        // the interface announces.
        int numOutputChannels = AudioStreamLimits.OpenedOutputChannels(
            _request.PlaybackChannel, outInfo.maxOutputChannels);
        int sampleRate = _signal.SampleRate > 0 ? _signal.SampleRate : 48000;

        int maxRequestedChannelIndex = _request.Routing.LoopbackChannel.HasValue
            ? Math.Max(_request.Routing.MicrophoneChannel, _request.Routing.LoopbackChannel.Value)
            : _request.Routing.MicrophoneChannel;

        int requestedLogicalChannels = maxRequestedChannelIndex + 1;

        // A channel the interface does not carry is refused, never served by another one (Req. 8.1): copying physical
        // input 0 into the slot the user asked for records a different signal under the requested name, and nothing
        // downstream can tell. The capture service validates this before the sweep; this is the last line of defence.
        if (requestedLogicalChannels > numInputChannels)
        {
            throw new InvalidOperationException(
                $"A interface tem {numInputChannels} entrada(s) e a captura pede {requestedLogicalChannels}. " +
                "Escolha canais que existam na interface.");
        }

        float[][] capturedChannels = new float[requestedLogicalChannels][];
        for (int i = 0; i < requestedLogicalChannels; i++)
        {
            capturedChannels[i] = new float[totalFramesToRecord];
        }

        // Pre-allocate real-time scratch buffers outside the CoreAudio callback to prevent GC pauses/glitches
        const int InitialScratchFrames = 8192;
        float[] outScratch = new float[InitialScratchFrames * numOutputChannels];
        float[] inScratch = new float[InitialScratchFrames * numInputChannels];

        StreamParameters inputParams = new StreamParameters
        {
            device = inputDevice,
            channelCount = numInputChannels,
            sampleFormat = SampleFormat.Float32,
            suggestedLatency = inInfo.defaultLowInputLatency,
            hostApiSpecificStreamInfo = IntPtr.Zero
        };

        StreamParameters outputParams = new StreamParameters
        {
            device = outputDevice,
            channelCount = numOutputChannels,
            sampleFormat = SampleFormat.Float32,
            suggestedLatency = outInfo.defaultLowOutputLatency,
            hostApiSpecificStreamInfo = IntPtr.Zero
        };

        int currentPlayFrame = 0;
        int currentRecordFrame = 0;
        int underrunCount = 0;
        int overrunCount = 0;
        bool clippingDetected = false;

        PortAudioSharp.Stream.Callback callback = (IntPtr input, IntPtr output, uint frameCount, ref StreamCallbackTimeInfo timeInfo, StreamCallbackFlags statusFlags, IntPtr userData) =>
        {
            if ((statusFlags & (StreamCallbackFlags.InputUnderflow | StreamCallbackFlags.OutputUnderflow)) != 0)
            {
                underrunCount++;
            }
            if ((statusFlags & (StreamCallbackFlags.InputOverflow | StreamCallbackFlags.OutputOverflow)) != 0)
            {
                overrunCount++;
            }

            // Write output (Play Sweep)
            if (output != IntPtr.Zero)
            {
                int totalOutSamples = (int)frameCount * numOutputChannels;
                if (outScratch.Length < totalOutSamples)
                {
                    outScratch = new float[totalOutSamples];
                }
                Array.Clear(outScratch, 0, totalOutSamples);

                int framesToPlay = (int)Math.Min(frameCount, Math.Max(0, totalSamplesToPlay - currentPlayFrame));
                for (int i = 0; i < framesToPlay; i++)
                {
                    float sample = _signal.MonoSamples[currentPlayFrame + i];
                    if (targetOutputChannel >= 0 && targetOutputChannel < numOutputChannels)
                    {
                        outScratch[i * numOutputChannels + targetOutputChannel] = sample;
                    }
                    else
                    {
                        outScratch[i * numOutputChannels] = sample;
                        if (numOutputChannels > 1)
                        {
                            outScratch[i * numOutputChannels + 1] = sample;
                        }
                    }
                }
                currentPlayFrame += framesToPlay;
                Marshal.Copy(outScratch, 0, output, totalOutSamples);
            }

            // Read input (Record Mic and Loopback separately)
            if (input != IntPtr.Zero && currentRecordFrame < totalFramesToRecord)
            {
                int framesToCopy = (int)Math.Min(frameCount, totalFramesToRecord - currentRecordFrame);
                int totalInSamples = framesToCopy * numInputChannels;
                if (inScratch.Length < totalInSamples)
                {
                    inScratch = new float[totalInSamples];
                }
                Marshal.Copy(input, inScratch, 0, totalInSamples);

                for (int i = 0; i < framesToCopy; i++)
                {
                    for (int ch = 0; ch < requestedLogicalChannels; ch++)
                    {
                        // Every requested channel exists on the interface — checked before the stream was opened — so
                        // there is no substitution here: the slot the user asked for carries that input, or the capture
                        // never starts.
                        float s = inScratch[i * numInputChannels + ch];
                        if (Math.Abs(s) >= 0.999f)
                        {
                            clippingDetected = true;
                        }
                        capturedChannels[ch][currentRecordFrame + i] = s;
                    }
                }
                currentRecordFrame += framesToCopy;
            }

            if (currentRecordFrame >= totalFramesToRecord && currentPlayFrame >= totalSamplesToPlay)
            {
                return StreamCallbackResult.Complete;
            }
            return StreamCallbackResult.Continue;
        };

        Console.WriteLine($"Starting DUPLEX PortAudio Stream (In: {numInputChannels} ch, Out: {numOutputChannels} ch, SR: {sampleRate})...");

        PortAudioSharp.Stream stream;
        try
        {
            stream = new PortAudioSharp.Stream(
                inParams: inputParams,
                outParams: outputParams,
                sampleRate: sampleRate,
                framesPerBuffer: 0,
                streamFlags: StreamFlags.NoFlag,
                callback: callback,
                userData: IntPtr.Zero);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"PORTAUDIO INIT FAILED. SR: {sampleRate}");
            throw new Exception($"PortAudio Error: {ex.Message}. Check Mac Microphone permissions or Sample Rates.");
        }

        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();

        // The stream is released on EVERY way out — a normal end, a Start that throws, a timeout and the client's own
        // cancellation — so the device is never left open and the next capture can start (Req. 8.1).
        try
        {
            stream.Start();

            DateTime startTime = DateTime.UtcNow;
            double maxWaitSeconds = (totalFramesToRecord / 44100.0) + 5.0;

            while ((currentPlayFrame < totalSamplesToPlay || currentRecordFrame < totalFramesToRecord) && !cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(10, cancellationToken);
                if ((DateTime.UtcNow - startTime).TotalSeconds > maxWaitSeconds)
                {
                    throw new TimeoutException("Audio Hardware Timeout: The soundcard stopped sending callbacks. The CoreAudio driver likely panicked.");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            sw.Stop();
            try { stream.Stop(); } catch { }
            try { stream.Close(); } catch { }
            try { stream.Dispose(); } catch { }
        }

        double elapsedSecs = Math.Max(0.001, sw.Elapsed.TotalSeconds);
        double measuredRate = totalFramesToRecord / elapsedSecs;
        Console.WriteLine($"Hardware Sweep Finished in {elapsedSecs:F2}s. Measured Effective Rate: {measuredRate:F0} Hz");

        // Snap only to standard hardware clock rates if CoreAudio forced a different hardware sample rate;
        // never round to arbitrary multiples of 1000 Hz due to OS thread wakeup latency.
        int trueSampleRate = sampleRate;
        int closestStandard = sampleRate;
        double minRelDiff = double.MaxValue;
        foreach (int stdRate in StandardSampleRates)
        {
            double relDiff = Math.Abs(measuredRate - stdRate) / stdRate;
            if (relDiff < minRelDiff)
            {
                minRelDiff = relDiff;
                closestStandard = stdRate;
            }
        }
        if (minRelDiff < 0.045)
        {
            trueSampleRate = closestStandard;
        }

        Console.WriteLine($"Locking True Sample Rate to: {trueSampleRate} Hz (OS was asked for {sampleRate} Hz)");

        try { PortAudioSharp.PortAudio.Terminate(); PortAudioSharp.PortAudio.Initialize(); } catch { }

        AudioCaptureAnomalies anomalies = AudioCaptureAnomalies.None;
        if (underrunCount > 0)
        {
            anomalies |= AudioCaptureAnomalies.RenderUnderrun;
        }
        if (overrunCount > 0)
        {
            anomalies |= AudioCaptureAnomalies.CaptureDiscontinuity;
        }
        if (clippingDetected)
        {
            anomalies |= AudioCaptureAnomalies.SignalClipping;
        }

        var format = new AudioFormat(trueSampleRate, 32, numInputChannels, AudioSampleEncoding.IeeeFloat);
        var diag = new AudioSessionDiagnostics(
            "PortAudio",
            inputDevice.ToString(),
            outputDevice.ToString(),
            format,
            format,
            underrunCount,
            overrunCount,
            0, 0, 0, 0, 0, 0, 0);

        return new AudioCaptureResult(
            Channels: capturedChannels,
            MicrophoneChannel: _request.Routing.MicrophoneChannel,
            LoopbackChannel: _request.Routing.LoopbackChannel,
            StereoSeparationExpected: true,
            Anomalies: anomalies,
            Diagnostics: diag);
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}
