using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Finetune;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Api.Endpoints;

/// <summary>Request body for <c>POST /api/wizard/junction/evaluate</c> (Req. 22.4, 22.5, 22.8).</summary>
/// <param name="RoundId">The round the junction's plants come from; the project's latest when null.</param>
/// <param name="SubChannelId">The subwoofer's channel; the project's only subwoofer when null.</param>
/// <param name="LeftMidbassChannelId">The left midbass; the project's own when null.</param>
/// <param name="RightMidbassChannelId">The right midbass; the project's own when null.</param>
/// <param name="JunctionClass">"Bass" (the default), "MidbassMid" or "MidTweeter".</param>
/// <param name="FrontShiftTicks">The front's delay relative to the subwoofer, in device ticks.</param>
/// <param name="SubInvert">The subwoofer's polarity is at 180°.</param>
/// <param name="SubLevelDb">The subwoofer's level relative to the front, in dB.</param>
/// <param name="RotationDegrees">The rotation dialled on the subwoofer; null or zero for none (Req. 22.6).</param>
/// <param name="CursorHz">The cursor's frequency, in Hz; the crossing when null.</param>
/// <param name="PointId">The microphone point the filtered IR is drawn at; the first common point when null.</param>
/// <param name="Intent">A new tuning or a reference to an existing preset (Req. 16.9).</param>
/// <param name="PresetConfigVersionId">The existing preset's version; required with "ExistingPreset".</param>
/// <param name="CandidateId">The candidate the configuration derives from; null when it is the user's own.</param>
/// <param name="SolutionId">The solution the configuration came from; null when it did not come from one.</param>
/// <param name="IncludeFilteredIr">Whether to band-pass both ways' impulses at the cursor; true by default.</param>
public sealed record EvaluateJunctionRequest(
    string? RoundId = null,
    string? SubChannelId = null,
    string? LeftMidbassChannelId = null,
    string? RightMidbassChannelId = null,
    string? JunctionClass = null,
    int FrontShiftTicks = 0,
    bool SubInvert = false,
    double SubLevelDb = 0.0,
    double? RotationDegrees = null,
    double? CursorHz = null,
    string? PointId = null,
    PresetIntent Intent = PresetIntent.NewTuning,
    string? PresetConfigVersionId = null,
    string? CandidateId = null,
    string? SolutionId = null,
    bool IncludeFilteredIr = true);

/// <summary>Request body for <c>POST /api/wizard/junction/align-at-cursor</c> (Req. 22.3, T22.3).</summary>
/// <param name="RoundId">The round the impulses come from; the project's latest when null.</param>
/// <param name="SubChannelId">The lower way's channel: the subwoofer on the bass junction, the midbass on the upper ones.
/// The project's own channel of that role when null.</param>
/// <param name="MidbassChannelId">The upper way's channel: the midbass on the bass junction, the midrange on the
/// midbass↔mid one, the tweeter on the mid↔tweeter one. The left one of that role when null.</param>
/// <param name="CursorHz">The cursor's frequency, in Hz.</param>
/// <param name="PointId">The microphone point to align at; the first common point when null.</param>
/// <param name="JunctionClass">"Bass" (the default), "MidbassMid" or "MidTweeter" (T22.3).</param>
public sealed record AlignAtCursorRequest(
    string? RoundId = null,
    string? SubChannelId = null,
    string? MidbassChannelId = null,
    double CursorHz = 0.0,
    string? PointId = null,
    string? JunctionClass = null);

/// <summary>The alignment as the API shows it (Req. 22.3).</summary>
/// <param name="Ticks">The device tick the correlation read; may be negative when the front would have to be advanced.</param>
/// <param name="DelayMs">The delay of <paramref name="Ticks"/> on the grid, in ms.</param>
/// <param name="IsFeasible">True when the device takes the tick.</param>
/// <param name="IsUsable">True when the reading can be dialled: feasible and not pinned on the search window's edge.</param>
/// <param name="Reason">Why the reading cannot be dialled, in Portuguese; null when it can.</param>
public sealed record AlignAtCursorDto(
    double RawDelayMs,
    int Ticks,
    double DelayMs,
    bool IsFeasible,
    bool IsUsable,
    double Coefficient,
    bool InvertPolarity,
    bool EdgePinned,
    double CursorHz,
    double BandLowHz,
    double BandHighHz,
    string? PointId,
    string? Reason);

/// <summary>The junction evaluation as the API shows it (Req. 22.4, 22.5, 22.8, 21.10).</summary>
/// <param name="Context">The structured result: the intent, the ids, the profile revision, the condition and the
/// metrics.</param>
/// <param name="CycleSkipMarks">The device ticks a Salto_de_Ciclo lands on, counted from the dialled shift (Req. 22.2).</param>
public sealed record JunctionEvaluationDto(
    SheetContextDto Context,
    int FrontShiftTicks,
    double FrontShiftMs,
    bool SubInvert,
    double SubLevelDb,
    double SubGainDb,
    double FrontGainDb,
    double? RotationDegrees,
    double CursorHz,
    double? CrossingHz,
    double? MarginOct,
    double? Width30Oct,
    double? LossDb,
    double? DipDb,
    bool MeetsDipLimit,
    double? RobustNullDb,
    bool RotationOffered,
    IReadOnlyList<int> CycleSkipMarks,
    List<double?[]> PredictedSum,
    List<double?[]> LowerFilteredIr,
    List<double?[]> UpperFilteredIr,
    JunctionVisualDto? Visual = null);

