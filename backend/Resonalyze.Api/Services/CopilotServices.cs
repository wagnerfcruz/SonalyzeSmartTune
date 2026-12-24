using System.Collections.Concurrent;
using Resonalyze.Tuning.Copilot;

namespace Resonalyze.Api.Services;

/// <summary>
/// The providers the copilot may call (T27), resolved by id. The offline engine is always present; an HTTP adapter is
/// registered once and shared, since it holds only a <see cref="HttpClient"/>. An id nobody registered is NOT resolved: a
/// typo in a seat's provider must fail loudly instead of quietly reaching the offline engine, which would make a seat that
/// calls no model look configured and working.
/// </summary>
public interface ICopilotProviderRegistry
{
    /// <summary>
    /// The provider of <paramref name="providerId"/>; false when no provider is registered under that id.
    /// </summary>
    /// <param name="providerId">The provider id.</param>
    /// <param name="provider">The provider, when one was registered.</param>
    bool TryResolve(string? providerId, out ICopilotProvider? provider);
}

/// <summary>The default registry (T27): the offline engine and the generic HTTP adapter.</summary>
public sealed class CopilotProviderRegistry : ICopilotProviderRegistry
{
    private readonly Dictionary<string, ICopilotProvider> providers;

    /// <summary>A registry over <paramref name="http"/>; a fresh client when null.</summary>
    /// <param name="http">The HTTP client the generic adapter uses.</param>
    public CopilotProviderRegistry(HttpClient? http = null)
    {
        var offline = new OfflineCopilotProvider();
        HttpClient client = http ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            // A reasoning model over a full session context can take minutes.
            Timeout = TimeSpan.FromMinutes(3)
        };
        var httpProvider = new HttpCopilotProvider(client);
        providers = new Dictionary<string, ICopilotProvider>(StringComparer.OrdinalIgnoreCase)
        {
            [CopilotProviders.OfflineId] = offline,
            [CopilotProviders.OpenAiCompatibleId] = httpProvider
        };
        Offline = offline;
    }

    /// <summary>The registry the API uses.</summary>
    public static CopilotProviderRegistry Default { get; } = new();

    /// <summary>The offline engine.</summary>
    public ICopilotProvider Offline { get; }

    /// <inheritdoc />
    public bool TryResolve(string? providerId, out ICopilotProvider? provider)
    {
        if (providerId is not null && providers.TryGetValue(providerId, out ICopilotProvider? resolved))
        {
            provider = resolved;
            return true;
        }

        provider = null;
        return false;
    }
}

/// <summary>
/// The retained cases of the mode comparison (T27), held in memory for the open session. A retained case is a session
/// somebody replayed in one mode and recorded the outcome of; the registry only stores them and hands the aggregate to the
/// comparison builder, so the route and the CLI read the same numbers.
/// </summary>
public sealed class CopilotComparisonRegistry
{
    private readonly List<CopilotComparisonCase> cases = new();
    private readonly object gate = new();

    /// <summary>Records one case; a case of the same id and mode replaces the earlier one, so a rerun is not double-counted.
    /// </summary>
    /// <param name="item">The case.</param>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
    public void Add(CopilotComparisonCase item)
    {
        ArgumentNullException.ThrowIfNull(item);
        lock (gate)
        {
            cases.RemoveAll(existing =>
                string.Equals(existing.CaseId, item.CaseId, StringComparison.Ordinal) && existing.Mode == item.Mode);
            cases.Add(item);
        }
    }

    /// <summary>The cases recorded, in the order they were added.</summary>
    public IReadOnlyList<CopilotComparisonCase> Cases()
    {
        lock (gate)
        {
            return Array.AsReadOnly(cases.ToArray());
        }
    }

    /// <summary>The comparison of every recorded case.</summary>
    public CopilotComparison Comparison() => CopilotComparisonBuilder.Build(Cases());

    /// <summary>Forgets every case, for a session that starts over.</summary>
    public void Clear()
    {
        lock (gate)
        {
            cases.Clear();
        }
    }
}
