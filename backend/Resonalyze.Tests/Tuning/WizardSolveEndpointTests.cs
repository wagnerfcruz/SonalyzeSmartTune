using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtask 12.4 (Req. 16.5, 16.9): the <c>POST /api/wizard/solve</c> route — its boundaries, its intent validation and the
/// shape of the answer. The handler is static, so the tests call it without a server; a small bass budget keeps the run
/// viable and the production default is the planner's own.
/// </summary>
public sealed class WizardSolveEndpointTests
{
    [Fact]
    public void WithNoRoundTheRouteRefuses()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        var result = WizardEndpoints.Solve(new SolveRequest(), state);

        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>(result.Result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Equal(WizardEndpoints.SolveNoRoundCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AnExistingPresetWithoutItsVersionIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(
            new SolveRequest(Intent: PresetIntent.ExistingPreset, PresetConfigVersionId: null), state);

        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.SolveMissingPresetVersionCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AnUnknownPresetVersionIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(
            new SolveRequest(Intent: PresetIntent.ExistingPreset, PresetConfigVersionId: "v99"), state);

        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.SolveUnknownPresetVersionCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AZeroBassBudgetIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.Solve(new SolveRequest(BassPairs: 0), state);

        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.SolveNoBassEvaluationCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void ASolvedRoundEchoesItsIntentAndBothVersions()
    {
        WizardSessionState state = Baseline();

        // A one-pair bass budget keeps the endpoint's real path cheap; the request's own budget is what the route honours.
        var result = WizardEndpoints.Solve(
            new SolveRequest(Intent: PresetIntent.NewTuning, IncludeRearFill: true, BassPairs: 1), state);

        var success = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<SolveDto>>(result.Result);
        SolveDto dto = success.Value!;

        Assert.Equal("NewTuning", dto.Intent);
        Assert.Null(dto.PresetConfigVersionId);

        // The round's raw version is carried separately from the intent (Req. 16.9).
        Assert.Equal("v0", dto.RoundConfigVersionId);
        Assert.True(dto.Status is "Solved" or "Infeasible", $"unexpected status {dto.Status}");
        Assert.False(string.IsNullOrWhiteSpace(dto.SolutionId));
        Assert.False(string.IsNullOrWhiteSpace(dto.DecisionLog));

        if (dto.Status == "Solved")
        {
            Assert.NotEmpty(dto.Presets);
            foreach (SheetRowDto row in dto.Presets[0].Sheet)
            {
                Assert.InRange(row.DelayMs, 0.0, 20.0 + 1e-9);
            }
        }
    }

    private static WizardSessionState Baseline()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        var captures = new List<StoredMeasurementRecord>();
        foreach (MeasurementSessionStore.SyntheticTrunkCarCapture capture in
                 MeasurementSessionStore.SyntheticTrunkCarCaptures(48_000, rightHandDrive: false))
        {
            captures.Add(capture.Record);
        }

        state.LoadDocument(Document(captures));
        return state;
    }

    private static ProjectDocument Document(IReadOnlyList<StoredMeasurementRecord> captures)
    {
        var channels = captures
            .Select(capture => capture.ChannelId!)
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
            .Select(channel => new ChannelConfig(
                channel.ChannelId, 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty))
            .ToArray();

        var car = new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            Array.AsReadOnly(channels));

        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null, Array.AsReadOnly(configs));
        var round = new RoundDocument(
            MeasurementSessionStore.SyntheticRoundId, "v0", 48_000, CaptureSource.Synthetic, DateTimeOffset.UtcNow);

        var documents = new List<CaptureDocument>();
        foreach (StoredMeasurementRecord record in captures)
        {
            documents.Add(new CaptureDocument(
                Id: record.Id,
                ChannelId: record.ChannelId!,
                PointId: record.PointId!,
                RoundId: record.RoundId ?? MeasurementSessionStore.SyntheticRoundId,
                Kind: CaptureKind.Acoustic,
                Sum: null,
                SampleRateHz: record.SampleRate,
                PeakIndex: record.PeakIndex,
                ImpulseFloat32Base64: Float32Base64.Encode(record.ImpulseResponse),
                CoherenceFloat32Base64: null,
                HasLoopbackReference: true,
                IsMinimumPhase: false,
                CalibrationApplied: false,
                LowFrequencyHz: record.LowFrequencyHz,
                HighFrequencyHz: record.HighFrequencyHz,
                Source: CaptureSource.Synthetic,
                MicPeakDbfs: null,
                LoopbackPeakDbfs: null,
                Clipping: null,
                Quality: record.Quality,
                Distortion: record.Distortion,
                CreatedUtc: DateTimeOffset.UtcNow));
        }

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
            Captures: Array.AsReadOnly(documents.ToArray()),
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
