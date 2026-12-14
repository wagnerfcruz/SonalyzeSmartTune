using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// What one verification comparison measured (Req. 23.5): one of the four predefined sums, or a channel/group named by id
/// with an identifiable composition. The group ids the protocol knows are <c>L</c> (the left side), <c>R</c> (the right
/// side) and <c>ALL</c> (the whole system); any other id resolves to the channels a variant names as its members.
/// </summary>
/// <param name="Kind">The predefined sum, or null for a channel or group named by id.</param>
/// <param name="ChannelOrGroupId">The channel or group id when <paramref name="Kind"/> is null; null for a predefined
/// sum.</param>
/// <param name="MemberChannelIds">The channels that played together, in the order they are read; never null for a
/// predefined sum.</param>
public sealed record SumTarget(
    SumKind? Kind,
    string? ChannelOrGroupId,
    IReadOnlyList<string> MemberChannelIds)
{
    /// <summary>The left side's group id.</summary>
    public const string LeftGroupId = "L";

    /// <summary>The right side's group id.</summary>
    public const string RightGroupId = "R";

    /// <summary>The whole system's group id.</summary>
    public const string AllGroupId = "ALL";

    /// <summary>A stable key for ordering and de-duplication: the sum name, or the group id.</summary>
    public string Key => Kind?.ToString() ?? ChannelOrGroupId ?? string.Empty;

    /// <summary>The target measured by a capture that carries <paramref name="sum"/> in <paramref name="roundId"/>.</summary>
    /// <param name="sum">The sum the capture recorded.</param>
    /// <param name="car">The car, whose channels give the side groups.</param>
    /// <exception cref="ArgumentNullException"><paramref name="sum"/> or <paramref name="car"/> is null.</exception>
    public static SumTarget FromSum(SumKind sum, CarSetup car) =>
        new(sum, null, MembersOf(sum, car));

    /// <summary>
    /// The channels a predefined sum plays, in a deterministic order. Each bass sum holds the subwoofer with that side's
    /// midbass; the front left/right sum holds the front block — the midbass, the midrange and the tweeter on each side;
    /// the system holds the front block and the subwoofer. The rear fill is left out of every sum: it is ambience, not part
    /// of the stage the user is comparing (Req. 17).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="car"/> is null.</exception>
    public static IReadOnlyList<string> MembersOf(SumKind sum, CarSetup car)
    {
        ArgumentNullException.ThrowIfNull(car);

        var members = new List<string>();
        foreach (ChannelSetup channel in car.Channels.OrderBy(c => c.ChannelId, StringComparer.Ordinal))
        {
            bool included = sum switch
            {
                SumKind.SubMidbassLeft => IsSub(channel) || IsMidbassOn(channel, ChannelSide.Left),
                SumKind.SubMidbassRight => IsSub(channel) || IsMidbassOn(channel, ChannelSide.Right),
                SumKind.FrontLeftRight => IsFrontBlock(channel),
                SumKind.System => IsFrontBlock(channel) || IsSub(channel),
                _ => false
            };
            if (included)
            {
                members.Add(channel.ChannelId);
            }
        }

        return Array.AsReadOnly(members.ToArray());
    }

    /// <summary>
    /// The side group's channels: every car channel on <paramref name="side"/> EXCEPT the rear fill, ordered by id. A mono
    /// channel belongs to neither side group; the system's own sum is the one that carries it. The rear fill is left out for
    /// the same reason <see cref="MembersOf"/> leaves it out of every predefined sum — it is ambience, not part of the stage
    /// the user is comparing (Req. 16.5, 23.5) — and leaving it in here made the "L" and "R" groups disagree with
    /// <see cref="MembersOf"/> about what a side is.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="car"/> is null.</exception>
    public static IReadOnlyList<string> SideMembers(ChannelSide side, CarSetup car)
    {
        ArgumentNullException.ThrowIfNull(car);
        return Array.AsReadOnly(car.Channels
            .Where(channel => channel.Side == side && channel.Role != ChannelRole.Rear)
            .OrderBy(channel => channel.ChannelId, StringComparer.Ordinal)
            .Select(channel => channel.ChannelId)
            .ToArray());
    }

    /// <summary>
    /// Resolves a capture's target from its own metadata: its <see cref="SumKind"/> when it carries one, otherwise the
    /// channel or group id it declares with its members. False when the capture identifies neither.
    /// </summary>
    /// <param name="sum">The capture's sum kind; null for a channel or group.</param>
    /// <param name="channelOrGroupId">The capture's group id.</param>
    /// <param name="members">The channels the capture declares as members.</param>
    /// <param name="car">The car, for the predefined sums' own composition.</param>
    /// <param name="target">The resolved target.</param>
    public static bool TryResolve(
        SumKind? sum,
        string? channelOrGroupId,
        IReadOnlyList<string>? members,
        CarSetup car,
        out SumTarget target)
    {
        ArgumentNullException.ThrowIfNull(car);

        if (sum is { } kind)
        {
            target = FromSum(kind, car);
            return true;
        }

        string? id = string.IsNullOrWhiteSpace(channelOrGroupId) ? null : channelOrGroupId.Trim();
        if (id is null)
        {
            target = new SumTarget(null, null, Array.Empty<string>());
            return false;
        }

        IReadOnlyList<string> resolved = id switch
        {
            LeftGroupId => SideMembers(ChannelSide.Left, car),
            RightGroupId => SideMembers(ChannelSide.Right, car),
            AllGroupId => MembersOf(SumKind.System, car),
            _ => members is { Count: > 0 }
                ? Array.AsReadOnly(members.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray())
                : Array.AsReadOnly(new[] { id })
        };

        target = new SumTarget(null, id, resolved);
        return resolved.Count > 0;
    }

    private static bool IsSub(ChannelSetup channel) => channel.Role == ChannelRole.Subwoofer;

    /// <summary>The front block: the midbass, the midrange and the tweeter on either side. A subwoofer is named by its own
    /// sum, and the rear fill belongs to no verification sum.</summary>
    private static bool IsFrontBlock(ChannelSetup channel) =>
        channel.Role is ChannelRole.Midbass or ChannelRole.Midrange or ChannelRole.Tweeter;

    private static bool IsMidbassOn(ChannelSetup channel, ChannelSide side) =>
        channel.Role == ChannelRole.Midbass && channel.Side == side;
}
