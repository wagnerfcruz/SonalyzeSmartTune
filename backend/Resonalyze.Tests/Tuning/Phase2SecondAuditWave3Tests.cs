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
    // C12 — T27 — Positive route policy: only adapter-supported routes allowed;
    // reject unknown routes, 32-char alphanumeric path tokens, query, fragment,
    // userinfo & ambiguous paths without accessing vault, HTTP or inheriting default secret
    // =========================================================================

    [Fact]
    public async Task C12_PositiveRoutePolicyAcceptsSupportedRoutesAndSurvivesPersistenceRoundTrip()
    {
        string validHttpsV1 = Url("https", "provider.invalid", 443, "/v1/chat/completions");
        string validHttpsNoV1 = Url("https", "provider.invalid", 443, "/chat/completions");
        string validLoopbackIp = Url("http", "127.0.0.1", 11434, "/v1/chat/completions");
        string validLoopbackHost = Url("http", "localhost", 11434, "/chat/completions");

        // 1. Default implicit endpoint resolves to canonical OpenAI endpoint.
        Assert.True(CopilotEndpointPolicy.TryResolveEffectiveEndpoint(
            CopilotProviders.OpenAiCompatibleId, null, out Uri? defaultUri, out _));
        Assert.NotNull(defaultUri);
        Assert.Equal(CopilotEndpointPolicy.DefaultOpenAiEndpoint, defaultUri!.AbsoluteUri);

        // 2. Supported HTTPS and local loopback endpoints pass policy.
        string[] allowedEndpoints = { validHttpsV1, validHttpsNoV1, validLoopbackIp, validLoopbackHost };
        foreach (string endpoint in allowedEndpoints)
        {
            Assert.True(CopilotEndpointPolicy.TryResolveEffectiveEndpoint(
                CopilotProviders.OpenAiCompatibleId, endpoint, out Uri? resolved, out _));
            Assert.NotNull(resolved);
            Assert.True(CopilotEndpointPolicy.AllowedOpenAiCompatiblePaths.Contains(resolved!.AbsolutePath));

            // 3. Valid configurations survive save/reopen (ProjectSerializer round-trip).
            var config = new CopilotConfiguration(
                CopilotMode.Copilot,
                new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "m1", endpoint));
            Assert.Null(config.FindProblem());

            ProjectDocument doc = CopilotFixtures.Project() with
            {
                Copilot = new CopilotProjectState(config, Array.Empty<CopilotAcceptedOpinion>())
            };
            string json = ProjectSerializer.Serialize(doc);
            ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);
            Assert.Equal(ProjectLoadStatus.Loaded, loaded.Status);
            Assert.NotNull(loaded.Project);
            Assert.Equal(endpoint, loaded.Project!.CopilotState.Configuration.Primary.Endpoint);
        }

        // 4. Offline mode without endpoint continues valid.
        Assert.True(CopilotEndpointPolicy.TryResolveEffectiveEndpoint(
            CopilotProviders.OfflineId, null, out Uri? offlineUri, out _));
        Assert.Null(offlineUri);
        Assert.False(CopilotEndpointPolicy.TryResolveEffectiveEndpoint(
            CopilotProviders.OfflineId, validHttpsV1, out _, out _));

        // 5. ToSeatDto on valid endpoint returns canonical endpoint and checks only that origin's secret.
        var store = new InMemoryCopilotSecretStore();
        Assert.True(CopilotSecretStores.TryStoreForSeat(
            store, CopilotProviders.OpenAiCompatibleId, validHttpsNoV1, "fictional-valid-key", out _));
        CopilotSeatDto seatDto = CopilotEndpoints.ToSeatDto(
            new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "m1", validHttpsNoV1),
            store);
        Assert.Equal(validHttpsNoV1, seatDto.Endpoint);
        Assert.True(seatDto.HasCredential);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task C12_PositiveUrlPolicyRejectsUnauthorizedRoutesAndNeverTouchesVaultOrHttpOrLeaksMarker()
    {
        const string marker = "TEST123";
        const string opaqueToken32 = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
        const string defaultOriginSecret = "fictional-default-origin-secret-9999";
        string validHttps = Url("https", "provider.invalid", 443, "/v1/chat/completions");

        string urlWithUserInfo = Url("https", "provider.invalid", 443, "/v1/chat/completions", user: "admin", pass: marker);
        string urlWithApiKeyQuery = Url("https", "provider.invalid", 443, "/v1/chat/completions", query: $"api_key={marker}");
        string urlWithCustomQuery = Url("https", "provider.invalid", 443, "/v1/chat/completions", query: $"custom_param={marker}");
        string urlWithFragment = Url("https", "provider.invalid", 443, "/v1/chat/completions") + $"#{marker}";
        string urlWithUnknownRoute = Url("https", "provider.invalid", 443, "/v1/messages");
        string urlWithRootPath = Url("https", "provider.invalid", 443, "/");
        string urlWithOpaquePrefixSegment = Url("https", "provider.invalid", 443, $"/v1/{opaqueToken32}/chat/completions");
        string urlWithOpaqueSuffixSegment = Url("https", "provider.invalid", 443, $"/v1/chat/completions/{opaqueToken32}");
        string urlWithPercentEncoding = Url("https", "provider.invalid", 443, "/v1/%63hat/completions");
        string urlWithDotSegment = Url("https", "provider.invalid", 443, "/v1/x/../chat/completions");
        string urlWithDisallowedPathSegment = Url("https", "provider.invalid", 443, $"/v1/token/{marker}");
        string urlWithAssignmentInPath = Url("https", "provider.invalid", 443, $"/v1/chat/key={marker}");

        string[] forbiddenUrls =
        {
            urlWithUserInfo,
            urlWithApiKeyQuery,
            urlWithCustomQuery,
            urlWithFragment,
            urlWithUnknownRoute,
            urlWithRootPath,
            urlWithOpaquePrefixSegment,
            urlWithOpaqueSuffixSegment,
            urlWithPercentEncoding,
            urlWithDotSegment,
            urlWithDisallowedPathSegment,
            urlWithAssignmentInPath
        };

        // Pre-populate the default origin secret so we can prove invalid configs NEVER inherit it or access the vault.
        var backingStore = new InMemoryCopilotSecretStore();
        Assert.True(backingStore.TryStore(CopilotProviders.OpenAiCompatibleId, defaultOriginSecret, out _));
        Assert.True(CopilotSecretStores.TryStoreForSeat(
            backingStore, CopilotProviders.OpenAiCompatibleId, null, defaultOriginSecret, out _));

        int httpCalls = 0;
        using var handler = new StubHttpHandler((_, _) =>
        {
            httpCalls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}", Encoding.UTF8, "application/json")
            });
        });
        using var http = new HttpClient(handler);
        var registry = new CopilotProviderRegistry(http);
        var httpProvider = new HttpCopilotProvider(http);
        WizardSessionState state = NewProjectState();

        foreach (string badUrl in forbiddenUrls)
        {
            var spyStore = new SpySecretStore(backingStore);

            // 1. Domain validation rejects without echoing marker or 32-char token.
            var badSeat = new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "m1", badUrl);
            var badConfig = new CopilotConfiguration(CopilotMode.Copilot, badSeat);
            string? problem = badConfig.FindProblem();
            Assert.NotNull(problem);
            Assert.DoesNotContain(marker, problem, StringComparison.Ordinal);
            Assert.DoesNotContain(opaqueToken32, problem, StringComparison.Ordinal);

            // 2. PUT /api/copilot/config refused without echoing marker or token.
            var putProblem = Assert.IsType<ProblemHttpResult>(CopilotEndpoints.PutConfig(
                new CopilotConfigRequest(CopilotMode.Copilot,
                    new CopilotSeatRequest(CopilotProviders.OpenAiCompatibleId, "m1", badUrl)),
                state).Result);
            Assert.Equal(StatusCodes.Status400BadRequest, putProblem.StatusCode);
            Assert.DoesNotContain(marker, putProblem.ProblemDetails.Detail ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain(opaqueToken32, putProblem.ProblemDetails.Detail ?? string.Empty, StringComparison.Ordinal);

            // 3. POST /api/copilot/test refused without accessing vault or making any HTTP call.
            var testProblem = Assert.IsType<ProblemHttpResult>(
                (await CopilotEndpoints.Test(
                    new CopilotTestRequest(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "m1", badUrl),
                    state, registry, spyStore)).Result);
            Assert.Equal(StatusCodes.Status400BadRequest, testProblem.StatusCode);
            Assert.DoesNotContain(marker, testProblem.ProblemDetails.Detail ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain(opaqueToken32, testProblem.ProblemDetails.Detail ?? string.Empty, StringComparison.Ordinal);
            Assert.Equal(0, spyStore.AccessCount);
            Assert.Equal(0, httpCalls);

            // 4. Secret store read/check refuses invalid endpoint without touching underlying vault or inheriting default secret.
            Assert.Null(CopilotSecretStores.ReadForSeat(spyStore, CopilotProviders.OpenAiCompatibleId, badUrl));
            Assert.False(CopilotSecretStores.HasCredentialForSeat(spyStore, CopilotProviders.OpenAiCompatibleId, badUrl));
            Assert.Equal(0, spyStore.AccessCount);

            // 5. ToSeatDto on an invalid seat NEVER falls back to default origin credential, NEVER touches vault, and hides invalid URL.
            CopilotSeatDto invalidSeatDto = CopilotEndpoints.ToSeatDto(badSeat, spyStore);
            Assert.Null(invalidSeatDto.Endpoint);
            Assert.False(invalidSeatDto.HasCredential);
            Assert.Equal(0, spyStore.AccessCount);

            // 6. HttpCopilotProvider.TestAsync and AskAsync refuse directly without any HTTP call or secret leak.
            CopilotTestResult directTest = await httpProvider.TestAsync(badSeat, defaultOriginSecret);
            Assert.Equal(CopilotTestStatus.Failed, directTest.Status);
            Assert.False(directTest.HasCredential);
            Assert.DoesNotContain(marker, directTest.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(opaqueToken32, directTest.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(defaultOriginSecret, directTest.Message, StringComparison.Ordinal);

            CopilotRefusal directAsk = await Assert.ThrowsAsync<CopilotRefusal>(
                () => httpProvider.AskAsync(badSeat, "prompt", defaultOriginSecret));
            Assert.DoesNotContain(marker, directAsk.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(opaqueToken32, directAsk.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(defaultOriginSecret, directAsk.Message, StringComparison.Ordinal);
            Assert.Equal(0, httpCalls);

            // 7. Persistence serialization refused without echoing marker or token.
            ProjectDocument badDoc = CopilotFixtures.Project() with
            {
                Copilot = new CopilotProjectState(badConfig, Array.Empty<CopilotAcceptedOpinion>())
            };
            ArgumentException serError = Assert.Throws<ArgumentException>(() => ProjectSerializer.Serialize(badDoc));
            Assert.DoesNotContain(marker, serError.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(opaqueToken32, serError.Message, StringComparison.Ordinal);

            // 8. Persistence deserialization safely rejects tampered JSON without echoing marker or token.
            ProjectDocument validDoc = CopilotFixtures.Project() with
            {
                Copilot = new CopilotProjectState(
                    new CopilotConfiguration(
                        CopilotMode.Copilot,
                        new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "m1", validHttps)),
                    Array.Empty<CopilotAcceptedOpinion>())
            };
            string validJson = ProjectSerializer.Serialize(validDoc);
            Assert.DoesNotContain(marker, validJson, StringComparison.Ordinal);
            Assert.DoesNotContain(opaqueToken32, validJson, StringComparison.Ordinal);

            string tamperedJson = validJson.Replace(validHttps, badUrl, StringComparison.Ordinal);
            ProjectLoadResult loadResult = ProjectSerializer.Deserialize(tamperedJson);
            Assert.Equal(ProjectLoadStatus.Corrupt, loadResult.Status);
            Assert.DoesNotContain(marker, loadResult.Message ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain(opaqueToken32, loadResult.Message ?? string.Empty, StringComparison.Ordinal);

            // 9. GET /api/copilot/config DTO never exposes marker or token.
            CopilotConfigDto configDto = Assert.IsType<JsonHttpResult<CopilotConfigDto>>(
                CopilotEndpoints.GetConfig(state, spyStore)).Value!;
            Assert.DoesNotContain(marker, configDto.Primary.Endpoint ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain(opaqueToken32, configDto.Primary.Endpoint ?? string.Empty, StringComparison.Ordinal);
        }
    }

    // =========================================================================
    // C13 — T27 — Normalization, roles, provenance, origin invalidation & atomic gate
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
    public void C13_ChangingOriginPortPathReviewerModelOrProviderInvalidatesOpinion()
    {
        string epA = Url("https", "a.invalid", 443, "/v1/chat/completions");
        string epBHost = Url("https", "b.invalid", 443, "/v1/chat/completions");
        string epAPort = Url("https", "a.invalid", 8443, "/v1/chat/completions");
        string epAPath = Url("https", "a.invalid", 443, "/chat/completions");
        string epRevA = Url("https", "rev-a.invalid", 443, "/v1/chat/completions");
        string epRevB = Url("https", "rev-b.invalid", 443, "/v1/chat/completions");

        CopilotConfiguration configA = new(
            CopilotMode.CopilotWithReviewer,
            new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "principal-gpt", epA),
            new CopilotSeat(CopilotRole.Reviewer, CopilotProviders.OpenAiCompatibleId, "revisor-gpt", epRevA));

        CopilotConfiguration[] mutatedConfigs =
        {
            // Host change only.
            configA with { Primary = configA.Primary with { Endpoint = epBHost } },
            // Port change only.
            configA with { Primary = configA.Primary with { Endpoint = epAPort } },
            // Legitimate authorized path change (/v1/chat/completions -> /chat/completions).
            configA with { Primary = configA.Primary with { Endpoint = epAPath } },
            // Reviewer endpoint change only.
            configA with { Reviewer = configA.Reviewer! with { Endpoint = epRevB } },
            // Model change only.
            configA with { Primary = configA.Primary with { Model = "principal-gpt-v2" } },
            // Provider change only.
            configA with { Primary = configA.Primary with { ProviderId = "custom-compatible" } }
        };

        foreach (CopilotConfiguration nextConfig in mutatedConfigs)
        {
            WizardSessionState state = NewProjectState();
            state.SetCopilotConfiguration(configA);
            CopilotContext ctxA = CopilotEndpoints.BuildContext(state.GetSnapshot(), configA.Mode);
            CopilotOpinion opinionA = CopilotFixtures.Opinion(ctxA);
            CopilotReview reviewA = CopilotFixtures.Review(opinionA, CopilotReviewVerdict.Agrees);

            // Switch configuration before committing opinionA.
            state.SetCopilotConfiguration(nextConfig);

            CopilotRefusal refusal = Assert.Throws<CopilotRefusal>(
                () => state.AcceptCopilotOpinion(opinionA, reviewA, ctxA, Now));
            Assert.Equal(CopilotRefusal.StaleRevisionCode, refusal.Code);
            Assert.Equal(StatusCodes.Status409Conflict, refusal.StatusCode);
            Assert.Empty(state.GetSnapshot().CopilotState.Accepted);
        }
    }

    [Fact]
    public async Task C13_NormalizedEquivalentAndDefaultExplicitEndpointsProduceSameRevisionAndSameEffectiveHttpTarget()
    {
        WizardSessionState state = NewProjectState();
        // Implicit default endpoint (null) for openai-compatible.
        var implicitSeat = new CopilotSeat(
            CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "principal-gpt", Endpoint: null);
        var implicitDefault = new CopilotConfiguration(CopilotMode.Copilot, implicitSeat);
        state.SetCopilotConfiguration(implicitDefault);

        CopilotContext ctxImplicit = CopilotEndpoints.BuildContext(state.GetSnapshot(), implicitDefault.Mode);
        CopilotOpinion opinion = CopilotFixtures.Opinion(ctxImplicit);

        // Explicit equivalent endpoint with uppercase host, explicit default port 443, trailing slash and outer whitespace.
        var defaultUri = new Uri(CopilotEndpointPolicy.DefaultOpenAiEndpoint);
        string explicitDefaultEndpoint =
            $" {Url(defaultUri.Scheme, defaultUri.Host.ToUpperInvariant(), defaultUri.Port, defaultUri.AbsolutePath + "/")} ";
        var explicitSeat = new CopilotSeat(
            CopilotRole.Primary,
            $" {CopilotProviders.OpenAiCompatibleId.ToUpperInvariant()} ",
            " principal-gpt ",
            explicitDefaultEndpoint);
        var explicitEquivalent = new CopilotConfiguration(CopilotMode.Copilot, explicitSeat);
        state.SetCopilotConfiguration(explicitEquivalent);

        CopilotContext ctxExplicit = CopilotEndpoints.BuildContext(state.GetSnapshot(), explicitEquivalent.Mode);
        Assert.Equal(ctxImplicit.SessionRevisionId, ctxExplicit.SessionRevisionId);

        // Verify via simulated HttpMessageHandler that BOTH TestAsync and AskAsync send the EXACT same effective RequestUri
        // (scheme, host, port, AbsolutePath — with trailing slash stripped) for implicit and explicit equivalent seats!
        var observedUris = new List<Uri>();
        using var handler = new StubHttpHandler((req, _) =>
        {
            Assert.NotNull(req.RequestUri);
            observedUris.Add(req.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}", Encoding.UTF8, "application/json")
            });
        });
        using var http = new HttpClient(handler);
        var provider = new HttpCopilotProvider(http);

        CopilotTestResult testImplicit = await provider.TestAsync(implicitSeat, "fictional-key");
        CopilotTestResult testExplicit = await provider.TestAsync(explicitSeat, "fictional-key");
        await provider.AskAsync(implicitSeat, "prompt", "fictional-key");
        await provider.AskAsync(explicitSeat, "prompt", "fictional-key");

        Assert.Equal(CopilotTestStatus.Ok, testImplicit.Status);
        Assert.Equal(CopilotTestStatus.Ok, testExplicit.Status);
        Assert.Equal(4, observedUris.Count);
        foreach (Uri observed in observedUris)
        {
            Assert.Equal(defaultUri.Scheme, observed.Scheme);
            Assert.Equal(defaultUri.IdnHost, observed.IdnHost);
            Assert.Equal(defaultUri.Port, observed.Port);
            Assert.Equal("/v1/chat/completions", observed.AbsolutePath);
        }

        // Opinion created on implicit default is accepted on normalized equivalent configuration.
        CopilotAcceptedOpinion accepted = state.AcceptCopilotOpinion(opinion, review: null, ctxImplicit, Now);
        Assert.Equal(ctxImplicit.SessionRevisionId, accepted.Opinion.SessionRevisionId);
        Assert.Single(state.GetSnapshot().CopilotState.Accepted);

        // Recording an opinion does NOT change the session revision (no circular invalidation).
        CopilotContext ctxAfterAccept = CopilotEndpoints.BuildContext(state.GetSnapshot(), explicitEquivalent.Mode);
        Assert.Equal(ctxImplicit.SessionRevisionId, ctxAfterAccept.SessionRevisionId);
    }

    [Theory]
    [InlineData("https", "provider.invalid", 443, "/v1/chat/completions", "https", "PROVIDER.INVALID", 443, "/v1/chat/completions/", true)]
    [InlineData("https", "provider.invalid", 443, "/chat/completions", "https", "provider.invalid", 443, "/chat/completions/", true)]
    [InlineData("http", "127.0.0.1", 11434, "/v1/chat/completions", "http", "127.0.0.1", 11434, "/v1/chat/completions/", true)]
    [InlineData("https", "provider.invalid", 443, "/v1/chat/completions", "https", "provider.invalid", 443, "/chat/completions", false)]
    [InlineData("https", "provider-a.invalid", 443, "/v1/chat/completions", "https", "provider-b.invalid", 443, "/v1/chat/completions", false)]
    [InlineData("https", "provider.invalid", 443, "/v1/chat/completions", "https", "provider.invalid", 8443, "/v1/chat/completions", false)]
    public async Task C13_Invariant_EqualRevisionImpliesIdenticalEffectiveHttpTargetAndDifferentTargetChangesRevision(
        string schemeA, string hostA, int portA, string pathA,
        string schemeB, string hostB, int portB, string pathB,
        bool expectedEquivalent)
    {
        string endpointA = Url(schemeA, hostA, portA, pathA);
        string endpointB = Url(schemeB, hostB, portB, pathB);

        var seatA = new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "principal-gpt", endpointA);
        var seatB = new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "principal-gpt", endpointB);
        var configA = new CopilotConfiguration(CopilotMode.Copilot, seatA);
        var configB = new CopilotConfiguration(CopilotMode.Copilot, seatB);

        WizardSessionState state = NewProjectState();
        state.SetCopilotConfiguration(configA);
        CopilotContext ctxA = CopilotEndpoints.BuildContext(state.GetSnapshot(), configA.Mode);
        CopilotOpinion opinionA = CopilotFixtures.Opinion(ctxA);

        state.SetCopilotConfiguration(configB);
        CopilotContext ctxB = CopilotEndpoints.BuildContext(state.GetSnapshot(), configB.Mode);

        // Observe actual HttpRequestMessage.RequestUri emitted by both TestAsync and AskAsync for A and B.
        var urisA = new List<Uri>();
        var urisB = new List<Uri>();
        using var handlerA = new StubHttpHandler((req, _) =>
        {
            urisA.Add(req.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}", Encoding.UTF8, "application/json")
            });
        });
        using var handlerB = new StubHttpHandler((req, _) =>
        {
            urisB.Add(req.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}", Encoding.UTF8, "application/json")
            });
        });
        using var httpA = new HttpClient(handlerA);
        using var httpB = new HttpClient(handlerB);
        var providerA = new HttpCopilotProvider(httpA);
        var providerB = new HttpCopilotProvider(httpB);

        await providerA.TestAsync(seatA, "fictional-key");
        await providerA.AskAsync(seatA, "prompt", "fictional-key");
        await providerB.TestAsync(seatB, "fictional-key");
        await providerB.AskAsync(seatB, "prompt", "fictional-key");

        Assert.Equal(2, urisA.Count);
        Assert.Equal(2, urisB.Count);
        Assert.Equal(urisA[0].AbsoluteUri, urisA[1].AbsoluteUri);
        Assert.Equal(urisB[0].AbsoluteUri, urisB[1].AbsoluteUri);

        bool sameEffectiveTarget =
            string.Equals(urisA[0].Scheme, urisB[0].Scheme, StringComparison.Ordinal) &&
            string.Equals(urisA[0].IdnHost, urisB[0].IdnHost, StringComparison.Ordinal) &&
            urisA[0].Port == urisB[0].Port &&
            string.Equals(urisA[0].AbsolutePath, urisB[0].AbsolutePath, StringComparison.Ordinal);

        bool sameRevision = string.Equals(ctxA.SessionRevisionId, ctxB.SessionRevisionId, StringComparison.Ordinal);

        // Mandatory invariant: RevisionId(A) == RevisionId(B) <=> EffectiveHttpTarget(A) == EffectiveHttpTarget(B).
        Assert.Equal(expectedEquivalent, sameRevision);
        Assert.Equal(sameRevision, sameEffectiveTarget);

        if (expectedEquivalent)
        {
            CopilotAcceptedOpinion accepted = state.AcceptCopilotOpinion(opinionA, review: null, ctxA, Now);
            Assert.Equal(ctxA.SessionRevisionId, accepted.Opinion.SessionRevisionId);
        }
        else
        {
            CopilotRefusal refusal = Assert.Throws<CopilotRefusal>(
                () => state.AcceptCopilotOpinion(opinionA, review: null, ctxA, Now));
            Assert.Equal(CopilotRefusal.StaleRevisionCode, refusal.Code);
            Assert.Equal(StatusCodes.Status409Conflict, refusal.StatusCode);
        }
    }

    [Fact]
    public async Task C13_AtomicGateRejectsStaleRevisionConfigChangeAndConcurrentOriginSwapWhilePreservingHistory()
    {
        const string secret = "sk-fictional-never-in-revision-9999";
        var store = new InMemoryCopilotSecretStore();
        string epA = Url("https", "a.invalid", 443, "/v1/chat/completions");
        string epB = Url("https", "b.invalid", 443, "/v1/chat/completions");
        Assert.True(CopilotSecretStores.TryStoreForSeat(store, CopilotProviders.OpenAiCompatibleId, epA, secret, out _));

        WizardSessionState state = NewProjectState();
        var configA = new CopilotConfiguration(
            CopilotMode.CopilotWithReviewer,
            new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "principal-gpt", epA),
            new CopilotSeat(CopilotRole.Reviewer, "anthropic-compatible", "revisor-gpt"));
        state.SetCopilotConfiguration(configA);

        // Accept one historical opinion on revision 1 (config A).
        CopilotContext rev1Context = CopilotEndpoints.BuildContext(state.GetSnapshot(), configA.Mode);
        Assert.DoesNotContain(secret, rev1Context.SessionRevisionId, StringComparison.Ordinal);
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
        CopilotContext rev2Context = CopilotEndpoints.BuildContext(state.GetSnapshot(), configA.Mode);
        CopilotOpinion rev2Opinion = CopilotFixtures.Opinion(rev2Context);
        CopilotReview rev2Review = CopilotFixtures.Review(rev2Opinion, CopilotReviewVerdict.Agrees);
        state.SetCopilotConfiguration(CopilotConfiguration.Off);

        CopilotRefusal offlineRefusal = Assert.Throws<CopilotRefusal>(
            () => state.AcceptCopilotOpinion(rev2Opinion, rev2Review, rev2Context, Now.AddMinutes(7)));
        Assert.Equal(CopilotRefusal.OfflineModeCode, offlineRefusal.Code);

        // Concurrent origin swap A -> B vs commit of opinion prepared on A.
        state.SetCopilotConfiguration(configA);
        CopilotContext rev3Context = CopilotEndpoints.BuildContext(state.GetSnapshot(), configA.Mode);
        CopilotOpinion rev3Opinion = CopilotFixtures.Opinion(rev3Context);
        CopilotReview rev3Review = CopilotFixtures.Review(rev3Opinion, CopilotReviewVerdict.Agrees);
        CopilotConfiguration configB = configA with { Primary = configA.Primary with { Endpoint = epB } };

        using var barrier = new Barrier(2);
        Task swap = Task.Run(() =>
        {
            barrier.SignalAndWait();
            state.SetCopilotConfiguration(configB);
        });
        Task<bool> commit = Task.Run(() =>
        {
            barrier.SignalAndWait();
            try
            {
                state.AcceptCopilotOpinion(rev3Opinion, rev3Review, rev3Context, Now.AddMinutes(8));
                return true;
            }
            catch (CopilotRefusal refusal) when (refusal.Code == CopilotRefusal.StaleRevisionCode)
            {
                return false;
            }
        });
        await Task.WhenAll(swap, commit);

        // After swap to B, if commit ran after swap it was refused; historical opinion from revision 1 is preserved,
        // and no secret ever appears in project serialization.
        Assert.Contains(state.GetSnapshot().CopilotState.Accepted,
            entry => entry.Opinion.SessionRevisionId == rev1Context.SessionRevisionId);
        string serialized = ProjectSerializer.Serialize(state.BuildProjectDocument("copiloto-c13", nowUtc: Now));
        Assert.DoesNotContain(secret, serialized, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public async Task Wave3_CultureInvariance(string cultureName)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        CultureInfo originalUi = CultureInfo.CurrentUICulture;
        try
        {
            var culture = new CultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            await C12_PositiveRoutePolicyAcceptsSupportedRoutesAndSurvivesPersistenceRoundTrip();
            await C12_PositiveUrlPolicyRejectsUnauthorizedRoutesAndNeverTouchesVaultOrHttpOrLeaksMarker();
            C13_WhitespaceBypassAndRoleAndProvenanceMismatchesAreRefused();
            C13_ChangingOriginPortPathReviewerModelOrProviderInvalidatesOpinion();
            await C13_NormalizedEquivalentAndDefaultExplicitEndpointsProduceSameRevisionAndSameEffectiveHttpTarget();
            await C13_AtomicGateRejectsStaleRevisionConfigChangeAndConcurrentOriginSwapWhilePreservingHistory();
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

    private sealed class SpySecretStore(ICopilotSecretStore inner) : ICopilotSecretStore
    {
        public int AccessCount { get; private set; }

        public bool TryStore(string providerId, string? secret, out string? error)
        {
            AccessCount++;
            return inner.TryStore(providerId, secret, out error);
        }

        public string? Read(string providerId)
        {
            AccessCount++;
            return inner.Read(providerId);
        }

        public bool HasCredential(string providerId)
        {
            AccessCount++;
            return inner.HasCredential(providerId);
        }

        public bool Remove(string providerId)
        {
            AccessCount++;
            return inner.Remove(providerId);
        }
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
