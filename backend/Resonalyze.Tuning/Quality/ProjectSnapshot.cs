using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Quality;

/// <summary>
/// What the protocol, the declared filters and the gate context read from one project (Req. 11.4–11.8): the car, its
/// rounds, its configuration versions and the captures with the verdicts already known. It is a read-only view built by
/// the caller, so the pure services never need the session or the repository.
/// </summary>
/// <param name="Car">The car's channels, steering side and listening position.</param>
/// <param name="Rounds">The measurement rounds, in the order they were taken.</param>
/// <param name="ConfigVersions">v0, v1, … in sequence order.</param>
/// <param name="Captures">Every capture with its channel, point and verdict.</param>
public sealed record ProjectSnapshot(
    CarSetup Car,
    IReadOnlyList<RoundDocument> Rounds,
    IReadOnlyList<ConfigVersion> ConfigVersions,
    IReadOnlyList<ProtocolCapture> Captures)
{
    /// <summary>The round with <paramref name="roundId"/>; null when the project has none.</summary>
    public RoundDocument? Round(string? roundId) =>
        string.IsNullOrWhiteSpace(roundId)
            ? null
            : Rounds.FirstOrDefault(round => string.Equals(round.Id, roundId, StringComparison.Ordinal));

    /// <summary>The configuration version with <paramref name="versionId"/>; null when the project has none.</summary>
    public ConfigVersion? ConfigVersion(string? versionId) =>
        string.IsNullOrWhiteSpace(versionId)
            ? null
            : ConfigVersions.FirstOrDefault(version => string.Equals(version.Id, versionId, StringComparison.Ordinal));

    /// <summary>The configuration version the round <paramref name="roundId"/> ran under.</summary>
    public ConfigVersion? ConfigVersionOfRound(string? roundId) => ConfigVersion(Round(roundId)?.ConfigVersionId);

    /// <summary>The channel's settings in <paramref name="configVersion"/>; null when the version says nothing about it.</summary>
    public ChannelConfig? ChannelConfigFor(string? configVersionId, string? channelId)
    {
        if (string.IsNullOrWhiteSpace(channelId))
        {
            return null;
        }

        return ConfigVersion(configVersionId)?.Channels
            .FirstOrDefault(channel => string.Equals(channel.ChannelId, channelId, StringComparison.Ordinal));
    }

    /// <summary>Whether the round declared the channel's active filters (Req. 11.4); null when the project does not say,
    /// as when the round or the version is not known.</summary>
    public bool? FiltersDeclared(string? roundId, string? channelId)
    {
        ChannelConfig? config = ChannelConfigFor(ConfigVersionOfRound(roundId)?.Id, channelId);
        return config?.FiltersDeclared;
    }

    /// <summary>
    /// The chain declared for <paramref name="channelId"/> in <paramref name="roundId"/>; a transparent chain when the
    /// project does not say, so a caller always has something to divide by.
    /// </summary>
    public DeclaredChain DeclaredChainFor(string? roundId, string? channelId)
    {
        ChannelConfig? config = ChannelConfigFor(ConfigVersionOfRound(roundId)?.Id, channelId);
        return config is null ? DeclaredChain.Transparent : DeclaredChain.From(config, role: Channel(channelId)?.Role);
    }

    /// <summary>
    /// The residual chain of <paramref name="channelId"/> in <paramref name="roundId"/>: the declared chain with the
    /// stages the capture <paramref name="captureId"/> already had removed taken out, so a division removes each
    /// electrical stage once (Req. 11.12). Without a capture id it is the whole declared chain.
    /// </summary>
    /// <exception cref="ArgumentNullException">A capture in <paramref name="captures"/> is null.</exception>
    public DeclaredChain ResidualChainFor(string? roundId, string? channelId, string? captureId, IReadOnlyList<CaptureDocument> captures)
    {
        ArgumentNullException.ThrowIfNull(captures);

        DeclaredChain chain = DeclaredChainFor(roundId, channelId);
        if (string.IsNullOrWhiteSpace(captureId))
        {
            return chain;
        }

        CaptureDocument? capture = captures
            .FirstOrDefault(candidate => string.Equals(candidate.Id, captureId, StringComparison.Ordinal));
        return ChainDeembedder.Residual(chain, capture?.Processing);
    }

    /// <summary>The channel's setup by id; null when the car has none.</summary>
    public ChannelSetup? Channel(string? channelId) =>
        string.IsNullOrWhiteSpace(channelId)
            ? null
            : Car.Channels.FirstOrDefault(channel => string.Equals(channel.ChannelId, channelId, StringComparison.Ordinal));
}
