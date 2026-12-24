using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Api.Endpoints;

/// <summary>One filter as the API shows it.</summary>
public sealed record FilterDto(string Family, int SlopeDbPerOctave, double FrequencyHz);

/// <summary>One crossover candidate as the API shows it (Req. 15.11).</summary>
/// <param name="Labels">The candidate's labels in Portuguese, such as the THD demotion (Req. 15.10).</param>
/// <param name="BassMarginDropOct">How much of the bass junction's Margin the candidate costs, in octaves; null when the
/// protection could not be certified (Req. 15.4).</param>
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
    double? BassMarginDropOct,
    int? LeftMinusRightDelayTicks,
    double? LeftMinusRightDelayMs,
    IReadOnlyList<string> Labels,
    List<double?[]> PredictedSum);

/// <summary>One junction's candidates as the API shows it (Req. 15.11).</summary>
public sealed record JunctionCandidatesDto(string Junction, string Name, IReadOnlyList<CrossoverCandidateDto> Top);

/// <summary>One message as the API shows it (design C3), the projection of <see cref="WizardMessage"/>.</summary>
public sealed record WizardMessageDto(string Code, string Severity, string Message, string? Junction);

/// <summary>The left/right offset of one front role as the API shows it (Req. 15.6).</summary>
/// <param name="LeftMinusRightDelayMs">The offset in ms; null when the role's arrivals were unavailable.</param>
public sealed record RoleOffsetDto(string Role, int LeftMinusRightDelayTicks, double? LeftMinusRightDelayMs);

