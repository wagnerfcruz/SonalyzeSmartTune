using System.Globalization;
using System.Text;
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
/// <param name="Target">The project's target curve; null levels on a flat target (Req. 18.3).</param>
/// <param name="SubAdjustDb">The user's subwoofer level over the target, limited to ±6 dB by the level planner (Req. 18.6).</param>
public sealed record WizardInputs(
    ProjectSnapshot Project,
    string RoundId,
    string? RoundConfigVersionId,
    DeviceProfile Profile,
    ListeningPosition ListeningPosition,
    bool IncludeRearFill,
    TargetSpec? Target = null,
    double SubAdjustDb = 0.0);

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
    public static WizardBlocking Check(ProjectSnapshot project, IReadOnlyList<CaptureDocument> documents,
        string roundId, ListeningPosition listeningPosition, DeviceProfile profile, bool includeRearFill = false)
    {
        var refusals = new List<CaptureIssue>();
        var roles = Enum.GetValues<ChannelRole>().Where(r => includeRearFill || r != ChannelRole.Rear).ToArray();
        var ways = WizardPlantReader.Read(project, documents, roundId, project.ConfigVersionOfRound(roundId)?.Id,
            profile, roles, refusals);
        return Check(ways, refusals, listeningPosition);
    }

    public static WizardBlocking Check(IReadOnlyList<WizardWay> ways, IReadOnlyList<CaptureIssue> refusals,
        ListeningPosition position)
    {
        var issues = new List<CaptureIssue>();
        bool missingPassenger = false;
        foreach (var role in new[] { ChannelRole.Subwoofer, ChannelRole.Midbass })
        {
            if (!ways.Any(w => w.Role == role))
                issues.Add(new CaptureIssue(role.ToString(), "p5", "A topologia não contém a via obrigatória.", "MISSING_ROLE"));
        }

        foreach (var group in ways.Where(w => w.Role != ChannelRole.Rear).GroupBy(w => w.Role))
        {
            bool ambiguous = group.Key == ChannelRole.Subwoofer ? group.Count() != 1 :
                group.Count() != 2 || group.Count(w => w.Side == ChannelSide.Left) != 1 ||
                group.Count(w => w.Side == ChannelSide.Right) != 1;
            if (ambiguous)
                issues.Add(new CaptureIssue(group.Key.ToString(), "p5",
                    "A junção requer um subwoofer e um canal de cada lado por par frontal.", "INVALID_TOPOLOGY"));
        }

        foreach (var way in ways)
        {
            var required = CaptureProtocol.RequiredPoints(way.Role);
            int accepted = required.Count(way.Measurements.ContainsKey);
            foreach (var point in required.Where(p => !way.Measurements.ContainsKey(p)))
            {
                var refusal = refusals.LastOrDefault(r => r.ChannelId == way.ChannelId && r.PointId == point);
                if (refusal is not null) issues.Add(refusal);
                else if (way.Role != ChannelRole.Subwoofer || accepted < CaptureProtocol.SubwooferMinimumPoints)
                    issues.Add(new CaptureIssue(way.ChannelId, point, "Falta a captura nesta rodada.", "MISSING_CAPTURE"));
            }
            if (position == ListeningPosition.Both && way.Role != ChannelRole.Rear &&
                !ListeningPresetEvaluator.PassengerPoints.All(way.Measurements.ContainsKey))
                missingPassenger = true;
        }
        return new WizardBlocking(issues, missingPassenger);
    }

}

/// <summary>
/// A stable id for a solution (Req. 16.6): a hash of the round, the profile, the listening position, the intent, the target
/// and the subwoofer adjustment, so two identical requests always agree on it and no clock or random source enters the
/// answer. Numbers are written with the invariant culture, so the id does not depend on the machine's culture.
/// </summary>
public static class SolutionIds
{
    /// <summary>The target's marker when the project has none: the wizard levels on a flat target (Req. 18.3).</summary>
    public const string FlatTargetMarker = "flat";

    /// <summary>The id of a solution over the given inputs.</summary>
    public static string For(
        string roundId, string profileId, ListeningPosition listeningPosition, PresetIntent intent, string? presetVersionId,
        string? variantId = null, TargetSpec? target = null, double subAdjustDb = 0.0)
    {
        string seed = string.Join(
            '\u001f',
            roundId,
            profileId,
            listeningPosition.ToString(),
            intent.ToString(),
            presetVersionId ?? string.Empty,
            TargetSeed(target),
            subAdjustDb.ToString("R", CultureInfo.InvariantCulture));

        if (variantId is not null) seed = string.Concat(seed, '\u001f', variantId);

        ulong hash = 1469598103934665603UL;
        foreach (byte b in Encoding.UTF8.GetBytes(seed))
        {
            hash = (hash ^ b) * 1099511628211UL;
        }

        return "sol-" + hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    // The target as it enters the id: the parameters of a parametric one, or every point of an imported one, at full
    // round-trip precision. The name is deliberately left out — it is a label, not the curve the solution is levelled on.
    private static string TargetSeed(TargetSpec? target)
    {
        if (target is null)
        {
            return FlatTargetMarker;
        }

        var seed = new StringBuilder();
        seed.Append(target.Kind.ToString());
        if (target.Parametric is { } parameters)
        {
            seed.Append('\u001e')
                .Append(parameters.LfBoostDb.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(parameters.LfCornerHz.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(parameters.TiltDbPerDecade.ToString("R", CultureInfo.InvariantCulture));
            return seed.ToString();
        }

        foreach (TargetPoint point in target.Points ?? Array.Empty<TargetPoint>())
        {
            seed.Append('\u001e')
                .Append(point.FrequencyHz.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(point.LevelDb.ToString("R", CultureInfo.InvariantCulture));
        }

        return seed.ToString();
    }
}
