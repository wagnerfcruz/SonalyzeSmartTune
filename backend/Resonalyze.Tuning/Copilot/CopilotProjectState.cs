namespace Resonalyze.Tuning.Copilot;

/// <summary>
/// One accepted opinion of a project (T27), as the file stores it: the opinion, the reviewer's answer when there was one,
/// and the session revision both were accepted against. The revision is stored with it because the opinion is only valid
/// while the session still is that revision: a project that changed afterwards keeps the record as history, and the
/// validator refuses to accept a NEW opinion of a stale revision.
/// </summary>
/// <param name="Opinion">The primary opinion.</param>
/// <param name="Review">The reviewer's answer; null when the mode has no reviewer.</param>
/// <param name="AcceptedUtc">When the opinion was accepted, in UTC.</param>
/// <param name="ContextEvidenceIds">The evidence ids the context carried when the opinion was accepted, so a later reader
/// can tell what was available to it.</param>
public sealed record CopilotAcceptedOpinion(
    CopilotOpinion Opinion,
    CopilotReview? Review,
    DateTimeOffset AcceptedUtc,
    IReadOnlyList<string> ContextEvidenceIds);

/// <summary>
/// The copilot's persisted state of a project (T27): the non-sensitive configuration — the mode and each role's provider
/// and model, never a credential — and the accepted opinions with their reviews. The secret lives in the operating
/// system's store and never reaches this record, the project file or a DTO.
/// </summary>
/// <param name="Configuration">The mode and the seats.</param>
/// <param name="Opinions">The accepted opinions, in the order they were accepted.</param>
public sealed record CopilotProjectState(
    CopilotConfiguration Configuration,
    IReadOnlyList<CopilotAcceptedOpinion> Opinions)
{
    /// <summary>The copilot off, with no opinion accepted.</summary>
    public static CopilotProjectState Off { get; } =
        new(CopilotConfiguration.Off, Array.Empty<CopilotAcceptedOpinion>());

    /// <summary>The accepted opinions, never null.</summary>
    public IReadOnlyList<CopilotAcceptedOpinion> Accepted => Opinions ?? Array.Empty<CopilotAcceptedOpinion>();

    /// <summary>The accepted opinion of <paramref name="revisionId"/>; null when none was accepted for it.</summary>
    public CopilotAcceptedOpinion? ForRevision(string? revisionId) =>
        revisionId is null
            ? null
            : Accepted.LastOrDefault(
                entry => string.Equals(entry.Opinion.SessionRevisionId, revisionId, StringComparison.Ordinal));
}
