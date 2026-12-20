using System.Globalization;

namespace Resonalyze.Tuning.Perceptual;

/// <summary>How often one token won one attribute (T26).</summary>
/// <param name="Token">The opaque preset token.</param>
/// <param name="Wins">How many rounds preferred it on this attribute.</param>
public sealed record PerceptualAttributeTally(string Token, int Wins);

/// <summary>The tally of one attribute over the session's sheets (T26). A tie and an inconclusive verdict belong to the
/// attribute, not to a preset: they say the listener could not separate the presets, so they are never attributed to
/// one.</summary>
/// <param name="Attribute">The attribute tallied.</param>
/// <param name="Label">The attribute in Portuguese.</param>
/// <param name="Tallies">One tally per preset token, in the session's order.</param>
/// <param name="Ties">How many rounds tied on this attribute.</param>
/// <param name="Inconclusive">How many rounds could not judge this attribute.</param>
public sealed record PerceptualAttributeSummary(
    PerceptualAttribute Attribute,
    string Label,
    IReadOnlyList<PerceptualAttributeTally> Tallies,
    int Ties,
    int Inconclusive);

/// <summary>
/// The comparative summary of a revealed session (T26): how often each token won, tied or stayed inconclusive per
/// attribute, which excerpts and rounds fed it, and the front-bass confirmations with the preset each one is bound to.
/// <para>The summary is evidence, never a score: it counts what the listener reported and deliberately carries no
/// weighted total, no ranking and no classification. <see cref="NoOfficialScoreStatement"/> says so on every read, and
/// <see cref="IsOfficialScore"/> is always false.</para>
/// </summary>
/// <param name="SessionId">The session summarised.</param>
/// <param name="IsRevealed">True when the session was revealed; the token-to-preset mapping is published only then.</param>
/// <param name="IsOfficialScore">Always false.</param>
/// <param name="NoOfficialScoreStatement">The non-estimation statement, in Portuguese.</param>
/// <param name="Attributes">The per-attribute tallies, in the rubric's order.</param>
/// <param name="Presets">The presets with their tokens; the real ids are cleared while the session is blind.</param>
/// <param name="FrontBassConfirmations">The sheets that confirmed the front bass attack, with the token and the applied
/// version that sustained each confirmation.</param>
/// <param name="Excerpts">The user's track identifiers and excerpts that were heard, in the order they were added.</param>
/// <param name="Ties">How many judgements were ties.</param>
/// <param name="Inconclusive">How many judgements were inconclusive.</param>
/// <param name="Messages">What the user needs to know about the summary, in Portuguese.</param>
public sealed record PerceptualSummary(
    string SessionId,
    bool IsRevealed,
    bool IsOfficialScore,
    string NoOfficialScoreStatement,
    IReadOnlyList<PerceptualAttributeSummary> Attributes,
    IReadOnlyList<PerceptualPresetEntry> Presets,
    IReadOnlyList<PerceptualFrontBassConfirmation> FrontBassConfirmations,
    IReadOnlyList<PerceptualExcerpt> Excerpts,
    int Ties,
    int Inconclusive,
    IReadOnlyList<string> Messages);

/// <summary>One confirmed front bass attack and the preset applied when it was heard (T26).</summary>
/// <param name="SheetId">The sheet that confirmed it.</param>
/// <param name="TrackId">The user's track identifier.</param>
/// <param name="Excerpt">The excerpt label.</param>
/// <param name="Round">The round number.</param>
/// <param name="Token">The preset token the confirmation is bound to.</param>
/// <param name="AppliedConfigVersionId">The configuration version that preset applies; the confirmation is only valid
/// because this version exists in the project.</param>
public sealed record PerceptualFrontBassConfirmation(
    string SheetId,
    string TrackId,
    string Excerpt,
    int Round,
    string Token,
    string AppliedConfigVersionId);

/// <summary>One excerpt the user supplied and how many rounds heard it (T26).</summary>
/// <param name="TrackId">The user's track identifier.</param>
/// <param name="TrackName">The user's track name.</param>
/// <param name="Excerpt">The excerpt label.</param>
/// <param name="Rounds">How many sheets heard it.</param>
public sealed record PerceptualExcerpt(string TrackId, string TrackName, string Excerpt, int Rounds);

