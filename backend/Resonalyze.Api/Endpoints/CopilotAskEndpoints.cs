using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning.Copilot;

namespace Resonalyze.Api.Endpoints;

/// <summary>What the user wants to know; empty asks for the session's most important problem.</summary>
public sealed record CopilotAskRequest(string? Question = null);

/// <summary>The accepted answer of a model, with what it cost and what the engine discarded from it.</summary>
public sealed record CopilotAskDto(
    CopilotAcceptedOpinionDto Accepted,
    int? PromptTokens,
    int? CompletionTokens,
    double LatencyMs,
    IReadOnlyList<string> Messages);

/// <summary>The key of a seat's provider. It goes to the system's keychain and is never returned; empty removes it.</summary>
public sealed record CopilotCredentialRequest(string? ProviderId, string? Endpoint, string? Secret);

/// <summary>Whether a key is stored for the seat's address.</summary>
public sealed record CopilotCredentialDto(bool HasCredential);

public static partial class CopilotEndpoints
{
    // Built from the factory, not from JsonOptions: that field lives in the other file of this partial class and may not
    // be initialized yet when this one runs.
    private static readonly JsonSerializerOptions AnswerOptions = new(CreateJsonOptions())
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true
    };

    /// <summary><c>PUT /api/copilot/credential</c>: stores or removes the key of one provider address.</summary>
    public static Results<JsonHttpResult<CopilotCredentialDto>, ProblemHttpResult> PutCredential(
        CopilotCredentialRequest request, ICopilotSecretStore? secrets = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ICopilotSecretStore store = secrets ?? CopilotSecretStores.ForThisPlatform();
        string providerId = request.ProviderId?.Trim() ?? string.Empty;
        if (!CopilotSecretStores.TryStoreForSeat(store, providerId, request.Endpoint, request.Secret?.Trim(), out string? error))
        {
            return Invalid(error ?? "A chave não pôde ser guardada.");
        }

        return TypedResults.Json(
            new CopilotCredentialDto(CopilotSecretStores.HasCredentialForSeat(store, providerId, request.Endpoint)),
            JsonOptions);
    }

    /// <summary>
    /// <c>POST /api/copilot/ask</c>: asks the primary model about the live session, has the reviewer check the answer when
    /// the mode has one, and records the result. The answer never touches the DSP: it is a hypothesis and a test to run.
    /// </summary>
    public static async Task<Results<JsonHttpResult<CopilotAskDto>, ProblemHttpResult>> Ask(
        CopilotAskRequest? request,
        WizardSessionState state,
        ICopilotProviderRegistry providers,
        ICopilotSecretStore? secrets = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(providers);
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        CopilotConfiguration configuration = snapshot.CopilotState.Configuration;
        CopilotContext context = BuildContext(snapshot, configuration.Mode);
        ICopilotSecretStore store = secrets ?? CopilotSecretStores.ForThisPlatform();
        var messages = new List<string>();

        try
        {
            // Everything that would make the answer unusable is refused before a paid call.
            if (!configuration.UsesProvider)
            {
                throw new CopilotRefusal(CopilotRefusal.OfflineModeCode, "O copiloto está desligado. Ligue-o antes de perguntar.");
            }

            if (context.BaseId is null)
            {
                throw new CopilotRefusal(
                    CopilotRefusal.InvalidCode,
                    "A sessão ainda não tem uma configuração aplicada. Declare a v0 no Assistente antes de perguntar à IA.");
            }

            if (context.Evidence.Count == 0)
            {
                throw new CopilotRefusal(
                    CopilotRefusal.InvalidCode,
                    "Ainda não há evidência medida nesta sessão. Meça e verifique o carro antes de perguntar à IA.");
            }

            CopilotProviderAnswer primary = await AskSeat(
                configuration.Primary, CopilotPrompt.BuildQuestion(context, request?.Question), providers, store, cancellationToken);
            CopilotOpinionRequest answer = ReadAnswer<CopilotOpinionRequest>(primary.Content);
            CopilotOpinion opinion = ToOpinion(answer with
            {
                SessionRevisionId = context.SessionRevisionId,
                BaseId = context.BaseId,
                Observations = EngineReadings(answer.Observations, context, messages),
                Provider = configuration.Primary.ProviderId,
                Model = configuration.Primary.Model,
                Role = CopilotRole.Primary,
                CreatedUtc = null,
                Review = null
            });

            // The reviewer is only paid for an opinion that already stands on its own.
            CopilotOpinionValidator.Accept(opinion, context, configuration);

            CopilotProviderAnswer? second = null;
            CopilotReview? review = null;
            if (configuration.Reviewer is { } reviewer)
            {
                second = await AskSeat(
                    reviewer,
                    CopilotPrompt.BuildReview(context, JsonSerializer.Serialize(ToOpinionDto(opinion), JsonOptions)),
                    providers, store, cancellationToken);
                review = ToReview(
                    ReadAnswer<CopilotReviewRequest>(second.Content) with
                    {
                        Provider = reviewer.ProviderId,
                        Model = reviewer.Model,
                        CreatedUtc = null
                    },
                    opinion);
            }

            CopilotAcceptedOpinion accepted = state.AcceptCopilotOpinion(opinion, review, context);
            return TypedResults.Json(
                new CopilotAskDto(
                    ToAcceptedDto(accepted),
                    Sum(primary.PromptTokens, second?.PromptTokens),
                    Sum(primary.CompletionTokens, second?.CompletionTokens),
                    primary.LatencyMs + (second?.LatencyMs ?? 0.0),
                    messages),
                JsonOptions,
                statusCode: StatusCodes.Status201Created);
        }
        catch (CopilotRefusal refusal)
        {
            return Refusal(refusal);
        }
        catch (ArgumentException exception)
        {
            return Invalid(exception.Message);
        }
        catch (Exception exception) when (exception is HttpRequestException ||
            (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return Invalid("Não foi possível falar com o provedor de IA: sem conexão ou tempo esgotado.");
        }
    }

    private static async Task<CopilotProviderAnswer> AskSeat(
        CopilotSeat seat,
        string prompt,
        ICopilotProviderRegistry providers,
        ICopilotSecretStore store,
        CancellationToken cancellationToken)
    {
        if (!providers.TryResolve(seat.ProviderId, out ICopilotProvider? provider) || provider is null)
        {
            throw new CopilotRefusal(
                CopilotRefusal.InvalidCode, $"O provedor '{seat.ProviderId}' não é conhecido por este SmartTune.");
        }

        CopilotSeatDto status = ToSeatDto(seat, store);
        if (provider.RequiresCredential && status.RequiresCredential && !status.HasCredential)
        {
            throw new CopilotRefusal(
                CopilotRefusal.InvalidCode, $"Falta a chave do modelo '{seat.Model}'. Guarde-a antes de perguntar.");
        }

        string? credential = provider.RequiresCredential
            ? CopilotSecretStores.ReadForSeat(store, seat.ProviderId, seat.Endpoint)
            : null;
        return await provider.AskAsync(seat, prompt, credential, cancellationToken);
    }

    // Models like to wrap JSON in a code fence or a sentence; the object is what lies between the outer braces.
    private static T ReadAnswer<T>(string content) where T : class
    {
        int start = content.IndexOf('{', StringComparison.Ordinal);
        int end = content.LastIndexOf('}');
        try
        {
            if (start >= 0 && end > start &&
                JsonSerializer.Deserialize<T>(content.AsSpan(start, end - start + 1), AnswerOptions) is { } parsed)
            {
                return parsed;
            }
        }
        catch (JsonException)
        {
            // Falls through to the refusal: an answer that cannot be checked is not shown as an opinion.
        }

        throw new CopilotRefusal(
            CopilotRefusal.InvalidCode,
            "A IA respondeu fora do formato pedido e a resposta não pôde ser conferida. Pergunte de novo ou use outro modelo.");
    }

    // The numbers shown are always the engine's: the model points at a reading and the value comes from the context.
    private static IReadOnlyList<CopilotObservationRequest> EngineReadings(
        IReadOnlyList<CopilotObservationRequest>? cited, CopilotContext context, List<string> messages)
    {
        var kept = new List<CopilotObservationRequest>();
        int discarded = 0;
        foreach (CopilotObservationRequest? observation in cited ?? Array.Empty<CopilotObservationRequest>())
        {
            CopilotQuantity? reading = context.Find(observation?.EvidenceId)?.Readings
                .FirstOrDefault(item => string.Equals(item.Key, observation!.Key, StringComparison.Ordinal));
            if (reading is null)
            {
                discarded++;
                continue;
            }

            kept.Add(new CopilotObservationRequest(
                observation!.EvidenceId, reading.Key, reading.Label, reading.Value, reading.Unit));
        }

        if (discarded > 0)
        {
            messages.Add($"A IA citou {discarded} leitura(s) que não existem na sessão; elas foram descartadas.");
        }

        return kept;
    }

    private static int? Sum(int? first, int? second) =>
        first is null && second is null ? null : (first ?? 0) + (second ?? 0);
}
