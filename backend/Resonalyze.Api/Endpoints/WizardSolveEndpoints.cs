using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Api.Endpoints;

/// <summary>Request body for <c>POST /api/wizard/solve</c> (Req. 16.5, 16.9).</summary>
/// <param name="RoundId">The round to solve; the project's latest when null.</param>
/// <param name="Intent">"NewTuning" for a fresh solution, "ExistingPreset" to reference one that exists (Req. 16.9).</param>
/// <param name="PresetConfigVersionId">The existing preset's configuration version; required with "ExistingPreset".</param>
/// <param name="IncludeRearFill">Whether the rear channels take part; true by default (Req. 17.1).</param>
/// <param name="SubAdjustDb">The user's subwoofer level over the target, limited to ±6 dB (Req. 18.6).</param>
public sealed record SolveRequest(
    string? RoundId = null,
    PresetIntent Intent = PresetIntent.NewTuning,
    string? PresetConfigVersionId = null,
    bool IncludeRearFill = true,
    int? TopN = null,
    int? BassPairs = null, string? VariantId = null, double SubAdjustDb = 0.0);

/// <summary>One sheet row as the API shows it (design C4).</summary>
public sealed record SheetRowDto(
    string ChannelId,
    string ChannelName,
    double DelayMs,
    double DelayCm,
    bool Invert,
    double? RotationDegrees,
    AllPassDto? AllPass,
    FilterDto? HighPass,
    FilterDto? LowPass,
    double GainDb, DeclaredPeqBank? PeqBank);

/// <summary>One junction's metrics as the API shows them (Req. 16.5).</summary>
public sealed record JunctionReportDto(
    string Junction,
    string Name,
    double CrossingHz,
    double WorstMarginOct,
    double MedianWidthOct,
    double WorstLossDb,
    double MedianLossDb,
    int Candidates, double? PowerSumDb, IReadOnlyList<CurveValue> PredictedSumDb);

/// <summary>The driver's loss at one junction under the "Ambos" preset (Req. 3.6).</summary>
public sealed record DriverLossDto(string Junction, double MarginLossOct, double SumLossDeltaDb);

/// <summary>One preset as the API shows it; <paramref name="Level"/> is its level report (Req. 18), null without one.</summary>
public sealed record PresetDto(
    string Kind,
    IReadOnlyList<SheetRowDto> Sheet,
    IReadOnlyList<JunctionReportDto> Junctions,
    IReadOnlyList<DriverLossDto>? DriverLoss, RearFillDto? RearFill, LevelReport? Level = null);

/// <summary>A capture to redo (Req. 16.2).</summary>
public sealed record CaptureIssueDto(string ChannelId, string PointId, string Reason, string Code);

/// <summary>One rear channel's plan as the API shows it (Req. 17).</summary>
public sealed record RearChannelPlanDto(
    string ChannelId,
    double DelayMs,
    double GainDb,
    FilterDto HighPass,
    double EffectiveOffsetMs,
    bool Capped,
    bool InvadesStage, double AbsoluteGainDb, double FrontArrivalMs, double RearArrivalMs);

/// <summary>The rear fill as the API shows it.</summary>
public sealed record RearFillDto(IReadOnlyList<RearChannelPlanDto> Channels);

/// <summary>The wizard's whole answer as the API shows it (Req. 16.5); <c>Level</c> is the driver's preset's level report.</summary>
public sealed record SolveDto(
    string SolutionId,
    string Status,
    IReadOnlyList<PresetDto> Presets,
    IReadOnlyList<SubCandidateDto> SubCandidates,
    IReadOnlyList<JunctionCandidatesDto> Crossovers,
    RearFillDto? RearFill,
    IReadOnlyList<WizardMessageDto> Warnings,
    IReadOnlyList<CaptureIssueDto> Blocking,
    string DecisionLog,
    string Intent,
    string? PresetConfigVersionId,
    string? RoundConfigVersionId, string? BaseConfigVersionId, string? VariantId, IReadOnlyDictionary<string, IReadOnlyList<string>>? PredictionGroups,
    LevelReport? Level = null);

/// <summary>
/// <c>POST /api/wizard/solve</c> (Req. 16.5): builds the round's inputs from the open project and hands them to
/// <see cref="TuningWizardService"/>. The handler is static so a test calls it without a server.
/// </summary>
public static partial class WizardEndpoints
{
    /// <summary>Problem code of a request the project cannot serve at all.</summary>
    public const string SolveNoRoundCode = "SOLVE_NO_ROUND";

    /// <summary>Problem code of an existing-preset intent without its version (Req. 16.9).</summary>
    public const string SolveMissingPresetVersionCode = "SOLVE_MISSING_PRESET_VERSION";

