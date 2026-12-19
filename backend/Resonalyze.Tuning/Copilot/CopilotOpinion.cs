namespace Resonalyze.Tuning.Copilot;

/// <summary>
/// Where an opinion came from (T27): the provider, the model, the role it occupied and the session revision it read. A
/// credential is never part of this record — only the name of the provider and of the model, so the user can tell which
/// model said what and compare their effectiveness later.
/// </summary>
/// <param name="Provider">The provider id, e.g. <c>offline</c>, <c>openai-compatible</c> or <c>anthropic</c>.</param>
/// <param name="Model">The model id as the provider names it, e.g. <c>gpt-x</c>.</param>
/// <param name="Role">Whether the opinion is the primary's or the reviewer's.</param>
/// <param name="SessionRevisionId">The session revision the opinion was produced against.</param>
/// <param name="CreatedUtc">When the opinion was produced, in UTC.</param>
public sealed record CopilotProvenance(
    string Provider,
    string Model,
    CopilotRole Role,
    string SessionRevisionId,
    DateTimeOffset CreatedUtc);

/// <summary>
/// One observation of an opinion (T27): the evidence it rests on, by id, and the reading it states, with its unit. The
/// reading is the model's restatement of the evidence, so the validator requires that the evidence exists; the number is
/// kept as the model wrote it and never replaces the engine's own value.
/// </summary>
/// <param name="EvidenceId">The id of an evidence of the context.</param>
/// <param name="Quantity">The reading the opinion draws from that evidence, with its unit.</param>
public sealed record CopilotObservation(string EvidenceId, CopilotQuantity Quantity);

/// <summary>
/// The copilot's opinion about a session (T27): the revision and the ids it read, the band and the point it is about, the
/// values with their units and the evidence they came from, the uncertainty, the hypothesis and the discriminating test
/// that would settle it. It is an interpretation of what the engine and the listener produced — never a replacement for
/// either — and it is refused unless every id it names exists in the context and the session revision is current.
/// </summary>
/// <param name="SessionRevisionId">The session revision the opinion was produced against.</param>
/// <param name="BaseId">The configuration version the opinion is about.</param>
/// <param name="CandidateIds">The candidate ids the opinion compares; may be empty when the opinion is about the base
/// alone.</param>
/// <param name="Band">The band the opinion is about.</param>
/// <param name="PointId">The microphone point the opinion is about; null when it covers every point.</param>
/// <param name="Observations">The readings, each with the evidence it came from.</param>
/// <param name="EvidenceIds">Every evidence the opinion cites, including the observations'.</param>
/// <param name="Uncertainties">What limits the opinion, in Portuguese, each with its unit when it is a quantity.</param>
/// <param name="Hypothesis">The hypothesis, in Portuguese: what the opinion believes and why.</param>
/// <param name="DiscriminatingTest">The test that would settle the hypothesis, in Portuguese: what to measure, where, and
/// what result would confirm or refute it.</param>
/// <param name="Provenance">The provider, model, role, revision and time behind the opinion.</param>
public sealed record CopilotOpinion(
    string SessionRevisionId,
    string BaseId,
    IReadOnlyList<string> CandidateIds,
    CopilotBandRef Band,
    string? PointId,
    IReadOnlyList<CopilotObservation> Observations,
    IReadOnlyList<string> EvidenceIds,
    IReadOnlyList<CopilotUncertainty> Uncertainties,
    string Hypothesis,
    string DiscriminatingTest,
    CopilotProvenance Provenance)
{
    /// <summary>Every evidence id the opinion cites, the observations' included, in a deterministic order.</summary>
    public IReadOnlyList<string> CitedEvidenceIds()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ids = new List<string>(EvidenceIds.Count + Observations.Count);
        foreach (string id in EvidenceIds)
        {
            if (seen.Add(id))
            {
                ids.Add(id);
            }
        }

        foreach (CopilotObservation observation in Observations)
        {
            if (seen.Add(observation.EvidenceId))
            {
                ids.Add(observation.EvidenceId);
            }
        }

        ids.Sort(StringComparer.Ordinal);
        return Array.AsReadOnly(ids.ToArray());
    }
}

/// <summary>One uncertainty an opinion states (T27): what is not known, and how much it could move the reading.</summary>
/// <param name="Key">A stable English key, e.g. <c>pointCoverage</c>.</param>
/// <param name="Description">What is uncertain, in Portuguese.</param>
/// <param name="Quantity">The size of the uncertainty with its unit; null when it is not a quantity.</param>
public sealed record CopilotUncertainty(string Key, string Description, CopilotQuantity? Quantity = null);

/// <summary>
/// A reviewer's answer to a primary opinion (T27): whether it agrees, which of the primary's evidence ids it disputes, the
/// reasoning in Portuguese, and the test it would run to settle the disagreement. A reviewer that disputes evidence must
/// name evidence of the context, exactly as the primary must.
/// </summary>
/// <param name="SessionRevisionId">The session revision the review was produced against.</param>
/// <param name="PrimaryProvider">The provider of the opinion reviewed.</param>
/// <param name="PrimaryModel">The model of the opinion reviewed.</param>
/// <param name="Verdict">Whether the reviewer agrees, disagrees or could not decide.</param>
/// <param name="DisputedEvidenceIds">The primary's evidence ids the reviewer disputes; empty when it agrees or cannot
/// decide.</param>
/// <param name="Reasoning">Why, in Portuguese.</param>
/// <param name="DiscriminatingTest">The test that would settle the divergence, in Portuguese; required when the reviewer
/// disagrees.</param>
/// <param name="Provenance">The reviewer's provider, model, role, revision and time.</param>
public sealed record CopilotReview(
    string SessionRevisionId,
    string PrimaryProvider,
    string PrimaryModel,
    CopilotReviewVerdict Verdict,
    IReadOnlyList<string> DisputedEvidenceIds,
    string Reasoning,
    string? DiscriminatingTest,
    CopilotProvenance Provenance);
