using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Api.Endpoints;

/// <summary>Request body for <c>POST /api/wizard/export</c> (Req. 21.7).</summary>
/// <param name="RoundId">The round the solution is read from; the project's latest when null.</param>
/// <param name="PresetKind">Which preset to export: "Driver" (the default) or "Both".</param>
/// <param name="Intent">A new tuning or a reference to an existing preset (Req. 16.9).</param>
/// <param name="PresetConfigVersionId">The existing preset's version; required with "ExistingPreset".</param>
/// <param name="IncludeRearFill">Whether the rear channels take part; true by default.</param>
/// <param name="SubAdjustDb">The user's subwoofer level over the target, limited to ±6 dB.</param>
/// <param name="CandidateId">The subwoofer candidate the user applied, by rank ("1", "2", "3") or stable id; null
/// exports the best candidate's sheet. The export must write the sheet the user chose, not the best one's, so the two
/// files and the recorded version always match what the sheet screen showed (Req. 21.3, 21.7).</param>
/// <param name="ConfirmCycleSkip">The user confirmed the Salto_de_Ciclo the applied candidate is labelled with. An
/// export of a labelled candidate without it is refused with HTTP 409, exactly as the application is.</param>
public sealed record ExportSheetRequest(
    string? RoundId = null,
    string PresetKind = nameof(Resonalyze.Tuning.Wizard.PresetKind.Driver),
    PresetIntent Intent = PresetIntent.NewTuning,
    string? PresetConfigVersionId = null,
    bool IncludeRearFill = true,
    double SubAdjustDb = 0.0,
    string? CandidateId = null,
    bool ConfirmCycleSkip = false);

/// <summary>The two files of an export and the version they became (Req. 21.7).</summary>
/// <param name="SolutionId">The solution the sheet came from.</param>
/// <param name="PresetKind">Which preset the sheet is.</param>
/// <param name="ConfigVersionId">The version the sheet was recorded as, v{n+1}.</param>
/// <param name="ConfigVersionSequence">Its number.</param>
/// <param name="Json">The sheet as JSON.</param>
/// <param name="Csv">The same sheet as CSV.</param>
/// <param name="JsonFileName">The JSON file's suggested name.</param>
/// <param name="CsvFileName">The CSV file's suggested name.</param>
/// <param name="Sheet">The structured sheet the files were written from (Req. 21.10).</param>
public sealed record ExportSheetDto(
    string SolutionId,
    string PresetKind,
    string ConfigVersionId,
    int ConfigVersionSequence,
    string Json,
    string Csv,
    string JsonFileName,
    string CsvFileName,
    DspSheetDto Sheet);

/// <summary>A metric as the API shows it: unit, value or the reason it is unavailable (Req. 21.10).</summary>
/// <param name="ReasonCode">A stable English code naming why the reading is unavailable, e.g. <c>LAW_NOT_VERIFIED</c> when
/// the profile's own law is unverified and <c>NOT_PROPOSED</c> when it is verified but nothing was proposed. A screen
/// branches on this instead of reading the Portuguese reason (Req. 21.5).</param>
public sealed record SheetMetricDto(
    string Key, string Label, string? Unit, double? Value, string? Reason, string Display, string? ReasonCode = null);

/// <summary>The structured result behind the sheet (Req. 21.10).</summary>
public sealed record SheetContextDto(
    string Intent,
    string? PresetConfigVersionId,
    string? BaseConfigVersionId,
    string? CandidateId,
    string ProfileRevision,
    string? SolutionId,
    string RoundId,
    string PointId,
    string? ChannelOrGroupId,
    string Quantity,
    IReadOnlyList<SheetMetricDto> Metrics);

/// <summary>One sheet line as the API shows it, with the delay in ms (two decimals) and in cm and the polarity in
/// degrees (Req. 21.5).</summary>
public sealed record DspSheetRowDto(
    string ChannelId,
    string ChannelName,
    double DelayMs,
    double DelayCm,
    int PolarityDegrees,
    double? RotationDegrees,
    AllPassDto? AllPass,
    FilterDto? HighPass,
    FilterDto? LowPass,
    double GainDb,
    string DelayMsText,
    string DelayCmText,
    string GainText);

/// <summary>The Folha_STEG as the API shows it.</summary>
public sealed record DspSheetDto(SheetContextDto Context, IReadOnlyList<DspSheetRowDto> Rows);

