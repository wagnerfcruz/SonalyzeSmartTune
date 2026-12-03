using System.Numerics;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Wizard;

/// <summary>
/// The whole solution (design C4, Req. 16.1): the blocking check, the crossovers, the front, the subwoofer, the rear fill and
/// the presets, in the design's order. The service is pure over <see cref="WizardInputs"/> — it reads the project's record,
/// its capture documents and the profile and returns a <see cref="WizardSolution"/> — so two identical requests always
/// agree (Req. 16.6), and the API only has to build the inputs.
/// </summary>
public static class TuningWizardService
{
    /// <summary>The rounds' full capture documents the service reads; they carry the impulses the records do not.</summary>
    public const string MissingPassengerCode = "BOTH_NEEDS_PASSENGER";

    /// <summary>The roles the front stage owns, bottom-up (Req. 16.1). The subwoofer is read with them.</summary>
    public static IReadOnlyList<ChannelRole> FrontRoles { get; } = Array.AsReadOnly(new[]
    {
        ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter
    });

    /// <summary>Solves the round.</summary>
    /// <param name="inputs">The round, the profile, the seat and the state.</param>
    /// <param name="documents">The round's capture documents, with the impulses the reader needs.</param>
    /// <param name="intent">A new tuning, or an existing preset's version (Req. 16.9).</param>
    /// <param name="presetVersionId">The existing preset's configuration version; null for a new tuning.</param>
    /// <param name="ports">The engines; null runs the real solver and planner.</param>
    /// <param name="options">The planner's own knobs; the design's defaults when null. A caller wanting a cheaper plan
    /// (a test, or the API's own budget) bounds the bass search here, exactly as the crossovers route does.</param>
    public static WizardSolution Solve(
        WizardInputs inputs,
        IReadOnlyList<CaptureDocument> documents,
        PresetIntent intent = PresetIntent.NewTuning,
        string? presetVersionId = null,
        PlannerPorts? ports = null,
        PlannerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(inputs.Project);
        ArgumentNullException.ThrowIfNull(inputs.Profile);

        DeviceProfile profile = inputs.Profile;
        string solutionId = SolutionIds.For(
            inputs.RoundId, profile.PresetId, inputs.ListeningPosition, intent, presetVersionId);
        var log = new WizardDecisionLog();
        log.Add($"Solução '{solutionId}' sobre a rodada '{inputs.RoundId}', perfil '{profile.DisplayName}', posição " +
                $"{PositionName(inputs.ListeningPosition)}.");

        // 1. The gates and the protocol (Req. 16.1, 16.2). A blocked round stops here with the captures to redo.
        WizardBlocking blocking = WizardBlockage.Check(
            inputs.Project, documents, inputs.RoundId, inputs.ListeningPosition);
        if (!blocking.IsClear)
        {
            log.Add($"Bloqueado: {blocking.Issues.Count} captura(s) a refazer.");
            return Blocked(inputs, intent, presetVersionId, solutionId, blocking, log.ToString());
        }

        // 2. The plants, read once and shared (Req. 16.1). The rear is separated before the front's first step (Req. 17.1).
        var readRoles = new List<ChannelRole>(FrontRoles) { ChannelRole.Subwoofer };
        IReadOnlyList<WizardWay> ways = WizardPlantReader.Read(
            inputs.Project, documents, inputs.RoundId, inputs.RoundConfigVersionId, profile, readRoles);
        IReadOnlyList<WizardWay> rearWays = inputs.IncludeRearFill
            ? WizardPlantReader.Read(
                inputs.Project, documents, inputs.RoundId, inputs.RoundConfigVersionId, profile,
                new[] { ChannelRole.Rear })
            : Array.Empty<WizardWay>();

        WizardWay? subWay = ways.FirstOrDefault(way => way.Role == ChannelRole.Subwoofer);
        IReadOnlyList<WizardWay> front = Array.AsReadOnly(ways.Where(way => way.Role != ChannelRole.Subwoofer).ToArray());

        foreach (WizardWay way in front)
        {
            if (way.PlantsByPoint.Count == 0)
            {
                var issue = new CaptureIssue(way.ChannelId, "p5", "Nenhum ponto do canal pôde ser lido para a solução.");
                log.Add($"Bloqueado: o canal '{way.ChannelId}' não tem planta utilizável.");
                return Blocked(inputs, intent, presetVersionId, solutionId,
                    new WizardBlocking(new[] { issue }, blocking.MissingPassenger), log.ToString());
            }
        }

        // 3. The crossovers, bottom-up (Req. 16.1).
        PlannerInputs plannerInputs = WizardPlannerInputs.Build(inputs, front, subWay, ways, documents);
        CrossoverPlan crossovers = CrossoverPlanner.Plan(plannerInputs, profile, options, ports);
        log.AddBlock($"Crossovers resolvidos: {string.Join(", ", crossovers.Order)}.", crossovers.Log);

        // 4–7. Each preset: the front's refinement, the subwoofer, the sheet. "Ambos" runs the same flow over the union of
        // the driver's and the passenger's points (Req. 3.4, 3.5).
        var presets = new List<Preset>();
        var warnings = new List<WizardMessage>(crossovers.Warnings);
        IReadOnlyList<SubCandidate> subCandidates = Array.Empty<SubCandidate>();
        SubCandidate? driverSub = null;
        SubCandidate? bothSub = null;
        SubSolveRequest? bassRequest = null;
        bool infeasible = false;

        foreach (PresetKind kind in Kinds(inputs.ListeningPosition, blocking.MissingPassenger))
        {
            IReadOnlyList<string> points = kind == PresetKind.Driver
                ? ListeningPresetEvaluator.DriverPoints
                : UnionPoints();

            // The pair's left/right difference follows the planner's own arrivals (Req. 15.6), so the refiner is forced to
            // the offset the plan already certified instead of re-deriving it.
            IReadOnlyDictionary<ChannelRole, int>? targets = OffsetsOf(crossovers);
            FrontRefinement refinement = FrontJunctionRefiner.Refine(FrontWayInputs(front, profile), profile, targets);
            warnings.AddRange(refinement.Warnings);

            SubCandidate? sub = SolveSub(
                inputs, front, subWay, plannerInputs, crossovers, ports, out IReadOnlyList<SubCandidate> candidates,
                out SubSolveRequest? request);
            bassRequest ??= request;
            if (kind == PresetKind.Driver)
            {
                subCandidates = candidates;
                driverSub = sub;
            }
            else
            {
                bothSub = sub;
            }

            if (sub is null)
            {
                infeasible = true;
                log.Add($"A junção do grave não teve candidato no preset {PresetName(kind)}.");
            }

            // The "Ambos" preset's driver loss is the driver's own reading under his preset minus his reading under
            // "Ambos" (Req. 3.6); it needs both candidates, so it is added once the second preset has solved.
            IReadOnlyList<DriverLoss>? loss = kind == PresetKind.Both
                ? DriverLossOf(bassRequest, driverSub, bothSub, inputs.Profile, ports)
                : null;

            (Preset preset, bool presetInfeasible) = WizardSheetBuilder.Build(
                new WizardSolvePlan(
                    inputs, intent, presetVersionId, crossovers, front, subWay, rearWays,
                    new[] { new PresetPlan(kind, points) }),
                new PresetPlan(kind, points), refinement, sub, log, loss);
            infeasible |= presetInfeasible;
            presets.Add(preset);
        }

        // 8. The rear fill, over the driver's front arrival, never touching the front or the sub (Req. 17.1, 17.5).
        RearFillReport? rearFill = null;
        if (rearWays.Count > 0 && presets.Count > 0)
        {
            rearFill = RearFillFor(inputs, presets[0], rearWays);
            warnings.AddRange(rearFill.Warnings);
            log.Add($"Preenchimento traseiro calculado para {rearFill.Channels.Count} canal(is).");
        }

        // 9. The message an "Ambos" ask gets without the passenger's points (Req. 3.7).
        if (blocking.MissingPassenger)
        {
            warnings.Add(new WizardMessage(
                MissingPassengerCode,
                WizardMessageSeverity.Warning,
                "O preset Ambos exige as capturas pa1 a pa3 do passageiro: entreguei só o preset Motorista."));
            log.Add("Sem as capturas do passageiro, só o preset Motorista foi calculado.");
        }

        // 10. The sub at 0 ms and the smallest delay of the system (Req. 25.5).
        if (driverSub is not null)
        {
            log.Add($"O subwoofer fica em 0 ms e a frente desloca {PtBr.Number(driverSub.FrontShiftMs, 2)} ms.");
        }

        SolveStatus status = infeasible ? SolveStatus.Infeasible : SolveStatus.Solved;
        log.Add(status == SolveStatus.Solved
            ? $"Solução concluída com {presets.Count} preset(s)."
            : "A configuração não cabe nos limites do perfil.");

        return new WizardSolution(
            solutionId,
            status,
            Array.AsReadOnly(presets.ToArray()),
            subCandidates,
            crossovers.Junctions,
            rearFill,
            Array.AsReadOnly(warnings.ToArray()),
            Array.Empty<CaptureIssue>(),
            log.ToString(),
            intent,
            presetVersionId,
            inputs.RoundConfigVersionId);
    }

