using System.Globalization;

namespace Resonalyze.Tuning.Copilot;

/// <summary>
/// Refuses a copilot opinion or review that the session cannot support (T27). An opinion is only accepted while it was
/// produced against the CURRENT session revision, and only when every id it names — the base, the candidates, the
/// evidence, the point — exists in the context it was answered from; it must state a hypothesis and a discriminating test,
/// because an opinion that cannot be tested cannot be adopted. Every refusal carries a stable code and the reason in
/// Portuguese.
/// </summary>
/// <remarks>
/// The validator is the same one the HTTP route runs before storing an opinion, so a stored opinion is always one the
/// engine could check. It never rewrites an opinion: a refusal names what is wrong and the caller decides whether to ask
/// again.
/// </remarks>
public static class CopilotOpinionValidator
{
    /// <summary>
    /// The first problem of <paramref name="opinion"/> against <paramref name="context"/>, or null when it may be accepted.
    /// </summary>
    /// <param name="opinion">The opinion to check.</param>
    /// <param name="context">The deterministic context it was answered from.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static CopilotRefusal? FindProblem(CopilotOpinion? opinion, CopilotContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (opinion is null)
        {
            return new CopilotRefusal(CopilotRefusal.InvalidCode, "O parecer do copiloto está vazio.");
        }

        // The revision first: an opinion of another session may cite ids that still exist by coincidence, and accepting it
        // would attach a conclusion to a session it never saw.
        if (!string.Equals(opinion.SessionRevisionId, context.SessionRevisionId, StringComparison.Ordinal))
        {
            return new CopilotRefusal(
                CopilotRefusal.StaleRevisionCode,
                "O parecer foi produzido para outra revisão da sessão. Peça um novo parecer sobre o contexto atual.");
        }

        if (opinion.Provenance is null || string.IsNullOrWhiteSpace(opinion.Provenance.Provider) ||
            string.IsNullOrWhiteSpace(opinion.Provenance.Model))
        {
            return new CopilotRefusal(
                CopilotRefusal.InvalidCode,
                "O parecer precisa dizer o provedor e o modelo que o produziram.");
        }

        if (!string.Equals(opinion.Provenance.SessionRevisionId, context.SessionRevisionId, StringComparison.Ordinal))
        {
            return new CopilotRefusal(
                CopilotRefusal.StaleRevisionCode,
                "A proveniência do parecer aponta para outra revisão da sessão que o parecer em si.");
        }

        if (string.IsNullOrWhiteSpace(opinion.BaseId))
        {
            return new CopilotRefusal(
                CopilotRefusal.InvalidCode,
                "O parecer precisa nomear a versão de configuração de base a que se refere.");
        }

        if (!IsKnownBase(opinion.BaseId, context))
        {
            return new CopilotRefusal(
                CopilotRefusal.UnknownCandidateCode,
                $"O parecer cita a base '{opinion.BaseId}', que não existe no contexto desta sessão.");
        }

        foreach (string candidateId in opinion.CandidateIds ?? Array.Empty<string>())
        {
            if (!context.HasCandidate(candidateId))
            {
                return new CopilotRefusal(
                    CopilotRefusal.UnknownCandidateCode,
                    $"O parecer cita o candidato '{candidateId}', que não existe no contexto desta sessão.");
            }
        }

        if (opinion.Band is null || !opinion.Band.IsUsable)
        {
            return new CopilotRefusal(
                CopilotRefusal.InvalidCode,
                "O parecer precisa indicar a banda a que se refere, por nome ou por faixa em Hz.");
        }

        if (opinion.PointId is { } pointId && !context.PointIds.Contains(pointId, StringComparer.Ordinal))
        {
            return new CopilotRefusal(
                CopilotRefusal.InvalidCode,
                $"O parecer cita o ponto '{pointId}', que não existe no contexto desta sessão.");
        }

        // Every id the opinion cites — in its own list or through an observation — must be evidence of THIS context.
        foreach (string evidenceId in opinion.CitedEvidenceIds())
        {
            if (context.Find(evidenceId) is null)
            {
                return new CopilotRefusal(
                    CopilotRefusal.UnknownEvidenceCode,
                    $"O parecer cita a evidência '{evidenceId}', que não existe no contexto desta sessão.");
            }
        }

        foreach (CopilotObservation observation in opinion.Observations ?? Array.Empty<CopilotObservation>())
        {
            if (observation?.Quantity is null || string.IsNullOrWhiteSpace(observation.Quantity.Unit))
            {
                return new CopilotRefusal(
                    CopilotRefusal.InvalidCode,
                    "Toda observação do parecer precisa de uma leitura com unidade.");
            }
        }

        if (string.IsNullOrWhiteSpace(opinion.Hypothesis))
        {
            return new CopilotRefusal(
                CopilotRefusal.NoHypothesisCode,
                "O parecer não apresenta hipótese: sem ela não há o que confirmar por ensaio.");
        }

        if (string.IsNullOrWhiteSpace(opinion.DiscriminatingTest))
        {
            return new CopilotRefusal(
                CopilotRefusal.NoDiscriminatingTestCode,
                "O parecer não sugere um teste discriminante: sem ele a hipótese não pode ser confirmada nem refutada.");
        }

