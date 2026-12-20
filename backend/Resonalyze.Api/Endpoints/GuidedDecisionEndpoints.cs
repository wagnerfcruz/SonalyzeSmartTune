using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Review;
using Resonalyze.Tuning.Verification;

namespace Resonalyze.Api.Endpoints;

/// <summary>Request body for <c>POST /api/review/guided/plan</c> (T30): the report the plan is read from, the measured
/// repeatability, and the candidate under trial.</summary>
/// <param name="RoundId">The round the control measurements will belong to; the current one when null.</param>
/// <param name="CurrentCandidateKey">The candidate the car is dialled on; the C# engine's choice when null.</param>
/// <param name="RepeatabilityDb">The measured repeatability of a level reading, in dB.</param>
/// <param name="RepeatabilityWidthOct">The measured repeatability of a width reading, in octaves.</param>
/// <param name="SubChannelId">The subwoofer's channel; the project's own when null.</param>
/// <param name="LeftMidbassChannelId">The left midbass; the project's own when null.</param>
/// <param name="RightMidbassChannelId">The right midbass; the project's own when null.</param>
/// <param name="TopN">How many candidates the C# solver delivers; 3 when null.</param>
/// <param name="TapeDistanceCm">The tape distance between the sub and the front, in cm; null when the user gave none.</param>
/// <param name="TapeSigmaMs">The tape prior's standard deviation, in ms; 1.0 when null.</param>
/// <param name="TimeoutMs">The bench's timeout, in ms; the runner's default when null.</param>
/// <param name="DecisionId">The decision's id; generated when null.</param>
public sealed record GuidedPlanRequest(
    string? RoundId = null,
    string? CurrentCandidateKey = null,
    double? RepeatabilityDb = null,
    double? RepeatabilityWidthOct = null,
    string? SubChannelId = null,
    string? LeftMidbassChannelId = null,
    string? RightMidbassChannelId = null,
    int? TopN = null,
    double? TapeDistanceCm = null,
    double? TapeSigmaMs = null,
    int? TimeoutMs = null,
    string? DecisionId = null);

/// <summary>One control measurement as the decide request carries it (T30).</summary>
/// <param name="StepId">The plan step it answers.</param>
/// <param name="LevelDb">The 1/f band level, in dB.</param>
/// <param name="WidthOct">The Largura_30 read on the measured sum, in octaves; null when not read.</param>
/// <param name="LossDb">The Perda_de_Soma read on the measured sum, in dB; null when not read.</param>
/// <param name="DipDb">The Vale read on the measured sum, in dB; null when not read.</param>
/// <param name="MeasurementId">The capture the reading came from; null when the reading was typed in.</param>
public sealed record GuidedMeasurementRequest(
    string? StepId = null,
    double? LevelDb = null,
    double? WidthOct = null,
    double? LossDb = null,
    double? DipDb = null,
    string? MeasurementId = null);

/// <summary>The levelled A/B as the decide request carries it (T30).</summary>
/// <param name="PreferredCandidateKey">The candidate the listener preferred; null for no preference.</param>
/// <param name="Comparisons">How many A/B switches were heard.</param>
/// <param name="CandidateVariantIds">Optional explicit association from acoustic candidate keys (as emitted by the
/// T29 reviewer) to persisted project variant IDs levelled by T18.</param>
public sealed record GuidedAbRequest(
    string? PreferredCandidateKey = null,
    int? Comparisons = null,
    IReadOnlyDictionary<string, string>? CandidateVariantIds = null);

/// <summary>Request body for <c>POST /api/review/guided/{decisionId}/decide</c> (T30).</summary>
/// <param name="Measurements">The control measurements read after the plan.</param>
/// <param name="Ab">The levelled A/B, when it was heard; null otherwise.</param>
public sealed record GuidedDecideRequest(
    IReadOnlyList<GuidedMeasurementRequest>? Measurements = null,
    GuidedAbRequest? Ab = null);

/// <summary>One step as the API shows it (T30).</summary>
public sealed record GuidedStepDto(
    string Id,
    string Kind,
    string Way,
    string Position,
    string? PointId,
    string? CandidateKey,
    string Description,
    bool Required);

/// <summary>The plan as the API shows it (T30).</summary>
public sealed record GuidedPlanDto(
    bool TrialNeeded,
    string Reason,
    IReadOnlyList<string> DivergentPositions,
    IReadOnlyList<string> CandidateKeys,
    IReadOnlyList<GuidedStepDto> Steps,
    string? DiscriminatingCandidateKey,
    bool RequiresListening);

/// <summary>One position's choice as the API shows it (T30).</summary>
public sealed record GuidedPositionChoiceDto(
    string Position,
    string? CSharpChosen,
    string? PythonChosen,
    bool Agrees);

