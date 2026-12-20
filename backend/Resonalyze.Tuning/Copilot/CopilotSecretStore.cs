using System.Diagnostics;
using System.Text;

namespace Resonalyze.Tuning.Copilot;

/// <summary>
/// The operating system's secret store (T27): where a provider's API key lives. The abstraction exists so no credential
/// ever reaches the project file, a log or a DTO — the engine only ever asks whether a credential exists, and hands the
/// value to a provider at call time. An implementation for the macOS Keychain and an in-memory one for tests are provided;
/// neither ever writes a secret to a file this project controls.
/// </summary>
public interface ICopilotSecretStore
{
    /// <summary>
    /// Stores <paramref name="secret"/> for the seat of <paramref name="providerId"/>. An empty secret removes the stored
    /// one. Returns false when the store refused; the reason is in Portuguese in <paramref name="error"/>.
    /// </summary>
    /// <param name="providerId">The provider the credential belongs to.</param>
    /// <param name="secret">The credential; empty removes it.</param>
    /// <param name="error">The reason a refusal, in Portuguese; null on success.</param>
    bool TryStore(string providerId, string? secret, out string? error);

    /// <summary>
    /// Reads the credential of <paramref name="providerId"/>. Null when none is stored or the store refused; the caller
    /// passes it to a provider and never stores it.
    /// </summary>
    /// <param name="providerId">The provider the credential belongs to.</param>
    string? Read(string providerId);

    /// <summary>True when a credential exists for <paramref name="providerId"/>; never reads it into the caller.</summary>
    /// <param name="providerId">The provider the credential belongs to.</param>
    bool HasCredential(string providerId);

    /// <summary>Removes the credential of <paramref name="providerId"/>; true when none remains.</summary>
    /// <param name="providerId">The provider the credential belongs to.</param>
    bool Remove(string providerId);
}

/// <summary>
/// An in-memory secret store (T27): for tests and for a session that must not touch the user's keychain. It holds the
/// credential in this process only, never on disk, and is the fallback when the platform's store is unavailable.
/// </summary>
public sealed class InMemoryCopilotSecretStore : ICopilotSecretStore
{
    private readonly Dictionary<string, string> secrets = new(StringComparer.OrdinalIgnoreCase);
    private readonly object gate = new();

