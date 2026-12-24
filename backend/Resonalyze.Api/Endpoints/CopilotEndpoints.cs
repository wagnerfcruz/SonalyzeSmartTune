using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Copilot;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Api.Endpoints;

/// <summary>One seat as the request configures it (T27).</summary>
/// <param name="ProviderId">The provider id, e.g. <c>offline</c>.</param>
/// <param name="Model">The model id.</param>
/// <param name="Endpoint">The base URL of an HTTP provider; null for the default.</param>
public sealed record CopilotSeatRequest(string? ProviderId, string? Model, string? Endpoint = null);

/// <summary>Request body for <c>PUT /api/copilot/config</c> (T27).</summary>
/// <param name="Mode">"Offline", "Copilot" or "CopilotWithReviewer".</param>
/// <param name="Primary">The primary seat.</param>
/// <param name="Reviewer">The reviewer seat; required only in the reviewer mode.</param>
public sealed record CopilotConfigRequest(
    CopilotMode? Mode,
    CopilotSeatRequest? Primary,
    CopilotSeatRequest? Reviewer = null);

/// <summary>A seat as the API writes it (T27): never a credential, only whether one exists.</summary>
/// <param name="Role">The seat.</param>
/// <param name="ProviderId">The provider id.</param>
/// <param name="Model">The model id.</param>
/// <param name="Endpoint">The base URL; null for the default.</param>
/// <param name="RequiresCredential">True when the provider needs a stored credential.</param>
/// <param name="HasCredential">Whether one is stored; never the credential itself.</param>
public sealed record CopilotSeatDto(
    CopilotRole Role,
    string ProviderId,
    string Model,
    string? Endpoint,
    bool RequiresCredential,
    bool HasCredential);

/// <summary>The copilot's configuration as the API writes it (T27).</summary>
/// <param name="Mode">The mode.</param>
/// <param name="ModeLabel">The mode in Portuguese.</param>
/// <param name="Primary">The primary seat.</param>
/// <param name="Reviewer">The reviewer seat; null when the mode has none.</param>
/// <param name="AcceptedOpinions">How many opinions are accepted against the current session.</param>
public sealed record CopilotConfigDto(
    CopilotMode Mode,
    string ModeLabel,
    CopilotSeatDto Primary,
    CopilotSeatDto? Reviewer,
    int AcceptedOpinions);

/// <summary>Request body for <c>POST /api/copilot/test</c> (T27).</summary>
/// <param name="Role">The seat to test; the primary when null.</param>
/// <param name="ProviderId">The provider to test; the configured one when null.</param>
/// <param name="Model">The model to test; the configured one when null.</param>
/// <param name="Endpoint">The base URL to test; the configured one when null.</param>
public sealed record CopilotTestRequest(
    CopilotRole? Role = null,
    string? ProviderId = null,
    string? Model = null,
    string? Endpoint = null);

/// <summary>A connectivity test as the API writes it (T27).</summary>
public sealed record CopilotTestDto(
    CopilotRole Role,
    string ProviderId,
    string Model,
    CopilotTestStatus Status,
    bool HasCredential,
    double? LatencyMs,
    string Message);

/// <summary>One reading as the API writes it (T27): the value, its unit and, when there is none, the reason.</summary>
public sealed record CopilotQuantityDto(
    string Key,
    string Label,
    double? Value,
    string Unit,
    double? Uncertainty,
    string? Reason);

/// <summary>One band as the API writes it (T27).</summary>
public sealed record CopilotBandDto(string? Name, double? LowHz, double? HighHz);

/// <summary>One evidence as the API writes it (T27).</summary>
public sealed record CopilotEvidenceDto(
    string EvidenceId,
    CopilotEvidenceKind Kind,
    string SourceId,
    CopilotBandDto? Band,
    string? PointId,
    string? ChannelOrGroupId,
    IReadOnlyList<CopilotQuantityDto> Readings,
    string Summary);

/// <summary>The deterministic context as the API writes it (T27).</summary>
public sealed record CopilotContextDto(
    string SessionRevisionId,
    CopilotMode Mode,
    string ProjectId,
    string? BaseId,
    IReadOnlyList<string> CandidateIds,
    string? RoundId,
    IReadOnlyList<string> PointIds,
    IReadOnlyList<CopilotEvidenceDto> Evidence,
    IReadOnlyList<CopilotQuantityDto> Values,
    string Prompt,
    IReadOnlyList<string> Messages);

/// <summary>One observation as the request states it (T27).</summary>
public sealed record CopilotObservationRequest(string? EvidenceId, string? Key, string? Label, double? Value, string? Unit);

/// <summary>One uncertainty as the request states it (T27).</summary>
public sealed record CopilotUncertaintyRequest(string? Key, string? Description, double? Value, string? Unit);

