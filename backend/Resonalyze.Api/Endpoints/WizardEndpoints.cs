using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using System.Linq;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Resonalyze.Api.Endpoints;

/// <summary>One Salto_de_Ciclo label as the API shows it (Req. 14.5).</summary>
public sealed record CycleSkipDto(bool IsCycleSkip, int Cycles, bool SubLate, string Message);

/// <summary>One junction candidate as the API shows it (Req. 14.11).</summary>
/// <param name="RequiresConfirmation">A Salto_de_Ciclo label, or an infeasible delay, needs the user's confirmation before
/// the candidate is applied (Req. 14.5, 21.3).</param>
public sealed record SubCandidateDto(
    int FrontShiftTicks,
    double FrontShiftMs,
    double FrontShiftCm,
    bool SubInvert,
    double SubLevelDb,
    double SubGainDb,
    double FrontGainDb,
    double MarginOct,
    double WorstWidthOct,
    double MedianWidthOct,
    double WorstLossDb,
    double MedianLossDb,
    double MedianDipDb,
    bool MeetsDipLimit,
    bool RequiresConfirmation,
    double? RobustNullDb,
    double? CrossingHz,
    double? ResidualGroupDelayMs,
    double? ResidualGroupDelayDispersionMs,
    string? ResidualGroupDelayReason,
    double? PowerSumDb,
    LeakDto? Leak,
    IReadOnlyList<CycleSkipDto> CycleSkips,
    double? TapeSigmas,
    double? TapeDeltaCm,
    double? RotationDegrees,
    double RotationCostMs,
    AllPassDto? AllPass,
    double AllPassCostMs,
    List<double?[]> PredictedSum);

/// <summary>The subwoofer's leak into the midbass's band as the API shows it (Req. 15).</summary>
public sealed record LeakDto(
    double? PointDb,
    double? WorstBandDb,
    double? AnchorHz,
    bool Leaks,
    string? Reason);

/// <summary>An all-pass the candidate dials as the API shows it (Req. 14.10).</summary>
public sealed record AllPassDto(int Order, double FrequencyHz, double Q);

/// <summary>The subwoofer junction's solution as the API shows it (Req. 14.11).</summary>
public sealed record SubCandidatesDto(
    IReadOnlyList<SubCandidateDto> Top,
    IReadOnlyList<string> Warnings,
    ArrivalReadingDto SubArrival,
    string Log);

/// <summary>The subwoofer's arrival triangulation as the API shows it (Req. 14.4).</summary>
public sealed record ArrivalReadingDto(
    string Verdict,
    double? PeakMs,
    double? Edge20Ms,
    double? Edge30Ms,
    double? EnvelopeMs,
    double? SpreadMs,
    string? Reason);

/// <summary>Request body for <c>POST /api/wizard/sub-candidates</c>.</summary>
/// <param name="RoundId">The round whose captures the junction is read from; the current one when null.</param>
/// <param name="SubChannelId">The subwoofer's channel; the project's only subwoofer when null.</param>
/// <param name="LeftMidbassChannelId">The left midbass; the project's own when null.</param>
/// <param name="RightMidbassChannelId">The right midbass; the project's own when null.</param>
/// <param name="TapeDistanceCm">The tape distance between the sub and the front, in cm; null when the user gave none.</param>
/// <param name="TapeSigmaMs">The tape prior's standard deviation, in ms; 1.0 when null.</param>
/// <param name="TopN">How many distinct candidates to deliver; 3 when null.</param>
public sealed record SubCandidatesRequest(
    string? RoundId = null,
    string? SubChannelId = null,
    string? LeftMidbassChannelId = null,
    string? RightMidbassChannelId = null,
    double? TapeDistanceCm = null,
    double? TapeSigmaMs = null,
    int? TopN = null);

/// <summary>
/// <c>POST /api/wizard/sub-candidates</c>: builds the sub↔midbass junction's plants from the session's captures and solves
/// it through <see cref="SubIntegrationSolver"/> (Req. 14.1–14.11). The handler is static so tests call it without a
/// server.
/// </summary>
public static class WizardEndpoints
{
    /// <summary>Problem code of a request the project cannot serve.</summary>
    public const string InvalidRequestCode = "INVALID_REQUEST";

    /// <summary>Problem code of a missing channel or round.</summary>
    public const string UnknownChannelCode = "UNKNOWN_CHANNEL";

