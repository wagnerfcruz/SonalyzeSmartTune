using System.Globalization;

namespace Resonalyze.Tuning.Import.Rew;

/// <summary>Where the REW's local API is listening.</summary>
/// <remarks>
/// The REW serves its API on the loopback interface only, at port 4735 unless started with <c>-port</c>. The host is
/// therefore fixed by the REW itself; only the port is the user's to choose, which is what
/// <see cref="RewApiOptions"/> carries.
/// </remarks>
/// <param name="Host">The host the REW's API binds to; <c>127.0.0.1</c> unless the user started it elsewhere.</param>
/// <param name="Port">The port the REW's API binds to; 4735 is the REW's default.</param>
public sealed record RewApiEndpoint(string Host, int Port)
{
    /// <summary>The REW's own default: its API on the loopback interface, port 4735.</summary>
    public static RewApiEndpoint Default { get; } = new("127.0.0.1", DefaultPort);

    /// <summary>The port the REW uses when it is started without <c>-port</c>.</summary>
    public const int DefaultPort = 4735;

    /// <summary>The base address of the API, without a trailing slash, e.g. <c>http://127.0.0.1:4735</c>.</summary>
    public string BaseAddress =>
        string.Create(CultureInfo.InvariantCulture, $"http://{Host}:{Port}");

    /// <summary>
    /// The endpoint the given settings name: the host and port when they are usable, and the REW's defaults otherwise. A
    /// port outside 1..65535 is not a port the REW can be listening on, so it falls back to the default rather than
    /// building an address no socket accepts.
    /// </summary>
    public static RewApiEndpoint From(string? host, int? port)
    {
        string resolvedHost = string.IsNullOrWhiteSpace(host) ? Default.Host : host.Trim();
        int resolvedPort = port is > 0 and <= 65535 ? port.Value : DefaultPort;
        return new RewApiEndpoint(resolvedHost, resolvedPort);
    }
}

/// <summary>How the bridge talks to the REW, and how long it is willing to wait.</summary>
/// <param name="Endpoint">Where the REW's API is listening.</param>
/// <param name="ConnectTimeout">How long a connection may take before the REW counts as closed.</param>
/// <param name="RequestTimeout">How long one request may take; an impulse response of a few hundred thousand samples is a
/// large body, so this is generous, but never unbounded.</param>
public sealed record RewApiOptions(
    RewApiEndpoint? Endpoint = null,
    TimeSpan? ConnectTimeout = null,
    TimeSpan? RequestTimeout = null)
{
    /// <summary>The endpoint, defaulting to the REW's own.</summary>
    public RewApiEndpoint ResolvedEndpoint => Endpoint ?? RewApiEndpoint.Default;

    /// <summary>The connect timeout, defaulting to two seconds: a closed REW refuses at once, a hung one should not stall
    /// the wizard.</summary>
    public TimeSpan ResolvedConnectTimeout => ConnectTimeout ?? TimeSpan.FromSeconds(2);

    /// <summary>The request timeout, defaulting to thirty seconds.</summary>
    public TimeSpan ResolvedRequestTimeout => RequestTimeout ?? TimeSpan.FromSeconds(30);

    /// <summary>The REW's default settings.</summary>
    public static RewApiOptions Default { get; } = new();
}