/// <summary>One candidate's prediction as the API shows it (T30).</summary>
public sealed record GuidedCandidatePredictionDto(
    string Key,
    double? CSharpMarginOct,
    double? PythonMarginOct,
    IReadOnlyList<GuidedPointPredictionDto> Points);

/// <summary>One point's prediction as the API shows it (T30).</summary>
public sealed record GuidedPointPredictionDto(
    string Position,
    string PointId,
    string Side,
    double? CSharpWidthOct,
    double? PythonWidthOct,
    double? CSharpLossDb,
    double? PythonLossDb,
    double? CSharpDipDb,
    double? PythonDipDb);

/// <summary>The predictions as the API shows them (T30).</summary>
public sealed record GuidedPredictionDto(
    DateTimeOffset CreatedUtc,
    string ContractVersion,
    string JunctionClassName,
    string ReviewStatus,
    string? ReviewMessage,
    string? Divergence,
    string? CSharpChosen,
    string? PythonChosen,
    string CurrentCandidateKey,
    IReadOnlyList<GuidedPositionChoiceDto> Positions,
    IReadOnlyList<GuidedCandidatePredictionDto> Candidates);

/// <summary>One metric reading as the API shows it (T30).</summary>
public sealed record GuidedMetricReadingDto(
    string Metric,
    string Engine,
    double Predicted,
    double Measured,
    double Difference,
    double Tolerance,
    bool WithinTolerance);

/// <summary>The verdict as the API shows it (T30).</summary>
public sealed record GuidedOutcomeDto(
    string Verdict,
    string Explanation,
    string? CorrectEngine,
    string? ErringEngine,
    string? RecommendedCandidateKey,
    string Cause,
    string? CauseExplanation,
    IReadOnlyList<string> MissingSteps,
    IReadOnlyList<GuidedMetricReadingDto> Readings);

/// <summary>One measurement as the API shows it (T30).</summary>
public sealed record GuidedMeasurementDto(
    string StepId,
    string Kind,
    string Way,
    string Position,
    string? CandidateKey,
    double LevelDb,
    double? WidthOct,
    double? LossDb,
    double? DipDb,
    string? MeasurementId);

/// <summary>The A/B as the API shows it (T30).</summary>
public sealed record GuidedAbDto(
    string? PreferredCandidateKey,
    double LevelDifferenceDb,
    double ResidualDb,
    int Comparisons);

/// <summary>A guided decision as the API shows it (T30).</summary>
public sealed record GuidedDecisionDto(
    string Id,
    string RoundId,
    string ConfigVersionId,
    string CandidateKey,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? FinalizedUtc,
    double RepeatabilityDb,
    double RepeatabilityWidthOct,
    GuidedPredictionDto Predictions,
    GuidedPlanDto Plan,
    IReadOnlyList<GuidedMeasurementDto> Measurements,
    GuidedAbDto? Ab,
    GuidedOutcomeDto? Outcome,
    string Verdict);

/// <summary>One retained case as the benchmark shows it (T30).</summary>
public sealed record GuidedBenchmarkCaseDto(
    string DecisionId,
    string Verdict,
    string? Divergence,
    string? ErringEngine,
    bool ChangedDecision,
    bool BenefitConfirmed,
    int Remeasurements,
    double? DurationMinutes);

/// <summary>The retained cases' aggregate as the API shows it (T30).</summary>
public sealed record GuidedBenchmarkDto(
    IReadOnlyList<GuidedBenchmarkCaseDto> Cases,
    int EngineErrorsRevealed,
    int ChangesConfirmed,
    int Kept,
    int Ties,
    int Inconclusive,
    int Pending,
    int TrialsNeeded,
    int Remeasurements,
    double TotalMinutes,
    double? MeanMinutes,
    bool WorthExtending,
    string Conclusion);

/// <summary>
/// The T30 routes: the guided plan, the decision, the consultation and the retained cases' benchmark. The native flow
/// never depends on them — a review that did not answer produces a plan that says so, and the session carries on.
/// </summary>
public static class GuidedDecisionEndpoints
{
    /// <summary>Problem code of a request that cannot be read: a missing repeatability, a malformed measurement.</summary>
    public const string InvalidRequestCode = "GUIDED_INVALID_REQUEST";

    /// <summary>Problem code of a repeatability that is negative or not a finite number.</summary>
    public const string InvalidRepeatabilityCode = GuidedDecisionCodes.InvalidRepeatabilityCode;

    /// <summary>Problem code of a decision that does not exist.</summary>
    public const string UnknownDecisionCode = GuidedDecisionCodes.UnknownDecisionCode;

    /// <summary>Problem code of a decision that already carries its verdict.</summary>
    public const string AlreadyFinalizedCode = GuidedDecisionCodes.AlreadyFinalizedCode;

