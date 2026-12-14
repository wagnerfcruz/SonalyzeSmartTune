using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Wizard;

/// <summary>
/// The level planner's junction recheck over the wizard's own replay of a sheet (Req. 18.7): the sheet with the given
/// gains dialled, every junction of the plan read by <see cref="WizardSheetEvaluation.Read"/> — the reading the bass
/// selection ranks with and the presets report — so the recheck and the preset can never disagree.
/// </summary>
public sealed class WizardJunctionGainEvaluator : IJunctionGainEvaluator
{
    private readonly CrossoverPlan plan;
    private readonly IReadOnlyList<SheetRow> sheet;
    private readonly IReadOnlyList<WizardWay> ways;
    private readonly IReadOnlyList<string> points;
    private readonly DeviceProfile profile;
    private readonly int frontShiftTicks;

    /// <param name="plan">The crossover plan whose junctions are read.</param>
    /// <param name="sheet">The preset's sheet; only the gains change from one evaluation to the next.</param>
    /// <param name="ways">The ways measured at the preset's points.</param>
    /// <param name="points">The preset's points.</param>
    /// <param name="profile">The device profile.</param>
    /// <param name="frontShiftTicks">The front block's shift the bass selection chose.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public WizardJunctionGainEvaluator(
        CrossoverPlan plan,
        IReadOnlyList<SheetRow> sheet,
        IReadOnlyList<WizardWay> ways,
        IReadOnlyList<string> points,
        DeviceProfile profile,
        int frontShiftTicks)
    {
        this.plan = plan ?? throw new ArgumentNullException(nameof(plan));
        this.sheet = sheet ?? throw new ArgumentNullException(nameof(sheet));
        this.ways = ways ?? throw new ArgumentNullException(nameof(ways));
        this.points = points ?? throw new ArgumentNullException(nameof(points));
        this.profile = profile ?? throw new ArgumentNullException(nameof(profile));
        this.frontShiftTicks = frontShiftTicks;
    }

    /// <inheritdoc />
    public IReadOnlyList<JunctionGainReading> Evaluate(IReadOnlyDictionary<string, double> gainsDbByChannel)
    {
        ArgumentNullException.ThrowIfNull(gainsDbByChannel);
        IReadOnlyList<SheetRow> rows = WizardLevels.WithGains(sheet, gainsDbByChannel);
        var readings = new List<JunctionGainReading>(plan.Junctions.Count);
        foreach (JunctionCandidates junction in plan.Junctions)
        {
            JunctionReport? report = WizardSheetEvaluation.Read(junction, rows, ways, points, profile, frontShiftTicks);
            readings.Add(new JunctionGainReading(junction.Junction, junction.Name, report?.Score));
        }

        return Array.AsReadOnly(readings.ToArray());
    }
}

/// <summary>What the level step leaves on one preset.</summary>
/// <param name="Sheet">The sheet: with the levelled gains when they were applied, the bass selection's otherwise.</param>
/// <param name="Junctions">The junctions read on that very sheet.</param>
/// <param name="Level">The level report whose gains are on the sheet; null when no gains were applied.</param>
/// <param name="Messages">What the user must know, in Portuguese.</param>
/// <param name="Log">The level planner's decisions, in Portuguese, one per line.</param>
public sealed record WizardLevelStep(
    IReadOnlyList<SheetRow> Sheet,
    IReadOnlyList<JunctionReport> Junctions,
    LevelReport? Level,
    IReadOnlyList<WizardMessage> Messages,
    string Log);

/// <summary>
/// The wizard's level step (design C4, C5): after the bass selection and before the rear fill, the level planner reads the
/// preset's own captures through the sheet's chains, levels the front and the subwoofer on the project's target, rechecks
/// every junction between the solver's gains and the levelled ones, and puts the levelled gains on the sheet. The rear fill
/// then follows the levelled front. Nothing is applied in silence: a target that cannot be read, or a junction that cannot
/// be read back with the new gains, keeps the solver's gains and says why.
/// </summary>
public static class WizardLevels
{
    /// <summary>The project's target could not be read, so no level was planned.</summary>
    public const string TargetInvalidCode = "LEVEL_TARGET_INVALID";

    /// <summary>The levelled gains were planned but not applied, because a junction could not be read back with them.</summary>
    public const string NotAppliedCode = "LEVEL_NOT_APPLIED";

    /// <summary>The target the wizard levels on when the project has none: flat, 0 dB everywhere.</summary>
    public static TargetCurve FlatTarget { get; } = TargetCurve.CreateParametric(0.0, 0.0).Curve!;

    /// <summary>
    /// Levels one preset. <paramref name="measured"/> are the front ways and the subwoofer at the preset's own
    /// <paramref name="points"/> — p1–p9 for the driver's preset, p1–p9 and pa1–pa3 for "Ambos" — and their captures are
    /// read through the chains <paramref name="sheet"/> dials. The current gains of the recheck are the sheet's.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static WizardLevelStep Apply(
        WizardInputs inputs,
        IReadOnlyList<CaptureDocument> documents,
        CrossoverPlan plan,
        IReadOnlyList<WizardWay> measured,
        IReadOnlyList<string> points,
        IReadOnlyList<SheetRow> sheet,
        IReadOnlyList<JunctionReport> junctions,
        int frontShiftTicks,
        LevelPlanOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(measured);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(junctions);

