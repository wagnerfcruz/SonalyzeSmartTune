using System;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using PortAudioSharp;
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

        int requestedInChannels = _request.Routing.RequiredInputChannelCount;
        int numInputChannels = Math.Min(requestedInChannels, inInfo.maxInputChannels);
        if (numInputChannels <= 0) numInputChannels = 1; 
        
        int numOutputChannels = 2; // Stereo output
        int sampleRate = _signal.SampleRate; // Unified sample rate from Program.cs
        
        float[][] capturedChannels = new float[requestedInChannels][];
        for(int i=0; i<requestedInChannels; i++) capturedChannels[i] = new float[totalFramesToRecord];

        StreamParameters inputParams = new StreamParameters {
            device = inputDevice,
            channelCount = numInputChannels,
            sampleFormat = SampleFormat.Float32,
            suggestedLatency = inInfo.defaultLowInputLatency,
            hostApiSpecificStreamInfo = IntPtr.Zero
        };

        StreamParameters outputParams = new StreamParameters {
            device = outputDevice,
            channelCount = numOutputChannels,
            sampleFormat = SampleFormat.Float32,
            suggestedLatency = outInfo.defaultLowOutputLatency,
            hostApiSpecificStreamInfo = IntPtr.Zero
        };

        int currentPlayFrame = 0;
        int currentRecordFrame = 0;

        PortAudioSharp.Stream.Callback callback = (IntPtr input, IntPtr output, uint frameCount, ref StreamCallbackTimeInfo timeInfo, StreamCallbackFlags statusFlags, IntPtr userData) =>
        {
            // Write output (Play Sweep)
            if (output != IntPtr.Zero)
            {
                int framesToPlay = (int)Math.Min(frameCount, totalSamplesToPlay - currentPlayFrame);
                float[] outBuffer = new float[frameCount * numOutputChannels];
                
                for (int i = 0; i < framesToPlay; i++)
                {
                    float sample = _signal.MonoSamples[currentPlayFrame + i];
                    outBuffer[i * numOutputChannels] = sample;
                    outBuffer[i * numOutputChannels + 1] = sample;
                }
                currentPlayFrame += framesToPlay;
                Marshal.Copy(outBuffer, 0, output, outBuffer.Length);
            }

            // Read input (Record Mic)
            if (input != IntPtr.Zero && currentRecordFrame < totalFramesToRecord)
            {
                int framesToCopy = (int)Math.Min(frameCount, totalFramesToRecord - currentRecordFrame);
                float[] inBuffer = new float[framesToCopy * numInputChannels];
                Marshal.Copy(input, inBuffer, 0, framesToCopy * numInputChannels);
                
                for (int i = 0; i < framesToCopy; i++)
                {
                    for (int ch = 0; ch < requestedInChannels; ch++)
                    {
                        int sourceCh = Math.Min(ch, numInputChannels - 1);
                        capturedChannels[ch][currentRecordFrame + i] = inBuffer[i * numInputChannels + sourceCh];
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
        
        PortAudioSharp.Stream stream = null;
        try {
            stream = new PortAudioSharp.Stream(inParams: inputParams, outParams: outputParams, sampleRate: sampleRate,
                framesPerBuffer: 0, streamFlags: StreamFlags.NoFlag, callback: callback, userData: IntPtr.Zero);
        } catch (Exception ex) {
            Console.WriteLine($"PORTAUDIO INIT FAILED. SR: {sampleRate}");
            throw new Exception($"PortAudio Error: {ex.Message}. Check Mac Microphone permissions or Sample Rates.");
        }
            
        stream.Start();
        
        DateTime startTime = DateTime.UtcNow;
        double maxWaitSeconds = (totalFramesToRecord / (double)sampleRate) + 3.0; // 3 seconds grace period

        while ((currentPlayFrame < totalSamplesToPlay || currentRecordFrame < totalFramesToRecord) && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(10);
            if ((DateTime.UtcNow - startTime).TotalSeconds > maxWaitSeconds)
            {
                try { stream.Abort(); } catch { }
                throw new TimeoutException("Audio Hardware Timeout: The soundcard stopped sending callbacks. The CoreAudio driver likely panicked.");
            }
        }
        
        stream.Stop();
        stream.Close();
        stream.Dispose();

        try { PortAudioSharp.PortAudio.Terminate(); PortAudioSharp.PortAudio.Initialize(); } catch {}
        
        var format = new AudioFormat(sampleRate, 32, numInputChannels, AudioSampleEncoding.IeeeFloat);
        var diag = new AudioSessionDiagnostics("PortAudio", inputDevice.ToString(), outputDevice.ToString(), format, format,
            0, 0, 0, 0, 0, 0, 0, 0, 0);

        return new AudioCaptureResult(
            Channels: capturedChannels,
            MicrophoneChannel: _request.Routing.MicrophoneChannel,
            LoopbackChannel: _request.Routing.LoopbackChannel,
            StereoSeparationExpected: true,
            Anomalies: AudioCaptureAnomalies.None,
            Diagnostics: diag);
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}
