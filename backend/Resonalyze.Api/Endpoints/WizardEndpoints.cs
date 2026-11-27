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
    double? ResidualGroupDelayWorstMs,
    string? ResidualGroupDelayReason,
    IReadOnlyList<SideGroupDelayDto> ResidualGroupDelays,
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

/// <summary>One side's residual group delay as the API shows it (Req. 13.16).</summary>
public sealed record SideGroupDelayDto(string Side, double? MedianMs, double? DispersionMs, double? WorstMs, string? Reason);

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

        // The MANDATORY set, on BOTH channels: the protocol's required points for the subwoofer and for each midbass, not
        // only the points the sub happens to have. A round that lacks or refuses any of them is refused as a whole, with
        // the reason and the capture ids — even when another valid pair remains on each side, because the junction's
        // decisions read the whole set and a partial one would silently score a different car (Req. 11.2, 11.8, 13.15).
        string? incomplete = MandatoryPointsRefusal(leftBuilt, rightBuilt, left.ChannelId, right.ChannelId);
        if (incomplete is not null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Capturas insuficientes", InvalidRequestCode, incomplete);
        }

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

        // Each side's own midbass channel carries its own filters and its own delay: replicating the left midbass's chain
        // on the right one would predict a junction the car does not have (Req. 14.1, 14.6).
        string? versionId = project.ConfigVersionOfRound(roundId)?.Id;
        ChannelConfig? leftConfig = project.ChannelConfigFor(versionId, left.ChannelId);
        ChannelConfig? rightConfig = project.ChannelConfigFor(versionId, right.ChannelId);
        leftSide = leftSide with
        {
            SideDelayMs = leftConfig?.DelayMs ?? 0.0,
            Filters = new MidbassFilters(leftConfig?.HighPass, leftConfig?.LowPass)
        };
        rightSide = rightSide with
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

        ArrivalReading arrival = ReadSubArrival(documents, roundId, sub.ChannelId);
        string? subsonicWarning = SubsonicWarningOf(documents, roundId, sub.ChannelId);

        var solveRequest = new SubSolveRequest(
            Left: leftSide,
            Right: rightSide,
            Filters: filters,
            Profile: profile,
            Front: new FrontBlock(LargestInternalDelayMs(project, roundId, sub.ChannelId)),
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
                Fn(candidate.ResidualGroupDelayWorstMs),
                candidate.ResidualGroupDelayReason,
                Array.AsReadOnly(candidate.ResidualGroupDelays
                    .Select(reading => new SideGroupDelayDto(
                        reading.Side, Fn(reading.MedianMs), Fn(reading.DispersionMs), Fn(reading.WorstMs), reading.Reason))
                    .ToArray()),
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

    /// <summary>
    /// Why the round cannot be solved at all because the MANDATORY set of points is incomplete, in Portuguese; null when
    /// every mandatory point of the subwoofer and of both midbasses is present and admissible. A point that is missing,
    /// refused by a gate or measured with a capture that cannot be summed makes the whole round incomplete — the junction
    /// reads the worst point, and a partial set would score a car nobody measured (Req. 11.2, 11.8, 13.15).
    /// </summary>
    private static string? MandatoryPointsRefusal(BuiltSide left, BuiltSide right, string leftChannelId, string rightChannelId)
    {
        var problems = new List<string>();

        // The subwoofer requires at least three of its nine points (Req. 11.2): the points that made a valid pair on
        // either side are the ones the sub really delivered.
        var subPoints = new SortedSet<string>(StringComparer.Ordinal);
        foreach (JunctionPoint point in left.Side.Points)
        {
            subPoints.Add(point.PointId);
        }

        foreach (JunctionPoint point in right.Side.Points)
        {
            subPoints.Add(point.PointId);
        }

        if (subPoints.Count < CaptureProtocol.SubwooferMinimumPoints)
        {
            var refused = left.Refusals.Concat(right.Refusals)
                .Where(refusal => CaptureProtocol.SubwooferPoints.Contains(refusal.PointId, StringComparer.Ordinal))
                .Select(refusal => $"{DescribeRefusal(refusal)}")
                .ToArray();
            string detail = refused.Length > 0 ? " Recusas: " + string.Join(" | ", refused) : string.Empty;
            problems.Add(
                $"o subwoofer tem {subPoints.Count} ponto(s) utilizável(is) e o protocolo pede ao menos " +
                $"{CaptureProtocol.SubwooferMinimumPoints}.{detail}");
        }

        AppendMissingPoints(problems, left, leftChannelId, "o midbass esquerdo");
        AppendMissingPoints(problems, right, rightChannelId, "o midbass direito");

        return problems.Count == 0
            ? null
            : "A rodada está incompleta para a junção do sub: " + string.Join(" | ", problems);
    }

    // A midbass channel needs EVERY driver point of the protocol; a missing or refused one refuses the round, with the
    // reason and the capture ids of that point.
    private static void AppendMissingPoints(
        List<string> problems, BuiltSide built, string channelId, string description)
    {
        var presented = new HashSet<string>(StringComparer.Ordinal);
        foreach (JunctionPoint point in built.Side.Points)
        {
            presented.Add(point.PointId);
        }

        foreach (string required in CaptureProtocol.DriverPoints)
        {
            if (presented.Contains(required))
            {
                continue;
            }

            SideRefusal? refusal = built.Refusals.FirstOrDefault(
                candidate => string.Equals(candidate.PointId, required, StringComparison.Ordinal));
            problems.Add(refusal is null
                ? $"{description} ('{channelId}') não tem captura no ponto obrigatório '{required}'."
                : $"{description} ('{channelId}') no ponto obrigatório '{required}': {DescribeRefusal(refusal)}");
        }
    }

    private static string DescribeRefusal(SideRefusal refusal) =>
        $"ponto '{refusal.PointId}' ({string.Join(", ", refusal.CaptureIds)}): {refusal.Reason}";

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

            if (!TryCanonicalPoint(capture.PointId, channelId, out string pointId))
            {
                refusals.Add(new SideRefusal(
                    capture.PointId, new[] { capture.Id },
                    $"'{capture.PointId}' não é um ponto físico do protocolo do canal '{channelId}' (p1–p9 ou pa1–pa3, " +
                    "com o prefixo do próprio canal quando houver)."));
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
    /// The canonical physical point of a capture's point id (Req. 3.3, 13.15): the whole id when it already is a protocol
    /// point, otherwise a channel-prefixed id whose SUFFIX is a protocol point AND whose prefix names the channel the
    /// capture really belongs to. A bare suffix match is not enough: "outro-p5", "x-p5" or a point of another channel
    /// would otherwise collapse onto p5 and two different physical places would share one. Anything else is not canonical.
    /// </summary>
    /// <param name="pointId">The capture's point id.</param>
    /// <param name="canonical">The canonical point, when the id names one.</param>
    /// <exception cref="ArgumentException">The point id is null or empty.</exception>
    public static bool TryCanonicalPoint(string? pointId, out string canonical) =>
        TryCanonicalPoint(pointId, channelId: null, out canonical);

    /// <summary>
    /// The canonical physical point of <paramref name="pointId"/> for a capture of <paramref name="channelId"/>: the whole
    /// id when it is a protocol point, otherwise its suffix when that suffix is a protocol point AND the prefix before the
    /// last dash names this same channel. A suffix that follows a prefix of another channel is refused, so a point is only
    /// canonical when the identity of the place is proven by both parts of the id (Req. 3.3, 13.15).
    /// </summary>
    /// <param name="pointId">The capture's point id.</param>
    /// <param name="channelId">The channel the capture belongs to; null reads a suffix without proving the prefix.</param>
    /// <param name="canonical">The canonical point, when the id names one.</param>
    public static bool TryCanonicalPoint(string? pointId, string? channelId, out string canonical)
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
        if (dash < 0 || dash + 1 >= pointId.Length)
        {
            return false;
        }

        string suffix = pointId[(dash + 1)..];
        if (!IsProtocolPoint(suffix))
        {
            return false;
        }

        // The prefix must name THIS channel: "mb-l-p5" is canonical only for the channel whose id is "mb-l". Without that
        // proof any id ending in "-p5" would collapse onto p5 and two physical points would share one.
        if (string.IsNullOrWhiteSpace(channelId))
        {
            canonical = suffix;
            return true;
        }

        string prefix = pointId[..dash];
        if (!string.Equals(prefix, channelId, StringComparison.Ordinal))
        {
            return false;
        }

        canonical = suffix;
        return true;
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

    /// <summary>
    /// The plant of <paramref name="capture"/> on the junction's decision grid: its impulse read with the residual chain
    /// divided out bin by bin BEFORE the 1/6-octave average, with the same verified rotation law the synthesis will apply
    /// (Req. 11.6, 11.12). Null with the reason, in Portuguese, when the chain makes the prediction indeterminate.
    /// </summary>
    public static PointSpectrum? PlantOf(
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
            // profile's verified law and its verified Bessel corner scale — the SAME law object the synthesis multiplies
            // the plant by, passed explicitly. A divisor realized with a different law than the simulator's would model a
            // device nobody dialled, because a rotation's realized filter depends on the law's order, Q and reference
            // (Req. 11.6, 11.12, 12.7).
            double[] grid = JunctionReader.GridOf(junction);
            IPhaseRotationLaw law = ChainSimulator.LawFor(profile);
            double besselScale = ChainSimulator.BesselCornerScaleOf(profile);
            Complex[] divisor = residual.IsTransparent
                ? []
                : Resonalyze.Tuning.Quality.ChainDeembedder.ChainResponse(
                    grid, residual, profile.Grid.ProcessorSampleRateHz, besselScale, law);

            return JunctionReader.ReadDivided(complex, capture.SampleRateHz, junction, divisor);
        }
        catch (FormatException)
        {
            reason = $"A captura '{capture.Id}' não pôde ser lida.";
            return null;
        }
    }

    // The largest delay already dialled on the FRONT block: every channel that is not the subwoofer, not only the two
    // midbasses. The candidate's common shift is added on top of the front's own delays, so the ceiling the sweep must
    // respect belongs to the front as a whole — omitting the midrange's or the tweeter's delay would let the solver
    // propose a front shift that pushes one of those channels past the device's delay ceiling (Req. 14.1, 14.6).
    private static double LargestInternalDelayMs(ProjectSnapshot project, string roundId, string subwooferChannelId)
    {
        double largest = 0.0;
        string? versionId = project.ConfigVersionOfRound(roundId)?.Id;
        foreach (ChannelSetup channel in project.Car.Channels)
        {
            if (string.Equals(channel.ChannelId, subwooferChannelId, StringComparison.Ordinal) ||
                channel.Role == ChannelRole.Subwoofer)
            {
                continue;
            }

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