/// <summary>
/// The junction's visual readings as the API shows them (T22.3, UX innovations #1, #2, #4 and #6). Every curve is a
/// <c>[Hz, dB]</c> pair list with the null points preserved; every scalar is a number or null, never NaN or ±Infinity.
/// </summary>
/// <param name="IdealCoherentSumDb">The coherent ceiling <c>|A| + |B|</c>: what the sum would reach with no phase loss. The
/// view draws it as the dashed golden line and shades the gap to the predicted sum.</param>
/// <param name="PhaseMatchPercent">The share of the reading window, in percent, where the two ways hold within ±30°.</param>
/// <param name="ElectricalCrossingHz">Where the two ways' electrical corners meet, in Hz; null when either is unstated.</param>
/// <param name="AcousticCrossingHz">Where the measured responses actually cross, in Hz; null when they do not.</param>
/// <param name="FrontAnchor">How firmly the bass is anchored at the front, in [0, 1].</param>
/// <param name="FrontAnchorReason">Why the anchor is not firm, in Portuguese; null when it is.</param>
public sealed record JunctionVisualDto(
    List<double?[]> IdealCoherentSumDb,
    double PhaseMatchPercent,
    double? ElectricalCrossingHz,
    double? AcousticCrossingHz,
    double FrontAnchor,
    string? FrontAnchorReason);

/// <summary>Request body for <c>POST /api/variants</c> (Req. 22.7).</summary>
/// <param name="Name">The name the user reads; "Variante do ajuste fino" when null.</param>
/// <param name="BaseConfigVersionId">The configuration version the variant starts from; required.</param>
/// <param name="Channels">The variant's channel settings, exactly as the user dialled them.</param>
/// <param name="Origin">Where the variant came from; "ajuste fino" when null.</param>
public sealed record SaveVariantRequest(
    string? Name = null,
    string? BaseConfigVersionId = null,
    IReadOnlyList<ChannelConfig>? Channels = null,
    string? Origin = null);

/// <summary>The saved variant as the API shows it (Req. 22.7).</summary>
public sealed record VariantDto(
    string Id,
    string Name,
    string BaseConfigVersionId,
    string Origin,
    IReadOnlyList<ChannelConfig> Channels);

/// <summary>
/// The fine-tune tool's routes (Req. 22.3–22.8): <c>POST /api/wizard/junction/evaluate</c>,
/// <c>POST /api/wizard/junction/align-at-cursor</c> and <c>POST /api/variants</c>. The handlers are static so a test calls
/// them without a server; the arithmetic stays in <see cref="FineTuneEvaluator"/> and <see cref="FineTuneAligner"/>.
/// </summary>
public static class FineTuneEndpoints
{
    /// <summary>Problem code of a request the project cannot serve.</summary>
    public const string InvalidRequestCode = "INVALID_REQUEST";

    /// <summary>Problem code of a missing channel or round.</summary>
    public const string UnknownChannelCode = "UNKNOWN_CHANNEL";

    /// <summary>Problem code of a configuration the device does not accept.</summary>
    public const string InvalidConfigurationCode = "INVALID_CONFIGURATION";

    /// <summary>Problem code of a variant whose base version the project does not have.</summary>
    public const string UnknownBaseVersionCode = "UNKNOWN_BASE_VERSION";

    /// <summary>Problem code of a sum that the summability rule refuses.</summary>
    public const string RefusedSumCode = "REFUSED_SUM";

    /// <summary>Problem code of a point without the impulses the alignment needs.</summary>
    public const string NoImpulseCode = "NO_IMPULSE";

    private static readonly JsonSerializerOptions Json = WizardEndpoints.SheetJsonOptions;