    /// <summary>Problem code of a measurement naming a step the plan does not have.</summary>
    public const string UnknownStepCode = GuidedDecisionCodes.UnknownStepCode;

    /// <summary>Problem code of a plan that cannot name the candidate under trial.</summary>
    public const string NoCandidateCode = GuidedDecisionCodes.NoCandidateCode;

    /// <summary>Response JSON options matching the other endpoint modules.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    /// <summary>Maps the guided decision routes.</summary>
    public static IEndpointRouteBuilder MapGuidedDecisionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/review/guided/plan", (GuidedPlanRequest? body, WizardSessionState state) =>
            Plan(body, state));
        endpoints.MapPost("/api/review/guided/{decisionId}/decide",
            (string decisionId, GuidedDecideRequest? body, WizardSessionState state) =>
                Decide(decisionId, body, state));
        endpoints.MapGet("/api/review/guided", (WizardSessionState state) => List(state));
        endpoints.MapGet("/api/review/guided/benchmark", (WizardSessionState state) => Benchmark(state));
        endpoints.MapGet("/api/review/guided/{decisionId}", (string decisionId, WizardSessionState state) =>
            Get(decisionId, state));
        return endpoints;
    }

    /// <summary>
    /// Generates and registers the plan: the predictions are taken from the T29 review BEFORE anything is applied, and
    /// the decision is stored open. A review that did not answer still produces a plan — with
    /// <c>trialNeeded: false</c> and the reason — so the session never breaks on a missing interpreter.
    /// </summary>
    public static Results<JsonHttpResult<GuidedDecisionDto>, ProblemHttpResult> Plan(
        GuidedPlanRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new GuidedPlanRequest();

        if (request.RepeatabilityDb is not { } repeatabilityDb || request.RepeatabilityWidthOct is not { } repeatabilityWidth)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Repetibilidade ausente", InvalidRequestCode,
                "Informe a repetibilidade medida em dB e em oitavas: é contra ela que a divergência é comparada.");
        }

        if (!double.IsFinite(repeatabilityDb) || repeatabilityDb < 0.0 ||
            !double.IsFinite(repeatabilityWidth) || repeatabilityWidth < 0.0)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Repetibilidade inválida", InvalidRepeatabilityCode,
                "A repetibilidade medida precisa ser um número finito maior ou igual a zero, em dB e em oitavas.");
        }

        if (request.TimeoutMs is { } timeout && timeout <= 0)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Tempo limite inválido", InvalidRequestCode,
                $"O tempo limite do revisor Python precisa ser positivo, em milissegundos; recebi " +
                $"{timeout.ToString(CultureInfo.InvariantCulture)} ms.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);
        string? roundId = request.RoundId ??
                          project.Rounds.OrderBy(round => round.CreatedUtc).LastOrDefault()?.Id;
        if (string.IsNullOrWhiteSpace(roundId) || project.Round(roundId) is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem rodada", InvalidRequestCode,
                string.IsNullOrWhiteSpace(roundId)
                    ? "O projeto ainda não tem nenhuma rodada de medição."
                    : $"A rodada '{roundId}' não existe no projeto.");
        }

        string? versionId = project.ConfigVersionOfRound(roundId)?.Id ?? snapshot.CurrentConfigVersion?.Id;
        if (string.IsNullOrWhiteSpace(versionId) || project.ConfigVersion(versionId) is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem versão aplicada", InvalidRequestCode,
                "O projeto ainda não tem uma versão de configuração aplicada: a decisão guiada compara previsões com a " +
                "soma de uma versão.");
        }

        var reviewRequest = new PythonReviewRequest(
            RoundId: roundId,
            SubChannelId: request.SubChannelId,
            LeftMidbassChannelId: request.LeftMidbassChannelId,
            RightMidbassChannelId: request.RightMidbassChannelId,
            TopN: request.TopN,
            TapeDistanceCm: request.TapeDistanceCm,
            TapeSigmaMs: request.TapeSigmaMs,
            TimeoutMs: request.TimeoutMs);

        if (!PythonReviewEndpoints.TryReview(reviewRequest, state, out PythonReviewReport? report, out ProblemHttpResult? problem))
        {
            return problem!;
        }

        GuidedPredictionSnapshot predictions = GuidedPredictionSnapshot.FromReport(
            report!, request.CurrentCandidateKey);

        // A review that did not answer carries no candidate, and the decision's candidate is a required member of the
        // project file. The route refuses with a 400 and its own code instead of storing a record the next save would
        // refuse — the native flow is untouched, and the operator can name the candidate and try again.
        if (string.Equals(predictions.CurrentCandidateKey, GuidedPredictionSnapshot.NoCandidateKey, StringComparison.Ordinal))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem candidato", NoCandidateCode,
                "O revisor Python não respondeu e o pedido não informou o candidato em uso: informe " +
                "currentCandidateKey para registrar a decisão guiada.");
        }

        GuidedMeasurementPlan plan;
        try
        {
            plan = GuidedMeasurementPlanner.Plan(
                report!, repeatabilityDb, repeatabilityWidth, request.CurrentCandidateKey);
        }
        catch (GuidedDecisionRefusal refusal)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Repetibilidade inválida", refusal.Code, refusal.Message);
        }

        var record = new GuidedDecisionRecord(
            Id: string.IsNullOrWhiteSpace(request.DecisionId)
                ? "guided-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)
                : request.DecisionId.Trim(),
            RoundId: roundId!,
            ConfigVersionId: versionId!,
            CandidateKey: predictions.CurrentCandidateKey,
            CreatedUtc: DateTimeOffset.UtcNow,
            FinalizedUtc: null,
            RepeatabilityDb: repeatabilityDb,
            RepeatabilityWidthOct: repeatabilityWidth,
            Predictions: predictions,
            Plan: plan,
            Measurements: Array.Empty<GuidedMeasurement>(),
            Ab: null,
            Outcome: null);

        GuidedDecisionRecord stored;
        try
        {
            stored = state.AddGuidedDecision(record);
        }
        catch (GuidedDecisionRefusal refusal)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Decisão não registrada", refusal.Code, refusal.Message);
        }

        return TypedResults.Json(ToDto(stored), JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>
    /// Attaches the control measurements and the levelled A/B and writes the verdict. 404 when the decision does not
    /// exist, 409 when it is already finalized, 400 when a step is not the plan's or a value is not finite.
    /// </summary>
    public static Results<JsonHttpResult<GuidedDecisionDto>, ProblemHttpResult> Decide(
        string? decisionId, GuidedDecideRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new GuidedDecideRequest();

        GuidedDecisionRecord? existing = state.GuidedDecisionOf(decisionId);
        if (existing is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status404NotFound, "Decisão desconhecida", UnknownDecisionCode,
                $"A decisão guiada '{decisionId}' não está no projeto aberto.");
        }

        if (existing.IsFinalized)
        {
            return ApiProblems.Create(
                StatusCodes.Status409Conflict, "Decisão já finalizada", AlreadyFinalizedCode,
                $"A decisão guiada '{existing.Id}' já foi finalizada com o veredito {existing.Verdict}: o primeiro " +
                "veredito é o que vale.");
        }

        var measurements = new List<GuidedMeasurement>(request.Measurements?.Count ?? 0);
        if (request.Measurements is { } requested)
        {
            for (int i = 0; i < requested.Count; i++)
            {
                GuidedMeasurementRequest? entry = requested[i];
                string path = string.Create(CultureInfo.InvariantCulture, $"measurements[{i}]");
                if (entry is null)
                {
                    return ApiProblems.Create(
                        StatusCodes.Status400BadRequest, "Medição ausente", InvalidRequestCode,
                        $"falta o valor de {path}");
                }

                GuidedMeasurementStep? step = existing.Plan.StepOf(entry.StepId);
                if (step is null)
                {
                    return ApiProblems.Create(
                        StatusCodes.Status400BadRequest, "Etapa desconhecida", UnknownStepCode,
                        $"O plano da decisão '{existing.Id}' não tem a etapa '{entry.StepId}'.");
                }

                if (entry.LevelDb is not { } level || !double.IsFinite(level))
                {
                    return ApiProblems.Create(
                        StatusCodes.Status400BadRequest, "Nível inválido", InvalidRequestCode,
                        $"{path}.levelDb precisa ser um número finito, em dB.");
                }

                if (!IsFiniteOrNull(entry.WidthOct) || !IsFiniteOrNull(entry.LossDb) || !IsFiniteOrNull(entry.DipDb))
                {
                    return ApiProblems.Create(
                        StatusCodes.Status400BadRequest, "Métrica inválida", InvalidRequestCode,
                        $"{path} tem uma métrica que não é um número finito.");
                }

                measurements.Add(new GuidedMeasurement(
                    step.Id,
                    step.Kind,
                    step.Way,
                    step.Position,
                    step.CandidateKey,
                    level,
                    entry.WidthOct,
                    entry.LossDb,
                    entry.DipDb,
                    entry.MeasurementId));
            }
        }

        GuidedAbResult? ab = null;
        if (request.Ab is { } requestedAb)
        {
            int comparisons = requestedAb.Comparisons ?? 0;
            if (comparisons < 0)
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "A/B inválido", InvalidRequestCode,
                    "O número de trocas da escuta A/B precisa ser zero ou maior.");
            }

            // The levels come from the T18 leveler, never from the request: the listening is only evidence when it was
            // heard at equal loudness, and the residual is exactly what the profile's gain step left. Both the current
            // and discriminating candidates must be among the variants the leveler actually levelled.
            var requiredAb = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(existing.CandidateKey))
            {
                requiredAb.Add(existing.CandidateKey);
            }

            if (!string.IsNullOrWhiteSpace(existing.Plan.DiscriminatingCandidateKey) &&
                !requiredAb.Contains(existing.Plan.DiscriminatingCandidateKey, StringComparer.Ordinal))
            {
                requiredAb.Add(existing.Plan.DiscriminatingCandidateKey);
            }

            WizardSessionSnapshot snapshot = state.GetSnapshot();
            IReadOnlyDictionary<string, string> candidateVariantIds =
                ResolveCandidateVariantIds(snapshot, existing, requestedAb.CandidateVariantIds);
            ab = GuidedAbResult.FromLeveled(
                LeveledVariants(snapshot, existing),
                requestedAb.PreferredCandidateKey,
                comparisons,
                existing.Plan.CandidateKeys,
                requiredAb,
                candidateVariantIds);
        }

        try
        {
            GuidedDecisionRecord finalized = state.DecideGuidedDecision(existing.Id, measurements, ab);
            return TypedResults.Json(ToDto(finalized), JsonOptions, statusCode: StatusCodes.Status200OK);
        }
        catch (GuidedDecisionRefusal refusal)
        {
            int status = refusal.Code switch
            {
                GuidedDecisionCodes.UnknownDecisionCode => StatusCodes.Status404NotFound,
                GuidedDecisionCodes.AlreadyFinalizedCode => StatusCodes.Status409Conflict,
                GuidedDecisionCodes.UnknownStepCode => StatusCodes.Status400BadRequest,
                _ => StatusCodes.Status400BadRequest
            };
            return ApiProblems.Create(status, "Decisão recusada", refusal.Code, refusal.Message);
        }
    }

    /// <summary>Lists the decisions the project has recorded, in the order they were opened.</summary>
    public static Results<JsonHttpResult<IReadOnlyList<GuidedDecisionDto>>, ProblemHttpResult> List(
        WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        IReadOnlyList<GuidedDecisionDto> decisions =
            Array.AsReadOnly(snapshot.GuidedDecisionRecords.Select(ToDto).ToArray());
        return TypedResults.Json(decisions, JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>One decision by id; 404 when the project does not have it.</summary>
    public static Results<JsonHttpResult<GuidedDecisionDto>, ProblemHttpResult> Get(
        string? decisionId, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        GuidedDecisionRecord? record = state.GuidedDecisionOf(decisionId);
        return record is null
            ? ApiProblems.Create(
                StatusCodes.Status404NotFound, "Decisão desconhecida", UnknownDecisionCode,
                $"A decisão guiada '{decisionId}' não está no projeto aberto.")
            : TypedResults.Json(ToDto(record), JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>The retained cases' aggregate: what the trials produced, and whether the reviewer earned extending.</summary>
    public static Results<JsonHttpResult<GuidedBenchmarkDto>, ProblemHttpResult> Benchmark(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        GuidedDecisionSummary summary = GuidedDecisionBenchmark.Summarize(snapshot.GuidedDecisionRecords);
        return TypedResults.Json(ToBenchmarkDto(summary), JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>A decision as the API shows it (T30).</summary>
    /// <param name="record">The decision.</param>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is null.</exception>
    public static GuidedDecisionDto ToDto(GuidedDecisionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new GuidedDecisionDto(
            record.Id,
            record.RoundId,
            record.ConfigVersionId,
            record.CandidateKey,
            record.CreatedUtc,
            record.FinalizedUtc,
            record.RepeatabilityDb,
            record.RepeatabilityWidthOct,
            ToPredictionDto(record.Predictions),
            ToPlanDto(record.Plan),
            Array.AsReadOnly(record.Measurements.Select(ToMeasurementDto).ToArray()),
            record.Ab is { } ab ? new GuidedAbDto(ab.PreferredCandidateKey, ab.LevelDifferenceDb, ab.ResidualDb, ab.Comparisons) : null,
            record.Outcome is { } outcome ? ToOutcomeDto(outcome) : null,
            record.Verdict.ToString());
    }

    /// <summary>The summary as the API shows it (T30).</summary>
    /// <param name="summary">The aggregate.</param>
    /// <exception cref="ArgumentNullException"><paramref name="summary"/> is null.</exception>
    public static GuidedBenchmarkDto ToBenchmarkDto(GuidedDecisionSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        return new GuidedBenchmarkDto(
            Array.AsReadOnly(summary.Cases
                .Select(entry => new GuidedBenchmarkCaseDto(
                    entry.DecisionId,
                    entry.Verdict.ToString(),
                    entry.Divergence,
                    entry.ErringEngine?.ToString(),
                    entry.ChangedDecision,
                    entry.BenefitConfirmed,
                    entry.Remeasurements,
                    entry.DurationMinutes))
                .ToArray()),
            summary.EngineErrorsRevealed,
            summary.ChangesConfirmed,
            summary.Kept,
            summary.Ties,
            summary.Inconclusive,
            summary.Pending,
            summary.TrialsNeeded,
            summary.Remeasurements,
            summary.TotalMinutes,
            summary.MeanMinutes,
            summary.WorthExtending,
            summary.Conclusion);
    }

    // The project's variants as the T18 leveler levels them, at the decision's own round and version. An empty list is
    // the honest answer when the project has no variant to hear, and the A/B then reads as inconclusive.
    private static IReadOnlyList<AbVariant> LeveledVariants(WizardSessionSnapshot snapshot, GuidedDecisionRecord record)
    {
        IReadOnlyList<ChannelConfig> applied = snapshot.ConfigVersions
            .FirstOrDefault(version => string.Equals(version.Id, record.ConfigVersionId, StringComparison.Ordinal))
            ?.Channels ?? Array.Empty<ChannelConfig>();

        var context = new VerificationContext(
            Intent: "ExistingPreset",
            PresetConfigVersionId: record.ConfigVersionId,
            RoundId: record.RoundId,
            RoundConfigVersionId: snapshot.Rounds
                .FirstOrDefault(round => string.Equals(round.Id, record.RoundId, StringComparison.Ordinal))
                ?.ConfigVersionId,
            AppliedConfigVersionId: record.ConfigVersionId,
            BaseConfigVersionId: null);

        var inputs = new VerificationInputs(
            QualityEndpoints.ToSnapshot(snapshot),
            ProjectMapper.ToCaptureDocuments(snapshot.Captures),
            context,
            applied,
            snapshot.Profile,
            snapshot.Variants,
            PlantRoundId: VerificationEndpoints.AcquisitionRoundOf(snapshot, record.RoundId));

        return VariantLeveler.Level(inputs, SumPredictor.Plants(inputs, refusals: null));
    }

    // Associates structured acoustic candidate keys (frontShiftTicks|subInvert|subLevelDb|rotation|allPass) with
    // persisted project VariantDocument IDs so T18 levelled variants match T29/T30 candidate keys automatically. Any
    // explicit association supplied by the client is accepted only when it names an existing project variant, matches
    // that variant's actual acoustic configuration (when derivable), and does not alias two candidates to the same ID.
    public static IReadOnlyDictionary<string, string> ResolveCandidateVariantIds(
        WizardSessionSnapshot snapshot,
        GuidedDecisionRecord record,
        IReadOnlyDictionary<string, string>? explicitMap)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(record);

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var assignedVariantIds = new HashSet<string>(StringComparer.Ordinal);
        var existingVariantIds = new HashSet<string>(StringComparer.Ordinal);
        var derivedByVariantId = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (VariantDocument variant in snapshot.Variants)
        {
            if (!string.IsNullOrWhiteSpace(variant.Id))
            {
                existingVariantIds.Add(variant.Id);
            }
        }

        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);
        ChannelSetup? sub = WizardEndpoints.ResolveChannel(project, null, ChannelRole.Subwoofer, ChannelSide.Mono);
        ChannelSetup? left = WizardEndpoints.ResolveChannel(project, null, ChannelRole.Midbass, ChannelSide.Left);
        ChannelSetup? right = WizardEndpoints.ResolveChannel(project, null, ChannelRole.Midbass, ChannelSide.Right);
        double delayStepMs = snapshot.Profile.Grid.DelayStepMs;

        if (sub is not null && left is not null && delayStepMs > 0.0 && double.IsFinite(delayStepMs))
        {
            ChannelConfig? baseSub = project.ChannelConfigFor(record.ConfigVersionId, sub.ChannelId);
            ChannelConfig? baseLeft = project.ChannelConfigFor(record.ConfigVersionId, left.ChannelId);
            ChannelConfig? baseRight = right is null
                ? null
                : project.ChannelConfigFor(record.ConfigVersionId, right.ChannelId);
            double baseLeftDelayMs = baseLeft?.DelayMs ?? 0.0;
            double baseLeftGainDb = baseLeft?.GainDb ?? 0.0;
            double baseRightDelayMs = baseRight?.DelayMs ?? 0.0;
            double baseRightGainDb = baseRight?.GainDb ?? 0.0;

            static bool SamePhaseAndFilters(ChannelConfig? variantChannel, ChannelConfig? baseChannel)
            {
                if (variantChannel is null)
                {
                    return true;
                }

                return variantChannel.Invert == (baseChannel?.Invert ?? false) &&
                       Equals(variantChannel.HighPass, baseChannel?.HighPass) &&
                       Equals(variantChannel.LowPass, baseChannel?.LowPass) &&
                       Math.Abs((variantChannel.RotationDegrees ?? 0.0) - (baseChannel?.RotationDegrees ?? 0.0)) <= 1e-6 &&
                       Equals(variantChannel.AllPass, baseChannel?.AllPass);
            }

            foreach (VariantDocument variant in snapshot.Variants)
            {
                ChannelConfig? variantSub = variant.Channels.FirstOrDefault(channel =>
                    string.Equals(channel.ChannelId, sub.ChannelId, StringComparison.Ordinal));
                ChannelConfig? variantLeft = variant.Channels.FirstOrDefault(channel =>
                    string.Equals(channel.ChannelId, left.ChannelId, StringComparison.Ordinal));
                if (variantSub is null)
                {
                    continue;
                }

                // SubIntegrationSolver.ChainsFor always places the subwoofer at DelayMs = 0 and keeps the base
                // crossover filters unchanged on all ways. Any variant that shifts the subwoofer's delay, alters a
                // crossover filter, or changes midbass polarity/phase controls is a different acoustic chain.
                if (!double.IsFinite(variantSub.DelayMs) || Math.Abs(variantSub.DelayMs) > 1e-6 ||
                    !Equals(variantSub.HighPass, baseSub?.HighPass) ||
                    !Equals(variantSub.LowPass, baseSub?.LowPass) ||
                    !SamePhaseAndFilters(variantLeft, baseLeft))
                {
                    continue;
                }

                int frontShiftTicks = (int)Math.Round(
                    ((variantLeft?.DelayMs ?? baseLeftDelayMs) - baseLeftDelayMs) / delayStepMs,
                    MidpointRounding.AwayFromZero);
                if (frontShiftTicks < 0)
                {
                    continue;
                }

                // Reconstruct the solver's relative sub level (see SubIntegrationSolver.RealizableGains): on a cut-only
                // DSP (gain ceiling 0 dB), a positive relative sub level (e.g. +4 dB) is realized with sub=0 dB and
                // BOTH front midbasses attenuated by −4 dB relative to the base configuration.
                double frontGainDeltaDb = (variantLeft?.GainDb ?? baseLeftGainDb) - baseLeftGainDb;

                if (right is not null)
                {
                    ChannelConfig? variantRight = variant.Channels.FirstOrDefault(channel =>
                        string.Equals(channel.ChannelId, right.ChannelId, StringComparison.Ordinal));
                    if (!SamePhaseAndFilters(variantRight, baseRight))
                    {
                        continue;
                    }

                    int rightShiftTicks = (int)Math.Round(
                        ((variantRight?.DelayMs ?? baseRightDelayMs) - baseRightDelayMs) / delayStepMs,
                        MidpointRounding.AwayFromZero);
                    double rightGainDeltaDb = (variantRight?.GainDb ?? baseRightGainDb) - baseRightGainDb;

                    // Reject asymmetric variants where left and right midbass did not receive the same front-block
                    // delay shift and gain delta relative to the base configuration.
                    if (rightShiftTicks != frontShiftTicks || Math.Abs(rightGainDeltaDb - frontGainDeltaDb) > 1e-6)
                    {
                        continue;
                    }
                }

                double relativeSubLevelDb = variantSub.GainDb - frontGainDeltaDb;
                if (Math.Abs(relativeSubLevelDb) < 1e-9)
                {
                    relativeSubLevelDb = 0.0;
                }

                string rotation = (variantSub.RotationDegrees ?? 0.0).ToString("F3", CultureInfo.InvariantCulture);
                string allPass = variantSub.AllPass is { } setting
                    ? string.Create(
                        CultureInfo.InvariantCulture,
                        $"{setting.Order}:{setting.FrequencyHz.ToString("F3", CultureInfo.InvariantCulture)}:" +
                        $"{setting.Q.ToString("F3", CultureInfo.InvariantCulture)}")
                    : "0:0.000:0.000";
                string acousticKey = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{frontShiftTicks}|{(variantSub.Invert ? 1 : 0)}|" +
                    $"{relativeSubLevelDb.ToString("F3", CultureInfo.InvariantCulture)}|{rotation}|{allPass}");
                derivedByVariantId[variant.Id] = acousticKey;

                if (!map.ContainsKey(acousticKey) && assignedVariantIds.Add(variant.Id))
                {
                    map[acousticKey] = variant.Id;
                }
            }
        }

        if (explicitMap is not null)
        {
            // Reject any explicit mapping that aliases two distinct candidate keys to the same variantId, or that
            // contradicts the variant's derived acoustic configuration.
            var explicitVariantOwners = new Dictionary<string, string>(StringComparer.Ordinal);
            var conflictedVariantIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> entry in explicitMap)
            {
                if (string.IsNullOrWhiteSpace(entry.Key) || string.IsNullOrWhiteSpace(entry.Value))
                {
                    continue;
                }

                if (explicitVariantOwners.TryGetValue(entry.Value, out string? owner) &&
                    !string.Equals(owner, entry.Key, StringComparison.Ordinal))
                {
                    conflictedVariantIds.Add(entry.Value);
                }
                else
                {
                    explicitVariantOwners[entry.Value] = entry.Key;
                }
            }

            foreach (KeyValuePair<string, string> entry in explicitMap)
            {
                string key = entry.Key;
                string variantId = entry.Value;
                if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(variantId))
                {
                    continue;
                }

                if (conflictedVariantIds.Contains(variantId) || !existingVariantIds.Contains(variantId))
                {
                    continue;
                }

                if (derivedByVariantId.TryGetValue(variantId, out string? actualAcousticKey))
                {
                    if (!string.Equals(actualAcousticKey, key, StringComparison.Ordinal))
                    {
                        continue;
                    }
                }
                else if (sub is not null && left is not null)
                {
                    // Project has bass topology, so a variant without derivable acoustic correspondence cannot be
                    // trusted as an arbitrary alias for a candidate key.
                    continue;
                }

                if (map.TryGetValue(key, out string? previousId) &&
                    string.Equals(previousId, variantId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (assignedVariantIds.Contains(variantId))
                {
                    continue;
                }

                if (previousId is not null)
                {
                    assignedVariantIds.Remove(previousId);
                }

                map[key] = variantId;
                assignedVariantIds.Add(variantId);
            }
        }

        return map;
    }

    private static GuidedPredictionDto ToPredictionDto(GuidedPredictionSnapshot predictions) => new(
        predictions.CreatedUtc,
        predictions.ContractVersion,
        predictions.JunctionClassName,
        predictions.ReviewStatus,
        predictions.ReviewMessage,
        predictions.Divergence,
        predictions.CSharpChosen,
        predictions.PythonChosen,
        predictions.CurrentCandidateKey,
        Array.AsReadOnly(predictions.Positions
            .Select(position => new GuidedPositionChoiceDto(
                position.Position, position.CSharpChosen, position.PythonChosen, position.Agrees))
            .ToArray()),
        Array.AsReadOnly(predictions.Candidates
            .Select(candidate => new GuidedCandidatePredictionDto(
                candidate.Key,
                candidate.CSharpMarginOct,
                candidate.PythonMarginOct,
                Array.AsReadOnly(candidate.Points
                    .Select(point => new GuidedPointPredictionDto(
                        point.Position,
                        point.PointId,
                        point.Side,
                        point.CSharpWidthOct,
                        point.PythonWidthOct,
                        point.CSharpLossDb,
                        point.PythonLossDb,
                        point.CSharpDipDb,
                        point.PythonDipDb))
                    .ToArray())))
            .ToArray()));

    private static GuidedPlanDto ToPlanDto(GuidedMeasurementPlan plan) => new(
        plan.TrialNeeded,
        plan.Reason,
        plan.DivergentPositions,
        plan.CandidateKeys,
        Array.AsReadOnly(plan.Steps
            .Select(step => new GuidedStepDto(
                step.Id,
                step.Kind.ToString(),
                step.Way.ToString(),
                step.Position,
                step.PointId,
                step.CandidateKey,
                step.Description,
                step.Required))
            .ToArray()),
        plan.DiscriminatingCandidateKey,
        plan.RequiresListening);

    private static GuidedMeasurementDto ToMeasurementDto(GuidedMeasurement measurement) => new(
        measurement.StepId,
        measurement.Kind.ToString(),
        measurement.Way.ToString(),
        measurement.Position,
        measurement.CandidateKey,
        measurement.LevelDb,
        measurement.WidthOct,
        measurement.LossDb,
        measurement.DipDb,
        measurement.MeasurementId);

    private static GuidedOutcomeDto ToOutcomeDto(GuidedDecisionOutcome outcome) => new(
        outcome.Verdict.ToString(),
        outcome.Explanation,
        outcome.CorrectEngine?.ToString(),
        outcome.ErringEngine?.ToString(),
        outcome.RecommendedCandidateKey,
        outcome.Cause.ToString(),
        outcome.CauseExplanation,
        outcome.MissingSteps,
        Array.AsReadOnly(outcome.Readings
            .Select(reading => new GuidedMetricReadingDto(
                reading.Metric,
                reading.Engine.ToString(),
                reading.Predicted,
                reading.Measured,
                reading.Difference,
                reading.Tolerance,
                reading.WithinTolerance))
            .ToArray()));

    private static bool IsFiniteOrNull(double? value) => value is not { } number || double.IsFinite(number);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
        };
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter(
            namingPolicy: null, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }
}