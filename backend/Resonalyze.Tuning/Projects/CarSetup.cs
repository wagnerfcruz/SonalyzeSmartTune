using System.Text.Json.Serialization;

namespace Resonalyze.Tuning.Projects;

/// <summary>The car: the seats the tune serves, the side the driver sits on and the DSP outputs in use.</summary>
/// <param name="ListeningPosition"><see cref="Tuning.ListeningPosition.Driver"/> in every new project (Req. 3.1);
/// <see cref="Tuning.ListeningPosition.Both"/> adds the passenger's points pa1–pa3 (Req. 3.3).</param>
/// <param name="Steering">The side the driver sits on.</param>
/// <param name="Channels">The DSP outputs in use, in display order, each with an id unique within the project.</param>
public sealed record CarSetup(
    ListeningPosition ListeningPosition,
    SteeringSide Steering,
    IReadOnlyList<ChannelSetup> Channels);

/// <summary>One DSP output and the driver it feeds (a Canal).</summary>
/// <param name="ChannelId">Stable id within the project, e.g. "sub"; configuration versions, variants and captures refer to
/// the channel by it.</param>
/// <param name="DisplayName">The name shown to the user, e.g. "Subwoofer".</param>
/// <param name="DspOutput">The number of the DSP output that feeds the driver.</param>
/// <param name="Role">What the driver plays.</param>
/// <param name="Side">Left or right; mono for the subwoofer.</param>
/// <param name="TapeDistanceCm">Tape-measured distance from the driver to the listening position, in cm; null when not
/// measured. The sub solver compares its candidate delays with these distances (Req. 14.8).</param>
public sealed record ChannelSetup(
    string ChannelId,
    string DisplayName,
    int DspOutput,
    ChannelRole Role,
    ChannelSide Side,
    double? TapeDistanceCm);

/// <summary>The side of the car the driver sits on. Stored and exchanged as text ("Lhd", "Rhd").</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SteeringSide>))]
public enum SteeringSide
{
    /// <summary>Left-hand drive: the driver sits on the left.</summary>
    Lhd = 0,

    /// <summary>Right-hand drive: the driver sits on the right.</summary>
    Rhd = 1
}

/// <summary>What a channel's driver plays. Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChannelRole>))]
public enum ChannelRole
{
    Tweeter = 0,

    Midrange = 1,

    Midbass = 2,

    Subwoofer = 3,

    /// <summary>A rear door used only as fill: low level and about 15 ms after the front, outside the front junctions,
    /// the left/right symmetry and the front gain balance (Req. 17).</summary>
    Rear = 4
}

/// <summary>The side a channel plays from. Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChannelSide>))]
public enum ChannelSide
{
    Left = 0,

    Right = 1,

    /// <summary>One channel for both sides, such as the trunk subwoofer.</summary>
    Mono = 2
}