/// <summary>Builds the comparative summary of a perceptual session (T26).</summary>
public static class PerceptualSummaryBuilder
{
    /// <summary>
    /// The summary of <paramref name="session"/>. While the session is blind the presets keep their tokens but lose the
    /// real ids, so a client that reads the summary cannot learn which configuration is behind a token before the
    /// reveal.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    public static PerceptualSummary Build(PerceptualSessionDocument session)
    {
        ArgumentNullException.ThrowIfNull(session);

        PerceptualRubric rubric = PerceptualRubrics.Find(session.RubricId) ?? PerceptualRubrics.Neutral;
        bool revealed = session.IsRevealed;

        var wins = new Dictionary<PerceptualAttribute, Dictionary<string, int>>();
        var attributeTies = new Dictionary<PerceptualAttribute, int>();
        var attributeUnknown = new Dictionary<PerceptualAttribute, int>();
        foreach (PerceptualAttribute attribute in AttributesOf(rubric))
        {
            var perToken = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (PerceptualPresetEntry preset in session.Presets)
            {
                perToken[preset.Token] = 0;
            }

            wins[attribute] = perToken;
            attributeTies[attribute] = 0;
            attributeUnknown[attribute] = 0;
        }

        int ties = 0;
        int inconclusive = 0;
        var confirmations = new List<PerceptualFrontBassConfirmation>();
        var excerpts = new List<PerceptualExcerpt>();
        var excerptRounds = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (PerceptualSheetEntry sheet in session.Entries)
        {
            foreach (PerceptualJudgement judgement in sheet.Judgements)
            {
                if (judgement.Verdict == PerceptualVerdict.Tie)
                {
                    ties++;
                }
                else if (judgement.Verdict == PerceptualVerdict.Inconclusive)
                {
                    inconclusive++;
                }

                if (!wins.TryGetValue(judgement.Attribute, out Dictionary<string, int>? perToken))
                {
                    continue;
                }

                switch (judgement.Verdict)
                {
                    case PerceptualVerdict.Preferred when judgement.PreferredToken is { } preferred &&
                                                          perToken.ContainsKey(preferred):
                        perToken[preferred]++;
                        break;
                    case PerceptualVerdict.Tie:
                        attributeTies[judgement.Attribute]++;
                        break;
                    case PerceptualVerdict.Inconclusive:
                        attributeUnknown[judgement.Attribute]++;
                        break;
                }
            }

            if (sheet.FrontBassAttackConfirmed && sheet.FrontBassToken is { } frontToken)
            {
                PerceptualPresetEntry? preset = session.Presets.FirstOrDefault(
                    entry => string.Equals(entry.Token, frontToken, StringComparison.Ordinal));
                if (preset is not null)
                {
                    confirmations.Add(new PerceptualFrontBassConfirmation(
                        sheet.Id, sheet.TrackId, sheet.Excerpt, sheet.Round, frontToken, preset.AppliedConfigVersionId));
                }
            }

            string key = ExcerptKey(sheet.TrackId, sheet.Excerpt);
            if (excerptRounds.TryAdd(key, 1))
            {
                excerpts.Add(new PerceptualExcerpt(sheet.TrackId, sheet.TrackName, sheet.Excerpt, 1));
            }
            else
            {
                int index = excerpts.FindIndex(
                    excerpt => string.Equals(ExcerptKey(excerpt.TrackId, excerpt.Excerpt), key, StringComparison.Ordinal));
                excerpts[index] = excerpts[index] with { Rounds = excerptRounds[key] + 1 };
                excerptRounds[key]++;
            }
        }

        var attributes = new List<PerceptualAttributeSummary>(wins.Count);
        foreach ((PerceptualAttribute attribute, Dictionary<string, int> perToken) in wins)
        {
            var list = new List<PerceptualAttributeTally>(session.Presets.Count);
            foreach (PerceptualPresetEntry preset in session.Presets)
            {
                list.Add(new PerceptualAttributeTally(preset.Token, perToken[preset.Token]));
            }

            attributes.Add(new PerceptualAttributeSummary(
                attribute,
                PerceptualLabels.Attribute(attribute),
                Array.AsReadOnly(list.ToArray()),
                attributeTies[attribute],
                attributeUnknown[attribute]));
        }

        var publishedPresets = new List<PerceptualPresetEntry>(session.Presets.Count);
        foreach (PerceptualPresetEntry preset in session.Presets)
        {
            publishedPresets.Add(revealed
                ? preset
                : preset with
                {
                    PresetId = string.Empty,
                    AppliedConfigVersionId = string.Empty,
                    TrimDb = null,
                    ResidualDb = null,
                    TrimClamped = false
                });
        }

        var messages = new List<string>(2);
        if (session.Entries.Count == 0)
        {
            messages.Add("A sessão ainda não tem nenhuma ficha de escuta.");
        }

        if (!revealed)
        {
            messages.Add("A sessão continua cega: os presets aparecem apenas pelos tokens até a revelação.");
        }

        return new PerceptualSummary(
            session.Id,
            revealed,
            IsOfficialScore: false,
            PerceptualRubrics.NoOfficialScoreStatement,
            Array.AsReadOnly(attributes.ToArray()),
            Array.AsReadOnly(publishedPresets.ToArray()),
            Array.AsReadOnly(confirmations.ToArray()),
            Array.AsReadOnly(excerpts.ToArray()),
            ties,
            inconclusive,
            Array.AsReadOnly(messages.ToArray()));
    }

    private static IEnumerable<PerceptualAttribute> AttributesOf(PerceptualRubric rubric)
    {
        var seen = new HashSet<PerceptualAttribute>();
        foreach (PerceptualCriterion criterion in rubric.Criteria)
        {
            if (seen.Add(criterion.Attribute))
            {
                yield return criterion.Attribute;
            }
        }
    }

    private static string ExcerptKey(string trackId, string excerpt) =>
        string.Create(CultureInfo.InvariantCulture, $"{trackId}\u0001{excerpt}");
}
