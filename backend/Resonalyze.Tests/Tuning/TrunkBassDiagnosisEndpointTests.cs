using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Diagnosis;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Synthetic;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtask 14.3 (Req. 19): the <c>POST /api/wizard/diagnose-trunk-bass</c> route — its boundaries, the ProblemDetails it
/// returns in Portuguese, and the shape of the answer over the synthetic car. The handler is static, so the tests call it
/// without a server.
/// </summary>
public sealed class TrunkBassDiagnosisEndpointTests
{
    // ---------------------------------------------------------------------------------------------------------------
    // Boundaries — each is a 400 ProblemDetails with its own code, before any diagnosis runs
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void WithNoRoundTheRouteRefuses()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        var result = WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Equal(WizardEndpoints.DiagnoseNoRoundCode, problem.ProblemDetails.Extensions["codigo"]);
        Assert.False(string.IsNullOrWhiteSpace(problem.ProblemDetails.Extensions["mensagem"]?.ToString()));
    }

    [Fact]
    public void ARoundThatDoesNotExistIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.DiagnoseTrunkBass(
            new DiagnoseTrunkBassRequest(RoundId: "no-such-round"), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.DiagnoseNoRoundCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void ANonFiniteSubAdjustmentIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.DiagnoseTrunkBass(
            new DiagnoseTrunkBassRequest(SubAdjustDb: double.NaN), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.DiagnoseInvalidSubAdjustCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AProjectWithoutASubwooferIsRefused()
    {
        WizardSessionState state = Baseline(mutate: documents =>
            documents.Where(document => document.ChannelId != "sub").ToArray());

        var result = WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.UnknownChannelCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AProjectWithoutBothMidbassesIsRefused()
    {
        WizardSessionState state = Baseline(mutate: documents =>
            documents.Where(document => document.ChannelId != "mb-r").ToArray());

        var result = WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.UnknownChannelCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AnIncompleteRoundIsRefusedWithTheMissingPoints()
    {
        // The subwoofer needs at least three usable points; one is not enough for the junction.
        WizardSessionState state = Baseline(mutate: documents =>
            documents.Where(document => document.ChannelId != "sub" || document.PointId == "p5").ToArray());

        var result = WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.InvalidRequestCode, problem.ProblemDetails.Extensions["codigo"]);
        Assert.Contains("incompleta", problem.ProblemDetails.Detail);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The answer over the synthetic car
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheRouteAnswersWithOrderedFindingsAndTheResidualDelay()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state);

        JsonHttpResult<TrunkBassDiagnosisDto> success = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(result.Result);
        Assert.Equal(200, success.StatusCode);
        TrunkBassDiagnosisDto dto = success.Value!;

        Assert.NotEmpty(dto.Findings);
        Assert.All(dto.Findings, finding =>
        {
            Assert.False(string.IsNullOrWhiteSpace(finding.Cause));
            Assert.False(string.IsNullOrWhiteSpace(finding.Title));
            Assert.False(string.IsNullOrWhiteSpace(finding.Detail));
            Assert.False(string.IsNullOrWhiteSpace(finding.Action));
            Assert.NotNull(finding.Harmonics);
        });

        // Req. 19.12: priority ascending, and the severity descending inside one priority.
        for (int i = 1; i < dto.Findings.Count; i++)
        {
            DiagnosisFindingDto previous = dto.Findings[i - 1];
            DiagnosisFindingDto current = dto.Findings[i];
            Assert.True(
                previous.Priority < current.Priority ||
                (previous.Priority == current.Priority && previous.Severity >= current.Severity),
                $"finding {i} ('{current.Cause}') is out of order after '{previous.Cause}'");
        }

        // Req. 19.14: the residual delay travels with the answer, and the localization is stated in Portuguese.
        Assert.False(string.IsNullOrWhiteSpace(dto.LocationStatement));
        Assert.Contains(dto.Location, new[]
        {
            nameof(DiagnosisLocation.RobustJunctionPredicted),
            nameof(DiagnosisLocation.FrontalConfirmedByListening),
            nameof(DiagnosisLocation.Undetermined)
        });
    }

    [Fact]
    public void TheListeningReportIsTheOnlyWayToAConfirmedFrontalLocalization()
    {
        WizardSessionState state = Baseline();

        var predicted = WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state);
        var confirmed = WizardEndpoints.DiagnoseTrunkBass(
            new DiagnoseTrunkBassRequest(FrontalConfirmedByListening: true), state);

        TrunkBassDiagnosisDto withoutEar =
            Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(predicted.Result).Value!;
        TrunkBassDiagnosisDto withEar =
            Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(confirmed.Result).Value!;

        Assert.NotEqual(nameof(DiagnosisLocation.FrontalConfirmedByListening), withoutEar.Location);
        Assert.DoesNotContain("confirmada por escuta", withoutEar.LocationStatement);
        Assert.Equal(nameof(DiagnosisLocation.FrontalConfirmedByListening), withEar.Location);
        Assert.Contains("confirmada por escuta", withEar.LocationStatement);
    }

    [Fact]
    public void TheSameProjectAnswersTheSameDiagnosisTwice()
    {
        WizardSessionState state = Baseline();

        TrunkBassDiagnosisDto first = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state).Result).Value!;
        TrunkBassDiagnosisDto second = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state).Result).Value!;

        Assert.Equal(
            first.Findings.Select(finding => (finding.Cause, finding.Priority, finding.Severity, finding.Action)),
            second.Findings.Select(finding => (finding.Cause, finding.Priority, finding.Severity, finding.Action)));
        Assert.Equal(first.Location, second.Location);
        Assert.Equal(first.ResidualGroupDelayMs, second.ResidualGroupDelayMs);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Fixtures
    // ---------------------------------------------------------------------------------------------------------------

    private static WizardSessionState Baseline(
        Func<IReadOnlyList<CaptureDocument>, IReadOnlyList<CaptureDocument>>? mutate = null)
    {
        IReadOnlyList<CaptureDocument> documents = WizardSolveProject.Captures(
            StegTrunkCarFactory.DefaultSeed, includePassenger: false);
        if (mutate is not null)
        {
            documents = mutate(documents);
        }

        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Document(documents));
        return state;
    }

    private static ProjectDocument Document(IReadOnlyList<CaptureDocument> captures)
    {
        var channels = captures
            .Select(capture => capture.ChannelId)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .Select((id, index) => new ChannelSetup(id, id, index + 1, ResolveRole(id), ResolveSide(id), 95.0))
            .ToArray();

        var configs = channels
            .Select(channel => new ChannelConfig(
                channel.ChannelId, 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty))
            .ToArray();

        var car = new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(channels));
        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null, Array.AsReadOnly(configs));
        var round = new RoundDocument(
            WizardSolveFixture.RoundId, "v0", 48_000, CaptureSource.Synthetic, DateTimeOffset.UtcNow);

        return new ProjectDocument(
            ProjectDocument.CurrentFormatVersion,
            "diagnosis-endpoint",
            "Diagnóstico do porta-malas",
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
