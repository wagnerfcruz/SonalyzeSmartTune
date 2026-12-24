using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning.Copilot;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>The ask route against a fake HTTP provider: no test here reaches a real model.</summary>
public sealed class CopilotAskTests
{
    private const string Answer =
        "{\"bandName\":\"sub-midbass\",\"evidenceIds\":[EV],\"observations\":[{\"evidenceId\":EV,\"key\":\"inventada\",\"value\":99,\"unit\":\"dB\"}]," +
        "\"hypothesis\":\"O sub chega atrasado.\",\"discriminatingTest\":\"Inverter a polaridade e medir.\"}";

    private static WizardSessionState State(CopilotMode mode)
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        var primary = new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "modelo-a");
        state.SetCopilotConfiguration(mode switch
        {
            CopilotMode.Offline => CopilotConfiguration.Off,
            CopilotMode.Copilot => new CopilotConfiguration(mode, primary, null),
            _ => new CopilotConfiguration(
                mode, primary, new CopilotSeat(CopilotRole.Reviewer, CopilotProviders.OpenAiCompatibleId, "modelo-b"))
        });
        return state;
    }

    private static InMemoryCopilotSecretStore Keys()
    {
        var store = new InMemoryCopilotSecretStore();
        Assert.True(CopilotSecretStores.TryStoreForSeat(store, CopilotProviders.OpenAiCompatibleId, null, "chave", out _));
        return store;
    }

    private static string Evidence(WizardSessionState state) => JsonSerializer.Serialize(
        CopilotEndpoints.BuildContext(state.GetSnapshot(), CopilotMode.Copilot).Evidence[0].EvidenceId);

    [Fact]
    public async Task TheAnswerIsValidatedRecordedAndNeverCarriesAnInventedNumber()
    {
        WizardSessionState state = State(CopilotMode.Copilot);
        var http = new ScriptedHandler("```json\n" + Answer.Replace("EV", Evidence(state)) + "\n```");

        var result = await CopilotEndpoints.Ask(new CopilotAskRequest("O que há com o grave?"), state, http.Registry, Keys());

        CopilotAskDto dto = Assert.IsType<JsonHttpResult<CopilotAskDto>>(result.Result).Value!;
        Assert.Equal("O sub chega atrasado.", dto.Accepted.Opinion.Hypothesis);
        Assert.Empty(dto.Accepted.Opinion.Observations);
        Assert.Contains("descartadas", Assert.Single(dto.Messages), StringComparison.Ordinal);
        Assert.Single(state.GetSnapshot().CopilotState.Accepted);

        string sent = Assert.Single(http.Bodies);
        using JsonDocument body = JsonDocument.Parse(sent);
        Assert.False(body.RootElement.TryGetProperty("temperature", out _));
        Assert.Contains("O que há com o grave?",
            body.RootElement.GetProperty("messages")[0].GetProperty("content").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheReviewerChecksThePrimaryAnswer()
    {
        WizardSessionState state = State(CopilotMode.CopilotWithReviewer);
        string evidence = Evidence(state);
        var http = new ScriptedHandler(
            Answer.Replace("EV", evidence),
            $"{{\"verdict\":\"Disagrees\",\"disputedEvidenceIds\":[{evidence}],\"reasoning\":\"Falta medir.\",\"discriminatingTest\":\"Medir de novo.\"}}");

        var result = await CopilotEndpoints.Ask(new CopilotAskRequest(), state, http.Registry, Keys());

        CopilotAskDto dto = Assert.IsType<JsonHttpResult<CopilotAskDto>>(result.Result).Value!;
        Assert.Equal(CopilotReviewVerdict.Disagrees, dto.Accepted.Review!.Verdict);
        Assert.Equal("modelo-b", dto.Accepted.Review.Provenance.Model);
        Assert.Contains("O sub chega atrasado.", http.Bodies[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(CopilotMode.Offline, true)]
    [InlineData(CopilotMode.Copilot, false)]
    public async Task NothingIsSentWhenTheCopilotIsOffOrHasNoKey(CopilotMode mode, bool withKey)
    {
        var http = new ScriptedHandler("{}");
        var result = await CopilotEndpoints.Ask(
            new CopilotAskRequest(), State(mode), http.Registry, withKey ? Keys() : new InMemoryCopilotSecretStore());

        Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Empty(http.Bodies);
    }

    [Theory]
    [InlineData("não sei dizer")]
    [InlineData("{\"bandName\":\"sub\",\"evidenceIds\":[\"inventada\"],\"hypothesis\":\"x\",\"discriminatingTest\":\"y\"}")]
    [InlineData("{\"bandName\":\"sub\",\"evidenceIds\":null,\"hypothesis\":\"x\"}")]
    public async Task AnAnswerThatCannotBeCheckedIsRefusedAndNotRecorded(string content)
    {
        WizardSessionState state = State(CopilotMode.Copilot);
        var result = await CopilotEndpoints.Ask(
            new CopilotAskRequest(), state, new ScriptedHandler(content).Registry, Keys());

        Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Empty(state.GetSnapshot().CopilotState.Accepted);
    }

    [Fact]
    public void TheKeyIsStoredForItsAddressOnlyAndCanBeRemoved()
    {
        var store = new InMemoryCopilotSecretStore();
        const string gemini = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions";
        CopilotCredentialDto Put(string? secret) => Assert.IsType<JsonHttpResult<CopilotCredentialDto>>(
            CopilotEndpoints.PutCredential(
                new CopilotCredentialRequest(CopilotProviders.OpenAiCompatibleId, gemini, secret), store).Result).Value!;

        Assert.True(Put(" chave \n").HasCredential);
        Assert.Equal("chave", CopilotSecretStores.ReadForSeat(store, CopilotProviders.OpenAiCompatibleId, gemini));
        Assert.Null(CopilotSecretStores.ReadForSeat(store, CopilotProviders.OpenAiCompatibleId, null));
        Assert.False(Put(null).HasCredential);
    }

    /// <summary>Goes through real HTTP: calling the endpoint method directly skips the body binding that used to fail.</summary>
    [Fact]
    public async Task TheScreenCanTurnTheCopilotOnOverHttp()
    {
        WizardSessionState state = State(CopilotMode.Offline);
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddApiJson();
        builder.Services.AddSingleton(state);
        builder.Services.AddSingleton<CopilotComparisonRegistry>();
        builder.Services.AddSingleton<ICopilotProviderRegistry>(new ScriptedHandler("{}").Registry);
        await using WebApplication app = builder.Build();
        app.MapCopilotEndpoints();
        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        using HttpResponseMessage response = await client.PutAsJsonAsync("/api/copilot/config", new
        {
            mode = "Copilot",
            primary = new { providerId = CopilotProviders.OpenAiCompatibleId, model = "modelo-a" }
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CopilotMode.Copilot, state.GetSnapshot().CopilotState.Configuration.Mode);
    }

    private sealed class ScriptedHandler(params string[] answers) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = new();

        public CopilotProviderRegistry Registry => new(new HttpClient(this, disposeHandler: false));

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string content = answers[Bodies.Count];
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            string body = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
                RequestMessage = request
            };
        }
    }
}