    /// <summary>Problem code of a sum that the summability rule refuses.</summary>
    public const string RefusedSumCode = "REFUSED_SUM";

    /// <summary>Response JSON options matching the other endpoint modules.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    public static IEndpointRouteBuilder MapWizardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/wizard/sub-candidates", SubCandidates);
        return endpoints;
    }

    /// <summary>Solves the sub↔midbass junction for the open project.</summary>
    public static Results<JsonHttpResult<SubCandidatesDto>, ProblemHttpResult> SubCandidates(
        SubCandidatesRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new SubCandidatesRequest();

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);

        string? roundId = request.RoundId ?? project.Rounds.OrderBy(round => round.CreatedUtc).LastOrDefault()?.Id;
        if (string.IsNullOrWhiteSpace(roundId))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem rodada", InvalidRequestCode,
                "O projeto ainda não tem nenhuma rodada de medição.");
        }

        ChannelSetup? sub = ResolveChannel(project, request.SubChannelId, ChannelRole.Subwoofer, ChannelSide.Mono);
        if (sub is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem subwoofer", UnknownChannelCode,
                "O projeto não tem um canal de subwoofer.");
        }

        ChannelSetup? left = ResolveChannel(project, request.LeftMidbassChannelId, ChannelRole.Midbass, ChannelSide.Left);
        ChannelSetup? right = ResolveChannel(project, request.RightMidbassChannelId, ChannelRole.Midbass, ChannelSide.Right);
        if (left is null || right is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem midbass", UnknownChannelCode,
                "O projeto não tem os dois canais de midbass, esquerdo e direito.");
        }

        // The plants come from the round's captures, with each channel's declared chain divided out. Two ways may only be
        // summed when the summability rule allows it (Req. 10.10), which the same round and version guarantee here.
        DeviceProfile profile = snapshot.Profile;
        ChannelConfig? subConfig = project.ChannelConfigFor(project.ConfigVersionOfRound(roundId)?.Id, sub.ChannelId);
        if (subConfig?.HighPass is null)
        {
            // No declared high-pass on the sub: the forgotten-subsonic detector must have warned before this point
            // (Req. 11.7, 11.10); the solver reports it, it does not block.
        }

        // The full capture documents, not the protocol's slim view: the plants need the impulses.
        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);

        BuiltSide leftBuilt = BuildSide(project, documents, roundId, sub, left, profile);
        BuiltSide rightBuilt = BuildSide(project, documents, roundId, sub, right, profile);
        JunctionSide leftSide = leftBuilt.Side;
        JunctionSide rightSide = rightBuilt.Side;
        if (leftSide.Points.Count == 0 || rightSide.Points.Count == 0)
        {
            // Every refusal carries its reason and the captures involved, so the user can fix the measurement rather than
            // guess why the junction would not build (Req. 13.15).
            var refused = leftBuilt.Refusals.Concat(rightBuilt.Refusals)
                .Select(refusal =>
                    $"ponto '{refusal.PointId}' ({string.Join(", ", refusal.CaptureIds)}): {refusal.Reason}")
                .ToArray();
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Capturas insuficientes", InvalidRequestCode,
                refused.Length == 0
                    ? "Faltam capturas aprovadas do sub e do midbass nesta rodada para montar a junção."
                    : "Não foi possível montar a junção. " + string.Join(" | ", refused));
        }

        var filters = new SubFilters(
            SubHighPass: subConfig?.HighPass,
            SubLowPass: subConfig?.LowPass,
            MidbassHighPass: project.ChannelConfigFor(project.ConfigVersionOfRound(roundId)?.Id, left.ChannelId)?.HighPass,
            MidbassLowPass: project.ChannelConfigFor(project.ConfigVersionOfRound(roundId)?.Id, left.ChannelId)?.LowPass,
            SubLevelHighDb: profile.Grid.Gain.MaxDb);

        ArrivalReading arrival = ReadSubArrival(documents, roundId, sub.ChannelId);
        string? subsonicWarning = SubsonicWarningOf(documents, roundId, sub.ChannelId);

        var solveRequest = new SubSolveRequest(
            Left: leftSide,
            Right: rightSide,
            Filters: filters,
            Profile: profile,
            Front: new FrontBlock(LargestInternalDelayMs(project, roundId, left, right)),
            JunctionClass: JunctionClass.Bass,
            Tape: request.TapeDistanceCm is { } distance
                ? new TapePrior(distance, request.TapeSigmaMs is { } sigma && sigma > 0 ? sigma : JunctionConstants.TapeSigmaMs)
                : null,
            TopN: request.TopN is { } top && top > 0 ? top : 3,
            SubArrival: arrival,
            SubsonicWarning: subsonicWarning);

        SubSolveResult result = SubIntegrationSolver.Solve(solveRequest);

        var candidates = new List<SubCandidateDto>(result.Top.Count);
        foreach (SubCandidate candidate in result.Top)
        {
            candidates.Add(new SubCandidateDto(
                candidate.FrontShiftTicks,
                candidate.FrontShiftMs,
                candidate.FrontShiftCm,
                candidate.SubInvert,
                candidate.SubLevelDb,
                candidate.SubGainDb,
                candidate.FrontGainDb,
                candidate.MarginOct,
                candidate.WorstWidthOct,
                candidate.MedianWidthOct,
                candidate.WorstLossDb,
                candidate.MedianLossDb,
                candidate.MedianDipDb,
                candidate.MeetsDipLimit,
                candidate.RequiresConfirmation,
                Fn(candidate.RobustNullDb),
                Fn(candidate.CrossingHz),
                Fn(candidate.ResidualGroupDelayMs),
                Fn(candidate.ResidualGroupDelayDispersionMs),
                candidate.ResidualGroupDelayReason,
                Fn(candidate.PowerSumDb),
                candidate.Leak is { } leak
                    ? new LeakDto(
                        Fn(leak.PointDb), Fn(leak.WorstBandDb), Fn(leak.AnchorHz), leak.Leaks, leak.Reason)
                    : null,
                Array.AsReadOnly(candidate.CycleSkips
                    .Select(skip => new CycleSkipDto(skip.IsCycleSkip, skip.Cycles, skip.SubLate, skip.Message))
                    .ToArray()),
                Fn(candidate.TapeSigmas),
                Fn(candidate.TapeDeltaCm),
                candidate.RotationDegrees,
                candidate.RotationCostMs,
                candidate.AllPass is { } allPass
                    ? new AllPassDto(allPass.Order, allPass.FrequencyHz, allPass.Q)
                    : null,
                candidate.AllPassCostMs,
                CurveValue.ToPairs(candidate.PredictedSumDb)));
        }

        return TypedResults.Json(
            new SubCandidatesDto(
                Array.AsReadOnly(candidates.ToArray()),
                result.Warnings,
                ToArrivalDto(result.SubArrival),
                result.Log),
            JsonOptions,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary>One side of the junction, with why the pairs that could not enter it were refused (Req. 13.15).</summary>
    /// <param name="Side">The points that passed every gate.</param>
    /// <param name="Refusals">One entry per pair that was refused, with the reason in Portuguese and the capture ids.</param>
    public sealed record BuiltSide(JunctionSide Side, IReadOnlyList<SideRefusal> Refusals);

    /// <summary>A pair of captures the junction could not use, and why (Req. 13.15).</summary>
    /// <param name="PointId">The canonical physical point.</param>
    /// <param name="CaptureIds">The captures involved.</param>
    /// <param name="Reason">The reason in Portuguese.</param>
    public sealed record SideRefusal(string PointId, IReadOnlyList<string> CaptureIds, string Reason);

    /// <summary>
    /// One side of the junction, built from the captures of the round after every admissibility gate: canonical physical
    /// point, measured phase, loopback, quantity, version, rate, the summability rule and a declared PEQ bank. A pair that
    /// fails any of them is not silently dropped — it is reported with its reason and the ids of the captures involved
    /// (Req. 13.15, 11.11).
    /// </summary>
    public static BuiltSide BuildSide(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        ChannelSetup sub,
        ChannelSetup midbass,
        DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(sub);
        ArgumentNullException.ThrowIfNull(midbass);

        JunctionClass junction = JunctionClass.Bass;
        var refusals = new List<SideRefusal>();
        var subByPoint = CapturesByPoint(documents, roundId, sub.ChannelId, refusals);
        var midByPoint = CapturesByPoint(documents, roundId, midbass.ChannelId, refusals);

        var points = new List<JunctionPoint>(subByPoint.Count);
        foreach ((string pointId, CaptureDocument subCapture) in subByPoint)
        {
            if (!midByPoint.TryGetValue(pointId, out CaptureDocument? midCapture))
            {
                refusals.Add(new SideRefusal(
                    pointId,
                    new[] { subCapture.Id },
                    $"O midbass '{midbass.ChannelId}' não tem captura no ponto '{pointId}' desta rodada."));
                continue;
            }

            string? pairProblem = PairProblem(project, roundId, subCapture, midCapture, profile);
            if (pairProblem is not null)
            {
                refusals.Add(new SideRefusal(pointId, new[] { subCapture.Id, midCapture.Id }, pairProblem));
                continue;
            }

            PointSpectrum? subPlant = PlantOf(
                project, documents, roundId, subCapture, profile, junction, out string? subReason);
            PointSpectrum? midPlant = PlantOf(
                project, documents, roundId, midCapture, profile, junction, out string? midReason);
            if (subPlant is null || midPlant is null)
            {
                refusals.Add(new SideRefusal(
                    pointId,
                    new[] { subCapture.Id, midCapture.Id },
                    string.Join(" ", new[] { subReason, midReason }.Where(reason => reason is not null))));
                continue;
            }

            points.Add(new JunctionPoint(
                pointId,
                new WayPlant(pointId, subCapture.PeakIndex * 1000.0 / subCapture.SampleRateHz, subPlant),
                new WayPlant(pointId, midCapture.PeakIndex * 1000.0 / midCapture.SampleRateHz, midPlant)));
        }

        return new BuiltSide(
            new JunctionSide(Array.AsReadOnly(points.ToArray())),
            Array.AsReadOnly(refusals.ToArray()));
    }

    /// <summary>Why two captures cannot form a junction, or null when they can (Req. 10.10, 13.15).</summary>
    private static string? PairProblem(
        ProjectSnapshot project,
        string roundId,
        CaptureDocument subCapture,
        CaptureDocument midCapture,
        DeviceProfile profile)
    {
        if (!string.Equals(subCapture.RoundId, roundId, StringComparison.Ordinal) ||
            !string.Equals(midCapture.RoundId, roundId, StringComparison.Ordinal))
        {
            return "As capturas não são da mesma rodada.";
        }

        if (subCapture.SampleRateHz != midCapture.SampleRateHz)
        {
            return $"As capturas foram feitas em taxas diferentes ({subCapture.SampleRateHz} Hz e " +
                   $"{midCapture.SampleRateHz} Hz).";
        }

        SummabilityResult allowed = SummabilityRule.Check(
            new CaptureMeta(roundId, project.ConfigVersionOfRound(roundId)?.Id, subCapture.SampleRateHz,
                subCapture.HasLoopbackReference, subCapture.IsMinimumPhase),
            new CaptureMeta(roundId, project.ConfigVersionOfRound(roundId)?.Id, midCapture.SampleRateHz,
                midCapture.HasLoopbackReference, midCapture.IsMinimumPhase));
        if (!allowed.Allowed)
        {
            return allowed.Message;
        }

        if (!IsComplexQuantity(subCapture) || !IsComplexQuantity(midCapture))
        {
            return "Uma das capturas é de magnitude estatística (MMM), que não serve para somar vias nem decidir fase.";
        }

        return null;
    }

    /// <summary>True when the capture carries a complex, phase-bearing response: not a statistical magnitude and not a
    /// minimum-phase IR (Req. 13.15).</summary>
    private static bool IsComplexQuantity(CaptureDocument capture)
    {
        if (capture.IsMinimumPhase)
        {
            return false;
        }

        // A statistical magnitude (MMM) is stored with a quantity that names it; a complex measurement carries none.
        return string.IsNullOrWhiteSpace(capture.Quantity) ||
               !capture.Quantity.Contains("MMM", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The arrival triangulation of the subwoofer's own capture (Req. 14.4), information only. It uses the SAME gate as the
    /// junction: the same canonical point, the same rejection of a minimum-phase or statistical capture, and the same
    /// preference for an accepted point — so the arrival never describes a capture the junction refused.
    /// </summary>
    public static ArrivalReading ReadSubArrival(
        IReadOnlyList<CaptureDocument> documents, string roundId, string subChannelId)
    {
        ArgumentNullException.ThrowIfNull(documents);

        CaptureDocument? capture = null;
        var refusals = new List<SideRefusal>();
        foreach ((_, CaptureDocument candidate) in CapturesByPoint(documents, roundId, subChannelId, refusals))
        {
            if (capture is null || candidate.CreatedUtc > capture.CreatedUtc)
            {
                capture = candidate;
            }
        }

        if (capture is null)
        {
            string reason = refusals.Count > 0
                ? "Nenhuma captura do sub pôde ser usada para a chegada: " +
                  string.Join(" | ", refusals.Select(refusal => refusal.Reason).Distinct(StringComparer.Ordinal))
                : "O sub não tem captura nesta rodada.";
            return ArrivalReading.Unavailable(reason);
        }

        try
        {
            double[] impulse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
            return ArrivalTriangulation.Read(impulse, capture.SampleRateHz);
        }
        catch (FormatException)
        {
            return ArrivalReading.Unavailable("A captura do sub não pôde ser lida para a leitura de chegada.");
        }
    }

    /// <summary>
    /// The forgotten-subsonic finding for the subwoofer's captures of the round, in Portuguese; null when the detector did
    /// not fire. It travels with the junction's solution so the user sees it where the candidate is applied (Req. 14.12).
    /// </summary>
    public static string? SubsonicWarningOf(
        IReadOnlyList<CaptureDocument> documents, string roundId, string subChannelId)
    {
        ArgumentNullException.ThrowIfNull(documents);
        foreach (CaptureDocument capture in documents)
        {
            if (!string.Equals(capture.RoundId, roundId, StringComparison.Ordinal) ||
                !string.Equals(capture.ChannelId, subChannelId, StringComparison.Ordinal))
            {
                continue;
            }

            if (capture.Quality is not { } quality)
            {
                continue;
            }

            foreach (QualityCheck check in quality.Checks)
            {
                if (check.Status == CheckStatus.Warning &&
                    string.Equals(check.Code, ForgottenSubsonicDetector.Code, StringComparison.Ordinal))
                {
                    return check.Message;
                }
            }
        }

        return null;
    }

    private static Dictionary<string, CaptureDocument> CapturesByPoint(
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        string channelId,
        List<SideRefusal> refusals)
    {
        var byPoint = new Dictionary<string, CaptureDocument>(StringComparer.Ordinal);
        foreach (CaptureDocument capture in documents)
        {
            if (!string.Equals(capture.RoundId, roundId, StringComparison.Ordinal) ||
                !string.Equals(capture.ChannelId, channelId, StringComparison.Ordinal) ||
                capture.Kind != CaptureKind.Acoustic)
            {
                continue;
            }

            // A rejected capture carries no decision (Req. 10.1); a warning one does.
            if (capture.Quality?.Overall == CheckStatus.Failed)
            {
                refusals.Add(new SideRefusal(
                    capture.PointId, new[] { capture.Id }, "a captura foi reprovada pelos portões de qualidade."));
                continue;
            }

            if (capture.IsMinimumPhase)
            {
                refusals.Add(new SideRefusal(
                    capture.PointId, new[] { capture.Id },
                    "a captura é de fase mínima e não tem fase medida para somar (Req. 13.15)."));
                continue;
            }

            if (!IsComplexQuantity(capture))
            {
                refusals.Add(new SideRefusal(
                    capture.PointId, new[] { capture.Id },
                    "a captura é de magnitude estatística (MMM), que não serve para somar vias (Req. 13.15)."));
                continue;
            }

            if (!TryCanonicalPoint(capture.PointId, out string pointId))
            {
                refusals.Add(new SideRefusal(
                    capture.PointId, new[] { capture.Id },
                    $"'{capture.PointId}' não é um ponto físico do protocolo (p1–p9 ou pa1–pa3)."));
                continue;
            }

            if (byPoint.TryGetValue(pointId, out CaptureDocument? existing) &&
                !string.Equals(existing.Id, capture.Id, StringComparison.Ordinal))
            {
                refusals.Add(new SideRefusal(
                    pointId, new[] { existing.Id, capture.Id },
                    $"duas capturas caem no mesmo ponto físico '{pointId}': o ponto não é ambíguo."));
                continue;
            }

            byPoint[pointId] = capture;
        }

        return byPoint;
    }

    /// <summary>
    /// The canonical physical point of a capture's point id: the whole id when it is already a protocol point, otherwise its
    /// last dash-separated segment when that segment is one. A suffixed id that is not a protocol point is not canonical.
    /// </summary>
    /// <exception cref="ArgumentException">The point id is null or empty.</exception>
    public static bool TryCanonicalPoint(string? pointId, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(pointId))
        {
            return false;
        }

        if (IsProtocolPoint(pointId))
        {
            canonical = pointId;
            return true;
        }

        int dash = pointId.LastIndexOf('-');
        if (dash >= 0 && dash + 1 < pointId.Length)
        {
            string suffix = pointId[(dash + 1)..];
            if (IsProtocolPoint(suffix))
            {
                canonical = suffix;
                return true;
            }
        }

        return false;
    }

    private static bool IsProtocolPoint(string value)
    {
        // p1…p9, or pa1…pa3: the protocol's own points, and nothing else.
        if (value.Length == 2 && value[0] == 'p' && value[1] is >= '1' and <= '9')
        {
            return true;
        }

        return value.Length == 3 && value[0] == 'p' && value[1] == 'a' && value[2] is >= '1' and <= '3';
    }

    /// <summary>
    /// Why the residual chain of <paramref name="capture"/> cannot be divided out, or null when it can: a bank whose state
    /// is unknown is not a declared bank, and an active rotation needs a verified law; either makes the prediction
    /// indeterminate (Req. 11.11, 12.7). The reason is in Portuguese.
    /// </summary>
    private static string? UnavailableReason(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        CaptureDocument capture,
        DeviceProfile profile)
    {
        DeclaredChain residual = project.ResidualChainFor(roundId, capture.ChannelId, capture.Id, documents);

        if (residual.ResolvedPeqBank.State == PeqDeclarationState.Unknown)
        {
            return $"O banco PEQ do canal '{capture.ChannelId}' não foi declarado: declare vazio ou os slots ativos " +
                   "antes de prever a junção.";
        }

        if (residual.RotationDegrees is { } degrees && degrees > 0.0 && !profile.CanProposeRotation)
        {
            return $"O canal '{capture.ChannelId}' toca uma rotação de fase sem lei verificada: meça a impressão " +
                   "elétrica antes de prever a junção.";
        }

        return null;
    }

    private static PointSpectrum? PlantOf(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        CaptureDocument capture,
        DeviceProfile profile,
        JunctionClass junction,
        out string? reason)
    {
        reason = null;
        try
        {
            double[] impulse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
            var complex = new Complex[impulse.Length];
            for (int i = 0; i < impulse.Length; i++)
            {
                complex[i] = new Complex(impulse[i], 0.0);
            }

            if (UnavailableReason(project, documents, roundId, capture, profile) is { } unavailable)
            {
                reason = unavailable;
                return null;
            }

            DeclaredChain residual = project.ResidualChainFor(roundId, capture.ChannelId, capture.Id, documents);

            // The divisor is the residual chain's own response on the SAME grid the reader uses, realized with the
            // profile's verified law and its verified Bessel corner scale, so a stage is neither kept nor removed twice.
            double[] grid = JunctionReader.GridOf(junction);
            IPhaseRotationLaw law = ChainSimulator.LawFor(profile);
            double besselScale = ChainSimulator.BesselCornerScaleOf(profile);
            Complex[] divisor = residual.IsTransparent
                ? []
                : Resonalyze.Tuning.Quality.ChainDeembedder.ChainResponse(
                    grid, residual, profile.Grid.ProcessorSampleRateHz, besselScale);

            return JunctionReader.ReadDivided(complex, capture.SampleRateHz, junction, divisor);
        }
        catch (FormatException)
        {
            reason = $"A captura '{capture.Id}' não pôde ser lida.";
            return null;
        }
    }

    private static double LargestInternalDelayMs(
        ProjectSnapshot project, string roundId, params ChannelSetup[] others)
    {
        double largest = 0.0;
        string? versionId = project.ConfigVersionOfRound(roundId)?.Id;
        foreach (ChannelSetup channel in others)
        {
            ChannelConfig? config = project.ChannelConfigFor(versionId, channel.ChannelId);
            if (config is not null && config.DelayMs > largest)
            {
                largest = config.DelayMs;
            }
        }

        return largest;
    }

    private static ChannelSetup? ResolveChannel(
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

    private static ArrivalReadingDto ToArrivalDto(ArrivalReading arrival) => new(
        arrival.Verdict.ToString(),
        Fn(arrival.PeakMs),
        Fn(arrival.Edge20Ms),
        Fn(arrival.Edge30Ms),
        Fn(arrival.EnvelopeMs),
        Fn(arrival.SpreadMs),
        arrival.Reason);

    private static double? Fn(double value) => double.IsFinite(value) ? value : null;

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
