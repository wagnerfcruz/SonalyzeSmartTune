using Resonalyze.Tuning;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Api.Services;

public static class TuningWizardService
{
    public const string MissingPassengerCode = "BOTH_NEEDS_PASSENGER";
    public static IReadOnlyList<ChannelRole> FrontRoles { get; } =
        [ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter];

    public static WizardSolution Solve(WizardInputs inputs, IReadOnlyList<CaptureDocument> documents,
        PresetIntent intent = PresetIntent.NewTuning, string? presetVersionId = null,
        PlannerPorts? ports = null, PlannerOptions? options = null, VariantDocument? variant = null,
        CancellationToken cancellation = default)
    {
        if (intent == PresetIntent.NewTuning) presetVersionId = null;
        options ??= new();
        ports = Cancellable(ports ?? PlannerPorts.Default, cancellation);
        var log = new WizardDecisionLog();
        var warnings = new List<WizardMessage>();
        var presets = new List<Preset>();
        IReadOnlyList<SubCandidate> driverCandidates = [];
        IReadOnlyList<JunctionCandidates> driverCrossovers = [];
        string id = SolutionIds.For(inputs.RoundId, inputs.Profile.PresetId, inputs.ListeningPosition, intent, presetVersionId,
            variant?.Id, inputs.Target, inputs.SubAdjustDb);
        log.Add($"Rodada '{inputs.RoundId}', perfil '{inputs.Profile.DisplayName}'.");
        var refusals = new List<CaptureIssue>();
        var roles = Enum.GetValues<ChannelRole>().Where(r => inputs.IncludeRearFill || r != ChannelRole.Rear).ToArray();
        var ways = WizardPlantReader.Read(inputs.Project, documents, inputs.RoundId, inputs.RoundConfigVersionId,
            inputs.Profile, roles, refusals);
        var blocking = WizardBlockage.Check(ways, refusals, inputs.ListeningPosition);
        if (!blocking.IsClear)
        {
            log.Add($"Bloqueado. Capturas ou vias pendentes: {PtBr.Number(blocking.Issues.Count)}.");
            return Result(SolveStatus.Blocked, blocking.Issues);
        }

        bool both = inputs.ListeningPosition == ListeningPosition.Both && !blocking.MissingPassenger;
        if (blocking.MissingPassenger)
        {
            foreach (var issue in refusals.Where(i => ListeningPresetEvaluator.PassengerPoints.Contains(i.PointId)))
                warnings.Add(new(issue.Code, WizardMessageSeverity.Warning, $"{issue.ChannelId}, {issue.PointId}: {issue.Reason}"));
            warnings.Add(new(MissingPassengerCode, WizardMessageSeverity.Warning,
                "O preset Ambos exige pa1 a pa3 em todas as vias participantes. Apenas Motorista está disponível."));
        }

        foreach (var channel in inputs.Project.Car.Channels.Where(c => c.Role != ChannelRole.Subwoofer))
            if (DriverProtection.ResolveFs(channel, inputs.EnvelopeMap).Warning is { } divergence)
                warnings.Add(new("FS_SOURCES_DISAGREE", WizardMessageSeverity.Warning, divergence));

        IReadOnlyDictionary<string, int>? seed = null;
        var rear = ways.Where(w => w.Role == ChannelRole.Rear).ToArray();
        var driverPoints = ListeningPresetEvaluator.DriverPoints;
        foreach (var kind in both ? new[] { PresetKind.Driver, PresetKind.Both } : [PresetKind.Driver])
        {
            var points = kind == PresetKind.Driver ? driverPoints : driverPoints.Concat(ListeningPresetEvaluator.PassengerPoints).ToArray();
            var measured = ways.Where(w => w.Role != ChannelRole.Rear).Select(w => w.At(points)).ToArray();
            var front = measured.Where(w => w.Role != ChannelRole.Subwoofer).ToArray();
            var sub = measured.First(w => w.Role == ChannelRole.Subwoofer);
            var captures = measured.SelectMany(w => w.Measurements.Values.Select(m => m.Capture)).ToArray();
            var planner = WizardPlannerInputs.Build(inputs, front, sub, measured, captures);
            var plan = CrossoverPlanner.Plan(planner, inputs.Profile, options, ports);
            if (kind == PresetKind.Driver) driverCrossovers = plan.Junctions;
            log.Add(kind == PresetKind.Driver ? "Crossovers do motorista." : "Crossovers de ambos os bancos.");
            foreach (var junction in plan.Junctions)
                log.Add($"{junction.Name}: {PtBr.Number(junction.Top.Count)} candidato(s) certificado(s).");
            warnings.AddRange(plan.Warnings);
            foreach (var warning in plan.Warnings) log.Add(warning.Message);
            if (plan.Warnings.Any(w => w.Code is CrossoverPlanner.OffsetInfeasibleCode or CrossoverPlanner.ChainDependencyCode))
                return Result(SolveStatus.Infeasible);
            var missing = MissingJunction(front, plan);
            if (missing is not null) return Fail(CrossoverPlanner.ChainDependencyCode, "Falta uma junção obrigatória certificada.", missing);

            var targets = plan.Offsets.Where(o => double.IsFinite(o.LeftMinusRightDelayMs))
                .ToDictionary(o => o.Role, o => o.LeftMinusRightDelayTicks);
            if (front.Any(w => !targets.ContainsKey(w.Role)))
                return Fail(FrontJunctionRefiner.OffsetsUnavailableCode, "As chegadas medidas não permitem confirmar o offset L−R.");
            seed ??= WizardAlignmentSeed.Read(inputs, front);
            if (seed is null) return Fail("P5_ALIGNMENT_INFEASIBLE", "O alinhamento em p5 não cabe no perfil.");

            front = front.Select(w => WizardChains.WithEdges(w, plan)).ToArray();
            sub = WizardChains.WithEdges(sub, plan);
            var measuredOffsets = targets.Keys.ToDictionary(role => role, role =>
            {
                var (left, right) = CrossoverPlanner.MedianArrivals(planner.Arrivals!, role);
                return right - left;
            });
            var refinement = FrontJunctionRefiner.Refine(
                front.Select(w => WizardChains.ForRefiner(w, inputs.Profile, seed[w.ChannelId])).ToArray(), inputs.Profile, targets, measuredOffsetsMs: measuredOffsets);
            warnings.AddRange(refinement.Warnings);
            if (refinement.Warnings.Count > 0) return Result(SolveStatus.Infeasible);
            front = front.Select(w => w with { Config = w.Config! with { DelayMs = refinement.WayOf(w.ChannelId)!.DelayMs } }).ToArray();

            var request = WizardPlannerInputs.BassRequest(inputs, front, sub, planner, plan, options.TopN);
            if (request is null) return Fail(CrossoverPlanner.ChainDependencyCode, "Faltam os filtros certificados do grave.");
            var selection = WizardBassSelection.Select(request, plan, front, sub, measured, points, options, ports, planner.FsHzByChannel);
            if (selection is null)
                return Fail("FINAL_JUNCTION_UNCERTIFIED", "Nenhum candidato tem cruzamento, vazamento e margem certificados na cadeia final.");
            var sheet = selection.Sheet;
            var reports = selection.ReportsForPreset;
            if (kind == PresetKind.Driver) driverCandidates = selection.Candidates;
            log.Add($"A frente refinada recebe {PtBr.Number(selection.Candidates[0].FrontShiftMs, 2)} ms de deslocamento. O sub fica em 0 ms.");

            // The levels come before the rear fill, which follows the levelled front (Req. 17.2, 18.4–18.8). Each preset is
            // levelled at its own points: p1–p9 for the driver, p1–p9 and pa1–pa3 for "Ambos".
            var levels = WizardLevels.Apply(inputs, documents, plan, measured, points, sheet, reports,
                selection.Candidates[0].FrontShiftTicks);
            sheet = levels.Sheet;
            reports = levels.Junctions;
            log.Add(kind == PresetKind.Driver ? "Níveis do motorista." : "Níveis de ambos os bancos.");
            foreach (string line in levels.Log.Split('\n')) log.Add(line);
            warnings.AddRange(kind == PresetKind.Driver
                ? levels.Messages
                : levels.Messages.Select(message => message with { Message = "Preset Ambos: " + message.Message }));

            RearFillReport? fill = null;
            if (rear.Length > 0)
            {
                fill = WizardSheetBuilder.RearFillFor(sheet, front, rear, inputs.Profile, planner.FsHzByChannel);
                warnings.AddRange(fill.Warnings);
                if (fill.Channels.Count != rear.Length) return Result(SolveStatus.Infeasible);
                sheet = WizardSheetBuilder.WithRear(sheet, rear, fill, inputs.Profile.Grid);
            }
            IReadOnlyList<DriverLoss>? loss = null;
            if (kind == PresetKind.Both)
            {
                var atDriver = WizardBassSelection.Reports(plan, sheet, measured, driverPoints, inputs.Profile, selection.Candidates[0].FrontShiftTicks);
                if (atDriver is null) return Fail("DRIVER_LOSS_UNAVAILABLE", "Falta a releitura nos pontos do motorista.");
                loss = (from own in presets[0].Junctions join other in atDriver on own.Junction equals other.Junction
                        select new DriverLoss(own.Junction, own.Score.MarginOct - other.Score.MarginOct,
                            own.Score.WorstLossDb - other.Score.WorstLossDb)).ToArray();
            }
            presets.Add(new Preset(kind, sheet, reports, loss, fill, levels.Level));
        }
        log.Add($"Solução concluída com {PtBr.Number(presets.Count)} preset(s).");
        return Result(SolveStatus.Solved);

        WizardSolution Fail(string code, string message, string? junction = null)
        {
            warnings.Add(new(code, WizardMessageSeverity.Warning, message, junction));
            log.Add(message);
            return Result(SolveStatus.Infeasible);
        }

        WizardSolution Result(SolveStatus status, IReadOnlyList<CaptureIssue>? issues = null) => new(
            id, status, status == SolveStatus.Solved ? presets : [], status == SolveStatus.Solved ? driverCandidates : [],
            driverCrossovers, status == SolveStatus.Solved ? presets[0].RearFill : null, warnings, issues ?? [],
            log.ToString(), intent, presetVersionId, inputs.RoundConfigVersionId,
            status == SolveStatus.Solved ? presets[0].Level : null)
            {
                VariantId = variant?.Id, VariantBaseConfigVersionId = variant?.BaseConfigVersionId,
                PredictionGroups = status == SolveStatus.Solved ? WizardSheetEvaluation.Groups(ways) : null
            };
    }

