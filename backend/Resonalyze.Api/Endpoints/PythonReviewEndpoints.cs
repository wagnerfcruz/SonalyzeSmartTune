using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Review;

namespace Resonalyze.Api.Endpoints;

/// <summary>Request body for <c>POST /api/review/python/t10</c> (T29).</summary>
/// <param name="RoundId">The round whose captures the junction is read from; the current one when null.</param>
/// <param name="SubChannelId">The subwoofer's channel; the project's only subwoofer when null.</param>
/// <param name="LeftMidbassChannelId">The left midbass; the project's own when null.</param>
/// <param name="RightMidbassChannelId">The right midbass; the project's own when null.</param>
/// <param name="TopN">How many candidates the C# solver delivers; 3 when null.</param>
/// <param name="TapeDistanceCm">The tape distance between the sub and the front, in cm; null when the user gave none.</param>
/// <param name="TapeSigmaMs">The tape prior's standard deviation, in ms; 1.0 when null.</param>
/// <param name="TimeoutMs">The bench's timeout, in ms; the runner's default when null.</param>
public sealed record PythonReviewRequest(
    string? RoundId = null,
    string? SubChannelId = null,
    string? LeftMidbassChannelId = null,
    string? RightMidbassChannelId = null,
    int? TopN = null,
    double? TapeDistanceCm = null,
    double? TapeSigmaMs = null,
    int? TimeoutMs = null);

/// <summary>One metric's comparison as the API shows it (T29).</summary>
public sealed record PythonReviewMetricDto(
    string Metric,
    double? CSharp,
    double? Python,
    double? Difference,
    double Tolerance,
    bool WithinTolerance);

/// <summary>One curve's comparison as the API shows it (T29).</summary>
public sealed record PythonReviewCurveDto(
    double? MaxDifference,
    int Bins,
    int BinsBeyondTolerance,
    double Tolerance,
    bool WithinTolerance);

/// <summary>One point's comparison as the API shows it (T29).</summary>
public sealed record PythonReviewPointDto(
    string Side,
    string PointId,
    string Position,
    IReadOnlyList<PythonReviewMetricDto> Metrics,
    PythonReviewCurveDto SumDb,
    PythonReviewCurveDto SumPhaseDeg,
    bool WithinTolerance);

/// <summary>One candidate's comparison as the API shows it (T29).</summary>
public sealed record PythonReviewCandidateDto(
    string Key,
    IReadOnlyList<PythonReviewMetricDto> Metrics,
    IReadOnlyList<PythonReviewPointDto> Points,
    bool WithinTolerance);

/// <summary>The second stage as the API shows it (T29).</summary>
public sealed record PythonReviewCriterionDto(
    IReadOnlyList<string> CSharpOrder,
    IReadOnlyList<string> PythonOrder,
    string? CSharpChosen,
    string? PythonChosen,
    bool Agrees,
    bool Compared);

/// <summary>One position's result as the API shows it (T29).</summary>
public sealed record PythonReviewPositionDto(
    string Position,
    IReadOnlyList<string> CSharpOrder,
    IReadOnlyList<string> PythonOrder,
    string? CSharpChosen,
    string? PythonChosen,
    bool Agrees,
    bool WithinTolerance);

/// <summary>The tolerances as the API shows them (T29).</summary>
public sealed record PythonReviewTolerancesDto(
    double SumDb,
    double SumPhaseDeg,
    double WidthOct,
    double LossDb,
    double DipDb,
    double RobustNullDb,
    double CrossingHz,
    double GroupDelayMs,
    double MarginOct);

/// <summary>The dual-engine review as the API shows it (T29): the two stages, the per-position result and the
/// classification of any divergence.</summary>
/// <param name="Status">"Ok", "Unavailable" or "Failed".</param>
/// <param name="Message">The reason in Portuguese when the bench did not answer; null otherwise.</param>
/// <param name="ContractVersion">The contract's version both engines read.</param>
/// <param name="JunctionClassName">The junction's class name.</param>
/// <param name="Tolerances">The tolerances the comparison used.</param>
/// <param name="Calculation">The first stage: the sum of the same adjustment, per candidate and per point.</param>
/// <param name="Criterion">The second stage: the ordering of the same candidates, per engine.</param>
/// <param name="Positions">The result per physical position.</param>
/// <param name="Divergence">"Calculation", "Criterion" or null when the engines agree.</param>
/// <param name="CSharpCriteria">The C# engine's criterion, in Portuguese.</param>
/// <param name="PythonCriteria">The Python bench's criterion, in Portuguese.</param>
/// <param name="SharedOrigin">Where the two engines' formulas come from, in Portuguese.</param>
/// <param name="ElapsedMs">How long the bench took, in ms.</param>
public sealed record PythonReviewDto(
    string Status,
    string? Message,
    string ContractVersion,
    string JunctionClassName,
    PythonReviewTolerancesDto Tolerances,
    IReadOnlyList<PythonReviewCandidateDto> Calculation,
    PythonReviewCriterionDto Criterion,
    IReadOnlyList<PythonReviewPositionDto> Positions,
    string? Divergence,
    string CSharpCriteria,
    string PythonCriteria,
    string SharedOrigin,
    double ElapsedMs);

