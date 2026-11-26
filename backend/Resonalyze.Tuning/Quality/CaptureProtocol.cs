using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Quality;

/// <summary>One capture the protocol counts: which channel, at which microphone point, with the gate's verdict on it
/// (Req. 11.8). A capture with no verdict yet counts as not done.</summary>
/// <param name="ChannelId">The channel's <see cref="ChannelSetup.ChannelId"/>.</param>
/// <param name="PointId">The microphone point: p1–p9 for the driver, pa1–pa3 for the passenger.</param>
/// <param name="Verdict">The quality gate's verdict; null when the capture has not been evaluated.</param>
/// <param name="Kind">What the capture measured; only an acoustic capture counts toward the protocol (Req. 11.1–11.3).</param>
/// <param name="RoundId">The round the capture belongs to; null when the project does not say.</param>
public sealed record ProtocolCapture(
    string ChannelId,
    string PointId,
    CheckStatus? Verdict,
    CaptureKind Kind = CaptureKind.Acoustic,
    string? RoundId = null);

/// <summary>The protocol's state for one channel: the points it requires, the required points still missing and the
/// counts the wizard shows (Req. 11.8, 20.2).</summary>
/// <param name="ChannelId">The channel's id.</param>
/// <param name="Role">What the channel plays.</param>
/// <param name="RequiredPoints">Every point the channel requires, in protocol order.</param>
/// <param name="MissingPoints">The required points that have no accepted or warned capture.</param>
/// <param name="CompletedCount">Required points with an accepted or warned capture.</param>
/// <param name="RequiredCount">Points the channel requires.</param>
public sealed record ChannelProtocolStatus(
    string ChannelId,
    ChannelRole Role,
    IReadOnlyList<string> RequiredPoints,
    IReadOnlyList<string> MissingPoints,
    int CompletedCount,
    int RequiredCount)
{
    /// <summary>Every required point has an accepted or warned capture.</summary>
    public bool IsComplete => MissingPoints.Count == 0;
}

/// <summary>
/// The protocol's state for the whole project: each channel's progress and whether the solution step may run
/// (Req. 11.8, 20.2).
/// </summary>
/// <param name="Channels">Every channel of the car, in the car's own order.</param>
/// <param name="PassengerPointsOffered">The listening position is <see cref="ListeningPosition.Both"/>, so the passenger's
/// points pa1–pa3 are offered (Req. 3.3). They are never required.</param>
/// <param name="RequiredCount">Points the protocol requires across every channel.</param>
/// <param name="CompletedCount">Required points with an accepted or warned capture.</param>
public sealed record ProtocolStatus(
    IReadOnlyList<ChannelProtocolStatus> Channels,
    bool PassengerPointsOffered,
    int RequiredCount,
    int CompletedCount)
{
    /// <summary>The solution step is blocked if and only if some channel has a missing point (Req. 11.8).</summary>
    public bool IsComplete => MissingPoints.Count == 0;

    /// <summary>Every point missing, as "channel/point", in the car's channel order and the protocol's point order.</summary>
    public IReadOnlyList<string> MissingPoints
    {
        get
        {
            var missing = new List<string>();
            foreach (ChannelProtocolStatus channel in Channels)
            {
                foreach (string point in channel.MissingPoints)
                {
                    missing.Add($"{channel.ChannelId}/{point}");
                }
            }

            return missing;
        }
    }
}

/// <summary>
/// The Protocolo_de_Captura (Req. 11.1–11.3, 3.3, 11.8): every front driver — tweeter, midrange and midbass — requires
/// the nine driver points p1–p9; the subwoofer requires at least three of them; each rear door requires p5. The
/// passenger's points pa1–pa3 are offered only with the <see cref="ListeningPosition.Both"/> position and are never
/// required. Only captures the gate accepted, or accepted with a warning, count. The capture order comes from the
/// protocol of the autosound-tuning-skill project, credited in <c>THIRD-PARTY-NOTICES.md</c>; the mixer's ordering
/// choice is the app's own.
/// </summary>
public static class CaptureProtocol
{
    /// <summary>The nine driver points, in protocol order: centre first, then left, then right.</summary>
    public static IReadOnlyList<string> DriverPoints { get; } = Array.AsReadOnly(new[]
    {
        "p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9"
    });

    /// <summary>The subwoofer's own order: the listening point first, then the centre and the front, then the rest.</summary>
    public static IReadOnlyList<string> SubwooferPoints { get; } = Array.AsReadOnly(new[]
    {
        "p5", "p1", "p9", "p2", "p3", "p4", "p6", "p7", "p8"
    });

    /// <summary>The passenger's optional points (Req. 3.3).</summary>
    public static IReadOnlyList<string> PassengerPoints { get; } = Array.AsReadOnly(new[] { "pa1", "pa2", "pa3" });

    /// <summary>Points the subwoofer requires at least (Req. 11.2).</summary>
    public const int SubwooferMinimumPoints = 3;

    /// <summary>The lowest frequency the subwoofer's sweep starts at, so the fall below 20 Hz can be read (Req. 11.9).</summary>
    public const double SubwooferSweepStartHz = 10.0;

