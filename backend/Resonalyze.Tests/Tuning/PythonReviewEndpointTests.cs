using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Review;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T29.3 endpoint: the route refuses a project it cannot serve with a stable code, and it answers the review with
/// 200 and an explicit status — never a 500 — when the Python bench is unavailable. The native flow never depends on it.
/// </summary>
public sealed class PythonReviewEndpointTests
{
    [Fact]
    public void TheReviewEndpoint_RefusesAProjectWithoutASubwoofer()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        var result = PythonReviewEndpoints.Review(new PythonReviewRequest(), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Fact]
    public void TheReviewEndpoint_ReportsAMissingRound()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetCarSetup(new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            Array.AsReadOnly(new[]
            {
                new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, null),
                new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, null),
                new ChannelSetup("mb-r", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, null)
            })));

        var result = PythonReviewEndpoints.Review(new PythonReviewRequest(), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Contains("rodada", JsonSerializer.Serialize(problem.ProblemDetails), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheReportDtoCarriesTheTwoStagesAndTheClassification()
    {
        // The DTO is the contract of the visual comparator: the two stages, the per-position result and the
        // classification must all be present, and no value may be NaN or an infinity.
        PythonReviewReport report = UnavailableReport();
        PythonReviewDto dto = PythonReviewEndpoints.ToDto(report);

        Assert.Equal("Unavailable", dto.Status);
        Assert.False(string.IsNullOrWhiteSpace(dto.Message));
        Assert.Equal("1", dto.ContractVersion);
        Assert.Equal("grave", dto.JunctionClassName);
        Assert.Empty(dto.Calculation);
        Assert.False(dto.Criterion.Compared);
        Assert.Empty(dto.Positions);
        Assert.Null(dto.Divergence);
        Assert.False(string.IsNullOrWhiteSpace(dto.CSharpCriteria));
        Assert.False(string.IsNullOrWhiteSpace(dto.PythonCriteria));
        Assert.False(string.IsNullOrWhiteSpace(dto.SharedOrigin));

        string json = JsonSerializer.Serialize(dto, PythonReviewEndpoints.JsonOptions);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReportDtoCarriesTheTolerancesPerMetric()
    {
        PythonReviewDto dto = PythonReviewEndpoints.ToDto(UnavailableReport());

        Assert.Equal(1e-6, dto.Tolerances.SumDb);
        Assert.Equal(1e-3, dto.Tolerances.SumPhaseDeg);
        Assert.Equal(1e-3, dto.Tolerances.WidthOct);
        Assert.Equal(1e-3, dto.Tolerances.LossDb);
        Assert.Equal(1e-3, dto.Tolerances.DipDb);
        Assert.Equal(1e-3, dto.Tolerances.RobustNullDb);
        Assert.Equal(1e-3, dto.Tolerances.CrossingHz);
        Assert.Equal(1e-3, dto.Tolerances.GroupDelayMs);
        Assert.Equal(1e-3, dto.Tolerances.MarginOct);
    }

    private static PythonReviewReport UnavailableReport() => new(
        PythonReviewStatus.Unavailable,
        "O revisor Python não está disponível: o interpretador não foi encontrado.",
        PythonReviewInput.CurrentVersion,
        "grave",
        PythonReviewTolerances.Default,
        Array.Empty<PythonReviewCandidateComparison>(),
        new PythonReviewCriterionStage(
            Array.Empty<string>(), Array.Empty<string>(), null, null, false, Compared: false),
        Array.Empty<PythonReviewPositionResult>(),
        Divergence: null,
        PythonReview.CSharpCriterionText,
        PythonReview.PythonCriterionText,
        PythonReview.SharedOriginText,
        0.0);
}
