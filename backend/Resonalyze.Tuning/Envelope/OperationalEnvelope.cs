namespace Resonalyze.Tuning.Envelope;

/// <summary>
/// The operational envelope of one channel (T20): what the chain can deliver before it stops behaving linearly, per
/// stage, each limit with its origin. The envelope never certifies what it did not measure: a limit is
/// <see cref="LimitOrigin.Measured"/> only when a supervised test observed it on this car, and the acoustic readings the
/// app already takes — the ADC peak and the acoustic THD — never certify excursion, temperature or amplifier clipping.
/// </summary>
/// <param name="ChannelId">The channel the envelope belongs to, by <c>ChannelSetup.ChannelId</c>.</param>
/// <param name="DigitalHeadroomDb">The digital reserve of the DSP's output, in dB below full scale; null when unknown.</param>
/// <param name="ElectricalHeadroomDb">The electrical reserve of the amplification stage, in dB below its clipping point;
/// null when unknown.</param>
/// <param name="MaxGainCeilingDb">How much gain the chain still accepts before the electrical reserve runs out, in dB;
/// the ceiling the future Auto-EQ (T22) must respect. Null when unknown.</param>
/// <param name="CompressionOnsetDb">The output level where compression was first observed, in dB; null when not observed.</param>
/// <param name="ClippingOnsetDb">The output level where clipping was first observed, in dB; null when not observed.</param>
/// <param name="TestedRangeDb">The output range the supervised test actually covered, in dB; null when no test ran.</param>
/// <param name="TestedRangeOrigin">How far <paramref name="TestedRangeDb"/> is trusted.</param>
public sealed record ChannelEnvelope(
    string ChannelId,
    StageLimit DigitalHeadroomDb,
    StageLimit ElectricalHeadroomDb,
    StageLimit MaxGainCeilingDb,
    StageLimit CompressionOnsetDb,
    StageLimit ClippingOnsetDb,
    StageLimit TestedRangeDb)
{
    /// <summary>An envelope with every limit unknown, for a channel no test has covered.</summary>
    public static ChannelEnvelope Unknown(string channelId) => new(
        channelId,
        StageLimit.Unknown,
        StageLimit.Unknown,
        StageLimit.Unknown,
        StageLimit.Unknown,
        StageLimit.Unknown,
        StageLimit.Unknown);
}

/// <summary>
/// The whole car's envelope (T20): one <see cref="ChannelEnvelope"/> per channel, built from the
/// <see cref="GainStageMap"/> and the supervised tests. The envelope is what a gain change is judged against, and the
/// presets invalidated by a shared-control change are listed by <see cref="SharedControlInvalidation"/>.
/// </summary>
/// <param name="Channels">One envelope per channel of the map.</param>
public sealed record OperationalEnvelope(IReadOnlyList<ChannelEnvelope> Channels)
{
    /// <summary>The envelope of <paramref name="channelId"/>; null when the envelope has none.</summary>
    public ChannelEnvelope? Channel(string channelId) =>
        Channels.FirstOrDefault(channel =>
            string.Equals(channel.ChannelId, channelId, StringComparison.Ordinal));

    /// <summary>An envelope with no channel: every limit unknown.</summary>
    public static OperationalEnvelope Empty { get; } = new(Array.Empty<ChannelEnvelope>());
}

/// <summary>
/// The presets a change of one physical gain control invalidates (T20): every configuration version and variant whose
/// channels sit behind the control. The rule is stated in code, not in a comment: changing a control moves every channel
/// wired to it, so every preset that uses any of those channels is invalidated. A control that feeds a single channel
/// therefore invalidates only that channel's presets — it still invalidates them, because the level they were tuned at
/// moved with the dial.
/// </summary>
public static class SharedControlInvalidation
{
    /// <summary>
    /// The ids of every configuration version and variant a change of <paramref name="controlId"/> invalidates: those
    /// whose channels sit behind the control. A control the map does not know, or one that feeds no channel of any
    /// version or variant, invalidates nothing.
    /// </summary>
    /// <param name="map">The chain's map, with the control and the channels it feeds.</param>
    /// <param name="controlId">The control being changed.</param>
    /// <param name="configVersions">The project's configuration versions, v0, v1, …</param>
    /// <param name="variants">The project's variants kept for A/B listening.</param>
    public static SharedControlInvalidationResult Of(
        GainStageMap map,
        string controlId,
        IReadOnlyList<ConfigVersionRef> configVersions,
        IReadOnlyList<VariantRef> variants)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(configVersions);
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentException.ThrowIfNullOrWhiteSpace(controlId);

        IReadOnlyList<string> channels = map.ChannelsOf(controlId);
        var invalidatedVersions = new List<string>();
        var invalidatedVariants = new List<string>();
        foreach (ConfigVersionRef version in configVersions)
        {
            if (version.Channels.Any(channel => Contains(channels, channel)))
            {
                invalidatedVersions.Add(version.Id);
            }
        }

        foreach (VariantRef variant in variants)
        {
            if (variant.Channels.Any(channel => Contains(channels, channel)))
            {
                invalidatedVariants.Add(variant.Id);
            }
        }

        return new SharedControlInvalidationResult(
            controlId,
            Array.AsReadOnly(channels.ToArray()),
            Array.AsReadOnly(invalidatedVersions.ToArray()),
            Array.AsReadOnly(invalidatedVariants.ToArray()));
    }

    private static bool Contains(IReadOnlyList<string> channels, string channelId)
    {
        foreach (string channel in channels)
        {
            if (string.Equals(channel, channelId, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>The channels a configuration version carries, by id — the shape <see cref="SharedControlInvalidation"/>
/// reads, so the rule stays pure and the project's own records stay out of it.</summary>
public sealed record ConfigVersionRef(string Id, IReadOnlyList<string> Channels);

/// <summary>The channels a variant carries, by id.</summary>
public sealed record VariantRef(string Id, IReadOnlyList<string> Channels);

/// <summary>
/// What a change of one physical gain control invalidates (T20): the control, the channels it feeds and the ids of every
/// configuration version and variant that uses any of them.
/// </summary>
/// <param name="ControlId">The control being changed.</param>
/// <param name="Channels">The channels the control feeds.</param>
/// <param name="InvalidatedConfigVersionIds">The configuration versions the change invalidates, in the order they were
/// given.</param>
/// <param name="InvalidatedVariantIds">The variants the change invalidates, in the order they were given.</param>
public sealed record SharedControlInvalidationResult(
    string ControlId,
    IReadOnlyList<string> Channels,
    IReadOnlyList<string> InvalidatedConfigVersionIds,
    IReadOnlyList<string> InvalidatedVariantIds);