    private static WizardSolution Blocked(
        WizardInputs inputs, PresetIntent intent, string? presetVersionId, string solutionId, WizardBlocking blocking,
        string log) => new(
        solutionId,
        SolveStatus.Blocked,
        Array.Empty<Preset>(),
        Array.Empty<SubCandidate>(),
        Array.Empty<JunctionCandidates>(),
        null,
        Array.Empty<WizardMessage>(),
        blocking.Issues,
        log,
        intent,
        presetVersionId,
        inputs.RoundConfigVersionId);

    // The planner's certified left/right offsets, keyed by role; a role the plan could not certify is absent, and the
    // refiner then leaves that pair where the seeds put it.
    private static IReadOnlyDictionary<ChannelRole, int>? OffsetsOf(CrossoverPlan plan)
    {
        if (plan.Offsets.Count == 0)
        {
            return null;
        }

        var offsets = new Dictionary<ChannelRole, int>();
        foreach (RoleOffset offset in plan.Offsets)
        {
            if (double.IsFinite(offset.LeftMinusRightDelayMs))
            {
                offsets[offset.Role] = offset.LeftMinusRightDelayTicks;
            }
        }

        return offsets.Count > 0 ? offsets : null;
    }

    // The driver's loss per junction (Req. 3.6): for each junction, the driver's OWN points' reading under the driver's
    // preset minus his reading under "Ambos". Only the bass junction is re-read here — the upper junctions share the same
    // filters in both presets, so their loss is zero by construction and reporting a fabricated zero for them would be worse
    // than not reporting one at all.
    private static IReadOnlyList<DriverLoss>? DriverLossOf(
        SubSolveRequest? request, SubCandidate? driverSub, SubCandidate? bothSub, DeviceProfile profile,
        PlannerPorts? ports)
    {
        if (request is null || driverSub is null || bothSub is null)
        {
            return null;
        }

        Func<SubSolveRequest, int, bool, double, RotationChoice?, JunctionScore> evaluate =
            ports?.BassEvaluate ?? ((r, ticks, invert, level, rotation) =>
                SubIntegrationSolver.EvaluateAt(r, ticks, invert, level, rotation));

        // The driver's own points only: the union of points is what "Ambos" optimized over, and the loss is what that
        // optimisation cost him where he actually sits.
        SubSolveRequest driverPoints = DriverPointsOnly(request, profile);
        try
        {
            JunctionScore own = evaluate(
                driverPoints, driverSub.FrontShiftTicks, driverSub.SubInvert, driverSub.SubLevelDb, RotationOf(driverSub));
            JunctionScore underBoth = evaluate(
                driverPoints, bothSub.FrontShiftTicks, bothSub.SubInvert, bothSub.SubLevelDb, RotationOf(bothSub));

            return Array.AsReadOnly(new[]
            {
                new DriverLoss(CrossoverPlanner.SubMidbass, own.MarginOct - underBoth.MarginOct,
                    own.MedianLossDb - underBoth.MedianLossDb)
            });
        }
        catch (ArgumentOutOfRangeException)
        {
            // A shift the device's range does not admit cannot be scored; the loss is then unavailable rather than zero.
            return null;
        }
    }

