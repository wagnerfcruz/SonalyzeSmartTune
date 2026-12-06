using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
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
    /// A subwoofer adjustment that is not a number is refused before any engine runs (Req. 18.6): the level planner would
    /// throw on it, so the route answers a 400 ProblemDetails in Portuguese instead of a 500.
    /// </summary>
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ANonFiniteSubAdjustmentIsRefused(double adjust)
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(new SolveRequest(SubAdjustDb: adjust), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Equal(WizardEndpoints.SolveInvalidSubAdjustCode, problem.ProblemDetails.Extensions["codigo"]);
        Assert.False(string.IsNullOrWhiteSpace(problem.ProblemDetails.Detail));
        Assert.Contains("ajuste do sub", problem.ProblemDetails.Detail!, StringComparison.OrdinalIgnoreCase);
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

    [Fact]
    public void AnUnrealizableLeftRightOffsetIsRefusedAsInfeasible()
    {
        // The car's left and right midbasses sit 0.45 m and 1.19 m from the driver's head, so their arrivals differ by about
        // 2.15 ms. A device whose ENTIRE delay range is 1 ms cannot express that difference at all: no (delay_L, delay_R)
        // exists inside [0, 1 ms], so the planner must withhold the offset and say so (Req. 15.6) rather than publishing a
        // number the sheet could never dial.
        DeviceProfile narrow = DeviceProfile.FromPreset("steg-ss-dsp12")
            .WithUserValue(DeviceFactKeys.MaxDelayMs, 1.0);

        SolveDto dto = SolveWith(captures => captures, profile: narrow);

        Assert.Equal("Infeasible", dto.Status);
        Assert.Contains(dto.Warnings, warning => warning.Code == "OFFSET_INFEASIBLE");
        Assert.Empty(dto.Presets);
    }

    [Fact]
    public void ANegativeCandidateCountIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(new SolveRequest(TopN: -1), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Equal("SOLVE_INVALID_TOP_N", problem.ProblemDetails.Extensions["codigo"]);
        Assert.False(string.IsNullOrWhiteSpace(problem.ProblemDetails.Detail));
    }

    [Fact]
    public void ACaptureRotationUnderARevisionMismatchBlocksTheRound()
    {
        // The profile states a VERIFIED rotation law, so the missing-law refusal cannot be what fires: the capture names a
        // DIFFERENT revision of that law, which is the mismatch the requirement is about (Req. 11.12, 12.7). A test that
        // left the law unverified would pass on ROTATION_UNVERIFIED without ever reaching the revision check.
        DeviceProfile withLaw = DeviceProfile.FromPreset("steg-ss-dsp12").WithFingerprint(
            Resonalyze.Tuning.Profiles.DeviceFactKeys.RotationLaw,
            new Resonalyze.Tuning.Fingerprint.HelixLaw().Fact,
            new Resonalyze.Tuning.Profiles.FitError(0.1, 0.2, 0.3, 0.4));
        Assert.True(withLaw.CanProposeRotation);

        // A revision that is NOT the profile's own — named explicitly so the test cannot drift with the law's spelling.
        string stale = "Verified:Constant:ap2:q0.7:crossover";
        Assert.NotEqual(
            Resonalyze.Tuning.Fingerprint.PhaseRotationLaws.RevisionOf(withLaw), stale);

        SolveDto dto = SolveWith(
            captures => captures.Select(capture => capture.ChannelId == "mid-l" && capture.PointId == "p5"
                ? capture with
                {
                    Processing = new CaptureProcessing(
                        Array.Empty<string>(), 48_000, "perfil", RotationLawRevision: stale)
                }
                : capture),
            configureChannel: (channelId, channel) => channelId == "mid-l"
                ? channel with { RotationDegrees = 90.0 }
                : channel,
            profile: withLaw);

        Assert.Equal("Blocked", dto.Status);
        Assert.Contains(dto.Blocking, issue =>
            issue.Code == "ROTATION_REVISION_MISMATCH" && issue.ChannelId == "mid-l");
        Assert.Empty(dto.Presets);
    }

    [Fact]
    public void AVariantIsUsedAsTheSolutionsBaseAndItsIdIsCarried()
    {
        // A variant that exists in the project: the route resolves it BEFORE solving and the answer names it, with the
        // variant's own base version standing in for the intent's. The round is blocked on purpose — the minimum-phase
        // capture below stops the solve at the gate — because what is under test is the VARIANT RESOLUTION, which happens
        // entirely before any engine runs. A test that needed a solved nine-point car to check a name would pay minutes for
        // an assertion that this one makes in milliseconds, and would conflate the two.
        const string variantId = "var-1";
        WizardSessionState state = Baseline(
            captures => captures.Select(capture => capture.ChannelId == "mb-l" && capture.PointId == "p5"
                ? capture with { IsMinimumPhase = true }
                : capture),
            variants: new[] { variantId });

        var result = WizardEndpoints.Solve(
            new SolveRequest(BassPairs: 1, TopN: 1, VariantId: variantId), state);

        JsonHttpResult<SolveDto> success = Assert.IsType<JsonHttpResult<SolveDto>>(result.Result);
        SolveDto dto = success.Value!;
        Assert.Equal("Blocked", dto.Status);
        Assert.Equal(variantId, dto.VariantId);

        // The variant's base version is what the answer reports as the solution's base, and the round's raw version is still
        // carried separately (Req. 16.9). Here the variant is declared on v0, so both read "v0" — but through DIFFERENT
        // fields, and the round's is the intent's own.
        Assert.Equal("v0", dto.BaseConfigVersionId);
        Assert.Equal("v0", dto.RoundConfigVersionId);

        // The variant really entered the identity: the same blocked round WITHOUT it names a different solution.
        var withoutVariant = WizardEndpoints.Solve(new SolveRequest(BassPairs: 1, TopN: 1), Baseline(
            captures => captures.Select(capture => capture.ChannelId == "mb-l" && capture.PointId == "p5"
                ? capture with { IsMinimumPhase = true }
                : capture),
            variants: new[] { variantId }));
        SolveDto plain = Assert.IsType<JsonHttpResult<SolveDto>>(withoutVariant.Result).Value!;
        Assert.Null(plain.VariantId);
        Assert.NotEqual(dto.SolutionId, plain.SolutionId);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The answer's shape on a car that solves.
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ASolvedRoundEchoesItsIntentAndBothVersions()
    {
        // The session's target reaches the level step: a parametric one with a bass boost, named so the log can show it.
        var target = new TargetSpec(TargetKind.Parametric, "Alvo do teste", new ParametricTarget(6.0, 100.0, -1.0), []);
        WizardSessionState state = Baseline(target: target);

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

        // The level report comes through too, the driver's preset's, levelled on the session's target.
        Assert.NotNull(dto.Level);
        Assert.Same(dto.Presets[0].Level, dto.Level);
        Assert.Contains("Curva-alvo: Alvo do teste.", dto.DecisionLog, StringComparison.Ordinal);
        var rows = dto.Presets[0].Sheet.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        Assert.All(dto.Level!.Gains, gain => Assert.Equal(gain.GainDb, rows[gain.ChannelId].GainDb));
    }

    /// <summary>
    /// The request's adjustment really reaches the level plan (Req. 18.6): the subwoofer lands exactly the requested number
    /// of decibels over the anchored target, and the front's cuts move down by the same amount, because the anchor follows
    /// the subwoofer. A route that only echoed the field would leave the report at 0 dB.
    /// </summary>
    [Fact]
    public void ASubAdjustmentReachesTheLevelReport()
    {
        const double adjust = 2.0;
        var target = new TargetSpec(TargetKind.Parametric, "Alvo do teste", new ParametricTarget(6.0, 100.0, -1.0), []);

        SolveDto plain = Solve(new SolveRequest(BassPairs: 1, TopN: 1), Baseline(target: target));
        SolveDto adjusted = Solve(new SolveRequest(BassPairs: 1, TopN: 1, SubAdjustDb: adjust), Baseline(target: target));

        Assert.Equal("Solved", adjusted.Status);
        Assert.NotNull(plain.Level);
        Assert.Equal(0.0, plain.Level!.SubLevelOverTargetDb);
        Assert.Equal(adjust, adjusted.Level!.SubLevelOverTargetDb);

        // The subwoofer keeps its dialable gain; the anchor moved, so every front channel is cut further by the adjustment.
        var plainRows = plain.Presets[0].Sheet.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        var adjustedRows = adjusted.Presets[0].Sheet.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        Assert.Equal(plainRows["sub"].GainDb, adjustedRows["sub"].GainDb);
        Assert.Equal(-adjust, adjustedRows["mb-l"].GainDb - plainRows["mb-l"].GainDb);
        Assert.Equal(-adjust, adjustedRows["tw-r"].GainDb - plainRows["tw-r"].GainDb);

        // The adjustment is part of the solution's identity, so the two answers cannot share an id.
        Assert.NotEqual(plain.SolutionId, adjusted.SolutionId);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The fixture
    // ---------------------------------------------------------------------------------------------------------------

    private static SolveDto Solve(SolveRequest request, WizardSessionState state)
    {
        var result = WizardEndpoints.Solve(request, state);
        return Assert.IsType<JsonHttpResult<SolveDto>>(result.Result).Value!;
    }

    private static SolveDto SolveWith(
        Func<IReadOnlyList<CaptureDocument>, IEnumerable<CaptureDocument>> mutate,
        Func<string, DeclaredPeqBank>? declarePeq = null,
        Func<string, ChannelConfig, ChannelConfig>? configureChannel = null,
        DeviceProfile? profile = null)
    {
        WizardSessionState state = Baseline(mutate, declarePeq, configureChannel, profile: profile);
        var result = WizardEndpoints.Solve(new SolveRequest(BassPairs: 1, TopN: 1), state);
        JsonHttpResult<SolveDto> success = Assert.IsType<JsonHttpResult<SolveDto>>(result.Result);
        return success.Value!;
    }

    private static WizardSessionState Baseline(
        Func<IReadOnlyList<CaptureDocument>, IEnumerable<CaptureDocument>>? mutate = null,
        Func<string, DeclaredPeqBank>? declarePeq = null,
        Func<string, ChannelConfig, ChannelConfig>? configureChannel = null,
        IReadOnlyList<string>? variants = null,
        DeviceProfile? profile = null,
        TargetSpec? target = null)
    {
        IReadOnlyList<CaptureDocument> documents = TrunkCarDocuments();
        if (mutate is not null)
        {
            documents = Array.AsReadOnly(mutate(documents).ToArray());
        }

        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Document(
            documents, declarePeq, configureChannel, variants ?? Array.Empty<string>(),
            profile ?? DeviceProfile.FromPreset("steg-ss-dsp12"), target));
        return state;
    }

    // The user's synthetic car as project documents, exactly as the wizard's own fixture builds it.
    private static IReadOnlyList<CaptureDocument> TrunkCarDocuments() =>
        WizardSolveProject.Captures(StegTrunkCarFactory.DefaultSeed, includePassenger: false);

    private static ProjectDocument Document(
        IReadOnlyList<CaptureDocument> captures,
        Func<string, DeclaredPeqBank>? declarePeq,
        Func<string, ChannelConfig, ChannelConfig>? configureChannel,
        IReadOnlyList<string> variantIds,
        DeviceProfile profile,
        TargetSpec? target = null)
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
            ProjectMapper.ToProfileState(profile),
            Target: target,
            ConfigVersions: Array.AsReadOnly(new[] { version }),
            Rounds: Array.AsReadOnly(new[] { round }),
            Captures: Array.AsReadOnly(captures.ToArray()),
            Variants: Array.AsReadOnly(variantIds
                .Select(id => new VariantDocument(id, id, "v0", configs.ToArray(), "solve-endpoint"))
                .ToArray()));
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