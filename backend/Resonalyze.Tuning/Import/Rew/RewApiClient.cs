using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Resonalyze.Tuning.Import.Rew;

/// <summary>
/// The HTTP conversation with the REW's local API: one place that turns a closed REW, a slow one, an error status or an
/// unreadable body into a <see cref="RewApiFailure"/> instead of an exception escaping into the wizard.
/// </summary>
/// <remarks>
/// The transport is an <see cref="HttpMessageHandler"/> rather than an interface of this project's own, so the tests hand
/// the adapter a stub handler and the production path uses the platform's sockets; nothing here assumes a culture, a
/// machine's number format or a particular REW version.
/// </remarks>
public sealed class RewApiClient : IDisposable
{
    private readonly HttpClient http;
    private readonly bool ownsClient;

    /// <summary>A client over the platform's sockets, with the connect timeout the settings state.</summary>
    public RewApiClient(RewApiOptions? options = null)
        : this(CreateSocketHandler(options), options, ownsHandler: true)
    {
    }

    // A closed REW refuses at once; a hung one must not stall the wizard, which is what the connect timeout is for. The
    // request timeout alone would not do it: a socket that never completes its handshake would hold the call for the whole
    // request budget.
    private static SocketsHttpHandler CreateSocketHandler(RewApiOptions? options) => new()
    {
        ConnectTimeout = (options ?? RewApiOptions.Default).ResolvedConnectTimeout
    };

    /// <summary>A client over <paramref name="handler"/>, which the caller keeps ownership of.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="handler"/> is null.</exception>
    public RewApiClient(HttpMessageHandler handler, RewApiOptions? options = null)
        : this(handler, options, ownsHandler: false)
    {
    }

    private RewApiClient(HttpMessageHandler handler, RewApiOptions? options, bool ownsHandler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        Options = options ?? RewApiOptions.Default;
        http = new HttpClient(handler, disposeHandler: ownsHandler)
        {
            BaseAddress = new Uri(Options.ResolvedEndpoint.BaseAddress, UriKind.Absolute),
            Timeout = Options.ResolvedRequestTimeout
        };
        ownsClient = true;
    }

    /// <summary>The settings this client talks with.</summary>
    public RewApiOptions Options { get; }

    /// <summary>The endpoint this client talks to.</summary>
    public RewApiEndpoint Endpoint => Options.ResolvedEndpoint;

    /// <summary>
    /// Whether the REW is answering at all. A closed REW, a port with nothing on it and a connection that never completes
    /// all answer false; the REW's <c>/application/commands</c> answers true, which is what the REW documents as the
    /// always-available read endpoint.
    /// </summary>
    public async Task<bool> IsReachableAsync(CancellationToken cancellationToken = default)
    {
        RewApiResult<JsonElement> probe = await GetJsonAsync("application/commands", cancellationToken)
            .ConfigureAwait(false);
        return probe.Succeeded;
    }

    /// <summary>Reads one JSON document from the REW, or the reason there is none.</summary>
    /// <param name="path">The path under the API root, without a leading slash, e.g. <c>measurements</c>.</param>
    /// <param name="cancellationToken">Cancels the call; the REW sees the connection close.</param>
    public async Task<RewApiResult<JsonElement>> GetJsonAsync(string path, CancellationToken cancellationToken = default)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, Normalize(path));
        return await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads one JSON document from the REW with query values, or the reason there is none.</summary>
    /// <param name="path">The path under the API root, without a leading slash.</param>
    /// <param name="query">The query values, already escaped; null or empty for none.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<RewApiResult<JsonElement>> GetJsonAsync(
        string path, string? query, CancellationToken cancellationToken = default)
    {
        string target = string.IsNullOrEmpty(query) ? Normalize(path) : $"{Normalize(path)}?{query}";
        using HttpRequestMessage request = new(HttpMethod.Get, target);
        return await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Posts a JSON body to the REW and reads its answer, or the reason there is none.</summary>
    /// <param name="path">The path under the API root, without a leading slash.</param>
    /// <param name="body">The body; an empty document when null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<RewApiResult<JsonElement>> PostJsonAsync(
        string path, JsonElement? body = null, CancellationToken cancellationToken = default)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, Normalize(path));
        if (body is { } document)
        {
            request.Content = new StringContent(
                document.GetRawText(), System.Text.Encoding.UTF8, "application/json");
        }

        return await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Posts a command to the REW, in the shape every command endpoint takes: <c>{"command": …, "parameters": …}</c>.
    /// </summary>
    public Task<RewApiResult<JsonElement>> PostCommandAsync(
        string path,
        string command,
        IReadOnlyDictionary<string, string>? parameters = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        string body = RewJson.WriteCommand(command, parameters);
        using HttpRequestMessage request = new(HttpMethod.Post, Normalize(path))
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
        };
        return SendAsync(request, cancellationToken);
    }

    private async Task<RewApiResult<JsonElement>> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await http
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return RewApiResult<JsonElement>.Fail(HttpFailure(response.StatusCode));
            }

            string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
            {
                // A command endpoint may answer with no body at all; that is a success with nothing to read.
                return RewApiResult<JsonElement>.Ok(default);
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(text);
                return RewApiResult<JsonElement>.Ok(document.RootElement.Clone());
            }
            catch (JsonException)
            {
                return RewApiResult<JsonElement>.Fail(RewApiCodes.BadPayload,
                    "O REW respondeu com um conteúdo que esta ponte não consegue ler. Atualize o REW ou use a importação por arquivo.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller cancelled: not the REW's failure, so it stays a cancellation and is never reported as one.
            throw;
        }
        catch (OperationCanceledException)
        {
            // HttpClient's own timeout surfaces as a cancellation nobody asked for.
            return RewApiResult<JsonElement>.Fail(RewApiCodes.Timeout,
                "O REW não respondeu a tempo. Confira se ele está ocupado com outra medição e tente de novo.");
        }
        catch (HttpRequestException)
        {
            return RewApiResult<JsonElement>.Fail(RewApiCodes.Unreachable,
                "O REW não está acessível na porta configurada. Abra o REW e ative a API nas preferências dele.");
        }
    }

    private static RewApiFailure HttpFailure(HttpStatusCode status) => status switch
    {
        HttpStatusCode.NotFound => new(RewApiCodes.NotFound,
            "O REW não encontrou a medição pedida: ela pode ter sido fechada ou renomeada. Atualize a lista de medições."),
        HttpStatusCode.BadRequest => new(RewApiCodes.HttpError,
            "O REW recusou o pedido. Se outra medição estiver em andamento, aguarde o REW terminá-la."),
        HttpStatusCode.Conflict => new(RewApiCodes.HttpError,
            "O REW está ocupado com outra operação. Aguarde-a terminar e tente de novo."),
        _ => new(RewApiCodes.HttpError, string.Create(
            CultureInfo.InvariantCulture,
            $"O REW respondeu com o status {(int)status}. Confira a versão do REW e tente de novo."))
    };

    private static string Normalize(string path) =>
        path.StartsWith('/') ? path[1..] : path;

    /// <inheritdoc />
    public void Dispose()
    {
        if (ownsClient)
        {
            http.Dispose();
        }
    }
}
