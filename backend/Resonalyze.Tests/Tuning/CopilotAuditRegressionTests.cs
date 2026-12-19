using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Copilot;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The regressions of the T27 audit. Each test fails if the defect it names comes back: the keychain store writing through
/// a terminal prompt instead of <c>security -i</c>, an unknown provider silently resolving to the offline engine, a
/// reviewer disputing evidence the context never carried, and a PEQ edit that leaves the session revision unchanged.
/// </summary>
public sealed class CopilotAuditRegressionTests
{
    [Fact]
    public void TheKeychainStoreWritesThroughInteractiveModeAndNeverThroughArgv()
    {
        using var tool = new FakeSecurityTool();
        var store = new KeychainCopilotSecretStore(tool.Path);
        const string secret = "sk com espaço \"aspas\" e\nquebra de linha";

        Assert.True(store.TryStore(CopilotProviders.OpenAiCompatibleId, secret, out string? error));
        Assert.Null(error);

        FakeSecurityTool.Invocation invocation = Assert.Single(tool.Invocations());

        // -i, so the tool reads its commands from stdin instead of prompting on /dev/tty.
        Assert.Equal(new[] { "-i" }, invocation.Arguments);

        // The secret is not in argv (and therefore never in `ps`); it travels as UTF-8 hexadecimal in -X, which is immune
        // to spaces, quotes and line breaks.
        string expectedHex = Convert.ToHexString(Encoding.UTF8.GetBytes(secret));
        Assert.DoesNotContain(invocation.Arguments, argument => argument.Contains(secret, StringComparison.Ordinal));
        Assert.DoesNotContain(secret, invocation.StandardInput, StringComparison.Ordinal);
        Assert.Equal(
            $"add-generic-password -U -s {KeychainCopilotSecretStore.ServiceName} " +
            $"-a {CopilotProviders.OpenAiCompatibleId} -X {expectedHex}\n",
            invocation.StandardInput);
    }

    [Fact]
    public void TheKeychainStoreRefusesAProviderIdThatCouldBreakTheCommandLine()
    {
        using var tool = new FakeSecurityTool();
        var store = new KeychainCopilotSecretStore(tool.Path);

        foreach (string providerId in new[] { "com espaco", "com\"aspas", "com'apostrofo", "com\nquebra", "com\\barra" })
        {
            Assert.False(KeychainCopilotSecretStore.IsSafeProviderId(providerId));
            Assert.False(store.TryStore(providerId, "chave", out string? error));
            Assert.NotNull(error);
            Assert.Contains("não pode conter", error, StringComparison.Ordinal);
        }

        // Nothing reached the tool: the refusal happens before a command is built.
        Assert.Empty(tool.Invocations());
    }

    [Fact]
    public void TheInteractiveCommandIsBuiltWithTheHexOfTheSecret()
    {
        string command = KeychainCopilotSecretStore.BuildInteractiveAddCommand("provedor", "abc");

        Assert.StartsWith("add-generic-password -U -s ", command, StringComparison.Ordinal);
        Assert.Contains("-X 616263\n", command, StringComparison.Ordinal);
        Assert.EndsWith("\n", command, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => KeychainCopilotSecretStore.BuildInteractiveAddCommand("com espaço", "abc"));
    }

