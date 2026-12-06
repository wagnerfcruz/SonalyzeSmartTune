namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The context every verification and A/B result carries (Req. 16.9, 21.10, 23.5): which session intent produced it, which
/// existing preset it refers to, which raw round was measured, which configuration version was applied to the DSP and which
/// configuration version the variant is based on. The five references are kept DISTINCT — the raw version of a round is not
/// the version applied on the DSP, and a variant names its own base.
/// </summary>
/// <param name="Intent">The session intent: a new tuning or a reference to an existing preset.</param>
/// <param name="PresetConfigVersionId">The existing preset's configuration version; null for a new tuning.</param>
/// <param name="RoundId">The round the captures were taken in.</param>
/// <param name="RoundConfigVersionId">The configuration version the round was measured under, the raw one.</param>
/// <param name="AppliedConfigVersionId">The configuration version the user applied to the DSP and that the prediction
/// assumes.</param>
/// <param name="BaseConfigVersionId">The configuration version the A/B variants are based on; null when the project has no
/// variant to compare.</param>
public sealed record VerificationContext(
    string Intent,
    string? PresetConfigVersionId,
    string RoundId,
    string? RoundConfigVersionId,
    string? AppliedConfigVersionId,
    string? BaseConfigVersionId);
