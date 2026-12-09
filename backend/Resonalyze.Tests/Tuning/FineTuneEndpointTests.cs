using System.Numerics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The three fine-tune routes (Req. 22.3–22.8): the junction evaluation over a real project, the align-at-cursor read on
/// the captures' own impulses, and the variant that preserves its base version. The handlers are called directly, so the
/// tests exercise the routes' wiring without a server.
/// </summary>
public sealed class FineTuneEndpointTests
{
    private const int Rate = SyntheticJunction.ProcessorRate;
    private const string RoundId = "r1";

    [Fact]
    public void EvaluatingTheJunction_DeliversTheMetricsAndTheMarks()
    {
        WizardSessionState state = Project(crossing: true);

        var result = FineTuneEndpoints.EvaluateJunction(
            new EvaluateJunctionRequest(FrontShiftTicks: 100, CursorHz: 70.0), state);

        JsonHttpResult<JunctionEvaluationDto> success = Assert.IsType<JsonHttpResult<JunctionEvaluationDto>>(result.Result);
        JunctionEvaluationDto dto = success.Value!;

        Assert.Equal(100, dto.FrontShiftTicks);
        Assert.Equal(1.0, dto.FrontShiftMs, 6);
        Assert.Equal(70.0, dto.CursorHz, 6);
        Assert.Equal("v0", dto.Context.BaseConfigVersionId);
        Assert.Equal(RoundId, dto.Context.RoundId);
        Assert.NotEmpty(dto.Context.Metrics);
        Assert.Contains(dto.Context.Metrics, metric => metric.Key == "marginOct" && metric.Value is not null);
        Assert.NotEmpty(dto.PredictedSum);

        // The filtered IR of both ways is drawn at the point the tool read, and the rotation is not offered on the
        // catalog profile (Req. 22.5, 22.6).
        Assert.NotEmpty(dto.LowerFilteredIr);
        Assert.NotEmpty(dto.UpperFilteredIr);
        Assert.False(dto.RotationOffered);

        // The marks are the cycle-skip positions of the measured crossing (Req. 22.2).
        if (dto.CrossingHz is { } crossing && crossing > 0)
        {
            Assert.NotEmpty(dto.CycleSkipMarks);
            Assert.All(dto.CycleSkipMarks, mark => Assert.InRange(mark, 0, SyntheticJunction.Profile.Grid.MaxDelayTicks));
        }
    }

