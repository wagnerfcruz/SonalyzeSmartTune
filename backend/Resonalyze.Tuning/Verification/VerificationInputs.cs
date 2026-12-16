using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// Everything the verification reads (Req. 23.1): the project as the engine sees it, the round's captures — the raw ones
/// the prediction simulates and the verification sums it compares — the version applied to the DSP, the profile and the
/// session intent. It is built by the caller, so the service itself never touches the session.
/// </summary>
/// <param name="Project">The car, its rounds, its configuration versions and its captures' verdicts.</param>
/// <param name="Captures">The round's captures, raw and verification sums alike.</param>
/// <param name="Context">The session intent and the version references the report echoes back.</param>
/// <param name="AppliedChannels">The channel settings of the applied version; empty when the version does not say.</param>
/// <param name="Profile">The active device profile, whose grid the variant levels are stepped on.</param>
/// <param name="Variants">The project's variants, for the A/B; empty when none was saved.</param>
/// <param name="TargetSumIds">
/// The captures the user asked to verify, by id; null or empty verifies every verification sum of the round.
/// </param>
/// <param name="PlantRoundId">
/// The round the PLANTS are read from: the acquisition round, whose individual captures measured the cabin before the
/// sheet was applied. Null means the verification round itself. The sums always come from
/// <see cref="VerificationContext.RoundId"/>; a project that applied a sheet records its sums in a new round, and reading
/// the plants from THAT round would leave the prediction with no cabin at all.
/// </param>
/// <param name="FrameworkDb">
/// The bar, in dB, a measured sum must reach for the comparison to be read at all: a band whose measured level sits this far
/// below the prediction's peak in its band has no level to compare, and the band is reported as unavailable rather than as a
/// 0 dB error. −120 dB by default, low enough that no honest prediction falls under it.
/// </param>
public sealed record VerificationInputs(
    ProjectSnapshot Project,
    IReadOnlyList<CaptureDocument> Captures,
    VerificationContext Context,
    IReadOnlyList<ChannelConfig> AppliedChannels,
    Profiles.DeviceProfile Profile,
    IReadOnlyList<VariantDocument> Variants,
    IReadOnlyList<string>? TargetSumIds = null,
    double FrameworkDb = -120.0,
    string? PlantRoundId = null)
{
    /// <summary>The car's channels, ordered by id.</summary>
    public IReadOnlyList<ChannelSetup> OrderedChannels =>
        Project.Car.Channels.OrderBy(channel => channel.ChannelId, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// The round the plants are read from: the acquisition round when the caller names one, otherwise the round the sums
    /// belong to. The two are the same in a project that has not applied a sheet yet.
    /// </summary>
    public string PlantRound => string.IsNullOrWhiteSpace(PlantRoundId) ? Context.RoundId : PlantRoundId;

    /// <summary>The applied settings of <paramref name="channelId"/>; null when the version says nothing about it.</summary>
    public ChannelConfig? AppliedConfig(string channelId) =>
        AppliedChannels.FirstOrDefault(config => string.Equals(config.ChannelId, channelId, StringComparison.Ordinal));

    /// <summary>The channel's role by id; null when the car does not have it.</summary>
    public ChannelRole? RoleOf(string channelId) => Project.Channel(channelId)?.Role;

    /// <summary>The channel's side by id; null when the car does not have it.</summary>
    public ChannelSide? SideOf(string channelId) => Project.Channel(channelId)?.Side;
}