    // The bass request narrowed to the driver's points, which is how the loss is read at the seat the user sits in.
    private static SubSolveRequest DriverPointsOnly(SubSolveRequest request, DeviceProfile profile) => request with
    {
        Left = OnlyDriverPoints(request.Left),
        Right = OnlyDriverPoints(request.Right)
    };

    private static JunctionSide OnlyDriverPoints(JunctionSide side)
    {
        var points = new List<JunctionPoint>(side.Points.Count);
        foreach (JunctionPoint point in side.Points)
        {
            if (ListeningPresetEvaluator.DriverPoints.Contains(point.PointId, StringComparer.Ordinal))
            {
                points.Add(point);
            }
        }

        return points.Count == 0 || points.Count == side.Points.Count
            ? side
            : side with { Points = Array.AsReadOnly(points.ToArray()) };
    }

    private static RotationChoice? RotationOf(SubCandidate candidate) =>
        candidate.RotationDegrees is { } degrees ? RotationChoice.Of(degrees) : null;

    private static IEnumerable<PresetKind> Kinds(ListeningPosition position, bool missingPassenger)
    {
        yield return PresetKind.Driver;
        if (position == ListeningPosition.Both && !missingPassenger)
        {
            yield return PresetKind.Both;
        }
    }

    private static IReadOnlyList<string> UnionPoints()
    {
        var points = new List<string>(ListeningPresetEvaluator.DriverPoints);
        points.AddRange(ListeningPresetEvaluator.PassengerPoints);
        return Array.AsReadOnly(points.ToArray());
    }

