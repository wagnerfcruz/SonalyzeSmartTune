using System.Globalization;
using System.Text.Json.Serialization;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Refinement;

/// <summary>
/// One candidate as the project file keeps it (T23.2, T23.3): which delta it was, what it changed, the exact settings it
/// dials and the readings the decision was made on.
/// </summary>
/// <remarks>
/// The candidate's settings are kept here, and not only the accepted one's, because applying a candidate must be exact:
/// re-deriving them from a new evaluation would apply whatever the engines compute today, not what the operator read and
/// accepted. The file carries them once per candidate; a project with four candidates stores four configurations, which
/// is the price of a delta that can be applied months later without a re-run.
/// </remarks>
/// <param name="DeltaId">The delta's id.</param>
/// <param name="Kind">Which of the four candidates it was.</param>
/// <param name="Fingerprint">The fingerprint of the settings the candidate dials.</param>
/// <param name="Channels">The settings the candidate dials.</param>
/// <param name="Changes">The members it moves relative to A, with both sides in Portuguese.</param>
/// <param name="ChangeCount">How many members it moves relative to A.</param>
/// <param name="Metrics">The four readings it was compared by, as they were computed.</param>
/// <param name="Comparison">Its comparison against A, as it was computed.</param>
/// <param name="Recommended">True when the flow recommended it.</param>
/// <param name="Preserved">True when A was preserved instead.</param>
/// <param name="Reason">The decision, in Portuguese.</param>
public sealed record RefinementCandidateRecord(
    string DeltaId,
    RefinementDeltaKind Kind,
    string Fingerprint,
    IReadOnlyList<ChannelConfig> Channels,
    IReadOnlyList<RefinementChange> Changes,
    int ChangeCount,
    RefinementMetrics Metrics,
    RefinementComparison Comparison,
    bool Recommended,
    bool Preserved,
    string Reason,
    PostEqReport? PostEq = null);

/// <summary>
/// The delta that was accepted and written to another memory (T23.3): the revision it produced, the settings it dials,
/// the memory it landed in, and when. The base revision stays in <see cref="RefinementSessionDocument.Base"/>, which is
/// the backup — nothing here ever overwrites it.
/// </summary>
/// <param name="DeltaId">The accepted delta's id.</param>
/// <param name="Revision">The revision the delta produced, played from its own memory.</param>
/// <param name="Channels">The settings the accepted revision dials, so a reload restores exactly what was applied.</param>
/// <param name="AppliedUtc">When it was applied, in UTC.</param>
public sealed record RefinementApplicationRecord(
    string DeltaId,
    RefinementRevision Revision,
    IReadOnlyList<ChannelConfig> Channels,
    DateTimeOffset AppliedUtc);

/// <summary>
/// One refinement session as the project stores it (T23.3): the base preset and its backup memory, the round it was
/// reconstructed from, the candidates that were evaluated, and — once the operator accepts one — the delta written to the
/// other memory. The session is the durable record of "what was A, what was proposed, what was applied, and how to get
/// back to A", so a reopened project can always return to its initial memory.
/// </summary>
/// <param name="Id">The session's id; unique within the project.</param>
/// <param name="RoundId">The round A was reconstructed from.</param>
/// <param name="AppliedConfigVersionId">The version A dials.</param>
/// <param name="Base">A's revision: always <see cref="RefinementMemorySlot.A"/>, the backup.</param>
/// <param name="Candidates">The candidates that were evaluated, in the design's order.</param>
/// <param name="Applied">The accepted delta and the revision it produced; null until one is accepted.</param>
/// <param name="CurrentSlot">The memory the DSP is currently playing.</param>
/// <param name="CreatedUtc">When the session was created, in UTC.</param>
/// <param name="UpdatedUtc">When it last changed, in UTC; null until it did.</param>
public sealed record RefinementSessionDocument(
    string Id,
    string RoundId,
    string AppliedConfigVersionId,
    RefinementRevision Base,
    IReadOnlyList<RefinementCandidateRecord> Candidates,
    RefinementApplicationRecord? Applied,
    RefinementMemorySlot CurrentSlot,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? UpdatedUtc = null)
{
    /// <summary>True when the DSP is playing the base revision: the state a rollback returns to.</summary>
    public bool IsOnBase => CurrentSlot == RefinementMemorySlot.A || Applied is null;

    /// <summary>The revision the DSP is playing: the applied one in B, or A itself.</summary>
    public RefinementRevision CurrentRevision => IsOnBase ? Base : Applied!.Revision;

    /// <summary>The settings the DSP is playing: A's when on base, the accepted delta's otherwise.</summary>
    /// <param name="baseChannels">A's settings, as the project holds them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="baseChannels"/> is null.</exception>
    public IReadOnlyList<ChannelConfig> CurrentChannels(IReadOnlyList<ChannelConfig> baseChannels)
    {
        ArgumentNullException.ThrowIfNull(baseChannels);
        return IsOnBase ? baseChannels : Applied!.Channels;
    }
}

