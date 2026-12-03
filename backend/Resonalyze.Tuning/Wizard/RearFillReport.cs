using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Wizard;

/// <summary>One rear channel's fill plan (design C4, Req. 17). The rear never enters the front's junctions, its left/right
/// symmetry or its gain balance; it is only told where to sit and how quietly to play.</summary>
/// <param name="ChannelId">The rear channel's id.</param>
/// <param name="DelayMs">The output delay, in ms, on the device's own grid (Req. 17.2).</param>
/// <param name="DelayTicks">The same delay in device ticks.</param>
/// <param name="GainDb">The output gain, in dB, within [−15, −10] below the front's level (Req. 17.2).</param>
/// <param name="HighPass">The protection high-pass; never null (Req. 17.2).</param>
/// <param name="FrontArrivalMs">The front's aligned arrival this channel was told to follow, in ms.</param>
/// <param name="RearArrivalMs">The rear's own acoustic arrival, in ms.</param>
/// <param name="EffectiveOffsetMs">The offset this channel actually delivers: its delayed arrival minus the front's, in
/// ms (Req. 17.3).</param>
/// <param name="Capped">True when the delay wanted more than the device's ceiling and was clamped to it (Req. 17.3).</param>
/// <param name="InvadesStage">True when the delivered offset is below 10 ms, which pulls the stage back (Req. 17.4).</param>
public sealed record RearChannelPlan(
    string ChannelId,
    double DelayMs,
    int DelayTicks,
    double GainDb,
    FilterSetting HighPass,
    double FrontArrivalMs,
    double RearArrivalMs,
    double EffectiveOffsetMs,
    bool Capped,
    bool InvadesStage)
{
    public double AbsoluteGainDb { get; init; }
}

/// <summary>The rear fill's answer (Req. 17): one plan per rear channel, plus what the user should know about the ones the
/// ceiling could not satisfy.</summary>
/// <param name="Channels">One plan per rear channel, ordered by channel id.</param>
/// <param name="Warnings">The stage-invasion warnings and any ceiling note, in Portuguese (Req. 17.4).</param>
public sealed record RearFillReport(
    IReadOnlyList<RearChannelPlan> Channels,
    IReadOnlyList<WizardMessage> Warnings)
{
    /// <summary>The plan of the rear channel with <paramref name="channelId"/>, or null when it has none.</summary>
    public RearChannelPlan? PlanOf(string channelId) =>
        Channels.FirstOrDefault(channel => string.Equals(channel.ChannelId, channelId, StringComparison.Ordinal));
}
