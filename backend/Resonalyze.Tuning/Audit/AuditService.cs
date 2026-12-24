using System.Globalization;
using Resonalyze.Tuning.Diagnosis;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Audit;

/// <summary>
/// The audit (Req. 24.2, 24.3): reads a project's round and the current DSP configuration — a Folha_STEG — and reports the
/// Regra_de_Somabilidade, the Perda_de_Soma and the Vale of each junction, the polarity of each junction, the subwoofer's
/// Salto_de_Ciclo, the left/right symmetry of the crossovers, the delays against the device's ceiling, the rear fill
/// invading the stage and the excessive cut of the midbass between 130 and 250 Hz.
/// </summary>
/// <remarks>
/// Every number here comes from the engine's own services — <see cref="WizardPlantReader"/>, <see cref="WizardPlannerInputs"/>,
/// <see cref="WizardSheetEvaluation"/> (which calls <see cref="SubIntegrationSolver.EvaluateAt"/>),
/// <see cref="SubIntegrationSolver"/> and <see cref="CrossoverPlanner.MidbassTooCut"/> — so the audit can never disagree
/// with the API about the same car (Req. 24.3). The report carries no date or time and every section and line has a fixed
/// order, so two audits of the same inputs render identical text (Req. 24.5).
/// </remarks>
public static class AuditService
{
    /// <summary>The project has no measurement round to audit.</summary>
    public const string NoRoundCode = "AUDIT_NO_ROUND";

    /// <summary>The requested round is not in the project.</summary>
    public const string UnknownRoundCode = "AUDIT_UNKNOWN_ROUND";

    /// <summary>The round holds no acoustic capture.</summary>
    public const string NoCapturesCode = "AUDIT_NO_CAPTURES";

    /// <summary>The sheet does not cover every channel of the car.</summary>
    public const string ConfigIncompleteCode = "AUDIT_CONFIG_INCOMPLETE";

    /// <summary>The project's profile could not be rebuilt.</summary>
    public const string ProfileInvalidCode = "AUDIT_PROFILE_INVALID";

    public const string UnverifiedRotationCode = "UNVERIFIED_ROTATION";
    private const string UnverifiedAllPassCode = "UNVERIFIED_ALLPASS";
    private const string PhaseAction = "Verifique a lei do controle no fingerprint ou retire o controle da folha.";

    /// <summary>The stable keys of the sections, in the order the report writes them (Req. 24.2).</summary>
    public const string SummabilityKey = "summability";
    public const string JunctionLossKey = "junction-loss";
    public const string JunctionPolarityKey = "junction-polarity";
    public const string CycleSkipKey = "cycle-skip";
    public const string SymmetryKey = "lr-symmetry";
    public const string DelayCeilingKey = "delay-ceiling";
    public const string RearStageKey = "rear-stage";
    public const string MidbassCutKey = "midbass-cut";

    /// <summary>The junction ids the audit walks, in the design's bottom-up order.</summary>
    public static IReadOnlyList<string> Junctions { get; } = Array.AsReadOnly(new[]
    {
        CrossoverPlanner.SubMidbass,
        CrossoverPlanner.MidbassMidrange,
        CrossoverPlanner.MidrangeTweeter
    });

    /// <summary>Audits <paramref name="inputs"/>, or says in Portuguese why they cannot be audited (Req. 24.4).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="inputs"/> is null.</exception>
    public static AuditRunResult Run(AuditInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(inputs.Project);
        ArgumentNullException.ThrowIfNull(inputs.Config);

        ProjectDocument project = inputs.Project;
        RoundDocument? round = Round(inputs);
        if (round is null)
        {
            return string.IsNullOrWhiteSpace(inputs.RoundId)
                ? AuditRunResult.Invalid(NoRoundCode, "O projeto não tem nenhuma rodada de medição para auditar.")
                : AuditRunResult.Invalid(UnknownRoundCode, $"O projeto não tem a rodada '{inputs.RoundId}'.");
        }

        if (!project.Captures.Any(capture =>
                string.Equals(capture.RoundId, round.Id, StringComparison.Ordinal) && capture.Kind == CaptureKind.Acoustic))
        {
            return AuditRunResult.Invalid(
                NoCapturesCode,
                $"A rodada '{round.Id}' não tem nenhuma captura acústica para auditar.");
        }

        DeviceProfile profile;
        try
        {
            profile = DeviceProfile.FromPreset(project.Profile.PresetId, OverridesOf(project.Profile));
        }
        catch (ArgumentException exception)
        {
            return AuditRunResult.Invalid(ProfileInvalidCode, $"O perfil do projeto não pôde ser lido: {exception.Message}");
        }

        string? incomplete = MissingConfigChannels(project, inputs.Config);
        if (incomplete is not null)
        {
            return AuditRunResult.Invalid(ConfigIncompleteCode, incomplete);
        }

        return AuditRunResult.Completed(Audit(project, round, profile, inputs.Config));
    }

    private static RoundDocument? Round(AuditInputs inputs)
    {
        if (!string.IsNullOrWhiteSpace(inputs.RoundId))
        {
            return inputs.Project.Rounds.FirstOrDefault(
                round => string.Equals(round.Id, inputs.RoundId, StringComparison.Ordinal));
        }

        return inputs.Project.Rounds
            .OrderBy(round => round.CreatedUtc)
            .ThenBy(round => round.Id, StringComparer.Ordinal)
            .LastOrDefault();
    }

    private static ProfileOverrides OverridesOf(ProfileState state) =>
        ProfileOverrides.From(state.Facts.Select(pair => new KeyValuePair<string, DeviceFact<object?>>(
            pair.Key, new DeviceFact<object?>(pair.Value.Value, pair.Value.Status, pair.Value.Error))));

    private static string? MissingConfigChannels(ProjectDocument project, DspSheet sheet)
    {
        var configured = new HashSet<string>(
            sheet.Rows.Select(row => row.ChannelId).Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.Ordinal);
        var missing = project.Car.Channels
            .Select(channel => channel.ChannelId)
            .Where(id => !configured.Contains(id))
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (missing.Length == 0)
        {
            return null;
        }

        return $"A folha de configuração não cobre todo o carro: falta {PtBr.List(missing.ToList(), "e")}.";
    }

    // The audit's regression hook: the SubSolveRequest the Salto_de_Ciclo section hands the solver, reachable so a test can
    // prove the sides carry the SHEET's internal delays — not the round's raw v0 — and that the junction's shift is not
    // counted twice. Null when the request cannot be built (no subwoofer, no midbasses, an infeasible sheet).
    internal static SubSolveRequest? BassRequestForTest(
        ProjectDocument project, DspSheet sheet, DeviceProfile profile, string roundId)
    {
        RoundDocument? round = project.Rounds.FirstOrDefault(r => string.Equals(r.Id, roundId, StringComparison.Ordinal));
        if (round is null)
        {
            return null;
        }

        var snapshot = new ProjectSnapshot(
            project.Car, project.Rounds, project.ConfigVersions, Array.Empty<ProtocolCapture>());
        IReadOnlyList<WizardWay> ways = WizardPlantReader.Read(
            snapshot, project.Captures, round.Id, round.ConfigVersionId, profile, Enum.GetValues<ChannelRole>(),
            refusals: null);
        var inputs = new WizardInputs(
            snapshot, round.Id, round.ConfigVersionId, profile, project.Car.ListeningPosition, IncludeRearFill: true,
            Target: project.Target, EnvelopeMap: project.EnvelopeMap);
        WizardWay? sub = ways.FirstOrDefault(way => way.Role == ChannelRole.Subwoofer);
        IReadOnlyList<WizardWay> front = Array.AsReadOnly(
            ways.Where(way => way.Role is not (ChannelRole.Subwoofer or ChannelRole.Rear)).ToArray());
        if (sub is null)
        {
            return null;
        }

        PlannerInputs? planner = WizardPlannerInputs.Build(inputs, front, sub, ways, project.Captures);
        var rows = sheet.Ordered().Rows.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        var sheetRows = sheet.Ordered().Rows.Select(ToWizardRow).ToArray();
        var context = new Context(project, profile, ways, rows, sheetRows, sub, planner);
        int? shiftTicks = ConfiguredShiftTicks(profile, ways, rows, sub);
        return shiftTicks is null ? null : BassRequest(context, shiftTicks.Value);
    }