    [Fact]
    public void EvaluatingWithADelayOffTheGrid_IsRefused()
    {
        WizardSessionState state = Project();

        var result = FineTuneEndpoints.EvaluateJunction(
            new EvaluateJunctionRequest(FrontShiftTicks: 2001), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Fact]
    public void EvaluatingARotationOnAnUnverifiedLaw_IsRefused()
    {
        // Req. 22.6: the rotation is only ever offered, and accepted, when the profile's law is verified.
        WizardSessionState state = Project();

        var result = FineTuneEndpoints.EvaluateJunction(
            new EvaluateJunctionRequest(FrontShiftTicks: 10, RotationDegrees: 180.0), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(FineTuneEndpoints.InvalidConfigurationCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public void AligningAtTheCursor_ReadsTheDelayOfTheCapturesOwnImpulses()
    {
        // The fixture's upper way is 30 samples late at 192 kHz — 0,15625 ms — so the alignment must land on the nearest
        // tick of the 0,01 ms grid, 16.
        WizardSessionState state = Project(midbassPeak: 3_030);

        var result = FineTuneEndpoints.AlignAtCursor(
            new AlignAtCursorRequest(CursorHz: 80.0, PointId: "p1"), state);

        JsonHttpResult<AlignAtCursorDto> success = Assert.IsType<JsonHttpResult<AlignAtCursorDto>>(result.Result);
        AlignAtCursorDto dto = success.Value!;

        Assert.True(dto.IsFeasible, dto.Reason);
        Assert.True(dto.IsUsable, dto.Reason);
        Assert.InRange(dto.Ticks, 15, 17);
        Assert.Equal(SyntheticJunction.Profile.Grid.DelayMs(dto.Ticks), dto.DelayMs, 9);
        Assert.Equal("p1", dto.PointId);
        Assert.InRange(dto.CursorHz, 79.999, 80.001);
    }

    [Fact]
    public void AligningWithoutACursor_IsRefused()
    {
        WizardSessionState state = Project();

        var result = FineTuneEndpoints.AlignAtCursor(new AlignAtCursorRequest(CursorHz: 0.0), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Fact]
    public void AligningWithoutACaptureAtThePoint_IsRefusedWithItsReason()
    {
        WizardSessionState state = Project();

        var result = FineTuneEndpoints.AlignAtCursor(
            new AlignAtCursorRequest(CursorHz: 80.0, PointId: "p7"), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Contains("p7", System.Text.Json.JsonSerializer.Serialize(problem.ProblemDetails), StringComparison.Ordinal);
    }

    [Fact]
    public void EvaluatingWithoutARound_IsRefused()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        var result = FineTuneEndpoints.EvaluateJunction(new EvaluateJunctionRequest(), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Contains("rodada", System.Text.Json.JsonSerializer.Serialize(problem.ProblemDetails),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheVariantKeepsItsBaseVersion_EvenWhenTheProjectGainsANewerOne()
    {
        // Req. 22.7: the variant records the version it derives from, and a later version of the project does not change
        // that — the A/B compares against the base the user actually dialled from.
        WizardSessionState state = Project();
        state.AppendConfigVersion(new ConfigVersion(
            "v1", 1, ConfigKind.Manual, DateTimeOffset.UtcNow, "depois", null,
            Array.AsReadOnly(Array.Empty<ChannelConfig>())));

        var result = FineTuneEndpoints.SaveVariant(
            new SaveVariantRequest(
                Name: "Ajuste do grave",
                BaseConfigVersionId: "v0",
                Channels: new[]
                {
                    new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
                }),
            state);

        JsonHttpResult<VariantDto> success = Assert.IsType<JsonHttpResult<VariantDto>>(result.Result);
        Assert.Equal("v0", success.Value!.BaseConfigVersionId);
        Assert.Equal("v0", Assert.Single(state.GetSnapshot().Variants).BaseConfigVersionId);
    }

    [Fact]
    public void EvaluatingWithANegativeCursor_IsRefusedInsteadOfFallingBack()
    {
        // A cursor the user GAVE must be the one evaluated: a zero or negative frequency is refused rather than replaced
        // by the crossing window's centre, which would show the metrics of a frequency nobody asked for (Req. 22.4).
        WizardSessionState state = Project(crossing: true);

        foreach (double cursor in new[] { 0.0, -70.0, double.NaN })
        {
            var result = FineTuneEndpoints.EvaluateJunction(
                new EvaluateJunctionRequest(FrontShiftTicks: 100, CursorHz: cursor), state);

            var problem = Assert.IsType<ProblemHttpResult>(result.Result);
            Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
            Assert.Equal(FineTuneEndpoints.InvalidRequestCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        }
    }

    [Fact]
    public void EvaluatingWithoutACursor_ReadsTheCrossingWindow()
    {
        WizardSessionState state = Project(crossing: true);

        var result = FineTuneEndpoints.EvaluateJunction(
            new EvaluateJunctionRequest(FrontShiftTicks: 100), state);

        JsonHttpResult<JunctionEvaluationDto> success = Assert.IsType<JsonHttpResult<JunctionEvaluationDto>>(result.Result);
        double expected = Math.Sqrt(JunctionClass.Bass.CrossingWindow.Lo * JunctionClass.Bass.CrossingWindow.Hi);
        Assert.Equal(expected, success.Value!.CursorHz, 6);
    }

    [Fact]
    public void EvaluatingAVersionAfterTheRound_ReadsTheProjectsCurrentConfiguration()
    {
        // The round's captures belong to v0, but the tool must predict the car the user has NOW: with v1 as the current
        // version, the evaluation reports v1 as its base and the plants' chain is the one v0 recorded (Req. 22.8).
        WizardSessionState state = Project(crossing: true);
        state.AppendConfigVersion(new ConfigVersion(
            "v1", 1, ConfigKind.Manual, DateTimeOffset.UtcNow, "ajuste aplicado", null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-l", 1.2, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-r", 1.2, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
            })));

        var result = FineTuneEndpoints.EvaluateJunction(
            new EvaluateJunctionRequest(FrontShiftTicks: 100, CursorHz: 70.0), state);

        JsonHttpResult<JunctionEvaluationDto> success = Assert.IsType<JsonHttpResult<JunctionEvaluationDto>>(result.Result);
        Assert.Equal("v1", success.Value!.Context.BaseConfigVersionId);
        Assert.Equal(RoundId, success.Value.Context.RoundId);
    }

    [Fact]
    public void SavingAVariantWithADelayBetweenSteps_IsRefused()
    {
        // Req. 22.1: a delay off the grid is refused, never snapped — the variant must record what the user dialled.
        WizardSessionState state = Project();

        var result = FineTuneEndpoints.SaveVariant(
            new SaveVariantRequest(
                BaseConfigVersionId: "v0",
                Channels: new[]
                {
                    new ChannelConfig("mb-l", 1.374, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
                }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(FineTuneEndpoints.InvalidConfigurationCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Empty(state.GetSnapshot().Variants);
    }

    [Fact]
    public void SavingAVariantWithAGainOffTheGrid_IsRefused()
    {
        WizardSessionState state = Project();

        var result = FineTuneEndpoints.SaveVariant(
            new SaveVariantRequest(
                BaseConfigVersionId: "v0",
                Channels: new[]
                {
                    new ChannelConfig("sub", 0, false, 0.37, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
                }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(FineTuneEndpoints.InvalidConfigurationCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public void SavingAVariantOnTheGrid_KeepsTheDialledDelay()
    {
        WizardSessionState state = Project();

        var result = FineTuneEndpoints.SaveVariant(
            new SaveVariantRequest(
                BaseConfigVersionId: "v0",
                Channels: new[]
                {
                    new ChannelConfig("mb-l", 1.37, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
                }),
            state);

        JsonHttpResult<VariantDto> success = Assert.IsType<JsonHttpResult<VariantDto>>(result.Result);
        Assert.Equal(1.37, Assert.Single(success.Value!.Channels).DelayMs, 9);
    }

    private static WizardSessionState Project(int midbassPeak = 3_000, bool crossing = false)
    {
        // The alignment test needs the two ways to differ ONLY by their arrival, so they share one band. The evaluation
        // test needs a real junction, so the sub is the low way and the midbass the high one, crossing at 80 Hz.
        double[] subIr = crossing
            ? BandImpulse(peakIndex: 3_000, lowPassHz: 80.0, highPassHz: 20.0)
            : BandImpulse(peakIndex: 3_000, lowPassHz: 2_000.0, highPassHz: 40.0);
        double[] midIr = crossing
            ? BandImpulse(peakIndex: midbassPeak, lowPassHz: 2_000.0, highPassHz: 80.0)
            : BandImpulse(peakIndex: midbassPeak, lowPassHz: 2_000.0, highPassHz: 40.0);

        var channels = new[]
        {
            new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
            new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0),
            new ChannelSetup("mb-r", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, 95.0)
        };
        var configs = new[]
        {
            new ChannelConfig("sub", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-l", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-r", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };

        var captures = new List<CaptureDocument>();
        foreach (string point in CaptureProtocol.DriverPoints)
        {
            if (point is "p1" or "p5" or "p9")
            {
                captures.Add(Capture($"sub-{point}", "sub", point, subIr, 3_000));
            }

            captures.Add(Capture($"ml-{point}", "mb-l", point, midIr, midbassPeak));
            captures.Add(Capture($"mr-{point}", "mb-r", point, midIr, midbassPeak));
        }

        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "finetune-endpoint",
            Name: "Ajuste fino do endpoint",
            CreatedUtc: DateTimeOffset.UtcNow,
            UpdatedUtc: DateTimeOffset.UtcNow,
            Car: new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(channels)),
            Profile: ProjectMapper.ToProfileState(SyntheticJunction.Profile),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[]
            {
                new ConfigVersion("v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null, Array.AsReadOnly(configs))
            }),
            Rounds: Array.AsReadOnly(new[]
            {
                new RoundDocument(RoundId, "v0", Rate, CaptureSource.Native, DateTimeOffset.UtcNow)
            }),
            Captures: Array.AsReadOnly(captures.ToArray()),
            Variants: Array.Empty<VariantDocument>()));
        return state;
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

    // A band-limited impulse at the profile's rate: the two Butterworth edges and a linear-phase arrival at the peak.
    private static double[] BandImpulse(int peakIndex, double lowPassHz, double highPassHz)
    {
        int length = 65_536;
        var spec = new CrossoverSpec(
            CrossoverKind.BandPass,
            LowPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, lowPassHz, 12),
            HighPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, highPassHz, 12));
        var spectrum = new Complex[length];
        for (int bin = 1; bin <= length / 2; bin++)
        {
            double hz = (double)bin * Rate / length;
            Complex value = CrossoverFilter.Response(spec, hz, Rate) *
                            Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * peakIndex / Rate);
            if (bin == length / 2)
            {
                spectrum[bin] = new Complex(value.Real, 0.0);
            }
            else
            {
                spectrum[bin] = value;
                spectrum[length - bin] = Complex.Conjugate(value);
            }
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);
        return spectrum.Select(sample => sample.Real).ToArray();
    }
}