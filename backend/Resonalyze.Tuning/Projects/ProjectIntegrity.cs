using System.Globalization;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Projects;

/// <summary>
/// Finds the first content problem of a project that <see cref="ProjectDocumentValidator"/> accepts: configuration
/// versions not numbered v0, v1, … in order (Req. 4.5); an empty or repeated id among the car's channels, the rounds, the
/// captures or the variants, or a channel set twice in one version or variant; a round or variant pointing at a version
/// the project does not have; or a capture pointing at a round it does not have. Problems name members as the file does,
/// e.g. <c>captures[2].roundId</c>, and never quote values from the file.
/// <para>References to the car's channels are not checked: versions never change (Req. 4.6), so an old version keeps the
/// settings of a channel later removed from the car, and the captures of that channel stay too.</para>
/// </summary>
internal static class ProjectIntegrity
{
    /// <summary>The first problem, in Portuguese and without a final period; null when the project has none.</summary>
    public static string? FindProblem(ProjectDocument project)
    {
        var channelIds = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < project.Car.Channels.Count; i++)
        {
            string? problem = AddId(channelIds, project.Car.Channels[i].ChannelId, At("car.channels", i, "channelId"));
            if (problem is not null)
            {
                return problem;
            }
        }

        string? numbering = FindNumberingProblem(project.ConfigVersions);
        if (numbering is not null)
        {
            return numbering;
        }