/// <summary>
/// The operations that change a refinement session (T23.3): creating it from a reconstruction of A, recording the
/// candidates, accepting a delta into the other memory, and returning to A. Each returns the session it produced and
/// refuses — with a stable code and the reason in Portuguese — anything the project file would refuse, so the in-memory
/// session and the saved one always agree.
/// </summary>
public static class RefinementSessionLog
{
    /// <summary>Code of a session the project does not have.</summary>
    public const string UnknownSessionCode = "UNKNOWN_REFINEMENT_SESSION";

    /// <summary>Code of a candidate list that is empty or does not carry A.</summary>
    public const string InvalidCandidatesCode = "REFINEMENT_CANDIDATES_INVALID";

    /// <summary>Code of an acceptance of a delta the session never evaluated.</summary>
    public const string UnknownDeltaCode = "REFINEMENT_UNKNOWN_DELTA";

    /// <summary>
    /// Creates a session from a reconstruction of A and the evaluated candidates (T23.2, T23.3). A must be among the
    /// candidates — the decision is always made against it — and the base revision must be played from slot A.
    /// </summary>
    /// <param name="id">The session's id; must be unique in the project.</param>
    /// <param name="roundId">The round A was reconstructed from.</param>
    /// <param name="appliedConfigVersionId">The version A dials.</param>
    /// <param name="baseRevision">A's revision.</param>
    /// <param name="evaluation">The evaluation the candidates came from.</param>
    /// <param name="nowUtc">When the session is created.</param>
    /// <exception cref="RefinementRefusal">The session cannot be created; the message is in Portuguese.</exception>
    public static RefinementSessionDocument Create(
        string id,
        string roundId,
        string appliedConfigVersionId,
        RefinementRevision baseRevision,
        RefinementEvaluation evaluation,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(baseRevision);
        ArgumentNullException.ThrowIfNull(evaluation);

        if (string.IsNullOrWhiteSpace(id))
        {
            throw new RefinementRefusal(InvalidCandidatesCode, "A sessão de refinamento precisa de um identificador.");
        }

        if (string.IsNullOrWhiteSpace(roundId))
        {
            throw new RefinementRefusal(InvalidCandidatesCode, "Informe a rodada em que A foi reconstruído.");
        }

        if (string.IsNullOrWhiteSpace(appliedConfigVersionId))
        {
            throw new RefinementRefusal(InvalidCandidatesCode, "Informe a versão de configuração de A.");
        }

        if (baseRevision.Slot != RefinementMemorySlot.A)
        {
            throw new RefinementRefusal(
                RefinementCodes.SlotAProtectedCode,
                "A revisão base do refinamento é sempre a memória A, o backup do preset.");
        }

        if (evaluation.Candidates.Count == 0 ||
            !evaluation.Candidates.Any(candidate => candidate.Kind == RefinementDeltaKind.Unchanged))
        {
            throw new RefinementRefusal(
                InvalidCandidatesCode,
                "A avaliação precisa incluir o preset atual (A) entre os candidatos.");
        }

        var records = new RefinementCandidateRecord[evaluation.Candidates.Count];
        for (int i = 0; i < evaluation.Candidates.Count; i++)
        {
            RefinementCandidate candidate = evaluation.Candidates[i];
            records[i] = new RefinementCandidateRecord(
                candidate.Delta.DeltaId,
                candidate.Kind,
                candidate.Delta.Fingerprint,
                Array.AsReadOnly(CopyOf(candidate.Delta.Channels)),
                Array.AsReadOnly(candidate.Delta.Changes.ToArray()),
                candidate.Delta.ChangeCount,
                candidate.Metrics,
                candidate.Comparison,
                candidate.Recommended,
                candidate.Preserved,
                candidate.Reason,
                candidate.PostEq);
        }

        return new RefinementSessionDocument(
            id.Trim(),
            roundId,
            appliedConfigVersionId,
            baseRevision,
            Array.AsReadOnly(records),
            Applied: null,
            RefinementMemorySlot.A,
            nowUtc);
    }

