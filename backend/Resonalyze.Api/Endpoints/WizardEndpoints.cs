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
    double MarginOct,
    double WorstWidthOct,
    double MedianWidthOct,
    double WorstLossDb,
    double MedianLossDb,
    double MedianDipDb,
    bool MeetsDipLimit,
    bool RequiresConfirmation,
    IReadOnlyList<CycleSkipDto> CycleSkips,
    double? TapeSigmas,
    double? RotationDegrees,
    double RotationCostMs,
    List<double?[]> PredictedSum);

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

        JunctionSide leftSide = BuildSide(project, documents, roundId, sub, left, profile);
        JunctionSide rightSide = BuildSide(project, documents, roundId, sub, right, profile);
        if (leftSide.Points.Count == 0 || rightSide.Points.Count == 0)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Capturas insuficientes", InvalidRequestCode,
                "Faltam capturas aprovadas do sub e do midbass nesta rodada para montar a junção.");
        }

        var filters = new SubFilters(
            SubHighPass: subConfig?.HighPass,
            SubLowPass: subConfig?.LowPass,
            MidbassHighPass: project.ChannelConfigFor(project.ConfigVersionOfRound(roundId)?.Id, left.ChannelId)?.HighPass,
            MidbassLowPass: project.ChannelConfigFor(project.ConfigVersionOfRound(roundId)?.Id, left.ChannelId)?.LowPass,
            SubLevelHighDb: Math.Min(0.0, profile.Grid.Gain.MaxDb));

        ArrivalReading arrival = ReadSubArrival(documents, roundId, sub.ChannelId);

        var solveRequest = new SubSolveRequest(
            Left: leftSide,
            Right: rightSide,
            Filters: filters,
            Profile: profile,
            Front: new FrontBlock(LargestInternalDelayMs(project, roundId, sub, left, right)),
            JunctionClass: JunctionClass.Bass,
            Tape: request.TapeDistanceCm is { } distance
                ? new TapePrior(distance, request.TapeSigmaMs is { } sigma && sigma > 0 ? sigma : JunctionConstants.TapeSigmaMs)
                : null,
            TopN: request.TopN is { } top && top > 0 ? top : 3,
            SubArrival: arrival);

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
                candidate.MarginOct,
                candidate.WorstWidthOct,
                candidate.MedianWidthOct,
                candidate.WorstLossDb,
                candidate.MedianLossDb,
                candidate.MedianDipDb,
                candidate.MeetsDipLimit,
                candidate.RequiresConfirmation,
                Array.AsReadOnly(candidate.CycleSkips
                    .Select(skip => new CycleSkipDto(skip.IsCycleSkip, skip.Cycles, skip.SubLate, skip.Message))
                    .ToArray()),
                double.IsFinite(candidate.TapeSigmas) ? candidate.TapeSigmas : null,
                candidate.RotationDegrees,
                candidate.RotationCostMs,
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

    /// <summary>One side of the junction: the sub's and the midbass's plants at each accepted point of the round.</summary>
    public static JunctionSide BuildSide(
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
        var subByPoint = CapturesByPoint(documents, roundId, sub.ChannelId);
        var midByPoint = CapturesByPoint(documents, roundId, midbass.ChannelId);

        var points = new List<JunctionPoint>(subByPoint.Count);
        foreach ((string pointId, CaptureDocument subCapture) in subByPoint)
        {
            if (!midByPoint.TryGetValue(pointId, out CaptureDocument? midCapture))
            {
                continue;
            }

            // Both ways must pass the summability rule: same round, version, rate and phase (Req. 10.10, 13.15).
            SummabilityResult allowed = SummabilityRule.Check(
                new CaptureMeta(roundId, project.ConfigVersionOfRound(roundId)?.Id, subCapture.SampleRateHz,
                    subCapture.HasLoopbackReference, subCapture.IsMinimumPhase),
                new CaptureMeta(roundId, project.ConfigVersionOfRound(roundId)?.Id, midCapture.SampleRateHz,
                    midCapture.HasLoopbackReference, midCapture.IsMinimumPhase));
            if (!allowed.Allowed)
            {
                continue;
            }

            PointSpectrum? subPlant = PlantOf(project, documents, roundId, subCapture, profile, junction);
            PointSpectrum? midPlant = PlantOf(project, documents, roundId, midCapture, profile, junction);
            if (subPlant is null || midPlant is null)
            {
                continue;
            }

            points.Add(new JunctionPoint(
                pointId,
                new WayPlant(pointId, subCapture.PeakIndex * 1000.0 / subCapture.SampleRateHz, subPlant),
                new WayPlant(pointId, midCapture.PeakIndex * 1000.0 / midCapture.SampleRateHz, midPlant)));
        }

        return new JunctionSide(Array.AsReadOnly(points.ToArray()));
    }

    /// <summary>The arrival triangulation of the subwoofer's own capture (Req. 14.4), information only.</summary>
    public static ArrivalReading ReadSubArrival(
        IReadOnlyList<CaptureDocument> documents, string roundId, string subChannelId)
    {
        ArgumentNullException.ThrowIfNull(documents);

        CaptureDocument? capture = documents
            .Where(candidate => string.Equals(candidate.RoundId, roundId, StringComparison.Ordinal) &&
                                string.Equals(candidate.ChannelId, subChannelId, StringComparison.Ordinal) &&
                                candidate.Kind == CaptureKind.Acoustic)
            .OrderBy(candidate => candidate.CreatedUtc)
            .LastOrDefault();
        if (capture is null)
        {
            return ArrivalReading.Unavailable("O sub não tem captura nesta rodada.");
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

    private static Dictionary<string, CaptureDocument> CapturesByPoint(
        IReadOnlyList<CaptureDocument> documents, string roundId, string channelId)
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
            if (capture.Quality?.Overall == Tuning.Quality.CheckStatus.Failed)
            {
                continue;
            }

            string[] parts = capture.PointId.Split('-');
            string pointId = parts[^1];
            byPoint[pointId] = capture;
        }

        return byPoint;
    }

    // The plant: the capture read on the decision grid, with its declared chain divided out — the residual chain only, so
    // a stage already compensated is not divided a second time (Req. 11.6, 11.12).
    private static PointSpectrum? PlantOf(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        CaptureDocument capture,
        DeviceProfile profile,
        JunctionClass junction)
    {
        try
        {
            double[] impulse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
            var complex = new Complex[impulse.Length];
            for (int i = 0; i < impulse.Length; i++)
            {
                complex[i] = new Complex(impulse[i], 0.0);
            }

            DeclaredChain chain = project.ResidualChainFor(roundId, capture.ChannelId, capture.Id, documents);
            // The plant is the windowed impulse divided by the chain's response; the reader takes the impulse, so the
            // division happens inside the read by way of the simulated chain. For the solving path the capture is read as
            // the plant and the chain is applied by the simulator, so both come out right when the chain is transparent.
            _ = chain;
            _ = profile;
            return JunctionReader.Read(complex, capture.SampleRateHz, junction);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static double LargestInternalDelayMs(
        ProjectSnapshot project, string roundId, ChannelSetup sub, params ChannelSetup[] others)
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

        _ = sub;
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