/// <summary>The crossover planner's answer as the API shows it (Req. 15.11, 15.12).</summary>
public sealed record CrossoversDto(
    IReadOnlyList<JunctionCandidatesDto> Junctions,
    IReadOnlyList<WizardMessageDto> Warnings,
    string Log,
    IReadOnlyList<RoleOffsetDto> Offsets);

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
/// <param name="BassPairs">How many short-listed bass pairs get the full solver run; the planner's own default when null.
/// Zero is refused: a plan that never evaluated the bass junction cannot certify the protection of Req. 15.4, and the
/// route does not return a silent 200 for it.</param>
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

    /// <summary>Problem code of a junction whose captures were all inadmissible.</summary>
    public const string CrossoversJunctionUnavailableCode = "CROSSOVERS_JUNCTION_UNAVAILABLE";

    /// <summary>Problem code of a request whose bass budget would certify nothing.</summary>
    public const string CrossoversNoBassEvaluationCode = "CROSSOVERS_NO_BASS_EVALUATION";

    /// <summary>Maps the crossover endpoints.</summary>
    public static IEndpointRouteBuilder MapCrossoverEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost(
            "/api/wizard/crossovers",
            (CrossoversRequest? request, WizardSessionState state) => Crossovers(request, state));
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

        // Zero is a request for a plan that never reads the bass junction; it cannot certify Req. 15.4 and the route says
        // so up front instead of returning a 200 whose BassMarginDropOct means nothing.
        if (request.BassPairs is 0)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Orçamento inválido", CrossoversNoBassEvaluationCode,
                "A junção do grave precisa de ao menos uma avaliação completa: com zero pares a proteção da margem do grave " +
                "não pode ser conferida.");
        }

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

        // ONE admissible set per channel, shared by the plants, the tuner's view and the arrivals (Req. 13.15, 15.2): the
        // same gate of the sub-candidates endpoint decides what a capture is worth, so the tuner never sees a point the
        // junction refused and the arrival never describes one either. Each channel keeps its OWN refusal list, because a
        // capture refused for the midrange must reach the junction the midrange belongs to and not the bass junction's
        // report: dumping every refusal into one list is how a junction used to vanish from a 200 without a word.
        var channelRefusals = new Dictionary<string, List<SideRefusal>>(StringComparer.Ordinal);
        List<SideRefusal> RefusalsOf(ChannelSetup channel)
        {
            if (!channelRefusals.TryGetValue(channel.ChannelId, out List<SideRefusal>? list))
            {
                list = [];
                channelRefusals[channel.ChannelId] = list;
            }

            return list;
        }

        Dictionary<string, CaptureDocument> CapturesOnce(ChannelSetup channel) =>
            CapturesByPoint(documents, roundId, channel.ChannelId, RefusalsOf(channel),
                capture => capture.HasLoopbackReference
                    ? UnavailableReason(
                        project, documents, roundId, capture, profile, WizardPlantReader.JunctionsOf(channel.Role, project.Car))
                    : "a captura não tem referência temporal de loopback.");

        var admissible = new Dictionary<string, Dictionary<string, CaptureDocument>>(StringComparer.Ordinal);
        Dictionary<string, CaptureDocument> ForChannel(ChannelSetup channel)
        {
            if (!admissible.TryGetValue(channel.ChannelId, out Dictionary<string, CaptureDocument>? points))
            {
                points = CapturesOnce(channel);
                admissible[channel.ChannelId] = points;
            }

            return points;
        }

        var subPoints = ForChannel(sub);
        var leftMidbassPoints = ForChannel(leftMidbass);
        var rightMidbassPoints = ForChannel(rightMidbass);
        var bassRefusals = BassRefusalsOf(RefusalsOf, sub, leftMidbass, rightMidbass);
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
        //
        // A side with NOTHING declared keeps Filters null, never MidbassFilters(null, null): the solver prefers a side's
        // own pair over the request's shared one, so an empty pair would mask the candidate's high-pass and the bass
        // simulation would run with no midbass high-pass at all.
        ChannelConfig? leftMidbassConfig = project.ChannelConfigFor(versionId, leftMidbass.ChannelId);
        ChannelConfig? rightMidbassConfig = project.ChannelConfigFor(versionId, rightMidbass.ChannelId);
        JunctionSide leftBassSide = leftBass.Side with
        {
            SideDelayMs = leftMidbassConfig?.DelayMs ?? 0.0,
            Filters = DeclaredFiltersOf(leftMidbassConfig)
        };
        JunctionSide rightBassSide = rightBass.Side with
        {
            SideDelayMs = rightMidbassConfig?.DelayMs ?? 0.0,
            Filters = DeclaredFiltersOf(rightMidbassConfig)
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

        // Each junction keeps its OWN refusal list, seeded with the refusals of ITS OWN channels: a refused point of the
        // mid↔tweeter must not be reported as the midbass↔mid's, and neither must hide the other's reason (Req. 13.15). A
        // junction whose channels all failed the quality/loopback/admissibility gates is refused below, never dropped.
        var midbassMidRefusals = JunctionRefusalsOf(
            RefusalsOf, leftMidbass, rightMidbass, leftMidrange, rightMidrange);
        var midTweeterRefusals = JunctionRefusalsOf(
            RefusalsOf, leftMidrange, rightMidrange, leftTweeter, rightTweeter);
        UpperJunctionInputs? midbassMid = leftMidrange is not null && rightMidrange is not null
            ? BuildUpper(
                project, documents, roundId, profile, midbassMidRefusals, JunctionClass.MidbassMid,
                leftMidbass, rightMidbass, leftMidrange, rightMidrange, ForChannel)
            : null;
        UpperJunctionInputs? midTweeter = leftMidrange is not null && rightMidrange is not null &&
                                          leftTweeter is not null && rightTweeter is not null
            ? BuildUpper(
                project, documents, roundId, profile, midTweeterRefusals, JunctionClass.MidTweeter,
                leftMidrange, rightMidrange, leftTweeter, rightTweeter, ForChannel)
            : null;

        // A junction the project HAS but whose every point was inadmissible is not silently dropped, and neither is one
        // whose captures simply never paired: the caller learns which junction lost them and why (Req. 13.15, 15.2). A 200
        // that quietly omits a configured junction is the one answer this route must never give.
        if (leftMidrange is not null && rightMidrange is not null && midbassMid is null)
        {
            return JunctionUnavailable("Midbass e midrange", midbassMidRefusals);
        }

        if (leftTweeter is not null && rightTweeter is not null && midTweeter is null)
        {
            return JunctionUnavailable("Midrange e tweeter", midTweeterRefusals);
        }

        (IReadOnlyList<double?> bassTarget, WizardMessage? targetProblem) = BassTarget(snapshot.Target);
        var inputs = new PlannerInputs(
            BassLeft: leftBassSide,
            BassRight: rightBassSide,
            MidbassMid: midbassMid,
            MidTweeter: midTweeter,
            Arrivals: TrackedArrivals(
                ForChannel, leftMidbass, rightMidbass, leftMidrange, rightMidrange, leftTweeter, rightTweeter),
            Thd: ChannelThdOf(documents, roundId),
            TargetDb: bassTarget,
            FrontLargestInternalDelayMs: LargestInternalDelayMs(
                project, project.ConfigVersionOfRound(roundId)?.Id, sub.ChannelId),
            SubChannelIds: Array.AsReadOnly(new[] { sub.ChannelId }),
            MidbassChannelIds: Array.AsReadOnly(new[] { leftMidbass.ChannelId, rightMidbass.ChannelId }),
            FsHzByChannel: WizardPlannerInputs.FsOf(project, snapshot.EnvelopeMap));

        // Without an explicit budget the planner uses its own default; a caller that wants a cheaper or a wider plan passes
        // BassPairs, and zero is refused above.
        var options = new PlannerOptions(
            TopN: request.TopN is { } top && top > 0 ? top : 3,
            BassFullEvaluations: request.BassPairs ?? PlannerOptions.DefaultBassFullEvaluations);
        CrossoverPlan plan = CrossoverPlanner.Plan(inputs, profile, options, ports);
        if (targetProblem is not null)
        {
            plan = plan with { Warnings = Array.AsReadOnly(new[] { targetProblem }.Concat(plan.Warnings).ToArray()) };
        }

        return TypedResults.Json(ToCrossoversDto(plan), JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>Projects the planner's applicable settings and diagnostics onto the wizard response.</summary>
    public static CrossoversDto ToCrossoversDto(CrossoverPlan plan)
    {
        var junctions = new List<JunctionCandidatesDto>(plan.Junctions.Count);
        foreach (JunctionCandidates junction in plan.Junctions)
        {
            junctions.Add(ToJunctionCandidatesDto(junction));
        }

        var warnings = new List<WizardMessageDto>(plan.Warnings.Count);
        foreach (WizardMessage message in plan.Warnings)
        {
            warnings.Add(new WizardMessageDto(
                message.Code, message.Severity.ToString(), message.Message, message.Junction));
        }

        var offsets = new List<RoleOffsetDto>(plan.Offsets.Count);
        foreach (RoleOffset offset in plan.Offsets)
        {
            offsets.Add(new RoleOffsetDto(
                offset.Role.ToString(), offset.LeftMinusRightDelayTicks, Fn(offset.LeftMinusRightDelayMs)));
        }

        return new CrossoversDto(
            Array.AsReadOnly(junctions.ToArray()),
            Array.AsReadOnly(warnings.ToArray()),
            plan.Log,
            Array.AsReadOnly(offsets.ToArray()));
    }

    /// <summary>One junction's candidates as the API shows them, shared by the crossovers and solve routes (Req. 15.11).</summary>
    public static JunctionCandidatesDto ToJunctionCandidatesDto(JunctionCandidates junction)
    {
        ArgumentNullException.ThrowIfNull(junction);

        // The THD label states the limit that really demoted the candidate: each junction has its own (Req. 15.10).
        JunctionClass? junctionClass = JunctionClassOf(junction.Junction);
        var candidates = new List<CrossoverCandidateDto>(junction.Top.Count);
        foreach (CrossoverCandidate candidate in junction.Top)
        {
            var labels = new List<string>();
            if (candidate.ThdWarning && junctionClass is not null)
            {
                labels.Add(CrossoverPlanner.ThdWarningLabelOf(junctionClass));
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
                Fn(candidate.BassMarginDropOct),
                candidate.LeftMinusRightDelayTicks,
                candidate.LeftMinusRightDelayMs,
                Array.AsReadOnly(labels.ToArray()),
                CurveValue.ToPairs(candidate.PredictedSum)));
        }

        return new JunctionCandidatesDto(junction.Junction, junction.Name, Array.AsReadOnly(candidates.ToArray()));
    }

    // The class a junction id names, so the THD label states that junction's own limit; null for an id this build does
    // not know, which then carries no label rather than a wrong one.
    private static JunctionClass? JunctionClassOf(string junctionId) => junctionId switch
    {
        CrossoverPlanner.SubMidbass => JunctionClass.Bass,
        CrossoverPlanner.MidbassMidrange => JunctionClass.MidbassMid,
        CrossoverPlanner.MidrangeTweeter => JunctionClass.MidTweeter,
        _ => null
    };

    private static Results<JsonHttpResult<CrossoversDto>, ProblemHttpResult> JunctionUnavailable(
        string name, IReadOnlyList<SideRefusal> refusals)
    {
        string detail = refusals.Count > 0
            ? string.Join(" | ", refusals.Select(DescribeRefusal))
            : "nenhum ponto das duas vias pôde ser somado nesta rodada.";
        return ApiProblems.Create(
            StatusCodes.Status400BadRequest, $"Junção {name} indisponível", CrossoversJunctionUnavailableCode,
            $"A junção {name} perdeu todas as capturas: {detail}");
    }

    // The side's declared filters, or null when NOTHING is declared. An empty pair would be preferred by the solver over
    // the shared one and hide the candidate's high-pass, so "nothing declared" must stay "no side pair at all".
    private static MidbassFilters? DeclaredFiltersOf(ChannelConfig? config) =>
        config is { HighPass: null, LowPass: null } || config is null
            ? null
            : new MidbassFilters(config.HighPass, config.LowPass);

    // The refusals that belong to the bass junction: the sub's own and both midbasses', never the upper drivers'.
    private static List<SideRefusal> BassRefusalsOf(
        Func<ChannelSetup, List<SideRefusal>> refusalsOf, ChannelSetup sub, ChannelSetup leftMidbass, ChannelSetup rightMidbass)
    {
        var list = new List<SideRefusal>();
        list.AddRange(refusalsOf(sub));
        list.AddRange(refusalsOf(leftMidbass));
        list.AddRange(refusalsOf(rightMidbass));
        return list;
    }

    // The refusals of ONE upper junction: only the channels that take part in it, so a refusal of the tweeter never reads
    // as the midbass↔mid's loss, and a junction whose drivers all failed still carries every reason it failed for.
    private static List<SideRefusal> JunctionRefusalsOf(
        Func<ChannelSetup, List<SideRefusal>> refusalsOf,
        ChannelSetup? leftLower,
        ChannelSetup? rightLower,
        ChannelSetup? leftUpper,
        ChannelSetup? rightUpper)
    {
        var list = new List<SideRefusal>();
        foreach (ChannelSetup? channel in new[] { leftLower, rightLower, leftUpper, rightUpper })
        {
            if (channel is not null)
            {
                list.AddRange(refusalsOf(channel));
            }
        }

        return list;
    }

    private static FilterDto ToFilterDto(FilterSetting filter) =>
        new(filter.Family.ToString(), filter.SlopeDbPerOctave, filter.FrequencyHz);

    /// <summary>
    /// The plants of one upper junction, or null when it cannot be read at all (Req. 15.2): both sides must produce at
    /// least one admissible point, so a junction nobody measured never enters the plan. The tuner's view is built from the
    /// SAME admissible set, so it never sees a point the junction refused.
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
        ChannelSetup rightUpper,
        Func<ChannelSetup, Dictionary<string, CaptureDocument>> forChannel)
    {
        var left = new List<UpperJunctionPoint>();
        var right = new List<UpperJunctionPoint>();
        PairUpper(project, documents, roundId, profile, junction, forChannel(leftLower), forChannel(leftUpper), left, refusals);
        PairUpper(project, documents, roundId, profile, junction, forChannel(rightLower), forChannel(rightUpper), right, refusals);
        if (left.Count == 0 || right.Count == 0)
        {
            return null;
        }

        return new UpperJunctionInputs(
            junction,
            Array.AsReadOnly(left.ToArray()),
            Array.AsReadOnly(right.ToArray()),
            Array.AsReadOnly(new[] { leftLower.ChannelId, rightLower.ChannelId }),
            Array.AsReadOnly(new[] { leftUpper.ChannelId, rightUpper.ChannelId }),
            TuneSides(project, roundId, profile, junction, leftLower, leftUpper, rightLower, rightUpper, forChannel));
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

    // The tuner's own view of an upper junction: the impulse responses, the chains they run now, and — for the window
    // resolution to run at all — each way's own spatial-average magnitude, measured on the admissible captures the junction
    // actually holds (Req. 15.1, 15.2).
    private static IReadOnlyList<JunctionTuneSide>? TuneSides(
        ProjectSnapshot project,
        string roundId,
        DeviceProfile profile,
        JunctionClass junction,
        ChannelSetup leftLower,
        ChannelSetup leftUpper,
        ChannelSetup rightLower,
        ChannelSetup rightUpper,
        Func<ChannelSetup, Dictionary<string, CaptureDocument>> forChannel)
    {
        JunctionTuneSide? left = TuneSide(project, roundId, profile, junction, "esquerdo", leftLower, leftUpper, forChannel);
        JunctionTuneSide? right = TuneSide(project, roundId, profile, junction, "direito", rightLower, rightUpper, forChannel);
        return left is null || right is null ? null : Array.AsReadOnly(new[] { left, right });
    }

    private static JunctionTuneSide? TuneSide(
        ProjectSnapshot project,
        string roundId,
        DeviceProfile profile,
        JunctionClass junction,
        string name,
        ChannelSetup lower,
        ChannelSetup upper,
        Func<ChannelSetup, Dictionary<string, CaptureDocument>> forChannel)
    {
        // The two ways must come from ONE physical point — and from the ADMISSIBLE set, never from the raw captures, so the
        // tuner cannot reuse a point the junction refused as p5. p5 is preferred, as the design reads the junction there;
        // otherwise the first point both ways share, in protocol order.
        Dictionary<string, CaptureDocument> lowerByPoint = forChannel(lower);
        Dictionary<string, CaptureDocument> upperByPoint = forChannel(upper);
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
                lowerCapture.SampleRateHz,
                SpatialMagnitude(lowerByPoint, profile, junction),
                SpatialMagnitude(upperByPoint, profile, junction));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    // A way's own spatial-average magnitude on the JUNCTION's own decision grid, as the auto-setup reads it: the RMS power
    // across the admissible points, in dB (Req. 15.1's window resolution needs a real curve to run). The class is the
    // junction's: reading a tweeter through the bass class would cut it at 630 Hz, leaving the auto-setup a window with no
    // tweeter data above 1 kHz.
    private static IReadOnlyList<SignalPoint>? SpatialMagnitude(
        Dictionary<string, CaptureDocument> byPoint, DeviceProfile profile, JunctionClass junction)
    {
        _ = profile;
        double[]? grid = null;
        var power = new List<double>();
        var counts = new List<int>();
        foreach (CaptureDocument capture in byPoint.Values.OrderBy(capture => capture.Id, StringComparer.Ordinal))
        {
            PointSpectrum spectrum;
            try
            {
                double[] impulse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
                var complex = new System.Numerics.Complex[impulse.Length];
                for (int i = 0; i < impulse.Length; i++)
                {
                    complex[i] = new System.Numerics.Complex(impulse[i], 0.0);
                }

                spectrum = JunctionReader.ReadRaw(complex, capture.SampleRateHz, junction);
            }
            catch (FormatException)
            {
                continue;
            }

            grid ??= spectrum.FrequenciesHz.ToArray();
            if (power.Count == 0)
            {
                for (int i = 0; i < grid.Length; i++)
                {
                    power.Add(0.0);
                    counts.Add(0);
                }
            }

            for (int i = 0; i < grid.Length && i < spectrum.Count; i++)
            {
                double magnitude = spectrum.Values[i]?.Magnitude ?? double.NaN;
                if (double.IsFinite(magnitude) && magnitude > 0.0)
                {
                    power[i] += magnitude * magnitude;
                    counts[i]++;
                }
            }
        }

        if (grid is null)
        {
            return null;
        }

        var points = new List<SignalPoint>(grid.Length);
        for (int i = 0; i < grid.Length; i++)
        {
            points.Add(counts[i] > 0
                ? new SignalPoint(grid[i], 10.0 * Math.Log10(power[i] / counts[i]))
                : new SignalPoint(grid[i], double.NaN));
        }

        return Array.AsReadOnly(points.ToArray());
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
    // (Req. 15.6). The table carries the roles the project has on both sides, on the ADMISSIBLE captures only.
    private static IReadOnlyList<RoleArrivals> TrackedArrivals(
        Func<ChannelSetup, Dictionary<string, CaptureDocument>> forChannel,
        ChannelSetup? leftMidbass,
        ChannelSetup? rightMidbass,
        ChannelSetup? leftMidrange,
        ChannelSetup? rightMidrange,
        ChannelSetup? leftTweeter,
        ChannelSetup? rightTweeter)
    {
        var roles = new List<RoleArrivals>();
        AddRole(roles, ChannelRole.Midbass, leftMidbass, rightMidbass, forChannel);
        AddRole(roles, ChannelRole.Midrange, leftMidrange, rightMidrange, forChannel);
        AddRole(roles, ChannelRole.Tweeter, leftTweeter, rightTweeter, forChannel);
        return Array.AsReadOnly(roles.ToArray());
    }

    private static void AddRole(
        List<RoleArrivals> roles,
        ChannelRole role,
        ChannelSetup? left,
        ChannelSetup? right,
        Func<ChannelSetup, Dictionary<string, CaptureDocument>> forChannel)
    {
        if (left is null || right is null)
        {
            return;
        }

        var leftArrivals = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach ((string pointId, CaptureDocument capture) in forChannel(left))
        {
            if (CrossoverPlanner.ArrivalPoints.Contains(pointId, StringComparer.Ordinal))
            {
                leftArrivals[pointId] = ArrivalOf(capture, role);
            }
        }

        var rightArrivals = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach ((string pointId, CaptureDocument capture) in forChannel(right))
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
    // union of their readings, which the band lookup then reduces to a worst value. The planner reads only the channels of
    // the junction it is judging, so a rear channel's 12 % never demotes a clean one.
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

    /// <summary>
    /// The target curve on the bass decision grid (Req. 13.8, 15.9), read by the same <see cref="TargetCurve"/> the level
    /// stage and the target export read: the parametric target's RBJ low shelf (S = 1) plus its tilt, or an imported curve
    /// resampled in log frequency and anchored at 0 dB at 1 kHz, null outside the band it covers. The flat line at 0 dB when
    /// the session has none, or when its target cannot be read, which the second value then says. It feeds the bass
    /// junction's Vale and the 130–250 Hz warning.
    /// </summary>
    public static (IReadOnlyList<double?> TargetDb, WizardMessage? Problem) BassTarget(TargetSpec? spec) =>
        BassTarget(spec, JunctionReader.GridOf(JunctionClass.Bass));

    /// <summary>
    /// The same reading on an explicit grid, for a caller whose band reaches past the junction's own decision grid — the
    /// trunk-bass diagnosis levels the target on 300 Hz–3 kHz (Req. 19.4), which the bass grid's 630 Hz ceiling does not
    /// cover. The curve, the flat fallback and the unreadable-target warning are the same ones.
    /// </summary>
    /// <param name="spec">The project's target; null reads a flat 0 dB line.</param>
    /// <param name="grid">The frequencies to sample, ascending.</param>
    /// <exception cref="ArgumentNullException"><paramref name="grid"/> is null.</exception>
    public static (IReadOnlyList<double?> TargetDb, WizardMessage? Problem) BassTarget(
        TargetSpec? spec, IReadOnlyList<double> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (spec is null)
        {
            return (Flat(grid.Count), null);
        }

        TargetCurveResult read = TargetCurve.FromSpec(spec);
        if (read.Curve is { } curve)
        {
            return (curve.Sample(grid), null);
        }

        return (Flat(grid.Count), new WizardMessage(
            read.Code ?? TargetCurveCodes.Unreadable,
            WizardMessageSeverity.Warning,
            $"A curva-alvo do projeto não pôde ser lida: {read.Message} O Vale do grave e o aviso de 130–250 Hz usam o alvo plano."));
    }

    private static IReadOnlyList<double?> Flat(int count)
    {
        var target = new double?[count];
        Array.Fill(target, 0.0);
        return Array.AsReadOnly(target);
    }
}