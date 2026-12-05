using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The verification's answer (Req. 23.1–23.4): whether the applied configuration checks out, each sum's comparison, the
/// suspected causes ordered by the part of the difference each explains, and the variants levelled for A/B listening. The
/// context travels in the report, so a consumer never has to guess which session intent, preset, raw round or applied
/// version produced it (Req. 16.9, 21.10).
/// </summary>
/// <param name="Passed">True when every readable band's error stays at 1 dB or under.</param>
/// <param name="Context">The session intent and the distinct version references the report echoes back.</param>
/// <param name="Sums">One comparison per verified sum, in the sums' own order.</param>
/// <param name="Causes">The suspected causes, best first; empty when the verification passed.</param>
/// <param name="Ab">The variants levelled for listening, best first; empty when the project has none.</param>
public sealed record VerificationReport(
    bool Passed,
    VerificationContext Context,
    IReadOnlyList<SumComparison> Sums,
    IReadOnlyList<CauseHypothesis> Causes,
    IReadOnlyList<AbVariant> Ab)
{
    /// <summary>The comparison of the sum named <paramref name="key"/>; null when the report carries none.</summary>
    public SumComparison? SumOf(string key) =>
        Sums.FirstOrDefault(sum => string.Equals(sum.Key, key, StringComparison.Ordinal));
}