        return null;
    }

    /// <summary>
    /// The first problem of <paramref name="review"/> against <paramref name="context"/> and the opinion it reviews, or null
    /// when it may be accepted.
    /// </summary>
    /// <param name="review">The review to check.</param>
    /// <param name="opinion">The primary opinion it reviews.</param>
    /// <param name="context">The deterministic context both were answered from.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static CopilotRefusal? FindProblem(CopilotReview? review, CopilotOpinion opinion, CopilotContext context)
    {
        ArgumentNullException.ThrowIfNull(opinion);
        ArgumentNullException.ThrowIfNull(context);
        if (review is null)
        {
            return new CopilotRefusal(CopilotRefusal.InvalidCode, "A revisão do copiloto está vazia.");
        }

        if (!string.Equals(review.SessionRevisionId, context.SessionRevisionId, StringComparison.Ordinal))
        {
            return new CopilotRefusal(
                CopilotRefusal.StaleRevisionCode,
                "A revisão foi produzida para outra revisão da sessão. Peça uma nova revisão sobre o contexto atual.");
        }

        if (review.Provenance is null || string.IsNullOrWhiteSpace(review.Provenance.Provider) ||
            string.IsNullOrWhiteSpace(review.Provenance.Model))
        {
            return new CopilotRefusal(
                CopilotRefusal.InvalidCode,
                "A revisão precisa dizer o provedor e o modelo que a produziram.");
        }

        if (review.Provenance.Role != CopilotRole.Reviewer)
        {
            return new CopilotRefusal(
                CopilotRefusal.InvalidCode,
                "A revisão precisa vir do papel de revisor.");
        }

        // The reviewer must be a different seat from the primary: a second opinion from the same model is not a review.
        if (string.Equals(review.Provenance.Provider, opinion.Provenance?.Provider, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(review.Provenance.Model, opinion.Provenance?.Model, StringComparison.OrdinalIgnoreCase))
        {
            return new CopilotRefusal(
                CopilotRefusal.InvalidCode,
                "A revisão precisa vir de um provedor ou modelo diferente do principal para ser uma segunda opinião.");
        }

        if (!Enum.IsDefined(review.Verdict))
        {
            return new CopilotRefusal(CopilotRefusal.InvalidCode, "O parecer da revisão não é válido.");
        }

        if (string.IsNullOrWhiteSpace(review.Reasoning))
        {
            return new CopilotRefusal(
                CopilotRefusal.InvalidCode,
                "A revisão precisa explicar, em português, por que concorda ou discorda.");
        }

        IReadOnlyList<string> disputed = review.DisputedEvidenceIds ?? Array.Empty<string>();
        if (review.Verdict == CopilotReviewVerdict.Disagrees)
        {
            if (disputed.Count == 0)
            {
                return new CopilotRefusal(
                    CopilotRefusal.InvalidCode,
                    "Uma revisão que discorda precisa apontar ao menos uma evidência do parecer principal.");
            }

            if (string.IsNullOrWhiteSpace(review.DiscriminatingTest))
            {
                return new CopilotRefusal(
                    CopilotRefusal.NoDiscriminatingTestCode,
                    "Uma revisão que discorda precisa sugerir o teste discriminante que resolveria a divergência.");
            }
        }

        IReadOnlyList<string> cited = opinion.CitedEvidenceIds();
        foreach (string evidenceId in disputed)
        {
            if (context.Find(evidenceId) is null)
            {
                return new CopilotRefusal(
                    CopilotRefusal.UnknownEvidenceCode,
                    $"A revisão cita a evidência '{evidenceId}', que não existe no contexto desta sessão.");
            }

            if (!cited.Contains(evidenceId, StringComparer.Ordinal))
            {
                return new CopilotRefusal(
                    CopilotRefusal.UnknownEvidenceCode,
                    $"A revisão disputa a evidência '{evidenceId}', que não é citada pelo parecer principal.");
            }
        }

        return null;
    }

    /// <summary>
    /// Runs <see cref="FindProblem(CopilotOpinion?, CopilotContext)"/> and throws when the opinion is refused.
    /// </summary>
    /// <exception cref="CopilotRefusal">The opinion is refused; the message is in Portuguese.</exception>
    public static CopilotOpinion Accept(CopilotOpinion? opinion, CopilotContext context)
    {
        if (FindProblem(opinion, context) is { } refusal)
        {
            throw refusal;
        }

        return opinion!;
    }

    /// <summary>
    /// Runs <see cref="FindProblem(CopilotReview?, CopilotOpinion, CopilotContext)"/> and throws when the review is refused.
    /// </summary>
    /// <exception cref="CopilotRefusal">The review is refused; the message is in Portuguese.</exception>
    public static CopilotReview Accept(CopilotReview? review, CopilotOpinion opinion, CopilotContext context)
    {
        if (FindProblem(review, opinion, context) is { } refusal)
        {
            throw refusal;
        }

        return review!;
    }

    // The base may be the context's own base, or one of its candidates: a session whose base is also a candidate — a
    // project comparing two versions of the same preset — names the same id either way.
    private static bool IsKnownBase(string baseId, CopilotContext context) =>
        string.Equals(baseId, context.BaseId, StringComparison.Ordinal) || context.HasCandidate(baseId);

    /// <summary>The count of an opinion's citations, for a log line; never a value from the opinion itself.</summary>
    /// <param name="opinion">The opinion.</param>
    public static string DescribeCitations(CopilotOpinion opinion)
    {
        ArgumentNullException.ThrowIfNull(opinion);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{opinion.CitedEvidenceIds().Count} evidência(s), {opinion.Observations?.Count ?? 0} observação(ões)");
    }
}