    /// <summary>
    /// Records the acceptance of <paramref name="delta"/> (T23.3): it is applied over the session's CURRENT revision, into
    /// slot B, and the session's current memory becomes B. A stale delta — computed for another revision — is refused by
    /// <see cref="RefinementDelta.Apply"/> with <see cref="RefinementCodes.StaleBaseCode"/>, and a delta the session never
    /// evaluated is refused here.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <param name="delta">The delta to accept.</param>
    /// <param name="currentChannels">The settings the current revision dials.</param>
    /// <param name="revisionId">The new revision's id.</param>
    /// <param name="configVersionId">The configuration version the new revision describes.</param>
    /// <param name="nowUtc">When it is applied.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="RefinementRefusal">The delta cannot be accepted; the code says why.</exception>
    public static RefinementSessionDocument Accept(
        RefinementSessionDocument session,
        RefinementDelta delta,
        IReadOnlyList<ChannelConfig> currentChannels,
        string revisionId,
        string configVersionId,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(delta);
        ArgumentNullException.ThrowIfNull(currentChannels);

        bool evaluated = session.Candidates.Any(candidate =>
            string.Equals(candidate.DeltaId, delta.DeltaId, StringComparison.Ordinal));
        if (!evaluated)
        {
            throw new RefinementRefusal(
                UnknownDeltaCode,
                $"O delta '{delta.DeltaId}' não faz parte desta sessão de refinamento.");
        }

        if (delta.IsEmpty)
        {
            throw new RefinementRefusal(
                RefinementCodes.NoChangeCode,
                "O delta vazio reproduz A: não há nada a aplicar. A memória A já é o preset atual.");
        }

        // The delta is applied over the revision the DSP is playing NOW — A when nothing was applied yet, or the accepted
        // revision when the operator is refining a refinement. Its own base must match, which is what makes a delta from
        // another revision stale.
        RefinementRevision current = session.CurrentRevision;
        RefinementRevision produced = delta.Apply(
            current, currentChannels, RefinementMemorySlot.B, revisionId, configVersionId);

        return session with
        {
            Applied = new RefinementApplicationRecord(
                delta.DeltaId,
                produced,
                Array.AsReadOnly(CopyOf(delta.Channels)),
                nowUtc),
            CurrentSlot = RefinementMemorySlot.B,
            UpdatedUtc = nowUtc
        };
    }

    /// <summary>
    /// Returns the DSP to the initial memory (T23.3): the session plays A again, keeping the accepted revision recorded so
    /// the operator can go back to it. A session that never accepted anything is returned unchanged, which makes the
    /// operation idempotent.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <param name="nowUtc">When the return happened.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    public static RefinementSessionDocument ReturnToBase(RefinementSessionDocument session, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(session);

        return session.IsOnBase
            ? session
            : session with { CurrentSlot = RefinementMemorySlot.A, UpdatedUtc = nowUtc };
    }

    /// <summary>
    /// The first problem of <paramref name="session"/> as content, or null when it holds together: a session on base with
    /// no accepted delta, a base revision in slot B, or a session claiming to be in B without an applied delta. The
    /// references to the project's rounds and versions belong to <see cref="ProjectIntegrity"/>, which reads the whole
    /// project.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    public static string? FindProblem(RefinementSessionDocument session)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(session.Id))
        {
            return "o identificador da sessão de refinamento está vazio";
        }

        if (string.IsNullOrWhiteSpace(session.RoundId))
        {
            return $"a sessão de refinamento '{session.Id}' não informa a rodada";
        }

        if (string.IsNullOrWhiteSpace(session.AppliedConfigVersionId))
        {
            return $"a sessão de refinamento '{session.Id}' não informa a versão de configuração";
        }

        if (session.Base is null)
        {
            return $"a sessão de refinamento '{session.Id}' não informa a revisão base";
        }

        if (session.Base.Slot != RefinementMemorySlot.A)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"a revisão base da sessão '{session.Id}' precisa estar na memória A, não em {session.Base.Slot}");
        }

        if (string.IsNullOrWhiteSpace(session.Base.RevisionId) || string.IsNullOrWhiteSpace(session.Base.Fingerprint))
        {
            return $"a revisão base da sessão '{session.Id}' precisa de identificador e fingerprint";
        }

        if (session.Candidates is null)
        {
            return $"a sessão de refinamento '{session.Id}' não lista os candidatos";
        }

        if (session.CurrentSlot == RefinementMemorySlot.B && session.Applied is null)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"a sessão '{session.Id}' diz estar na memória B sem nenhum delta aplicado");
        }

        if (session.Applied is { } applied)
        {
            if (string.IsNullOrWhiteSpace(applied.DeltaId))
            {
                return $"o delta aplicado da sessão '{session.Id}' está vazio";
            }

            if (applied.Revision is null || applied.Revision.Slot != RefinementMemorySlot.B)
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"a revisão aplicada da sessão '{session.Id}' precisa estar na memória B");
            }

            if (applied.Channels is null || applied.Channels.Count == 0)
            {
                return $"o delta aplicado da sessão '{session.Id}' não traz as configurações dos canais";
            }
        }

        foreach (RefinementCandidateRecord candidate in session.Candidates)
        {
            if (candidate is null)
            {
                return $"a sessão '{session.Id}' lista um candidato vazio";
            }

            if (string.IsNullOrWhiteSpace(candidate.DeltaId))
            {
                return $"a sessão '{session.Id}' lista um candidato sem identificador";
            }

            if (candidate.Channels is null || candidate.Channels.Count == 0)
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"o candidato '{candidate.DeltaId}' da sessão '{session.Id}' não traz as configurações dos canais");
            }

            if (candidate.Changes is null)
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"o candidato '{candidate.DeltaId}' da sessão '{session.Id}' não lista as mudanças");
            }
        }

        return null;
    }

    private static ChannelConfig[] CopyOf(IReadOnlyList<ChannelConfig> channels)
    {
        var copy = new ChannelConfig[channels.Count];
        for (int i = 0; i < channels.Count; i++)
        {
            copy[i] = channels[i] ??
                throw new ArgumentException("Uma configuração de canal não pode ser nula.", nameof(channels));
        }

        return copy;
    }
}
