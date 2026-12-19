namespace Resonalyze.Tuning.Copilot;

/// <summary>
/// A refused copilot operation (T27): a stable English code the CLI and the tests branch on, and the reason in Portuguese
/// the user reads. The codes are shared by the validator and the HTTP routes, so a stale opinion reads the same wherever
/// it is refused.
/// </summary>
public sealed class CopilotRefusal : Exception
{
    /// <summary>The opinion (or the request) names another session revision than the current one.</summary>
    public const string StaleRevisionCode = "COPILOT_STALE_REVISION";

    /// <summary>The opinion cites evidence the context does not carry.</summary>
    public const string UnknownEvidenceCode = "COPILOT_UNKNOWN_EVIDENCE";

    /// <summary>The opinion names a candidate, a base or a point the context does not carry.</summary>
    public const string UnknownCandidateCode = "COPILOT_UNKNOWN_CANDIDATE";

    /// <summary>The opinion carries no hypothesis.</summary>
    public const string NoHypothesisCode = "COPILOT_NO_HYPOTHESIS";

    /// <summary>The opinion carries no discriminating test.</summary>
    public const string NoDiscriminatingTestCode = "COPILOT_NO_DISCRIMINATING_TEST";

    /// <summary>The operation needs a model, and the copilot is off.</summary>
    public const string OfflineModeCode = "COPILOT_OFFLINE_MODE";

    /// <summary>The operation needs the reviewer, and the mode has none.</summary>
    public const string NoReviewerCode = "COPILOT_NO_REVIEWER";

    /// <summary>The request is malformed: a member is missing or outside its type.</summary>
    public const string InvalidCode = "COPILOT_INVALID";

    /// <summary>A refused operation with its code and the reason in Portuguese.</summary>
    public CopilotRefusal(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>The stable English code, e.g. <see cref="StaleRevisionCode"/>.</summary>
    public string Code { get; }

    /// <summary>The HTTP status the refusal answers with: 409 for a stale revision or a closed mode, 400 for the rest.</summary>
    public int StatusCode => Code switch
    {
        StaleRevisionCode => 409,
        OfflineModeCode => 409,
        NoReviewerCode => 409,
        _ => 400
    };
}
