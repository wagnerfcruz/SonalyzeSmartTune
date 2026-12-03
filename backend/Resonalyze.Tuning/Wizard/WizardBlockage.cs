using System.Text;
using System.Text.Json;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Wizard;

/// <summary>One channel the orchestration needs and the project does not have, in Portuguese.</summary>
public sealed record WizardInputProblem(string Code, string Message);

/// <summary>
/// What the wizard reads from the project (Req. 16.1): the round's captures, its configuration version, the profile, the
/// listening position and the channel roles. A pure value, so the service can be tested without a session.
/// </summary>
/// <param name="Project">The project's own record, with its rounds, versions and protocol captures.</param>
/// <param name="RoundId">The round whose captures are solved.</param>
/// <param name="RoundConfigVersionId">The configuration version the round was measured under, the raw v0 (Req. 16.9).</param>
/// <param name="Profile">The device profile the whole solution is constrained by.</param>
/// <param name="ListeningPosition">The seat the solution is for.</param>
/// <param name="IncludeRearFill">Whether the car's rear channels take part at all (Req. 17.1).</param>
public sealed record WizardInputs(
    ProjectSnapshot Project,
    string RoundId,
    string? RoundConfigVersionId,
    DeviceProfile Profile,
    ListeningPosition ListeningPosition,
    bool IncludeRearFill);

/// <summary>The decision log, in Portuguese, in the order the engine took each decision (Req. 16.5).</summary>
public sealed class WizardDecisionLog
{
    private readonly StringBuilder text = new();

    /// <summary>Records one decision.</summary>
    public WizardDecisionLog Add(string sentence)
    {
        ArgumentNullException.ThrowIfNull(sentence);
        if (this.text.Length > 0)
        {
            this.text.Append('\n');
        }

        this.text.Append(sentence);
        return this;
    }

    /// <summary>Records a junction's resolution from the planner's own log, if it has one.</summary>
    public WizardDecisionLog AddBlock(string sentence, string? detail)
    {
        this.Add(sentence);
        if (!string.IsNullOrWhiteSpace(detail))
        {
            foreach (string line in detail.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                this.text.Append("\n  ").Append(line);
            }
        }

        return this;
    }

    /// <summary>The log so far.</summary>
    public override string ToString() => this.text.ToString();
}

/// <summary>What the protocol and the gates found wrong with the round, in the shape the answer reports (Req. 16.2).</summary>
/// <param name="Issues">The captures to redo, in channel-point order.</param>
/// <param name="MissingPassenger">True when the listening position is "Ambos" and the passenger's pa1–pa3 are absent
/// (Req. 3.7).</param>
public sealed record WizardBlocking(IReadOnlyList<CaptureIssue> Issues, bool MissingPassenger)
{
    /// <summary>True when the round can be solved.</summary>
    public bool IsClear => this.Issues.Count == 0;
}

/// <summary>
/// The orchestrator's own gate over the round (Req. 16.1, 16.2): the protocol's state over the project, the refused
/// captures and the missing ones, turned into the list of captures the user has to redo. It reads the same
/// <see cref="CaptureProtocol"/> the setup screen does, so the two can never disagree about what a complete round is.
/// </summary>
public static class WizardBlockage
{
    /// <summary>Checks the round. The answer is empty when every channel the solution needs has its captures accepted.</summary>
    /// <param name="project">The project's record.</param>
    /// <param name="documents">The round's full capture documents, which carry the impulses and the verdicts.</param>
    /// <param name="roundId">The round being solved.</param>
    /// <param name="listeningPosition">The seat the solution is for.</param>
    public static WizardBlocking Check(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        ListeningPosition listeningPosition)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(documents);

        var issues = new List<CaptureIssue>();