/// <summary>
/// <c>POST /api/review/python/t10</c> (T29): runs the C# engine and the Python bench over the same contract and returns
/// the two-stage comparison. The native flow never depends on it — a missing interpreter is a state the report carries,
/// answered with 200 and <c>status: "Unavailable"</c>, never a 500.
/// </summary>
public static class PythonReviewEndpoints
{
    /// <summary>Problem code of a request the project cannot serve.</summary>
    public const string InvalidRequestCode = "INVALID_REQUEST";

    /// <summary>Problem code of a missing channel or round.</summary>
    public const string UnknownChannelCode = "UNKNOWN_CHANNEL";

    /// <summary>Problem code of a sum that the summability rule refuses.</summary>
    public const string RefusedSumCode = "REFUSED_SUM";

    /// <summary>Response JSON options matching the other endpoint modules.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    /// <summary>Maps the review route.</summary>
    public static IEndpointRouteBuilder MapPythonReviewEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/review/python/t10", (PythonReviewRequest? body, WizardSessionState state) =>
            Review(body, state));
        return endpoints;
    }

    /// <summary>Runs the review for the open project.</summary>
    public static Results<JsonHttpResult<PythonReviewDto>, ProblemHttpResult> Review(
        PythonReviewRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (TryReview(request, state, out PythonReviewReport? report, out ProblemHttpResult? problem))
        {
            return TypedResults.Json(ToDto(report!), JsonOptions, statusCode: StatusCodes.Status200OK);
        }

        return problem!;
    }

    /// <summary>
    /// The review itself, for a caller that needs the report rather than the DTO — the guided decision (T30) plans its
    /// trial from the same two engines. False when the project cannot be served, with the problem to answer with.
    /// </summary>
    /// <param name="request">The review's request; null reads the current round and the project's own channels.</param>
    /// <param name="state">The open project.</param>
    /// <param name="report">The review's report, when it ran.</param>
    /// <param name="problem">The refusal, when the project cannot be served.</param>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is null.</exception>
    public static bool TryReview(
        PythonReviewRequest? request,
        WizardSessionState state,
        out PythonReviewReport? report,
        out ProblemHttpResult? problem)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new PythonReviewRequest();
        report = null;
        problem = null;

        // A non-positive timeout would reach WaitForExit as −1 (an infinite wait) or as a value below it (a thrown
        // exception): it is refused here, before the sweep and before the bench, with the reason in Portuguese.
        if (request.TimeoutMs is { } timeout && timeout <= 0)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Tempo limite inválido", InvalidRequestCode,
                $"O tempo limite do revisor Python precisa ser positivo, em milissegundos; recebi " +
                $"{timeout.ToString(System.Globalization.CultureInfo.InvariantCulture)} ms.");
            return false;
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);

        string? roundId = request.RoundId ?? project.Rounds.OrderBy(round => round.CreatedUtc).LastOrDefault()?.Id;
        if (string.IsNullOrWhiteSpace(roundId))
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem rodada", InvalidRequestCode,
                "O projeto ainda não tem nenhuma rodada de medição.");
            return false;
        }

        ChannelSetup? sub = WizardEndpoints.ResolveChannel(
            project, request.SubChannelId, ChannelRole.Subwoofer, ChannelSide.Mono);
        if (sub is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem subwoofer", UnknownChannelCode,
                "O projeto não tem um canal de subwoofer.");
            return false;
        }

        ChannelSetup? left = WizardEndpoints.ResolveChannel(
            project, request.LeftMidbassChannelId, ChannelRole.Midbass, ChannelSide.Left);
        ChannelSetup? right = WizardEndpoints.ResolveChannel(
            project, request.RightMidbassChannelId, ChannelRole.Midbass, ChannelSide.Right);
        if (left is null || right is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem midbass", UnknownChannelCode,
                "O projeto não tem os dois canais de midbass, esquerdo e direito.");
            return false;
        }

        DeviceProfile profile = snapshot.Profile;
        ChannelConfig? subConfig = project.ChannelConfigFor(project.ConfigVersionOfRound(roundId)?.Id, sub.ChannelId);
        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);

        var refusals = new List<WizardEndpoints.SideRefusal>();
        Dictionary<string, CaptureDocument> CaptureSet(ChannelSetup channel) =>
            WizardEndpoints.CapturesByPoint(documents, roundId, channel.ChannelId, refusals,
                capture => capture.HasLoopbackReference
                    ? WizardEndpoints.UnavailableReason(
                        project, documents, roundId, capture, profile, JunctionClass.Bass)
                    : "a captura não tem referência temporal de loopback.");

        var subPoints = CaptureSet(sub);
        var leftPoints = CaptureSet(left);
        var rightPoints = CaptureSet(right);
        string? incomplete = WizardEndpoints.MandatoryPointsRefusal(
            subPoints, leftPoints, rightPoints, left.ChannelId, right.ChannelId, refusals);
        if (incomplete is not null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Capturas insuficientes", InvalidRequestCode, incomplete);
            return false;
        }

        WizardEndpoints.BuiltSide leftBuilt = WizardEndpoints.PairCaptures(
            project, documents, roundId, left, profile, subPoints, leftPoints);
        WizardEndpoints.BuiltSide rightBuilt = WizardEndpoints.PairCaptures(
            project, documents, roundId, right, profile, subPoints, rightPoints);
        if (leftBuilt.Refusals.Count > 0 || rightBuilt.Refusals.Count > 0)
        {
            string detail = string.Join(" | ", leftBuilt.Refusals.Concat(rightBuilt.Refusals)
                .Select(WizardEndpoints.DescribeRefusal));
            problem = ApiProblems.Create(StatusCodes.Status400BadRequest, "Junção indisponível", RefusedSumCode, detail);
            return false;
        }

        string? versionId = project.ConfigVersionOfRound(roundId)?.Id;
        ChannelConfig? leftConfig = project.ChannelConfigFor(versionId, left.ChannelId);
        ChannelConfig? rightConfig = project.ChannelConfigFor(versionId, right.ChannelId);
        JunctionSide leftSide = leftBuilt.Side with
        {
            SideDelayMs = leftConfig?.DelayMs ?? 0.0,
            Filters = new MidbassFilters(leftConfig?.HighPass, leftConfig?.LowPass)
        };
        JunctionSide rightSide = rightBuilt.Side with
        {
            SideDelayMs = rightConfig?.DelayMs ?? 0.0,
            Filters = new MidbassFilters(rightConfig?.HighPass, rightConfig?.LowPass)
        };

        var filters = new SubFilters(
            SubHighPass: subConfig?.HighPass,
            SubLowPass: subConfig?.LowPass,
            MidbassHighPass: leftConfig?.HighPass,
            MidbassLowPass: leftConfig?.LowPass,
            SubLevelHighDb: profile.Grid.Gain.MaxDb);

        var solveRequest = new SubSolveRequest(
            Left: leftSide,
            Right: rightSide,
            Filters: filters,
            Profile: profile,
            Front: new FrontBlock(WizardEndpoints.LargestInternalDelayMs(
                project, project.ConfigVersionOfRound(roundId)?.Id, sub.ChannelId)),
            JunctionClass: JunctionClass.Bass,
            Tape: request.TapeDistanceCm is { } distance
                ? new TapePrior(distance, request.TapeSigmaMs is { } sigma && sigma > 0
                    ? sigma
                    : JunctionConstants.TapeSigmaMs)
                : null,
            TopN: request.TopN is { } top && top > 0 ? top : 3);

        // The C# solver's own candidates are the ones both engines evaluate: the review audits the engine's own answer,
        // not a set the caller invented.
        SubSolveResult solution = SubIntegrationSolver.Solve(solveRequest);
        var candidates = new List<PythonReviewCandidate>(solution.Top.Count);
        foreach (SubCandidate candidate in solution.Top)
        {
            candidates.Add(new PythonReviewCandidate(
                Key: CandidateKeyOf(candidate),
                FrontShiftTicks: candidate.FrontShiftTicks,
                SubInvert: candidate.SubInvert,
                SubLevelDb: candidate.SubLevelDb,
                RotationDegrees: candidate.RotationDegrees,
                AllPass: candidate.AllPass));
        }

        PythonReviewInput input = PythonReviewContract.Build(solveRequest, candidates);
        report = PythonReview.Run(input, solveRequest, timeoutMs: request.TimeoutMs);
        return true;
    }

    /// <summary>
    /// The candidate's stable key (T29): the delay, the polarity, the level AND the rotation and all-pass it dials, so
    /// two candidates that share (ticks, polarity, level) but differ in phase control never collide in the contract's
    /// dictionary or in the report's comparison. The format mirrors the solver's own <c>CandidateKey</c>.
    /// </summary>
    /// <param name="candidate">The solver's candidate.</param>
    /// <exception cref="ArgumentNullException"><paramref name="candidate"/> is null.</exception>
    public static string CandidateKeyOf(SubCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        string rotation = (candidate.RotationDegrees ?? 0.0)
            .ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
        string allPass = candidate.AllPass is { } setting
            ? string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{setting.Order}:{setting.FrequencyHz.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}:" +
                $"{setting.Q.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}")
            : "0:0.000:0.000";
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{candidate.FrontShiftTicks}|{(candidate.SubInvert ? 1 : 0)}|" +
            $"{candidate.SubLevelDb.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}|" +
            $"{rotation}|{allPass}");
    }

    /// <summary>The report as the API shows it (T29).</summary>
    public static PythonReviewDto ToDto(PythonReviewReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return new PythonReviewDto(
            report.Status.ToString(),
            report.Message,
            report.ContractVersion,
            report.JunctionClassName,
            new PythonReviewTolerancesDto(
                report.Tolerances.SumDb,
                report.Tolerances.SumPhaseDeg,
                report.Tolerances.WidthOct,
                report.Tolerances.LossDb,
                report.Tolerances.DipDb,
                report.Tolerances.RobustNullDb,
                report.Tolerances.CrossingHz,
                report.Tolerances.GroupDelayMs,
                report.Tolerances.MarginOct),
            Array.AsReadOnly(report.Calculation.Select(ToCandidateDto).ToArray()),
            new PythonReviewCriterionDto(
                report.Criterion.CSharpOrder,
                report.Criterion.PythonOrder,
                report.Criterion.CSharpChosen,
                report.Criterion.PythonChosen,
                report.Criterion.Agrees,
                report.Criterion.Compared),
            Array.AsReadOnly(report.Positions.Select(ToPositionDto).ToArray()),
            report.Divergence?.ToString(),
            report.CSharpCriteria,
            report.PythonCriteria,
            report.SharedOrigin,
            report.ElapsedMs);
    }

    private static PythonReviewCandidateDto ToCandidateDto(PythonReviewCandidateComparison entry) => new(
        entry.Key,
        Array.AsReadOnly(entry.Metrics.Select(ToMetricDto).ToArray()),
        Array.AsReadOnly(entry.Points.Select(ToPointDto).ToArray()),
        entry.WithinTolerance);

    private static PythonReviewPointDto ToPointDto(PythonReviewPointComparison point) => new(
        point.Side,
        point.PointId,
        point.Position,
        Array.AsReadOnly(point.Metrics.Select(ToMetricDto).ToArray()),
        ToCurveDto(point.SumDb),
        ToCurveDto(point.SumPhaseDeg),
        point.WithinTolerance);

    private static PythonReviewMetricDto ToMetricDto(PythonReviewMetricComparison metric) => new(
        metric.Metric,
        metric.CSharp,
        metric.Python,
        metric.Difference,
        metric.Tolerance,
        metric.WithinTolerance);

    private static PythonReviewCurveDto ToCurveDto(PythonReviewCurveComparison curve) => new(
        curve.MaxDifference,
        curve.Bins,
        curve.BinsBeyondTolerance,
        curve.Tolerance,
        curve.WithinTolerance);

    private static PythonReviewPositionDto ToPositionDto(PythonReviewPositionResult position) => new(
        position.Position,
        position.CSharpOrder,
        position.PythonOrder,
        position.CSharpChosen,
        position.PythonChosen,
        position.Agrees,
        position.WithinTolerance);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }
}