    // Every expensive step of the planner goes through a port, so the caller's cancellation is honoured there.
    private static PlannerPorts Cancellable(PlannerPorts ports, CancellationToken cancellation) =>
        !cancellation.CanBeCanceled ? ports : ports with
        {
            BassSolve = request =>
            {
                cancellation.ThrowIfCancellationRequested();
                return ports.BassSolve(request with { Cancellation = cancellation });
            },
            BassEvaluate = (request, ticks, invert, level, rotation) =>
            {
                cancellation.ThrowIfCancellationRequested();
                return ports.BassEvaluate(request, ticks, invert, level, rotation);
            },
            UpperTune = (sides, options) =>
            {
                cancellation.ThrowIfCancellationRequested();
                return ports.UpperTune(sides, options);
            }
        };

    private static string? MissingJunction(WizardWay[] front, CrossoverPlan plan)
    {
        foreach (string id in new[] { CrossoverPlanner.SubMidbass, CrossoverPlanner.MidbassMidrange, CrossoverPlanner.MidrangeTweeter })
        {
            var (lower, upper, _) = WizardChains.Roles(id);
            if (!front.Any(w => w.Role == upper)) continue;
            var best = plan.Junctions.FirstOrDefault(j => j.Junction == id)?.Top.FirstOrDefault();
            if (best is null || !double.IsFinite(best.CrossingHz) ||
                (lower == ChannelRole.Subwoofer && (best.Bass is null || !WizardPlannerInputs.CertifiedBass(best.Bass))))
                return id;
        }
        return null;
    }

}
