namespace Resonalyze.Tuning.Perceptual;

/// <summary>What a preset in a listening session is: a configuration version saved on its own, or a variant kept for A/B
/// listening (T18, T26). Stored and exchanged as text.</summary>
public enum PerceptualPresetKind
{
    /// <summary>A <see cref="Projects.ConfigVersion"/> of the project.</summary>
    ConfigVersion = 0,

    /// <summary>A <see cref="Projects.VariantDocument"/> of the project.</summary>
    Variant = 1
}

/// <summary>
/// One levelled preset of a blind session (T26). The token is the opaque name the listener reads while the session is
/// open; the real preset and the configuration version actually applied stay behind it until the session is revealed.
/// </summary>
/// <param name="Token">The opaque name, "A", "B", "C"…; unique within the session.</param>
/// <param name="Kind">Whether <paramref name="PresetId"/> names a configuration version or a variant.</param>
/// <param name="PresetId">The id of the configuration version or variant, as the project stores it.</param>
/// <param name="AppliedConfigVersionId">The configuration version the preset puts on the DSP. It must exist in the
/// project's <see cref="Projects.ConfigVersion"/> list: a preset that was never applied cannot anchor a confirmed front
/// bass attack.</param>
/// <param name="TrimDb">The level cut the T18 levelling applied, in dB (≤ 0); null when the preset was not levelled.</param>
/// <param name="ResidualDb">The level difference the trim's quantisation left, in dB; null when not levelled.</param>
/// <param name="TrimClamped">True when the cut hit the profile's gain floor, so the residual is larger than half the
/// step.</param>
/// <param name="OrderIndex">Where the preset sits in the proposed listening order, from 0.</param>
public sealed record PerceptualPresetEntry(
    string Token,
    PerceptualPresetKind Kind,
    string PresetId,
    string AppliedConfigVersionId,
    double? TrimDb,
    double? ResidualDb,
    bool TrimClamped,
    int OrderIndex);

/// <summary>One attribute judged in one round of one excerpt (T26).</summary>
/// <param name="Attribute">The attribute judged.</param>
/// <param name="Verdict">The verdict: a preference, a tie or inconclusive.</param>
/// <param name="PreferredToken">The token preferred; present only for <see cref="PerceptualVerdict.Preferred"/> and then a
/// token of the session.</param>
/// <param name="Notes">What the listener heard, in the user's own words; null when there is none.</param>
public sealed record PerceptualJudgement(
    PerceptualAttribute Attribute,
    PerceptualVerdict Verdict,
    string? PreferredToken,
    string? Notes);

/// <summary>
/// One listening sheet: an excerpt the user supplied, heard in one round, at one seat, with the judged attributes and the
/// front-bass confirmation (T26). Only the user's own identifiers are stored — an id, a name and an excerpt label — never
/// audio, lyrics or an official form.
/// </summary>
/// <param name="Id">Unique within the session.</param>
/// <param name="TrackId">The user's identifier for the track; free text, stored as given.</param>
/// <param name="TrackName">The user's name for the track.</param>
/// <param name="Excerpt">The part of the track that was heard, e.g. "0:42–1:05"; a label, not the audio.</param>
/// <param name="Round">The round number, from 1.</param>
/// <param name="Seat">Where the listener sat for this round, e.g. "motorista" or "p1".</param>
/// <param name="Judgements">The attributes judged in this round.</param>
/// <param name="FrontBassAttackConfirmed">True when the listener confirmed the bass attack comes from the front.</param>
/// <param name="FrontBassToken">The preset the confirmation is bound to; required when
/// <paramref name="FrontBassAttackConfirmed"/> is true.</param>
/// <param name="Evidence">The evidence note for the excerpt and round, in the user's own words; null when there is
/// none.</param>
/// <param name="CreatedUtc">When the sheet was recorded, in UTC.</param>
public sealed record PerceptualSheetEntry(
    string Id,
    string TrackId,
    string TrackName,
    string Excerpt,
    int Round,
    string Seat,
    IReadOnlyList<PerceptualJudgement> Judgements,
    bool FrontBassAttackConfirmed,
    string? FrontBassToken,
    string? Evidence,
    DateTimeOffset CreatedUtc);

/// <summary>
/// One blind listening session (T26), as the project file stores it: the levelled presets, where and in which season the
/// session was heard, the rubric, the seed of the proposed order, and every sheet recorded. While
/// <paramref name="RevealedUtc"/> is null the tokens stay opaque; revealing is a one-way act and keeps its timestamp.
/// </summary>
/// <param name="Id">Unique within the project.</param>
/// <param name="Name">The name the user gave the session.</param>
/// <param name="RubricId">The rubric the session was heard with; <see cref="PerceptualRubrics.NeutralId"/> for the neutral
/// one.</param>
/// <param name="Position">The listening position the session is judged at.</param>
/// <param name="Seat">Where the listener sat, e.g. "motorista"; free text.</param>
/// <param name="Season">The season or campaign the session belongs to, e.g. "verão 2026"; free text.</param>
/// <param name="Seed">The seed of the proposed order, as hexadecimal; null when the session was created before seeds were
/// recorded, which reads as not reproducible.</param>
/// <param name="CreatedUtc">When the session was created, in UTC.</param>
/// <param name="RevealedUtc">When the mapping was revealed, in UTC; null while the session is still blind.</param>
/// <param name="Presets">The levelled presets, in the proposed listening order.</param>
/// <param name="Entries">The sheets recorded, in the order they were added.</param>
public sealed record PerceptualSessionDocument(
    string Id,
    string Name,
    string RubricId,
    ListeningPosition Position,
    string Seat,
    string Season,
    string? Seed,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? RevealedUtc,
    IReadOnlyList<PerceptualPresetEntry> Presets,
    IReadOnlyList<PerceptualSheetEntry> Entries)
{
    /// <summary>True once the mapping was revealed.</summary>
    public bool IsRevealed => RevealedUtc is not null;
}
