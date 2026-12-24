using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Refinement;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Api.Endpoints;

/// <summary>
/// Request body for <c>POST /api/refinement/base-check</c> (T23.1): reconstructs the current preset A from the round that
/// measured it and confronts the prediction with the measurement before any candidate is computed.
/// </summary>
/// <param name="RoundId">The round the sums of A were measured in; required.</param>
/// <param name="AppliedConfigVersionId">The version A dials; the project's current version when null.</param>
/// <param name="PlantRoundId">The round the individual solos are read from; the acquisition round when null.</param>
public sealed record RefinementBaseCheckRequest(
    string? RoundId = null,
    string? AppliedConfigVersionId = null,
    string? PlantRoundId = null);

/// <summary>One junction band of a compared sum, as the refinement reports it (T23.1).</summary>
public sealed record RefinementBandDto(
    string Junction,
    double? RmsErrorDb,
    double? PredictedDipDb,
    double? MeasuredDipDb,
    double? ArrivalDifferenceMs,
    int Bins);

/// <summary>One compared sum, as the refinement reports it (T23.1).</summary>
public sealed record RefinementSumDto(
    string Key,
    IReadOnlyList<string> MemberChannelIds,
    string PointId,
    IReadOnlyList<RefinementBandDto> Bands,
    double? WorstRmsErrorDb,
    double? MeasuredArrivalMs,
    string MeasurementId,
    bool Passed,
    bool CoverageComplete);

/// <summary>The base reconstruction's answer (T23.1), with no NaN or infinity anywhere.</summary>
/// <param name="Passed">True when A's prediction matches the measurement inside the verification's tolerance.</param>
/// <param name="BlocksCandidates">True when the calculation of B must not run.</param>
/// <param name="Sums">The compared sums.</param>
/// <param name="WorstRmsErrorDb">The worst band error, in dB.</param>
/// <param name="WorstArrivalDifferenceMs">The largest displacement, in ms.</param>
/// <param name="Missing">What the round still lacks, in Portuguese.</param>
/// <param name="Guidance">What to do next, in Portuguese.</param>
public sealed record RefinementBaseCheckDto(
    bool Passed,
    bool BlocksCandidates,
    IReadOnlyList<RefinementSumDto> Sums,
    double? WorstRmsErrorDb,
    double? WorstArrivalDifferenceMs,
    IReadOnlyList<string> Missing,
    string Guidance);

/// <summary>One member a delta moves (T23.2), with both sides in Portuguese.</summary>
public sealed record RefinementChangeDto(string ChannelId, string Kind, string Before, string After);

/// <summary>The four readings a candidate is compared by (T23.2).</summary>
public sealed record RefinementMetricsDto(
    double? TimbreDifferenceDb,
    double? TimbreDeviationDb,
    double? SymmetryDb,
    IReadOnlyList<RefinementJunctionDipDto> JunctionDips,
    double? WorstJunctionDipDb,
    double? ErrorDb,
    int ChangeCount);

/// <summary>One junction's Vale in a candidate's predicted sum (T23.2).</summary>
public sealed record RefinementJunctionDipDto(string Junction, double? DipDb);

/// <summary>A candidate's comparison against A (T23.2).</summary>
public sealed record RefinementComparisonDto(
    double? GainDb,
    double? JunctionGainDb,
    double? SymmetryGainDb,
    double? TimbreGainDb,
    bool WithinRepeatability);

/// <summary>One of the four candidates, as the API shows it (T23.2).</summary>
public sealed record RefinementCandidateDto(
    string DeltaId,
    string Kind,
    string Fingerprint,
    int ChangeCount,
    IReadOnlyList<RefinementChangeDto> Changes,
    RefinementMetricsDto Metrics,
    RefinementComparisonDto Comparison,
    bool Recommended,
    bool Preserved,
    string Reason,
    string Summary,
    PostEqReport? PostEq = null);

/// <summary>The evaluation of the four candidates over A (T23.2).</summary>
public sealed record RefinementEvaluationDto(
    string BaseFingerprint,
    RefinementMetricsDto Base,
    IReadOnlyList<RefinementCandidateDto> Candidates,
    string RecommendedDeltaId,
    bool PreservedBase,
    string Justification);

