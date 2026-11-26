namespace Resonalyze.Tuning.Projects;

/// <summary>
/// Records configuration versions in a project (Req. 4.5, 4.6). Versions are numbered v0, v1, v2, … in the order they
/// are appended, so v0 is the first one recorded: the raw configuration declared before the first captures. Appending
/// never changes a version already recorded; there is no way to edit or remove one.
/// </summary>
public static class ConfigVersionLog
{
    /// <summary>A copy of <paramref name="project"/> with <paramref name="draft"/> recorded as its next version: sequence
    /// n and id "v{n}", where n is the number of versions already recorded. The draft's own id and sequence are ignored;
    /// every other member is kept, its channel list copied so later changes to the caller's list cannot reach the
    /// version. The versions already recorded are carried over as they are, and <paramref name="project"/> itself does not
    /// change. Saving the copy is up to the caller.</summary>
    /// <exception cref="ArgumentException">The project's versions are not numbered v0, v1, … in order, or the draft has
    /// no channel list. The message, in Portuguese, names the problem.</exception>
    public static ProjectDocument Append(ProjectDocument project, ConfigVersion draft)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(draft);

        // No parameter name: it would append English text to the Portuguese message.
        IReadOnlyList<ConfigVersion>? recorded = project.ConfigVersions;
        if (recorded is null)
        {
            throw new ArgumentException("A versão não pode ser acrescentada: falta o valor de configVersions.");
        }

        string? problem = ProjectIntegrity.FindNumberingProblem(recorded);
        if (problem is not null)
        {
            throw new ArgumentException($"A versão não pode ser acrescentada: {problem}.");
        }

        IReadOnlyList<ChannelConfig>? channels = draft.Channels;
        if (channels is null)
        {
            throw new ArgumentException("A versão não pode ser acrescentada: falta o valor de channels.");
        }

        int sequence = recorded.Count;
        var versions = new ConfigVersion[sequence + 1];
        for (int i = 0; i < sequence; i++)
        {
            versions[i] = recorded[i];
        }

        versions[sequence] = draft with
        {
            Id = ConfigVersion.IdFor(sequence),
            Sequence = sequence,
            Channels = Array.AsReadOnly(channels.ToArray())
        };

        return project with { ConfigVersions = Array.AsReadOnly(versions) };
    }
}