    /// <summary>Maps the fine-tune routes.</summary>
    public static IEndpointRouteBuilder MapFineTuneEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost(
            "/api/wizard/junction/evaluate",
            (EvaluateJunctionRequest? request, WizardSessionState state) => EvaluateJunction(request, state));
        endpoints.MapPost(
            "/api/wizard/junction/align-at-cursor",
            (AlignAtCursorRequest? request, WizardSessionState state) => AlignAtCursor(request, state));
        endpoints.MapPost("/api/variants", (SaveVariantRequest? request, WizardSessionState state) => SaveVariant(request, state));
        return endpoints;
    }

    /// <summary><c>POST /api/wizard/junction/evaluate</c>: the junction's metrics for the dialled configuration.</summary>
    public static Results<JsonHttpResult<JunctionEvaluationDto>, ProblemHttpResult> EvaluateJunction(
        EvaluateJunctionRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new EvaluateJunctionRequest();

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);

        if (!TryResolve(request, snapshot, project, out Resolved resolved, out ProblemHttpResult? problem))
        {
            return problem!;
        }

        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);
        if (!TryBuildRequest(
                request.Intent, request.PresetConfigVersionId, resolved, project, documents, snapshot.Profile,
                out SubSolveRequest solveRequest, out problem))
        {
            return problem!;
        }

        // The cursor is the user's; without one the view reads the middle of the class's crossing window, the frequency
        // the junction's own band is centred on. A cursor that was GIVEN but is not a positive frequency is refused
        // instead of being replaced by the default: the user would otherwise read the metrics of a frequency they did
        // not ask for (Req. 22.4).
        if (request.CursorHz is { } given && !(double.IsFinite(given) && given > 0.0))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Cursor inválido", InvalidRequestCode,
                "A frequência do cursor precisa ser um número positivo de hertz.");
        }

        double cursorHz = request.CursorHz
            ?? Math.Sqrt(resolved.Junction.CrossingWindow.Lo * resolved.Junction.CrossingWindow.Hi);

        FineTuneImpulses? impulses = null;
        string pointId = request.PointId ?? resolved.DefaultPointId ?? "p1";
        if (request.IncludeFilteredIr)
        {
            impulses = TryReadImpulses(project, documents, resolved, pointId, out string? impulseProblem);
            if (impulses is null && impulseProblem is not null)
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Sem impulsos", NoImpulseCode, impulseProblem);
            }
        }

        var config = new FineTuneConfig(
            request.FrontShiftTicks, request.SubInvert, request.SubLevelDb, request.RotationDegrees);

        FineTuneEvaluation evaluation;
        try
        {
            evaluation = FineTuneEvaluator.Evaluate(new FineTuneInputs(
                solveRequest,
                config,
                cursorHz,
                resolved.RoundId,
                pointId,
                request.Intent,
                request.PresetConfigVersionId,
                // The base the evaluation derives from is the configuration it actually scored, not the round's raw v0.
                resolved.ConfigVersionId,
                request.CandidateId,
                request.SolutionId,
                impulses));
        }
        catch (ArgumentException exception)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Configuração inválida", InvalidConfigurationCode, exception.Message);
        }

        DeviceGrid grid = snapshot.Profile.Grid;

        return TypedResults.Json(
            new JunctionEvaluationDto(
                WizardEndpoints.ToContextDto(evaluation.Context),
                config.FrontShiftTicks,
                grid.DelayMs(config.FrontShiftTicks),
                config.SubInvert,
                config.SubLevelDb,
                evaluation.SubGainDb,
                evaluation.FrontGainDb,
                evaluation.Context.Metric(FineTuneEvaluator.RotationKey) is { IsAvailable: true } rotation
                    ? rotation.Value
                    : null,
                evaluation.CursorHz,
                Fn(evaluation.CrossingHz),
                Fn(evaluation.MarginOct),
                Fn(evaluation.Width30Oct),
                Fn(evaluation.LossDb),
                Fn(evaluation.DipDb),
                evaluation.MeetsDipLimit,
                Fn(evaluation.RobustNullDb),
                evaluation.RotationOffered,
                FineTuneAligner.CycleSkipMarks(config.FrontShiftTicks, evaluation.CrossingHz, grid),
                CurveValue.ToPairs(evaluation.PredictedSumDb),
                CurveValue.ToPairs(evaluation.LowerFilteredIr),
                CurveValue.ToPairs(evaluation.UpperFilteredIr),
                VisualOf(evaluation.Visual)),
            Json,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary>
    /// The visual readings as the JSON contract writes them (T22.3): every scalar that is not finite becomes null, so the
    /// payload never carries <c>NaN</c> or <c>±Infinity</c> — which no JSON parser accepts — and every curve keeps its
    /// null points. Null in, null out.
    /// </summary>
    /// <param name="visual">The readings the evaluator computed; null when the junction had none.</param>
    public static JunctionVisualDto? VisualOf(JunctionVisualReadings? visual)
    {
        if (visual is null)
        {
            return null;
        }

        return new JunctionVisualDto(
            ToPairs(visual.IdealCoherentSumDb),
            double.IsFinite(visual.PhaseMatchPercent) ? visual.PhaseMatchPercent : 0.0,
            Fn(visual.ElectricalCrossingHz),
            Fn(visual.AcousticCrossingHz),
            double.IsFinite(visual.FrontAnchor) ? visual.FrontAnchor : 0.0,
            visual.FrontAnchorReason);
    }

    private static List<double?[]> ToPairs(IReadOnlyList<SignalPoint> points)
    {
        var pairs = new List<double?[]>(points.Count);
        foreach (SignalPoint point in points)
        {
            pairs.Add([point.X, double.IsFinite(point.Y) ? point.Y : null]);
        }

        return pairs;
    }

    /// <summary><c>POST /api/wizard/junction/align-at-cursor</c>: the delay the band-limited correlation reads at the
    /// cursor, snapped to the device's grid (Req. 22.3).</summary>
    public static Results<JsonHttpResult<AlignAtCursorDto>, ProblemHttpResult> AlignAtCursor(
        AlignAtCursorRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new AlignAtCursorRequest();

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);

        // T22.3: the alignment reads ANY active junction, not only the bass one. The class decides which two roles the
        // request's two channel ids name, so "sub" and "midbass" mean the lower and upper way of whichever junction the
        // caller asked for.
        JunctionClass junction = JunctionClass.Bass;
        if (!string.IsNullOrWhiteSpace(request.JunctionClass) && !TryJunctionClass(request.JunctionClass, out junction))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Junção inválida", InvalidRequestCode,
                $"A junção '{request.JunctionClass}' não existe; use " +
                $"{string.Join(", ", JunctionClass.All.Select(c => c.Name))}.");
        }

        if (!(double.IsFinite(request.CursorHz) && request.CursorHz > 0.0))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Cursor inválido", InvalidRequestCode,
                "Informe a frequência do cursor, em Hz, para alinhar a junção.");
        }

        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);
        string? roundId = request.RoundId ?? project.Rounds.OrderBy(round => round.CreatedUtc).LastOrDefault()?.Id;
        if (string.IsNullOrWhiteSpace(roundId) || project.Round(roundId) is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem rodada", InvalidRequestCode,
                "O projeto ainda não tem nenhuma rodada de medição.");
        }

        if (!TryResolveWays(
                project, request.SubChannelId, request.MidbassChannelId, junction,
                out ChannelSetup lowerWay, out ChannelSetup upperWay, out ProblemHttpResult? wayProblem))
        {
            return wayProblem!;
        }

        string pointId = request.PointId
            ?? FirstCommonPoint(documents, roundId, lowerWay.ChannelId, upperWay.ChannelId)
            ?? "p1";

        if (TryReadWayImpulses(
                project, documents, roundId, lowerWay, upperWay, pointId, snapshot.Profile,
                out FineTuneImpulses? impulses, out string? impulseProblem) is false || impulses is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem impulsos", NoImpulseCode,
                impulseProblem ?? $"As capturas de '{lowerWay.ChannelId}' e '{upperWay.ChannelId}' no ponto " +
                $"'{pointId}' não estão disponíveis.");
        }

        // The correlation reads the ways as the drivers and the cabin produced them: the round's own chain is divided out
        // first, so the delay it already carried is not mistaken for a difference between the ways. The value the tool
        // dials is the front block's WHOLE delay, which is what the reading gives once the captures' own delays are gone.
        double[] lower = FineTuneEvaluator.Deembed(impulses.Lower, snapshot.Profile);
        double[] upper = FineTuneEvaluator.Deembed(impulses.Upper, snapshot.Profile);

        FineTuneAlignment alignment = FineTuneAligner.AlignAtCursor(
            lower, upper, impulses.Lower.SampleRateHz, request.CursorHz, snapshot.Profile.Grid);

        return TypedResults.Json(
            new AlignAtCursorDto(
                alignment.RawDelayMs,
                alignment.Ticks,
                alignment.DelayMs,
                alignment.IsFeasible,
                alignment.IsUsable,
                alignment.Coefficient,
                alignment.InvertPolarity,
                alignment.EdgePinned,
                alignment.CursorHz,
                alignment.BandLowHz,
                alignment.BandHighHz,
                pointId,
                alignment.Reason),
            Json,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary><c>POST /api/variants</c>: records the dialled configuration as a Variante of the project, preserving the
    /// base configuration version it derives from (Req. 22.7).</summary>
    public static Results<JsonHttpResult<VariantDto>, ProblemHttpResult> SaveVariant(
        SaveVariantRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new SaveVariantRequest();

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);

        if (string.IsNullOrWhiteSpace(request.BaseConfigVersionId) ||
            project.ConfigVersion(request.BaseConfigVersionId) is not { } baseVersion)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Versão base desconhecida", UnknownBaseVersionCode,
                string.IsNullOrWhiteSpace(request.BaseConfigVersionId)
                    ? "Informe a versão de configuração de onde a variante parte."
                    : $"O projeto não tem a versão de configuração '{request.BaseConfigVersionId}'.");
        }

        if (request.Channels is not { Count: > 0 } channels)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem canais", InvalidRequestCode,
                "A variante precisa das configurações de canal que o usuário dialou.");
        }

        DeviceGrid grid = snapshot.Profile.Grid;
        var copied = new ChannelConfig[channels.Count];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < channels.Count; i++)
        {
            ChannelConfig channel = channels[i];
            if (channel is null || string.IsNullOrWhiteSpace(channel.ChannelId))
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Canal inválido", InvalidRequestCode,
                    "Toda configuração de canal da variante precisa de um identificador.");
            }

            if (project.Channel(channel.ChannelId) is null)
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Canal desconhecido", UnknownChannelCode,
                    $"O canal '{channel.ChannelId}' não existe no projeto.");
            }

            // Two entries for one channel would leave the variant with two different settings for the same output, and
            // whichever the reader took last would silently win.
            if (!seen.Add(channel.ChannelId))
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Canal repetido", InvalidConfigurationCode,
                    $"O canal '{channel.ChannelId}' aparece mais de uma vez na variante. Envie uma configuração por canal.");
            }

            GridResult<int> delay = CheckDialledDelay(channel.DelayMs, grid, channel.ChannelId);
            if (!delay.IsAccepted)
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Delay fora da grade", InvalidConfigurationCode, delay.Message!);
            }

            if (!double.IsFinite(channel.GainDb) ||
                Math.Abs(channel.GainDb - grid.QuantizeGainDb(channel.GainDb)) > 1e-9)
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Ganho fora da grade", InvalidConfigurationCode,
                    $"O ganho de {PtBr.Number(channel.GainDb, 2)} dB do canal '{channel.ChannelId}' não é um passo da " +
                    $"grade de ganho do perfil ({PtBr.Number(grid.Gain.MinDb, 2)} dB a " +
                    $"{PtBr.Number(grid.Gain.MaxDb, 2)} dB, passo de {PtBr.Number(grid.Gain.StepDb, 2)} dB).");
            }

            // The rotation is validated by the SAME policy and grid the evaluator uses, so a variant can never record an
            // angle the tool could not have dialled: null and 0 are "no rotation", a positive angle needs a verified law,
            // and any angle must be one of the profile's own steps. A negative angle used to pass untouched.
            if (channel.RotationDegrees is { } degrees && !(degrees == 0.0))
            {
                if (!(degrees > 0.0))
                {
                    return ApiProblems.Create(
                        StatusCodes.Status400BadRequest, "Rotação inválida", InvalidConfigurationCode,
                        $"A rotação de {PtBr.Number(degrees, 2)}° do canal '{channel.ChannelId}' não existe: use 0 para " +
                        "nenhuma rotação ou um ângulo positivo que a lei do perfil realize.");
                }

                if (!snapshot.Profile.CanProposeRotation)
                {
                    return ApiProblems.Create(
                        StatusCodes.Status400BadRequest, "Rotação não verificada", InvalidConfigurationCode,
                        "A lei de rotação deste perfil não está verificada; a variante não pode carregar uma rotação.");
                }

                // The realization is read from the same policy the evaluator reads, at the channel's own reference, so an
                // angle off the profile's step is refused here exactly as it would be by the engine.
                double referenceHz = DeclaredChain.RotationReferenceOf(channel, project.Channel(channel.ChannelId)?.Role);
                IReadOnlyList<RotationChoice> realizable = PhaseControlPolicy.RotationChoices(
                    snapshot.Profile, referenceHz > 0.0 ? referenceHz : JunctionClass.Bass.CrossingWindow.Lo);
                if (!realizable.Any(choice => Math.Abs(choice.Degrees - degrees) <= 1e-6))
                {
                    return ApiProblems.Create(
                        StatusCodes.Status400BadRequest, "Rotação fora da grade", InvalidConfigurationCode,
                        $"A rotação de {PtBr.Number(degrees, 2)}° do canal '{channel.ChannelId}' não é um passo da lei " +
                        $"verificada deste perfil em {PtBr.Number(referenceHz, 0)} Hz.");
                }
            }

            // An all-pass is a phase control like the rotation, and it is only realizable when the profile's law is
            // verified: recording one on a profile without it would save a setting the DSP cannot dial (Req. 12.7).
            if (channel.AllPass is not null && !snapshot.Profile.CanProposeAllPass)
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "All-pass não verificado", InvalidConfigurationCode,
                    "A lei de all-pass deste perfil não está verificada; a variante não pode carregar um all-pass.");
            }

            copied[i] = channel with { DelayMs = grid.DelayMs(delay.Value) };
        }

        string name = string.IsNullOrWhiteSpace(request.Name) ? "Variante do ajuste fino" : request.Name.Trim();
        string origin = string.IsNullOrWhiteSpace(request.Origin) ? "ajuste fino" : request.Origin.Trim();
        var variant = new VariantDocument(
            Id: VariantId(snapshot.Variants, name),
            Name: name,
            BaseConfigVersionId: baseVersion.Id,
            Channels: Array.AsReadOnly(copied),
            Origin: origin);

        try
        {
            state.AddVariant(variant);
        }
        catch (ArgumentException exception)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Variante inválida", InvalidRequestCode, exception.Message);
        }

        return TypedResults.Json(
            new VariantDto(
                variant.Id, variant.Name, variant.BaseConfigVersionId, variant.Origin, variant.Channels),
            Json,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary>The variant's id: a slug of its name plus a number that makes it unique among the project's existing
    /// variants, so saving the same name twice never collides with — or overwrites — the earlier one.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="existing"/> is null.</exception>
    public static string VariantId(IReadOnlyList<VariantDocument> existing, string name)
    {
        ArgumentNullException.ThrowIfNull(existing);
        string slug = Slug(name);
        string id = "variant-" + slug;
        for (int suffix = 2; existing.Any(variant => string.Equals(variant.Id, id, StringComparison.Ordinal)); suffix++)
        {
            id = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"variant-{slug}-{suffix}");
        }

        return id;
    }

    /// <summary>
    /// The delay a variant may record: a finite value that is EXACTLY a multiple of the device's step and inside its
    /// range (Req. 22.1). A value between two steps is refused instead of being snapped, because a variant the tool
    /// saved must be the configuration the user dialled — snapping would record a delay nobody chose.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="grid"/> is null.</exception>
    private static GridResult<int> CheckDialledDelay(double delayMs, DeviceGrid grid, string channelId)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (!double.IsFinite(delayMs))
        {
            return new GridResult<int>(
                GridStatus.Rejected, 0, "DELAY_NOT_FINITE",
                $"O delay do canal '{channelId}' precisa ser um número finito de milissegundos.");
        }

        double quotient = delayMs / grid.DelayStepMs;
        double nearest = Math.Round(quotient);
        if (Math.Abs(quotient - nearest) > 1e-6)
        {
            return new GridResult<int>(
                GridStatus.Rejected, (int)Math.Clamp(nearest, int.MinValue, int.MaxValue), "DELAY_OFF_GRID",
                $"O delay de {PtBr.Number(delayMs, 3)} ms do canal '{channelId}' não é um passo de " +
                $"{PtBr.Number(grid.DelayStepMs, 2)} ms da grade do perfil.");
        }

        return grid.CheckDelayTicks((int)nearest, channelId);
    }

    private static string Slug(string name)
    {
        var builder = new System.Text.StringBuilder(name.Length);
        foreach (char character in name.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(character) && character < 128)
            {
                builder.Append(char.ToLowerInvariant(character));
            }
            else if (character is ' ' or '-' or '_')
            {
                builder.Append('-');
            }
        }

        string slug = builder.ToString().Trim('-');
        return slug.Length == 0 ? "variante" : slug;
    }

    // The round, the channels, the junction class, the point the fine-tune routes read and the configuration version
    // being EVALUATED — the project's current one, not the round's raw v0.
    private sealed record Resolved(
        string RoundId,
        ChannelSetup Sub,
        ChannelSetup LeftMidbass,
        ChannelSetup RightMidbass,
        JunctionClass Junction,
        string? DefaultPointId,
        string? ConfigVersionId);

    private static bool TryResolve(
        EvaluateJunctionRequest request,
        WizardSessionSnapshot snapshot,
        ProjectSnapshot project,
        out Resolved resolved,
        out ProblemHttpResult? problem)
    {
        resolved = null!;
        problem = null;

        string? roundId = request.RoundId ?? project.Rounds.OrderBy(round => round.CreatedUtc).LastOrDefault()?.Id;
        if (string.IsNullOrWhiteSpace(roundId) || project.Round(roundId) is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem rodada", InvalidRequestCode,
                "O projeto ainda não tem nenhuma rodada de medição.");
            return false;
        }

        ChannelSetup? sub = Resolve(project, request.SubChannelId, ChannelRole.Subwoofer, ChannelSide.Mono);
        ChannelSetup? left = Resolve(project, request.LeftMidbassChannelId, ChannelRole.Midbass, ChannelSide.Left);
        ChannelSetup? right = Resolve(project, request.RightMidbassChannelId, ChannelRole.Midbass, ChannelSide.Right);
        if (sub is null || left is null || right is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Canais insuficientes", UnknownChannelCode,
                "O ajuste fino precisa do subwoofer e dos dois midbasses no projeto.");
            return false;
        }

        JunctionClass junction = JunctionClass.Bass;
        if (!string.IsNullOrWhiteSpace(request.JunctionClass) &&
            !TryJunctionClass(request.JunctionClass, out junction))
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Junção inválida", InvalidRequestCode,
                $"A junção '{request.JunctionClass}' não existe; use {string.Join(", ", JunctionClass.All.Select(c => c.Name))}.");
            return false;
        }

        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);
        string? pointId = request.PointId;
        if (pointId is null)
        {
            pointId = FirstCommonPoint(documents, roundId, sub.ChannelId, left.ChannelId) ??
                      FirstCommonPoint(documents, roundId, sub.ChannelId, right.ChannelId);
        }

        // The round's version is the one the CAPTURES were taken under; the version the tool EVALUATES is the project's
        // current one, exactly like the diagnosis reads it (Req. 22.8). Reading the round's raw v0 would predict a car
        // the user already changed, and would report a base version that is not the configuration under test.
        string? configVersionId = snapshot.CurrentConfigVersion?.Id ?? project.ConfigVersionOfRound(roundId)?.Id;

        resolved = new Resolved(
            roundId, sub, left, right, junction, pointId, configVersionId);
        return true;
    }

    /// <summary>The point the fine-tune routes read when the request names none: the first point both the sub and the
    /// midbass have a capture at, in the protocol's own order.</summary>
    public static string? DefaultPointId(
        IReadOnlyList<CaptureDocument> documents, string roundId, string subChannelId, string midbassChannelId) =>
        FirstCommonPoint(documents, roundId, subChannelId, midbassChannelId);

    private static bool TryJunctionClass(string text, out JunctionClass junction)
    {
        junction = JunctionClass.Bass;
        foreach (JunctionClass candidate in JunctionClass.All)
        {
            if (string.Equals(candidate.Name, text, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ClassName(candidate), text, StringComparison.OrdinalIgnoreCase))
            {
                junction = candidate;
                return true;
            }
        }

        return false;
    }

    private static string ClassName(JunctionClass junction) =>
        junction == JunctionClass.Bass ? "Bass"
        : junction == JunctionClass.MidbassMid ? "MidbassMid"
        : "MidTweeter";

    private static bool TryBuildRequest(
        PresetIntent intent,
        string? presetConfigVersionId,
        Resolved resolved,
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        DeviceProfile profile,
        out SubSolveRequest solveRequest,
        out ProblemHttpResult? problem)
    {
        solveRequest = null!;
        problem = null;

        if (intent == PresetIntent.ExistingPreset)
        {
            if (string.IsNullOrWhiteSpace(presetConfigVersionId) || project.ConfigVersion(presetConfigVersionId) is null)
            {
                problem = ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Versão do preset desconhecida", InvalidRequestCode,
                    string.IsNullOrWhiteSpace(presetConfigVersionId)
                        ? "Ao referenciar um acerto existente, informe a versão de configuração dele."
                        : $"O projeto não tem a versão de configuração '{presetConfigVersionId}'.");
                return false;
            }
        }

        var refusals = new List<WizardEndpoints.SideRefusal>();
        WizardEndpoints.BuiltSide left = WizardEndpoints.BuildSide(
            project, documents, resolved.RoundId, resolved.Sub, resolved.LeftMidbass, profile,
            resolved.Junction, refusals);
        WizardEndpoints.BuiltSide right = WizardEndpoints.BuildSide(
            project, documents, resolved.RoundId, resolved.Sub, resolved.RightMidbass, profile,
            resolved.Junction, refusals);

        if (left.Side.Points.Count == 0 || right.Side.Points.Count == 0)
        {
            string detail = refusals.Count > 0
                ? string.Join(" | ", refusals.Select(refusal =>
                    $"ponto '{refusal.PointId}': {refusal.Reason}"))
                : "Nenhum ponto do sub e do midbass pôde ser somado nesta rodada.";
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Junção indisponível", RefusedSumCode, detail);
            return false;
        }

        // The configuration the tool EVALUATES: the project's current version, not the round's raw v0. The plants below
        // come from the captures, which belong to the round; the filters, the delays and the delay budget belong to the
        // configuration under test.
        string? versionId = resolved.ConfigVersionId;
        ChannelConfig? subConfig = project.ChannelConfigFor(versionId, resolved.Sub.ChannelId);
        ChannelConfig? leftConfig = project.ChannelConfigFor(versionId, resolved.LeftMidbass.ChannelId);
        ChannelConfig? rightConfig = project.ChannelConfigFor(versionId, resolved.RightMidbass.ChannelId);

        // The chain the tool scores is the version's own: each side keeps the delay its channel already dials, and the
        // common shift is added ONCE on top of it. Zeroing the sides here scored a car whose left and right midbasses sat
        // at the same delay, so the initial position of a version with 2,00 ms on the left and 3,00 ms on the right read
        // 0,00/0,00 and every candidate was off by that much (Req. 14.6).
        double leftDelayMs = leftConfig?.DelayMs ?? 0.0;
        double rightDelayMs = rightConfig?.DelayMs ?? 0.0;

        solveRequest = new SubSolveRequest(
            Left: left.Side with
            {
                SideDelayMs = leftDelayMs,
                Filters = new MidbassFilters(leftConfig?.HighPass, leftConfig?.LowPass)
            },
            Right: right.Side with
            {
                SideDelayMs = rightDelayMs,
                Filters = new MidbassFilters(rightConfig?.HighPass, rightConfig?.LowPass)
            },
            Filters: new SubFilters(
                SubHighPass: subConfig?.HighPass,
                SubLowPass: subConfig?.LowPass,
                MidbassHighPass: leftConfig?.HighPass,
                MidbassLowPass: leftConfig?.LowPass,
                SubLevelHighDb: profile.Grid.Gain.MaxDb),
            Profile: profile,
            // The front block's budget is the largest delay a side already carries: the shift is added to it, so a position
            // that would take any side above the device's ceiling is refused by the engine's own check (Req. 14.1, 14.6).
            Front: new FrontBlock(LargestInternalDelayMs: Math.Max(leftDelayMs, rightDelayMs)),
            JunctionClass: resolved.Junction,
            TopN: 1);
        return true;
    }

    // The two ways' impulses at one point, decoded from the round's captures; null with the reason when a way is missing.
    // Each way carries the chain its capture was taken through, reduced to the stages the capture still has, so the
    // filtered IR can divide it out before applying the configuration's own chain (Req. 11.12, 22.5).
    /// <summary>
    /// The two channels a junction's alignment reads (T22.3): the class decides which roles the request's two ids name.
    /// The bass junction reads the subwoofer against a midbass; the midbass↔mid one a midbass against a midrange; the
    /// mid↔tweeter one a midrange against a tweeter. An id the caller gives is honoured only when its role matches, so a
    /// tweeter id can never be read as a subwoofer.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> or <paramref name="junction"/> is null.</exception>
    public static bool TryResolveWays(
        ProjectSnapshot project,
        string? lowerId,
        string? upperId,
        JunctionClass junction,
        out ChannelSetup lower,
        out ChannelSetup upper,
        out ProblemHttpResult? problem)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(junction);

        lower = null!;
        upper = null!;
        problem = null;

        (ChannelRole LowerRole, ChannelRole UpperRole) = RolesOf(junction);
        ChannelSetup? resolvedLower = Resolve(project, lowerId, LowerRole, ChannelSide.Mono) ??
                                      Resolve(project, lowerId, LowerRole, ChannelSide.Left);
        ChannelSetup? resolvedUpper = Resolve(project, upperId, UpperRole, ChannelSide.Left) ??
                                      Resolve(project, upperId, UpperRole, ChannelSide.Mono);
        if (resolvedLower is null || resolvedUpper is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Canais insuficientes", UnknownChannelCode,
                $"A junção {junction.Name} precisa de uma via inferior ({RoleName(LowerRole)}) e uma superior " +
                $"({RoleName(UpperRole)}) no projeto.");
            return false;
        }

        lower = resolvedLower;
        upper = resolvedUpper;
        return true;
    }

    /// <summary>The two roles a junction's ways play (T22.3).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="junction"/> is null.</exception>
    public static (ChannelRole Lower, ChannelRole Upper) RolesOf(JunctionClass junction)
    {
        ArgumentNullException.ThrowIfNull(junction);

        return junction.Name == JunctionClass.Bass.Name
            ? (ChannelRole.Subwoofer, ChannelRole.Midbass)
            : junction.Name == JunctionClass.MidbassMid.Name
                ? (ChannelRole.Midbass, ChannelRole.Midrange)
                : (ChannelRole.Midrange, ChannelRole.Tweeter);
    }

    private static string RoleName(ChannelRole role) => role switch
    {
        ChannelRole.Subwoofer => "subwoofer",
        ChannelRole.Midbass => "midbass",
        ChannelRole.Midrange => "midrange",
        ChannelRole.Tweeter => "tweeter",
        _ => role.ToString()
    };

    /// <summary>
    /// The two ways' impulses at one point, for ANY junction (T22.3): each way carries the chain its capture was taken
    /// through, so the filtered IR can divide it out before applying the configuration's own chain. False with the reason
    /// when a way is missing or the two cannot be compared.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static bool TryReadWayImpulses(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        ChannelSetup lowerWay,
        ChannelSetup upperWay,
        string pointId,
        DeviceProfile profile,
        out FineTuneImpulses? impulses,
        out string? problem)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(lowerWay);
        ArgumentNullException.ThrowIfNull(upperWay);
        ArgumentNullException.ThrowIfNull(profile);

        impulses = null;
        problem = null;

        CaptureDocument? lower = CaptureAt(documents, roundId, lowerWay.ChannelId, pointId);
        CaptureDocument? upper = CaptureAt(documents, roundId, upperWay.ChannelId, pointId);
        if (lower is null || upper is null)
        {
            problem = $"O ponto '{pointId}' precisa das capturas de '{lowerWay.ChannelId}' e '{upperWay.ChannelId}' " +
                      "nesta rodada.";
            return false;
        }

        try
        {
            double[] lowerSamples = Float32Base64.DecodeToDoubles(lower.ImpulseFloat32Base64);
            double[] upperSamples = Float32Base64.DecodeToDoubles(upper.ImpulseFloat32Base64);
            if (lowerSamples.Length == 0 || upperSamples.Length == 0 || lower.SampleRateHz != upper.SampleRateHz)
            {
                problem = "As capturas do ponto não têm impulsos comparáveis: taxas diferentes ou impulso vazio.";
                return false;
            }

            impulses = new FineTuneImpulses(
                new WayImpulse(
                    Array.AsReadOnly(lowerSamples), lower.SampleRateHz, lower.PeakIndex,
                    project.ResidualChainFor(roundId, lower.ChannelId, lower.Id, documents)),
                new WayImpulse(
                    Array.AsReadOnly(upperSamples), upper.SampleRateHz, upper.PeakIndex,
                    project.ResidualChainFor(roundId, upper.ChannelId, upper.Id, documents)));
            return true;
        }
        catch (FormatException)
        {
            problem = "O impulso de uma das capturas do ponto não pôde ser lido.";
            return false;
        }
    }

    private static FineTuneImpulses? TryReadImpulses(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        Resolved resolved,
        string pointId,
        out string? problem)
    {
        problem = null;
        CaptureDocument? sub = CaptureAt(documents, resolved.RoundId, resolved.Sub.ChannelId, pointId);
        CaptureDocument? left = CaptureAt(documents, resolved.RoundId, resolved.LeftMidbass.ChannelId, pointId);
        if (sub is null || left is null)
        {
            problem = $"O ponto '{pointId}' precisa das capturas do subwoofer ('{resolved.Sub.ChannelId}') e do " +
                      $"midbass ('{resolved.LeftMidbass.ChannelId}') nesta rodada.";
            return null;
        }

        try
        {
            double[] subSamples = Float32Base64.DecodeToDoubles(sub.ImpulseFloat32Base64);
            double[] leftSamples = Float32Base64.DecodeToDoubles(left.ImpulseFloat32Base64);
            if (subSamples.Length == 0 || leftSamples.Length == 0 || sub.SampleRateHz != left.SampleRateHz)
            {
                problem = "As capturas do ponto não têm impulsos comparáveis: taxas diferentes ou impulso vazio.";
                return null;
            }

            return new FineTuneImpulses(
                new WayImpulse(
                    Array.AsReadOnly(subSamples), sub.SampleRateHz, sub.PeakIndex,
                    project.ResidualChainFor(resolved.RoundId, sub.ChannelId, sub.Id, documents)),
                new WayImpulse(
                    Array.AsReadOnly(leftSamples), left.SampleRateHz, left.PeakIndex,
                    project.ResidualChainFor(resolved.RoundId, left.ChannelId, left.Id, documents)));
        }
        catch (FormatException)
        {
            problem = "O impulso de uma das capturas do ponto não pôde ser lido.";
            return null;
        }
    }

    private static CaptureDocument? CaptureAt(
        IReadOnlyList<CaptureDocument> documents, string roundId, string channelId, string pointId)
    {
        CaptureDocument? found = null;
        foreach (CaptureDocument capture in documents)
        {
            if (!string.Equals(capture.RoundId, roundId, StringComparison.Ordinal) ||
                !string.Equals(capture.ChannelId, channelId, StringComparison.Ordinal) ||
                capture.Kind != CaptureKind.Acoustic ||
                capture.Quality?.Overall == CheckStatus.Failed)
            {
                continue;
            }

            if (!WizardEndpoints.TryCanonicalPoint(capture.PointId, channelId, out string canonical) ||
                !string.Equals(canonical, pointId, StringComparison.Ordinal))
            {
                continue;
            }

            if (found is null || capture.CreatedUtc > found.CreatedUtc)
            {
                found = capture;
            }
        }

        return found;
    }

    private static string? FirstCommonPoint(
        IReadOnlyList<CaptureDocument> documents, string roundId, string subChannelId, string midbassChannelId)
    {
        foreach (CaptureDocument capture in documents)
        {
            if (!string.Equals(capture.RoundId, roundId, StringComparison.Ordinal) ||
                !string.Equals(capture.ChannelId, midbassChannelId, StringComparison.Ordinal) ||
                capture.Kind != CaptureKind.Acoustic ||
                capture.Quality?.Overall == CheckStatus.Failed ||
                !WizardEndpoints.TryCanonicalPoint(capture.PointId, midbassChannelId, out string point))
            {
                continue;
            }

            if (CaptureAt(documents, roundId, subChannelId, point) is not null)
            {
                return point;
            }
        }

        return null;
    }

    private static ChannelSetup? Resolve(
        ProjectSnapshot project, string? requestedId, ChannelRole role, ChannelSide side)
    {
        if (!string.IsNullOrWhiteSpace(requestedId))
        {
            return project.Car.Channels.FirstOrDefault(
                channel => string.Equals(channel.ChannelId, requestedId, StringComparison.Ordinal));
        }

        return project.Car.Channels.FirstOrDefault(channel => channel.Role == role && channel.Side == side)
               ?? (side == ChannelSide.Mono
                   ? project.Car.Channels.FirstOrDefault(channel => channel.Role == role)
                   : null);
    }

    private static double? Fn(double value) => double.IsFinite(value) ? value : null;
}