/// <summary>Request body for <c>POST /api/refinement/evaluate</c> (T23.2).</summary>
/// <param name="RoundId">The round A's sums were measured in; required.</param>
/// <param name="AppliedConfigVersionId">The version A dials; the project's current version when null.</param>
/// <param name="PointId">The microphone point the readings are taken at; "p5" when null.</param>
/// <param name="PlantRoundId">The round the individual solos are read from; the acquisition round when null.</param>
public sealed record RefinementEvaluateRequest(
    string? RoundId = null,
    string? AppliedConfigVersionId = null,
    string? PointId = null,
    string? PlantRoundId = null);

/// <summary>The refinement session as the API shows it (T23.3).</summary>
public sealed record RefinementSessionDto(
    string Id,
    string RoundId,
    string AppliedConfigVersionId,
    string BaseRevisionId,
    string BaseConfigVersionId,
    string BaseFingerprint,
    string CurrentSlot,
    string CurrentRevisionId,
    string? AppliedDeltaId,
    string? AppliedRevisionId,
    string? AppliedRevisionConfigVersionId,
    bool OnBase,
    IReadOnlyList<RefinementCandidateDto> Candidates,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? UpdatedUtc);

/// <summary>Request body for <c>POST /api/refinement/sessions</c> (T23.3).</summary>
/// <param name="Id">The session's id; drawn when null.</param>
/// <param name="RoundId">The round A's sums were measured in; required.</param>
/// <param name="AppliedConfigVersionId">The version A dials; the project's current version when null.</param>
/// <param name="PointId">The microphone point the readings are taken at; "p5" when null.</param>
/// <param name="PlantRoundId">The round the individual solos are read from; the acquisition round when null.</param>
public sealed record RefinementSessionRequest(
    string? Id = null,
    string? RoundId = null,
    string? AppliedConfigVersionId = null,
    string? PointId = null,
    string? PlantRoundId = null);

/// <summary>Request body for <c>POST /api/refinement/sessions/{id}/apply</c> (T23.3).</summary>
/// <param name="DeltaId">The delta to accept; required.</param>
/// <param name="RevisionId">The new revision's id; drawn when null.</param>
/// <param name="ConfigVersionId">The version the new revision describes. When null the route records a NEW version with
/// exactly the delta's settings, leaving A's version untouched; when given it must already dial exactly the delta, or the
/// application is refused with REFINEMENT_STALE_BASE.</param>
public sealed record RefinementApplyRequest(
    string? DeltaId = null,
    string? RevisionId = null,
    string? ConfigVersionId = null);

/// <summary>The answer of an acceptance or a return (T23.3): the session and what the DSP now plays.</summary>
public sealed record RefinementSessionActionDto(
    RefinementSessionDto Session,
    IReadOnlyList<ChannelConfig> Channels,
    string Message);

/// <summary>
/// The refinement's HTTP surface (T23): the reconstruction of A, the evaluation of the four candidates, and the session
/// that records the accepted delta into another memory and can return to A. The handlers are static so a test calls them
/// without a server; the arithmetic stays in <see cref="RefinementBaseReconstruction"/> and
/// <see cref="RefinementCandidateBuilder"/>.
/// </summary>
public static class RefinementEndpoints
{
    /// <summary>Problem code of a request naming a round the project does not have.</summary>
    public const string NoRoundCode = "REFINEMENT_NO_ROUND";

    /// <summary>Problem code of a request naming a version the project does not have.</summary>
    public const string NoVersionCode = "REFINEMENT_NO_VERSION";

    /// <summary>Problem code of a round that carries no measurement for the reconstruction.</summary>
    public const string NoMeasurementCode = "REFINEMENT_NO_MEASUREMENT";

    /// <summary>Problem code of a base reconstruction that blocks the calculation of B.</summary>
    public const string BaseDivergentCode = RefinementCodes.DivergentBaseCode;

    /// <summary>Problem code of a delta computed for another revision.</summary>
    public const string StaleBaseCode = RefinementCodes.StaleBaseCode;

    /// <summary>Problem code of a write that would land in slot A.</summary>
    public const string SlotAProtectedCode = RefinementCodes.SlotAProtectedCode;

    /// <summary>Problem code of a session the project does not have.</summary>
    public const string UnknownSessionCode = RefinementSessionLog.UnknownSessionCode;

