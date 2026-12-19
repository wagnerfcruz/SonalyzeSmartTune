using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning.Copilot;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T27.3 layer: the configuration and the accepted opinions survive the project file and the session state, the routes
/// refuse a stale revision and an unknown evidence with their own codes, the reviewer's answer is bound to the primary's
/// seat, and no response carries NaN, an infinity or a credential — under a pt-BR and an en-US culture alike.
/// </summary>
public sealed class CopilotEndpointTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 4, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheConfigurationAndTheOpinionSurviveTheStateSaveAndLoad()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        state.SetCopilotConfiguration(CopilotFixtures.Configuration(CopilotMode.CopilotWithReviewer));

        CopilotContext context = CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.CopilotWithReviewer);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context);
        CopilotReview review = CopilotFixtures.Review(opinion, CopilotReviewVerdict.Agrees);
        state.AcceptCopilotOpinion(opinion, review, context, Now);

        ProjectDocument document = state.BuildProjectDocument("copiloto", nowUtc: Now);
        var restored = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(restored.LoadDocument(document).IsLoaded);

        WizardSessionSnapshot snapshot = restored.GetSnapshot();
        Assert.Equal(CopilotMode.CopilotWithReviewer, snapshot.CopilotState.Configuration.Mode);
        Assert.Equal("principal-gpt", snapshot.CopilotState.Configuration.Primary.Model);
        Assert.Equal("revisor-gpt", snapshot.CopilotState.Configuration.Reviewer!.Model);

        CopilotAcceptedOpinion accepted = Assert.Single(snapshot.CopilotState.Accepted);
        Assert.Equal(context.SessionRevisionId, accepted.Opinion.SessionRevisionId);
        Assert.Equal(CopilotReviewVerdict.Agrees, accepted.Review!.Verdict);
    }

    [Fact]
    public void TheConfigurationRoundTripsThroughTheProjectFile()
    {
        ProjectDocument project = CopilotFixtures.Project() with
        {
            Copilot = new CopilotProjectState(
                CopilotFixtures.Configuration(CopilotMode.CopilotWithReviewer),
                Array.Empty<CopilotAcceptedOpinion>())
        };

        string json = ProjectSerializer.Serialize(project);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);

        Assert.True(loaded.IsLoaded, loaded.Message);
        CopilotConfiguration restored = loaded.Project!.CopilotState.Configuration;
        Assert.Equal(CopilotMode.CopilotWithReviewer, restored.Mode);
        Assert.Equal(CopilotProviders.OpenAiCompatibleId, restored.Primary.ProviderId);
        Assert.Equal("anthropic-compatible", restored.Reviewer!.ProviderId);

        // The copilot's own node holds the mode and the seats and nothing that could be a secret: the key lives in the
        // operating system's store, and the file is shareable.
        System.Text.Json.Nodes.JsonObject copilotNode = System.Text.Json.Nodes.JsonNode
            .Parse(json)!.AsObject()["copilot"]!.AsObject();
        string copilotJson = copilotNode.ToJsonString();
        foreach (string forbidden in new[] { "apiKey", "secret", "credential", "token", "password" })
        {
            Assert.DoesNotContain(forbidden, copilotJson, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("providerId", copilotJson, StringComparison.Ordinal);
    }

    [Fact]
    public void AReviewerSeatOutsideTheReviewerModeIsRefusedByTheFile()
    {
        ProjectDocument project = CopilotFixtures.Project() with
        {
            Copilot = new CopilotProjectState(
                new CopilotConfiguration(
                    CopilotMode.Copilot,
                    new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "principal-gpt"),
                    new CopilotSeat(CopilotRole.Reviewer, "anthropic-compatible", "revisor-gpt")),
                Array.Empty<CopilotAcceptedOpinion>())
        };

        Assert.NotNull(ProjectIntegrity.FindProblem(project));
    }

    [Fact]
    public void TheConfigRouteReadsAndWritesTheModeAndTheSeats()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);

        CopilotConfigDto initial = Assert.IsType<JsonHttpResult<CopilotConfigDto>>(
            CopilotEndpoints.GetConfig(state)).Value!;
        Assert.Equal(CopilotMode.Offline, initial.Mode);
        Assert.Null(initial.Reviewer);

        var result = CopilotEndpoints.PutConfig(
            new CopilotConfigRequest(
                CopilotMode.CopilotWithReviewer,
                new CopilotSeatRequest(CopilotProviders.OpenAiCompatibleId, "principal-gpt"),
                new CopilotSeatRequest("anthropic-compatible", "revisor-gpt")),
            state);

        CopilotConfigDto written = Assert.IsType<JsonHttpResult<CopilotConfigDto>>(result.Result).Value!;
        Assert.Equal(CopilotMode.CopilotWithReviewer, written.Mode);
        Assert.NotNull(written.Reviewer);
        Assert.Equal("revisor-gpt", written.Reviewer.Model);
        Assert.Equal(CopilotMode.CopilotWithReviewer, state.GetSnapshot().CopilotState.Configuration.Mode);
    }

    [Fact]
    public void TheConfigRouteRefusesAReviewerModeWithoutAReviewer()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);

        var result = CopilotEndpoints.PutConfig(
            new CopilotConfigRequest(
                CopilotMode.CopilotWithReviewer,
                new CopilotSeatRequest(CopilotProviders.OpenAiCompatibleId, "principal-gpt")),
            state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(CopilotEndpoints.InvalidCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public void TheOpinionRouteRefusesAStaleRevisionWithItsOwnCode()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        state.SetCopilotConfiguration(CopilotFixtures.Configuration(CopilotMode.Copilot));

        CopilotContext context = CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.Copilot);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context) with { SessionRevisionId = "revisao-vencida" };

        Results<JsonHttpResult<CopilotAcceptedOpinionDto>, ProblemHttpResult> result =
            CopilotEndpoints.AddOpinion(RequestOf(opinion), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        Assert.Equal(CopilotRefusal.StaleRevisionCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Empty(state.GetSnapshot().CopilotState.Accepted);
    }

    [Fact]
    public void TheOpinionRouteRefusesAnUnknownEvidenceWithItsOwnCode()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        state.SetCopilotConfiguration(CopilotFixtures.Configuration(CopilotMode.Copilot));

        CopilotContext context = CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.Copilot);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context) with { EvidenceIds = new[] { "audit.nao.existe" } };

        Results<JsonHttpResult<CopilotAcceptedOpinionDto>, ProblemHttpResult> result =
            CopilotEndpoints.AddOpinion(RequestOf(opinion), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(CopilotRefusal.UnknownEvidenceCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public void TheOpinionRouteAcceptsAndListsTheOpinion()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        state.SetCopilotConfiguration(CopilotFixtures.Configuration(CopilotMode.Copilot));

        CopilotContext context = CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.Copilot);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context);

        var result = CopilotEndpoints.AddOpinion(RequestOf(opinion), state);
        var created = Assert.IsType<JsonHttpResult<CopilotAcceptedOpinionDto>>(result.Result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        Assert.Equal(opinion.Hypothesis, created.Value!.Opinion.Hypothesis);
        Assert.Null(created.Value.Review);

        IReadOnlyList<CopilotAcceptedOpinionDto> listed = Assert.IsType<JsonHttpResult<IReadOnlyList<CopilotAcceptedOpinionDto>>>(
            CopilotEndpoints.ListOpinions(state)).Value!;
        Assert.Single(listed);
        Assert.Equal(CopilotRole.Primary, listed[0].Opinion.Provenance.Role);
    }

    [Fact]
    public void TheReviewerAnswerIsBoundToThePrimarySeatAndTheOpinionsRevision()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        state.SetCopilotConfiguration(CopilotFixtures.Configuration(CopilotMode.CopilotWithReviewer));

        CopilotContext context = CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.CopilotWithReviewer);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context);

        var request = RequestOf(opinion) with
        {
            Review = new CopilotReviewRequest(
                CopilotReviewVerdict.Disagrees,
                new[] { opinion.CitedEvidenceIds()[0] },
                "A ficha é única e não sustenta a conclusão sobre o timbre.",
                "Remedir a soma do sistema no ponto p5 antes de aceitar o parecer.",
                "anthropic-compatible",
                "revisor-gpt",
                Now)
        };

        var result = CopilotEndpoints.AddOpinion(request, state);
        CopilotAcceptedOpinionDto dto = Assert.IsType<JsonHttpResult<CopilotAcceptedOpinionDto>>(result.Result).Value!;

        Assert.NotNull(dto.Review);
        Assert.Equal(context.SessionRevisionId, dto.Review.SessionRevisionId);
        Assert.Equal(opinion.Provenance.Provider, dto.Review.PrimaryProvider);
        Assert.Equal(opinion.Provenance.Model, dto.Review.PrimaryModel);
        Assert.Equal("revisor-gpt", dto.Review.Provenance.Model);
        Assert.Equal(CopilotLabels.Verdict(CopilotReviewVerdict.Disagrees), dto.Review.VerdictLabel);
    }

    [Fact]
    public void EveryResponseSerialisesWithoutNonFiniteNumbers()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        state.SetCopilotConfiguration(CopilotFixtures.Configuration(CopilotMode.CopilotWithReviewer));

        CopilotContext context = CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.CopilotWithReviewer);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context);
        CopilotEndpoints.AddOpinion(RequestOf(opinion) with
        {
            Review = new CopilotReviewRequest(
                CopilotReviewVerdict.Agrees, Array.Empty<string>(), "Confere.", null,
                "anthropic-compatible", "revisor-gpt", Now)
        }, state);

        var registry = new CopilotComparisonRegistry();
        registry.Add(new CopilotComparisonCase("caso-1", CopilotMode.Offline, context.SessionRevisionId, 1, 1, 0, 12.0, 0.0, true));

        var payloads = new[]
        {
            JsonSerializer.Serialize(Assert.IsType<JsonHttpResult<CopilotConfigDto>>(
                CopilotEndpoints.GetConfig(state)).Value, CopilotEndpoints.JsonOptions),
            JsonSerializer.Serialize(Assert.IsType<JsonHttpResult<CopilotContextDto>>(
                CopilotEndpoints.Context(state)).Value, CopilotEndpoints.JsonOptions),
            JsonSerializer.Serialize(Assert.IsType<JsonHttpResult<IReadOnlyList<CopilotAcceptedOpinionDto>>>(
                CopilotEndpoints.ListOpinions(state)).Value, CopilotEndpoints.JsonOptions),
            JsonSerializer.Serialize(Assert.IsType<JsonHttpResult<CopilotComparisonDto>>(
                CopilotEndpoints.Comparison(registry)).Value, CopilotEndpoints.JsonOptions)
        };

        foreach (string payload in payloads)
        {
            Assert.DoesNotContain("NaN", payload, StringComparison.Ordinal);
            Assert.DoesNotContain("Infinity", payload, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheRoutesAnswerTheSameUnderBothCultures()
    {
        string english = RenderUnder("en-US");
        string portuguese = RenderUnder("pt-BR");

        Assert.Equal(english, portuguese);
    }

    private static string RenderUnder(string culture)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            return Render();
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    private static string Render()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        state.SetCopilotConfiguration(CopilotFixtures.Configuration(CopilotMode.CopilotWithReviewer));

        CopilotContext context = CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.CopilotWithReviewer);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context);
        state.AcceptCopilotOpinion(opinion, CopilotFixtures.Review(opinion, CopilotReviewVerdict.Agrees), context, Now);

        CopilotContextDto dto = Assert.IsType<JsonHttpResult<CopilotContextDto>>(CopilotEndpoints.Context(state)).Value!;
        CopilotConfigDto config = Assert.IsType<JsonHttpResult<CopilotConfigDto>>(CopilotEndpoints.GetConfig(state)).Value!;
        IReadOnlyList<CopilotAcceptedOpinionDto> opinions =
            Assert.IsType<JsonHttpResult<IReadOnlyList<CopilotAcceptedOpinionDto>>>(CopilotEndpoints.ListOpinions(state)).Value!;

        return JsonSerializer.Serialize(dto, CopilotEndpoints.JsonOptions) +
               JsonSerializer.Serialize(config, CopilotEndpoints.JsonOptions) +
               JsonSerializer.Serialize(opinions, CopilotEndpoints.JsonOptions);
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
        opinion.Uncertainties.Select(uncertainty => new CopilotUncertaintyRequest(
            uncertainty.Key,
            uncertainty.Description,
            uncertainty.Quantity?.Value,
            uncertainty.Quantity?.Unit)).ToArray(),
        opinion.Hypothesis,
        opinion.DiscriminatingTest,
        opinion.Provenance.Provider,
        opinion.Provenance.Model,
        CopilotRole.Primary,
        opinion.Provenance.CreatedUtc);
}