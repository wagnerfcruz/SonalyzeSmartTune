namespace Resonalyze.Tuning.Copilot;

/// <summary>
/// One seat of the copilot as the project stores it (T27): which provider and which model answer in that role. The seat
/// carries NO credential — only the provider id, the model id and, when the provider needs one, the endpoint — so a project
/// file never holds a secret and a saved project can be shared.
/// </summary>
/// <param name="Role">The seat.</param>
/// <param name="ProviderId">The provider's id, e.g. <c>offline</c> or <c>openai-compatible</c>.</param>
/// <param name="Model">The model id as the provider names it.</param>
/// <param name="Endpoint">The base URL of an HTTP provider; null for the offline provider or when the adapter's default
/// applies.</param>
public sealed record CopilotSeat(
    CopilotRole Role,
    string ProviderId,
    string Model,
    string? Endpoint = null)
{
    /// <summary>A seat configured for the offline engine: no provider is called.</summary>
    public static CopilotSeat Offline(CopilotRole role) => new(role, CopilotProviders.OfflineId, CopilotProviders.OfflineModel);
}

/// <summary>
/// The copilot's non-sensitive configuration (T27), as the project file stores it: the mode and the seat of each role. It
/// never holds a credential; whether a credential exists is asked of the secret store, which answers only with a flag.
/// </summary>
/// <param name="Mode">How the copilot takes part.</param>
/// <param name="Primary">The primary seat; the offline seat when the copilot is off.</param>
/// <param name="Reviewer">The reviewer seat; null in <see cref="CopilotMode.Offline"/> and
/// <see cref="CopilotMode.Copilot"/>.</param>
public sealed record CopilotConfiguration(
    CopilotMode Mode,
    CopilotSeat Primary,
    CopilotSeat? Reviewer = null)
{
    /// <summary>The copilot off, with both seats on the offline engine.</summary>
    public static CopilotConfiguration Off { get; } = new(CopilotMode.Offline, CopilotSeat.Offline(CopilotRole.Primary));

    /// <summary>The seat of <paramref name="role"/>; null when the mode does not use it.</summary>
    public CopilotSeat? SeatOf(CopilotRole role) => role switch
    {
        CopilotRole.Primary => Primary,
        CopilotRole.Reviewer => Reviewer,
        _ => null
    };

    /// <summary>True when the mode calls at least one model.</summary>
    public bool UsesProvider => Mode != CopilotMode.Offline;

    /// <summary>True when the mode calls the reviewer after the control measurement.</summary>
    public bool UsesReviewer => Mode == CopilotMode.CopilotWithReviewer;

    /// <summary>
    /// The first problem of the configuration, in Portuguese and without a final period; null when it holds together. The
    /// reviewer is required exactly in <see cref="CopilotMode.CopilotWithReviewer"/> and refused otherwise, and every seat
    /// of a mode that calls a model must name a provider and a model.
    /// </summary>
    public string? FindProblem()
    {
        if (!Enum.IsDefined(Mode))
        {
            return "o modo do copiloto não é válido";
        }

        if (Primary is null)
        {
            return "falta o assento principal do copiloto";
        }

        if (Primary.Role != CopilotRole.Primary)
        {
            return "o assento principal precisa ter o papel Primary";
        }

        string? primary = FindSeatProblem(Primary, "primary");
        if (primary is not null)
        {
            return primary;
        }

        if (Reviewer is not null)
        {
            if (Reviewer.Role != CopilotRole.Reviewer)
            {
                return "o assento revisor precisa ter o papel Reviewer";
            }

            string? reviewer = FindSeatProblem(Reviewer, "reviewer");
            if (reviewer is not null)
            {
                return reviewer;
            }
        }

        if (Mode == CopilotMode.CopilotWithReviewer && Reviewer is null)
        {
            return "o modo com revisor exige o assento revisor";
        }

        if (Mode != CopilotMode.CopilotWithReviewer && Reviewer is not null)
        {
            return "o assento revisor só existe no modo com revisor";
        }

        // A mode that calls a model must name a provider that answers one: the offline engine in a seat would describe a
        // copilot that is configured and switched off at once, and the test route would report it ready.
        if (Mode != CopilotMode.Offline && CopilotProviders.IsOffline(Primary.ProviderId))
        {
            return "o modo do copiloto exige um provedor que não seja o desligado no assento principal";
        }

        if (Mode == CopilotMode.CopilotWithReviewer && Reviewer is not null &&
            CopilotProviders.IsOffline(Reviewer.ProviderId))
        {
            return "o modo com revisor exige um provedor que não seja o desligado no assento revisor";
        }

        // A second opinion from the same model is not a review: the two seats must differ in provider or in model, and the
        // roadmap allows even different vendors.
        if (Mode == CopilotMode.CopilotWithReviewer && Reviewer is not null &&
            string.Equals(Primary.ProviderId, Reviewer.ProviderId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(Primary.Model, Reviewer.Model, StringComparison.OrdinalIgnoreCase))
        {
            return "o revisor precisa usar um provedor ou modelo diferente do principal";
        }

        return null;
    }

    private static string? FindSeatProblem(CopilotSeat seat, string path)
    {
        if (string.IsNullOrWhiteSpace(seat.ProviderId))
        {
            return $"falta o valor de {path}.providerId";
        }

        if (string.IsNullOrWhiteSpace(seat.Model))
        {
            return $"falta o valor de {path}.model";
        }

        if (!Enum.IsDefined(seat.Role))
        {
            return $"o valor de {path}.role não é válido";
        }

        if (seat.Endpoint is { Length: > 0 } endpoint && !Uri.TryCreate(endpoint, UriKind.Absolute, out _))
        {
            return $"o valor de {path}.endpoint precisa ser um endereço absoluto";
        }

        return null;
    }
}

/// <summary>The provider ids this app knows by name (T27).</summary>
public static class CopilotProviders
{
    /// <summary>The deterministic engine, which needs no network and no credential.</summary>
    public const string OfflineId = "offline";

    /// <summary>The offline provider's only model: the engine itself.</summary>
    public const string OfflineModel = "deterministic-engine";

    /// <summary>An OpenAI-compatible chat endpoint, configured by URL and model.</summary>
    public const string OpenAiCompatibleId = "openai-compatible";

    /// <summary>True when <paramref name="providerId"/> is the offline engine.</summary>
    public static bool IsOffline(string? providerId) =>
        string.Equals(providerId, OfflineId, StringComparison.OrdinalIgnoreCase);
}
