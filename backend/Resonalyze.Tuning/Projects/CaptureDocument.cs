using System.Text.Json.Serialization;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Projects;

/// <summary>One capture (Captura) as the project stores it (Req. 4.1): the transfer impulse response of a channel at a
/// microphone point, with t = 0 at the loopback reference, and its metadata.</summary>
/// <param name="Id">Unique within the project; loading the project restores the capture in the measurement session under
/// this id (Req. 4.2).</param>
/// <param name="ChannelId">The channel played, by its <see cref="ChannelSetup.ChannelId"/>.</param>
/// <param name="PointId">The microphone point: p1–p9 for the driver, pa1–pa3 for the passenger.</param>
/// <param name="RoundId">The round the capture belongs to.</param>
/// <param name="Kind">What the capture measured.</param>
/// <param name="Sum">The sum a <see cref="CaptureKind.VerificationSum"/> capture measured; null for the other kinds.</param>
/// <param name="SampleRateHz">The sample rate of the impulse response.</param>
/// <param name="PeakIndex">The sample index of the impulse response's peak.</param>
/// <param name="ImpulseFloat32Base64">The impulse response as little-endian float32 samples encoded in base64, with sample 0
/// at t = 0.</param>
/// <param name="CoherenceFloat32Base64">The coherence γ² (0 to 1) of each FFT bin of the impulse response, as little-endian
/// float32 values encoded in base64; null when the capture carries none, as REW exports do not (Req. 9.8).</param>
/// <param name="HasLoopbackReference">t = 0 is the loopback reference, so arrival times are absolute.</param>
/// <param name="IsMinimumPhase">The impulse response is a minimum-phase version without its arrival time; such captures
/// are never summed (Req. 10.10).</param>
/// <param name="CalibrationApplied">A microphone calibration was applied; REW imports carry none (Req. 9.8).</param>
/// <param name="LowFrequencyHz">The lower edge of the measured band, in Hz.</param>
/// <param name="HighFrequencyHz">The upper edge of the measured band, in Hz.</param>
/// <param name="Source">Where the capture comes from.</param>
/// <param name="MicPeakDbfs">The microphone peak during the capture; null when unknown, as for REW imports.</param>
/// <param name="LoopbackPeakDbfs">The loopback peak during the capture; null when unknown.</param>
/// <param name="Clipping">The audio backend reported clipping; null when unknown.</param>
/// <param name="Quality">The quality gate's verdict (Req. 10.1); null until the capture is evaluated.</param>
/// <param name="Distortion">The harmonic distortion of a native capture (Req. 8.2); null when not analyzed, as for REW
/// imports (Req. 9.8).</param>
/// <param name="CreatedUtc">When the capture was taken or imported, in UTC.</param>
/// <param name="Processing">The electrical stages already removed from the impulse, and the profile and law revisions the
/// removal used; null for a capture taken without such compensation (Req. 11.12).</param>
/// <param name="Quantity">What the capture is a magnitude of, for a statistical or non-phase capture; null for a complex
/// measurement.</param>
/// <param name="GroupId">The channel or group the capture measured, when it is a sum; null for a single channel.</param>
/// <param name="MemberChannelIds">The channels that played in the capture, for a sum; null for a single channel.</param>
public sealed record CaptureDocument(
    string Id,
    string ChannelId,
    string PointId,
    string RoundId,
    CaptureKind Kind,
    SumKind? Sum,
    int SampleRateHz,
    int PeakIndex,
    string ImpulseFloat32Base64,
    string? CoherenceFloat32Base64,
    bool HasLoopbackReference,
    bool IsMinimumPhase,
    bool CalibrationApplied,
    double LowFrequencyHz,
    double HighFrequencyHz,
    CaptureSource Source,
    double? MicPeakDbfs,
    double? LoopbackPeakDbfs,
    bool? Clipping,
    QualityVerdict? Quality,
    DistortionRecord? Distortion,
    DateTimeOffset CreatedUtc,
    CaptureProcessing? Processing = null,
    string? Quantity = null,
    string? GroupId = null,
    IReadOnlyList<string>? MemberChannelIds = null);

/// <summary>
/// The electrical stages already removed from a capture, and the revisions that describe the removal (Req. 11.12): what a
/// later prediction must NOT divide out again. A capture taken through the native path with a protective high-pass
/// compensated has that stage listed, so the deembedding removes only what is still in it.
/// </summary>
/// <param name="CompensatedStageIds">The stages already removed, by <see cref="StageIds"/>.</param>
/// <param name="RealizationRateHz">The rate the electrical compensation was realized at, in Hz.</param>
/// <param name="ProfileRevision">A stable string naming the profile the compensation was made with.</param>
/// <param name="RotationLawRevision">A stable string naming the rotation law used, when a rotation was among the stages;
/// null otherwise.</param>
public sealed record CaptureProcessing(
    IReadOnlyList<string> CompensatedStageIds,
    int RealizationRateHz,
    string ProfileRevision,
    string? RotationLawRevision = null)
{
    /// <summary>No stage removed: the capture is whole.</summary>
    public static CaptureProcessing None(int realizationRateHz) =>
        new(Array.Empty<string>(), realizationRateHz, string.Empty);

    /// <summary>True when <paramref name="stageId"/> was already removed from the capture.</summary>
    public bool HasCompensated(string stageId) => CompensatedStageIds.Contains(stageId, StringComparer.Ordinal);
}

/// <summary>The ids of the stages a capture can record as already removed.</summary>
public static class StageIds
{
    /// <summary>The protective high-pass <see cref="Resonalyze.Api.Services.NativeCaptureService"/> applies to a native
    /// capture.</summary>
    public const string ProtectiveHighPass = "protectiveHighPass";

    /// <summary>The declared crossovers the capture was taken through.</summary>
    public const string Crossover = "crossover";

    /// <summary>The phase rotation the capture was taken through.</summary>
    public const string Rotation = "rotation";

    /// <summary>The dialled all-pass the capture was taken through.</summary>
    public const string AllPass = "allPass";

    /// <summary>The declared PEQ bank the capture was taken through.</summary>
    public const string PeqBank = "peqBank";
}

/// <summary>Where a capture or a round comes from. Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CaptureSource>))]
public enum CaptureSource
{
    /// <summary>Captured by SmartTune against its own loopback.</summary>
    Native = 0,

    /// <summary>Imported from a REW "Impulse response as text" export (Req. 9).</summary>
    Rew = 1,

    /// <summary>Generated by the synthetic suite, for demonstrations and tests.</summary>
    Synthetic = 2
}

/// <summary>What a capture measured. Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CaptureKind>))]
public enum CaptureKind
{
    /// <summary>A driver through the cabin to the measurement microphone.</summary>
    Acoustic = 0,

    /// <summary>A DSP output wired straight to the audio interface's input, for the electrical fingerprint (Req. 12.1).</summary>
    Electrical = 1,

    /// <summary>Several channels playing together with an applied configuration, to compare with the predicted sum
    /// (Req. 23.1).</summary>
    VerificationSum = 2
}

/// <summary>The sums measured to verify an applied configuration (Req. 23.1). Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SumKind>))]
public enum SumKind
{
    /// <summary>The subwoofer with the left midbass.</summary>
    SubMidbassLeft = 0,

    /// <summary>The subwoofer with the right midbass.</summary>
    SubMidbassRight = 1,

    /// <summary>The front left side with the front right side.</summary>
    FrontLeftRight = 2,

    /// <summary>The whole system.</summary>
    System = 3
}