/// <summary>Request body for <c>POST /api/copilot/opinions</c> (T27).</summary>
/// <param name="SessionRevisionId">The revision the opinion was produced against.</param>
/// <param name="BaseId">The base version.</param>
/// <param name="CandidateIds">The candidates compared.</param>
/// <param name="BandName">The band's name; alternative to the range.</param>
/// <param name="LowHz">The band's lower bound, in Hz.</param>
/// <param name="HighHz">The band's upper bound, in Hz.</param>
/// <param name="PointId">The microphone point.</param>
/// <param name="Observations">The readings and the evidence they came from.</param>
/// <param name="EvidenceIds">Every evidence cited.</param>
/// <param name="Uncertainties">What limits the opinion.</param>
/// <param name="Hypothesis">The hypothesis, in Portuguese.</param>
/// <param name="DiscriminatingTest">The test that would settle it, in Portuguese.</param>
/// <param name="Provider">The provider that produced it.</param>
/// <param name="Model">The model that produced it.</param>
/// <param name="Role">The role; the primary when null.</param>
/// <param name="CreatedUtc">When it was produced; now when null.</param>
/// <param name="Review">The reviewer's answer, in the reviewer mode.</param>
public sealed record CopilotOpinionRequest(
    string? SessionRevisionId,
    string? BaseId,
    IReadOnlyList<string>? CandidateIds,
    string? BandName,
    double? LowHz,
    double? HighHz,
    string? PointId,
    IReadOnlyList<CopilotObservationRequest>? Observations,
    IReadOnlyList<string>? EvidenceIds,
    IReadOnlyList<CopilotUncertaintyRequest>? Uncertainties,
    string? Hypothesis,
    string? DiscriminatingTest,
    string? Provider,
    string? Model,
    CopilotRole? Role = null,
    DateTimeOffset? CreatedUtc = null,
    CopilotReviewRequest? Review = null);

/// <summary>The reviewer's answer as the request states it (T27).</summary>
public sealed record CopilotReviewRequest(
    CopilotReviewVerdict? Verdict,
    IReadOnlyList<string>? DisputedEvidenceIds,
    string? Reasoning,
    string? DiscriminatingTest,
    string? Provider,
    string? Model,
    DateTimeOffset? CreatedUtc = null);

/// <summary>One accepted opinion as the API writes it (T27).</summary>
public sealed record CopilotAcceptedOpinionDto(
    CopilotOpinionDto Opinion,
    CopilotReviewDto? Review,
    DateTimeOffset AcceptedUtc);

/// <summary>The opinion as the API writes it (T27).</summary>
public sealed record CopilotOpinionDto(
    string SessionRevisionId,
    string BaseId,
    IReadOnlyList<string> CandidateIds,
    CopilotBandDto Band,
    string? PointId,
    IReadOnlyList<CopilotObservationDto> Observations,
    IReadOnlyList<string> EvidenceIds,
    IReadOnlyList<CopilotUncertaintyDto> Uncertainties,
    string Hypothesis,
    string DiscriminatingTest,
    CopilotProvenanceDto Provenance);

/// <summary>One observation as the API writes it (T27).</summary>
public sealed record CopilotObservationDto(string EvidenceId, CopilotQuantityDto Quantity);

/// <summary>One uncertainty as the API writes it (T27).</summary>
public sealed record CopilotUncertaintyDto(string Key, string Description, CopilotQuantityDto? Quantity);

/// <summary>The provenance as the API writes it (T27); never a credential.</summary>
public sealed record CopilotProvenanceDto(
    string Provider,
    string Model,
    CopilotRole Role,
    string SessionRevisionId,
    DateTimeOffset CreatedUtc);

/// <summary>The review as the API writes it (T27).</summary>
public sealed record CopilotReviewDto(
    string SessionRevisionId,
    string PrimaryProvider,
    string PrimaryModel,
    CopilotReviewVerdict Verdict,
    string VerdictLabel,
    IReadOnlyList<string> DisputedEvidenceIds,
    string Reasoning,
    string? DiscriminatingTest,
    CopilotProvenanceDto Provenance);

/// <summary>Request body for <c>POST /api/copilot/comparison/cases</c> (T27): one retained case.</summary>
public sealed record CopilotComparisonCaseRequest(
    string? CaseId,
    CopilotMode? Mode,
    string? SessionRevisionId,
    int? HypothesesStated,
    int? HypothesesConfirmed,
    int? Remeasurements,
    double? ElapsedSeconds,
    double? CostUsd,
    bool Resolved = false);

/// <summary>The comparison as the API writes it (T27).</summary>
public sealed record CopilotComparisonDto(
    IReadOnlyList<CopilotComparisonCase> Cases,
    IReadOnlyList<CopilotModeComparison> Modes,
    IReadOnlyList<string> Messages,
    string Rendered);