    [Fact]
    public async Task AnUnknownProviderIsReportedAsFailedAndNeverAsReady()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);
        state.SetCopilotConfiguration(CopilotFixtures.Configuration(CopilotMode.Copilot));

        Results<JsonHttpResult<CopilotTestDto>, ProblemHttpResult> result = await CopilotEndpoints.Test(
            new CopilotTestRequest(CopilotRole.Primary, "nao-existe", "modelo-qualquer"),
            state,
            new CopilotProviderRegistry(),
            new InMemoryCopilotSecretStore());

        CopilotTestDto dto = Assert.IsType<JsonHttpResult<CopilotTestDto>>(result.Result).Value!;
        Assert.Equal(CopilotTestStatus.Failed, dto.Status);
        Assert.NotEqual(CopilotTestStatus.Ok, dto.Status);
        Assert.False(dto.HasCredential);
        Assert.Null(dto.LatencyMs);
        Assert.Contains("não é conhecido", dto.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRegistryDoesNotResolveAnUnknownProviderToTheOfflineEngine()
    {
        var registry = new CopilotProviderRegistry();

        Assert.True(registry.TryResolve(CopilotProviders.OfflineId, out ICopilotProvider? offline));
        Assert.Equal(CopilotProviders.OfflineId, offline!.ProviderId);

        Assert.False(registry.TryResolve("nao-existe", out ICopilotProvider? unknown));
        Assert.Null(unknown);
        Assert.False(registry.TryResolve(null, out _));
    }

    [Fact]
    public void ACopilotModeCannotSeatTheOfflineEngine()
    {
        var offlinePrimary = new CopilotConfiguration(
            CopilotMode.Copilot,
            CopilotSeat.Offline(CopilotRole.Primary));

        string? problem = offlinePrimary.FindProblem();
        Assert.NotNull(problem);
        Assert.Contains("desligado", problem, StringComparison.Ordinal);

        var offlineReviewer = new CopilotConfiguration(
            CopilotMode.CopilotWithReviewer,
            new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "principal-gpt"),
            CopilotSeat.Offline(CopilotRole.Reviewer));

        string? reviewerProblem = offlineReviewer.FindProblem();
        Assert.NotNull(reviewerProblem);
        Assert.Contains("desligado", reviewerProblem, StringComparison.Ordinal);

        // The offline mode itself keeps the offline seat: that is the whole point of it.
        Assert.Null(CopilotConfiguration.Off.FindProblem());
    }

    [Fact]
    public void TheConfigRouteRefusesACopilotModeOverTheOfflineProvider()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);

        Results<JsonHttpResult<CopilotConfigDto>, ProblemHttpResult> result = CopilotEndpoints.PutConfig(
            new CopilotConfigRequest(
                CopilotMode.Copilot,
                new CopilotSeatRequest(CopilotProviders.OfflineId, CopilotProviders.OfflineModel)),
            state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(CopilotEndpoints.InvalidCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Equal(CopilotMode.Offline, state.GetSnapshot().CopilotState.Configuration.Mode);
    }

    [Fact]
    public void AReviewDisputingEvidenceOutsideTheRecordedContextIsRefusedOnSave()
    {
        ProjectDocument project = CopilotFixtures.Project();
        CopilotContext context = CopilotContextBuilder.Build(project, CopilotMode.CopilotWithReviewer);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context);
        CopilotReview review = CopilotFixtures.Review(opinion, CopilotReviewVerdict.Disagrees) with
        {
            DisputedEvidenceIds = new[] { "perceptual.evidencia-que-nao-existe" }
        };

        var state = new CopilotProjectState(
            CopilotFixtures.Configuration(CopilotMode.CopilotWithReviewer),
            new[] { new CopilotAcceptedOpinion(opinion, review, Now, context.Evidence.Select(e => e.EvidenceId).ToArray()) });

        string? problem = ProjectIntegrity.FindProblem(project with { Copilot = state });

        Assert.NotNull(problem);
        Assert.Contains("perceptual.evidencia-que-nao-existe", problem, StringComparison.Ordinal);
        Assert.Contains("review", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void APeqEditChangesTheSessionRevision()
    {
        ProjectDocument project = CopilotFixtures.Project();
        string before = CopilotSessionRevision.Of(project);

        ProjectDocument edited = project with
        {
            ConfigVersions = new[]
            {
                WithBank(
                    CopilotFixtures.Version("v0", 0),
                    DeclaredPeqBank.Known(new[]
                    {
                        new DeclaredPeqSlot(1, PeqBandType.Peaking, 120.0, -4.0, 6.0, PeqQConvention.Rbj, false, "teste")
                    })),
                CopilotFixtures.Version("v1", 1)
            }
        };

        string after = CopilotSessionRevision.Of(edited);

        // The old revision is refused as stale: an opinion taken before the EQ edit cannot describe the session after it.
        Assert.NotEqual(before, after);
        CopilotContext stale = CopilotContextBuilder.Build(edited, CopilotMode.Copilot);
        CopilotOpinion opinion = CopilotFixtures.Opinion(stale) with { SessionRevisionId = before };
        CopilotRefusal refusal = Assert.IsType<CopilotRefusal>(CopilotOpinionValidator.FindProblem(opinion, stale));
        Assert.Equal(CopilotRefusal.StaleRevisionCode, refusal.Code);
    }

    [Fact]
    public void EveryBandOfTheBankEntersTheRevision()
    {
        ProjectDocument project = CopilotFixtures.Project();

        string frequency = RevisionWithSlot(project, new DeclaredPeqSlot(1, PeqBandType.Peaking, 120.0, -4.0, 6.0, PeqQConvention.Rbj, false, "teste"));
        string gain = RevisionWithSlot(project, new DeclaredPeqSlot(1, PeqBandType.Peaking, 120.0, -3.0, 6.0, PeqQConvention.Rbj, false, "teste"));
        string q = RevisionWithSlot(project, new DeclaredPeqSlot(1, PeqBandType.Peaking, 120.0, -4.0, 8.0, PeqQConvention.Rbj, false, "teste"));
        string bypass = RevisionWithSlot(project, new DeclaredPeqSlot(1, PeqBandType.Peaking, 120.0, -4.0, 6.0, PeqQConvention.Rbj, true, "teste"));

        var revisions = new HashSet<string>(StringComparer.Ordinal) { frequency, gain, q, bypass };
        Assert.Equal(4, revisions.Count);
    }

    [Fact]
    public void TheFilterFamilyAndSlopeChangeTheRevision()
    {
        ProjectDocument project = CopilotFixtures.Project();
        string none = CopilotSessionRevision.Of(project);
        string butterworth24 = CopilotSessionRevision.Of(WithHighPass(project, new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 80.0)));
        string linkwitz24 = CopilotSessionRevision.Of(WithHighPass(project, new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0)));
        string butterworth12 = CopilotSessionRevision.Of(WithHighPass(project, new FilterSetting(CrossoverFilterFamily.Butterworth, 12, 80.0)));

        var revisions = new HashSet<string>(StringComparer.Ordinal) { none, butterworth24, linkwitz24, butterworth12 };
        Assert.Equal(4, revisions.Count);
    }

    private static readonly DateTimeOffset Now = new(2026, 5, 5, 9, 0, 0, TimeSpan.Zero);

    private static ConfigVersion WithBank(ConfigVersion version, DeclaredPeqBank bank) => version with
    {
        Channels = new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, bank),
            new ChannelConfig("mb-l", 1.2, false, -0.5, null, null, null, null, true)
        }
    };

    private static string RevisionWithSlot(ProjectDocument project, DeclaredPeqSlot slot) =>
        CopilotSessionRevision.Of(project with
        {
            ConfigVersions = new[]
            {
                WithBank(CopilotFixtures.Version("v0", 0), DeclaredPeqBank.Known(new[] { slot })),
                CopilotFixtures.Version("v1", 1)
            }
        });

    private static ProjectDocument WithHighPass(ProjectDocument project, FilterSetting highPass) => project with
    {
        ConfigVersions = new[]
        {
            CopilotFixtures.Version("v0", 0) with
            {
                Channels = new[]
                {
                    new ChannelConfig("sub", 0.0, false, 0.0, highPass, null, null, null, true),
                    new ChannelConfig("mb-l", 1.2, false, -0.5, null, null, null, null, true)
                }
            },
            CopilotFixtures.Version("v1", 1)
        }
    };

    /// <summary>
    /// A stand-in for <c>/usr/bin/security</c>: a shell script that records its arguments and its standard input to files
    /// next to itself, so a test can assert what the store really invoked without touching the user's keychain.
    /// </summary>
    private sealed class FakeSecurityTool : IDisposable
    {
        private readonly string directory;
        private readonly string argumentsPath;
        private readonly string inputPath;

        public FakeSecurityTool()
        {
            directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "smarttune-fake-security-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            Path = System.IO.Path.Combine(directory, "security");
            argumentsPath = Path + ".args";
            inputPath = Path + ".stdin";

            // $@ keeps each argument on its own line; the stdin is copied verbatim.
            File.WriteAllText(
                Path,
                "#!/bin/sh\n" +
                $"for argument in \"$@\"; do printf '%s\\n' \"$argument\"; done > '{argumentsPath}'\n" +
                $"cat > '{inputPath}'\n" +
                "exit 0\n");
            File.SetUnixFileMode(
                Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        public string Path { get; }

        public IReadOnlyList<Invocation> Invocations()
        {
            if (!File.Exists(argumentsPath))
            {
                return Array.Empty<Invocation>();
            }

            string[] arguments = File.ReadAllText(argumentsPath)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries);
            string standardInput = File.Exists(inputPath) ? File.ReadAllText(inputPath) : string.Empty;
            return new[] { new Invocation(arguments, standardInput) };
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temp directory is not a test failure.
            }
        }

        public sealed record Invocation(IReadOnlyList<string> Arguments, string StandardInput);
    }
}
