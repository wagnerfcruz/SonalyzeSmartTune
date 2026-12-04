using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Synthetic;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtask 12.4 (Req. 16.5, 16.9): the <c>POST /api/wizard/solve</c> route — its boundaries, its intent validation, the
/// blockers it reports, and the shape of the answer. The handler is static, so the tests call it without a server; a
/// one-pair bass budget keeps the run viable and the production default is the planner's own.
/// </summary>
public sealed class WizardSolveEndpointTests
{
    // ---------------------------------------------------------------------------------------------------------------
    // Request validation — every one of these is a 400 ProblemDetails with its own code, before any solve runs.
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void WithNoRoundTheRouteRefuses()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        var result = WizardEndpoints.Solve(new SolveRequest(), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Equal(WizardEndpoints.SolveNoRoundCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void ARoundThatDoesNotExistIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(new SolveRequest(RoundId: "no-such-round"), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.SolveNoRoundCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AnExistingPresetWithoutItsVersionIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(
            new SolveRequest(Intent: PresetIntent.ExistingPreset, PresetConfigVersionId: null), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.SolveMissingPresetVersionCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AnUnknownPresetVersionIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(
            new SolveRequest(Intent: PresetIntent.ExistingPreset, PresetConfigVersionId: "v99"), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.SolveUnknownPresetVersionCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void ANegativeBassBudgetIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(new SolveRequest(BassPairs: -1), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.SolveNoBassEvaluationCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AZeroBassBudgetIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(new SolveRequest(BassPairs: 0), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.SolveNoBassEvaluationCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AZeroTopNIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(new SolveRequest(TopN: 0), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal("SOLVE_INVALID_TOP_N", problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AnUnknownVariantIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(new SolveRequest(VariantId: "no-such-variant"), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal("SOLVE_UNKNOWN_VARIANT", problem.ProblemDetails.Extensions["codigo"]);
    }

    /// <summary>
    /// A new tuning clears the preset reference: an intent that names a version anyway never leaks it into the answer
    /// (Req. 16.9). The route resolves the version only for <see cref="PresetIntent.ExistingPreset"/>.
    /// </summary>
    [Fact]
    public void ANewTuningIgnoresAndClearsAPresetVersion()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(
            new SolveRequest(Intent: PresetIntent.NewTuning, PresetConfigVersionId: "v0", BassPairs: 1), state);

        JsonHttpResult<SolveDto> success = Assert.IsType<JsonHttpResult<SolveDto>>(result.Result);
        Assert.Equal("NewTuning", success.Value!.Intent);
        Assert.Null(success.Value.PresetConfigVersionId);
        Assert.Equal("v0", success.Value.RoundConfigVersionId);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The blockers a capture can raise — each one is reported through the answer's Blocking list, never as a crash.
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AMinimumPhaseCaptureBlocksTheRound()
    {
        SolveDto dto = SolveWith(captures => captures.Select(capture =>
            capture.ChannelId == "mb-l" && capture.PointId == "p5"
                ? capture with { IsMinimumPhase = true }
                : capture));

        Assert.Equal("Blocked", dto.Status);
        Assert.Contains(dto.Blocking, issue => issue.Code == "MINIMUM_PHASE" && issue.ChannelId == "mb-l");
    }

    [Fact]
    public void AnMmmQuantityBlocksTheRound()
    {
        SolveDto dto = SolveWith(captures => captures.Select(capture =>
            capture.ChannelId == "mid-r" && capture.PointId == "p5"
                ? capture with { Quantity = "MMM" }
                : capture));

        Assert.Equal("Blocked", dto.Status);
        Assert.Contains(dto.Blocking, issue => issue.Code == "MMM" && issue.ChannelId == "mid-r");
    }

    [Fact]
    public void ACaptureWithoutItsLoopbackBlocksTheRound()
    {
        SolveDto dto = SolveWith(captures => captures.Select(capture =>
            capture.ChannelId == "tw-r" && capture.PointId == "p5"
                ? capture with { HasLoopbackReference = false }
                : capture));

        Assert.Equal("Blocked", dto.Status);
        Assert.Contains(dto.Blocking, issue => issue.Code == "LOOPBACK" && issue.ChannelId == "tw-r");
    }

    [Fact]
    public void AnUndeclaredPeqBankBlocksTheRound()
    {
        // The round's v0 is declared with confirmed-empty banks; a capture whose residual chain reads the bank as unknown
        // cannot be certified, so the round is blocked before any solve (Req. 11.11).
        SolveDto dto = SolveWith(
            captures => captures,
            declarePeq: (_) => DeclaredPeqBank.Unknown);

        Assert.Equal("Blocked", dto.Status);
        Assert.Contains(dto.Blocking, issue => issue.Code == "PEQ_UNKNOWN");
    }

    [Fact]
    public void AnUnverifiedRotationLawBlocksTheRound()
    {
        // A rotation declared on the round's v0 demands the profile's own VERIFIED law. The STEG's catalog profile states no
        // verified rotation law, so the capture cannot be de-chained and the round is blocked (Req. 11.12).
        SolveDto dto = SolveWith(
            captures => captures,
            configureChannel: (channelId, channel) => channelId == "mid-l"
                ? channel with { RotationDegrees = 90.0 }
                : channel);

        Assert.Equal("Blocked", dto.Status);
        Assert.Contains(dto.Blocking, issue => issue.Code is "ROTATION_UNVERIFIED" or "ROTATION_REVISION_MISMATCH");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The answer's shape on a car that solves.
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ASolvedRoundEchoesItsIntentAndBothVersions()
    {
        WizardSessionState state = Baseline();

        // A one-pair bass budget keeps the endpoint's real path cheap; the request's own budget is what the route honours.
        var result = WizardEndpoints.Solve(
            new SolveRequest(Intent: PresetIntent.NewTuning, IncludeRearFill: true, BassPairs: 1), state);

        JsonHttpResult<SolveDto> success = Assert.IsType<JsonHttpResult<SolveDto>>(result.Result);
        SolveDto dto = success.Value!;

        Assert.Equal("NewTuning", dto.Intent);
        Assert.Null(dto.PresetConfigVersionId);

        // The round's raw version is carried separately from the intent (Req. 16.9).
        Assert.Equal("v0", dto.RoundConfigVersionId);
        Assert.Equal("v0", dto.BaseConfigVersionId);
        Assert.Equal("Solved", dto.Status);
        Assert.False(string.IsNullOrWhiteSpace(dto.SolutionId));
        Assert.False(string.IsNullOrWhiteSpace(dto.DecisionLog));

        Assert.NotEmpty(dto.Presets);
        foreach (SheetRowDto row in dto.Presets[0].Sheet)
        {
            Assert.InRange(row.DelayMs, 0.0, 20.0 + 1e-9);
        }

        // The prediction groups come through the API's own envelope.
        Assert.NotNull(dto.PredictionGroups);
        Assert.Contains("System", dto.PredictionGroups!.Keys);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The fixture
    // ---------------------------------------------------------------------------------------------------------------

    private static SolveDto SolveWith(
        Func<IReadOnlyList<CaptureDocument>, IEnumerable<CaptureDocument>> mutate,
        Func<string, DeclaredPeqBank>? declarePeq = null,
        Func<string, ChannelConfig, ChannelConfig>? configureChannel = null)
    {
        WizardSessionState state = Baseline(mutate, declarePeq, configureChannel);
        var result = WizardEndpoints.Solve(new SolveRequest(BassPairs: 1, TopN: 1), state);
        JsonHttpResult<SolveDto> success = Assert.IsType<JsonHttpResult<SolveDto>>(result.Result);
        return success.Value!;
    }

    private static WizardSessionState Baseline(
        Func<IReadOnlyList<CaptureDocument>, IEnumerable<CaptureDocument>>? mutate = null,
        Func<string, DeclaredPeqBank>? declarePeq = null,
        Func<string, ChannelConfig, ChannelConfig>? configureChannel = null)
    {
        IReadOnlyList<CaptureDocument> documents = TrunkCarDocuments();
        if (mutate is not null)
        {
            documents = Array.AsReadOnly(mutate(documents).ToArray());
        }

        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Document(documents, declarePeq, configureChannel));
        return state;
    }

    // The user's synthetic car as project documents, exactly as the wizard's own fixture builds it.
    private static IReadOnlyList<CaptureDocument> TrunkCarDocuments() =>
        WizardSolveProject.Captures(StegTrunkCarFactory.DefaultSeed, includePassenger: false);

    private static ProjectDocument Document(
        IReadOnlyList<CaptureDocument> captures,
        Func<string, DeclaredPeqBank>? declarePeq,
        Func<string, ChannelConfig, ChannelConfig>? configureChannel)
    {
        var channels = captures
            .Select(capture => capture.ChannelId)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .Select((id, index) => new ChannelSetup(
                id,
                id,
                index + 1,
                ResolveRole(id),
                ResolveSide(id),
                95.0))
            .ToArray();

        var configs = channels
            .Select(channel =>
            {
                var config = new ChannelConfig(
                    channel.ChannelId, 0, false, 0, null, null, null, null, true,
                    declarePeq?.Invoke(channel.ChannelId) ?? DeclaredPeqBank.ConfirmedEmpty);
                return configureChannel?.Invoke(channel.ChannelId, config) ?? config;
            })
            .ToArray();

        var car = new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(channels));

        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null, Array.AsReadOnly(configs));
        var round = new RoundDocument(
            WizardSolveFixture.RoundId, "v0", 48_000, CaptureSource.Synthetic, DateTimeOffset.UtcNow);

        return new ProjectDocument(
            ProjectDocument.CurrentFormatVersion,
            "solve-endpoint",
            "Solve do endpoint",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            car,
            ProjectMapper.ToProfileState(DeviceProfile.FromPreset("steg-ss-dsp12")),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[] { version }),
            Rounds: Array.AsReadOnly(new[] { round }),
            Captures: Array.AsReadOnly(captures.ToArray()),
            Variants: Array.Empty<VariantDocument>());
    }

    private static ChannelRole ResolveRole(string channelId) => channelId switch
    {
        "sub" => ChannelRole.Subwoofer,
        "mb-l" or "mb-r" => ChannelRole.Midbass,
        "mid-l" or "mid-r" => ChannelRole.Midrange,
        "tw-l" or "tw-r" => ChannelRole.Tweeter,
        _ => ChannelRole.Rear
    };

    private static ChannelSide ResolveSide(string channelId) => channelId switch
    {
        "sub" => ChannelSide.Mono,
        _ when channelId.EndsWith("-l", StringComparison.Ordinal) => ChannelSide.Left,
        _ => ChannelSide.Right
    };
}