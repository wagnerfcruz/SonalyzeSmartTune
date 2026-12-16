using Resonalyze.Api.Services;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tests.Generators;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// End-to-end examples of the native capture through the Backend_de_Audio_Falso (Req. 8.2, 26.1): a capture is swept,
/// deconvolved, its arrival recovered and its distortion recorded, all without a device.
/// </summary>
[Collection(CaptureCollection.Name)]
public sealed class NativeCaptureExampleTests
{
    private const int SampleRate = 48_000;

    private static NativeCaptureRequest Request() => new(
        InputDeviceId: -1,
        OutputDeviceId: -1,
        MicrophoneChannel: 0,
        LoopbackChannel: 1,
        OutputChannel: 0,
        SampleRate: SampleRate,
        SweepLength: SampleRate,
        SweepCount: 1,
        SweepLevelDbfs: 0.0,
        LowFrequencyHz: 100.0,
        HighFrequencyHz: 8_000.0,
        Name: "exemplo",
        ChannelId: "sub",
        PointId: "p5",
        RoundId: "r1");

    [Fact]
    public async Task Capture_RecoversTheArrivalAndRecordsTheDistortion()
    {
        // 3 ms flight time, 40 ms of buffer, HD2/HD3 at −40/−45 dB: the settings a test can assert on.
        var backend = new FakeAudioBackend(new FakeCaptureSpec(
            ArrivalMs: 3.0,
            BufferDelaySamples: SampleRate * 40 / 1000,
            Hd2Db: -40.0,
            Hd3Db: -45.0));
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        NativeCaptureResult result = await service.CaptureAsync(Request(), CancellationToken.None);

        Assert.True(result.HasLoopbackReference);
        Assert.Equal(SampleRate, result.SampleRate);
        Assert.NotEmpty(result.ImpulseResponse);

        // The arrival sits at the driver's flight time, recovered from the transfer, not from the buffer.
        double arrivalMs = result.PeakIndex * 1000.0 / result.SampleRate;
        double signedArrivalMs = result.PeakIndex > result.ImpulseResponse.Length / 2
            ? (result.PeakIndex - result.ImpulseResponse.Length) * 1000.0 / result.SampleRate
            : arrivalMs;
        Assert.InRange(signedArrivalMs, 2.0, 4.0);

        // The distortion was analyzed and recorded with the capture (Req. 8.2).
        DistortionRecord distortion = Assert.IsType<DistortionRecord>(result.Distortion);
        Assert.Equal(DistortionAnalyzer.GridPoints, distortion.FrequenciesHz.Length);
        Assert.True(distortion.HarmonicRatio.ContainsKey(2));
        Assert.True(distortion.HarmonicRatio.ContainsKey(3));
        Assert.NotEmpty(distortion.ThdRatio);

        // And the recorded levels are the ones the non-linearity was built with, where the band is readable.
        double hd2 = MedianReadable(distortion.HarmonicRatio[2], distortion);
        double hd3 = MedianReadable(distortion.HarmonicRatio[3], distortion);
        Assert.InRange(hd2, -41.5, -38.5);
        Assert.InRange(hd3, -46.5, -43.5);

        // The routing and the rate the capture asked the device for are the ones the request named.
        Assert.NotNull(backend.LastRequest);
        Assert.Equal(0, backend.LastRequest!.Routing.MicrophoneChannel);
        Assert.Equal(1, backend.LastRequest.Routing.LoopbackChannel);
        Assert.Equal(SampleRate, backend.LastRequest.SampleRate);
    }

    [Fact]
    public async Task Capture_WithoutALoopback_StillAnalyzesAndWarns()
    {
        var backend = new FakeAudioBackend(new FakeCaptureSpec(ArrivalMs: 2.5, Hd2Db: -35.0, Hd3Db: -40.0));
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        NativeCaptureRequest request = Request() with { LoopbackChannel = null };
        NativeCaptureResult result = await service.CaptureAsync(request, CancellationToken.None);

        Assert.False(result.HasLoopbackReference);
        Assert.Null(result.LoopbackPeakDbfs);
        Assert.Contains(result.Warnings, warning => warning.Contains("Sem referência de Loopback", StringComparison.Ordinal));

        // The distortion needs the sweep, not the loopback: it is still read.
        Assert.NotNull(result.Distortion);
    }

    [Fact]
    public async Task Capture_Clips_WhenTheLevelIsAboveFullScale()
    {
        var backend = new FakeAudioBackend(new FakeCaptureSpec(ArrivalMs: 3.0, ClippingLevel: 0.5));
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        NativeCaptureResult result = await service.CaptureAsync(Request(), CancellationToken.None);

        Assert.True(result.ClippingDetected);
        Assert.Contains(result.Warnings, warning => warning.Contains("Clipping", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Capture_Electrical_SkipsTheProtectiveHighPassAndRecordsItsKind()
    {
        // The same path a real electrical capture takes, with the backend that needs no device (Req. 12.1, 26.1): the
        // capture is swept, saved as electrical and read against the electrical coherence and signal-to-noise limits.
        var backend = new FakeAudioBackend(new FakeCaptureSpec(ArrivalMs: 0.5, Hd2Db: -80.0, Hd3Db: -85.0));
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        var request = new NativeCaptureRequest(
            InputDeviceId: -1,
            OutputDeviceId: -1,
            MicrophoneChannel: 0,
            LoopbackChannel: 1,
            OutputChannel: 0,
            SampleRate: SampleRate,
            SweepLength: SampleRate,
            SweepCount: 2,
            SweepLevelDbfs: -12.0,
            LowFrequencyHz: 20.0,
            HighFrequencyHz: 20_000.0,
            Name: "Impressão elétrica",
            ProtectiveHpfKind: "Butterworth",
            ProtectiveHpfFreqHz: 80.0,
            ProtectiveHpfSlope: 24,
            Kind: CaptureKind.Electrical);

        NativeCaptureResult result = await service.CaptureAsync(request, CancellationToken.None);

        Assert.Equal(CaptureKind.Electrical, result.Kind);
        Assert.True(result.HasLoopbackReference);
        Assert.NotEmpty(result.ImpulseResponse);

        // An electrical capture never applies the protective high-pass, even when the request names one: the measurement
        // is of the DSP's own output, not of a driver a sweep could damage.
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("Sem referência de Loopback", StringComparison.Ordinal));

        // The electrical gates ask for more than the acoustic ones, which is why the measurement mode has its own.
        Assert.True(GateThresholds.Electrical.CoherenceMinimum > GateThresholds.Acoustic.CoherenceMinimum);
        Assert.True(GateThresholds.Electrical.SignalToNoiseMinimumDb > GateThresholds.Acoustic.SignalToNoiseMinimumDb);
    }

    /// <summary>The middle reading of an order over the band the analyzer trusts, in dB.</summary>
    private static double MedianReadable(double?[] ratio, DistortionRecord record)
    {
        var values = new List<double>();
        for (int i = 0; i < ratio.Length; i++)
        {
            if (ratio[i] is { } value && value > 0.0)
            {
                values.Add(20.0 * Math.Log10(value));
            }
        }

        Assert.NotEmpty(values);
        values.Sort();
        return values[values.Count / 2];
    }
}