/// <summary>
/// The copilot endpoints (T27): <c>GET</c> and <c>PUT /api/copilot/config</c>, <c>POST /api/copilot/test</c>,
/// <c>GET /api/copilot/context</c>, <c>POST</c> and <c>GET /api/copilot/opinions</c>, and
/// <c>GET /api/copilot/comparison</c> with <c>POST /api/copilot/comparison/cases</c>. The handlers are static so tests call
/// them without a running server, and no route ever returns a credential: the seats answer only whether one is stored.
/// </summary>
public static partial class CopilotEndpoints
{
    /// <summary>Problem code of a request that needs a model while the copilot is off.</summary>
    public const string OfflineModeCode = CopilotRefusal.OfflineModeCode;

    /// <summary>Problem code of a malformed request or configuration.</summary>
    public const string InvalidCode = CopilotRefusal.InvalidCode;

    /// <summary>Problem code of an opinion with no accepted record of the current revision.</summary>
    public const string NoOpinionCode = "COPILOT_NO_OPINION";

    /// <summary>Response JSON options matching the other endpoint modules (camelCase, text enums).</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    /// <summary>Maps the copilot routes.</summary>
    public static IEndpointRouteBuilder MapCopilotEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/copilot/config", (WizardSessionState state) => GetConfig(state));
        endpoints.MapPut("/api/copilot/config", (CopilotConfigRequest? body, WizardSessionState state) =>
            PutConfig(body, state));
        endpoints.MapPost("/api/copilot/test", (CopilotTestRequest? body, WizardSessionState state,
            ICopilotProviderRegistry providers, CancellationToken cancellationToken) =>
            Test(body, state, providers, secrets: null, cancellationToken));
        endpoints.MapGet("/api/copilot/context", (WizardSessionState state) => Context(state));
        endpoints.MapPost("/api/copilot/opinions", (CopilotOpinionRequest? body, WizardSessionState state) =>
            AddOpinion(body, state));
        endpoints.MapPost("/api/copilot/ask", (CopilotAskRequest body, WizardSessionState state,
            ICopilotProviderRegistry providers, CancellationToken cancellationToken) =>
            Ask(body, state, providers, secrets: null, cancellationToken));
        endpoints.MapPut("/api/copilot/credential", (CopilotCredentialRequest body) => PutCredential(body));
        endpoints.MapGet("/api/copilot/opinions", (WizardSessionState state) => ListOpinions(state));
        endpoints.MapGet("/api/copilot/comparison", (CopilotComparisonRegistry registry) => Comparison(registry));
        endpoints.MapPost("/api/copilot/comparison/cases", (CopilotComparisonCaseRequest? body,
            CopilotComparisonRegistry registry) => AddCase(body, registry));
        return endpoints;
    }

    /// <summary><c>GET /api/copilot/config</c>: the mode and the seats, with only the credential's existence.</summary>
    public static JsonHttpResult<CopilotConfigDto> GetConfig(WizardSessionState state, ICopilotSecretStore? secrets = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        return TypedResults.Json(ToConfigDto(snapshot.CopilotState, snapshot.CopilotState.Configuration, secrets), JsonOptions);
    }

    /// <summary><c>PUT /api/copilot/config</c>: replaces the mode and the seats.</summary>
    public static Results<JsonHttpResult<CopilotConfigDto>, ProblemHttpResult> PutConfig(
        CopilotConfigRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (request?.Mode is not { } mode)
        {
            return Invalid("Informe o modo do copiloto: Offline, Copilot ou CopilotWithReviewer.");
        }

        if (request.Primary is null)
        {
            return Invalid("Informe o provedor e o modelo do papel principal.");
        }

        CopilotConfiguration configuration;
        try
        {
            configuration = new CopilotConfiguration(
                mode,
                ToSeat(CopilotRole.Primary, request.Primary),
                request.Reviewer is null ? null : ToSeat(CopilotRole.Reviewer, request.Reviewer));
        }
        catch (ArgumentException exception)
        {
            return Invalid(exception.Message);
        }

        try
        {
            CopilotConfiguration saved = state.SetCopilotConfiguration(configuration);
            return TypedResults.Json(
                ToConfigDto(state.GetSnapshot().CopilotState, saved), JsonOptions);
        }
        catch (CopilotRefusal refusal)
        {
            return Refusal(refusal);
        }
    }

    /// <summary>
    /// <c>POST /api/copilot/test</c>: tests one seat's provider and model. The offline seat is always ready and answers
    /// without any network call; an HTTP seat without a stored credential answers <see cref="CopilotTestStatus.MissingCredential"/>
    /// and never echoes the credential.
    /// </summary>
    public static async Task<Results<JsonHttpResult<CopilotTestDto>, ProblemHttpResult>> Test(
        CopilotTestRequest? request,
        WizardSessionState state,
        ICopilotProviderRegistry? providers = null,
        ICopilotSecretStore? secrets = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        CopilotConfiguration configuration = state.GetSnapshot().CopilotState.Configuration;
        CopilotRole role = request?.Role ?? CopilotRole.Primary;

        string? requestedProvider = string.IsNullOrWhiteSpace(request?.ProviderId) ? null : request.ProviderId.Trim();
        string? requestedModel = string.IsNullOrWhiteSpace(request?.Model) ? null : request.Model.Trim();
        string? requestedEndpoint = string.IsNullOrWhiteSpace(request?.Endpoint) ? null : request.Endpoint.Trim();
        CopilotSeat seat;
        if (requestedProvider is not null || requestedModel is not null || requestedEndpoint is not null)
        {
            seat = new CopilotSeat(
                role,
                requestedProvider ?? configuration.SeatOf(role)?.ProviderId ?? CopilotProviders.OfflineId,
                requestedModel ?? configuration.SeatOf(role)?.Model ?? CopilotProviders.OfflineModel,
                requestedEndpoint ?? configuration.SeatOf(role)?.Endpoint);
        }
        else if (configuration.SeatOf(role) is { } configured)
        {
            seat = configured;
        }
        else
        {
            return Invalid(role == CopilotRole.Reviewer
                ? "O modo atual não tem revisor: configure o modo com revisor antes de testar o segundo modelo."
                : "Informe o provedor e o modelo a testar.");
        }

        if (!CopilotEndpointPolicy.TryResolveEffectiveEndpoint(seat.ProviderId, seat.Endpoint, out _, out string? endpointProblem))
        {
            return Invalid($"Endereço do provedor recusado: {endpointProblem}.");
        }

        ICopilotProviderRegistry registry = providers ?? CopilotProviderRegistry.Default;

        // An unregistered provider is a failure of the seat, never a silent fallback to the offline engine: answering Ok
        // here would tell the user a model is configured and reachable when nothing was called at all.
        if (!registry.TryResolve(seat.ProviderId, out ICopilotProvider? provider) || provider is null)
        {
            return TypedResults.Json(
                new CopilotTestDto(
                    seat.Role,
                    seat.ProviderId,
                    seat.Model,
                    CopilotTestStatus.Failed,
                    HasCredential: false,
                    LatencyMs: null,
                    $"O provedor '{seat.ProviderId}' não é conhecido por este SmartTune. " +
                    "Confira o identificador do provedor no papel e teste de novo."),
                JsonOptions);
        }

        ICopilotSecretStore store = secrets ?? CopilotSecretStores.ForThisPlatform();
        string? credential = provider.RequiresCredential
            ? CopilotSecretStores.ReadForSeat(store, seat.ProviderId, seat.Endpoint)
            : null;

        CopilotTestResult result = await provider.TestAsync(seat, credential, cancellationToken);
        return TypedResults.Json(
            new CopilotTestDto(
                result.Role,
                result.ProviderId,
                result.Model,
                result.Status,
                result.HasCredential,
                Finite(result.LatencyMs),
                result.Message),
            JsonOptions);
    }

    /// <summary>
    /// <c>GET /api/copilot/context</c>: the deterministic context of the open session. It is built the same way in every
    /// mode — the engine computes every applicable value whether or not a model is configured — and the prompt for the
    /// primary seat travels with it.
    /// </summary>
    public static JsonHttpResult<CopilotContextDto> Context(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        CopilotConfiguration configuration = snapshot.CopilotState.Configuration;
        CopilotContext context = BuildContext(snapshot, configuration.Mode);
        return TypedResults.Json(ToContextDto(context, snapshot.CopilotState), JsonOptions);
    }

    /// <summary>
    /// <c>POST /api/copilot/opinions</c>: validates an opinion against the session's current context and records it. A
    /// stale revision or an unknown evidence id is refused with its own code and nothing is stored.
    /// </summary>
    public static Results<JsonHttpResult<CopilotAcceptedOpinionDto>, ProblemHttpResult> AddOpinion(
        CopilotOpinionRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (request is null)
        {
            return Invalid("Informe o parecer do copiloto.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        CopilotConfiguration configuration = snapshot.CopilotState.Configuration;
        if (!configuration.UsesProvider)
        {
            return Refusal(new CopilotRefusal(
                CopilotRefusal.OfflineModeCode,
                "O copiloto está desligado: o motor determinístico calcula todos os valores e nenhum parecer é registrado."));
        }

        CopilotContext context = BuildContext(snapshot, configuration.Mode);
        CopilotOpinion opinion;
        CopilotReview? review;
        try
        {
            opinion = ToOpinion(request);
            review = request.Review is null ? null : ToReview(request.Review, opinion);
        }
        catch (ArgumentException exception)
        {
            return Invalid(exception.Message);
        }

        try
        {
            CopilotAcceptedOpinion accepted = state.AcceptCopilotOpinion(opinion, review, context);
            return TypedResults.Json(
                ToAcceptedDto(accepted), JsonOptions, statusCode: StatusCodes.Status201Created);
        }
        catch (CopilotRefusal refusal)
        {
            return Refusal(refusal);
        }
    }

    /// <summary><c>GET /api/copilot/opinions</c>: the accepted opinions, in the order they were accepted.</summary>
    public static JsonHttpResult<IReadOnlyList<CopilotAcceptedOpinionDto>> ListOpinions(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        IReadOnlyList<CopilotAcceptedOpinion> accepted = state.GetSnapshot().CopilotState.Accepted;
        var dtos = new List<CopilotAcceptedOpinionDto>(accepted.Count);
        foreach (CopilotAcceptedOpinion entry in accepted)
        {
            dtos.Add(ToAcceptedDto(entry));
        }

        return TypedResults.Json<IReadOnlyList<CopilotAcceptedOpinionDto>>(dtos, JsonOptions);
    }

    /// <summary><c>GET /api/copilot/comparison</c>: the three modes side by side over the retained cases.</summary>
    public static JsonHttpResult<CopilotComparisonDto> Comparison(CopilotComparisonRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return TypedResults.Json(ToComparisonDto(registry.Comparison()), JsonOptions);
    }

    /// <summary><c>POST /api/copilot/comparison/cases</c>: records one retained case for the comparison.</summary>
    public static Results<JsonHttpResult<CopilotComparisonDto>, ProblemHttpResult> AddCase(
        CopilotComparisonCaseRequest? request, CopilotComparisonRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if (request is null || string.IsNullOrWhiteSpace(request.CaseId) || request.Mode is not { } mode ||
            !Enum.IsDefined(mode))
        {
            return Invalid("Informe o caso retido, o modo e o identificador do caso.");
        }

        if (request.ElapsedSeconds is { } elapsed && (!double.IsFinite(elapsed) || elapsed < 0) ||
            request.CostUsd is { } cost && (!double.IsFinite(cost) || cost < 0))
        {
            return Invalid("O tempo e o custo do caso precisam ser números finitos e não negativos.");
        }

        registry.Add(new CopilotComparisonCase(
            request.CaseId.Trim(),
            mode,
            request.SessionRevisionId ?? string.Empty,
            request.HypothesesStated ?? 0,
            request.HypothesesConfirmed ?? 0,
            request.Remeasurements ?? 0,
            request.ElapsedSeconds ?? 0.0,
            request.CostUsd ?? 0.0,
            request.Resolved));

        return TypedResults.Json(
            ToComparisonDto(registry.Comparison()), JsonOptions, statusCode: StatusCodes.Status201Created);
    }

    /// <summary>
    /// The deterministic context of the open session, with the verification report when the session has one to run. The
    /// audit is left out: it needs a sheet the session does not carry, and a context built without it states the absence
    /// instead of inventing a reading.
    /// </summary>
    public static CopilotContext BuildContext(WizardSessionSnapshot snapshot, CopilotMode mode)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ProjectDocument project = ProjectOf(snapshot);
        VerificationReport? verification = VerificationOf(snapshot, project);
        return CopilotContextBuilder.Build(project, mode, verification, audit: null);
    }

    /// <summary>The project the open session would save, with the copilot state included.</summary>
    public static ProjectDocument ProjectOf(WizardSessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        IReadOnlyList<CaptureDocument> captures;
        try
        {
            captures = ProjectMapper.ToCaptureDocuments(snapshot.Captures);
        }
        catch (ArgumentException)
        {
            captures = Array.Empty<CaptureDocument>();
        }

        // An open session without an identity yet keeps an empty id rather than borrowing one: the revision then changes once
        // the project is saved under its real id, which is exactly when the session it describes changed.
        return new ProjectDocument(
            ProjectDocument.CurrentFormatVersion,
            snapshot.ProjectId ?? string.Empty,
            snapshot.ProjectName,
            snapshot.CreatedUtc ?? DateTimeOffset.UtcNow,
            snapshot.UpdatedUtc ?? DateTimeOffset.UtcNow,
            snapshot.Car,
            ProjectMapper.ToProfileState(snapshot.Profile, snapshot.Fingerprint),
            snapshot.Target,
            snapshot.ConfigVersions,
            snapshot.Rounds,
            captures,
            snapshot.Variants,
            snapshot.EnvelopeMap,
            snapshot.EnvelopeTrials,
            snapshot.Observations,
            snapshot.Sessions,
            RefinementSessions: snapshot.Refinements,
            Copilot: snapshot.CopilotState);
    }

    // The verification runs only when the session has a round with verification sums and an applied version to compare
    // against; otherwise the context states that the session was not verified.
    private static VerificationReport? VerificationOf(WizardSessionSnapshot snapshot, ProjectDocument project)
    {
        RoundDocument? round = snapshot.Rounds
            .LastOrDefault(candidate => project.Captures.Any(capture =>
                string.Equals(capture.RoundId, candidate.Id, StringComparison.Ordinal) &&
                capture.Kind == CaptureKind.VerificationSum));
        ConfigVersion? applied = snapshot.CurrentConfigVersion;
        if (round is null || applied is null)
        {
            return null;
        }

        var context = new VerificationContext(
            applied.Kind == ConfigKind.Solution ? nameof(PresetIntent.ExistingPreset) : nameof(PresetIntent.NewTuning),
            applied.Kind == ConfigKind.Solution ? applied.Id : null,
            round.Id,
            round.ConfigVersionId,
            applied.Id,
            BaseVersionOf(applied, snapshot.Variants));

        try
        {
            return VerificationService.Verify(new VerificationInputs(
                QualityEndpoints.ToSnapshot(snapshot),
                project.Captures,
                context,
                applied.Channels,
                snapshot.Profile,
                snapshot.Variants,
                PlantRoundId: VerificationEndpoints.AcquisitionRoundOf(snapshot, round.Id)));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? BaseVersionOf(ConfigVersion applied, IReadOnlyList<VariantDocument> variants) =>
        variants
            .FirstOrDefault(variant => string.Equals(variant.BaseConfigVersionId, applied.Id, StringComparison.Ordinal))
            ?.BaseConfigVersionId;

    private static CopilotSeat ToSeat(CopilotRole role, CopilotSeatRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ProviderId))
        {
            throw new ArgumentException("Informe o provedor do assento.");
        }

        if (string.IsNullOrWhiteSpace(request.Model))
        {
            throw new ArgumentException("Informe o modelo do assento.");
        }

        string? endpoint = string.IsNullOrWhiteSpace(request.Endpoint) ? null : request.Endpoint.Trim();
        return new CopilotSeat(role, request.ProviderId.Trim(), request.Model.Trim(), endpoint);
    }

    private static CopilotOpinion ToOpinion(CopilotOpinionRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.SessionRevisionId))
        {
            throw new ArgumentException("Informe a revisão da sessão a que o parecer se refere.");
        }

        if (string.IsNullOrWhiteSpace(request.BaseId))
        {
            throw new ArgumentException("Informe a versão de configuração de base do parecer.");
        }

        if (string.IsNullOrWhiteSpace(request.Provider) || string.IsNullOrWhiteSpace(request.Model))
        {
            throw new ArgumentException("Informe o provedor e o modelo que produziram o parecer.");
        }

        var band = request.BandName is { Length: > 0 }
            ? request is { LowHz: { } low, HighHz: { } high }
                ? new CopilotBandRef(request.BandName, low, high)
                : CopilotBandRef.Named(request.BandName)
            : request is { LowHz: { } lowOnly, HighHz: { } highOnly }
                ? CopilotBandRef.Range(lowOnly, highOnly)
                : new CopilotBandRef(null, null, null);

        var observations = new List<CopilotObservation>(request.Observations?.Count ?? 0);
        foreach (CopilotObservationRequest observation in request.Observations ?? Array.Empty<CopilotObservationRequest>())
        {
            if (observation is null || string.IsNullOrWhiteSpace(observation.EvidenceId))
            {
                throw new ArgumentException("Toda observação do parecer precisa citar uma evidência.");
            }

            observations.Add(new CopilotObservation(
                observation.EvidenceId,
                new CopilotQuantity(
                    observation.Key ?? "reading",
                    observation.Label ?? observation.Key ?? "leitura",
                    observation.Value,
                    observation.Unit ?? string.Empty)));
        }

        var uncertainties = new List<CopilotUncertainty>(request.Uncertainties?.Count ?? 0);
        foreach (CopilotUncertaintyRequest uncertainty in request.Uncertainties ?? Array.Empty<CopilotUncertaintyRequest>())
        {
            if (uncertainty is null || string.IsNullOrWhiteSpace(uncertainty.Key))
            {
                throw new ArgumentException("Toda incerteza do parecer precisa de um identificador.");
            }

            uncertainties.Add(new CopilotUncertainty(
                uncertainty.Key,
                uncertainty.Description ?? string.Empty,
                uncertainty is { Value: { } value }
                    ? new CopilotQuantity(
                        uncertainty.Key, uncertainty.Description ?? uncertainty.Key, value,
                        uncertainty.Unit ?? "adimensional")
                    : null));
        }

        return new CopilotOpinion(
            request.SessionRevisionId,
            request.BaseId,
            Array.AsReadOnly((request.CandidateIds ?? Array.Empty<string>()).ToArray()),
            band,
            request.PointId,
            Array.AsReadOnly(observations.ToArray()),
            Array.AsReadOnly((request.EvidenceIds ?? Array.Empty<string>()).ToArray()),
            Array.AsReadOnly(uncertainties.ToArray()),
            request.Hypothesis ?? string.Empty,
            request.DiscriminatingTest ?? string.Empty,
            new CopilotProvenance(
                request.Provider.Trim(),
                request.Model.Trim(),
                request.Role ?? CopilotRole.Primary,
                request.SessionRevisionId,
                request.CreatedUtc ?? DateTimeOffset.UtcNow));
    }

    // The review inherits the revision and the primary's identity from the opinion it reviews: the reviewer answers THAT
    // opinion, so repeating the ids in the request would only let them contradict each other.
    private static CopilotReview ToReview(CopilotReviewRequest request, CopilotOpinion opinion)
    {
        if (string.IsNullOrWhiteSpace(request.Provider) || string.IsNullOrWhiteSpace(request.Model))
        {
            throw new ArgumentException("Informe o provedor e o modelo que produziram a revisão.");
        }

        return new CopilotReview(
            SessionRevisionId: opinion.SessionRevisionId,
            PrimaryProvider: opinion.Provenance.Provider,
            PrimaryModel: opinion.Provenance.Model,
            request.Verdict ?? CopilotReviewVerdict.Inconclusive,
            Array.AsReadOnly((request.DisputedEvidenceIds ?? Array.Empty<string>()).ToArray()),
            request.Reasoning ?? string.Empty,
            request.DiscriminatingTest,
            new CopilotProvenance(
                request.Provider.Trim(),
                request.Model.Trim(),
                CopilotRole.Reviewer,
                opinion.SessionRevisionId,
                request.CreatedUtc ?? DateTimeOffset.UtcNow));
    }

    private static CopilotConfigDto ToConfigDto(
        CopilotProjectState copilot,
        CopilotConfiguration configuration,
        ICopilotSecretStore? secrets = null)
    {
        ICopilotSecretStore store = secrets ?? CopilotSecretStores.ForThisPlatform();
        return new CopilotConfigDto(
            configuration.Mode,
            CopilotLabels.Mode(configuration.Mode),
            ToSeatDto(configuration.Primary, store),
            configuration.Reviewer is null ? null : ToSeatDto(configuration.Reviewer, store),
            copilot.Accepted.Count);
    }

    // An unregistered provider is reported as needing a credential: the conservative answer keeps a client from treating a
    // typo as a ready seat. The offline engine needs none, an unknown id never reads a stored secret, and an invalid
    // endpoint is never substituted with the default endpoint or allowed to read the default origin's credential.
    /// <summary>Builds the public seat DTO without ever exposing credentials or invalid endpoints.</summary>
    public static CopilotSeatDto ToSeatDto(CopilotSeat seat, ICopilotSecretStore store)
    {
        bool known = CopilotProviderRegistry.Default.TryResolve(seat.ProviderId, out ICopilotProvider? provider);
        bool offline = CopilotProviders.IsOffline(seat.ProviderId);
        bool hasExplicitEndpoint = !string.IsNullOrWhiteSpace(seat.Endpoint);
        bool endpointValid = CopilotEndpointPolicy.TryResolveEffectiveEndpoint(
            seat.ProviderId, seat.Endpoint, out Uri? effectiveUri, out _);
        string? safeEndpoint = hasExplicitEndpoint && endpointValid && effectiveUri is not null
            ? effectiveUri.AbsoluteUri
            : null;
        bool hasCredential = known && !offline && endpointValid &&
            CopilotSecretStores.HasCredentialForSeat(store, seat.ProviderId, hasExplicitEndpoint ? safeEndpoint : null);
        return new CopilotSeatDto(
            seat.Role,
            seat.ProviderId,
            seat.Model,
            safeEndpoint,
            RequiresCredential: known
                ? provider!.RequiresCredential && !(effectiveUri is not null && CopilotEndpointPolicy.IsLoopbackHost(effectiveUri))
                : true,
            HasCredential: hasCredential);
    }

    private static CopilotContextDto ToContextDto(CopilotContext context, CopilotProjectState copilot)
    {
        var evidence = new List<CopilotEvidenceDto>(context.Evidence.Count);
        foreach (CopilotEvidence item in context.Evidence)
        {
            evidence.Add(new CopilotEvidenceDto(
                item.EvidenceId,
                item.Kind,
                item.SourceId,
                item.Band is null ? null : new CopilotBandDto(item.Band.Name, Finite(item.Band.LowHz), Finite(item.Band.HighHz)),
                item.PointId,
                item.ChannelOrGroupId,
                ToQuantityDtos(item.Readings),
                item.Summary));
        }

        var messages = new List<string>(3);
        if (!copilot.Configuration.UsesProvider)
        {
            messages.Add("O copiloto está desligado: o motor determinístico calcula todos os valores e completa o ajuste sem chamadas externas.");
        }

        if (context.Evidence.Count == 0)
        {
            messages.Add("A sessão ainda não tem evidência verificada: meça e verifique antes de pedir um parecer.");
        }

        if (!context.Values.Any(value => value.Key == "sumsCompared" && value.IsAvailable))
        {
            messages.Add("A sessão ainda não foi verificada: o contexto não carrega leituras de soma.");
        }

        return new CopilotContextDto(
            context.SessionRevisionId,
            context.Mode,
            context.ProjectId,
            context.BaseId,
            context.CandidateIds,
            context.RoundId,
            context.PointIds,
            Array.AsReadOnly(evidence.ToArray()),
            ToQuantityDtos(context.Values),
            CopilotPrompt.Build(context, CopilotRole.Primary),
            Array.AsReadOnly(messages.ToArray()));
    }

    private static IReadOnlyList<CopilotQuantityDto> ToQuantityDtos(IReadOnlyList<CopilotQuantity> quantities)
    {
        var dtos = new List<CopilotQuantityDto>(quantities.Count);
        foreach (CopilotQuantity quantity in quantities)
        {
            dtos.Add(new CopilotQuantityDto(
                quantity.Key,
                quantity.Label,
                Finite(quantity.Value),
                quantity.Unit,
                Finite(quantity.Uncertainty),
                quantity.Reason));
        }

        return Array.AsReadOnly(dtos.ToArray());
    }

    private static CopilotAcceptedOpinionDto ToAcceptedDto(CopilotAcceptedOpinion accepted) =>
        new(ToOpinionDto(accepted.Opinion), accepted.Review is null ? null : ToReviewDto(accepted.Review), accepted.AcceptedUtc);

    private static CopilotOpinionDto ToOpinionDto(CopilotOpinion opinion)
    {
        var observations = new List<CopilotObservationDto>(opinion.Observations.Count);
        foreach (CopilotObservation observation in opinion.Observations)
        {
            observations.Add(new CopilotObservationDto(
                observation.EvidenceId,
                new CopilotQuantityDto(
                    observation.Quantity.Key,
                    observation.Quantity.Label,
                    Finite(observation.Quantity.Value),
                    observation.Quantity.Unit,
                    Finite(observation.Quantity.Uncertainty),
                    observation.Quantity.Reason)));
        }

        var uncertainties = new List<CopilotUncertaintyDto>(opinion.Uncertainties.Count);
        foreach (CopilotUncertainty uncertainty in opinion.Uncertainties)
        {
            uncertainties.Add(new CopilotUncertaintyDto(
                uncertainty.Key,
                uncertainty.Description,
                uncertainty.Quantity is null
                    ? null
                    : new CopilotQuantityDto(
                        uncertainty.Quantity.Key,
                        uncertainty.Quantity.Label,
                        Finite(uncertainty.Quantity.Value),
                        uncertainty.Quantity.Unit,
                        Finite(uncertainty.Quantity.Uncertainty),
                        uncertainty.Quantity.Reason)));
        }

        return new CopilotOpinionDto(
            opinion.SessionRevisionId,
            opinion.BaseId,
            opinion.CandidateIds,
            new CopilotBandDto(opinion.Band.Name, Finite(opinion.Band.LowHz), Finite(opinion.Band.HighHz)),
            opinion.PointId,
            Array.AsReadOnly(observations.ToArray()),
            opinion.EvidenceIds,
            Array.AsReadOnly(uncertainties.ToArray()),
            opinion.Hypothesis,
            opinion.DiscriminatingTest,
            ToProvenanceDto(opinion.Provenance));
    }

    private static CopilotReviewDto ToReviewDto(CopilotReview review) =>
        new(
            review.SessionRevisionId,
            review.PrimaryProvider,
            review.PrimaryModel,
            review.Verdict,
            CopilotLabels.Verdict(review.Verdict),
            review.DisputedEvidenceIds,
            review.Reasoning,
            review.DiscriminatingTest,
            ToProvenanceDto(review.Provenance));

    private static CopilotProvenanceDto ToProvenanceDto(CopilotProvenance provenance) =>
        new(provenance.Provider, provenance.Model, provenance.Role, provenance.SessionRevisionId, provenance.CreatedUtc);

    private static CopilotComparisonDto ToComparisonDto(CopilotComparison comparison) =>
        new(
            comparison.Cases,
            comparison.Modes,
            comparison.Messages,
            CopilotComparisonBuilder.Render(comparison));

    // A DTO never carries NaN or ±Infinity: JSON has no literal for them, and the named-literal handling would put them in
    // the text as strings a client does not expect. A number nobody recorded is null.
    private static double? Finite(double? value) => value is { } number && double.IsFinite(number) ? number : null;

    private static ProblemHttpResult Invalid(string message) =>
        ApiProblems.Create(StatusCodes.Status400BadRequest, "Requisição inválida", InvalidCode, message);

    private static ProblemHttpResult Refusal(CopilotRefusal refusal) => ApiProblems.Create(
        refusal.StatusCode,
        refusal.Code == CopilotRefusal.OfflineModeCode ? "Copiloto desligado" : "Parecer recusado",
        refusal.Code,
        refusal.Message);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }
}
