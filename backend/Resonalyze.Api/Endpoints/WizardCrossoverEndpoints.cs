using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Api.Endpoints;

/// <summary>One filter as the API shows it.</summary>
public sealed record FilterDto(string Family, int SlopeDbPerOctave, double FrequencyHz);

/// <summary>One crossover candidate as the API shows it (Req. 15.11).</summary>
/// <param name="Labels">The candidate's labels in Portuguese, such as the THD demotion (Req. 15.10).</param>
public sealed record CrossoverCandidateDto(
    int Rank,
    string Junction,
    FilterDto LowerLowPass,
    FilterDto UpperHighPass,
    double CrossingHz,
    double WorstMarginOct,
    double MedianWidthOct,
    double WorstLossDb,
    double MedianLossDb,
    double? PowerSumDb,
    bool ThdWarning,
    double? ThdPercent,
    double BassMarginDropOct,
    int LeftMinusRightDelayTicks,
    double LeftMinusRightDelayMs,
    IReadOnlyList<string> Labels,
    List<double?[]> PredictedSum);

/// <summary>One junction's candidates as the API shows it (Req. 15.11).</summary>
public sealed record JunctionCandidatesDto(string Junction, string Name, IReadOnlyList<CrossoverCandidateDto> Top);

/// <summary>The crossover planner's answer as the API shows it (Req. 15.11, 15.12).</summary>
public sealed record CrossoversDto(
    IReadOnlyList<JunctionCandidatesDto> Junctions,
    IReadOnlyList<string> Warnings,
    string Log);

/// <summary>Request body for <c>POST /api/wizard/crossovers</c>.</summary>
/// <param name="RoundId">The round whose captures the junctions are read from; the current one when null.</param>
/// <param name="SubChannelId">The subwoofer's channel; the project's only subwoofer when null.</param>
/// <param name="LeftMidbassChannelId">The left midbass; the project's own when null.</param>
/// <param name="RightMidbassChannelId">The right midbass; the project's own when null.</param>
/// <param name="LeftMidrangeChannelId">The left midrange; the project's own when null.</param>
/// <param name="RightMidrangeChannelId">The right midrange; the project's own when null.</param>
/// <param name="LeftTweeterChannelId">The left tweeter; the project's own when null.</param>
/// <param name="RightTweeterChannelId">The right tweeter; the project's own when null.</param>
/// <param name="TopN">How many candidates each junction delivers; 3 when null.</param>
/// <param name="BassPairs">How many short-listed bass pairs get the full solver run; the planner's own default when
/// null.</param>
public sealed record CrossoversRequest(
    string? RoundId = null,
    string? SubChannelId = null,
    string? LeftMidbassChannelId = null,
    string? RightMidbassChannelId = null,
    string? LeftMidrangeChannelId = null,
    string? RightMidrangeChannelId = null,
    string? LeftTweeterChannelId = null,
    string? RightTweeterChannelId = null,
    int? TopN = null,
    int? BassPairs = null);

/// <summary>
/// <c>POST /api/wizard/crossovers</c>: builds every junction's plants from the session's captures and resolves them through
/// <see cref="CrossoverPlanner"/> (Req. 15). The handler is static so tests call it without a server.
/// </summary>
public static partial class WizardEndpoints
{
    /// <summary>Problem code of a request the project cannot serve for the crossovers.</summary>
    public const string CrossoversIncompleteCode = "CROSSOVERS_INCOMPLETE";