    /// <summary>The points <paramref name="role"/> requires, in protocol order, or none for a role the protocol does not
    /// require captures of.</summary>
    public static IReadOnlyList<string> RequiredPoints(ChannelRole role) => role switch
    {
        ChannelRole.Tweeter or ChannelRole.Midrange or ChannelRole.Midbass => DriverPoints,
        ChannelRole.Subwoofer => SubwooferPoints,
        ChannelRole.Rear => Array.AsReadOnly(new[] { "p5" }),
        _ => Array.Empty<string>()
    };

    /// <summary>True when the role's protocol needs every point it lists rather than a minimum count; the subwoofer needs
    /// <see cref="SubwooferMinimumPoints"/> of its nine.</summary>
    public static bool RequiresEveryPoint(ChannelRole role) => role is not ChannelRole.Subwoofer;

    /// <summary>The points that count as done for <paramref name="role"/>: those with an accepted or warned capture.</summary>
    public static IReadOnlyList<string> CompletedPoints(
        ChannelRole role, IReadOnlyList<ProtocolCapture> captures, string channelId)
    {
        ArgumentNullException.ThrowIfNull(captures);

        var completed = new List<string>(DriverPoints.Count);
        foreach (string point in RequiredPoints(role))
        {
            foreach (ProtocolCapture capture in captures)
            {
                if (capture.Kind == CaptureKind.Acoustic &&
                    string.Equals(capture.ChannelId, channelId, StringComparison.Ordinal) &&
                    string.Equals(capture.PointId, point, StringComparison.Ordinal) &&
                    capture.Verdict is CheckStatus.Passed or CheckStatus.Warning)
                {
                    completed.Add(point);
                    break;
                }
            }
        }

        return completed;
    }

    /// <summary>The points <paramref name="role"/> still needs: the required points without an accepted or warned capture,
    /// or, for the subwoofer, none once <see cref="SubwooferMinimumPoints"/> are done (Req. 11.2).</summary>
    public static IReadOnlyList<string> MissingPoints(
        ChannelRole role, IReadOnlyList<ProtocolCapture> captures, string channelId)
    {
        IReadOnlyList<string> required = RequiredPoints(role);
        IReadOnlyList<string> completed = CompletedPoints(role, captures, channelId);
        if (role == ChannelRole.Subwoofer)
        {
            int shortfall = SubwooferMinimumPoints - completed.Count;
            if (shortfall <= 0)
            {
                return Array.Empty<string>();
            }

            var missing = new List<string>(shortfall);
            foreach (string point in required)
            {
                if (missing.Count == shortfall)
                {
                    break;
                }
                if (!completed.Contains(point, StringComparer.Ordinal))
                {
                    missing.Add(point);
                }
            }

            return Array.AsReadOnly(missing.ToArray());
        }

        var absent = new List<string>(required.Count);
        foreach (string point in required)
        {
            if (!completed.Contains(point, StringComparer.Ordinal))
            {
                absent.Add(point);
            }
        }

        return Array.AsReadOnly(absent.ToArray());
    }

    /// <summary>The protocol's state over a whole car (Req. 11.8, 20.2).</summary>
    public static ProtocolStatus Status(ProjectSnapshot project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Status(project.Car, project.Captures);
    }

    /// <summary>The protocol's state over <paramref name="car"/> and its <paramref name="captures"/>.</summary>
    public static ProtocolStatus Status(CarSetup car, IReadOnlyList<ProtocolCapture> captures)
    {
        ArgumentNullException.ThrowIfNull(car);
        ArgumentNullException.ThrowIfNull(captures);

        var channels = new List<ChannelProtocolStatus>(car.Channels.Count);
        int required = 0;
        int completed = 0;
        foreach (ChannelSetup channel in car.Channels)
        {
            IReadOnlyList<string> points = RequiredPoints(channel.Role);
            IReadOnlyList<string> missing = MissingPoints(channel.Role, captures, channel.ChannelId);
            int done = CompletedPoints(channel.Role, captures, channel.ChannelId).Count;
            int channelRequired = channel.Role == ChannelRole.Subwoofer
                ? Math.Min(SubwooferMinimumPoints, points.Count)
                : points.Count;

            channels.Add(new ChannelProtocolStatus(
                channel.ChannelId, channel.Role, points, missing, Math.Min(done, channelRequired), channelRequired));
            required += channelRequired;
            completed += Math.Min(done, channelRequired);
        }

        return new ProtocolStatus(
            Array.AsReadOnly(channels.ToArray()),
            PassengerPointsOffered: car.ListeningPosition == ListeningPosition.Both,
            RequiredCount: required,
            CompletedCount: completed);
    }

    /// <summary>The passenger points the wizard offers: all three with <see cref="ListeningPosition.Both"/>, none
    /// otherwise. They are offered, never required (Req. 3.3).</summary>
    public static IReadOnlyList<string> OfferedPassengerPoints(ListeningPosition listeningPosition) =>
        listeningPosition == ListeningPosition.Both ? PassengerPoints : Array.Empty<string>();
}
