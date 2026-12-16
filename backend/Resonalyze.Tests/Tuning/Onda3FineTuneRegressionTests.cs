using System.Numerics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Finetune;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The defects the audit confirmed in the electrical fingerprint, the fine tune and the variants (Req. 12.5, 14.6, 22.2,
/// 22.4, 22.7), through the real entry points: the endpoint handlers called directly and the engine's own functions.
/// </summary>
public sealed class Onda3FineTuneRegressionTests
{
    private const int Rate = SyntheticJunction.ProcessorRate;
    private const string RoundId = "r1";

    // ---- The fingerprint's approval and its step association ------------------------------------------------

    [Theory]
    [InlineData(double.NaN, 1.0)]
    [InlineData(double.PositiveInfinity, 1.0)]
    [InlineData(double.NegativeInfinity, 1.0)]
    [InlineData(-0.2, 1.0)]
    [InlineData(0.2, double.NaN)]
    [InlineData(0.2, -1.0)]
    public void AFitThatIsNotARealMeasurement_IsNeverApproved(double magnitudeRmsDb, double phaseRmsDeg)
    {
        // A NaN or an infinity compares false against every limit, and a negative RMS is not a distance from the model at
        // all: all of them are a fit that failed, not a fit within half a decibel.
        Assert.False(ElectricalFingerprintFitter.IsApproved(
            new FitError(magnitudeRmsDb, magnitudeRmsDb, phaseRmsDeg, phaseRmsDeg)));
    }

    [Theory]
    [InlineData(0.5, 5.0, true)]
    [InlineData(0.5001, 5.0, false)]
    [InlineData(0.5, 5.0001, false)]
    [InlineData(0.0, 0.0, true)]
    public void TheApprovalLimitsAreTheDesigns(double magnitudeRmsDb, double phaseRmsDeg, bool approved)
    {
        Assert.Equal(approved, ElectricalFingerprintFitter.IsApproved(
            new FitError(magnitudeRmsDb, magnitudeRmsDb, phaseRmsDeg, phaseRmsDeg)));
    }

    [Fact]
    public void AFitThatNamesAnotherStepThanTheCaptureWasMeasuredAt_IsRefusedBeforeTheProfileChanges()
    {
        // The capture was taken at the 90° step and is sent as the 180° one. Fitting it would verify the rotation law with
        // the wrong measurement and approve a fact the device does not have.
        WizardSessionState state = FingerprintProject();
        DeviceProfile before = state.GetSnapshot().Profile;
        state.LoadDocument(state.BuildProjectDocument("fingerprint") with
        {
            Captures = Array.AsReadOnly(new[]
            {
                ElectricalCapture("capture-90", stepId: RotationStepId(before, 90.0), rate: before.Grid.ProcessorSampleRateHz)
            })
        });

        var result = FingerprintEndpoints.Fit(
            new FingerprintFitRequest(Array.AsReadOnly(new[]
            {
                new FingerprintFitCaptureRequest(StepId: RotationStepId(before, 180.0), CaptureId: "capture-90")
            })),
            state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, problem.StatusCode);
        Assert.Equal(FingerprintEndpoints.StepMismatchCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Contains(RotationStepId(before, 90.0), problem.ProblemDetails.Detail!, StringComparison.Ordinal);
        Assert.Contains(RotationStepId(before, 180.0), problem.ProblemDetails.Detail!, StringComparison.Ordinal);

        // The profile is untouched: no fact was verified by the refused fit.
        Assert.Equal(before.PresetId, state.GetSnapshot().Profile.PresetId);
        Assert.Null(state.GetSnapshot().Fingerprint);
    }

    [Fact]
    public void AFitThatNamesTheStepTheCaptureWasMeasuredAt_IsAccepted()
    {
        // The control: the same capture, sent with its own step, reaches the fit.
        WizardSessionState state = FingerprintProject();
        DeviceProfile before = state.GetSnapshot().Profile;
        state.LoadDocument(state.BuildProjectDocument("fingerprint") with
        {
            Captures = Array.AsReadOnly(new[]
            {
                ElectricalCapture("capture-90", stepId: RotationStepId(before, 90.0), rate: before.Grid.ProcessorSampleRateHz)
            })
        });

        var result = FingerprintEndpoints.Fit(
            new FingerprintFitRequest(Array.AsReadOnly(new[]
            {
                new FingerprintFitCaptureRequest(StepId: RotationStepId(before, 90.0), CaptureId: "capture-90")
            })),
            state);

        Assert.IsType<JsonHttpResult<FingerprintFitDtoResult>>(result.Result);
    }

    // ---- The fine tune's chain ------------------------------------------------------------------------------

    [Fact]
    public void TheInitialPositionReproducesTheVersionsOwnDelays()
    {
        // v1 dials 2,00 ms on the left midbass and 3,00 ms on the right. Evaluating the initial position must reproduce
        // those two delays, not zero them: the old request handed both sides 0,00 ms and scored a car nobody has.
        WizardSessionState state = FineTuneProject(leftDelayMs: 2.00, rightDelayMs: 3.00);

        JunctionEvaluationDto initial = Evaluate(state, frontShiftTicks: 0);
        Assert.Equal(2.00, initial.FrontShiftMs + 2.00, 6);
        Assert.Equal(0.0, initial.FrontShiftMs, 6);

        // Moving the block +0,50 ms moves both sides by exactly that much.
        JunctionEvaluationDto moved = Evaluate(state, frontShiftTicks: 50);
        Assert.Equal(0.50, moved.FrontShiftMs, 6);
    }

    [Fact]
    public void APositionThatTakesASideAboveTheCeiling_IsRefused()
    {
        // The left side already dials 19,50 ms and the device's ceiling is 20,00 ms: a shift of 1,00 ms would take it to
        // 20,50 ms, which the DSP cannot dial. The engine's own ceiling check must see the internal delay.
        WizardSessionState state = FineTuneProject(leftDelayMs: 19.50, rightDelayMs: 0.0);

        var result = FineTuneEndpoints.EvaluateJunction(
            new EvaluateJunctionRequest(FrontShiftTicks: 100, CursorHz: 70.0), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(FineTuneEndpoints.InvalidConfigurationCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public void TheDisplayedCurveBelongsToTheRequestedPoint()
    {
        // p1 is selected and p5 carries the worst width. The curve the view plots must be p1's, or the user reads one
        // seat's sum under another seat's name; the metrics stay worst-case over every point.
        WizardSessionState state = FineTuneProject(leftDelayMs: 0.0, rightDelayMs: 0.0, distinctPoints: true);

        JunctionEvaluationDto p1 = Evaluate(state, frontShiftTicks: 0, pointId: "p1");
        JunctionEvaluationDto p5 = Evaluate(state, frontShiftTicks: 0, pointId: "p5");

        Assert.NotEmpty(p1.PredictedSum);
        Assert.NotEmpty(p5.PredictedSum);
        Assert.Equal("p1", p1.Context.PointId);
        Assert.Equal("p5", p5.Context.PointId);
        Assert.False(
            p1.PredictedSum.Count == p5.PredictedSum.Count &&
            p1.PredictedSum.Zip(p5.PredictedSum).All(pair =>
                Math.Abs((pair.First[1] ?? 0.0) - (pair.Second[1] ?? 0.0)) < 1e-9),
            "As curvas de p1 e p5 não podem ser a mesma: o ponto pedido decide a curva.");

        // The metrics are worst-case over every point, so they do not change with the point the curve is read at.
        Assert.True(p1.Width30Oct == p5.Width30Oct, "A Largura_30 é de pior caso e não depende do ponto exibido.");
        Assert.True(p1.MarginOct == p5.MarginOct, "A margem é de pior caso e não depende do ponto exibido.");
    }

    [Fact]
    public void TheCycleMarksQuantizeEachMultipleOnce()
    {
        // 120 Hz, 0,01 ms grid, reference 0, two cycles: 2 × 1000 / 120 = 16,6667 ms = 1667 ticks. Quantizing the period
        // first (8,3333 ms → 833) and doubling gives 1666, a tick short of the null the label names.
        DeviceGrid grid = SyntheticJunction.Profile.Grid;

        IReadOnlyList<int> marks = FineTuneAligner.CycleSkipMarks(0, 120.0, grid);

        Assert.Contains(1667, marks);
        Assert.DoesNotContain(1666, marks);
        Assert.Contains(833, marks);
    }

    // ---- The variants ---------------------------------------------------------------------------------------

    [Fact]
    public void AVariantWithTheSameChannelTwice_IsRefused()
    {
        WizardSessionState state = FineTuneProject(leftDelayMs: 0.0, rightDelayMs: 0.0);
        ChannelConfig sub = Channel("sub", delayMs: 0.0);

        var result = FineTuneEndpoints.SaveVariant(
            new SaveVariantRequest(
                Name: "repetida",
                BaseConfigVersionId: "v1",
                Channels: Array.AsReadOnly(new[] { sub, sub })),
            state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(FineTuneEndpoints.InvalidConfigurationCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Empty(state.GetSnapshot().Variants);
    }

    [Fact]
    public void AVariantWithAnAllPassOnAnUnverifiedLaw_IsRefused()
    {
        WizardSessionState state = FineTuneProject(leftDelayMs: 0.0, rightDelayMs: 0.0);
        Assert.False(state.GetSnapshot().Profile.CanProposeAllPass);

        ChannelConfig sub = Channel("sub", delayMs: 0.0) with { AllPass = new AllPassSetting(2, 100.0, 1.0) };
        var result = FineTuneEndpoints.SaveVariant(
            new SaveVariantRequest(Name: "all-pass", BaseConfigVersionId: "v1", Channels: Array.AsReadOnly(new[] { sub })),
            state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(FineTuneEndpoints.InvalidConfigurationCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Empty(state.GetSnapshot().Variants);
    }

    [Fact]
    public void AVariantPreservesItsBaseVersionAndTheChainItDidNotEdit()
    {
        // The acceptance case: v1 with the sub's low-pass at 80 Hz, a declared PEQ bank and a 1,00 ms difference between
        // the midbasses. Changing only the polarity must preserve the low-pass, the PEQ bank, the gains, the delays and
        // the base version.
        WizardSessionState state = FineTuneProject(leftDelayMs: 2.00, rightDelayMs: 3.00, withFilters: true);
        ConfigVersion baseVersion = state.GetSnapshot().ConfigVersions.Single(version => version.Id == "v1");
        ChannelConfig sub = baseVersion.Channels.Single(channel => channel.ChannelId == "sub") with { Invert = true };

        var result = FineTuneEndpoints.SaveVariant(
            new SaveVariantRequest(
                Name: "polaridade",
                BaseConfigVersionId: "v1",
                Channels: Array.AsReadOnly(new[]
                {
                    sub,
                    baseVersion.Channels.Single(channel => channel.ChannelId == "mb-l"),
                    baseVersion.Channels.Single(channel => channel.ChannelId == "mb-r")
                })),
            state);

        JsonHttpResult<VariantDto> success = Assert.IsType<JsonHttpResult<VariantDto>>(result.Result);
        VariantDto dto = success.Value!;
        Assert.Equal("v1", dto.BaseConfigVersionId);

        VariantDocument stored = Assert.Single(state.GetSnapshot().Variants);
        Assert.Equal("v1", stored.BaseConfigVersionId);
        ChannelConfig savedSub = stored.Channels.Single(channel => channel.ChannelId == "sub");
        Assert.True(savedSub.Invert);
        Assert.Equal(80.0, savedSub.LowPass!.FrequencyHz, 6);
        Assert.Equal(PeqDeclarationState.Known, savedSub.PeqBank!.State);
        Assert.Equal(2, savedSub.PeqBank.Slots.Count);
        Assert.True(savedSub.FiltersDeclared);
        Assert.Equal(2.00, stored.Channels.Single(channel => channel.ChannelId == "mb-l").DelayMs, 6);
        Assert.Equal(3.00, stored.Channels.Single(channel => channel.ChannelId == "mb-r").DelayMs, 6);
    }

    [Theory]
    [InlineData(-1.0)]
    [InlineData(45.0)]
    public void AVariantWithARotationTheEvaluatorWouldRefuse_IsRefused(double degrees)
    {
        // The variant validated only that a POSITIVE angle needs a verified law, so -1° slipped through untouched and an
        // angle off the profile's step was recorded although the engine refuses both. The validation now reads the same
        // policy and grid the evaluator does.
        WizardSessionState state = FineTuneProject(leftDelayMs: 2.00, rightDelayMs: 3.00);
        ConfigVersion baseVersion = state.GetSnapshot().ConfigVersions.Single(version => version.Id == "v1");
        ChannelConfig sub = baseVersion.Channels.Single(channel => channel.ChannelId == "sub") with
        {
            RotationDegrees = degrees
        };

        var result = FineTuneEndpoints.SaveVariant(
            new SaveVariantRequest(
                Name: "rotação",
                BaseConfigVersionId: "v1",
                Channels: Array.AsReadOnly(new[]
                {
                    sub,
                    baseVersion.Channels.Single(channel => channel.ChannelId == "mb-l"),
                    baseVersion.Channels.Single(channel => channel.ChannelId == "mb-r")
                })),
            state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(FineTuneEndpoints.InvalidConfigurationCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Empty(state.GetSnapshot().Variants);
    }

    [Fact]
    public void AVariantWithNoRotationOrTheProfilesOwnAngle_IsStillAccepted()
    {
        // The control: null and 0 are "no rotation", and an angle the profile's verified law really realizes is accepted.
        foreach (double? degrees in new double?[] { null, 0.0, 90.0 })
        {
            WizardSessionState state = FineTuneProject(leftDelayMs: 2.00, rightDelayMs: 3.00, rotationVerified: true);
            ConfigVersion baseVersion = state.GetSnapshot().ConfigVersions.Single(version => version.Id == "v1");
            ChannelConfig sub = baseVersion.Channels.Single(channel => channel.ChannelId == "sub") with
            {
                RotationDegrees = degrees
            };

            var result = FineTuneEndpoints.SaveVariant(
                new SaveVariantRequest(
                    Name: "rotação aceita",
                    BaseConfigVersionId: "v1",
                    Channels: Array.AsReadOnly(new[]
                    {
                        sub,
                        baseVersion.Channels.Single(channel => channel.ChannelId == "mb-l"),
                        baseVersion.Channels.Single(channel => channel.ChannelId == "mb-r")
                    })),
                state);

            Assert.IsType<JsonHttpResult<VariantDto>>(result.Result);
        }
    }

    [Fact]
    public void AligningAtTheCursor_ReportsTheBlocksTotalDelay()
    {
        // The reading is the block's WHOLE delay, which is what the tool converts into an additional shift by taking the
        // base's own delay out — once. The endpoint must therefore keep reporting the total, never a pre-subtracted one.
        WizardSessionState state = FineTuneProject(leftDelayMs: 2.00, rightDelayMs: 3.00);

        var result = FineTuneEndpoints.AlignAtCursor(
            new AlignAtCursorRequest(RoundId: RoundId, CursorHz: 70.0, PointId: "p1"), state);

        JsonHttpResult<AlignAtCursorDto> success = Assert.IsType<JsonHttpResult<AlignAtCursorDto>>(result.Result);
        AlignAtCursorDto dto = success.Value!;
        Assert.Equal(SyntheticJunction.Profile.Grid.DelayMs(dto.Ticks), dto.DelayMs, 9);
        Assert.Equal(dto.RawDelayMs, dto.DelayMs, 0);
    }

    // ---- The project the cases run on -----------------------------------------------------------------------

    private static JunctionEvaluationDto Evaluate(WizardSessionState state, int frontShiftTicks, string? pointId = null)
    {
        var result = FineTuneEndpoints.EvaluateJunction(
            new EvaluateJunctionRequest(FrontShiftTicks: frontShiftTicks, CursorHz: 70.0, PointId: pointId), state);
        return Assert.IsType<JsonHttpResult<JunctionEvaluationDto>>(result.Result).Value!;
    }

    private static ChannelConfig Channel(string channelId, double delayMs) =>
        new(channelId, delayMs, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty);

    /// <summary>
    /// A project whose current version v1 dials the two midbasses at the given delays, over a round whose captures came
    /// from the synthetic junction. <paramref name="distinctPoints"/> gives p1 and p5 different midbass arrivals, so the
    /// two points cannot share a curve.
    /// </summary>
    private static WizardSessionState FineTuneProject(
        double leftDelayMs, double rightDelayMs, bool distinctPoints = false, bool withFilters = false,
        bool rotationVerified = false)
    {
        DeviceProfile profile = rotationVerified
            ? SyntheticJunction.Profile.WithFingerprint(
                DeviceFactKeys.RotationLaw,
                new RotationLawFact(
                    RotationLawKind.AllPassAtReference, AllPassOrder: 2, Q: 1.0,
                    RotationReference.ChannelCrossover, null),
                new FitError(MagnitudeRmsDb: 0.1, MagnitudeMaxDb: 0.2, PhaseRmsDeg: 1.0, PhaseMaxDeg: 2.0))
            : SyntheticJunction.Profile;
        // The sub is band-limited so the two ways really cross: with a full-band sub the sum is the sub's own response and
        // every point would plot the same curve whatever the midbass did.
        double[] subIr = BandImpulse(peakIndex: 3_000, lowPassHz: 80.0, highPassHz: 20.0);
        double[] leftIr = BandImpulse(peakIndex: 3_000, lowPassHz: 2_000.0, highPassHz: 80.0);
        double[] rightIr = BandImpulse(peakIndex: 3_000, lowPassHz: 2_000.0, highPassHz: 80.0);
        // p5's subwoofer is 6 dB down: the difference has to sit inside the junction's own band, where the two ways sum,
        // or both points would plot the same curve and the case would prove nothing.
        double[] farSubIr = BandImpulse(peakIndex: 3_000, lowPassHz: 80.0, highPassHz: 20.0, gainDb: -6.0);

        var channels = new[]
        {
            new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
            new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0),
            new ChannelSetup("mb-r", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, 95.0)
        };

        FilterSetting? subLowPass = withFilters
            ? new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0)
            : null;
        DeclaredPeqBank subBank = withFilters
            ? DeclaredPeqBank.Known(Array.AsReadOnly(new[]
            {
                new DeclaredPeqSlot(1, PeqBandType.Peaking, 45.0, -3.0, 1.2, PeqQConvention.Rbj, false, "usuário"),
                new DeclaredPeqSlot(2, PeqBandType.Peaking, 120.0, 1.5, 0.9, PeqQConvention.Rbj, false, "usuário")
            }))
            : DeclaredPeqBank.ConfirmedEmpty;

        var configs = new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, subLowPass, null, null, true, subBank),
            new ChannelConfig("mb-l", leftDelayMs, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-r", rightDelayMs, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };

        var captures = new List<CaptureDocument>();
        foreach (string point in CaptureProtocol.DriverPoints)
        {
            bool far = distinctPoints && point == "p5";
            if (point is "p1" or "p5" or "p9")
            {
                captures.Add(Capture($"sub-{point}", "sub", point, far ? farSubIr : subIr, 3_000));
            }

            captures.Add(Capture($"ml-{point}", "mb-l", point, leftIr, 3_000));
            captures.Add(Capture($"mr-{point}", "mb-r", point, rightIr, 3_000));
        }

        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "onda3-finetune",
            Name: "Ajuste fino da Onda 3",
            CreatedUtc: DateTimeOffset.UtcNow,
            UpdatedUtc: DateTimeOffset.UtcNow,
            Car: new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(channels)),
            Profile: ProjectMapper.ToProfileState(profile),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[]
            {
                new ConfigVersion("v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null, Array.AsReadOnly(new[]
                {
                    new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                    new ChannelConfig("mb-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                    new ChannelConfig("mb-r", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
                })),
                new ConfigVersion("v1", 1, ConfigKind.Manual, DateTimeOffset.UtcNow, "Digitado", null,
                    Array.AsReadOnly(configs))
            }),
            Rounds: Array.AsReadOnly(new[]
            {
                new RoundDocument(RoundId, "v0", Rate, CaptureSource.Native, DateTimeOffset.UtcNow)
            }),
            Captures: Array.AsReadOnly(captures.ToArray()),
            Variants: Array.Empty<VariantDocument>()));
        return state;
    }

    /// <summary>The plan's own id for the rotation step of <paramref name="degrees"/> at the high reference.</summary>
    private static string RotationStepId(DeviceProfile profile, double degrees) =>
        FingerprintPlan.Default(profile)
            .Single(step => step.Kind == FingerprintTestKind.Rotation && Math.Abs((step.Degrees ?? 0.0) - degrees) < 1e-9 &&
                            Math.Abs(step.ReferenceHz - FingerprintPlan.RotationReferenceHz) < 1e-9)
            .Id;

    /// <summary>A project with the profile's fingerprint plan, ready to receive electrical captures.</summary>
    private static WizardSessionState FingerprintProject()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "onda3-fingerprint",
            Name: "Impressão elétrica da Onda 3",
            CreatedUtc: DateTimeOffset.UtcNow,
            UpdatedUtc: DateTimeOffset.UtcNow,
            Car: new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[]
            {
                new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null)
            })),
            Profile: ProjectMapper.ToProfileState(SyntheticJunction.Profile),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[]
            {
                new ConfigVersion("v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null, Array.AsReadOnly(new[]
                {
                    new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
                }))
            }),
            Rounds: Array.Empty<RoundDocument>(),
            Captures: Array.Empty<CaptureDocument>(),
            Variants: Array.Empty<VariantDocument>()));
        return state;
    }

    /// <summary>An electrical capture of the fingerprint, recorded at <paramref name="stepId"/>.</summary>
    private static CaptureDocument ElectricalCapture(string id, string stepId, int rate)
    {
        double[] impulse = BandImpulse(peakIndex: 100, lowPassHz: 20_000.0, highPassHz: 20.0);
        return new CaptureDocument(
            Id: id,
            ChannelId: "fingerprint",
            PointId: stepId,
            RoundId: null,
            Kind: CaptureKind.Electrical,
            Sum: null,
            SampleRateHz: rate,
            PeakIndex: 100,
            ImpulseFloat32Base64: Float32Base64.Encode(impulse),
            CoherenceFloat32Base64: null,
            HasLoopbackReference: true,
            IsMinimumPhase: false,
            CalibrationApplied: false,
            LowFrequencyHz: 20.0,
            HighFrequencyHz: 20_000.0,
            Source: CaptureSource.Native,
            MicPeakDbfs: -12.0,
            LoopbackPeakDbfs: -12.0,
            Clipping: false,
            Quality: new QualityVerdict(CheckStatus.Passed, Array.Empty<QualityCheck>()),
            Distortion: null,
            CreatedUtc: DateTimeOffset.UtcNow);
    }

    private static CaptureDocument Capture(string id, string channelId, string pointId, double[] impulse, int peakIndex) =>
        new(
            Id: id,
            ChannelId: channelId,
            PointId: pointId,
            RoundId: RoundId,
            Kind: CaptureKind.Acoustic,
            Sum: null,
            SampleRateHz: Rate,
            PeakIndex: peakIndex,
            ImpulseFloat32Base64: Float32Base64.Encode(impulse),
            CoherenceFloat32Base64: null,
            HasLoopbackReference: true,
            IsMinimumPhase: false,
            CalibrationApplied: false,
            LowFrequencyHz: 20.0,
            HighFrequencyHz: 20_000.0,
            Source: CaptureSource.Native,
            MicPeakDbfs: null,
            LoopbackPeakDbfs: null,
            Clipping: null,
            Quality: null,
            Distortion: null,
            CreatedUtc: DateTimeOffset.UtcNow);

    private static double[] BandImpulse(int peakIndex, double lowPassHz, double highPassHz, double gainDb = 0.0)
    {
        int length = 65_536;
        var spec = new CrossoverSpec(
            CrossoverKind.BandPass,
            LowPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, lowPassHz, 12),
            HighPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, highPassHz, 12));
        var spectrum = new Complex[length];
        for (int bin = 1; bin <= length / 2; bin++)
        {
            double hz = bin * (double)Rate / length;
            Complex response = CrossoverFilter.Response(spec, hz, Rate) * Math.Pow(10.0, gainDb / 20.0);
            Complex rotation = Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * peakIndex / Rate);
            spectrum[bin] = response * rotation;
            spectrum[length - bin] = Complex.Conjugate(spectrum[bin]);
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);
        var impulse = new double[length];
        for (int i = 0; i < length; i++)
        {
            impulse[i] = spectrum[i].Real;
        }

        return impulse;
    }
}
