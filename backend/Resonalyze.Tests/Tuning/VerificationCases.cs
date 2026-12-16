using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Api.Services;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Verification;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// One channel's raw capture at one microphone point, taken through the <see cref="FakeAudioBackend"/> (Req. 26.1), together
/// with the settings the DSP finally had. The "finally had" is what makes an injected mistake physical: the prediction is
/// built from what the user REPORTED, the measurement from what the DSP actually did, and the two differ exactly where the
/// case injects an error.
/// </summary>
internal sealed record VerificationWay(
    string ChannelId,
    string PointId,
    double[] Impulse,
    int PeakIndex,
    double ReportedDelayMs,
    double ActualDelayMs,
    bool ReportedInvert = false,
    bool ActualInvert = false,
    double GainDb = 0.0,
    double ReportedGainDb = 0.0);

/// <summary>
/// A whole verification case: the raw captures, the reported configuration and the measured sums, all derived from captures
/// the fake backend produced.
/// </summary>
internal sealed record VerificationCaseData(
    CarSetup Car,
    RoundDocument Round,
    ConfigVersion Raw,
    ConfigVersion Reported,
    IReadOnlyList<CaptureDocument> Captures,
    IReadOnlyList<CaptureDocument> Sums);

/// <summary>
/// Builds verification cases from the fake audio backend (Req. 26.1, 18.4). A channel's cabin is its flight time: the fake
/// synthesizes the sweep, its deconvolution and the capture for it, and the impulse that comes back is the raw plant the
/// verification reads. A measured sum is the sum of the channels' impulses under the delays the DSP ACTUALLY had, shifted in
/// the frequency domain so a fractional delay is exact — which is what a microphone recording several channels playing one
/// sweep really is.
/// </summary>
internal static class VerificationCases
{
    /// <summary>The rate every capture runs at.</summary>
    public const int SampleRate = 48_000;

    /// <summary>The round all the captures of a case belong to.</summary>
    public const string RoundId = "r-verify";

    /// <summary>The car's channels and their flight times, for the standard case.</summary>
    public static IReadOnlyList<(string ChannelId, string Name, ChannelRole Role, ChannelSide Side, double ArrivalMs)> StandardChannels { get; } =
        Array.AsReadOnly(new[]
        {
            ("sub", "Sub", ChannelRole.Subwoofer, ChannelSide.Mono, 8.00),
            ("mb-l", "MB L", ChannelRole.Midbass, ChannelSide.Left, 3.00),
            ("mb-r", "MB R", ChannelRole.Midbass, ChannelSide.Right, 3.20)
        });