    private static AuditReport Audit(
        ProjectDocument project, RoundDocument round, DeviceProfile profile, DspSheet sheet)
    {
        var snapshot = new ProjectSnapshot(
            project.Car, project.Rounds, project.ConfigVersions, Array.Empty<ProtocolCapture>());
        var refusals = new List<CaptureIssue>();
        IReadOnlyList<WizardWay> ways = WizardPlantReader.Read(
            snapshot, project.Captures, round.Id, round.ConfigVersionId, profile, Enum.GetValues<ChannelRole>(),
            refusals);

        var inputs = new WizardInputs(
            snapshot, round.Id, round.ConfigVersionId, profile, project.Car.ListeningPosition, IncludeRearFill: true,
            Target: project.Target, EnvelopeMap: project.EnvelopeMap);

        WizardWay? sub = ways.FirstOrDefault(way => way.Role == ChannelRole.Subwoofer);
        IReadOnlyList<WizardWay> front = Array.AsReadOnly(
            ways.Where(way => way.Role is not (ChannelRole.Subwoofer or ChannelRole.Rear)).ToArray());
        PlannerInputs? planner = sub is null ? null : WizardPlannerInputs.Build(inputs, front, sub, ways, project.Captures);

        var rows = sheet.Ordered().Rows.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        var sheetRows = sheet.Ordered().Rows
            .Select(ToWizardRow)
            .ToArray();

        var context = new Context(project, profile, ways, rows, sheetRows, sub, planner);
        int? shiftTicks = ConfiguredShiftTicks(profile, ways, rows, sub);

        var sections = new List<AuditSection>(8)
        {
            Summability(round, ways, refusals),
            JunctionLoss(context, shiftTicks),
            JunctionPolarity(context, shiftTicks),
            CycleSkip(context, shiftTicks),
            Symmetry(context),
            DelayCeiling(profile, rows),
            RearStage(project, ways, rows),
            MidbassCut(project, profile, planner, rows)
        };

        var condition = new SheetCondition(
            round.Id, ListeningPresetEvaluator.DriverPoints[0] + "–" + ListeningPresetEvaluator.DriverPoints[^1],
            null, "auditoria da configuração atual");
        string name = string.IsNullOrWhiteSpace(project.Name) ? project.ProjectId : project.Name;

        return new AuditReport(
            string.Create(CultureInfo.InvariantCulture, $"{name} — rodada {round.Id}"),
            Array.AsReadOnly(sections.ToArray()))
        {
            ProfileRevision = "preset:" + profile.PresetId,
            BaseConfigVersionId = round.ConfigVersionId,
            CandidateId = sheet.Context.CandidateId,
            Condition = condition
        };
    }

    private static Wizard.SheetRow ToWizardRow(DspSheetRow row) => new(
        row.ChannelId,
        row.ChannelName,
        row.DelayMs,
        row.DelayCm,
        row.Invert,
        row.RotationDegrees,
        row.AllPass,
        row.HighPass,
        row.LowPass,
        row.GainDb);

    // Everything the sections read, resolved once from the project, the profile, the round's ways and the sheet.
    private sealed record Context(
        ProjectDocument Project,
        DeviceProfile Profile,
        IReadOnlyList<WizardWay> Ways,
        IReadOnlyDictionary<string, DspSheetRow> Rows,
        IReadOnlyList<Wizard.SheetRow> SheetRows,
        WizardWay? Sub,
        PlannerInputs? Planner);

    // ---------------------------------------------------------------------------------------------------------------
    // 1. The summability rule (Req. 10.10, 24.2)
    // ---------------------------------------------------------------------------------------------------------------

    private static AuditSection Summability(
        RoundDocument round, IReadOnlyList<WizardWay> ways, IReadOnlyList<CaptureIssue> refusals)
    {
        var items = new List<AuditItem>();
        AuditStatus status = AuditStatus.Passed;

        foreach (string junction in Junctions)
        {
            (ChannelRole lower, ChannelRole upper, _) = WizardChains.Roles(junction);

            // The sides come from the UPPER way: the subwoofer is mono and pairs with each midbass side, so reading the
            // sides off the lower way would silently drop the bass junction from the audit.
            foreach (ChannelSide side in SidesOf(upper))
            {
                WizardWay? lowerWay = Way(ways, lower, side);
                WizardWay? upperWay = Way(ways, upper, side);
                if (lowerWay is null || upperWay is null)
                {
                    continue;
                }

                string key = $"{junction}.{side.ToString().ToLowerInvariant()}";
                string label = $"{lowerWay.Channel.DisplayName} e {upperWay.Channel.DisplayName}";
                SummabilityResult result = CheckSummability(lowerWay, upperWay, round);
                int shared = lowerWay.Measurements.Keys
                    .Intersect(upperWay.Measurements.Keys, StringComparer.Ordinal)
                    .Count();
                if (result.Allowed)
                {
                    items.Add(new AuditItem(
                        key, label,
                        SheetMetric.Read(key, "Pontos somados", "pontos", shared),
                        $"Capturas da mesma rodada, da mesma versão, na taxa de {PtBr.Number(round.SampleRateHz)} Hz e " +
                        $"com referência de loopback, em {PtBr.Number(shared)} ponto(s): a soma é permitida."));
                    continue;
                }

                status = Worse(status, AuditStatus.Failed);
                items.Add(new AuditItem(
                    key, label,
                    SheetMetric.Unavailable(key, "Pontos somados", "pontos", result.Message, "SUMMABILITY_REFUSED"),
                    $"Condição que falhou: {Describe(result.FailedCondition)}. {result.Message}",
                    "Refaça as capturas das duas vias na mesma rodada, com a mesma configuração e com loopback."));
            }
        }

        foreach (CaptureIssue refusal in refusals
                     .OrderBy(issue => issue.ChannelId, StringComparer.Ordinal)
                     .ThenBy(issue => issue.PointId, StringComparer.Ordinal))
        {
            string key = $"refused.{refusal.ChannelId}.{refusal.PointId}";
            status = Worse(status, AuditStatus.NotEvaluated);
            items.Add(new AuditItem(
                key,
                $"{refusal.ChannelId} em {refusal.PointId}",
                SheetMetric.Unavailable(key, "Captura recusada", null, refusal.Reason, refusal.Code),
                $"A captura não entrou nas somas: {refusal.Reason}",
                "Refaça a captura antes de confiar nas leituras desta rodada."));
        }

        if (items.Count == 0)
        {
            status = AuditStatus.NotEvaluated;
            items.Add(new AuditItem(
                "none", "Nenhum par de vias",
                SheetMetric.Unavailable(
                    "none", "Nenhum par de vias", null,
                    "A rodada não tem as capturas de um par de vias que se soma.", "NO_PAIR"),
                "Nenhum par de vias pôde ser verificado: a rodada não tem as duas vias de nenhuma junção.",
                "Capture as vias de pelo menos uma junção para auditar a somabilidade."));
        }

        return new AuditSection(
            SummabilityKey, "Regra de somabilidade das capturas", status, Array.AsReadOnly(items.ToArray()));
    }