        foreach (ChannelSetup channel in project.Car.Channels.OrderBy(channel => channel.ChannelId, StringComparer.Ordinal))
        {
            // The rear is never required to solve the front (Req. 17.1): a missing rear capture means no rear fill, not a
            // blocked solution.
            if (channel.Role == ChannelRole.Rear)
            {
                continue;
            }

            IReadOnlyList<string> required = CaptureProtocol.RequiredPoints(channel.Role);
            var present = new HashSet<string>(StringComparer.Ordinal);
            var failed = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (CaptureDocument capture in documents)
            {
                if (!string.Equals(capture.RoundId, roundId, StringComparison.Ordinal) ||
                    !string.Equals(capture.ChannelId, channel.ChannelId, StringComparison.Ordinal) ||
                    capture.Kind != CaptureKind.Acoustic ||
                    !TryCanonicalPoint(capture.PointId, channel.ChannelId, out string point))
                {
                    continue;
                }

                if (capture.Quality?.Overall == CheckStatus.Failed)
                {
                    failed[point] = "a captura foi reprovada pelos portões de qualidade.";
                    continue;
                }

                present.Add(point);
            }

            foreach (string point in required)
            {
                if (failed.TryGetValue(point, out string? reason))
                {
                    issues.Add(new CaptureIssue(channel.ChannelId, point, reason));
                }
                else if (!present.Contains(point))
                {
                    // The subwoofer needs a minimum of its points, not every one (Req. 11.2).
                    if (channel.Role == ChannelRole.Subwoofer &&
                        present.Count >= CaptureProtocol.SubwooferMinimumPoints)
                    {
                        continue;
                    }

                    issues.Add(new CaptureIssue(
                        channel.ChannelId, point, "a captura falta nesta rodada."));
                }
            }
        }

        // "Ambos" without the passenger's points is not a block — the driver's preset is still delivered — but the answer
        // must say what is missing (Req. 3.7).
        bool missingPassenger = listeningPosition == ListeningPosition.Both &&
            !HasPassengerPoints(documents, roundId);

        return new WizardBlocking(Array.AsReadOnly(issues.ToArray()), missingPassenger);
    }

    private static bool HasPassengerPoints(IReadOnlyList<CaptureDocument> documents, string roundId)
    {
        foreach (CaptureDocument capture in documents)
        {
            if (!string.Equals(capture.RoundId, roundId, StringComparison.Ordinal) ||
                capture.Kind != CaptureKind.Acoustic ||
                !WizardPoints.IsProtocolPoint(capture.PointId ?? string.Empty))
            {
                continue;
            }

            if (capture.PointId is { } point && ListeningPresetEvaluator.PassengerPoints.Contains(point, StringComparer.Ordinal) &&
                capture.Quality?.Overall != CheckStatus.Failed)
            {
                return true;
            }
        }

        return false;
    }

    // The canonical physical point of a capture, with the same prefix proof the junction endpoints read: the suffix must
    // follow the capture's own channel id, so "mb-l-p5" is p5 for "mb-l" and never for anyone else.
    private static bool TryCanonicalPoint(string? pointId, string channelId, out string canonical) =>
        WizardPoints.TryCanonical(pointId, channelId, out canonical);
}

/// <summary>
/// A stable id for a solution (Req. 16.6): a hash of the round, the profile, the listening position and the intent, so two
/// identical requests always agree on it and no clock or random source enters the answer.
/// </summary>
public static class SolutionIds
{
    /// <summary>The id of a solution over the given inputs.</summary>
    public static string For(
        string roundId, string profileId, ListeningPosition listeningPosition, PresetIntent intent, string? presetVersionId)
    {
        string seed = string.Join(
            '\u001f',
            roundId,
            profileId,
            listeningPosition.ToString(),
            intent.ToString(),
            presetVersionId ?? string.Empty);

        ulong hash = 1469598103934665603UL;
        foreach (byte b in Encoding.UTF8.GetBytes(seed))
        {
            hash = (hash ^ b) * 1099511628211UL;
        }

        return "sol-" + hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }
}