    /// <inheritdoc />
    public bool TryStore(string providerId, string? secret, out string? error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        error = null;
        lock (gate)
        {
            if (string.IsNullOrEmpty(secret))
            {
                secrets.Remove(providerId);
            }
            else
            {
                secrets[providerId] = secret;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public string? Read(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        lock (gate)
        {
            return secrets.TryGetValue(providerId, out string? secret) ? secret : null;
        }
    }

    /// <inheritdoc />
    public bool HasCredential(string providerId) => Read(providerId) is not null;

    /// <inheritdoc />
    public bool Remove(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        lock (gate)
        {
            return secrets.Remove(providerId);
        }
    }
}

/// <summary>
/// The macOS Keychain secret store (T27), through the <c>security</c> command line tool. The credential is written to the
/// login keychain under this app's service name and the provider id as the account, and read back only when a provider is
/// called. No secret is written to a file, to a log or to a DTO: the tool's output is read from its standard output and
/// discarded once the value is returned.
/// </summary>
/// <remarks>
/// The store is used only on macOS. Elsewhere it reports itself unavailable and the caller falls back to
/// <see cref="InMemoryCopilotSecretStore"/>, which is honest about a session that will not survive a restart rather than
/// writing a secret in the clear.
/// </remarks>
public sealed class KeychainCopilotSecretStore : ICopilotSecretStore
{
    /// <summary>The keychain service name every credential of this app is stored under.</summary>
    public const string ServiceName = "com.sonalyze.smarttune.copilot";

    private readonly string securityPath;

    /// <summary>A store over the platform's <c>security</c> tool.</summary>
    /// <param name="securityPath">The tool's path; <c>/usr/bin/security</c> when null.</param>
    public KeychainCopilotSecretStore(string? securityPath = null) =>
        this.securityPath = securityPath ?? "/usr/bin/security";

    /// <summary>True when this platform has a Keychain this store can use.</summary>
    public static bool IsSupported => OperatingSystem.IsMacOS() && File.Exists("/usr/bin/security");

    /// <summary>
    /// The single line the store sends to <c>security -i</c> to add (or replace) the credential of
    /// <paramref name="providerId"/>: the secret travels as UTF-8 hexadecimal in <c>-X</c>, so it never enters
    /// <c>argv</c>, never depends on a terminal prompt and is immune to spaces, quotes and line breaks.
    /// </summary>
    /// <param name="providerId">The provider the credential belongs to; refused when it could break the command line.</param>
    /// <param name="secret">The credential.</param>
    /// <exception cref="ArgumentException">The provider id is empty or carries whitespace, a quote or a control
    /// character, or the secret is empty.</exception>
    public static string BuildInteractiveAddCommand(string providerId, string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrEmpty(secret);
        if (!IsSafeProviderId(providerId))
        {
            throw new ArgumentException(
                "O identificador do provedor não pode conter espaços, aspas ou caracteres de controle.",
                nameof(providerId));
        }

        string hex = Convert.ToHexString(Encoding.UTF8.GetBytes(secret));
        return $"add-generic-password -U -s {ServiceName} -a {providerId} -X {hex}\n";
    }

    /// <summary>
    /// True when <paramref name="providerId"/> can be written into a <c>security -i</c> command without changing what the
    /// command means: no whitespace, no quote of either kind and no control character.
    /// </summary>
    /// <param name="providerId">The provider id.</param>
    public static bool IsSafeProviderId(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return false;
        }

        foreach (char character in providerId)
        {
            if (char.IsWhiteSpace(character) || char.IsControl(character) ||
                character is '"' or '\'' or '\\')
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public bool TryStore(string providerId, string? secret, out string? error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        error = null;
        if (string.IsNullOrEmpty(secret))
        {
            Remove(providerId);
            return true;
        }

        if (!IsSafeProviderId(providerId))
        {
            error = "O identificador do provedor não pode conter espaços, aspas ou caracteres de controle.";
            return false;
        }

        if (!IsAvailable)
        {
            error = "O cofre do sistema não está disponível nesta plataforma.";
            return false;
        }

        // The command goes through `security -i`, which reads its commands from stdin. Passing the secret with -w as the
        // last flag would make the tool prompt on /dev/tty and ignore a redirected stdin; -X takes the secret as UTF-8
        // hexadecimal, so it never appears in argv (and therefore never in `ps`) and needs no quoting.
        ProcessResult result = Run(new[] { "-i" }, standardInput: BuildInteractiveAddCommand(providerId, secret));
        if (result.ExitCode == 0)
        {
            return true;
        }

        error = result.StandardErrorText.Trim().Length > 0
            ? $"O cofre do sistema recusou a gravação da credencial: {result.StandardErrorText.Trim()}"
            : "O cofre do sistema recusou a gravação da credencial.";
        return false;
    }

    /// <inheritdoc />
    public string? Read(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        if (!IsAvailable || !IsSafeProviderId(providerId))
        {
            return null;
        }

        ProcessResult result = Run(
            new[] { "find-generic-password", "-s", ServiceName, "-a", providerId, "-w" }, standardInput: null);
        return result.ExitCode == 0 ? result.StandardOutput.TrimEnd('\n', '\r') : null;
    }

    /// <inheritdoc />
    public bool HasCredential(string providerId) => Read(providerId) is { Length: > 0 };

    /// <inheritdoc />
    public bool Remove(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        if (!IsAvailable || !IsSafeProviderId(providerId))
        {
            return true;
        }

        Run(new[] { "delete-generic-password", "-s", ServiceName, "-a", providerId }, standardInput: null);
        return Read(providerId) is null;
    }

    // The configured tool must exist, which is what lets a test stand a script in for it. The public IsSupported stays the
    // platform question the store selection asks.
    private bool IsAvailable => File.Exists(securityPath);

    private ProcessResult Run(IReadOnlyList<string> arguments, string? standardInput)
    {
        var start = new ProcessStartInfo(securityPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = standardInput is not null,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)
            ?? throw new InvalidOperationException("Não foi possível iniciar o cofre do sistema.");

        // Both pipes are drained concurrently with the write and the wait: a tool that fills one buffer while the parent
        // waits on the other would otherwise deadlock. The write is small enough for the pipe buffer, so it goes first.
        Task<string> standardError = process.StandardError.ReadToEndAsync();
        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
        if (standardInput is not null)
        {
            process.StandardInput.Write(standardInput);
            process.StandardInput.Close();
        }

        process.WaitForExit();
        return new ProcessResult(
            process.ExitCode,
            standardOutput.GetAwaiter().GetResult(),
            standardError.GetAwaiter().GetResult());
    }

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardErrorText);
}

/// <summary>
/// The secret store the app uses (T27): the macOS Keychain when the platform has one, the in-memory store otherwise. The
/// choice is made once, so a caller never has to branch on the platform, and no path ever writes a secret to a file.
/// </summary>
public static class CopilotSecretStores
{
    /// <summary>The platform's store: the Keychain on macOS, an in-memory store elsewhere.</summary>
    public static ICopilotSecretStore ForThisPlatform() =>
        KeychainCopilotSecretStore.IsSupported
            ? new KeychainCopilotSecretStore()
            : new InMemoryCopilotSecretStore();

    /// <summary>
    /// Stores <paramref name="secret"/> scoped to <paramref name="providerId"/> and the normalized origin of
    /// <paramref name="endpoint"/>, so a credential can never be forwarded to a different host, scheme or port.
    /// </summary>
    public static bool TryStoreForSeat(
        ICopilotSecretStore store,
        string providerId,
        string? endpoint,
        string? secret,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(store);
        string? scopeKey = CopilotEndpointPolicy.CredentialScopeKey(providerId, endpoint);
        if (scopeKey is null)
        {
            error = "Não é possível vincular credencial a um provedor desligado ou a um endereço inválido.";
            return false;
        }

        return store.TryStore(scopeKey, secret, out error);
    }

    /// <summary>
    /// Reads the credential bound to <paramref name="providerId"/> and the normalized origin of
    /// <paramref name="endpoint"/>. Legacy provider-only credentials are read only when the seat targets the
    /// provider's canonical default origin (or a non-HTTP custom provider with no endpoint), never for a different origin.
    /// </summary>
    public static string? ReadForSeat(ICopilotSecretStore store, string providerId, string? endpoint)
    {
        ArgumentNullException.ThrowIfNull(store);
        string normalizedProvider = CopilotProviders.NormalizeId(providerId);
        if (normalizedProvider.Length == 0 || CopilotProviders.IsOffline(normalizedProvider))
        {
            return null;
        }

        string? effective = CopilotEndpointPolicy.ResolveEffectiveEndpoint(normalizedProvider, endpoint);
        if (effective is null)
        {
            return store.Read(normalizedProvider);
        }

        if (!CopilotEndpointPolicy.TryNormalizeEndpoint(effective, out Uri? uri, out _) || uri is null)
        {
            return null;
        }

        string? scopeKey = CopilotEndpointPolicy.CredentialScopeKey(normalizedProvider, effective);
        if (scopeKey is not null)
        {
            string? scoped = store.Read(scopeKey);
            if (!string.IsNullOrEmpty(scoped))
            {
                return scoped;
            }
        }

        // Legacy compatibility: allow a provider-only key ONLY for the canonical default origin (never cross-origin).
        if (CopilotEndpointPolicy.IsCanonicalDefaultOrigin(normalizedProvider, uri))
        {
            return store.Read(normalizedProvider);
        }

        return null;
    }

    /// <summary>True when a valid origin-bound credential exists for the seat.</summary>
    public static bool HasCredentialForSeat(ICopilotSecretStore store, string providerId, string? endpoint) =>
        ReadForSeat(store, providerId, endpoint) is { Length: > 0 };
}