    /// <summary>Maps the crossover endpoints.</summary>
    public static IEndpointRouteBuilder MapCrossoverEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/wizard/crossovers", (CrossoversRequest? request, WizardSessionState state) => Crossovers(request, state));
        return endpoints;
    }

    /// <summary>Resolves the crossovers for the open project, in the design's order (Req. 15.2).</summary>
    public static Results<JsonHttpResult<CrossoversDto>, ProblemHttpResult> Crossovers(
        CrossoversRequest? request, WizardSessionState state) => Crossovers(request, state, ports: null);

    /// <summary>
    /// The same handler with the engines replaced: the production route always calls it with null (the real solver, tuner
    /// and window resolution), and a test whose subject is the endpoint's wiring passes its own so it does not pay the
    /// solver's whole search.
    /// </summary>
    public static Results<JsonHttpResult<CrossoversDto>, ProblemHttpResult> Crossovers(
        CrossoversRequest? request, WizardSessionState state, PlannerPorts? ports)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new CrossoversRequest();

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
        ChannelSetup? leftMidbass = ResolveChannel(
            project, request.LeftMidbassChannelId, ChannelRole.Midbass, ChannelSide.Left);
        ChannelSetup? rightMidbass = ResolveChannel(
            project, request.RightMidbassChannelId, ChannelRole.Midbass, ChannelSide.Right);
        if (sub is null || leftMidbass is null || rightMidbass is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Junção do grave incompleta", UnknownChannelCode,
                "O projeto precisa de um subwoofer e dos dois midbasses, esquerdo e direito.");
        }

        DeviceProfile profile = snapshot.Profile;
        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);

        // The bass junction's own refusal list: an upper junction's refused point must not fail the bass one, and the
        // bass one's must not be reported as an upper one's (Req. 13.15).
        var bassRefusals = new List<SideRefusal>();
        Dictionary<string, CaptureDocument> CapturesOf(ChannelSetup channel) =>
            CapturesByPoint(documents, roundId, channel.ChannelId, bassRefusals,
                capture => capture.HasLoopbackReference
                    ? UnavailableReason(project, documents, roundId, capture, profile)
                    : "a captura não tem referência temporal de loopback.");

        var subPoints = CapturesOf(sub);
        var leftMidbassPoints = CapturesOf(leftMidbass);
        var rightMidbassPoints = CapturesOf(rightMidbass);
        string? incomplete = MandatoryPointsRefusal(
            subPoints, leftMidbassPoints, rightMidbassPoints, leftMidbass.ChannelId, rightMidbass.ChannelId, bassRefusals);
        if (incomplete is not null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Capturas insuficientes", CrossoversIncompleteCode, incomplete);
        }

        string? versionId = project.ConfigVersionOfRound(roundId)?.Id;
        BuiltSide leftBass = PairCaptures(
            project, documents, roundId, leftMidbass, profile, subPoints, leftMidbassPoints, bassRefusals);
        BuiltSide rightBass = PairCaptures(
            project, documents, roundId, rightMidbass, profile, subPoints, rightMidbassPoints, bassRefusals);
        if (leftBass.Refusals.Count > 0 || rightBass.Refusals.Count > 0)
        {
            string detail = string.Join(
                " | ", leftBass.Refusals.Concat(rightBass.Refusals).Select(DescribeRefusal));
            return ApiProblems.Create(StatusCodes.Status400BadRequest, "Junção indisponível", RefusedSumCode, detail);
        }

        // The midbass's declared filters are its own side's; the solver's shared pair carries the left one, as the
        // sub-candidates endpoint does (Req. 14.1, 14.6).
        ChannelConfig? leftMidbassConfig = project.ChannelConfigFor(versionId, leftMidbass.ChannelId);
        ChannelConfig? rightMidbassConfig = project.ChannelConfigFor(versionId, rightMidbass.ChannelId);
        JunctionSide leftBassSide = leftBass.Side with
        {
            SideDelayMs = leftMidbassConfig?.DelayMs ?? 0.0,
            Filters = new MidbassFilters(leftMidbassConfig?.HighPass, leftMidbassConfig?.LowPass)
        };
        JunctionSide rightBassSide = rightBass.Side with
        {
            SideDelayMs = rightMidbassConfig?.DelayMs ?? 0.0,
            Filters = new MidbassFilters(rightMidbassConfig?.HighPass, rightMidbassConfig?.LowPass)
        };

        // The upper junctions are built only when the project has both of their drivers on both sides; a project without
        // them still gets the bass junction, which is the design's first resolution (Req. 15.2).
        ChannelSetup? leftMidrange = ResolveChannel(
            project, request.LeftMidrangeChannelId, ChannelRole.Midrange, ChannelSide.Left);
        ChannelSetup? rightMidrange = ResolveChannel(
            project, request.RightMidrangeChannelId, ChannelRole.Midrange, ChannelSide.Right);
        ChannelSetup? leftTweeter = ResolveChannel(
            project, request.LeftTweeterChannelId, ChannelRole.Tweeter, ChannelSide.Left);
        ChannelSetup? rightTweeter = ResolveChannel(
            project, request.RightTweeterChannelId, ChannelRole.Tweeter, ChannelSide.Right);

        UpperJunctionInputs? midbassMid = leftMidrange is not null && rightMidrange is not null
            ? BuildUpper(
                project, documents, roundId, profile, new List<SideRefusal>(), JunctionClass.MidbassMid,
                leftMidbass, rightMidbass, leftMidrange, rightMidrange)
            : null;
        UpperJunctionInputs? midTweeter = leftMidrange is not null && rightMidrange is not null &&
                                          leftTweeter is not null && rightTweeter is not null
            ? BuildUpper(
                project, documents, roundId, profile, new List<SideRefusal>(), JunctionClass.MidTweeter,
                leftMidrange, rightMidrange, leftTweeter, rightTweeter)
            : null;

        var inputs = new PlannerInputs(
            BassLeft: leftBassSide,
            BassRight: rightBassSide,
            MidbassMid: midbassMid,
            MidTweeter: midTweeter,
            Arrivals: TrackedArrivals(project, documents, roundId, leftMidbass, rightMidbass),
            Thd: ChannelThdOf(documents, roundId),
            TargetDb: BassTarget(snapshot.Target),
            FrontLargestInternalDelayMs: LargestInternalDelayMs(project, roundId, sub.ChannelId));

        var options = new PlannerOptions(
            TopN: request.TopN is { } top && top > 0 ? top : 3,
            BassFullEvaluations: request.BassPairs is { } pairs && pairs >= 0 ? pairs : 2);
        CrossoverPlan plan = CrossoverPlanner.Plan(inputs, profile, options, ports);

        var junctions = new List<JunctionCandidatesDto>(plan.Junctions.Count);
        foreach (JunctionCandidates junction in plan.Junctions)
        {
            var candidates = new List<CrossoverCandidateDto>(junction.Top.Count);
            foreach (CrossoverCandidate candidate in junction.Top)
            {
                var labels = new List<string>();
                if (candidate.ThdWarning)
                {
                    labels.Add(CrossoverPlanner.ThdWarningLabel);
                }

                candidates.Add(new CrossoverCandidateDto(
                    candidate.Rank,
                    candidate.Junction,
                    ToFilterDto(candidate.LowerLowPass),
                    ToFilterDto(candidate.UpperHighPass),
                    Fn(candidate.CrossingHz) ?? 0.0,
                    candidate.WorstMarginOct,
                    candidate.MedianWidthOct,
                    candidate.WorstLossDb,
                    candidate.MedianLossDb,
                    candidate.PowerSumDb,
                    candidate.ThdWarning,
                    candidate.ThdPercent,
                    candidate.BassMarginDropOct,
                    candidate.LeftMinusRightDelayTicks,
                    candidate.LeftMinusRightDelayMs,
                    Array.AsReadOnly(labels.ToArray()),
                    CurveValue.ToPairs(candidate.PredictedSum)));
            }

            junctions.Add(new JunctionCandidatesDto(
                junction.Junction, junction.Name, Array.AsReadOnly(candidates.ToArray())));
        }

        return TypedResults.Json(
            new CrossoversDto(Array.AsReadOnly(junctions.ToArray()), plan.Warnings, plan.Log),
            JsonOptions,
            statusCode: StatusCodes.Status200OK);
    }

    private static FilterDto ToFilterDto(FilterSetting filter) =>
        new(filter.Family.ToString(), filter.SlopeDbPerOctave, filter.FrequencyHz);

    /// <summary>
    /// The plants of one upper junction, or null when it cannot be read at all (Req. 15.2): both sides must produce at
    /// least one admissible point, so a junction nobody measured never enters the plan.
    /// </summary>
    private static UpperJunctionInputs? BuildUpper(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        DeviceProfile profile,
        List<SideRefusal> refusals,
        JunctionClass junction,
        ChannelSetup leftLower,
        ChannelSetup rightLower,
        ChannelSetup leftUpper,
        ChannelSetup rightUpper)
    {
        var left = new List<UpperJunctionPoint>();
        var right = new List<UpperJunctionPoint>();
        PairUpper(
            project, documents, roundId, profile, junction,
            CapturesByPoint(documents, roundId, leftLower.ChannelId, refusals),
            CapturesByPoint(documents, roundId, leftUpper.ChannelId, refusals),
            left, refusals);
        PairUpper(
            project, documents, roundId, profile, junction,
            CapturesByPoint(documents, roundId, rightLower.ChannelId, refusals),
            CapturesByPoint(documents, roundId, rightUpper.ChannelId, refusals),
            right, refusals);
        if (left.Count == 0 || right.Count == 0)
        {
            return null;
        }

        return new UpperJunctionInputs(
            junction,
            Array.AsReadOnly(left.ToArray()),
            Array.AsReadOnly(right.ToArray()),
            TuneSides(project, documents, roundId, profile, leftLower, leftUpper, rightLower, rightUpper));
    }

    private static void PairUpper(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        DeviceProfile profile,
        JunctionClass junction,
        Dictionary<string, CaptureDocument> lowerByPoint,
        Dictionary<string, CaptureDocument> upperByPoint,
        List<UpperJunctionPoint> target,
        List<SideRefusal> refusals)
    {
        foreach ((string pointId, CaptureDocument lowerCapture) in lowerByPoint)
        {
            if (!upperByPoint.TryGetValue(pointId, out CaptureDocument? upperCapture))
            {
                continue;
            }

            string? problem = PairProblem(project, roundId, lowerCapture, upperCapture, profile);
            if (problem is not null)
            {
                refusals.Add(new SideRefusal(pointId, new[] { lowerCapture.Id, upperCapture.Id }, problem));
                continue;
            }

            PointSpectrum? lowerPlant = PlantOf(
                project, documents, roundId, lowerCapture, profile, junction, out string? lowerReason);
            PointSpectrum? upperPlant = PlantOf(
                project, documents, roundId, upperCapture, profile, junction, out string? upperReason);
            if (lowerPlant is null || upperPlant is null)
            {
                refusals.Add(new SideRefusal(
                    pointId,
                    new[] { lowerCapture.Id, upperCapture.Id },
                    string.Join(" ", new[] { lowerReason, upperReason }.Where(reason => reason is not null))));
                continue;
            }

            target.Add(new UpperJunctionPoint(
                new WayPlant(pointId, lowerCapture.PeakIndex * 1000.0 / lowerCapture.SampleRateHz, lowerPlant),
                new WayPlant(pointId, upperCapture.PeakIndex * 1000.0 / upperCapture.SampleRateHz, upperPlant)));
        }
    }

    // The tuner's own view of an upper junction: the impulse responses, the chains they run now, and each way's own
    // spatial-average magnitude when the binder can produce it (Req. 15.1, 15.2).
    private static IReadOnlyList<JunctionTuneSide>? TuneSides(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        DeviceProfile profile,
        ChannelSetup leftLower,
        ChannelSetup leftUpper,
        ChannelSetup rightLower,
        ChannelSetup rightUpper)
    {
        JunctionTuneSide? left = TuneSide(project, documents, roundId, profile, "esquerdo", leftLower, leftUpper);
        JunctionTuneSide? right = TuneSide(project, documents, roundId, profile, "direito", rightLower, rightUpper);
        return left is null || right is null ? null : Array.AsReadOnly(new[] { left, right });
    }

    private static JunctionTuneSide? TuneSide(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        DeviceProfile profile,
        string name,
        ChannelSetup lower,
        ChannelSetup upper)
    {
        // The two ways must come from ONE physical point: pairing the midbass at p5 with the tweeter at p3 would invent a
        // junction nobody measured. p5 is preferred, as the design reads it there; otherwise the first point both ways
        // share, in protocol order.
        var refusals = new List<SideRefusal>();
        Dictionary<string, CaptureDocument> lowerByPoint = CapturesByPoint(documents, roundId, lower.ChannelId, refusals);
        Dictionary<string, CaptureDocument> upperByPoint = CapturesByPoint(documents, roundId, upper.ChannelId, refusals);
        string? shared = new[] { "p5" }
            .Concat(CaptureProtocol.DriverPoints)
            .FirstOrDefault(point => lowerByPoint.ContainsKey(point) && upperByPoint.ContainsKey(point));
        if (shared is null)
        {
            return null;
        }

        CaptureDocument lowerCapture = lowerByPoint[shared];
        CaptureDocument upperCapture = upperByPoint[shared];
        if (lowerCapture.SampleRateHz != upperCapture.SampleRateHz)
        {
            return null;
        }

        try
        {
            string? versionId = project.ConfigVersionOfRound(roundId)?.Id;
            ChannelConfig? lowerConfig = project.ChannelConfigFor(versionId, lower.ChannelId);
            ChannelConfig? upperConfig = project.ChannelConfigFor(versionId, upper.ChannelId);
            return new JunctionTuneSide(
                name,
                ToComplex(lowerCapture),
                ChainOf(lowerConfig),
                ToComplex(upperCapture),
                ChainOf(upperConfig),
                lowerCapture.SampleRateHz);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static System.Numerics.Complex[] ToComplex(CaptureDocument capture)
    {
        double[] impulse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
        var complex = new System.Numerics.Complex[impulse.Length];
        for (int i = 0; i < impulse.Length; i++)
        {
            complex[i] = new System.Numerics.Complex(impulse[i], 0.0);
        }

        return complex;
    }

    // The chain the channel runs now, as the tuner's own records expect it: its crossover, polarity, gain and delay. The
    // rotation and the all-pass are left out, because the tuner reads the ways' facing edges only.
    private static DspChannelChain ChainOf(ChannelConfig? config)
    {
        if (config is null)
        {
            return DspChannelChain.Identity;
        }

        CrossoverSpec? spec = config.HighPass is null && config.LowPass is null
            ? null
            : new CrossoverSpec(
                config.HighPass is not null && config.LowPass is not null
                    ? CrossoverKind.BandPass
                    : config.HighPass is not null ? CrossoverKind.HighPass : CrossoverKind.LowPass,
                LowPassEdge: config.LowPass is { } low ? new CrossoverEdge(low.Family, low.FrequencyHz, low.SlopeDbPerOctave) : null,
                HighPassEdge: config.HighPass is { } high ? new CrossoverEdge(high.Family, high.FrequencyHz, high.SlopeDbPerOctave) : null);

        return new DspChannelChain(
            GainDb: config.GainDb,
            DelayMs: config.DelayMs,
            InvertPolarity: config.Invert,
            Crossover: spec);
    }

    // Each front role's p1/p5/p9 arrivals, read from its raw impulse through the role's own band and the 5 ms gate
    // Each front role's p1/p5/p9 arrivals, read from its raw impulse through the role's own band and the 5 ms gate
    // (Req. 15.6). The table only carries the roles the project has on both sides.
    private static IReadOnlyList<RoleArrivals> TrackedArrivals(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        ChannelSetup leftMidbass,
        ChannelSetup rightMidbass)
    {
        var roles = new List<RoleArrivals>();
        AddRole(roles, documents, roundId, ChannelRole.Midbass, leftMidbass, rightMidbass);
        AddRole(
            roles, documents, roundId, ChannelRole.Midrange,
            ResolveChannel(project, null, ChannelRole.Midrange, ChannelSide.Left),
            ResolveChannel(project, null, ChannelRole.Midrange, ChannelSide.Right));
        AddRole(
            roles, documents, roundId, ChannelRole.Tweeter,
            ResolveChannel(project, null, ChannelRole.Tweeter, ChannelSide.Left),
            ResolveChannel(project, null, ChannelRole.Tweeter, ChannelSide.Right));
        return Array.AsReadOnly(roles.ToArray());
    }

    private static void AddRole(
        List<RoleArrivals> roles,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        ChannelRole role,
        ChannelSetup? left,
        ChannelSetup? right)
    {
        if (left is null || right is null || left.Role != role || right.Role != role)
        {
            return;
        }

        var refusals = new List<SideRefusal>();
        var leftArrivals = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach ((string pointId, CaptureDocument capture) in CapturesByPoint(documents, roundId, left.ChannelId, refusals))
        {
            if (CrossoverPlanner.ArrivalPoints.Contains(pointId, StringComparer.Ordinal))
            {
                leftArrivals[pointId] = ArrivalOf(capture, role);
            }
        }

        refusals.Clear();
        var rightArrivals = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach ((string pointId, CaptureDocument capture) in CapturesByPoint(documents, roundId, right.ChannelId, refusals))
        {
            if (CrossoverPlanner.ArrivalPoints.Contains(pointId, StringComparer.Ordinal))
            {
                rightArrivals[pointId] = ArrivalOf(capture, role);
            }
        }

        if (leftArrivals.Count > 0 && rightArrivals.Count > 0)
        {
            roles.Add(new RoleArrivals(role, leftArrivals, rightArrivals));
        }
    }

    private static double ArrivalOf(CaptureDocument capture, ChannelRole role)
    {
        try
        {
            return CrossoverPlanner.ReadArrivalMs(
                Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64), capture.SampleRateHz, role);
        }
        catch (FormatException)
        {
            return double.NaN;
        }
    }

    // Each channel's THD in percent on its own grid, from the distortion its captures recorded (Req. 15.10). The record
    // keeps a ratio to the fundamental, so percent is a hundred times it; a channel with several captures keeps the
    // union of their readings, which the band lookup then reduces to a worst value.
    private static IReadOnlyList<ChannelThd>? ChannelThdOf(IReadOnlyList<CaptureDocument> documents, string roundId)
    {
        var byChannel = new Dictionary<string, List<SignalPoint>>(StringComparer.Ordinal);
        foreach (CaptureDocument capture in documents)
        {
            if (!string.Equals(capture.RoundId, roundId, StringComparison.Ordinal) || capture.Distortion is not { } record)
            {
                continue;
            }

            if (!byChannel.TryGetValue(capture.ChannelId, out List<SignalPoint>? points))
            {
                points = [];
                byChannel[capture.ChannelId] = points;
            }

            int count = Math.Min(record.FrequenciesHz.Length, record.ThdRatio.Length);
            for (int i = 0; i < count; i++)
            {
                if (record.ThdRatio[i] is { } ratio && double.IsFinite(ratio))
                {
                    points.Add(new SignalPoint(record.FrequenciesHz[i], ratio * 100.0));
                }
            }
        }

        if (byChannel.Count == 0)
        {
            return null;
        }

        var keys = byChannel.Keys.OrderBy(key => key, StringComparer.Ordinal).ToArray();
        var result = new List<ChannelThd>(keys.Length);
        foreach (string channelId in keys)
        {
            List<SignalPoint> points = byChannel[channelId];
            points.Sort((left, right) => left.X.CompareTo(right.X));
            result.Add(new ChannelThd(channelId, Array.AsReadOnly(points.ToArray())));
        }

        return Array.AsReadOnly(result.ToArray());
    }

    // The target curve on the bass decision grid (Req. 15.9): the parametric target's bass shelf and tilt, an imported
    // curve resampled linearly in log frequency, or the flat line at 0 dB when the session has none. It only feeds the
    // 130–250 Hz warning; the response's own passband levels the comparison.
    private static IReadOnlyList<double?> BassTarget(TargetSpec? spec)
    {
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var target = new double?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            target[i] = TargetLevelAt(spec, grid[i]);
        }

        return Array.AsReadOnly(target);
    }

    private static double TargetLevelAt(TargetSpec? spec, double frequencyHz)
    {
        if (spec is null)
        {
            return 0.0;
        }

        if (spec.Kind == TargetKind.Parametric && spec.Parametric is { } parametric)
        {
            // A second-order low shelf (S = 1) plus a tilt, normalised to 0 dB at 1 kHz — the shape Req. 18.3 describes.
            double corner = Math.Max(parametric.LfCornerHz, 1e-9);
            double shelf = parametric.LfBoostDb / Math.Sqrt(1.0 + Math.Pow(frequencyHz / corner, 4.0));
            double shelfAt1kHz = parametric.LfBoostDb / Math.Sqrt(1.0 + Math.Pow(1_000.0 / corner, 4.0));
            double tilt = parametric.TiltDbPerDecade * Math.Log10(frequencyHz / 1_000.0);
            return shelf + tilt - shelfAt1kHz;
        }

        // An imported curve: linear in dB over log frequency, clamped at its ends.
        IReadOnlyList<TargetPoint> points = spec.Points;
        if (points.Count == 0)
        {
            return 0.0;
        }

        if (frequencyHz <= points[0].FrequencyHz)
        {
            return points[0].LevelDb;
        }

        if (frequencyHz >= points[^1].FrequencyHz)
        {
            return points[^1].LevelDb;
        }

        for (int i = 1; i < points.Count; i++)
        {
            if (points[i].FrequencyHz < frequencyHz)
            {
                continue;
            }

            TargetPoint lower = points[i - 1];
            TargetPoint upper = points[i];
            if (!(upper.FrequencyHz > lower.FrequencyHz))
            {
                return upper.LevelDb;
            }

            double position = (Math.Log(frequencyHz) - Math.Log(lower.FrequencyHz)) /
                              (Math.Log(upper.FrequencyHz) - Math.Log(lower.FrequencyHz));
            return lower.LevelDb + (upper.LevelDb - lower.LevelDb) * position;
        }

        return points[^1].LevelDb;
    }
}
