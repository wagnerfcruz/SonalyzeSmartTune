using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Verification;

/// <summary>Structured reason why a requested verification sum could not be approved or compared (N04).</summary>
public enum VerificationFailureReason
{
    /// <summary>The sum was compared and exceeded acoustic error or arrival tolerance.</summary>
    AcousticFailure = 0,

    /// <summary>The sum was compared, but one or more junction bands had insufficient readable coverage.</summary>
    InsufficientCoverage = 1,

    /// <summary>At least one member channel lacked a usable solo plant at the verification point.</summary>
    MissingPlant = 2,

    /// <summary>At least one member channel was missing from the applied configuration version.</summary>
    MissingAppliedConfig = 3,

    /// <summary>The verification capture's microphone point could not be resolved canonically.</summary>
    InvalidPoint = 4,

    /// <summary>The verification capture's sum target (kind, group or member list) could not be resolved.</summary>
    UnresolvedTarget = 5,

    /// <summary>A member capture's electrical chain was indeterminate (e.g., PEQ unknown).</summary>
    IndeterminateChain = 6,

    /// <summary>A capture lacked a usable timing reference (e.g., minimum-phase or no loopback).</summary>
    UnusableTimeReference = 7,

    /// <summary>The capture's impulse could not be decoded or was empty/non-finite.</summary>
    InvalidImpulse = 8,

    /// <summary>A phase rotation could not be simulated or de-embedded without a verified/compatible rotation law.</summary>
    MismatchedRotationLaw = 9,

    /// <summary>The requested id is not a verification sum of the round.</summary>
    UnknownMeasurement = 10,

    /// <summary>The sum, or a member channel's capture, was rejected by a quality gate (clipping, noise, coherence).</summary>
    FailedQuality = 11
}

/// <summary>
/// Explicit, traceable refusal for one requested verification sum that could not be compared (N04).
/// Any refusal prevents global approval (<see cref="VerificationReport.Passed"/> is false).
/// </summary>
public sealed record VerificationRefusal(
    string MeasurementId,
    string? Key,
    string? PointId,
    VerificationFailureReason Reason,
    string Code,
    string Message,
    IReadOnlyList<string>? MissingChannelIds = null);

/// <summary>
/// The verification's answer (Req. 23.1–23.4): whether the applied configuration checks out, each sum's comparison, the
/// suspected causes ordered by the part of the difference each explains, and the variants levelled for A/B listening. The
/// context travels in the report, so a consumer never has to guess which session intent, preset, raw round or applied
/// version produced it (Req. 16.9, 21.10).
/// </summary>
/// <param name="Passed">True only when every requested sum was resolved, had full coverage and stayed within limits.</param>
/// <param name="Context">The session intent and the distinct version references the report echoes back.</param>
/// <param name="Sums">One comparison per resolved sum, in the sums' own order.</param>
/// <param name="Causes">The suspected causes, best first; empty when the verification passed or no measured sum failed.</param>
/// <param name="Ab">The variants levelled for listening, best first; empty when the project has none.</param>
/// <param name="Refusals">Explicit refusals for requested sums that could not be compared; empty when all resolved.</param>
public sealed record VerificationReport(
    bool Passed,
    VerificationContext Context,
    IReadOnlyList<SumComparison> Sums,
    IReadOnlyList<CauseHypothesis> Causes,
    IReadOnlyList<AbVariant> Ab,
    IReadOnlyList<VerificationRefusal>? Refusals = null)
{
    /// <summary>The refusals for unresolved requested sums (never null).</summary>
    public IReadOnlyList<VerificationRefusal> UnresolvedSums => Refusals ?? Array.Empty<VerificationRefusal>();

    /// <summary>The comparison of the sum named <paramref name="key"/>; null when the report carries none.</summary>
    public SumComparison? SumOf(string key) =>
        Sums.FirstOrDefault(sum => string.Equals(sum.Key, key, StringComparison.Ordinal));
}