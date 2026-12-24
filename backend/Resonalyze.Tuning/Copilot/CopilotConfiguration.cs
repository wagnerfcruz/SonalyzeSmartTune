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

        if (seat.Endpoint is { Length: > 0 } &&
            !CopilotEndpointPolicy.TryResolveEffectiveEndpoint(seat.ProviderId, seat.Endpoint, out _, out string? endpointProblem))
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
/// Endpoint and origin security policy for copilot providers (T27): applies a strict positive route policy over the
/// paths actually supported by the registered HTTP adapter (<c>/v1/chat/completions</c> and <c>/chat/completions</c>),
/// rejects userinfo, queries, fragments, ambiguous path components and non-loopback HTTP, canonicalizes the effective
/// request URI (including stripping a single optional trailing slash so revision identity and HTTP request target always
/// coincide), and derives canonical <c>provider@scheme://host:port</c> credential scope keys.
/// </summary>
public static class CopilotEndpointPolicy
{
    /// <summary>Canonical default endpoint of the <c>openai-compatible</c> provider.</summary>
    public const string DefaultOpenAiEndpoint = "https://api.openai.com/v1/chat/completions";

    private static readonly Uri CanonicalDefaultOpenAiUri = new(DefaultOpenAiEndpoint, UriKind.Absolute);

    private static readonly string CanonicalDefaultOpenAiOrigin = NormalizedOrigin(CanonicalDefaultOpenAiUri);

    /// <summary>
    /// Positive allowlist of canonical REST paths supported by the registered HTTP adapter (<see cref="HttpCopilotProvider"/>).
    /// No arbitrary path prefixes or segments are permitted, preventing embedded credentials or identifiers in URLs.
    /// </summary>
    public static IReadOnlySet<string> AllowedOpenAiCompatiblePaths { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "/v1/chat/completions",
        "/chat/completions",
        "/v1beta/openai/chat/completions" // Gemini's published OpenAI-compatible route.
    };

    /// <summary>
    /// Resolves, validates and canonicalizes the effective HTTP endpoint for <paramref name="providerId"/> and
    /// <paramref name="configuredEndpoint"/>. The returned <paramref name="effectiveUri"/> is canonical (lowercase scheme
    /// and IDN host, default port elided, single optional trailing slash removed) and MUST be used identically for
    /// revision identity, origin checks, credential scoping and outgoing HTTP request targets.
    /// Error messages never echo the raw URL, userinfo, query, fragment, path or secret.
    /// </summary>
    public static bool TryResolveEffectiveEndpoint(
        string? providerId,
        string? configuredEndpoint,
        out Uri? effectiveUri,
        out string? error)
    {
        effectiveUri = null;
        error = null;

        bool hasExplicit = !string.IsNullOrWhiteSpace(configuredEndpoint);
        if (CopilotProviders.IsOffline(providerId))
        {
            if (hasExplicit)
            {
                error = "o provedor desligado não aceita endereço HTTP";
                return false;
            }

            return true;
        }

        if (!hasExplicit)
        {
            if (CopilotProviders.SameIdentity(providerId, CopilotProviders.OpenAiCompatibleId))
            {
                effectiveUri = CanonicalDefaultOpenAiUri;
            }

            return true;
        }

        return TryNormalizeEndpoint(configuredEndpoint, out effectiveUri, out error);
    }

    /// <summary>Resolves the effective endpoint string for <paramref name="providerId"/>, applying the canonical default when omitted.</summary>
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
    /// Validates and canonicalizes <paramref name="endpoint"/> under the strict positive URL and route policy.
    /// Error messages never echo the raw URL, userinfo, query, fragment, path or secret.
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
        if (HasControlWhitespaceOrBackslash(trimmed))
        {
            error = "o endereço do provedor contém caracteres inválidos ou ambíguos";
            return false;
        }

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