        TargetCurve target = FlatTarget;
        if (inputs.Target is { } spec)
        {
            TargetCurveResult read = TargetCurve.FromSpec(spec);
            if (read.Curve is null)
            {
                return new WizardLevelStep(sheet, junctions, null,
                    [Warning(TargetInvalidCode,
                        $"A curva-alvo do projeto não pôde ser lida: {read.Message} Os ganhos do solucionador foram mantidos e os " +
                        "níveis não foram planejados.")],
                    "Níveis não planejados: a curva-alvo do projeto não pôde ser lida.");
            }

            target = read.Curve;
        }

        WizardWay[] ways = measured.Where(way => way.Role != ChannelRole.Rear)
            .OrderBy(way => way.ChannelId, StringComparer.Ordinal)
            .ToArray();
        var rows = sheet.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        var captures = new List<LevelCapture>();
        var chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal);
        foreach (WizardWay way in ways)
        {
            if (rows.TryGetValue(way.ChannelId, out SheetRow? row))
            {
                chains[way.ChannelId] = ChainOf(row, way.Role);
            }

            foreach ((string point, WizardMeasurement measurement) in way.Measurements.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                CaptureDocument capture = measurement.Capture;
                captures.Add(new LevelCapture(
                    way.ChannelId,
                    point,
                    Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64),
                    capture.SampleRateHz,
                    inputs.Project.ResidualChainFor(inputs.RoundId, way.ChannelId, capture.Id, documents)));
            }
        }

        var evaluator = new WizardJunctionGainEvaluator(plan, sheet, ways, points, inputs.Profile, frontShiftTicks);
        // The user's subwoofer adjustment reaches the planner through the inputs (Req. 18.6); explicit options win.
        LevelPlanOptions planOptions = options ?? new LevelPlanOptions(SubAdjustDb: inputs.SubAdjustDb);

        LevelPlanResult result = LevelPlanner.Plan(
            ways.Select(way => way.Channel).ToArray(), captures, chains, target, inputs.Profile, planOptions,
            evaluator);
        if (result.Status != LevelPlanStatus.Planned || result.Report is null)
        {
            return new WizardLevelStep(sheet, junctions, null, result.Messages,
                result.Log + "\nGanhos do solucionador mantidos: não houve dado para nivelar.");
        }

        var gains = result.Report.Gains.ToDictionary(gain => gain.ChannelId, gain => gain.GainDb, StringComparer.Ordinal);
        IReadOnlyList<SheetRow> levelled = WithGains(sheet, gains);
        IReadOnlyList<JunctionReport>? reread = WizardBassSelection.Reports(
            plan, levelled, ways, points, inputs.Profile, frontShiftTicks);
        if (reread is null)
        {
            return new WizardLevelStep(sheet, junctions, null,
                [.. result.Messages, Warning(NotAppliedCode,
                    "Os ganhos nivelados não foram aplicados: uma junção não pôde ser relida com eles. A folha mantém os " +
                    "ganhos do solucionador; confira as junções no ajuste fino antes de gravar.")],
                result.Log + "\nGanhos do solucionador mantidos: uma junção não pôde ser relida com os ganhos nivelados.");
        }

        return new WizardLevelStep(levelled, Array.AsReadOnly(reread.ToArray()), result.Report, result.Messages,
            result.Log + "\nGanhos nivelados aplicados à folha.");
    }

    /// <summary>The chain a sheet row dials, as the sheet's own replay builds it (<see cref="WizardSheetEvaluation"/>): the
    /// rotation is stated at the subwoofer's low-pass and at every other way's high-pass, or its low-pass without one.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="row"/> is null.</exception>
    public static ChannelChain ChainOf(SheetRow row, ChannelRole role)
    {
        ArgumentNullException.ThrowIfNull(row);
        // One rule for every path that states a rotation: DeclaredChain.RotationReferenceOf. A subwoofer with only a
        // high-pass is then stated at that high-pass, and one with both at its low-pass (Req. 12.7).
        double reference = RotationReferenceOf(row.HighPass, row.LowPass, role);
        return new ChannelChain(
            row.HighPass, row.LowPass, row.PeqBank, row.Invert, row.GainDb, row.DelayMs, row.RotationDegrees, reference,
            row.AllPass);
    }

    // The rotation's reference from a row's own edges, by the one rule the declared chain states: a subwoofer reads its
    // LOW-pass first, every other way its high-pass, each falling back to the other edge (Req. 12.7).
    internal static double RotationReferenceOf(FilterSetting? highPass, FilterSetting? lowPass, ChannelRole role) =>
        role == ChannelRole.Subwoofer
            ? lowPass?.FrequencyHz ?? highPass?.FrequencyHz ?? 0.0
            : highPass?.FrequencyHz ?? lowPass?.FrequencyHz ?? 0.0;

    /// <summary>The sheet with <paramref name="gainsDb"/> dialled on the rows they name; every other row as it was.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<SheetRow> WithGains(IReadOnlyList<SheetRow> sheet, IReadOnlyDictionary<string, double> gainsDb)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(gainsDb);
        return Array.AsReadOnly(sheet
            .Select(row => gainsDb.TryGetValue(row.ChannelId, out double gain) ? row with { GainDb = gain } : row)
            .ToArray());
    }

    private static WizardMessage Warning(string code, string message) => new(code, WizardMessageSeverity.Warning, message);
}
