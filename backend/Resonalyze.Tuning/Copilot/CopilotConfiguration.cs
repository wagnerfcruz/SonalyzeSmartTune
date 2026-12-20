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
/// Endpoint and origin security policy for copilot providers (T27): applies a positive URL policy that rejects userinfo,
/// any query or fragment, unauthorized path segments/characters, and non-loopback HTTP; derives canonical
/// <c>provider@scheme://host:port</c> credential scope keys and deterministic non-sensitive configuration identity.
/// </summary>
public static class CopilotEndpointPolicy
{
    /// <summary>Canonical default endpoint of the <c>openai-compatible</c> provider.</summary>
    public const string DefaultOpenAiEndpoint = "https://api.openai.com/v1/chat/completions";

    private static readonly string CanonicalDefaultOpenAiOrigin = NormalizedOrigin(new Uri(DefaultOpenAiEndpoint));

    private static readonly HashSet<string> DisallowedPathSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "api_key", "apikey", "api-key", "x-api-key",
        "token", "access_token", "access-token", "id_token", "refresh_token",
        "auth", "authorization", "bearer",
        "secret", "client_secret", "client-secret",
        "password", "passwd", "pwd", "pass",
        "credential", "credentials"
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
    /// Validates and normalizes <paramref name="endpoint"/> under a positive policy. Error messages never echo the raw URL,
    /// userinfo, query, fragment, path or secret.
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

        if (!string.IsNullOrEmpty(parsed.Query) || !string.IsNullOrEmpty(parsed.Fragment))
        {
            error = "O endereço do provedor não pode conter parâmetros de consulta ou fragmentos. Guarde credenciais exclusivamente no cofre.";
            return false;
        }

        if (HasDisallowedPath(parsed))
        {
            error = "o endereço do provedor contém um caminho não autorizado ou possível credencial embutida; guarde a chave exclusivamente no cofre do sistema";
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

    /// <summary>Canonical normalized endpoint path without trailing slash (or <c>/</c> for root).</summary>
    public static string NormalizedPath(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        string path = uri.AbsolutePath.TrimEnd('/');
        return path.Length == 0 ? "/" : path;
    }

    /// <summary>
    /// Appends the deterministic non-sensitive identity of <paramref name="configuration"/> (mode, seats, normalized
    /// provider/model, and normalized effective origin and path) to <paramref name="text"/>. Never includes credentials.
    /// </summary>
    public static void AppendConfigurationIdentity(System.Text.StringBuilder text, CopilotConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(configuration);

        AppendField(text, "copilotMode", configuration.Mode.ToString());
        AppendSeatIdentity(text, "copilotPrimary", configuration.Primary);
        if (configuration.Reviewer is { } reviewer)
        {
            AppendSeatIdentity(text, "copilotReviewer", reviewer);
        }
        else
        {
            AppendField(text, "copilotReviewer", null);
        }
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

    private static void AppendSeatIdentity(System.Text.StringBuilder text, string prefix, CopilotSeat? seat)
    {
        if (seat is null)
        {
            AppendField(text, prefix, null);
            return;
        }

        string normalizedProvider = CopilotProviders.NormalizeId(seat.ProviderId).ToLowerInvariant();
        string normalizedModel = CopilotProviders.NormalizeId(seat.Model).ToLowerInvariant();
        string? effective = ResolveEffectiveEndpoint(normalizedProvider, seat.Endpoint);
        string? origin = null;
        string? path = null;
        if (effective is not null && TryNormalizeEndpoint(effective, out Uri? uri, out _) && uri is not null)
        {
            origin = NormalizedOrigin(uri);
            path = NormalizedPath(uri);
        }

        AppendField(text, $"{prefix}.role", seat.Role.ToString());
        AppendField(text, $"{prefix}.provider", normalizedProvider);
        AppendField(text, $"{prefix}.model", normalizedModel);
        AppendField(text, $"{prefix}.origin", origin);
        AppendField(text, $"{prefix}.path", path);
    }

    private static void AppendField(System.Text.StringBuilder text, string field, string? value)
    {
        text.Append(field).Append('=').Append(value ?? "-").Append('\u001f');
    }

    private static bool HasDisallowedPath(Uri parsed)
    {
        string rawPath = parsed.AbsolutePath;
        if (string.IsNullOrEmpty(rawPath) || rawPath == "/")
        {
            return false;
        }

        string decoded;
        try
        {
            decoded = Uri.UnescapeDataString(rawPath);
        }
        catch (UriFormatException)
        {
            return true;
        }

        // Positive character allowlist for REST API paths: no '=', '@', ':', whitespace or control characters.
        foreach (char c in decoded)
        {
            bool allowed = (c >= 'a' && c <= 'z') ||
                           (c >= 'A' && c <= 'Z') ||
                           (c >= '0' && c <= '9') ||
                           c is '/' or '-' or '_' or '.' or '~';
            if (!allowed)
            {
                return true;
            }
        }

        string[] segments = decoded.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (string segment in segments)
        {
            if (segment is "." or ".." || segment.Contains("..", StringComparison.Ordinal))
            {
                return true;
            }

            if (DisallowedPathSegments.Contains(segment))
            {
                return true;
            }

            if (segment.StartsWith("sk-", StringComparison.OrdinalIgnoreCase) ||
                segment.StartsWith("pk-", StringComparison.OrdinalIgnoreCase) ||
                segment.StartsWith("ghp_", StringComparison.OrdinalIgnoreCase) ||
                segment.StartsWith("xoxb-", StringComparison.OrdinalIgnoreCase) ||
                segment.StartsWith("aiza", StringComparison.OrdinalIgnoreCase) ||
                segment.StartsWith("bearer", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