        var versionIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < project.ConfigVersions.Count; i++)
        {
            ConfigVersion version = project.ConfigVersions[i];
            versionIds.Add(version.Id);
            string? problem = ChannelSettings(version.Channels, At("configVersions", i, "channels"));
            if (problem is not null)
            {
                return problem;
            }
        }

        var roundIds = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < project.Rounds.Count; i++)
        {
            RoundDocument round = project.Rounds[i];
            string? problem = AddId(roundIds, round.Id, At("rounds", i, "id"))
                ?? Reference(
                    versionIds.Contains(round.ConfigVersionId), At("rounds", i, "configVersionId"), "versão de configVersions");
            if (problem is not null)
            {
                return problem;
            }
        }

        var captureIds = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < project.Captures.Count; i++)
        {
            CaptureDocument capture = project.Captures[i];
            string? problem = AddId(captureIds, capture.Id, At("captures", i, "id"))
                ?? Reference(roundIds.ContainsKey(capture.RoundId), At("captures", i, "roundId"), "rodada de rounds");
            if (problem is not null)
            {
                return problem;
            }
        }

        // An observation id is distinct among the observations and from every capture id, so a stored observation is
        // reachable by its id alone.
        var observationIds = new Dictionary<string, string>(captureIds, StringComparer.Ordinal);
        for (int i = 0; i < project.Observations.Count; i++)
        {
            MmmObservation observation = project.Observations[i];
            string? problem = AddId(observationIds, observation.Id, At("mmmObservations", i, "id"))
                ?? Reference(roundIds.ContainsKey(observation.RoundId), At("mmmObservations", i, "roundId"), "rodada de rounds");
            if (problem is not null)
            {
                return problem;
            }
        }

        var variantIds = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < project.Variants.Count; i++)
        {
            VariantDocument variant = project.Variants[i];
            string? problem = AddId(variantIds, variant.Id, At("variants", i, "id"))
                ?? Reference(
                    versionIds.Contains(variant.BaseConfigVersionId),
                    At("variants", i, "baseConfigVersionId"),
                    "versão de configVersions")
                ?? ChannelSettings(variant.Channels, At("variants", i, "channels"));
            if (problem is not null)
            {
                return problem;
            }
        }

        // A perceptual session (T26) refers to the project's versions and variants by id, so it is checked once both are
        // known: a session naming a preset nobody saved could not be heard, and one whose front-bass confirmation points
        // at a version the project lost would publish a confirmation with nothing behind it.
        var sessionIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var variantIdSet = new HashSet<string>(variantIds.Keys, StringComparer.Ordinal);
        for (int i = 0; i < project.Sessions.Count; i++)
        {
            Perceptual.PerceptualSessionDocument session = project.Sessions[i];
            string? problem = AddId(sessionIds, session.Id, At("perceptualSessions", i, "id"))
                ?? Perceptual.PerceptualSessionLog.FindProblem(session, versionIds, variantIdSet);
            if (problem is not null)
            {
                return At("perceptualSessions", i, problem);
            }
        }

        // A refinement session (T23) refers to the project's round and version, and its own base and applied revisions
        // must hold together: a session whose base is not in slot A, or that claims memory B with no delta, could not
        // return the operator to the memory they started from.
        var refinementIds = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < project.Refinements.Count; i++)
        {
            Refinement.RefinementSessionDocument session = project.Refinements[i];
            string? problem = AddId(refinementIds, session.Id, At("refinementSessions", i, "id"))
                ?? Refinement.RefinementSessionLog.FindProblem(session)
                ?? Reference(
                    roundIds.ContainsKey(session.RoundId),
                    At("refinementSessions", i, "roundId"),
                    "rodada de rounds")
                ?? Reference(
                    versionIds.Contains(session.AppliedConfigVersionId),
                    At("refinementSessions", i, "appliedConfigVersionId"),
                    "versão de configVersions")
                ?? Reference(
                    versionIds.Contains(session.Base.ConfigVersionId),
                    At("refinementSessions", i, "base.configVersionId"),
                    "versão de configVersions")
                ?? (session.Applied is { } applied
                    ? Reference(
                        versionIds.Contains(applied.Revision.ConfigVersionId),
                        At("refinementSessions", i, "applied.revision.configVersionId"),
                        "versão de configVersions")
                    : null);
            if (problem is not null)
            {
                return At("refinementSessions", i, problem);
            }
        }

        // The copilot's accepted opinions (T27) are history of a revision: each must cite evidence it recorded alongside,
        // so a stored opinion never points at an id that only the live context happened to carry. The configuration is
        // checked here too, because a reviewer seat outside the reviewer mode is a contradiction the file must not hold.
        if (project.Copilot is { } copilot)
        {
            string? configuration = copilot.Configuration.FindProblem();
            if (configuration is not null)
            {
                return $"copilot.configuration: {configuration}";
            }

            for (int i = 0; i < copilot.Accepted.Count; i++)
            {
                Copilot.CopilotAcceptedOpinion accepted = copilot.Accepted[i];
                string path = At("copilot.opinions", i, "opinion");
                var known = new HashSet<string>(accepted.ContextEvidenceIds, StringComparer.Ordinal);
                foreach (string cited in accepted.Opinion.CitedEvidenceIds())
                {
                    if (!known.Contains(cited))
                    {
                        return $"{path} cita a evidência '{cited}', que não está entre as evidências registradas do contexto";
                    }
                }

                // The review's disputes are citations too: a reviewer pointing at an id the context never carried would be
                // disputing evidence nobody recorded.
                IReadOnlyList<string> disputed = accepted.Review?.DisputedEvidenceIds ?? Array.Empty<string>();
                for (int j = 0; j < disputed.Count; j++)
                {
                    if (!known.Contains(disputed[j]))
                    {
                        return At($"copilot.opinions[{i}].review", j, "disputedEvidenceIds") +
                               $" cita a evidência '{disputed[j]}', que não está entre as evidências registradas do contexto";
                    }
                }
            }
        }

        // A DSP export (T25) refers to the project's version by id, and its own id must be unique: two exports of the
        // same revision are two records, and a record nobody can name again is unreachable.
        var exportIds = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < project.Exports.Count; i++)
        {
            Export.DspExportRecord export = project.Exports[i];
            string? problem = AddId(exportIds, export.Id, At("dspExports", i, "id"))
                ?? Reference(
                    versionIds.Contains(export.ConfigVersionId),
                    At("dspExports", i, "configVersionId"),
                    "versão de configVersions")
                ?? Export.DspExportRecord.FindProblem(export);
            if (problem is not null)
            {
                return At("dspExports", i, problem);
            }
        }

        // A guided decision (T30) refers to the project's round and version by id, and its own id must be unique: two
        // decisions with the same id would be one record nobody could tell apart, and a decision whose round or version
        // the project lost could not be re-read against the evidence it cites.
        var guidedIds = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < project.GuidedDecisionRecords.Count; i++)
        {
            Review.GuidedDecisionRecord decision = project.GuidedDecisionRecords[i];
            string? problem = AddId(guidedIds, decision.Id, At("guidedDecisions", i, "id"))
                ?? Reference(
                    roundIds.ContainsKey(decision.RoundId),
                    At("guidedDecisions", i, "roundId"),
                    "rodada de rounds")
                ?? Reference(
                    versionIds.Contains(decision.ConfigVersionId),
                    At("guidedDecisions", i, "configVersionId"),
                    "versão de configVersions")
                ?? Review.GuidedDecisionRecord.FindProblem(decision);
            if (problem is not null)
            {
                return At("guidedDecisions", i, problem);
            }
        }

        return null;
    }

    /// <summary>The first version that is not the <c>i</c>-th of the sequence, with sequence <c>i</c> and id
    /// <c>v{i}</c>; null when every version is. Works on lists not yet validated, null items included.</summary>
    public static string? FindNumberingProblem(IReadOnlyList<ConfigVersion?> versions)
    {
        for (int i = 0; i < versions.Count; i++)
        {
            ConfigVersion? version = versions[i];
            if (version is null)
            {
                return string.Create(CultureInfo.InvariantCulture, $"falta o valor de configVersions[{i}]");
            }

            string expectedId = ConfigVersion.IdFor(i);
            if (version.Sequence != i || !string.Equals(version.Id, expectedId, StringComparison.Ordinal))
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"configVersions[{i}] deveria ter sequence {i} e id {expectedId}: as versões são numeradas v0, v1, v2… " +
                    $"na ordem em que são gravadas");
            }
        }

        return null;
    }

    // Each channel at most once in one version or variant, so its settings are never ambiguous.
    private static string? ChannelSettings(IReadOnlyList<ChannelConfig> channels, string path)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < channels.Count; i++)
        {
            string? problem = AddId(seen, channels[i].ChannelId, At(path, i, "channelId"));
            if (problem is not null)
            {
                return problem;
            }
        }

        return null;
    }

    // Records the path of each id's first appearance, so a repeat names both places.
    private static string? AddId(Dictionary<string, string> seen, string id, string path) =>
        id.Length == 0 ? $"{path} está vazio"
        : seen.TryAdd(id, path) ? null
        : $"{path} repete o valor de {seen[id]}";

    private static string? Reference(bool exists, string path, string target) =>
        exists ? null : $"{path} não corresponde a nenhuma {target}";

    private static string At(string list, int index, string member) =>
        string.Create(CultureInfo.InvariantCulture, $"{list}[{index}].{member}");
}