    /// <summary>
    /// Captures one channel at one point through the fake backend. The driver runs full band, so the junction classes all find
    /// energy, and there is no non-linearity: a verification case is about time and level, not about distortion.
    /// </summary>
    public static async Task<(double[] Impulse, int PeakIndex)> CaptureAsync(string channelId, string pointId, double arrivalMs)
    {
        var backend = new FakeAudioBackend(new FakeCaptureSpec(ArrivalMs: arrivalMs, Hd2Db: -120.0, Hd3Db: -120.0));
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
                Name: $"{channelId} {pointId}",
                ChannelId: channelId,
                PointId: pointId,
                RoundId: RoundId),
            CancellationToken.None);

        return (result.ImpulseResponse, result.PeakIndex);
    }

    /// <summary>
    /// The impulse of several channels playing one sweep together: each channel's raw impulse delayed, gained and possibly
    /// inverted as the DSP ACTUALLY had it, summed. The fractional delay is applied by rotating the spectrum, so 1,38 ms is
    /// exactly 1,38 ms and not a rounded sample count.
    /// </summary>
    /// <param name="ways">The channels that played.</param>
    /// <param name="commonShiftMs">A shift applied to every channel, which is what another round's loopback leaves behind.</param>
    public static (double[] Impulse, int PeakIndex) Sum(
        IReadOnlyList<VerificationWay> ways, double commonShiftMs = 0.0, double noiseDb = 0.0)
    {
        int length = ways[0].Impulse.Length;
        var spectrum = new Complex[length];
        foreach (VerificationWay way in ways)
        {
            var channel = new Complex[length];
            for (int i = 0; i < length; i++)
            {
                channel[i] = new Complex(way.Impulse[i], 0.0);
            }

            Fourier.Forward(channel, FourierOptions.Matlab);

            double delayMs = way.ActualDelayMs + commonShiftMs;
            double sign = way.ActualInvert ? -1.0 : 1.0;
            double gain = Math.Pow(10.0, way.GainDb / 20.0) * sign;
            for (int bin = 0; bin < length; bin++)
            {
                double hz = FrequencyOf(bin, length, SampleRate);
                Complex rotation = Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delayMs / 1000.0);
                double noise = noiseDb > 0.0
                    ? Math.Pow(10.0, noiseDb * Math.Sin(Math.Tau * bin / length) / 20.0)
                    : 1.0;
                spectrum[bin] += channel[bin] * rotation * gain * noise;
            }
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);

        var impulse = new double[length];
        int peakIndex = 0;
        double peak = 0.0;
        for (int i = 0; i < length; i++)
        {
            impulse[i] = spectrum[i].Real;
            double magnitude = Math.Abs(impulse[i]);
            if (magnitude > peak)
            {
                peak = magnitude;
                peakIndex = i;
            }
        }

        return (impulse, peakIndex);
    }

    /// <summary>The signed frequency of one bin of a real transform of <paramref name="length"/> points.</summary>
    public static double FrequencyOf(int bin, int length, int sampleRate) =>
        (bin <= length / 2 ? bin : bin - length) * (double)sampleRate / length;

    /// <summary>One measured sum to build: which sum, which point it is declared at, which point its content really came
    /// from, whether it is predicted from the reported settings or from the ones the DSP actually had, and the common shift.</summary>
    /// <param name="Kind">The sum kind.</param>
    /// <param name="DeclaredPointId">The point the capture says it was taken at.</param>
    /// <param name="ContentPointId">The point its impulse was really built from; null for the declared one.</param>
    /// <param name="UseActual">True measures what the DSP actually did; false measures exactly what was reported, which is the
    /// case where the verification must pass.</param>
    /// <param name="CommonShiftMs">A time shift every member carries, which is what another round's loopback leaves behind.</param>
    /// <param name="NoiseDb">
    /// The peak of the per-bin level ripple the measurement carries, in dB (≤ 0.2 dB in the property). It is applied to the
    /// sum's own spectrum as a smooth ripple over the record, never as a synthetic offset on one bin.
    /// </param>
    public sealed record SumSpec(
        SumKind Kind,
        string DeclaredPointId,
        string? ContentPointId = null,
        bool UseActual = true,
        double CommonShiftMs = 0.0,
        double NoiseDb = 0.0);

    /// <summary>
    /// Assembles the project side of a case: the car, the round, an empty raw version (so nothing is divided out of the
    /// captures), the reported version, and one capture per way plus the sums the test asked for.
    /// </summary>
    public static VerificationCaseData Build(
        IReadOnlyList<VerificationWay> ways,
        IReadOnlyList<SumSpec> sums,
        IReadOnlyList<string> points)
    {
        var channels = ways
            .GroupBy(way => way.ChannelId, StringComparer.Ordinal)
            .Select(group =>
            {
                (string id, string name, var role, var side, _) = StandardChannels
                    .First(channel => string.Equals(channel.ChannelId, group.Key, StringComparison.Ordinal));
                return new ChannelSetup(id, name, 1, role, side, 3.0);
            })
            .OrderBy(channel => channel.ChannelId, StringComparer.Ordinal)
            .ToArray();

        var car = new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(channels));
        var round = new RoundDocument(RoundId, "v0", SampleRate, CaptureSource.Native, DateTimeOffset.UtcNow);

        var raw = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null,
            Array.AsReadOnly(channels.Select(channel => new ChannelConfig(
                channel.ChannelId, 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)).ToArray()));

        var reported = new ConfigVersion(
            "v1", 1, ConfigKind.Manual, DateTimeOffset.UtcNow, "Digitado", null,
            Array.AsReadOnly(ways.GroupBy(way => way.ChannelId, StringComparer.Ordinal).Select(group =>
            {
                VerificationWay first = group.First();
                return new ChannelConfig(
                    group.Key, first.ReportedDelayMs, first.ReportedInvert, first.ReportedGainDb, null, null, null, null,
                    true, DeclaredPeqBank.ConfirmedEmpty);
            }).ToArray()));

        var captures = new List<CaptureDocument>();
        foreach (VerificationWay way in ways)
        {
            captures.Add(RawDocument(way.ChannelId, way.PointId, way.Impulse, way.PeakIndex));
        }

        var sumDocuments = new List<CaptureDocument>();
        foreach (SumSpec spec in sums)
        {
            string contentPoint = spec.ContentPointId ?? spec.DeclaredPointId;
            IReadOnlyList<VerificationWay> members = MembersOf(spec.Kind, ways, contentPoint);
            (double[] impulse, int peak) = spec.UseActual
                ? Sum(members, spec.CommonShiftMs, spec.NoiseDb)
                : ReportedSum(members, spec.CommonShiftMs, spec.NoiseDb);
            sumDocuments.Add(SumDocument(spec.Kind, spec.DeclaredPointId, impulse, peak, members));
        }

        return new VerificationCaseData(
            car, round, raw, reported, Array.AsReadOnly(captures.ToArray()), Array.AsReadOnly(sumDocuments.ToArray()));
    }

    private static (double[] Impulse, int PeakIndex) ReportedSum(
        IReadOnlyList<VerificationWay> members, double commonShiftMs, double noiseDb)
    {
        var reported = members
            .Select(way => way with
            {
                ActualDelayMs = way.ReportedDelayMs,
                ActualInvert = way.ReportedInvert,
                GainDb = way.ReportedGainDb
            })
            .ToArray();
        return Sum(reported, commonShiftMs, noiseDb);
    }

    private static IReadOnlyList<VerificationWay> MembersOf(
        SumKind kind, IReadOnlyList<VerificationWay> ways, string pointId)
    {
        var atPoint = ways
            .Where(way => string.Equals(way.PointId, pointId, StringComparison.Ordinal))
            .ToArray();

        return kind switch
        {
            SumKind.SubMidbassLeft => atPoint
                .Where(way => way.ChannelId is "sub" or "mb-l").OrderBy(way => way.ChannelId, StringComparer.Ordinal).ToArray(),
            SumKind.SubMidbassRight => atPoint
                .Where(way => way.ChannelId is "sub" or "mb-r").OrderBy(way => way.ChannelId, StringComparer.Ordinal).ToArray(),
            SumKind.FrontLeftRight => atPoint
                .Where(way => way.ChannelId is "mb-l" or "mb-r").OrderBy(way => way.ChannelId, StringComparer.Ordinal).ToArray(),
            _ => atPoint.OrderBy(way => way.ChannelId, StringComparer.Ordinal).ToArray()
        };
    }

    private static CaptureDocument RawDocument(string channelId, string pointId, double[] impulse, int peakIndex) =>
        new(
            Id: $"raw-{channelId}-{pointId}",
            ChannelId: channelId,
            PointId: pointId,
            RoundId: RoundId,
            Kind: CaptureKind.Acoustic,
            Sum: null,
            SampleRateHz: SampleRate,
            PeakIndex: peakIndex,
            ImpulseFloat32Base64: Float32Base64.Encode(impulse),
            CoherenceFloat32Base64: null,
            HasLoopbackReference: true,
            IsMinimumPhase: false,
            CalibrationApplied: false,
            LowFrequencyHz: 20.0,
            HighFrequencyHz: 20_000.0,
            Source: CaptureSource.Native,
            MicPeakDbfs: -6.0,
            LoopbackPeakDbfs: -6.0,
            Clipping: false,
            Quality: new QualityVerdict(CheckStatus.Passed, Array.Empty<QualityCheck>()),
            Distortion: null,
            CreatedUtc: DateTimeOffset.UtcNow);

    private static CaptureDocument SumDocument(
        SumKind kind,
        string pointId,
        double[] impulse,
        int peakIndex,
        IReadOnlyList<VerificationWay> members) =>
        new(
            Id: $"sum-{kind}-{pointId}",
            ChannelId: members[0].ChannelId,
            PointId: pointId,
            RoundId: RoundId,
            Kind: CaptureKind.VerificationSum,
            Sum: kind,
            SampleRateHz: SampleRate,
            PeakIndex: peakIndex,
            ImpulseFloat32Base64: Float32Base64.Encode(impulse),
            CoherenceFloat32Base64: null,
            HasLoopbackReference: true,
            IsMinimumPhase: false,
            CalibrationApplied: false,
            LowFrequencyHz: 20.0,
            HighFrequencyHz: 20_000.0,
            Source: CaptureSource.Native,
            MicPeakDbfs: -6.0,
            LoopbackPeakDbfs: -6.0,
            Clipping: false,
            Quality: new QualityVerdict(CheckStatus.Passed, Array.Empty<QualityCheck>()),
            Distortion: null,
            CreatedUtc: DateTimeOffset.UtcNow,
            GroupId: null,
            MemberChannelIds: Array.AsReadOnly(members.Select(member => member.ChannelId).ToArray()));
}

/// <summary>Builds the <see cref="VerificationInputs"/> a case's tests hand the service.</summary>
internal static class VerificationCaseInputs
{
    public const double MismatchedChannelDelayMs = 13.8;

    public const double CorrectChannelDelayMs = 1.38;

    public static VerificationInputs Of(VerificationCaseData data, IReadOnlyList<string>? targetSumIds = null) =>
        new(
            new ProjectSnapshot(data.Car, new[] { data.Round }, new[] { data.Raw, data.Reported }, Array.Empty<ProtocolCapture>()),
            data.Captures.Concat(data.Sums).ToArray(),
            new VerificationContext(
                Intent: "NewTuning",
                PresetConfigVersionId: null,
                RoundId: VerificationCases.RoundId,
                RoundConfigVersionId: data.Raw.Id,
                AppliedConfigVersionId: data.Reported.Id,
                BaseConfigVersionId: null),
            data.Reported.Channels,
            DeviceProfile.FromPreset("steg-ss-dsp12"),
            Array.Empty<VariantDocument>(),
            targetSumIds);
}