/// <summary>Request body for <c>POST /api/wizard/apply-candidate</c> (Req. 21.3).</summary>
/// <param name="RoundId">The round the solution is read from; the project's latest when null.</param>
/// <param name="CandidateId">The subwoofer candidate the user picked, by rank ("1", "2", "3") or stable id.</param>
/// <param name="ConfirmCycleSkip">The user confirmed the Salto_de_Ciclo the candidate is labelled with.</param>
/// <param name="PresetKind">Which preset the candidate is applied to; "Driver" when null.</param>
/// <param name="Intent">A new tuning or a reference to an existing preset (Req. 16.9).</param>
/// <param name="PresetConfigVersionId">The existing preset's version; required with "ExistingPreset".</param>
/// <param name="IncludeRearFill">Whether the rear channels take part; true by default.</param>
/// <param name="SubAdjustDb">The user's subwoofer level over the target, limited to ±6 dB.</param>
public sealed record ApplyCandidateRequest(
    string? CandidateId,
    bool ConfirmCycleSkip = false,
    string? PresetKind = null,
    string? RoundId = null,
    PresetIntent Intent = PresetIntent.NewTuning,
    string? PresetConfigVersionId = null,
    bool IncludeRearFill = true,
    double SubAdjustDb = 0.0);

/// <summary>The answer to an application (Property 45, Req. 21.3).</summary>
public sealed record ApplyCandidateDto(
    string Status,
    string Message,
    int Cycles,
    bool SubLate,
    DspSheetDto? Sheet);

/// <summary>
/// <c>POST /api/wizard/export</c> and <c>POST /api/wizard/apply-candidate</c> (Req. 21.3, 21.7, 25.3): the sheet's two
/// files plus the new configuration version, and the candidate application that refuses a Salto_de_Ciclo without the
/// user's explicit confirmation with HTTP 409. The handlers are static so a test calls them without a server.
/// </summary>
public static partial class WizardEndpoints
{
    /// <summary>The solve the export and the application run: the real one, or a test's own.</summary>
    public delegate WizardSolution Solver(
        WizardInputs inputs,
        IReadOnlyList<CaptureDocument> documents,
        PresetIntent intent,
        string? presetConfigVersionId,
        PlannerPorts? ports);

    /// <summary>Problem code of an unknown preset kind.</summary>
    public const string ExportUnknownPresetKindCode = "EXPORT_UNKNOWN_PRESET_KIND";

    /// <summary>Problem code of an export whose solution has no sheet.</summary>
    public const string ExportNoSheetCode = "EXPORT_NO_SHEET";

    /// <summary>Problem code of an application whose candidate is not in the solution.</summary>
    public const string ApplyUnknownCandidateCode = "APPLY_UNKNOWN_CANDIDATE";

    /// <summary>The problem code of a candidate that needs the Salto_de_Ciclo confirmation (design's error table).</summary>
    public const string CycleSkipConfirmationCode = CandidateApplicationResolver.ConfirmationRequiredCode;

    /// <summary>Response JSON options matching the other endpoint modules.</summary>
    public static JsonSerializerOptions SheetJsonOptions { get; } = CreateSheetJsonOptions();