    // A pair is summable when every point both ways share passes the rule; the first refusal decides, in the rule's own
    // condition order, so the reason names the outermost difference.
    private static SummabilityResult CheckSummability(WizardWay lower, WizardWay upper, RoundDocument round)
    {
        var points = lower.Measurements.Keys
            .Intersect(upper.Measurements.Keys, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (points.Length == 0)
        {
            return SummabilityResult.Refused(
                SumCondition.Round,
                "As duas vias não têm nenhum ponto de microfone em comum nesta rodada.");
        }

        foreach (string point in points)
        {
            SummabilityResult result = SummabilityRule.Check(
                Meta(lower.Measurements[point].Capture, round), Meta(upper.Measurements[point].Capture, round));
            if (!result.Allowed)
            {
                return result;
            }
        }

        return SummabilityResult.Permitted;
    }

    private static CaptureMeta Meta(CaptureDocument capture, RoundDocument round) =>
        new(capture.RoundId, round.ConfigVersionId, capture.SampleRateHz, capture.HasLoopbackReference,
            capture.IsMinimumPhase);

    private static string Describe(SumCondition? condition) => condition switch
    {
        SumCondition.Round => "rodada",
        SumCondition.ConfigVersion => "versão de configuração",
        SumCondition.SampleRate => "taxa de amostragem",
        SumCondition.Phase => "fase",
        _ => "condição desconhecida"
    };

    // ---------------------------------------------------------------------------------------------------------------
    // 2. The sum loss and the dip of each junction (Req. 13.7, 13.8, 24.2)
    // ---------------------------------------------------------------------------------------------------------------

    private static AuditSection JunctionLoss(Context context, int? shiftTicks)
    {
        var items = new List<AuditItem>();
        AuditStatus status = AuditStatus.Passed;

        foreach (string junction in Junctions)
        {
            if (!Covers(context, junction))
            {
                continue;
            }

            JunctionReport? report = Evaluate(context, junction, shiftTicks, out var refusal);
            string name = JunctionName(junction);
            if (report is null)
            {
                status = Worse(status, AuditStatus.NotEvaluated);
                items.Add(new AuditItem(
                    $"{junction}.loss", name + " — perda de soma",
                    SheetMetric.Unavailable(
                        $"{junction}.loss", "Perda de soma", "dB",
                        refusal?.Reason ?? "A junção não pôde ser relida a partir das capturas desta rodada.", refusal?.Code ?? "JUNCTION_UNREADABLE"),
                    refusal?.Reason ?? $"A junção {name} não foi avaliada: falta a captura de um ponto ou a cadeia declarada.",
                    refusal.HasValue ? PhaseAction : "Refaça as capturas da junção nos pontos p1–p9 e declare os filtros da via."));
                continue;
            }

            JunctionScore score = report.Score;
            string lossKey = $"{junction}.loss";
            bool catastrophic = score.WorstLossDb <= JunctionConstants.SumLossFloorDb + 1e-9;
            if (catastrophic)
            {
                status = Worse(status, AuditStatus.Warning);
            }

            items.Add(new AuditItem(
                lossKey, name + " — perda de soma",
                SheetMetric.Read(lossKey, "Perda de soma", "dB", score.WorstLossDb),
                $"Pior caso nas duas laterais e em todos os pontos, no cruzamento de " +
                $"{PtBr.Number(score.CrossingHz, 0)} Hz." +
                (catastrophic ? " A soma se cancela por completo: as duas vias chegam em oposição de fase." : string.Empty),
                catastrophic ? "Inverta a polaridade de uma das vias e refaça a leitura da junção." : null));

            string dipKey = $"{junction}.dip";
            bool dipFailed = double.IsFinite(score.MedianDipDb) && score.MedianDipDb < JunctionConstants.DipLimitDb;
            if (dipFailed)
            {
                status = Worse(status, AuditStatus.Failed);
            }

            items.Add(new AuditItem(
                dipKey, name + " — vale",
                double.IsFinite(score.MedianDipDb)
                    ? SheetMetric.Read(dipKey, "Vale", "dB", score.MedianDipDb)
                    : SheetMetric.Unavailable(
                        dipKey, "Vale", "dB", "O vale não pôde ser lido nesta junção.", "DIP_UNREADABLE"),
                double.IsFinite(score.MedianDipDb)
                    ? $"Vale mediano contra o limite de {PtBr.Number(JunctionConstants.DipLimitDb, 1)} dB."
                    : "O vale não pôde ser lido nesta junção.",
                dipFailed ? "Ajuste o atraso e o cruzamento da junção até o vale voltar acima do limite." : null));
        }

        if (items.Count == 0)
        {
            status = AuditStatus.NotEvaluated;
            items.Add(new AuditItem(
                "none", "Nenhuma junção",
                SheetMetric.Unavailable("none", "Nenhuma junção", null,
                    "A rodada não tem as capturas de nenhuma junção.", "NO_JUNCTION"),
                "Nenhuma junção pôde ser avaliada: a rodada não tem as duas vias de nenhuma delas.",
                "Capture as vias de pelo menos uma junção."));
        }

        return new AuditSection(JunctionLossKey, "Perda de soma e vale por junção", status, Array.AsReadOnly(items.ToArray()));
    }

    // The junction replayed from the sheet: the same evaluation the API's sheet view performs (Req. 21.10, 24.3). The bass
    // junction is read at the configured front shift relative to the sub; an upper junction at the smallest delay of its
    // upper way, which is the common factor the sheet view removes before evaluating.
    private static JunctionReport? Evaluate(
        Context context, string junction, int? shiftTicks, out (string Code, string Reason)? refusal)
    {
        (ChannelRole lowerRole, ChannelRole upperRole, JunctionClass band) = WizardChains.Roles(junction);
        refusal = PhaseRefusal(context, lowerRole, upperRole);
        if (refusal.HasValue)
        {
            return null;
        }

        if (lowerRole == ChannelRole.Subwoofer && context.Sub is null)
        {
            return null;
        }

        int common;
        try
        {
            if (band == JunctionClass.Bass)
            {
                if (shiftTicks is null)
                {
                    return null;
                }

                common = shiftTicks.Value;
            }
            else
            {
                int smallest = int.MaxValue;
                foreach (WizardWay way in context.Ways)
                {
                    if (way.Role == upperRole && context.Rows.TryGetValue(way.ChannelId, out DspSheetRow? row))
                    {
                        smallest = Math.Min(smallest, context.Profile.Grid.ToDelayTicks(row.DelayMs));
                    }
                }

                if (smallest == int.MaxValue)
                {
                    return null;
                }

                common = smallest;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }

        if (common < 0 || common > context.Profile.Grid.MaxDelayTicks)
        {
            return null;
        }

        var candidates = new JunctionCandidates(junction, JunctionName(junction), Array.Empty<CrossoverCandidate>());
        return WizardSheetEvaluation.Read(
            candidates, context.SheetRows, context.Ways, ListeningPresetEvaluator.DriverPoints, context.Profile, common);
    }

    private static (string Code, string Reason)? PhaseRefusal(Context context, ChannelRole lower, ChannelRole upper)
    {
        foreach (ChannelSetup channel in context.Project.Car.Channels)
        {
            if ((channel.Role != lower && channel.Role != upper) ||
                !context.Rows.TryGetValue(channel.ChannelId, out DspSheetRow? row))
            {
                continue;
            }

            if (row.RotationDegrees is > 0 && !context.Profile.CanProposeRotation &&
                WizardLevels.RotationReferenceOf(row.HighPass, row.LowPass, channel.Role) > 0)
            {
                return (UnverifiedRotationCode, $"A lei de rotação de fase do perfil não está verificada para '{row.ChannelId}'.");
            }

            if (row.AllPass is not null && !context.Profile.CanProposeAllPass)
            {
                return (UnverifiedAllPassCode, $"A lei de all-pass do perfil não está verificada para '{row.ChannelId}'.");
            }
        }

        return null;
    }

    private static bool Covers(Context context, string junction)
    {
        (ChannelRole lower, ChannelRole upper, _) = WizardChains.Roles(junction);
        foreach (ChannelRole role in new[] { lower, upper })
        {
            if (!context.Project.Car.Channels.Any(channel => channel.Role == role))
            {
                return false;
            }
        }

        if (lower == ChannelRole.Subwoofer && context.Sub is null)
        {
            return false;
        }

        return true;
    }

    private static string JunctionName(string junction) => junction switch
    {
        CrossoverPlanner.SubMidbass => "Subwoofer e midbass",
        CrossoverPlanner.MidbassMidrange => "Midbass e midrange",
        CrossoverPlanner.MidrangeTweeter => "Midrange e tweeter",
        _ => junction
    };

    // ---------------------------------------------------------------------------------------------------------------
    // 3. The polarity of each junction (Req. 10.14, 24.2)
    // ---------------------------------------------------------------------------------------------------------------

    private static AuditSection JunctionPolarity(Context context, int? shiftTicks)
    {
        var items = new List<AuditItem>();
        AuditStatus status = AuditStatus.Passed;

        foreach (string junction in Junctions)
        {
            if (!Covers(context, junction))
            {
                continue;
            }

            (ChannelRole lowerRole, ChannelRole upperRole, _) = WizardChains.Roles(junction);

            string name = JunctionName(junction);

            // Req. 10.14: the two sides of one way must dial the SAME polarity. A way whose left and right channels disagree
            // is a wiring defect the junction's own sum may still hide at one point, so the divergence is reported on its own
            // and never averaged away by reading only the first channel of the role.
            foreach (ChannelRole role in new[] { lowerRole, upperRole })
            {
                // The subwoofer is one channel for both sides: there is no L/R pair to compare.
                if (role == ChannelRole.Subwoofer)
                {
                    continue;
                }

                string sideKey = $"{junction}.polarity.{role.ToString().ToLowerInvariant()}";
                string sideLabel = $"{name} — polaridade de {RoleText(role)}";
                if (!TryInversions(context, role, out bool leftInvert, out bool rightInvert))
                {
                    status = Worse(status, AuditStatus.NotEvaluated);
                    items.Add(new AuditItem(
                        sideKey, sideLabel,
                        SheetMetric.Unavailable(sideKey, "Polaridade L e R", "graus",
                            "A via não tem as duas laterais na folha de configuração.", "NO_PAIR"),
                        $"A polaridade de {RoleText(role)} não pôde ser comparada entre as laterais.",
                        "Declare as duas laterais da via na folha de configuração."));
                    continue;
                }

                if (leftInvert == rightInvert)
                {
                    items.Add(new AuditItem(
                        sideKey, sideLabel,
                        SheetMetric.Read(sideKey, "Polaridade L e R", "graus", leftInvert ? 180.0 : 0.0),
                        $"As duas laterais de {RoleText(role)} usam a mesma polaridade, de " +
                        $"{(leftInvert ? "180" : "0")}°."));
                    continue;
                }

                status = Worse(status, AuditStatus.Failed);
                items.Add(new AuditItem(
                    sideKey, sideLabel,
                    SheetMetric.Read(sideKey, "Polaridade L e R", "graus", 180.0),
                    $"As laterais de {RoleText(role)} estão com polaridades opostas: " +
                    $"{(leftInvert ? "180" : "0")}° à esquerda e {(rightInvert ? "180" : "0")}° à direita.",
                    $"Inverta a polaridade de uma das laterais de {RoleText(role)} até as duas ficarem iguais."));
            }

            // The relative polarity the sheet DIALS between the two ways, XOR of each way's own inversion. A way whose sides
            // disagree is already reported above; here the left side stands for the way.
            bool lowerInvert = InvertOf(context, lowerRole);
            bool upperInvert = InvertOf(context, upperRole);
            double relative = lowerInvert == upperInvert ? 0.0 : 180.0;

            JunctionReport? report = Evaluate(context, junction, shiftTicks, out var refusal);
            if (report is null)
            {
                status = Worse(status, AuditStatus.NotEvaluated);
                items.Add(new AuditItem(
                    $"{junction}.polarity", name + " — polaridade",
                    SheetMetric.Unavailable($"{junction}.polarity", "Polaridade relativa", "graus",
                        refusal?.Reason ?? "A junção não pôde ser relida, então a polaridade não foi conferida.", refusal?.Code ?? "JUNCTION_UNREADABLE"),
                    refusal?.Reason ?? $"A polaridade relativa ajustada é de {PtBr.Number(relative, 0)}°, mas a junção não pôde ser lida.",
                    refusal.HasValue ? PhaseAction : "Refaça as capturas da junção para conferir a polaridade."));
                continue;
            }

            // A junction whose sum cancels is the signature of a wrongly inverted way (Req. 10.14): the engine never takes
            // a relative polarity from anywhere but the sum, and the sum here says the two ways oppose each other.
            bool cancels = report.Score.WorstLossDb <= JunctionConstants.SumLossFloorDb + 1e-9;
            if (cancels)
            {
                status = Worse(status, AuditStatus.Failed);
            }

            items.Add(new AuditItem(
                $"{junction}.polarity", name + " — polaridade",
                SheetMetric.Read($"{junction}.polarity", "Polaridade relativa", "graus", relative),
                cancels
                    ? "A soma da junção se cancela: as duas vias chegam em oposição de fase."
                    : $"As duas vias somam em fase na junção, com {PtBr.Number(relative, 0)}° entre as polaridades ajustadas.",
                cancels ? "Inverta a polaridade de uma das vias e refaça a leitura da junção." : null));
        }

        if (items.Count == 0)
        {
            status = AuditStatus.NotEvaluated;
            items.Add(new AuditItem(
                "none", "Nenhuma junção",
                SheetMetric.Unavailable("none", "Nenhuma junção", null,
                    "A rodada não tem as capturas de nenhuma junção.", "NO_JUNCTION"),
                "Nenhuma polaridade de junção pôde ser conferida.",
                "Capture as vias de pelo menos uma junção."));
        }

        return new AuditSection(
            JunctionPolarityKey, "Polaridade por junção", status, Array.AsReadOnly(items.ToArray()));
    }

    private static bool InvertOf(Context context, ChannelRole role)
    {
        foreach (ChannelSetup channel in context.Project.Car.Channels)
        {
            if (channel.Role == role && channel.Side != ChannelSide.Right &&
                context.Rows.TryGetValue(channel.ChannelId, out DspSheetRow? row))
            {
                return row.Invert;
            }
        }

        return false;
    }

    // Both sides' inversions of one way, read by side. False when the way does not have both sides in the sheet, so the
    // caller reports the missing reading instead of comparing one side with itself.
    private static bool TryInversions(Context context, ChannelRole role, out bool left, out bool right)
    {
        left = false;
        right = false;
        if (role == ChannelRole.Subwoofer)
        {
            // The subwoofer is one channel for both sides: there is no L/R pair to compare.
            return false;
        }

        ChannelSetup? leftChannel = context.Project.Car.Channels
            .FirstOrDefault(channel => channel.Role == role && channel.Side == ChannelSide.Left);
        ChannelSetup? rightChannel = context.Project.Car.Channels
            .FirstOrDefault(channel => channel.Role == role && channel.Side == ChannelSide.Right);
        if (leftChannel is null || rightChannel is null ||
            !context.Rows.TryGetValue(leftChannel.ChannelId, out DspSheetRow? leftRow) ||
            !context.Rows.TryGetValue(rightChannel.ChannelId, out DspSheetRow? rightRow))
        {
            return false;
        }

        left = leftRow.Invert;
        right = rightRow.Invert;
        return true;
    }

    // A role as the user reads it, in Portuguese.
    private static string RoleText(ChannelRole role) => role switch
    {
        ChannelRole.Subwoofer => "subwoofer",
        ChannelRole.Midbass => "midbass",
        ChannelRole.Midrange => "midrange",
        ChannelRole.Tweeter => "tweeter",
        _ => "traseiro"
    };

    // ---------------------------------------------------------------------------------------------------------------
    // 4. The subwoofer's cycle skip (Req. 14.5, 24.2)
    // ---------------------------------------------------------------------------------------------------------------

    private static AuditSection CycleSkip(Context context, int? shiftTicks)
    {
        if (context.Sub is null || context.Planner is null || shiftTicks is null ||
            context.Planner.BassLeft.Points.Count == 0 || context.Planner.BassRight.Points.Count == 0)
        {
            return Unavailable(
                CycleSkipKey, "Salto de ciclo do subwoofer", "Salto de ciclo", "ms",
                "A rodada não tem o subwoofer e os dois midbasses para comparar o atraso.", "NO_BASS_JUNCTION",
                "A junção do grave não pôde ser montada a partir das capturas desta rodada.",
                "Capture o subwoofer e os dois midbasses nos pontos p1–p9.");
        }

        SubSolveRequest? request = BassRequest(context, shiftTicks.Value);
        JunctionReport? configured = Evaluate(context, CrossoverPlanner.SubMidbass, shiftTicks, out var refusal);
        if (request is null || configured is null)
        {
            return Unavailable(
                CycleSkipKey, "Salto de ciclo do subwoofer", "Salto de ciclo", "ms",
                refusal?.Reason ?? "A configuração atual não pôde ser lida na junção do grave.", refusal?.Code ?? "JUNCTION_UNREADABLE",
                refusal?.Reason ?? "A junção do grave não pôde ser relida a partir da folha de configuração.",
                refusal.HasValue ? PhaseAction : "Confira os filtros e os atrasos da via do grave na folha.");
        }

        SubSolveResult solved = SubIntegrationSolver.Solve(request);
        if (solved.Top.Count == 0)
        {
            return Unavailable(
                CycleSkipKey, "Salto de ciclo do subwoofer", "Salto de ciclo", "ms",
                "O solucionador não entregou nenhum candidato para a junção do grave.", "NO_BASS_CANDIDATE",
                "Nenhum candidato viável foi encontrado para a junção do grave.",
                "Confira o teto de delay e os filtros da via.");
        }

        // The leader is the best candidate of the SAME polarity as the sheet. Two configurations of OPPOSITE polarity are
        // not one cycle apart: their sums differ by 180°, and a delay closing a whole period between them compares two
        // different junctions. Comparing against the overall best would either label a car that is not the one dialled or
        // throw the check away whenever the solver's winner happens to be inverted — so the leader is picked inside the
        // sheet's own polarity, and only a solver that delivered nothing there leaves the section unavailable.
        bool configuredInvert = SubInvertOf(context);
        SubCandidate? leader = null;
        foreach (SubCandidate candidate in solved.Top)
        {
            if (candidate.SubInvert == configuredInvert)
            {
                leader = candidate;
                break;
            }
        }

        if (leader is null)
        {
            string polarity = $"O solucionador não entregou nenhum candidato com a polaridade da folha " +
                              $"({PtBr.Number(configuredInvert ? 180 : 0, 0)}°): o salto de ciclo só é comparável entre " +
                              "configurações de mesma polaridade.";
            return new AuditSection(
                CycleSkipKey, "Salto de ciclo do subwoofer", AuditStatus.NotEvaluated,
                Array.AsReadOnly(new[]
                {
                    new AuditItem(
                        "sub.cycleSkip", "Subwoofer — salto de ciclo",
                        SheetMetric.Unavailable("sub.cycleSkip", "Diferença para o melhor candidato", "ms", polarity,
                            "POLARITY_MISMATCH"),
                        polarity,
                        "Refaça a captura com a polaridade que a folha declara.")
                }));
        }

        if (!double.IsFinite(leader.CrossingHz) || leader.CrossingHz <= 0.0)
        {
            return Unavailable(
                CycleSkipKey, "Salto de ciclo do subwoofer", "Salto de ciclo", "ms",
                "O candidato líder não tem cruzamento acústico medido.", "NO_LEADER_CROSSING",
                "Sem a frequência de cruzamento do líder não há período para comparar os atrasos.",
                "Confira a sobreposição entre subwoofer e midbasses.");
        }

        double configuredMs = context.Profile.Grid.DelayMs(shiftTicks.Value);
        double deltaMs = configuredMs - leader.FrontShiftMs;

        // The cycle is counted in the LEADER's own measured crossing — the candidate the label is stated against — never in
        // the configured junction's. The two cross at different frequencies, and dividing the same delay by the configured
        // one's period labels a car that is not the one being compared.
        double crossingHz = leader.CrossingHz;
        CycleSkip skip = SubIntegrationSolver.LabelCycleSkipAt(deltaMs, crossingHz);

        return new AuditSection(
            CycleSkipKey, "Salto de ciclo do subwoofer",
            skip.IsCycleSkip ? AuditStatus.Failed : AuditStatus.Passed,
            Array.AsReadOnly(new[]
            {
                new AuditItem(
                    "sub.cycleSkip", "Subwoofer — salto de ciclo",
                    SheetMetric.Read("sub.cycleSkip", "Diferença para o melhor candidato", "ms", deltaMs),
                    skip.IsCycleSkip
                        ? $"{skip.Message} O atraso ajustado é de {PtBr.Number(configuredMs, 2)} ms e o melhor " +
                          $"candidato pede {PtBr.Number(leader.FrontShiftMs, 2)} ms, no cruzamento de " +
                          $"{PtBr.Number(crossingHz, 0)} Hz."
                        : $"O atraso ajustado difere do melhor candidato em {PtBr.Number(deltaMs, 2)} ms, fora de um " +
                          $"salto de ciclo inteiro, no cruzamento de {PtBr.Number(crossingHz, 0)} Hz.",
                    skip.IsCycleSkip
                        ? $"Mude o atraso da frente em {PtBr.Number(-deltaMs, 2)} ms e confirme a escuta antes de aplicar."
                        : null)
            }));
    }

    // The polarity the SHEET dials on the subwoofer, so the cycle skip is only stated between two configurations of the
    // same polarity. A row that is missing reads as non-inverted, which is the sheet's own default.
    private static bool SubInvertOf(Context context) =>
        context.Sub is { } sub && context.Rows.TryGetValue(sub.ChannelId, out DspSheetRow? row) && row.Invert;

    private static SubSolveRequest? BassRequest(Context context, int shiftTicks)
    {
        PlannerInputs planner = context.Planner!;
        if (context.Sub is not { } sub || !context.Rows.TryGetValue(sub.ChannelId, out DspSheetRow? subRow))
        {
            return null;
        }

        DspSheetRow? leftRow = RowOf(context, ChannelRole.Midbass, ChannelSide.Left);
        DspSheetRow? rightRow = RowOf(context, ChannelRole.Midbass, ChannelSide.Right);
        if (leftRow is null || rightRow is null)
        {
            return null;
        }

        // The front block's INTERNAL spread, exactly as the sheet evaluation reads it: the largest front delay less the
        // common shift the junction is read at. The solver's own search then spends from the device's ceiling on top of
        // that spread, so the sheet the user dialled is what the candidate is compared with.
        int largestFront = 0;
        try
        {
            foreach (WizardWay way in context.Ways)
            {
                if (way.Role is ChannelRole.Subwoofer or ChannelRole.Rear ||
                    !context.Rows.TryGetValue(way.ChannelId, out DspSheetRow? row))
                {
                    continue;
                }

                largestFront = Math.Max(largestFront, context.Profile.Grid.ToDelayTicks(row.DelayMs));
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }

        var filters = new SubFilters(
            SubHighPass: subRow.HighPass,
            SubLowPass: subRow.LowPass,
            MidbassHighPass: leftRow.HighPass,
            MidbassLowPass: leftRow.LowPass,
            SubLevelHighDb: context.Profile.Grid.Gain.MaxDb);

        // The chain the SHEET dials on each midbass, not the round's raw v0: the sheet's own filters and the sheet's own
        // internal delay relative to the sub. The solver adds its common shift on top of each side's own delay, so handing
        // it the round's delays would compare the Salto_de_Ciclo against a chain nobody dialled — the sheet's offsets are
        // what the user reads, and the audit must not disagree with the sheet view about the same car (Req. 24.3).
        //
        // The base the internal delay is measured from is the sub PLUS the shift the junction is read at, because the solver
        // simulates each midbass at `shift + SideDelayMs`: measuring from the sub alone would count the shift twice, and a
        // sheet with the sub at 0,00 ms and the midbasses at 1,50/2,00 ms read at a 1,50 ms shift would be scored at
        // 3,00/3,50 ms — a car nobody dialled.
        DeviceGrid grid = context.Profile.Grid;
        int subTicks = grid.ToDelayTicks(subRow.DelayMs);
        int frontBaseTicks = subTicks + shiftTicks;
        JunctionSide left = SheetSide(planner.BassLeft, leftRow, frontBaseTicks, grid);
        JunctionSide right = SheetSide(planner.BassRight, rightRow, frontBaseTicks, grid);
        if (left.Points.Count == 0 || right.Points.Count == 0)
        {
            return null;
        }

        return new SubSolveRequest(
            Left: left,
            Right: right,
            Filters: filters,
            Profile: context.Profile,
            Front: new FrontBlock(context.Profile.Grid.DelayMs(Math.Max(0, largestFront - frontBaseTicks))),
            JunctionClass: JunctionClass.Bass,

            // Two candidates, not one: the cycle skip is only stated against a leader of the SHEET's own polarity, and the
            // solver's single best is often the inverted one. Asking for one would leave the section unavailable on a car
            // whose delay is perfectly comparable — the check would be thrown away by the polarity of the winner.
            TopN: 2);
    }

    // One midbass side as the sheet dials it: the planner's own plants (the captures are the round's) with the sheet's
    // filters and the sheet's internal delay relative to the base the solver measures from — the sub plus the junction's
    // shift — quantized on the device's grid and clamped at zero. A sheet whose midbass arrives before that base has no
    // negative delay to dial, and the solver's own search covers the rest.
    private static JunctionSide SheetSide(JunctionSide plannerSide, DspSheetRow row, int frontBaseTicks, DeviceGrid grid)
    {
        int internalTicks = Math.Max(0, grid.ToDelayTicks(row.DelayMs) - frontBaseTicks);
        return plannerSide with
        {
            SideDelayMs = grid.DelayMs(internalTicks),
            Filters = new MidbassFilters(row.HighPass, row.LowPass)
        };
    }

    private static DspSheetRow? RowOf(Context context, ChannelRole role, ChannelSide side)
    {
        foreach (ChannelSetup channel in context.Project.Car.Channels)
        {
            if (channel.Role == role && channel.Side == side &&
                context.Rows.TryGetValue(channel.ChannelId, out DspSheetRow? row))
            {
                return row;
            }
        }

        return null;
    }

    // The front's shift relative to the sub, in device ticks, as the sheet dials it: the smallest front delay less the
    // subwoofer's own delay.
    private static int? ConfiguredShiftTicks(
        DeviceProfile profile,
        IReadOnlyList<WizardWay> ways,
        IReadOnlyDictionary<string, DspSheetRow> rows,
        WizardWay? sub)
    {
        if (sub is null || !rows.TryGetValue(sub.ChannelId, out DspSheetRow? subRow))
        {
            return null;
        }

        int subTicks;
        try
        {
            subTicks = profile.Grid.ToDelayTicks(subRow.DelayMs);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }

        int frontMin = int.MaxValue;
        foreach (WizardWay way in ways)
        {
            if (way.Role is ChannelRole.Subwoofer or ChannelRole.Rear)
            {
                continue;
            }

            if (!rows.TryGetValue(way.ChannelId, out DspSheetRow? row))
            {
                continue;
            }

            try
            {
                frontMin = Math.Min(frontMin, profile.Grid.ToDelayTicks(row.DelayMs));
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        if (frontMin == int.MaxValue)
        {
            frontMin = subTicks;
        }

        return Math.Max(0, frontMin - subTicks);
    }

    private static AuditSection Unavailable(
        string sectionKey,
        string title,
        string label,
        string? unit,
        string reason,
        string code,
        string detail,
        string action) =>
        new(sectionKey, title, AuditStatus.NotEvaluated, Array.AsReadOnly(new[]
        {
            new AuditItem("none", label, SheetMetric.Unavailable("none", label, unit, reason, code), detail, action)
        }));

    // The midbass's own deficit in the 130–250 Hz band, read from the same filtered response the planner's rule reads:
    // the worst third-octave band's median below the levelled target, in dB. Null when the band could not be compared.
    private static double? MidbassDeficitDb(PlannerInputs planner, DeviceProfile profile, DspSheetRow row)
    {
        if (row.HighPass is null)
        {
            return null;
        }

        FilterSetting? lowPass = row.LowPass is { } requested && profile.Grid.CheckFilter(requested).IsAccepted
            ? profile.Grid.CheckFilter(requested).Value
            : null;
        IReadOnlyList<double?>? response = FilteredMidbass(planner, profile, row.HighPass, lowPass);
        if (response is null)
        {
            return null;
        }

        IReadOnlyList<double> grid = planner.BassLeft.Points.Count > 0
            ? planner.BassLeft.Points[0].Midbass.Spectrum.FrequenciesHz
            : JunctionReader.GridOf(JunctionClass.Bass);

        // The levelled reference: the response's own plateau over the passband above the band, so a uniformly loud or
        // quiet car is not read as a cut (the same rule the planner's warning uses).
        var whole = new List<double>();
        for (int i = 0; i < grid.Count && i < response.Count; i++)
        {
            if (response[i] is { } db && double.IsFinite(db))
            {
                whole.Add(db);
            }
        }

        if (whole.Count == 0)
        {
            return null;
        }

        var sorted = whole.ToArray();
        Array.Sort(sorted);
        double plateau = sorted[(int)Math.Min(sorted.Length - 1, Math.Floor(sorted.Length * 0.9))];

        double worst = 0.0;
        bool compared = false;
        foreach ((double low, double high) in ThirdOctaveBands(
                     TrunkBassDiagnosis.MidbassCutBand.Lo, TrunkBassDiagnosis.MidbassCutBand.Hi))
        {
            var deviations = new List<double>();
            for (int i = 0; i < grid.Count && i < response.Count; i++)
            {
                if (grid[i] < low || grid[i] > high || response[i] is not { } db || !double.IsFinite(db))
                {
                    continue;
                }

                deviations.Add(db - plateau);
            }

            if (deviations.Count == 0)
            {
                continue;
            }

            compared = true;
            double median = Median(deviations);
            if (median < worst)
            {
                worst = median;
            }
        }

        return compared ? worst : null;
    }

    // The midbass filtered by the sheet's chain, as the spatial median across the points of both sides, on the bass grid.
    private static IReadOnlyList<double?>? FilteredMidbass(
        PlannerInputs planner, DeviceProfile profile, FilterSetting highPass, FilterSetting? lowPass)
    {
        IReadOnlyList<double> grid = planner.BassLeft.Points.Count > 0
            ? planner.BassLeft.Points[0].Midbass.Spectrum.FrequenciesHz
            : JunctionReader.GridOf(JunctionClass.Bass);
        var perBin = new List<double>[grid.Count];
        for (int i = 0; i < perBin.Length; i++)
        {
            perBin[i] = [];
        }

        var chain = new ChannelChain(HighPass: highPass, LowPass: lowPass);
        bool any = false;
        foreach (JunctionSide side in new[] { planner.BassLeft, planner.BassRight })
        {
            foreach (JunctionPoint point in side.Points)
            {
                PointSpectrum filtered = WizardChains.Simulate(point.Midbass.Spectrum, chain, profile);
                for (int i = 0; i < grid.Count && i < filtered.Count; i++)
                {
                    if (filtered[i].MagnitudeDb is { } db && double.IsFinite(db))
                    {
                        perBin[i].Add(db);
                        any = true;
                    }
                }
            }
        }

        if (!any)
        {
            return null;
        }

        var response = new double?[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            response[i] = perBin[i].Count > 0 ? Median(perBin[i]) : null;
        }

        return Array.AsReadOnly(response);
    }

    // The third-octave bands the cut is read on: a ladder of centres a third of an octave apart from the band's bottom,
    // plus one closing band centred on its top edge — the same ladder the planner's warning uses (Req. 15.9).
    private static IEnumerable<(double Low, double High)> ThirdOctaveBands(double lowHz, double highHz)
    {
        if (!(highHz > lowHz) || !(lowHz > 0.0))
        {
            yield break;
        }

        double ratio = Math.Pow(2.0, 1.0 / 3.0);
        double sixth = Math.Pow(2.0, 1.0 / 6.0);
        double center = lowHz;
        int guard = 0;
        while (center < highHz - 1e-9 && guard++ < 64)
        {
            double low = Math.Max(center / sixth, lowHz);
            double high = center * sixth;
            if (high > low)
            {
                yield return (low, high);
            }

            center *= ratio;
        }

        double closingLow = highHz / sixth;
        if (closingLow < highHz)
        {
            yield return (closingLow, highHz * sixth);
        }
    }

    private static double Median(List<double> values)
    {
        var sorted = values.ToArray();
        Array.Sort(sorted);
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2.0;
    }

    // Two crossover edges are the same when both are absent, or when both are present with the same family, slope and
    // corner. A side with a filter against a side with none is a divergence, never a match (Req. 15.5).
    private static bool SameFilter(FilterSetting? left, FilterSetting? right) => (left, right) switch
    {
        (null, null) => true,
        (null, _) or (_, null) => false,
        _ => left!.Family == right!.Family &&
             left.SlopeDbPerOctave == right.SlopeDbPerOctave &&
             Math.Abs(left.FrequencyHz - right.FrequencyHz) < 1e-9
    };

    // A filter as the report writes it, in Portuguese: "Butterworth 24 dB/oct a 80 Hz", or "sem filtro".
    private static string FilterText(FilterSetting? filter) => filter is null
        ? "sem filtro"
        : $"{FilterFamilies.Display(filter.Family)} {filter.SlopeDbPerOctave.ToString(CultureInfo.InvariantCulture)} " +
          $"dB/oct a {PtBr.Number(filter.FrequencyHz, 0)} Hz";

    // ---------------------------------------------------------------------------------------------------------------
    // 5. The left/right symmetry of the crossovers (Req. 15.6, 24.2)
    // ---------------------------------------------------------------------------------------------------------------

    private static AuditSection Symmetry(Context context)
    {
        var items = new List<AuditItem>();
        AuditStatus status = AuditStatus.Passed;
        IReadOnlyList<RoleArrivals> arrivals = context.Planner?.Arrivals ?? Array.Empty<RoleArrivals>();

        foreach (ChannelRole role in new[] { ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter })
        {
            ChannelSetup? left = context.Project.Car.Channels
                .FirstOrDefault(channel => channel.Role == role && channel.Side == ChannelSide.Left);
            ChannelSetup? right = context.Project.Car.Channels
                .FirstOrDefault(channel => channel.Role == role && channel.Side == ChannelSide.Right);
            if (left is null || right is null ||
                !context.Rows.TryGetValue(left.ChannelId, out DspSheetRow? leftRow) ||
                !context.Rows.TryGetValue(right.ChannelId, out DspSheetRow? rightRow))
            {
                continue;
            }

            string key = $"lr.{role.ToString().ToLowerInvariant()}";
            string label = $"{left.DisplayName} e {right.DisplayName}";

            // Req. 15.5: the two sides of one way must dial the SAME crossover. A pair whose high-pass or low-pass differs
            // in family, slope or corner is not a symmetric crossover, whatever the delays say — and a side with a filter
            // against a side with none is the same defect.
            string crossoverKey = key + ".crossover";
            int divergences = (SameFilter(leftRow.HighPass, rightRow.HighPass) ? 0 : 1) +
                              (SameFilter(leftRow.LowPass, rightRow.LowPass) ? 0 : 1);
            if (divergences > 0)
            {
                status = Worse(status, AuditStatus.Failed);
                items.Add(new AuditItem(
                    crossoverKey, label + " — crossover",
                    SheetMetric.Read(crossoverKey, "Divergências de crossover", "divergências", divergences),
                    $"Passa-altas: {FilterText(leftRow.HighPass)} à esquerda e {FilterText(rightRow.HighPass)} à direita. " +
                    $"Passa-baixas: {FilterText(leftRow.LowPass)} à esquerda e {FilterText(rightRow.LowPass)} à direita.",
                    "Dialle o mesmo crossover nas duas laterais da via: mesma família, mesma inclinação e mesma frequência."));
            }
            else
            {
                items.Add(new AuditItem(
                    crossoverKey, label + " — crossover",
                    SheetMetric.Read(crossoverKey, "Divergências de crossover", "divergências", 0.0),
                    $"As duas laterais usam o mesmo crossover: passa-altas {FilterText(leftRow.HighPass)} e passa-baixas " +
                    $"{FilterText(leftRow.LowPass)}."));
            }

            (double leftArrival, double rightArrival) = CrossoverPlanner.MedianArrivals(arrivals, role);
            if (!double.IsFinite(leftArrival) || !double.IsFinite(rightArrival))
            {
                status = Worse(status, AuditStatus.NotEvaluated);
                items.Add(new AuditItem(
                    key, label,
                    SheetMetric.Unavailable(key, "Diferença L−R", "ms",
                        "As chegadas medidas não permitem conferir a simetria desta via.", "ARRIVALS_UNAVAILABLE"),
                    "A chegada em p1, p5 e p9 não pôde ser lida para as duas laterais desta via.",
                    "Capture as duas laterais da via em p1, p5 e p9."));
                continue;
            }

            int dialledTicks;
            try
            {
                dialledTicks = context.Profile.Grid.ToDelayTicks(leftRow.DelayMs) -
                               context.Profile.Grid.ToDelayTicks(rightRow.DelayMs);
            }
            catch (ArgumentOutOfRangeException)
            {
                status = Worse(status, AuditStatus.NotEvaluated);
                items.Add(new AuditItem(
                    key, label,
                    SheetMetric.Unavailable(key, "Diferença L−R", "ms",
                        "Um dos atrasos da via não é um número finito.", "DELAY_NOT_FINITE"),
                    "O atraso de uma das laterais não pôde ser lido.",
                    "Corrija o atraso das laterais na folha de configuração."));
                continue;
            }

            int targetTicks = CrossoverPlanner.LeftRightDifferenceTicks(leftArrival, rightArrival, context.Profile.Grid);
            double dialledMs = context.Profile.Grid.DelayMs(dialledTicks);
            double targetMs = context.Profile.Grid.DelayMs(targetTicks);
            double deviationMs = dialledMs - targetMs;
            bool failed = Math.Abs(deviationMs) > JunctionConstants.LrOffsetToleranceMs + 1e-9;
            if (failed)
            {
                status = Worse(status, AuditStatus.Failed);
            }

            items.Add(new AuditItem(
                key, label,
                SheetMetric.Read(key, "Diferença L−R ajustada", "ms", dialledMs),
                $"A regra pede delay_L − delay_R = −(chegada_L − chegada_R) = {PtBr.Number(targetMs, 2)} ms, com " +
                $"tolerância de {PtBr.Number(JunctionConstants.LrOffsetToleranceMs, 2)} ms; a folha ajusta " +
                $"{PtBr.Number(dialledMs, 2)} ms, uma diferença de {PtBr.Number(deviationMs, 2)} ms.",
                failed
                    ? $"Ajuste o atraso da lateral até a diferença L−R ficar em {PtBr.Number(targetMs, 2)} ms."
                    : null));
        }

        if (items.Count == 0)
        {
            return Unavailable(
                SymmetryKey, "Simetria esquerda/direita", "Diferença L−R", "ms",
                "O carro não tem as duas laterais de nenhuma via para comparar.", "NO_PAIR",
                "Nenhuma via tem as duas laterais na folha de configuração.",
                "Declare as duas laterais das vias do carro na folha.");
        }

        return new AuditSection(SymmetryKey, "Simetria esquerda/direita", status, Array.AsReadOnly(items.ToArray()));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 6. The delays against the device's ceiling (Req. 2.5, 24.2)
    // ---------------------------------------------------------------------------------------------------------------

    private static AuditSection DelayCeiling(DeviceProfile profile, IReadOnlyDictionary<string, DspSheetRow> rows)
    {
        var items = new List<AuditItem>();
        AuditStatus status = AuditStatus.Passed;
        DeviceGrid grid = profile.Grid;

        foreach (DspSheetRow row in rows.Values.OrderBy(row => row.ChannelId, StringComparer.Ordinal))
        {
            string key = $"delay.{row.ChannelId}";
            int ticks;
            try
            {
                ticks = grid.ToDelayTicks(row.DelayMs);
            }
            catch (ArgumentOutOfRangeException)
            {
                status = Worse(status, AuditStatus.Failed);
                items.Add(new AuditItem(
                    key, row.ChannelName,
                    SheetMetric.Unavailable(key, "Atraso", "ms",
                        "O atraso não é um número finito de milissegundos.", "DELAY_NOT_FINITE"),
                    $"O atraso de {row.ChannelName} não é um número finito.",
                    "Corrija o atraso do canal na folha de configuração."));
                continue;
            }

            GridResult<int> check = grid.CheckDelayTicks(ticks, row.ChannelId);
            if (!check.IsAccepted)
            {
                status = Worse(status, AuditStatus.Failed);
                items.Add(new AuditItem(
                    key, row.ChannelName,
                    SheetMetric.Read(key, "Atraso", "ms", grid.DelayMs(ticks)),
                    check.Message ?? "O atraso está fora da grade do perfil.",
                    "Reduza o atraso do canal para caber no teto do perfil."));
                continue;
            }

            items.Add(new AuditItem(
                key, row.ChannelName,
                SheetMetric.Read(key, "Atraso", "ms", row.DelayMs),
                $"Dentro do teto de {PtBr.Number(grid.MaxDelayMs, 2)} ms, no passo de " +
                $"{PtBr.Number(grid.DelayStepMs, 2)} ms."));
        }

        if (items.Count == 0)
        {
            return Unavailable(
                DelayCeilingKey, "Delays no teto do perfil", "Atraso", "ms",
                "A folha de configuração não tem nenhum canal.", "NO_CHANNEL",
                "Nenhum atraso pôde ser conferido.",
                "Declare os canais do carro na folha de configuração.");
        }

        return new AuditSection(DelayCeilingKey, "Delays no teto do perfil", status, Array.AsReadOnly(items.ToArray()));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 7. The rear fill invading the stage (Req. 17.2, 17.4, 24.2)
    // ---------------------------------------------------------------------------------------------------------------

    private static AuditSection RearStage(
        ProjectDocument project, IReadOnlyList<WizardWay> ways, IReadOnlyDictionary<string, DspSheetRow> rows)
    {
        var rearChannels = project.Car.Channels.Where(channel => channel.Role == ChannelRole.Rear).ToArray();
        if (rearChannels.Length == 0)
        {
            return new AuditSection(
                RearStageKey, "Traseiros no palco", AuditStatus.Passed,
                Array.AsReadOnly(new[]
                {
                    new AuditItem(
                        "none", "Sem canal traseiro",
                        SheetMetric.Read("none", "Canais traseiros", null, 0.0),
                        "O carro não tem canal de preenchimento traseiro: nada a conferir.")
                }));
        }

        var items = new List<AuditItem>();
        AuditStatus status = AuditStatus.Passed;
        var options = new RearFillOptions();

        // The front's aligned arrival at p5, exactly as the rear planner reads it: the earliest (arrival + delay).
        double frontArrival = double.PositiveInfinity;
        foreach (WizardWay way in ways)
        {
            if (way.Role is ChannelRole.Subwoofer or ChannelRole.Rear ||
                !rows.TryGetValue(way.ChannelId, out DspSheetRow? row) ||
                !way.Measurements.TryGetValue("p5", out WizardMeasurement? measurement))
            {
                continue;
            }

            double arrival = measurement.ArrivalMs + row.DelayMs;
            if (double.IsFinite(arrival))
            {
                frontArrival = Math.Min(frontArrival, arrival);
            }
        }

        foreach (ChannelSetup channel in rearChannels.OrderBy(channel => channel.ChannelId, StringComparer.Ordinal))
        {
            if (!rows.TryGetValue(channel.ChannelId, out DspSheetRow? row))
            {
                continue;
            }

            string key = $"rear.{channel.ChannelId}";
            WizardWay? way = ways.FirstOrDefault(
                candidate => string.Equals(candidate.ChannelId, channel.ChannelId, StringComparison.Ordinal));
            if (way is null || !way.Measurements.TryGetValue("p5", out WizardMeasurement? measurement) ||
                !double.IsFinite(frontArrival))
            {
                status = Worse(status, AuditStatus.NotEvaluated);
                items.Add(new AuditItem(
                    key, channel.DisplayName,
                    SheetMetric.Unavailable(key, "Deslocamento efetivo", "ms",
                        "A chegada em p5 não pôde ser lida para o traseiro ou para a frente.", "ARRIVAL_UNAVAILABLE"),
                    "O deslocamento efetivo do traseiro não pôde ser conferido.",
                    "Capture o traseiro e a frente em p5."));
                continue;
            }

            double effectiveOffsetMs = measurement.ArrivalMs + row.DelayMs - frontArrival;

            // Req. 17.4: the rear invades the stage when it arrives less than 10 ms after the front, OR when it plays above
            // the fill's own ceiling of −10 dB. The ceiling is RELATIVE to the front, and the sheet's gain is the absolute
            // one the device dials, so the comparison is against the front's own reference level.
            double frontLevel = double.NegativeInfinity;
            foreach (WizardWay frontWay in ways)
            {
                if (frontWay.Role is ChannelRole.Subwoofer or ChannelRole.Rear ||
                    !rows.TryGetValue(frontWay.ChannelId, out DspSheetRow? frontRow))
                {
                    continue;
                }

                frontLevel = Math.Max(frontLevel, frontRow.GainDb);
            }

            double relativeGainDb = double.IsFinite(frontLevel) ? row.GainDb - frontLevel : double.NaN;
            bool late = effectiveOffsetMs < options.StageInvasionMs - 1e-9;
            bool loud = double.IsFinite(relativeGainDb) && relativeGainDb > RearFillOptions.MaxGainDb + 1e-9;
            if (late || loud)
            {
                status = Worse(status, AuditStatus.Warning);
            }

            items.Add(new AuditItem(
                key, channel.DisplayName,
                SheetMetric.Read(key, "Deslocamento efetivo", "ms", effectiveOffsetMs),
                $"Chega {PtBr.Number(effectiveOffsetMs, 2)} ms depois da frente, com {PtBr.Number(relativeGainDb, 1)} dB " +
                $"em relação a ela. O preenchimento precisa chegar pelo menos " +
                $"{PtBr.Number(options.StageInvasionMs, 0)} ms depois e ficar no máximo em " +
                $"{PtBr.Number(RearFillOptions.MaxGainDb, 0)} dB.",
                late || loud ? RearFillPlanner.InvadesStageMessage : null));
        }

        if (items.Count == 0)
        {
            return Unavailable(
                RearStageKey, "Traseiros no palco", "Deslocamento efetivo", "ms",
                "Nenhum traseiro pôde ser conferido.", "NOT_VERIFIED",
                "Nenhum canal traseiro pôde ser conferido.",
                "Declare e capture os canais traseiros.");
        }

        return new AuditSection(RearStageKey, "Traseiros no palco", status, Array.AsReadOnly(items.ToArray()));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 8. The excessive cut of the midbass between 130 and 250 Hz (Req. 15.9, 19.9, 24.2)
    // ---------------------------------------------------------------------------------------------------------------

    private static AuditSection MidbassCut(
        ProjectDocument project, DeviceProfile profile, PlannerInputs? planner,
        IReadOnlyDictionary<string, DspSheetRow> rows)
    {
        if (planner is null)
        {
            return Unavailable(
                MidbassCutKey, "Corte do midbass entre 130 e 250 Hz", "Corte em 130–250 Hz", "dB",
                "A rodada não tem o subwoofer e os midbasses para ler a banda de 130–250 Hz.", "NO_BASS_JUNCTION",
                "A banda de 130–250 Hz não pôde ser lida sem a junção do grave.",
                "Capture o subwoofer e os dois midbasses.");
        }

        var midbasses = project.Car.Channels
            .Where(channel => channel.Role == ChannelRole.Midbass)
            .OrderBy(channel => channel.ChannelId, StringComparer.Ordinal)
            .Select(channel => rows.TryGetValue(channel.ChannelId, out DspSheetRow? row)
                ? (Channel: channel, Row: row)
                : (Channel: channel, Row: (DspSheetRow?)null))
            .Where(pair => pair.Row is not null)
            .ToArray();
        if (midbasses.Length == 0)
        {
            return Unavailable(
                MidbassCutKey, "Corte do midbass entre 130 e 250 Hz", "Corte em 130–250 Hz", "dB",
                "A folha de configuração não tem canal de midbass.", "NO_MIDBASS",
                "Nenhum midbass pôde ser conferido.",
                "Declare o midbass na folha de configuração.");
        }

        var items = new List<AuditItem>();
        AuditStatus status = AuditStatus.Passed;
        double limitDb = new PlannerOptions().MidbassWarnDb;

        foreach ((ChannelSetup channel, DspSheetRow? row) in midbasses)
        {
            DspSheetRow sheetRow = row!;
            string key = $"midbass.{channel.ChannelId}";
            if (sheetRow.HighPass is null)
            {
                status = Worse(status, AuditStatus.NotEvaluated);
                items.Add(new AuditItem(
                    key, channel.DisplayName,
                    SheetMetric.Unavailable(key, "Corte em 130–250 Hz", "dB",
                        "O midbass não tem passa-altas declarado, então a banda não pôde ser lida.", "NO_HIGH_PASS"),
                    $"O canal {channel.DisplayName} não tem passa-altas na folha de configuração.",
                    "Declare o passa-altas do midbass na folha de configuração."));
                continue;
            }

            bool tooCut = CrossoverPlanner.MidbassTooCut(sheetRow.HighPass, sheetRow.LowPass, planner, profile);
            if (tooCut)
            {
                status = Worse(status, AuditStatus.Warning);
            }

            // The reading is the midbass's own deficit in the band, from the same filtered response the planner's rule
            // reads: the gain of the channel says nothing about a cut the crossover applies (Req. 15.9, 19.9).
            double? deficitDb = MidbassDeficitDb(planner, profile, sheetRow);
            items.Add(new AuditItem(
                key, channel.DisplayName,
                deficitDb is { } deficit
                    ? SheetMetric.Read(key, "Deficit em 130–250 Hz", "dB", deficit)
                    : SheetMetric.Unavailable(key, "Deficit em 130–250 Hz", "dB",
                        "A resposta filtrada do midbass não pôde ser lida nesta banda.", "MIDBASS_UNREADABLE"),
                tooCut
                    ? $"O midbass cai mais de {PtBr.Number(limitDb, 0)} dB abaixo da própria média em alguma banda de " +
                      "terça de oitava entre 130 e 250 Hz."
                    : "O midbass não cai abaixo da própria média em nenhuma banda de terça de oitava entre 130 e 250 Hz.",
                tooCut ? CrossoverPlanner.MidbassCutWarning : null));
        }

        return new AuditSection(
            MidbassCutKey, "Corte do midbass entre 130 e 250 Hz", status, Array.AsReadOnly(items.ToArray()));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Shared helpers
    // ---------------------------------------------------------------------------------------------------------------

    private static WizardWay? Way(IReadOnlyList<WizardWay> ways, ChannelRole role, ChannelSide side) =>
        ways.FirstOrDefault(way => way.Role == role && (role == ChannelRole.Subwoofer || way.Side == side));

    private static IReadOnlyList<ChannelSide> SidesOf(ChannelRole role) =>
        role == ChannelRole.Subwoofer
            ? Array.AsReadOnly(new[] { ChannelSide.Mono })
            : Array.AsReadOnly(new[] { ChannelSide.Left, ChannelSide.Right });

    private static AuditStatus Worse(AuditStatus left, AuditStatus right) =>
        Rank(right) > Rank(left) ? right : left;

    // The audit's precedence, shared by the sections and the report: a failure outranks a warning, which outranks a
    // section nobody could evaluate, which outranks a clean pass. The enum's own order is the rendering's, not the
    // verdict's.
    private static int Rank(AuditStatus status) => status switch
    {
        AuditStatus.Failed => 3,
        AuditStatus.Warning => 2,
        AuditStatus.NotEvaluated => 1,
        _ => 0
    };
}