        if (string.IsNullOrWhiteSpace(parsed.Host) ||
            parsed.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
        {
            error = "o endereço do provedor precisa informar um host válido";
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo) || trimmed.Contains('@', StringComparison.Ordinal))
        {
            error = "o endereço do provedor não pode conter credenciais na URL (userinfo); guarde a chave exclusivamente no cofre do sistema";
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.Query) ||
            !string.IsNullOrEmpty(parsed.Fragment) ||
            trimmed.Contains('?', StringComparison.Ordinal) ||
            trimmed.Contains('#', StringComparison.Ordinal))
        {
            error = "O endereço do provedor não pode conter parâmetros de consulta ou fragmentos. Guarde credenciais exclusivamente no cofre.";
            return false;
        }

        if (!TryCanonicalizeAuthorizedPath(trimmed, parsed, out string? canonicalPath) || canonicalPath is null)
        {
            error = "o endereço do provedor usa uma rota não suportada pelo adaptador; informe apenas o caminho público suportado sem credenciais na URL";
            return false;
        }

        if (isHttp && !IsLoopbackHost(parsed))
        {
            error = "provedores remotos exigem HTTPS; HTTP simples é permitido apenas em endereços locais (loopback)";
            return false;
        }

        string normalizedScheme = parsed.Scheme.ToLowerInvariant();
        string idnHost = parsed.IdnHost.Trim('[', ']').ToLowerInvariant();
        string formattedHost = parsed.HostNameType == UriHostNameType.IPv6 ? $"[{idnHost}]" : idnHost;
        bool isDefaultPort = (normalizedScheme == Uri.UriSchemeHttps && parsed.Port == 443) ||
                             (normalizedScheme == Uri.UriSchemeHttp && parsed.Port == 80);
        string portSuffix = isDefaultPort
            ? string.Empty
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $":{parsed.Port}");

        uri = new Uri($"{normalizedScheme}://{formattedHost}{portSuffix}{canonicalPath}", UriKind.Absolute);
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
            $"{uri.Scheme.ToLowerInvariant()}://{uri.IdnHost.Trim('[', ']').ToLowerInvariant()}:{uri.Port}");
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
    /// provider/model, and canonical effective origin and path) to <paramref name="text"/>. Never includes credentials.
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

        if (!TryResolveEffectiveEndpoint(normalizedProvider, endpoint, out Uri? uri, out _))
        {
            return null;
        }

        return uri is null ? normalizedProvider : CredentialScopeKey(normalizedProvider, uri);
    }

    /// <summary>Builds the origin-bound credential scope key <c>provider@scheme://host:port</c> for an already-resolved URI.</summary>
    public static string? CredentialScopeKey(string providerId, Uri effectiveUri)
    {
        ArgumentNullException.ThrowIfNull(effectiveUri);
        string normalizedProvider = CopilotProviders.NormalizeId(providerId).ToLowerInvariant();
        if (normalizedProvider.Length == 0 || CopilotProviders.IsOffline(normalizedProvider))
        {
            return null;
        }

        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{normalizedProvider}@{NormalizedOrigin(effectiveUri)}");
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
        string? origin = null;
        string? path = null;
        if (TryResolveEffectiveEndpoint(normalizedProvider, seat.Endpoint, out Uri? effectiveUri, out _) &&
            effectiveUri is not null)
        {
            origin = NormalizedOrigin(effectiveUri);
            path = NormalizedPath(effectiveUri);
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

    private static bool HasControlWhitespaceOrBackslash(string value)
    {
        foreach (char c in value)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c) || c == '\\')
            {
                return true;
            }
        }

        return false;
    }

    // Validates the raw path BEFORE Uri normalization so percent-encoding, dot-segments, duplicate slashes or other
    // ambiguous constructs cannot smuggle unauthorized segments past normalization, then enforces the positive route allowlist.
    private static bool TryCanonicalizeAuthorizedPath(string trimmedUrl, Uri parsed, out string? canonicalPath)
    {
        canonicalPath = null;
        int schemeSeparator = trimmedUrl.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparator < 0)
        {
            return false;
        }

        int pathStart = trimmedUrl.IndexOf('/', schemeSeparator + 3);
        if (pathStart < 0)
        {
            return false;
        }

        string rawPath = trimmedUrl[pathStart..];
        if (rawPath.Length <= 1 ||
            rawPath.Contains('%', StringComparison.Ordinal) ||
            rawPath.Contains("//", StringComparison.Ordinal) ||
            rawPath.Contains("..", StringComparison.Ordinal) ||
            rawPath.Contains("/./", StringComparison.Ordinal) ||
            rawPath.EndsWith("/.", StringComparison.Ordinal))
        {
            return false;
        }

        // Single optional trailing slash is canonicalized away; duplicate trailing slashes were already rejected above.
        string candidate = rawPath.EndsWith('/') ? rawPath[..^1] : rawPath;
        if (!AllowedOpenAiCompatiblePaths.Contains(candidate))
        {
            return false;
        }

        // Confirm Uri's own parsed AbsolutePath agrees identically with the raw canonical path.
        string parsedCanonical = parsed.AbsolutePath.EndsWith('/')
            ? parsed.AbsolutePath[..^1]
            : parsed.AbsolutePath;
        if (!string.Equals(parsedCanonical, candidate, StringComparison.Ordinal))
        {
            return false;
        }

        canonicalPath = candidate;
        return true;
    }
}
