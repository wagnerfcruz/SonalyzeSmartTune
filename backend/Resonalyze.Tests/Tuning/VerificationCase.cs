using Resonalyze.Api.Services;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The raw captures and the verification sums of one synthetic verification case. Every impulse comes from the
/// <see cref="FakeAudioBackend"/> (Req. 26.1): the "cabin" a test wants is realised by giving the fake the driver's flight time
/// and letting it synthesize the sweep, its deconvolution and the capture, exactly as a real interface would. The sums are
/// built from those captures — never from an array a test designed by hand — so the verification is fed the same data a
/// measurement would hand it.
/// </summary>
internal static class VerificationCase
{
    /// <summary>The rate every capture runs at.</summary>
    public const int SampleRate = 48_000;

    /// <summary>The round all the captures of a case belong to.</summary>
    public const string RoundId = "r-verify";

    /// <summary>The raw configuration version every capture of a case was taken under.</summary>
    public const string RawVersionId = "v0";

    /// <summary>One channel's cabin: the flight time the fake backend synthesizes for it.</summary>
    /// <param name="ChannelId">The channel's id.</param>
    /// <param name="ArrivalMs">The flight time, in ms after the loopback reference.</param>
    public sealed record Way(string ChannelId, double ArrivalMs);

    /// <summary>
    /// Captures <paramref name="way"/> through the fake backend and turns it into a project capture at
    /// <paramref name="pointId"/>. The delay the fake's microphone carries is the way's own arrival; nothing else is.
    /// </summary>
    /// <param name="way">The channel and its flight time.</param>
    /// <param name="pointId">The microphone point.</param>
    /// <param name="bufferDelaySamples">The loopback-and-microphone latency the fake shares, in samples: a different value is
    /// exactly what another round would leave behind.</param>
    /// <param name="kind">What the capture measures.</param>
    /// <param name="sum">The sum kind a verification sum records.</param>
    /// <param name="groupId">The group a sum by id records.</param>
    /// <param name="members">The channels that played in the sum.</param>
    public static async Task<CaptureDocument> CaptureAsync(
        Way way,
        string pointId,
        int bufferDelaySamples = 0,
        CaptureKind kind = CaptureKind.Acoustic,
        SumKind? sum = null,
        string? groupId = null,
        IReadOnlyList<string>? members = null)
    {
        var backend = new FakeAudioBackend(new FakeCaptureSpec(
            ArrivalMs: way.ArrivalMs,
            BufferDelaySamples: bufferDelaySamples,
            NoiseAmplitude: 0.0));
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        NativeCaptureResult result = await service.CaptureAsync(
            new NativeCaptureRequest(
                InputDeviceId: -1,
                OutputDeviceId: -1,
                MicrophoneChannel: 0,
                LoopbackChannel: 1,
                OutputChannel: 0,
                SampleRate: SampleRate,
                SweepLength: SampleRate,
                SweepCount: 1,
                SweepLevelDbfs: 0.0,
                LowFrequencyHz: 20.0,
                HighFrequencyHz: 20_000.0,
                Name: $"{way.ChannelId} {pointId}",
                ChannelId: way.ChannelId,
                PointId: pointId,
                RoundId: RoundId,
                Kind: kind),
            CancellationToken.None);

        return new CaptureDocument(
            Id: $"{way.ChannelId}-{pointId}-{kind}-{sum?.ToString() ?? groupId ?? "raw"}",
            ChannelId: way.ChannelId,
            PointId: pointId,
            RoundId: RoundId,
            Kind: kind,
            Sum: sum,
            SampleRateHz: result.SampleRate,
            PeakIndex: result.PeakIndex,
            ImpulseFloat32Base64: Float32Base64.Encode(result.ImpulseResponse),
            CoherenceFloat32Base64: result.Coherence is { } coherence ? Float32Base64.Encode(coherence) : null,
            HasLoopbackReference: result.HasLoopbackReference,
            IsMinimumPhase: false,
            CalibrationApplied: false,
            LowFrequencyHz: 20.0,
            HighFrequencyHz: 20_000.0,
            Source: CaptureSource.Native,
            MicPeakDbfs: result.MicPeakDbfs,
            LoopbackPeakDbfs: result.LoopbackPeakDbfs,
            Clipping: result.ClippingDetected,
            Quality: new QualityVerdict(CheckStatus.Passed, Array.Empty<QualityCheck>()),
            Distortion: result.Distortion,
            CreatedUtc: DateTimeOffset.UtcNow,
            GroupId: groupId,
            MemberChannelIds: members);
    }
}