    /// <summary>Problem code of a preset version the project does not have.</summary>
    public const string SolveUnknownPresetVersionCode = "SOLVE_UNKNOWN_PRESET_VERSION";

    /// <summary>Problem code of a solve whose bass budget would certify nothing.</summary>
    public const string SolveNoBassEvaluationCode = "SOLVE_NO_BASS_EVALUATION";

    /// <summary>Problem code of a subwoofer adjustment that is not a finite number.</summary>
    public const string SolveInvalidSubAdjustCode = "SOLVE_INVALID_SUB_ADJUST";

    /// <summary>Maps the solve endpoint.</summary>
    public static IEndpointRouteBuilder MapSolveEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/wizard/solve",
            (SolveRequest? request, WizardSessionState state, CancellationToken cancellation) =>
                Solve(request, state, ports: null, cancellation));
        return endpoints;
    }

    /// <summary>Resolves the whole solution for the open project.</summary>
    public static Results<JsonHttpResult<SolveDto>, ProblemHttpResult> Solve(
        SolveRequest? request, WizardSessionState state) => Solve(request, state, ports: null);

    /// <summary>The same handler with the engines replaced, so a test does not pay the whole solver search.</summary>
    public static Results<JsonHttpResult<SolveDto>, ProblemHttpResult> Solve(
        SolveRequest? request, WizardSessionState state, PlannerPorts? ports, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new SolveRequest();

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);

        string? roundId = request.RoundId ?? project.Rounds.OrderBy(round => round.CreatedUtc).LastOrDefault()?.Id;
        if (string.IsNullOrWhiteSpace(roundId) || project.Round(roundId) is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem rodada", SolveNoRoundCode,
                "A rodada de medição solicitada não existe no projeto.");
        }

        // An existing preset must name its version explicitly, independently of the round's raw version (Req. 16.9).
        if (request.Intent == PresetIntent.ExistingPreset)
        {
            if (string.IsNullOrWhiteSpace(request.PresetConfigVersionId))
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Versão do preset não informada", SolveMissingPresetVersionCode,
                    "Ao referenciar um acerto existente, informe a versão de configuração dele.");
            }

            if (project.ConfigVersion(request.PresetConfigVersionId) is null)
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Versão do preset desconhecida", SolveUnknownPresetVersionCode,
                    $"O projeto não tem a versão de configuração '{request.PresetConfigVersionId}'.");
            }
        }

        if (request.BassPairs is <= 0)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Orçamento inválido", SolveNoBassEvaluationCode,
                "A junção do grave precisa de ao menos uma avaliação completa: sem pares a proteção da margem do grave " +
                "não pode ser conferida.");
        }

        if (request.TopN is <= 0)
            return ApiProblems.Create(StatusCodes.Status400BadRequest, "Quantidade inválida", "SOLVE_INVALID_TOP_N",
                "A quantidade de candidatos precisa ser positiva.");

        // The level planner refuses a non-finite adjustment outright (Req. 18.6); the route says so in Portuguese instead.
        if (!double.IsFinite(request.SubAdjustDb))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Ajuste do sub inválido", SolveInvalidSubAdjustCode,
                "O ajuste do sub precisa ser um número finito; o valor recebido não é.");
        }

        VariantDocument? variant = null;
        if (request.VariantId is { } variantId)
        {
            variant = snapshot.Variants.FirstOrDefault(v => v.Id == variantId);
            if (variant is null)
                return ApiProblems.Create(StatusCodes.Status400BadRequest, "Variante desconhecida", "SOLVE_UNKNOWN_VARIANT",
                    "A variante solicitada não existe no projeto.");
        }

        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);

        var inputs = new WizardInputs(
            project,
            roundId,
            project.ConfigVersionOfRound(roundId)?.Id,
            snapshot.Profile,
            snapshot.Car.ListeningPosition,
            request.IncludeRearFill,
            snapshot.Target,
            request.SubAdjustDb,
            snapshot.EnvelopeMap);

        var options = new PlannerOptions(
            TopN: request.TopN ?? 3,
            BassFullEvaluations: request.BassPairs ?? PlannerOptions.DefaultBassFullEvaluations);

        WizardSolution solution = state.Solves.GetOrSolve(
            snapshot,
            new SolveQuestion(roundId, request.Intent, request.PresetConfigVersionId, request.IncludeRearFill,
                request.SubAdjustDb, variant?.Id, ports),
            options,
            used => TuningWizardService.Solve(
                inputs, documents, request.Intent, request.PresetConfigVersionId, ports, used, variant, cancellation));

        return TypedResults.Json(ToSolveDto(solution), JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>Projects the domain solution onto the API's own DTOs.</summary>
    public static SolveDto ToSolveDto(WizardSolution solution)
    {
        ArgumentNullException.ThrowIfNull(solution);

        var presets = new List<PresetDto>(solution.Presets.Count);
        foreach (Preset preset in solution.Presets)
        {
            var sheet = new List<SheetRowDto>(preset.Sheet.Count);
            foreach (SheetRow row in preset.Sheet)
            {
                sheet.Add(new SheetRowDto(
                    row.ChannelId,
                    row.ChannelName,
                    row.DelayMs,
                    row.DelayCm,
                    row.Invert,
                    row.RotationDegrees,
                    row.AllPass is { } allPass ? new AllPassDto(allPass.Order, allPass.FrequencyHz, allPass.Q) : null,
                    row.HighPass is { } hp ? new FilterDto(hp.Family.ToString(), hp.SlopeDbPerOctave, hp.FrequencyHz) : null,
                    row.LowPass is { } lp ? new FilterDto(lp.Family.ToString(), lp.SlopeDbPerOctave, lp.FrequencyHz) : null,
                    row.GainDb, row.PeqBank));
            }

            var junctions = new List<JunctionReportDto>(preset.Junctions.Count);
            foreach (JunctionReport junction in preset.Junctions)
            {
                junctions.Add(new JunctionReportDto(
                    junction.Junction,
                    junction.Name,
                    junction.CrossingHz,
                    junction.Score.MarginOct,
                    junction.Score.MedianWidthOct,
                    junction.Score.WorstLossDb,
                    junction.Score.MedianLossDb,
                    junction.Candidates, junction.PowerSumDb, junction.Score.PredictedSumDb));
            }

            IReadOnlyList<DriverLossDto>? loss = preset.DriverLoss is { } entries
                ? Array.AsReadOnly(entries
                    .Select(entry => new DriverLossDto(entry.Junction, entry.MarginLossOct, entry.SumLossDeltaDb))
                    .ToArray())
                : null;

            presets.Add(new PresetDto(preset.Kind.ToString(), Array.AsReadOnly(sheet.ToArray()),
                Array.AsReadOnly(junctions.ToArray()), loss, RearDto(preset.RearFill), preset.Level));
        }

        var subCandidates = new List<SubCandidateDto>(solution.SubCandidates.Count);
        foreach (SubCandidate candidate in solution.SubCandidates)
        {
            subCandidates.Add(ToSubCandidateDto(candidate));
        }

        var crossovers = new List<JunctionCandidatesDto>(solution.Crossovers.Count);
        foreach (JunctionCandidates junction in solution.Crossovers)
        {
            crossovers.Add(ToJunctionCandidatesDto(junction));
        }

        var warnings = new List<WizardMessageDto>(solution.Warnings.Count);
        foreach (WizardMessage message in solution.Warnings)
        {
            warnings.Add(new WizardMessageDto(message.Code, message.Severity.ToString(), message.Message, message.Junction));
        }

        var blocking = new List<CaptureIssueDto>(solution.Blocking.Count);
        foreach (CaptureIssue issue in solution.Blocking)
        {
            blocking.Add(new CaptureIssueDto(issue.ChannelId, issue.PointId, issue.Reason, issue.Code));
        }

        return new SolveDto(
            solution.SolutionId,
            solution.Status.ToString(),
            Array.AsReadOnly(presets.ToArray()),
            Array.AsReadOnly(subCandidates.ToArray()),
            Array.AsReadOnly(crossovers.ToArray()),
            RearDto(solution.RearFill),
            Array.AsReadOnly(warnings.ToArray()),
            Array.AsReadOnly(blocking.ToArray()),
            solution.DecisionLog,
            solution.SessionIntent.ToString(),
            solution.PresetConfigVersionId,
            solution.RoundConfigVersionId, solution.BaseConfigVersionId, solution.VariantId, solution.PredictionGroups,
            solution.Level);
    }

    private static RearFillDto? RearDto(RearFillReport? report) => report is { } fill
            ? new RearFillDto(Array.AsReadOnly(fill.Channels
                .Select(plan => new RearChannelPlanDto(
                    plan.ChannelId,
                    plan.DelayMs,
                    plan.GainDb,
                    new FilterDto(plan.HighPass.Family.ToString(), plan.HighPass.SlopeDbPerOctave, plan.HighPass.FrequencyHz),
                    plan.EffectiveOffsetMs,
                    plan.Capped,
                    plan.InvadesStage, plan.AbsoluteGainDb, plan.FrontArrivalMs, plan.RearArrivalMs))
                .ToArray()))
            : null;
}