    // The front channels as the refiner reads them. The seed is the delay the studio's own alignment found for the channel,
    // passed to the caller as the round's configuration; without one the seed is the channel's own delay on the grid.
    private static IReadOnlyList<FrontWay> FrontWayInputs(IReadOnlyList<WizardWay> front, DeviceProfile profile)
    {
        var ways = new List<FrontWay>(front.Count);
        foreach (WizardWay way in front)
        {
            ways.Add(new FrontWay(
                way.ChannelId,
                way.Role,
                way.Side,
                way.PlantsByPoint,
                profile.Grid.ToDelayTicks(way.DelayMs)));
        }

        return Array.AsReadOnly(ways.ToArray());
    }

    private static SubCandidate? SolveSub(
        WizardInputs inputs,
        IReadOnlyList<WizardWay> front,
        WizardWay? subWay,
        PlannerInputs plannerInputs,
        CrossoverPlan crossovers,
        PlannerPorts? ports,
        out IReadOnlyList<SubCandidate> candidates,
        out SubSolveRequest? request)
    {
        candidates = Array.Empty<SubCandidate>();
        request = null;
        if (subWay is null)
        {
            return null;
        }

        // The planner's own bass request is rebuilt from the inputs it already validated, so the sub's solution and the
        // candidate the planner ranked come from the same request.
        request = WizardPlannerInputs.BassRequest(inputs, front, subWay, plannerInputs, crossovers);
        if (request is null)
        {
            return null;
        }

        SubSolveResult result = (ports?.BassSolve ?? SubIntegrationSolver.Solve)(request);
        candidates = result.Top;
        return result.Top.Count > 0 ? result.Top[0] : null;
    }

    // The rear fill: the front's aligned arrival is the smallest front delay the sheet landed on, and each rear's own
    // arrival is read from its p5 plant through the same triangulation the sub uses. Nothing here writes a front value.
    private static RearFillReport RearFillFor(WizardInputs inputs, Preset driverPreset, IReadOnlyList<WizardWay> rearWays)
    {
        double frontArrivalMs = double.PositiveInfinity;
        foreach (SheetRow row in driverPreset.Sheet)
        {
            if (row.AllPass is null && row.RotationDegrees is null)
            {
                frontArrivalMs = Math.Min(frontArrivalMs, row.DelayMs);
            }
        }

        if (!double.IsFinite(frontArrivalMs))
        {
            frontArrivalMs = 0.0;
        }

        var rears = new List<RearArrival>(rearWays.Count);
        foreach (WizardWay way in rearWays)
        {
            double arrivalMs = way.PlantsByPoint.TryGetValue("p5", out PointSpectrum? plant)
                ? ArrivalFromPlant(plant)
                : double.NaN;
            if (double.IsFinite(arrivalMs))
            {
                rears.Add(new RearArrival(way.ChannelId, arrivalMs));
            }
        }

        return RearFillPlanner.Plan(frontArrivalMs, frontLevelDb: 0.0, rears, inputs.Profile);
    }

    // The way's arrival, in ms, as the group delay at the bottom of its measured band: a first-order estimate the fill only
    // uses to place the rear after the front, never to decide a junction.
    private static double ArrivalFromPlant(PointSpectrum plant)
    {
        // Phase slope at the lowest bins the plant carries, unwrapped across neighbours.
        int count = Math.Min(plant.Count, 8);
        if (count < 3)
        {
            return double.NaN;
        }

        double firstHz = plant.FrequenciesHz[1];
        double phase0 = PhaseOf(plant.Values[0]);
        double phaseN = PhaseOf(plant.Values[count - 1]);
        if (!double.IsFinite(phase0) || !double.IsFinite(phaseN))
        {
            return double.NaN;
        }

        double lastHz = plant.FrequenciesHz[count - 1];
        double slope = (phaseN - phase0) / (lastHz - firstHz);
        return -slope / (2.0 * Math.PI) * 1000.0;
    }

    private static double PhaseOf(Complex? value) =>
        value is { } v && v != Complex.Zero ? Math.Atan2(v.Imaginary, v.Real) : double.NaN;

    private static string PositionName(ListeningPosition position) =>
        position == ListeningPosition.Both ? "Ambos" : "Motorista";

    private static string PresetName(PresetKind kind) => kind == PresetKind.Both ? "Ambos" : "Motorista";
}
