using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning.Copilot;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests for Wave 3 of the Phase 2 second audit:
/// C11 (T27 origin-bound credentials, HTTPS for remote providers, redirect blocking),
/// C12 (T27 rejecting embedded credentials in URLs across config, test, load and save),
/// and C13 (T27 identity normalization, Primary/Reviewer roles, configured-seat provenance, atomic under-gate validation).
/// Uses only fictional secrets and in-memory HTTP stubs (zero external calls).
/// </summary>
public sealed class Phase2SecondAuditWave3Tests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 15, 14, 0, 0, TimeSpan.Zero);

    private static string Url(string scheme, string host, int port, string path = "/v1/chat/completions", string? query = null, string? user = null, string? pass = null)
    {
        var builder = new UriBuilder(scheme, host, port, path);
        if (query is not null) builder.Query = query;
        if (user is not null) builder.UserName = user;
        if (pass is not null) builder.Password = pass;
        return builder.Uri.ToString();
    }

    // =========================================================================
    // C11 — T27 — Origin-bound credentials, HTTPS, loopback, redirect blocking
    // =========================================================================

    [Fact]
    public async Task C11_CredentialsAreBoundToNormalizedOriginAndNeverForwardedCrossOrigin()
    {
        string originA = Url("https", "provider-a.invalid", 443);
        string originB = Url("https", "provider-b.invalid", 443);
        string originAPort = Url("https", "provider-a.invalid", 8443);
        const string secretA = "sk-fictional-origin-a-0001";
        const string legacySecret = "sk-fictional-legacy-default-0002";

        var store = new InMemoryCopilotSecretStore();
        Assert.True(CopilotSecretStores.TryStoreForSeat(store, CopilotProviders.OpenAiCompatibleId, originA, secretA, out _));
        Assert.True(store.TryStore(CopilotProviders.OpenAiCompatibleId, legacySecret, out _));

        // Origin A resolves secretA.
        Assert.Equal(secretA, CopilotSecretStores.ReadForSeat(store, CopilotProviders.OpenAiCompatibleId, originA));
        // Origin B and different port get NULL (neither secretA nor legacySecret is leaked!).
        Assert.Null(CopilotSecretStores.ReadForSeat(store, CopilotProviders.OpenAiCompatibleId, originB));
        Assert.Null(CopilotSecretStores.ReadForSeat(store, CopilotProviders.OpenAiCompatibleId, originAPort));
        // Canonical default endpoint still resolves legacySecret for backward compatibility.
        Assert.Equal(legacySecret, CopilotSecretStores.ReadForSeat(store, CopilotProviders.OpenAiCompatibleId, null));

        // End-to-end via CopilotEndpoints.Test with stub handler: origin B must NOT receive secretA or legacySecret.
        var observedAuthHeaders = new List<string?>();
        using var handler = new StubHttpHandler((req, _) =>
        {
            observedAuthHeaders.Add(req.Headers.Authorization?.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}", Encoding.UTF8, "application/json")
            });
        });
        using var http = new HttpClient(handler);
        var registry = new CopilotProviderRegistry(http);
        WizardSessionState state = NewProjectState();

        var okA = Assert.IsType<JsonHttpResult<CopilotTestDto>>(
            (await CopilotEndpoints.Test(
                new CopilotTestRequest(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "m1", originA),
                state, registry, store)).Result);
        Assert.Equal(CopilotTestStatus.Ok, okA.Value!.Status);
        Assert.Single(observedAuthHeaders);
        Assert.Contains(secretA, observedAuthHeaders[0]!, StringComparison.Ordinal);

        var blockedB = Assert.IsType<JsonHttpResult<CopilotTestDto>>(
            (await CopilotEndpoints.Test(
                new CopilotTestRequest(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "m1", originB),
                state, registry, store)).Result);
        Assert.Equal(CopilotTestStatus.MissingCredential, blockedB.Value!.Status);
        Assert.False(blockedB.Value.HasCredential);
        Assert.Single(observedAuthHeaders); // Zero HTTP call made to originB!
    }

    [Fact]
    public async Task C11_RemoteHttpIsRejectedWhileLoopbackWorksWithoutRemoteCredential()
    {
        string remoteHttp = Url("http", "remote-host.invalid", 80);
        string localLoopback = Url("http", "127.0.0.1", 11434);
        const string legacySecret = "sk-fictional-remote-only-9999";

        var store = new InMemoryCopilotSecretStore();
        Assert.True(store.TryStore(CopilotProviders.OpenAiCompatibleId, legacySecret, out _));

        string? receivedAuth = null;
        int callCount = 0;
        using var handler = new StubHttpHandler((req, _) =>
        {
            callCount++;
            receivedAuth = req.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}", Encoding.UTF8, "application/json")
            });
        });
        using var http = new HttpClient(handler);
        var registry = new CopilotProviderRegistry(http);
        WizardSessionState state = NewProjectState();

        // Remote HTTP refused at PutConfig and Test.
        var badConfig = Assert.IsType<ProblemHttpResult>(CopilotEndpoints.PutConfig(
            new CopilotConfigRequest(CopilotMode.Copilot,
                new CopilotSeatRequest(CopilotProviders.OpenAiCompatibleId, "m1", remoteHttp)),
            state).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badConfig.StatusCode);

        var badTest = Assert.IsType<ProblemHttpResult>(
            (await CopilotEndpoints.Test(
                new CopilotTestRequest(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "m1", remoteHttp),
                state, registry, store)).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badTest.StatusCode);
        Assert.Equal(0, callCount);

        // Local loopback HTTP succeeds and NEVER receives the remote legacy credential.
        var okLocal = Assert.IsType<JsonHttpResult<CopilotTestDto>>(
            (await CopilotEndpoints.Test(
                new CopilotTestRequest(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "local-llama", localLoopback),
                state, registry, store)).Result);
        Assert.Equal(CopilotTestStatus.Ok, okLocal.Value!.Status);
        Assert.Equal(1, callCount);
        Assert.Null(receivedAuth);
    }

    [Fact]
    public async Task C11_RedirectsAreBlockedAndSecretsNeverLeakInErrors()
    {
        string originA = Url("https", "provider-a.invalid", 443);
        string redirectTarget = Url("https", "evil-redirect.invalid", 443);
        const string secret = "sk-fictional-must-not-leak-7777";

        using var redirectHandler = new StubHttpHandler((_, _) =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.Redirect);
            resp.Headers.Location = new Uri(redirectTarget);
            return Task.FromResult(resp);
        });
        using var http = new HttpClient(redirectHandler);
        var provider = new HttpCopilotProvider(http);
        var seat = new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "m1", originA);

        CopilotTestResult testResult = await provider.TestAsync(seat, secret);
        Assert.Equal(CopilotTestStatus.Failed, testResult.Status);
        Assert.DoesNotContain(secret, testResult.Message, StringComparison.Ordinal);

        CopilotRefusal askRefusal = await Assert.ThrowsAsync<CopilotRefusal>(
            () => provider.AskAsync(seat, "prompt", secret));
        Assert.DoesNotContain(secret, askRefusal.Message, StringComparison.Ordinal);
    }

    // =========================================================================
    // C12 — T27 — Reject embedded credentials in URLs everywhere
    // =========================================================================

    [Fact]
    public async Task C12_EmbeddedCredentialsInUrlAreRejectedAcrossConfigTestAndPersistence()
    {
        const string embeddedSecret = "sk-fictional-embedded-secret-42";
        string urlWithUserInfo = Url("https", "provider.invalid", 443, "/v1/chat/completions", user: "admin", pass: embeddedSecret);
        string urlWithApiKeyQuery = Url("https", "provider.invalid", 443, "/v1/chat/completions", query: $"api_key={embeddedSecret}");
        string urlWithTokenQuery = Url("https", "provider.invalid", 443, "/v1/chat/completions", query: $"token={embeddedSecret}");

        WizardSessionState state = NewProjectState();

        foreach (string badUrl in new[] { urlWithUserInfo, urlWithApiKeyQuery, urlWithTokenQuery })
        {
            // 1. Domain validation.
            var badConfig = new CopilotConfiguration(
                CopilotMode.Copilot,
                new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "m1", badUrl));
            string? problem = badConfig.FindProblem();
            Assert.NotNull(problem);
            Assert.DoesNotContain(embeddedSecret, problem, StringComparison.Ordinal);

            // 2. PUT /api/copilot/config.
            var putProblem = Assert.IsType<ProblemHttpResult>(CopilotEndpoints.PutConfig(
                new CopilotConfigRequest(CopilotMode.Copilot,
                    new CopilotSeatRequest(CopilotProviders.OpenAiCompatibleId, "m1", badUrl)),
                state).Result);
            Assert.Equal(StatusCodes.Status400BadRequest, putProblem.StatusCode);
            Assert.DoesNotContain(embeddedSecret, putProblem.ProblemDetails.Detail ?? string.Empty, StringComparison.Ordinal);

            // 3. POST /api/copilot/test.
            var testProblem = Assert.IsType<ProblemHttpResult>(
                (await CopilotEndpoints.Test(
                    new CopilotTestRequest(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "m1", badUrl),
                    state, new CopilotProviderRegistry(), new InMemoryCopilotSecretStore())).Result);
            Assert.Equal(StatusCodes.Status400BadRequest, testProblem.StatusCode);
            Assert.DoesNotContain(embeddedSecret, testProblem.ProblemDetails.Detail ?? string.Empty, StringComparison.Ordinal);

            // 4. Persistence save refusal.
            ProjectDocument badDoc = CopilotFixtures.Project() with
            {
                Copilot = new CopilotProjectState(badConfig, Array.Empty<CopilotAcceptedOpinion>())
            };
            Assert.Throws<ArgumentException>(() => ProjectSerializer.Serialize(badDoc));
        }
    }

    // =========================================================================
    // C13 — T27 — Normalization, roles, provenance and atomic gate validation
    // =========================================================================

    [Fact]
    public void C13_WhitespaceBypassAndRoleAndProvenanceMismatchesAreRefused()
    {
        // 1. Whitespace bypass in CopilotConfiguration (Primary vs Reviewer).
        var whitespaceBypass = new CopilotConfiguration(
            CopilotMode.CopilotWithReviewer,
            new CopilotSeat(CopilotRole.Primary, "openai-compatible", "gpt-4o"),
            new CopilotSeat(CopilotRole.Reviewer, " openai-compatible ", " gpt-4o "));
        Assert.NotNull(whitespaceBypass.FindProblem());

        WizardSessionState state = NewProjectState();
        CopilotConfiguration validConfig = CopilotFixtures.Configuration(CopilotMode.CopilotWithReviewer);
        state.SetCopilotConfiguration(validConfig);

        CopilotContext context = CopilotEndpoints.BuildContext(state.GetSnapshot(), validConfig.Mode);
        CopilotOpinion validOpinion = CopilotFixtures.Opinion(context);
        CopilotReview validReview = CopilotFixtures.Review(validOpinion, CopilotReviewVerdict.Agrees);

        // 2. Primary opinion with Reviewer role must be refused.
        CopilotOpinion wrongRoleOpinion = validOpinion with
        {
            Provenance = validOpinion.Provenance with { Role = CopilotRole.Reviewer }
        };
        Assert.Throws<CopilotRefusal>(() => state.AcceptCopilotOpinion(wrongRoleOpinion, validReview, context, Now));

        // 3. Review with whitespace-padded identical model/provider must be refused.
        CopilotReview sameModelReview = validReview with
        {
            Provenance = validReview.Provenance with
            {
                Provider = $" {validOpinion.Provenance.Provider} ",
                Model = $" {validOpinion.Provenance.Model} "
            }
        };
        Assert.Throws<CopilotRefusal>(() => state.AcceptCopilotOpinion(validOpinion, sameModelReview, context, Now));

        // 4. Primary provenance mismatch against configured seat must be refused.
        CopilotOpinion wrongPrimarySeat = validOpinion with
        {
            Provenance = validOpinion.Provenance with { Model = "unconfigured-model" }
        };
        CopilotReview reviewForWrongPrimary = validReview with { PrimaryModel = "unconfigured-model" };
        Assert.Throws<CopilotRefusal>(() => state.AcceptCopilotOpinion(wrongPrimarySeat, reviewForWrongPrimary, context, Now));

        // 5. Reviewer provenance mismatch against configured seat must be refused.
        CopilotReview wrongReviewerSeat = validReview with
        {
            Provenance = validReview.Provenance with { Model = "unconfigured-reviewer" }
        };
        Assert.Throws<CopilotRefusal>(() => state.AcceptCopilotOpinion(validOpinion, wrongReviewerSeat, context, Now));

        // 6. Valid pair succeeds.
        CopilotAcceptedOpinion accepted = state.AcceptCopilotOpinion(validOpinion, validReview, context, Now);
        Assert.Single(state.GetSnapshot().CopilotState.Accepted);
        Assert.Equal(validOpinion.SessionRevisionId, accepted.Opinion.SessionRevisionId);
    }

    [Fact]
    public void C13_AtomicGateRejectsStaleRevisionAndConfigChangeWhilePreservingHistory()
    {
        WizardSessionState state = NewProjectState();
        CopilotConfiguration reviewerConfig = CopilotFixtures.Configuration(CopilotMode.CopilotWithReviewer);
        state.SetCopilotConfiguration(reviewerConfig);

        // Accept one historical opinion on revision 1.
        CopilotContext rev1Context = CopilotEndpoints.BuildContext(state.GetSnapshot(), reviewerConfig.Mode);
        CopilotOpinion rev1Opinion = CopilotFixtures.Opinion(rev1Context);
        CopilotReview rev1Review = CopilotFixtures.Review(rev1Opinion, CopilotReviewVerdict.Agrees);
        state.AcceptCopilotOpinion(rev1Opinion, rev1Review, rev1Context, Now);
        Assert.Single(state.GetSnapshot().CopilotState.Accepted);

        // Mutate session (add a new round) so live revision changes -> rev1Context is now stale!
        state.AddRound(new RoundDocument("r2", "v1", 48_000, CaptureSource.Native, Now.AddMinutes(5)));
        CopilotRefusal staleRefusal = Assert.Throws<CopilotRefusal>(
            () => state.AcceptCopilotOpinion(rev1Opinion, rev1Review, rev1Context, Now.AddMinutes(6)));
        Assert.Equal(CopilotRefusal.StaleRevisionCode, staleRefusal.Code);

        // Build fresh context for revision 2, then switch mode to Offline before committing -> must be refused!
        CopilotContext rev2Context = CopilotEndpoints.BuildContext(state.GetSnapshot(), reviewerConfig.Mode);
        CopilotOpinion rev2Opinion = CopilotFixtures.Opinion(rev2Context);
        CopilotReview rev2Review = CopilotFixtures.Review(rev2Opinion, CopilotReviewVerdict.Agrees);
        state.SetCopilotConfiguration(CopilotConfiguration.Off);

        CopilotRefusal offlineRefusal = Assert.Throws<CopilotRefusal>(
            () => state.AcceptCopilotOpinion(rev2Opinion, rev2Review, rev2Context, Now.AddMinutes(7)));
        Assert.Equal(CopilotRefusal.OfflineModeCode, offlineRefusal.Code);

        // Historical opinion from revision 1 is preserved!
        Assert.Single(state.GetSnapshot().CopilotState.Accepted);
        Assert.Equal(rev1Context.SessionRevisionId, state.GetSnapshot().CopilotState.Accepted[0].Opinion.SessionRevisionId);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Wave3_CultureInvariance(string cultureName)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        CultureInfo originalUi = CultureInfo.CurrentUICulture;
        try
        {
            var culture = new CultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            C13_WhitespaceBypassAndRoleAndProvenanceMismatchesAreRefused();
            C13_AtomicGateRejectsStaleRevisionAndConfigChangeWhilePreservingHistory();
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            CultureInfo.CurrentUICulture = originalUi;
        }
    }

    private static WizardSessionState NewProjectState()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        return state;
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