    /// <summary>Maps the sheet's two routes.</summary>
    public static IEndpointRouteBuilder MapSheetEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost(
            "/api/wizard/export",
            (ExportSheetRequest? request, WizardSessionState state, CancellationToken cancellation) =>
                ExportSheet(request, state, ports: null, solve: null, cancellation));
        endpoints.MapPost(
            "/api/wizard/apply-candidate",
            (ApplyCandidateRequest? request, WizardSessionState state, CancellationToken cancellation) =>
                ApplyCandidate(request, state, ports: null, solve: null, cancellation));
        return endpoints;
    }

    /// <summary><c>POST /api/wizard/export</c>: writes both files and records the sheet as a new configuration
    /// version.</summary>
    public static Results<JsonHttpResult<ExportSheetDto>, ProblemHttpResult> ExportSheet(
        ExportSheetRequest? request, WizardSessionState state) => ExportSheet(request, state, ports: null);

    /// <summary>The same handler with the engines replaced, so a test does not pay the whole solver search.</summary>
    public static Results<JsonHttpResult<ExportSheetDto>, ProblemHttpResult> ExportSheet(
        ExportSheetRequest? request, WizardSessionState state, PlannerPorts? ports) =>
        ExportSheet(request, state, ports, solve: null);

    /// <summary>The same handler with the whole solve replaced, so a test of the sheet's wiring does not pay the solver's
    /// search either.</summary>
    public static Results<JsonHttpResult<ExportSheetDto>, ProblemHttpResult> ExportSheet(
        ExportSheetRequest? request, WizardSessionState state, PlannerPorts? ports, Solver? solve,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new ExportSheetRequest();

        if (!TryParsePresetKind(request.PresetKind, out PresetKind kind))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Preset inválido", ExportUnknownPresetKindCode,
                $"O preset '{request.PresetKind}' não existe; use {nameof(PresetKind.Driver)} ou {nameof(PresetKind.Both)}.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        string? roundId = request.RoundId ?? snapshot.Rounds.OrderBy(round => round.CreatedUtc).LastOrDefault()?.Id;
        if (string.IsNullOrWhiteSpace(roundId))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem rodada", SolveNoRoundCode,
                "A exportação precisa de uma rodada de medição com capturas aprovadas.");
        }

        if (!TrySolve(request.Intent, request.PresetConfigVersionId, request.IncludeRearFill, request.SubAdjustDb,
                request.RoundId, snapshot, state.Solves, ports, solve, cancellation, out WizardSolution solution, out ProblemHttpResult? problem))
        {
            return problem!;
        }

        // The export writes the sheet the user chose (Req. 21.3, 21.7). Applying candidate 2 and exporting must not record
        // candidate 1's delays under candidate 2's name, so a named candidate is resolved the same way the application
        // resolves it — and a labelled one needs the same explicit confirmation, refused here with HTTP 409.
        DspSheet? sheet;
        if (string.IsNullOrWhiteSpace(request.CandidateId))
        {
            sheet = DspSheetBuilder.Build(solution, kind, snapshot.Profile, roundId);
        }
        else
        {
            var application = CandidateApplicationResolver.Resolve(
                solution,
                new CandidateApplicationRequest(request.CandidateId, request.ConfirmCycleSkip, kind),
                snapshot.Profile,
                roundId,
                snapshot.Car);

            if (application.Status == CandidateApplicationStatus.CandidateUnavailable)
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Candidato desconhecido", ApplyUnknownCandidateCode,
                    application.Message);
            }

            if (application.Status == CandidateApplicationStatus.PresetUnavailable)
            {
                return ApiProblems.Create(
                    StatusCodes.Status422UnprocessableEntity, "Preset indisponível", ExportNoSheetCode,
                    application.Message);
            }

            if (!application.IsApplied)
            {
                return ApiProblems.Create(
                    StatusCodes.Status409Conflict, "Confirmação do salto de ciclo necessária", CycleSkipConfirmationCode,
                    application.Message);
            }

            sheet = application.Sheet;
        }

        if (sheet is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status422UnprocessableEntity, "Sem folha", ExportNoSheetCode,
                "A solução não tem o preset solicitado; gere a solução com a posição de escuta correspondente.");
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        SheetExport export = SheetExporter.Export(sheet, kind, now);
        ConfigVersion recorded = state.AppendConfigVersion(export.ConfigDraft);

        return TypedResults.Json(
            new ExportSheetDto(
                solution.SolutionId,
                kind.ToString(),
                recorded.Id,
                recorded.Sequence,
                export.Json,
                export.Csv,
                export.JsonFileName,
                export.CsvFileName,
                ToSheetDto(export.Sheet)),
            SheetJsonOptions,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary><c>POST /api/wizard/apply-candidate</c>: applies one subwoofer candidate, refusing a Salto_de_Ciclo
    /// without the explicit confirmation with HTTP 409 (Req. 21.3, 25.3).</summary>
    public static Results<JsonHttpResult<ApplyCandidateDto>, ProblemHttpResult> ApplyCandidate(
        ApplyCandidateRequest? request, WizardSessionState state) => ApplyCandidate(request, state, ports: null);

    /// <summary>The same handler with the engines replaced.</summary>
    public static Results<JsonHttpResult<ApplyCandidateDto>, ProblemHttpResult> ApplyCandidate(
        ApplyCandidateRequest? request, WizardSessionState state, PlannerPorts? ports) =>
        ApplyCandidate(request, state, ports, solve: null);

    /// <summary>The same handler with the whole solve replaced.</summary>
    public static Results<JsonHttpResult<ApplyCandidateDto>, ProblemHttpResult> ApplyCandidate(
        ApplyCandidateRequest? request, WizardSessionState state, PlannerPorts? ports, Solver? solve,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new ApplyCandidateRequest(null);

        PresetKind kind = PresetKind.Driver;
        if (request.PresetKind is { } kindText && !TryParsePresetKind(kindText, out kind))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Preset inválido", ExportUnknownPresetKindCode,
                $"O preset '{kindText}' não existe; use {nameof(PresetKind.Driver)} ou {nameof(PresetKind.Both)}.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        string? roundId = request.RoundId ?? snapshot.Rounds.OrderBy(round => round.CreatedUtc).LastOrDefault()?.Id;
        if (string.IsNullOrWhiteSpace(roundId))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem rodada", SolveNoRoundCode,
                "A aplicação de um candidato precisa de uma rodada de medição com capturas aprovadas.");
        }

        if (!TrySolve(request.Intent, request.PresetConfigVersionId, request.IncludeRearFill, request.SubAdjustDb,
                request.RoundId, snapshot, state.Solves, ports, solve, cancellation, out WizardSolution solution, out ProblemHttpResult? problem))
        {
            return problem!;
        }

        if (CandidateApplicationResolver.Find(solution, request.CandidateId) is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Candidato desconhecido", ApplyUnknownCandidateCode,
                "O candidato solicitado não está na solução; escolha um dos candidatos apresentados.");
        }

        var application = CandidateApplicationResolver.Resolve(
            solution,
            new CandidateApplicationRequest(request.CandidateId, request.ConfirmCycleSkip, kind),
            snapshot.Profile,
            roundId,
            snapshot.Car);

        if (application.Status == CandidateApplicationStatus.PresetUnavailable)
        {
            return ApiProblems.Create(
                StatusCodes.Status422UnprocessableEntity, "Preset indisponível", ExportNoSheetCode,
                application.Message);
        }

        if (!application.IsApplied)
        {
            return ApiProblems.Create(
                StatusCodes.Status409Conflict, "Confirmação do salto de ciclo necessária", CycleSkipConfirmationCode,
                application.Message);
        }

        return TypedResults.Json(
            new ApplyCandidateDto(
                application.Status.ToString(),
                application.Message,
                application.Cycles,
                application.SubLate,
                application.Sheet is { } applied ? ToSheetDto(applied) : null),
            SheetJsonOptions,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary>The structured result as the API's own DTO (Req. 21.10): the intent, the ids, the profile revision, the
    /// condition and each metric with its unit and its value or the reason it is unavailable. The sheet and the fine-tune
    /// tool both hand their result through this one mapping, so the two screens read the same shape.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is null.</exception>
    public static SheetContextDto ToContextDto(SheetContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var metrics = new List<SheetMetricDto>(context.Metrics.Count);
        foreach (SheetMetric metric in context.Metrics)
        {
            metrics.Add(new SheetMetricDto(
                metric.Key, metric.Label, metric.Unit, metric.Value, metric.Reason, metric.Display(),
                metric.ReasonCode));
        }

        return new SheetContextDto(
            context.Intent.ToString(),
            context.PresetConfigVersionId,
            context.BaseConfigVersionId,
            context.CandidateId,
            context.ProfileRevision,
            context.SolutionId,
            context.Condition.RoundId,
            context.Condition.PointId,
            context.Condition.ChannelOrGroupId,
            context.Condition.Quantity,
            Array.AsReadOnly(metrics.ToArray()));
    }

    /// <summary>The domain sheet as the API's own DTO.</summary>
    public static DspSheetDto ToSheetDto(DspSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        var rows = new List<DspSheetRowDto>(sheet.Rows.Count);
        foreach (DspSheetRow row in sheet.Rows)
        {
            rows.Add(new DspSheetRowDto(
                row.ChannelId,
                row.ChannelName,
                row.DelayMs,
                row.DelayCm,
                row.PolarityDegrees,
                row.RotationDegrees,
                row.AllPass is { } allPass ? new AllPassDto(allPass.Order, allPass.FrequencyHz, allPass.Q) : null,
                row.HighPass is { } hp ? new FilterDto(hp.Family.ToString(), hp.SlopeDbPerOctave, hp.FrequencyHz) : null,
                row.LowPass is { } lp ? new FilterDto(lp.Family.ToString(), lp.SlopeDbPerOctave, lp.FrequencyHz) : null,
                row.GainDb,
                PtBr.Number(row.DelayMs, 2),
                PtBr.Number(row.DelayCm, 2),
                PtBr.Number(row.GainDb, 2)));
        }

        return new DspSheetDto(ToContextDto(sheet.Context), Array.AsReadOnly(rows.ToArray()));
    }

    /// <summary>Parses the preset kind text, accepting only the two names the enum defines.</summary>
    public static bool TryParsePresetKind(string? text, out PresetKind kind)
    {
        kind = PresetKind.Driver;
        return !string.IsNullOrWhiteSpace(text) &&
               Enum.TryParse(text, ignoreCase: false, out kind) &&
               Enum.IsDefined(kind);
    }

    // The solve the two routes share: the same request validation the solve endpoint performs, so an export or an
    // application never runs over a request the solve would have refused.
    private static bool TrySolve(
        PresetIntent intent,
        string? presetConfigVersionId,
        bool includeRearFill,
        double subAdjustDb,
        string? roundId,
        WizardSessionSnapshot snapshot,
        SolveMemo solves,
        PlannerPorts? ports,
        Solver? solve,
        CancellationToken cancellation,
        out WizardSolution solution,
        out ProblemHttpResult? problem)
    {
        solution = null!;
        problem = null;

        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);
        string? resolvedRoundId = roundId ?? project.Rounds.OrderBy(round => round.CreatedUtc).LastOrDefault()?.Id;
        if (string.IsNullOrWhiteSpace(resolvedRoundId) || project.Round(resolvedRoundId) is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem rodada", SolveNoRoundCode,
                "A rodada de medição solicitada não existe no projeto.");
            return false;
        }

        if (intent == PresetIntent.ExistingPreset)
        {
            if (string.IsNullOrWhiteSpace(presetConfigVersionId))
            {
                problem = ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Versão do preset não informada", SolveMissingPresetVersionCode,
                    "Ao referenciar um acerto existente, informe a versão de configuração dele.");
                return false;
            }

            if (project.ConfigVersion(presetConfigVersionId) is null)
            {
                problem = ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Versão do preset desconhecida", SolveUnknownPresetVersionCode,
                    $"O projeto não tem a versão de configuração '{presetConfigVersionId}'.");
                return false;
            }
        }

        if (!double.IsFinite(subAdjustDb))
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Ajuste do sub inválido", SolveInvalidSubAdjustCode,
                "O ajuste do sub precisa ser um número finito; o valor recebido não é.");
            return false;
        }

        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);
        var inputs = new WizardInputs(
            project,
            resolvedRoundId,
            project.ConfigVersionOfRound(resolvedRoundId)?.Id,
            snapshot.Profile,
            snapshot.Car.ListeningPosition,
            includeRearFill,
            snapshot.Target,
            subAdjustDb,
            snapshot.EnvelopeMap);

        solution = solves.GetOrSolve(
            snapshot,
            new SolveQuestion(resolvedRoundId, intent, presetConfigVersionId, includeRearFill, subAdjustDb,
                Engine: solve ?? (object?)ports),
            options: null,
            used => solve is null
                ? TuningWizardService.Solve(inputs, documents, intent, presetConfigVersionId, ports, used,
                    cancellation: cancellation)
                : solve(inputs, documents, intent, presetConfigVersionId, ports));
        if (solution.Status != SolveStatus.Solved || solution.Presets.Count == 0)
        {
            string message = solution.Status == SolveStatus.Blocked
                ? "Faltam capturas aprovadas para gerar a folha. Refaça as capturas indicadas e tente de novo."
                : "A solução não é viável com este perfil; a folha não pode ser gerada.";
            problem = ApiProblems.Create(
                StatusCodes.Status422UnprocessableEntity, "Sem solução", "SHEET_NOT_SOLVED", message);
            return false;
        }

        return true;
    }

    private static JsonSerializerOptions CreateSheetJsonOptions()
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