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
            CopilotProviders.SameIdentity(Primary.ProviderId, Reviewer.ProviderId) &&
            CopilotProviders.SameIdentity(Primary.Model, Reviewer.Model))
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

        if (seat.Endpoint is { Length: > 0 } endpoint &&
            !CopilotEndpointPolicy.TryNormalizeEndpoint(endpoint, out _, out string? endpointProblem))
        {
            return $"{path}.endpoint: {endpointProblem}";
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

    /// <summary>Normalizes a provider or model identifier by trimming surrounding whitespace.</summary>
    public static string NormalizeId(string? value) => value?.Trim() ?? string.Empty;

    /// <summary>Culture-invariant ordinal comparison of trimmed provider or model identifiers.</summary>
    public static bool SameIdentity(string? left, string? right) =>
        string.Equals(NormalizeId(left), NormalizeId(right), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="providerId"/> is the offline engine.</summary>
    public static bool IsOffline(string? providerId) =>
        SameIdentity(providerId, OfflineId);
}

/// <summary>
/// Endpoint and origin security policy for copilot providers (T27): rejects embedded credentials in URLs (userinfo or
/// sensitive query/fragment parameters), requires HTTPS for remote endpoints (allowing HTTP only on loopback), and
/// derives canonical <c>provider@scheme://host:port</c> credential scope keys.
/// </summary>
public static class CopilotEndpointPolicy
{
    /// <summary>Canonical default endpoint of the <c>openai-compatible</c> provider.</summary>
    public const string DefaultOpenAiEndpoint = "https://api.openai.com/v1/chat/completions";

    private static readonly string CanonicalDefaultOpenAiOrigin = NormalizedOrigin(new Uri(DefaultOpenAiEndpoint));

    private static readonly HashSet<string> SensitiveQueryKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "api_key", "apikey", "api-key", "x-api-key",
        "key", "token", "access_token", "access-token", "id_token", "refresh_token",
        "auth", "authorization", "bearer",
        "secret", "client_secret", "client-secret",
        "password", "passwd", "pwd", "pass",
        "credential", "credentials", "sig", "signature"
    };

    /// <summary>Resolves the effective endpoint for <paramref name="providerId"/>, applying the canonical default when omitted.</summary>
    public static string? ResolveEffectiveEndpoint(string? providerId, string? endpoint)
    {
        if (CopilotProviders.IsOffline(providerId))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(endpoint))
        {
            return endpoint.Trim();
        }

        return CopilotProviders.SameIdentity(providerId, CopilotProviders.OpenAiCompatibleId)
            ? DefaultOpenAiEndpoint
            : null;
    }

    /// <summary>
    /// Validates and normalizes <paramref name="endpoint"/>. Error messages never echo the raw URL, userinfo, query or secret.
    /// </summary>
    public static bool TryNormalizeEndpoint(string? endpoint, out Uri? uri, out string? error)
    {
        uri = null;
        error = null;
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            error = "o endereço do provedor precisa ser informado";
            return false;
        }

        string trimmed = endpoint.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? parsed) || parsed is null)
        {
            error = "o endereço do provedor precisa ser uma URL absoluta válida";
            return false;
        }

        bool isHttp = string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        bool isHttps = string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        if (!isHttp && !isHttps)
        {
            error = "o endereço do provedor precisa usar o esquema HTTPS (ou HTTP apenas em loopback local)";
            return false;
        }

        if (string.IsNullOrWhiteSpace(parsed.Host))
        {
            error = "o endereço do provedor precisa informar um host válido";
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            error = "o endereço do provedor não pode conter credenciais na URL (userinfo); guarde a chave exclusivamente no cofre do sistema";
            return false;
        }

        if (HasSensitiveQueryOrFragment(parsed.Query) || HasSensitiveQueryOrFragment(parsed.Fragment))
        {
            error = "o endereço do provedor não pode conter credenciais ou tokens na URL; guarde a chave exclusivamente no cofre do sistema";
            return false;
        }

        if (isHttp && !IsLoopbackHost(parsed))
        {
            error = "provedores remotos exigem HTTPS; HTTP simples é permitido apenas em endereços locais (loopback)";
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>True when <paramref name="uri"/> targets the local loopback interface only.</summary>
    public static bool IsLoopbackHost(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        string host = uri.Host;
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string unbracketed = host.Trim('[', ']');
        return System.Net.IPAddress.TryParse(unbracketed, out System.Net.IPAddress? ip) &&
               System.Net.IPAddress.IsLoopback(ip);
    }

    /// <summary>Canonical normalized origin <c>scheme://host:port</c> (culture-invariant).</summary>
    public static string NormalizedOrigin(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{uri.Scheme.ToLowerInvariant()}://{uri.IdnHost.ToLowerInvariant()}:{uri.Port}");
    }

    /// <summary>
    /// Builds the origin-bound credential scope key <c>provider@scheme://host:port</c>, or null when an explicit endpoint is invalid.
    /// </summary>
    public static string? CredentialScopeKey(string providerId, string? endpoint)
    {
        string normalizedProvider = CopilotProviders.NormalizeId(providerId).ToLowerInvariant();
        if (normalizedProvider.Length == 0 || CopilotProviders.IsOffline(normalizedProvider))
        {
            return null;
        }

        string? effective = ResolveEffectiveEndpoint(normalizedProvider, endpoint);
        if (effective is null)
        {
            return normalizedProvider;
        }

        if (!TryNormalizeEndpoint(effective, out Uri? uri, out _) || uri is null)
        {
            return null;
        }

        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{normalizedProvider}@{NormalizedOrigin(uri)}");
    }

    /// <summary>True when <paramref name="uri"/> is the canonical default origin for <paramref name="providerId"/>.</summary>
    public static bool IsCanonicalDefaultOrigin(string providerId, Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return CopilotProviders.SameIdentity(providerId, CopilotProviders.OpenAiCompatibleId) &&
               string.Equals(NormalizedOrigin(uri), CanonicalDefaultOpenAiOrigin, StringComparison.Ordinal);
    }

    private static bool HasSensitiveQueryOrFragment(string? part)
    {
        if (string.IsNullOrEmpty(part))
        {
            return false;
        }

        ReadOnlySpan<char> trimmed = part.AsSpan().TrimStart("?#".AsSpan());
        if (trimmed.IsEmpty)
        {
            return false;
        }

        string[] pairs = trimmed.ToString().Split('&', StringSplitOptions.RemoveEmptyEntries);
        foreach (string pair in pairs)
        {
            int eq = pair.IndexOf('=');
            string rawKey = eq >= 0 ? pair[..eq] : pair;
            string rawValue = eq >= 0 ? pair[(eq + 1)..] : string.Empty;
            string key = DecodeComponent(rawKey).Trim();
            string value = DecodeComponent(rawValue).Trim();

            if (SensitiveQueryKeys.Contains(key))
            {
                return true;
            }

            if (value.StartsWith("sk-", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string DecodeComponent(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value.Replace('+', ' '));
        }
        catch (UriFormatException)
        {
            return value;
        }
    }
}
