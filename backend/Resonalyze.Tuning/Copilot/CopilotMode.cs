namespace Resonalyze.Tuning.Copilot;

/// <summary>
/// How the optional copilot takes part in a session (T27): it may be off, in which case the deterministic engine alone
/// computes every applicable value and finishes the adjustment; one model may be consulted; or a second model may review
/// the divergences after the control measurement.
/// </summary>
public enum CopilotMode
{
    /// <summary>The copilot is off. No external call is made, and the engine computes every value it can.</summary>
    Offline = 0,

    /// <summary>One primary model answers; the engine still computes every value and the opinion only interprets it.</summary>
    Copilot = 1,

    /// <summary>A primary model answers and a second, independent model reviews the divergences after the control
    /// measurement. The two may come from different vendors.</summary>
    CopilotWithReviewer = 2
}

/// <summary>Which of the two seats a provider occupies (T27). The seats are configured independently, so the reviewer may
/// use another provider and another model than the primary.</summary>
public enum CopilotRole
{
    /// <summary>The model that reads the deterministic context and states the first opinion.</summary>
    Primary = 0,

    /// <summary>The second model, which reviews the primary opinion's divergences. Never configured in
    /// <see cref="CopilotMode.Copilot"/>.</summary>
    Reviewer = 1
}

/// <summary>What a reviewer concluded about a primary opinion (T27).</summary>
public enum CopilotReviewVerdict
{
    /// <summary>The reviewer accepts the opinion as it stands.</summary>
    Agrees = 0,

    /// <summary>The reviewer points at one or more divergences it can name by evidence id.</summary>
    Disagrees = 1,

    /// <summary>The reviewer could not decide from the evidence at hand.</summary>
    Inconclusive = 2
}

/// <summary>The text a screen shows for the copilot's own vocabulary (T27), in Brazilian Portuguese.</summary>
public static class CopilotLabels
{
    /// <summary>The mode as the user reads it.</summary>
    public static string Mode(CopilotMode mode) => mode switch
    {
        CopilotMode.Offline => "desligado (só o motor determinístico)",
        CopilotMode.Copilot => "copiloto com um modelo",
        CopilotMode.CopilotWithReviewer => "copiloto com revisor",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Modo de copiloto desconhecido.")
    };

    /// <summary>The role as the user reads it.</summary>
    public static string Role(CopilotRole role) => role switch
    {
        CopilotRole.Primary => "principal",
        CopilotRole.Reviewer => "revisor",
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Papel de copiloto desconhecido.")
    };

    /// <summary>The review verdict as the user reads it.</summary>
    public static string Verdict(CopilotReviewVerdict verdict) => verdict switch
    {
        CopilotReviewVerdict.Agrees => "concorda",
        CopilotReviewVerdict.Disagrees => "aponta divergências",
        CopilotReviewVerdict.Inconclusive => "inconclusivo",
        _ => throw new ArgumentOutOfRangeException(nameof(verdict), verdict, "Parecer de revisão desconhecido.")
    };
}