    /// <summary>Problem code of a delta the session never evaluated.</summary>
    public const string UnknownDeltaCode = RefinementSessionLog.UnknownDeltaCode;

    private static readonly JsonSerializerOptions Json = ProjectEndpoints.JsonOptions;

    // The answer a blocked reconstruction gives, the same on every route: missing evidence is a 400 (the user has
    // something to measure), a divergence is a 409 (the measurement exists and disagrees with the preset, which the user
    // resolves on the DSP or by re-capturing).
    private static ProblemHttpResult Blocked(RefinementBaseCheck check) =>
        ApiProblems.Create(
            check.Missing.Count > 0 && check.Sums.Count == 0
                ? StatusCodes.Status400BadRequest
                : StatusCodes.Status409Conflict,
            "Configuração base não confere",
            BaseDivergentCode,
            check.Guidance);

    /// <summary>Maps the refinement routes.</summary>
    public static IEndpointRouteBuilder MapRefinementEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/refinement/base-check",
            (RefinementBaseCheckRequest? body, WizardSessionState state) => BaseCheck(body, state));
        endpoints.MapPost("/api/refinement/evaluate",
            (RefinementEvaluateRequest? body, WizardSessionState state) => Evaluate(body, state));
        endpoints.MapGet("/api/refinement/sessions",
            (WizardSessionState state) => ListSessions(state));
        endpoints.MapGet("/api/refinement/sessions/{sessionId}",
            (string sessionId, WizardSessionState state) => GetSession(sessionId, state));
        endpoints.MapPost("/api/refinement/sessions",
            (RefinementSessionRequest? body, WizardSessionState state) => CreateSession(body, state));
        endpoints.MapPost("/api/refinement/sessions/{sessionId}/apply",
            (string sessionId, RefinementApplyRequest? body, WizardSessionState state) =>
                Apply(sessionId, body, state));
        endpoints.MapPost("/api/refinement/sessions/{sessionId}/return",
            (string sessionId, WizardSessionState state) => ReturnToBase(sessionId, state));
        return endpoints;
    }

    /// <summary>
    /// <c>POST /api/refinement/base-check</c>: reconstructs A and confronts its prediction with the measurement. A
    /// divergence past the verification's tolerance answers 409 with <see cref="BaseDivergentCode"/> and the guidance to
    /// check the preset and the capture — the calculation of B is blocked.
    /// </summary>
    public static Results<JsonHttpResult<RefinementBaseCheckDto>, ProblemHttpResult> BaseCheck(
        RefinementBaseCheckRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new RefinementBaseCheckRequest();

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        if (ResolveInputs(snapshot, request.RoundId, request.AppliedConfigVersionId, request.PlantRoundId,
                out VerificationInputs inputs, out ProblemHttpResult? problem) is false)
        {
            return problem!;
        }

        RefinementBaseCheck check = RefinementBaseReconstruction.Check(inputs);
        RefinementBaseCheckDto dto = ToBaseCheckDto(check);
        if (check.BlocksCandidates)
        {
            return Blocked(check);
        }

        return TypedResults.Json(dto, Json, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>
    /// <c>POST /api/refinement/evaluate</c>: reconstructs A, and only when A reproduces the measurement, evaluates the four
    /// candidates and answers which one the flow recommends.
    /// </summary>
    public static Results<JsonHttpResult<RefinementEvaluationDto>, ProblemHttpResult> Evaluate(
        RefinementEvaluateRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new RefinementEvaluateRequest();

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        if (!ResolveInputs(snapshot, request.RoundId, request.AppliedConfigVersionId, request.PlantRoundId,
                out VerificationInputs inputs, out ProblemHttpResult? problem))
        {
            return problem!;
        }

        RefinementBaseCheck check = RefinementBaseReconstruction.Check(inputs);
        if (check.BlocksCandidates)
        {
            return Blocked(check);
        }

        string pointId = string.IsNullOrWhiteSpace(request.PointId) ? "p5" : request.PointId.Trim();
        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(inputs, refusals: null);
        if (!plants.Any(plant => string.Equals(plant.PointId, pointId, StringComparison.Ordinal)))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Ponto sem medição", NoMeasurementCode,
                $"A rodada não tem solo medido no ponto '{pointId}'.");
        }

        ConfigVersion version = snapshot.ConfigVersions
            .First(entry => string.Equals(entry.Id, inputs.Context.AppliedConfigVersionId, StringComparison.Ordinal));
        RefinementRevision baseRevision = RefinementRevision.Base(version);
        ProductEqCapabilities capabilities = ProductEqCapabilities.FromProfile(snapshot.Profile);

        var context = new RefinementCandidateContext(
            snapshot.Profile,
            snapshot.Car,
            EnvelopeOf(snapshot),
            ProductEqEndpoints.ResolveTarget(snapshot),
            capabilities,
            pointId,
            baseRevision,
            TargetOnGrid(snapshot, TransferReader.Grid),
            EnvelopeMap: snapshot.EnvelopeMap)
        {
            Project = QualityEndpoints.ToSnapshot(snapshot),
            Captures = ProjectMapper.ToCaptureDocuments(snapshot.Captures),
            RoundId = inputs.PlantRound
        };

        RefinementEvaluation evaluation = RefinementCandidateBuilder.Evaluate(version.Channels, plants, context);
        return TypedResults.Json(ToEvaluationDto(evaluation, baseRevision), Json, statusCode: StatusCodes.Status200OK);
    }

    /// <summary><c>GET /api/refinement/sessions</c>: every refinement session of the project.</summary>
    public static JsonHttpResult<IReadOnlyList<RefinementSessionDto>> ListSessions(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        return TypedResults.Json<IReadOnlyList<RefinementSessionDto>>(
            Array.AsReadOnly(snapshot.Refinements.Select(ToSessionDto).ToArray()),
            Json,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary><c>GET /api/refinement/sessions/{sessionId}</c>: one session, or 404.</summary>
    public static Results<JsonHttpResult<RefinementSessionDto>, ProblemHttpResult> GetSession(
        string sessionId, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        RefinementSessionDocument? session = snapshot.Refinements.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, sessionId, StringComparison.Ordinal));
        if (session is null)
        {
            return UnknownSession(sessionId);
        }

        return TypedResults.Json(ToSessionDto(session), Json, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>
    /// <c>POST /api/refinement/sessions</c>: reconstructs A, evaluates the four candidates and records the session. The
    /// route persists the session in the wizard state — a 200 that discarded it would lose the base the operator can
    /// return to.
    /// </summary>
    public static Results<JsonHttpResult<RefinementSessionActionDto>, ProblemHttpResult> CreateSession(
        RefinementSessionRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new RefinementSessionRequest();

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        if (!ResolveInputs(snapshot, request.RoundId, request.AppliedConfigVersionId, request.PlantRoundId,
                out VerificationInputs inputs, out ProblemHttpResult? problem))
        {
            return problem!;
        }

        RefinementBaseCheck check = RefinementBaseReconstruction.Check(inputs);
        if (check.BlocksCandidates)
        {
            return Blocked(check);
        }

        string pointId = string.IsNullOrWhiteSpace(request.PointId) ? "p5" : request.PointId.Trim();
        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(inputs, refusals: null);
        if (!plants.Any(plant => string.Equals(plant.PointId, pointId, StringComparison.Ordinal)))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Ponto sem medição", NoMeasurementCode,
                $"A rodada não tem solo medido no ponto '{pointId}'.");
        }

        ConfigVersion version = snapshot.ConfigVersions
            .First(entry => string.Equals(entry.Id, inputs.Context.AppliedConfigVersionId, StringComparison.Ordinal));
        RefinementRevision baseRevision = RefinementRevision.Base(version);
        var context = new RefinementCandidateContext(
            snapshot.Profile,
            snapshot.Car,
            EnvelopeOf(snapshot),
            ProductEqEndpoints.ResolveTarget(snapshot),
            ProductEqCapabilities.FromProfile(snapshot.Profile),
            pointId,
            baseRevision,
            TargetOnGrid(snapshot, TransferReader.Grid),
            EnvelopeMap: snapshot.EnvelopeMap)
        {
            Project = QualityEndpoints.ToSnapshot(snapshot),
            Captures = ProjectMapper.ToCaptureDocuments(snapshot.Captures),
            RoundId = inputs.PlantRound
        };

        RefinementEvaluation evaluation = RefinementCandidateBuilder.Evaluate(version.Channels, plants, context);
        RefinementSessionDocument session = RefinementSessionLog.Create(
            string.IsNullOrWhiteSpace(request.Id)
                ? "ref-" + Guid.NewGuid().ToString("N")
                : request.Id.Trim(),
            inputs.Context.RoundId!,
            version.Id,
            baseRevision,
            evaluation,
            DateTimeOffset.UtcNow);

        try
        {
            RefinementSessionDocument recorded = state.AddRefinementSession(session);
            return TypedResults.Json(
                new RefinementSessionActionDto(
                    ToSessionDto(recorded),
                    state.RefinementChannels(recorded.Id),
                    "Sessão de refinamento criada. A memória A permanece intacta como backup."),
                Json,
                statusCode: StatusCodes.Status201Created);
        }
        catch (RefinementRefusal refusal)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sessão recusada", refusal.Code, refusal.Message);
        }
    }

    /// <summary>
    /// <c>POST /api/refinement/sessions/{sessionId}/apply</c>: accepts one of the evaluated deltas into memory B. A delta
    /// for another revision answers 409 with <see cref="StaleBaseCode"/>; a write to slot A is refused with
    /// <see cref="SlotAProtectedCode"/>.
    /// </summary>
    public static Results<JsonHttpResult<RefinementSessionActionDto>, ProblemHttpResult> Apply(
        string sessionId, RefinementApplyRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new RefinementApplyRequest();

        if (string.IsNullOrWhiteSpace(request.DeltaId))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Delta não informado", UnknownDeltaCode,
                "Informe o delta a aplicar.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        RefinementSessionDocument? session = snapshot.Refinements.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, sessionId, StringComparison.Ordinal));
        if (session is null)
        {
            return UnknownSession(sessionId);
        }

        RefinementCandidateRecord? candidate = session.Candidates.FirstOrDefault(record =>
            string.Equals(record.DeltaId, request.DeltaId, StringComparison.Ordinal));
        if (candidate is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Delta desconhecido", UnknownDeltaCode,
                $"O delta '{request.DeltaId}' não faz parte da sessão '{sessionId}'.");
        }

        // The delta itself is rebuilt from the session's own record and the version's settings, so what is applied is what
        // was evaluated: the route never accepts a channel list from the body.
        if (!TryDelta(snapshot, session, candidate, out RefinementDelta delta, out ProblemHttpResult? problem))
        {
            return problem!;
        }

        try
        {
            RefinementSessionDocument updated = state.ApplyRefinementDelta(
                sessionId,
                delta,
                request.RevisionId,
                request.ConfigVersionId);

            return TypedResults.Json(
                new RefinementSessionActionDto(
                    ToSessionDto(updated),
                    updated.Applied!.Channels,
                    "Delta aplicado na memória B. A memória A continua guardada como backup."),
                Json,
                statusCode: StatusCodes.Status200OK);
        }
        catch (RefinementRefusal refusal)
        {
            int status = refusal.Code switch
            {
                RefinementCodes.StaleBaseCode => StatusCodes.Status409Conflict,
                RefinementCodes.SlotAProtectedCode => StatusCodes.Status409Conflict,
                RefinementCodes.NoChangeCode => StatusCodes.Status400BadRequest,
                _ => StatusCodes.Status400BadRequest
            };
            return ApiProblems.Create(status, "Aplicação recusada", refusal.Code, refusal.Message);
        }
    }

    /// <summary>
    /// <c>POST /api/refinement/sessions/{sessionId}/return</c>: returns the DSP to the initial memory A. The accepted
    /// revision stays recorded, so the operator can go back to it.
    /// </summary>
    public static Results<JsonHttpResult<RefinementSessionActionDto>, ProblemHttpResult> ReturnToBase(
        string sessionId, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        if (!snapshot.Refinements.Any(candidate =>
                string.Equals(candidate.Id, sessionId, StringComparison.Ordinal)))
        {
            return UnknownSession(sessionId);
        }

        try
        {
            RefinementSessionDocument updated = state.ReturnRefinementToBase(sessionId);
            return TypedResults.Json(
                new RefinementSessionActionDto(
                    ToSessionDto(updated),
                    state.RefinementChannels(updated.Id),
                    "A memória inicial A foi restaurada. O preset atual voltou a ser exatamente o medido."),
                Json,
                statusCode: StatusCodes.Status200OK);
        }
        catch (RefinementRefusal refusal)
        {
            return ApiProblems.Create(
                StatusCodes.Status404NotFound, "Sessão desconhecida", refusal.Code, refusal.Message);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Resolution helpers
    // ---------------------------------------------------------------------------------------------------------------

    private static bool ResolveInputs(
        WizardSessionSnapshot snapshot,
        string? roundId,
        string? appliedVersionId,
        string? plantRoundId,
        out VerificationInputs inputs,
        out ProblemHttpResult? problem)
    {
        inputs = null!;
        problem = null;

        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);
        if (string.IsNullOrWhiteSpace(roundId) || project.Round(roundId) is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem rodada", NoRoundCode,
                string.IsNullOrWhiteSpace(roundId)
                    ? "Informe a rodada em que as somas do preset atual foram medidas."
                    : $"A rodada '{roundId}' não existe no projeto.");
            return false;
        }

        string? versionId = appliedVersionId ?? snapshot.CurrentConfigVersion?.Id;
        if (string.IsNullOrWhiteSpace(versionId) || project.ConfigVersion(versionId) is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Versão aplicada desconhecida", NoVersionCode,
                string.IsNullOrWhiteSpace(versionId)
                    ? "Informe a versão de configuração do preset atual: é contra ela que as somas são comparadas."
                    : $"O projeto não tem a versão de configuração '{versionId}'.");
            return false;
        }

        ConfigVersion applied = project.ConfigVersion(versionId)!;
        var context = new VerificationContext(
            Intent: nameof(PresetIntent.ExistingPreset),
            PresetConfigVersionId: applied.Id,
            RoundId: roundId!,
            RoundConfigVersionId: project.Round(roundId!)!.ConfigVersionId,
            AppliedConfigVersionId: applied.Id,
            BaseConfigVersionId: null);

        inputs = new VerificationInputs(
            project,
            ProjectMapper.ToCaptureDocuments(snapshot.Captures),
            context,
            applied.Channels,
            snapshot.Profile,
            snapshot.Variants,
            TargetSumIds: null,
            PlantRoundId: string.IsNullOrWhiteSpace(plantRoundId)
                ? VerificationEndpoints.AcquisitionRoundOf(snapshot, roundId!)
                : plantRoundId);
        return true;
    }

    private static bool TryDelta(
        WizardSessionSnapshot snapshot,
        RefinementSessionDocument session,
        RefinementCandidateRecord candidate,
        out RefinementDelta delta,
        out ProblemHttpResult? problem)
    {
        delta = null!;
        problem = null;

        ConfigVersion? baseVersion = snapshot.ConfigVersions.FirstOrDefault(version =>
            string.Equals(version.Id, session.Base.ConfigVersionId, StringComparison.Ordinal));
        if (baseVersion is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status409Conflict, "Versão da sessão ausente", StaleBaseCode,
                $"A versão de configuração '{session.Base.ConfigVersionId}' da sessão não existe mais no projeto.");
            return false;
        }

        // A session's candidates are always evaluated over A, so the delta is rebuilt against A — never against whatever
        // the DSP plays now. That is what lets the staleness rule decide: a delta computed over A, applied while the session
        // is already on B, is stale and refused, instead of being mistaken for a delta with nothing to change.
        IReadOnlyList<ChannelConfig> baseChannels = baseVersion.Channels;
        RefinementRevision evaluatedOver = session.Base;
        IReadOnlyList<ChannelConfig> target = CandidateSettings(session, candidate);
        if (target.Count == 0)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status409Conflict, "Delta não reproduzível", StaleBaseCode,
                "O delta não pôde ser reconstruído a partir das medições atuais. Gere os candidatos novamente.");
            return false;
        }

        delta = RefinementDelta.Create(
            candidate.DeltaId,
            candidate.Kind,
            evaluatedOver,
            baseChannels,
            target,
            "Delta registrado pela sessão.");

        if (!string.Equals(delta.Fingerprint, candidate.Fingerprint, StringComparison.Ordinal))
        {
            problem = ApiProblems.Create(
                StatusCodes.Status409Conflict, "Delta de outra revisão", StaleBaseCode,
                "O delta registrado não corresponde mais às medições atuais. Gere os candidatos novamente.");
            return false;
        }

        if (!delta.AppliesOver(session.CurrentRevision))
        {
            problem = ApiProblems.Create(
                StatusCodes.Status409Conflict, "Delta de outra revisão", StaleBaseCode,
                $"Este delta foi calculado para a revisão '{delta.Base.RevisionId}' e não pode ser aplicado sobre " +
                $"'{session.CurrentRevision.RevisionId}'.");
            return false;
        }

        return true;
    }

    // The settings a candidate dials, exactly as the evaluation recorded them. The route never rebuilds a candidate from
    // a fresh evaluation: applying a delta must write what the operator read and accepted, not whatever the engines
    // compute today.
    private static IReadOnlyList<ChannelConfig> CandidateSettings(
        RefinementSessionDocument session, RefinementCandidateRecord candidate) =>
        candidate.Channels ?? Array.Empty<ChannelConfig>();

    private static ProblemHttpResult UnknownSession(string sessionId) =>
        ApiProblems.Create(
            StatusCodes.Status404NotFound, "Sessão desconhecida", UnknownSessionCode,
            $"A sessão de refinamento '{sessionId}' não está no projeto aberto.");

    private static OperationalEnvelope? EnvelopeOf(WizardSessionSnapshot snapshot) =>
        snapshot.EnvelopeMap is { } map
            ? EnvelopeRules.EnvelopeOf(map, snapshot.EnvelopeTrials ?? Array.Empty<StepTestTrial>())
            : null;

    private static IReadOnlyList<double?>? TargetOnGrid(WizardSessionSnapshot snapshot, IReadOnlyList<double> grid)
    {
        TargetCurve? curve = ProductEqEndpoints.ResolveTarget(snapshot);
        if (curve is null)
        {
            return null;
        }

        var values = new double?[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            values[i] = curve.LevelAt(grid[i]) is { } level && double.IsFinite(level) ? level : null;
        }

        return Array.AsReadOnly(values);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // DTO mapping
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The base reconstruction as the API shows it (T23.1), with every non-finite scalar turned into null.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="check"/> is null.</exception>
    public static RefinementBaseCheckDto ToBaseCheckDto(RefinementBaseCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);

        var sums = new RefinementSumDto[check.Sums.Count];
        for (int i = 0; i < check.Sums.Count; i++)
        {
            SumComparison sum = check.Sums[i];
            var bands = new RefinementBandDto[sum.Bands.Count];
            for (int j = 0; j < sum.Bands.Count; j++)
            {
                SumBand band = sum.Bands[j];
                bands[j] = new RefinementBandDto(
                    band.Junction, Fn(band.RmsErrorDb), Fn(band.PredictedDipDb), Fn(band.MeasuredDipDb),
                    Fn(band.ArrivalDifferenceMs), band.Bins);
            }

            sums[i] = new RefinementSumDto(
                sum.Key,
                sum.MemberChannelIds,
                sum.PointId,
                Array.AsReadOnly(bands),
                Fn(sum.WorstRmsErrorDb),
                Fn(sum.MeasuredArrivalMs),
                sum.MeasurementId,
                sum.MagnitudePassed,
                sum.HasFullCoverage);
        }

        return new RefinementBaseCheckDto(
            check.Passed,
            check.BlocksCandidates,
            Array.AsReadOnly(sums),
            Fn(check.WorstRmsErrorDb),
            Fn(check.WorstArrivalDifferenceMs),
            check.Missing,
            check.Guidance);
    }

    /// <summary>The evaluation as the API shows it (T23.2).</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static RefinementEvaluationDto ToEvaluationDto(
        RefinementEvaluation evaluation, RefinementRevision baseRevision)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        ArgumentNullException.ThrowIfNull(baseRevision);

        return new RefinementEvaluationDto(
            baseRevision.Fingerprint,
            ToMetricsDto(evaluation.Base),
            Array.AsReadOnly(evaluation.Candidates.Select(ToCandidateDto).ToArray()),
            evaluation.Recommended.Delta.DeltaId,
            evaluation.PreservedBase,
            evaluation.Justification);
    }

    /// <summary>One candidate as the API shows it (T23.2).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="candidate"/> is null.</exception>
    public static RefinementCandidateDto ToCandidateDto(RefinementCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        var changes = new RefinementChangeDto[candidate.Delta.Changes.Count];
        for (int i = 0; i < candidate.Delta.Changes.Count; i++)
        {
            RefinementChange change = candidate.Delta.Changes[i];
            changes[i] = new RefinementChangeDto(
                change.ChannelId, change.Kind.ToString(), change.Before, change.After);
        }

        return new RefinementCandidateDto(
            candidate.Delta.DeltaId,
            candidate.Kind.ToString(),
            candidate.Delta.Fingerprint,
            candidate.Delta.ChangeCount,
            Array.AsReadOnly(changes),
            ToMetricsDto(candidate.Metrics),
            new RefinementComparisonDto(
                Fn(candidate.Comparison.GainDb),
                Fn(candidate.Comparison.JunctionGainDb),
                Fn(candidate.Comparison.SymmetryGainDb),
                Fn(candidate.Comparison.TimbreGainDb),
                candidate.Comparison.WithinRepeatability),
            candidate.Recommended,
            candidate.Preserved,
            candidate.Reason,
            candidate.Delta.Summary,
            candidate.PostEq);
    }

    /// <summary>The candidate's readings as the API shows them (T23.2).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="metrics"/> is null.</exception>
    public static RefinementMetricsDto ToMetricsDto(RefinementMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);

        var dips = metrics.JunctionDipsDb
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new RefinementJunctionDipDto(pair.Key, Fn(pair.Value)))
            .ToArray();

        return new RefinementMetricsDto(
            Fn(metrics.TimbreDifferenceDb),
            Fn(metrics.TimbreDeviationDb),
            Fn(metrics.SymmetryDb),
            Array.AsReadOnly(dips),
            Fn(metrics.WorstJunctionDipDb),
            Fn(metrics.ErrorDb),
            metrics.ChangeCount);
    }

    /// <summary>The session as the API shows it (T23.3).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    public static RefinementSessionDto ToSessionDto(RefinementSessionDocument session)
    {
        ArgumentNullException.ThrowIfNull(session);

        RefinementRevision current = session.CurrentRevision;
        var candidates = new RefinementCandidateDto[session.Candidates.Count];
        for (int i = 0; i < session.Candidates.Count; i++)
        {
            RefinementCandidateRecord record = session.Candidates[i];
            var changes = new RefinementChangeDto[record.Changes.Count];
            for (int j = 0; j < record.Changes.Count; j++)
            {
                RefinementChange change = record.Changes[j];
                changes[j] = new RefinementChangeDto(
                    change.ChannelId, change.Kind.ToString(), change.Before, change.After);
            }

            // The readings the evaluation made are persisted with the candidate, so a reopened session shows the same
            // numbers the operator saw: a session that dropped them would show a recommendation with nothing behind it.
            candidates[i] = new RefinementCandidateDto(
                record.DeltaId,
                record.Kind.ToString(),
                record.Fingerprint,
                record.ChangeCount,
                Array.AsReadOnly(changes),
                ToMetricsDto(record.Metrics),
                new RefinementComparisonDto(
                    Fn(record.Comparison.GainDb),
                    Fn(record.Comparison.JunctionGainDb),
                    Fn(record.Comparison.SymmetryGainDb),
                    Fn(record.Comparison.TimbreGainDb),
                    record.Comparison.WithinRepeatability),
                record.Recommended,
                record.Preserved,
                record.Reason,
                string.Empty,
                record.PostEq);
        }

        return new RefinementSessionDto(
            session.Id,
            session.RoundId,
            session.AppliedConfigVersionId,
            session.Base.RevisionId,
            session.Base.ConfigVersionId,
            session.Base.Fingerprint,
            session.CurrentSlot.ToString(),
            current.RevisionId,
            session.Applied?.DeltaId,
            session.Applied?.Revision.RevisionId,
            session.Applied?.Revision.ConfigVersionId,
            session.IsOnBase,
            Array.AsReadOnly(candidates),
            session.CreatedUtc,
            session.UpdatedUtc);
    }

    private static double? Fn(double value) => double.IsFinite(value) ? value : null;

    private static double? Fn(double? value) => value is { } number && double.IsFinite(number) ? number : null;
}
