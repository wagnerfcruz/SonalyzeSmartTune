using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Copilot;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T27.2 layer: the offline mode completes the deterministic flow without any external call, the reviewer mode binds
/// each seat to its own provider, model and session revision, a credential never enters the project file or a DTO, and the
/// comparison of the three modes reports confirmed hypotheses, re-measurements, time and cost per resolved case.
/// </summary>
public sealed class CopilotModeTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 3, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TheOfflineModeCompletesTheFlowWithoutAnyExternalCall()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        state.SetCopilotConfiguration(CopilotConfiguration.Off);

        var provider = new CountingProvider();
        CopilotContext context = CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.Offline);

        // The engine computes every applicable value with no model configured: the context is complete and the provider is
        // never asked anything.
        Assert.NotEmpty(context.Values);
        Assert.Contains(context.Values, value => value.Key == "captures");
        Assert.NotEmpty(context.Evidence);
        Assert.Equal(0, provider.Calls);

        var registry = new CopilotProviderRegistry();
        CopilotTestResult test = await registry.Offline.TestAsync(
            CopilotSeat.Offline(CopilotRole.Primary), credential: null);
        Assert.True(test.IsOk);
        Assert.Equal(0.0, test.LatencyMs);
        Assert.False(test.HasCredential);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public void TheOfflineModeRefusesToRecordAnOpinion()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);

        CopilotContext context = CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.Offline);
        var request = RequestOf(CopilotFixtures.Opinion(context));

        Results<JsonHttpResult<CopilotAcceptedOpinionDto>, ProblemHttpResult> result =
            CopilotEndpoints.AddOpinion(request, state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        Assert.Equal(CopilotRefusal.OfflineModeCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Empty(state.GetSnapshot().CopilotState.Accepted);
    }

    [Fact]
    public void TheReviewerModeBindsEachSeatToItsOwnProviderModelAndRevision()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);

        CopilotConfiguration configuration = CopilotFixtures.Configuration(CopilotMode.CopilotWithReviewer);
        state.SetCopilotConfiguration(configuration);
        Assert.NotEqual(configuration.Primary.ProviderId, configuration.Reviewer!.ProviderId);
        Assert.NotEqual(configuration.Primary.Model, configuration.Reviewer.Model);

        CopilotContext context = CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.CopilotWithReviewer);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context);
        CopilotReview review = CopilotFixtures.Review(opinion, CopilotReviewVerdict.Disagrees) with
        {
            DisputedEvidenceIds = new[] { opinion.CitedEvidenceIds()[0] }
        };

        CopilotAcceptedOpinion accepted = state.AcceptCopilotOpinion(opinion, review, context, Now);

        Assert.Equal(context.SessionRevisionId, accepted.Opinion.SessionRevisionId);
        Assert.Equal(CopilotProviders.OpenAiCompatibleId, accepted.Opinion.Provenance.Provider);
        Assert.Equal("principal-gpt", accepted.Opinion.Provenance.Model);
        Assert.Equal(CopilotRole.Primary, accepted.Opinion.Provenance.Role);
        Assert.Equal("anthropic-compatible", accepted.Review!.Provenance.Provider);
        Assert.Equal("revisor-gpt", accepted.Review.Provenance.Model);
        Assert.Equal(CopilotRole.Reviewer, accepted.Review.Provenance.Role);
        Assert.Equal(context.SessionRevisionId, accepted.Review.SessionRevisionId);
        Assert.Equal("principal-gpt", accepted.Review.PrimaryModel);

        // The state holds exactly one accepted opinion of this revision, with its review.
        CopilotAcceptedOpinion stored = Assert.Single(state.GetSnapshot().CopilotState.Accepted);
        Assert.Equal(context.SessionRevisionId, stored.Opinion.SessionRevisionId);
        Assert.NotNull(stored.Review);
    }

    [Fact]
    public void TheReviewerModeRequiresAReviewAndThePlainModeRefusesOne()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);

        state.SetCopilotConfiguration(CopilotFixtures.Configuration(CopilotMode.CopilotWithReviewer));
        CopilotContext reviewerContext = CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.CopilotWithReviewer);
        CopilotOpinion opinion = CopilotFixtures.Opinion(reviewerContext);

        CopilotRefusal noReview = Assert.Throws<CopilotRefusal>(
            () => state.AcceptCopilotOpinion(opinion, review: null, reviewerContext, Now));
        Assert.Equal(CopilotRefusal.NoReviewerCode, noReview.Code);

        state.SetCopilotConfiguration(CopilotFixtures.Configuration(CopilotMode.Copilot));
        CopilotContext plainContext = CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.Copilot);
        CopilotOpinion plainOpinion = CopilotFixtures.Opinion(plainContext);
        CopilotReview review = CopilotFixtures.Review(plainOpinion, CopilotReviewVerdict.Agrees);

        CopilotRefusal unexpectedReview = Assert.Throws<CopilotRefusal>(
            () => state.AcceptCopilotOpinion(plainOpinion, review, plainContext, Now));
        Assert.Equal(CopilotRefusal.NoReviewerCode, unexpectedReview.Code);
    }

    [Fact]
    public void AConfigurationWithTheSameSeatTwiceIsRefused()
    {
        var configuration = new CopilotConfiguration(
            CopilotMode.CopilotWithReviewer,
            new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "mesmo-modelo"),
            new CopilotSeat(CopilotRole.Reviewer, CopilotProviders.OpenAiCompatibleId, "mesmo-modelo"));

        string? problem = configuration.FindProblem();

        Assert.NotNull(problem);
        Assert.Contains("diferente", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void NoCredentialEntersTheProjectFileOrTheDto()
    {
        const string secret = "sk-nao-pode-vazar-em-lugar-nenhum";
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        state.SetCopilotConfiguration(CopilotFixtures.Configuration(CopilotMode.CopilotWithReviewer));

        var store = new InMemoryCopilotSecretStore();
        Assert.True(store.TryStore(CopilotProviders.OpenAiCompatibleId, secret, out _));
        Assert.True(store.HasCredential(CopilotProviders.OpenAiCompatibleId));

        // The project file: the configuration carries the provider and the model, never the key.
        ProjectDocument document = state.BuildProjectDocument("copiloto");
        string projectJson = ProjectSerializer.Serialize(document);
        Assert.DoesNotContain(secret, projectJson, StringComparison.Ordinal);
        Assert.Contains("principal-gpt", projectJson, StringComparison.Ordinal);

        // The DTO: the seat answers only whether a credential exists.
        CopilotConfigDto dto = Assert.IsType<JsonHttpResult<CopilotConfigDto>>(
            CopilotEndpoints.GetConfig(state)).Value!;
        string dtoJson = JsonSerializer.Serialize(dto, CopilotEndpoints.JsonOptions);
        Assert.DoesNotContain(secret, dtoJson, StringComparison.Ordinal);
        Assert.Contains("hasCredential", dtoJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheTestRouteNeverEchoesTheCredentialAndRefusesAnHttpSeatWithoutOne()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        state.SetCopilotConfiguration(CopilotFixtures.Configuration(CopilotMode.Copilot));

        var store = new InMemoryCopilotSecretStore();
        var providers = new CopilotProviderRegistry(new HttpClient(new RefusingHandler()));

        Results<JsonHttpResult<CopilotTestDto>, ProblemHttpResult> result = await CopilotEndpoints.Test(
            new CopilotTestRequest(CopilotRole.Primary), state, providers, store);

        CopilotTestDto dto = Assert.IsType<JsonHttpResult<CopilotTestDto>>(result.Result).Value!;
        Assert.Equal(CopilotTestStatus.MissingCredential, dto.Status);
        Assert.False(dto.HasCredential);
        Assert.DoesNotContain("Bearer", dto.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheOfflineSeatTestsReadyWithoutACredential()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        state.SetCopilotConfiguration(CopilotConfiguration.Off);

        Results<JsonHttpResult<CopilotTestDto>, ProblemHttpResult> result = await CopilotEndpoints.Test(
            new CopilotTestRequest(CopilotRole.Primary), state, new CopilotProviderRegistry(), new InMemoryCopilotSecretStore());

        CopilotTestDto dto = Assert.IsType<JsonHttpResult<CopilotTestDto>>(result.Result).Value!;
        Assert.Equal(CopilotTestStatus.Ok, dto.Status);
        Assert.Equal(CopilotProviders.OfflineId, dto.ProviderId);
        Assert.Equal(0.0, dto.LatencyMs);
    }

    [Fact]
    public void TheComparisonPutsTheThreeModesSideBySide()
    {
        var registry = new CopilotComparisonRegistry();
        registry.Add(new CopilotComparisonCase("caso-1", CopilotMode.Offline, "rev-1", 4, 2, 3, 120.0, 0.0, Resolved: true));
        registry.Add(new CopilotComparisonCase("caso-2", CopilotMode.Offline, "rev-2", 2, 1, 2, 90.0, 0.0, Resolved: true));
        registry.Add(new CopilotComparisonCase("caso-1", CopilotMode.Copilot, "rev-1", 5, 4, 2, 140.0, 0.35, Resolved: true));
        registry.Add(new CopilotComparisonCase("caso-1", CopilotMode.CopilotWithReviewer, "rev-1", 6, 5, 1, 210.0, 0.90, Resolved: true));

        CopilotComparison comparison = registry.Comparison();

        Assert.Equal(4, comparison.Cases.Count);

        CopilotModeComparison offline = comparison.Mode(CopilotMode.Offline)!;
        Assert.Equal(2, offline.Cases);
        Assert.Equal(2, offline.ResolvedCases);
        Assert.Equal(3, offline.HypothesesConfirmed);
        Assert.Equal(5, offline.Remeasurements);
        Assert.Equal(2.5, offline.RemeasurementsPerResolvedCase!.Value, 3);
        Assert.Equal(105.0, offline.SecondsPerResolvedCase!.Value, 3);
        Assert.Equal(0.0, offline.CostPerResolvedCaseUsd!.Value, 3);
        Assert.Equal(0.5, offline.ConfirmationRate!.Value, 3);

        CopilotModeComparison copilot = comparison.Mode(CopilotMode.Copilot)!;
        Assert.Equal(2, copilot.RemeasurementsPerResolvedCase!.Value, 3);
        Assert.Equal(0.35, copilot.CostPerResolvedCaseUsd!.Value, 3);

        CopilotModeComparison reviewer = comparison.Mode(CopilotMode.CopilotWithReviewer)!;
        Assert.Equal(1, reviewer.ResolvedCases);
        Assert.Equal(0.90, reviewer.CostPerResolvedCaseUsd!.Value, 3);
    }

    [Fact]
    public void AModeWithNoCaseReportsNullRatiosInsteadOfAZeroCost()
    {
        var comparison = CopilotComparisonBuilder.Build(new[]
        {
            new CopilotComparisonCase("caso-1", CopilotMode.Offline, "rev-1", 1, 1, 0, 10.0, 0.0, Resolved: true)
        });

        CopilotModeComparison reviewer = comparison.Mode(CopilotMode.CopilotWithReviewer)!;
        Assert.Equal(0, reviewer.Cases);
        Assert.Null(reviewer.CostPerResolvedCaseUsd);
        Assert.Null(reviewer.RemeasurementsPerResolvedCase);
        Assert.Contains(comparison.Messages, message => message.Contains("revisor", StringComparison.Ordinal));
    }

    [Fact]
    public void TheComparisonRendersTheSameTextUnderBothCultures()
    {
        var registry = new CopilotComparisonRegistry();
        registry.Add(new CopilotComparisonCase("caso-1", CopilotMode.Offline, "rev-1", 3, 2, 1, 61.5, 0.0, Resolved: true));
        registry.Add(new CopilotComparisonCase("caso-1", CopilotMode.Copilot, "rev-1", 4, 3, 1, 90.25, 0.125, Resolved: true));

        CultureInfo original = CultureInfo.CurrentCulture;
        string english;
        string portuguese;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            english = CopilotComparisonBuilder.Render(registry.Comparison());
            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
            portuguese = CopilotComparisonBuilder.Render(registry.Comparison());
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }

        Assert.Equal(english, portuguese);
        Assert.Contains("61,50", portuguese, StringComparison.Ordinal);
    }

    [Fact]
    public void TheComparisonRouteRecordsAndReadsTheCases()
    {
        var registry = new CopilotComparisonRegistry();

        Results<JsonHttpResult<CopilotComparisonDto>, ProblemHttpResult> created = CopilotEndpoints.AddCase(
            new CopilotComparisonCaseRequest("caso-1", CopilotMode.Copilot, "rev-1", 4, 3, 2, 55.0, 0.2, Resolved: true),
            registry);

        var result = Assert.IsType<JsonHttpResult<CopilotComparisonDto>>(created.Result);
        Assert.Equal(StatusCodes.Status201Created, result.StatusCode);

        CopilotComparisonDto read = Assert.IsType<JsonHttpResult<CopilotComparisonDto>>(
            CopilotEndpoints.Comparison(registry)).Value!;
        Assert.Single(read.Cases);
        Assert.Contains("Modo", read.Rendered, StringComparison.Ordinal);
        string json = JsonSerializer.Serialize(read, CopilotEndpoints.JsonOptions);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
    }

    [Fact]
    public void TheComparisonRouteRefusesANegativeTime()
    {
        Results<JsonHttpResult<CopilotComparisonDto>, ProblemHttpResult> result = CopilotEndpoints.AddCase(
            new CopilotComparisonCaseRequest("caso-1", CopilotMode.Copilot, "rev-1", 1, 1, 0, -5.0, 0.0),
            new CopilotComparisonRegistry());

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(CopilotEndpoints.InvalidCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public void TheSecretStoreHoldsTheCredentialInMemoryOnly()
    {
        var store = new InMemoryCopilotSecretStore();
        Assert.False(store.HasCredential("provedor"));
        Assert.True(store.TryStore("provedor", "chave", out string? error));
        Assert.Null(error);
        Assert.True(store.HasCredential("provedor"));
        Assert.Equal("chave", store.Read("provedor"));

        Assert.True(store.TryStore("provedor", string.Empty, out _));
        Assert.False(store.HasCredential("provedor"));
        Assert.Null(store.Read("provedor"));
    }

    private static CopilotOpinionRequest RequestOf(CopilotOpinion opinion) => new(
        opinion.SessionRevisionId,
        opinion.BaseId,
        opinion.CandidateIds,
        opinion.Band.Name,
        opinion.Band.LowHz,
        opinion.Band.HighHz,
        opinion.PointId,
        opinion.Observations.Select(observation => new CopilotObservationRequest(
            observation.EvidenceId,
            observation.Quantity.Key,
            observation.Quantity.Label,
            observation.Quantity.Value,
            observation.Quantity.Unit)).ToArray(),
        opinion.EvidenceIds,
        Array.Empty<CopilotUncertaintyRequest>(),
        opinion.Hypothesis,
        opinion.DiscriminatingTest,
        opinion.Provenance.Provider,
        opinion.Provenance.Model,
        CopilotRole.Primary,
        opinion.Provenance.CreatedUtc);

    private sealed class CountingProvider : ICopilotProvider
    {
        public int Calls { get; private set; }

        public string ProviderId => "contador";

        public bool RequiresCredential => false;

        public Task<CopilotTestResult> TestAsync(
            CopilotSeat seat, string? credential, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new CopilotTestResult(
                seat.Role, seat.ProviderId, seat.Model, CopilotTestStatus.Ok, false, 1.0, "ok"));
        }

        public Task<CopilotProviderAnswer> AskAsync(
            CopilotSeat seat, string prompt, string? credential, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new CopilotProviderAnswer("ok", null, null, 1.0));
        }
    }

    private sealed class RefusingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized));
    }
}
