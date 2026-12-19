using System.Globalization;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;

namespace Resonalyze.Tuning.Review;

/// <summary>The tolerances the review compares the two engines with (T29), per metric. They are stated once, here, so a
/// test can pin them and the report can publish them: a divergence is only a divergence when it exceeds the tolerance
/// the metric is held to.</summary>
/// <param name="SumDb">The summed response's magnitude, in dB, per bin.</param>
/// <param name="SumPhaseDeg">The summed response's phase, in degrees, per bin.</param>
/// <param name="WidthOct">The Largura_30, in octaves.</param>
/// <param name="LossDb">The Perda_de_Soma, in dB.</param>
/// <param name="DipDb">The Vale, in dB.</param>
/// <param name="RobustNullDb">The Nulo_Robusto, in dB.</param>
/// <param name="CrossingHz">The measured acoustic crossing, in Hz.</param>
/// <param name="GroupDelayMs">The residual group delay, in ms.</param>
/// <param name="MarginOct">The Margin, in octaves.</param>
public sealed record PythonReviewTolerances(
    double SumDb,
    double SumPhaseDeg,
    double WidthOct,
    double LossDb,
    double DipDb,
    double RobustNullDb,
    double CrossingHz,
    double GroupDelayMs,
    double MarginOct)
{
    /// <summary>
    /// The tolerances the review ships with. They are the resolution the two engines can be held to when both compute
    /// the same formulas in double precision: the sums agree to a few parts in 10¹² of the level, the phase to a
    /// thousandth of a degree, and the metrics to a thousandth of their own unit. The crossing is held to a tenth of a
    /// percent of its frequency, because the two engines find the same column by the same rule and a bin is 1/96 of an
    /// octave wide.
    /// </summary>
    public static PythonReviewTolerances Default { get; } = new(
        SumDb: 1e-6,
        SumPhaseDeg: 1e-3,
        WidthOct: 1e-3,
        LossDb: 1e-3,
        DipDb: 1e-3,
        RobustNullDb: 1e-3,
        CrossingHz: 1e-3,
        GroupDelayMs: 1e-3,
        MarginOct: 1e-3);
}

/// <summary>One metric's comparison at one point (T29): the C# value, the Python value, their difference and whether it
/// is inside the tolerance.</summary>
/// <param name="Metric">The metric's name, e.g. "widthOct".</param>
/// <param name="CSharp">The C# engine's value; null when unavailable.</param>
/// <param name="Python">The Python bench's value; null when unavailable.</param>
/// <param name="Difference">The absolute difference; null when either side is unavailable.</param>
/// <param name="Tolerance">The tolerance the metric is held to.</param>
/// <param name="WithinTolerance">True when both sides are available and the difference is inside the tolerance.</param>
public sealed record PythonReviewMetricComparison(
    string Metric,
    double? CSharp,
    double? Python,
    double? Difference,
    double Tolerance,
    bool WithinTolerance);

/// <summary>One physical point's comparison (T29): the metrics the junction reads there, and the summed response's
/// magnitude and phase bin by bin.</summary>
/// <param name="Side">"esquerdo" or "direito".</param>
/// <param name="PointId">The microphone point.</param>
/// <param name="Position">"central", "esquerdo", "direito" or "fora".</param>
/// <param name="Metrics">The metric comparisons at this point.</param>
/// <param name="SumDb">The summed magnitude's comparison, bin by bin.</param>
/// <param name="SumPhaseDeg">The summed phase's comparison, bin by bin.</param>
/// <param name="WithinTolerance">True when every metric and every bin is inside its tolerance.</param>
public sealed record PythonReviewPointComparison(
    string Side,
    string PointId,
    string Position,
    IReadOnlyList<PythonReviewMetricComparison> Metrics,
    PythonReviewCurveComparison SumDb,
    PythonReviewCurveComparison SumPhaseDeg,
    bool WithinTolerance);

/// <summary>A curve's comparison (T29): the largest difference over the bins both engines carry, and how many bins
/// differ beyond the tolerance.</summary>
/// <param name="MaxDifference">The largest absolute difference over the bins both engines carry; null when no bin is
/// comparable.</param>
/// <param name="Bins">How many bins both engines carry.</param>
/// <param name="BinsBeyondTolerance">How many of those differ beyond the tolerance.</param>
/// <param name="Tolerance">The tolerance the curve is held to.</param>
/// <param name="WithinTolerance">True when no comparable bin differs beyond the tolerance.</param>
public sealed record PythonReviewCurveComparison(
    double? MaxDifference,
    int Bins,
    int BinsBeyondTolerance,
    double Tolerance,
    bool WithinTolerance);

/// <summary>One candidate's comparison (T29): the aggregate metrics, the per-point readings and whether the candidate's
/// calculation agrees.</summary>
/// <param name="Key">The candidate's stable key.</param>
/// <param name="Metrics">The aggregate metric comparisons.</param>
/// <param name="Points">The per-point comparisons.</param>
/// <param name="WithinTolerance">True when every aggregate metric and every point agrees.</param>
public sealed record PythonReviewCandidateComparison(
    string Key,
    IReadOnlyList<PythonReviewMetricComparison> Metrics,
    IReadOnlyList<PythonReviewPointComparison> Points,
    bool WithinTolerance);

/// <summary>One position's result (T29): the centre of the bench and the lateral points, so a preference that flips
/// between them is visible instead of averaged away.</summary>
/// <param name="Position">"central", "esquerdo", "direito" or "fora".</param>
/// <param name="CSharpOrder">The C# engine's order of the candidates, restricted to this position's points.</param>
/// <param name="PythonOrder">The Python bench's order, restricted to this position's points.</param>
/// <param name="CSharpChosen">The C# engine's choice at this position; null when no candidate is comparable there.</param>
/// <param name="PythonChosen">The Python bench's choice at this position; null when no candidate is comparable there.</param>
/// <param name="Agrees">True when both engines choose the same candidate at this position.</param>
/// <param name="WithinTolerance">True when every candidate's calculation agrees at this position's points.</param>
public sealed record PythonReviewPositionResult(
    string Position,
    IReadOnlyList<string> CSharpOrder,
    IReadOnlyList<string> PythonOrder,
    string? CSharpChosen,
    string? PythonChosen,
    bool Agrees,
    bool WithinTolerance);

/// <summary>
/// The dual-engine review's report (T29): the two stages, kept apart. The first stage compares the complex sum of the
/// SAME adjustment — the magnitude, the phase and the junction's metrics at every physical point — and decides whether
/// the two engines compute the same junction. Only when that stage agrees does the second stage compare the ordering of
/// the same candidates. The report classifies a divergence as <see cref="PythonReviewDivergenceKind.Calculation"/> when
/// the sums differ beyond tolerance, and as <see cref="PythonReviewDivergenceKind.Criterion"/> when the sums agree but
/// the order does not — never the other way round.
/// </summary>
/// <param name="Status">What the bench answered.</param>
/// <param name="Message">The reason in Portuguese when the bench did not answer; null otherwise.</param>
/// <param name="ContractVersion">The contract's version both engines read.</param>
/// <param name="JunctionClassName">The junction's class name.</param>
/// <param name="Tolerances">The tolerances the comparison used.</param>
/// <param name="Calculation">The first stage: the sum of the same adjustment, per candidate and per point.</param>
/// <param name="Criterion">The second stage: the ordering of the same candidates, per engine.</param>
/// <param name="Positions">The result per physical position.</param>
/// <param name="Divergence">The classification; null when the two engines agree.</param>
/// <param name="CSharpCriteria">The C# engine's criterion, in Portuguese.</param>
/// <param name="PythonCriteria">The Python bench's criterion, in Portuguese.</param>
/// <param name="SharedOrigin">Where the two engines' formulas come from, in Portuguese.</param>
/// <param name="ElapsedMs">How long the bench took, in ms.</param>
public sealed record PythonReviewReport(
    PythonReviewStatus Status,
    string? Message,
    string ContractVersion,
    string JunctionClassName,
    PythonReviewTolerances Tolerances,
    IReadOnlyList<PythonReviewCandidateComparison> Calculation,
    PythonReviewCriterionStage Criterion,
    IReadOnlyList<PythonReviewPositionResult> Positions,
    PythonReviewDivergenceKind? Divergence,
    string CSharpCriteria,
    string PythonCriteria,
    string SharedOrigin,
    double ElapsedMs)
{
    /// <summary>True when the bench answered and both stages agree.</summary>
    public bool Agrees => Status == PythonReviewStatus.Ok && Divergence is null;

    /// <summary>True when the first stage found a calculation divergence.</summary>
    public bool CalculationDiverges => Divergence == PythonReviewDivergenceKind.Calculation;

    /// <summary>True when the sums agree and only the ordering differs.</summary>
    public bool CriterionDiverges => Divergence == PythonReviewDivergenceKind.Criterion;
}

/// <summary>The second stage (T29): the ordering of the same candidates, per engine, and whether they agree.</summary>
/// <param name="CSharpOrder">The C# engine's order, best first.</param>
/// <param name="PythonOrder">The Python bench's order, best first.</param>
/// <param name="CSharpChosen">The C# engine's choice; null when there are no candidates.</param>
/// <param name="PythonChosen">The Python bench's choice; null when there are no candidates.</param>
/// <param name="Agrees">True when both engines choose the same candidate.</param>
/// <param name="Compared">True when the stage ran: the first stage agreed, so the order is meaningful to compare.</param>
public sealed record PythonReviewCriterionStage(
    IReadOnlyList<string> CSharpOrder,
    IReadOnlyList<string> PythonOrder,
    string? CSharpChosen,
    string? PythonChosen,
    bool Agrees,
    bool Compared);

/// <summary>
/// The review itself (T29): it runs the C# engine on the contract's own candidates, runs the Python bench over the same
/// contract, and compares the two in the two stages the roadmap requires. The C# side is read through
/// <see cref="SubIntegrationSolver.ReadPoints"/> and <see cref="SubIntegrationSolver.EvaluateAt"/>, so the review never
/// re-implements the engine it audits.
/// </summary>
public static class PythonReview
{
    /// <summary>The C# engine's criterion, in Portuguese, as the report publishes it.</summary>
    public const string CSharpCriterionText =
        "C#: passam no limite de Vale primeiro; depois a Margem, a Largura_30 pior e a mediana, todas decrescentes; " +
        "o grupo de quase-empate em torno do líder é ordenado por |τ| menor, depois pela polaridade normal, depois pela chave.";

    /// <summary>The Python bench's criterion, in Portuguese, as the report publishes it.</summary>
    public const string PythonCriterionText =
        "Python: a mesma regra publicada do método — passam no limite de Vale primeiro; depois a Margem, a Largura_30 " +
        "pior e a mediana, todas decrescentes; o grupo de quase-empate em torno do líder por |τ| menor, depois pela " +
        "polaridade normal, depois pela chave. A bancada não lê o código C#: ela re-deriva os biquads, a lei de rotação " +
        "e as métricas a partir do contrato.";

    /// <summary>
    /// Where the two engines' formulas come from, in Portuguese: the shared origin the roadmap asks to document. The
    /// bench is an independent implementation of the same published method, not a port of the C# code, and the report
    /// says so.
    /// </summary>
    public const string SharedOriginText =
        "Origem compartilhada: as duas implementações seguem a mesma tabela publicada do método (a skill de ajuste " +
        "automotivo, MIT para o código e CC BY-SA 4.0 para a documentação, parafraseada) — a janela de ±30°, a grade de " +
        "96 pontos por octava, o limite de Vale de −3,5 dB, as sete perturbações do Nulo_Robusto e as tolerâncias de " +
        "quase-empate. Os biquads RBJ, os protótipos Butterworth/Linkwitz-Riley/Bessel/Chebyshev e a lei de rotação são " +
        "re-derivados na bancada a partir do contrato; nenhum arquivo do motor C# é lido, importado ou chamado pela " +
        "bancada. Ver THIRD-PARTY-NOTICES.md, seção 13.";

    /// <summary>
    /// Runs the review: the C# engine over the contract's candidates, the Python bench over the same contract, and the
    /// two stages of comparison.
    /// </summary>
    /// <param name="input">The contract both engines read.</param>
    /// <param name="request">The solver's request the contract was built from, so the C# side runs the engine itself.</param>
    /// <param name="tolerances">The tolerances; <see cref="PythonReviewTolerances.Default"/> when null.</param>
    /// <param name="scriptPath">The runner script; the repository's own when null.</param>
    /// <param name="interpreter">The interpreter; the environment's or "python3" when null.</param>
    /// <param name="timeoutMs">The timeout, in ms; the runner's default when null. Zero or less is refused by the
    /// runner.</param>
    /// <exception cref="ArgumentNullException">The input or the request is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is zero or negative.</exception>
    public static PythonReviewReport Run(
        PythonReviewInput input,
        SubSolveRequest request,
        PythonReviewTolerances? tolerances = null,
        string? scriptPath = null,
        string? interpreter = null,
        int? timeoutMs = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(request);

        PythonReviewRun run = PythonReviewRunner.Run(input, scriptPath, interpreter, timeoutMs);
        return Compare(input, request, run, tolerances);
    }

    /// <summary>
    /// The same review over an answer that was produced elsewhere (T29): the tests inject the bench's answer to exercise
    /// the two stages without a Python process, and a caller that already ran the bench can hand its answer in.
    /// </summary>
    /// <param name="input">The contract both engines read.</param>
    /// <param name="request">The solver's request the contract was built from.</param>
    /// <param name="run">The bench's outcome.</param>
    /// <param name="tolerances">The tolerances; <see cref="PythonReviewTolerances.Default"/> when null.</param>
    /// <exception cref="ArgumentNullException">The input, the request or the run is null.</exception>
    public static PythonReviewReport Compare(
        PythonReviewInput input,
        SubSolveRequest request,
        PythonReviewRun run,
        PythonReviewTolerances? tolerances = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(run);

        PythonReviewTolerances limits = tolerances ?? PythonReviewTolerances.Default;
        if (!run.IsOk)
        {
            return new PythonReviewReport(
                run.Status,
                run.Message,
                input.ContractVersion,
                input.JunctionClassName,
                limits,
                Array.Empty<PythonReviewCandidateComparison>(),
                new PythonReviewCriterionStage(
                    Array.Empty<string>(), Array.Empty<string>(), null, null, false, Compared: false),
                Array.Empty<PythonReviewPositionResult>(),
                Divergence: null,
                CSharpCriterionText,
                PythonCriterionText,
                SharedOriginText,
                run.ElapsedMs);
        }

        PythonReviewAnswer answer = run.Answer!;
        JunctionClass junction = request.JunctionClass ?? JunctionClass.Bass;
        var calculation = new List<PythonReviewCandidateComparison>(input.Candidates.Count);
        var csharpReadings = new Dictionary<string, CSharpReading>(StringComparer.Ordinal);
        foreach (PythonReviewCandidateChains candidate in input.Candidates)
        {
            csharpReadings[candidate.Key] = ReadCSharp(request, junction, candidate);
        }

        // The Margin is read over the evaluated neighbourhood the contract carries: the candidates of the same frontier
        // within the reach. Both engines read it the same way, so the comparison is of the same quantity.
        int reachTicks = Math.Max(1, CrossoverPlanner.ReachTicks(junction.ReachMs, request.Profile.Grid.DelayStepMs));
        foreach (PythonReviewCandidateChains candidate in input.Candidates)
        {
            CSharpReading reading = csharpReadings[candidate.Key];
            double margin = reading.Score.WorstWidthOct;
            foreach (PythonReviewCandidateChains other in input.Candidates)
            {
                if (!SameFrontier(candidate, other, reachTicks))
                {
                    continue;
                }

                margin = Math.Min(margin, csharpReadings[other.Key].Score.WorstWidthOct);
            }

            csharpReadings[candidate.Key] = reading with { MarginOct = margin };
            PythonReviewCandidateReading? python = Find(answer, candidate.Key);
            calculation.Add(python is null
                ? new PythonReviewCandidateComparison(
                    candidate.Key, Array.Empty<PythonReviewMetricComparison>(),
                    Array.Empty<PythonReviewPointComparison>(), WithinTolerance: false)
                : Compare(candidate.Key, reading with { MarginOct = margin }, python, limits));
        }

        bool calculationAgrees = calculation.Count > 0 && calculation.All(entry => entry.WithinTolerance);
        IReadOnlyList<string> csharpOrder = CSharpOrder(request, junction, input.Candidates);
        IReadOnlyList<string> pythonOrder = answer.Order;
        bool criterionAgrees = csharpOrder.SequenceEqual(pythonOrder, StringComparer.Ordinal);

        var criterion = new PythonReviewCriterionStage(
            csharpOrder,
            pythonOrder,
            csharpOrder.Count > 0 ? csharpOrder[0] : null,
            pythonOrder.Count > 0 ? pythonOrder[0] : null,
            criterionAgrees,
            Compared: calculationAgrees);

        IReadOnlyList<PythonReviewPositionResult> positions =
            PositionsOf(input, csharpReadings, answer, limits);

        PythonReviewDivergenceKind? divergence = null;
        if (!calculationAgrees)
        {
            divergence = PythonReviewDivergenceKind.Calculation;
        }
        else if (!criterionAgrees)
        {
            divergence = PythonReviewDivergenceKind.Criterion;
        }

        return new PythonReviewReport(
            PythonReviewStatus.Ok,
            null,
            input.ContractVersion,
            input.JunctionClassName,
            limits,
            Array.AsReadOnly(calculation.ToArray()),
            criterion,
            positions,
            divergence,
            CSharpCriterionText,
            PythonCriterionText,
            SharedOriginText,
            run.ElapsedMs);
    }

    // The C# engine's reading of one candidate: the aggregate metrics and the per-point readings, both from the
    // solver's own functions.
    private static CSharpReading ReadCSharp(
        SubSolveRequest request, JunctionClass junction, PythonReviewCandidateChains candidate)
    {
        RotationChoice? rotation = candidate.SubChain.RotationDegrees is { } degrees && degrees > 0.0
            ? new RotationChoice(degrees, candidate.SubChain.RotationReferenceHz, null, 0.0)
            : null;
        AllPassChoice? allPass = candidate.SubChain.AllPass is { } setting
            ? new AllPassChoice(
                new Resonalyze.Tuning.Projects.AllPassSetting(setting.Order, setting.FrequencyHz, setting.Q),
                new Resonalyze.Dsp.AllPassSpec(
                    setting.Order == 1 ? Resonalyze.Dsp.AllPassType.FirstOrder : Resonalyze.Dsp.AllPassType.SecondOrder,
                    setting.FrequencyHz,
                    setting.Order == 1 ? 1.0 : setting.Q),
                0.0)
            : null;

        JunctionScore score = SubIntegrationSolver.EvaluateAt(
            request, candidate.FrontShiftTicks, candidate.SubInvert, candidate.SubLevelDb, rotation, allPass);
        IReadOnlyList<SubIntegrationSolver.PointJunctionReading> points = SubIntegrationSolver.ReadPoints(
            request, candidate.FrontShiftTicks, candidate.SubInvert, candidate.SubLevelDb, rotation, allPass);
        return new CSharpReading(score, points);
    }

    // The C# engine's order of the contract's candidates: the junction's own ranking over the same keys, with the
    // Margin read from the evaluated neighbourhood the contract carries.
    private static IReadOnlyList<string> CSharpOrder(
        SubSolveRequest request, JunctionClass junction, IReadOnlyList<PythonReviewCandidateChains> candidates)
    {
        if (candidates.Count == 0)
        {
            return Array.Empty<string>();
        }

        var readings = new Dictionary<string, CSharpReading>(StringComparer.Ordinal);
        foreach (PythonReviewCandidateChains candidate in candidates)
        {
            readings[candidate.Key] = ReadCSharp(request, junction, candidate);
        }

        int reachTicks = Math.Max(1, CrossoverPlanner.ReachTicks(junction.ReachMs, request.Profile.Grid.DelayStepMs));
        var ranked = new List<RankedCandidate>(candidates.Count);
        foreach (PythonReviewCandidateChains candidate in candidates)
        {
            CSharpReading reading = readings[candidate.Key];
            double margin = reading.Score.WorstWidthOct;
            foreach (PythonReviewCandidateChains other in candidates)
            {
                if (!SameFrontier(candidate, other, reachTicks))
                {
                    continue;
                }

                margin = Math.Min(margin, readings[other.Key].Score.WorstWidthOct);
            }

            ranked.Add(new RankedCandidate(
                Key: candidate.Key,
                DelayTicks: candidate.FrontShiftTicks,
                Invert: candidate.SubInvert,
                MarginOct: margin,
                WorstWidthOct: reading.Score.WorstWidthOct,
                MedianWidthOct: reading.Score.MedianWidthOct,
                MedianLossDb: reading.Score.MedianLossDb,
                MedianDipDb: reading.Score.MedianDipDb,
                MeetsDipLimit: reading.Score.MeetsDipLimit,
                PowerSumDb: double.NaN));
        }

        var order = new List<string>(ranked.Count);
        foreach (RankedEntry entry in CandidateRanking.Rank(ranked))
        {
            order.Add(entry.Candidate.Key);
        }

        return Array.AsReadOnly(order.ToArray());
    }

    private static PythonReviewCandidateComparison Compare(
        string key, CSharpReading csharp, PythonReviewCandidateReading python, PythonReviewTolerances limits)
    {
        var metrics = new List<PythonReviewMetricComparison>
        {
            Metric("marginOct", csharp.MarginOct, python.MarginOct, limits.MarginOct),
            Metric("worstWidthOct", csharp.Score.WorstWidthOct, python.WorstWidthOct, limits.WidthOct),
            Metric("medianWidthOct", csharp.Score.MedianWidthOct, python.MedianWidthOct, limits.WidthOct),
            Metric("worstLossDb", csharp.Score.WorstLossDb, python.WorstLossDb, limits.LossDb),
            Metric("medianLossDb", csharp.Score.MedianLossDb, python.MedianLossDb, limits.LossDb),
            Metric("medianDipDb", csharp.Score.MedianDipDb, python.MedianDipDb, limits.DipDb),
            Metric("robustNullDb", csharp.Score.RobustNullDb, python.RobustNullDb, limits.RobustNullDb),
            Metric("crossingHz", csharp.Score.CrossingHz, python.CrossingHz, limits.CrossingHz),
            Metric(
                "residualGroupDelayMs",
                csharp.Points.Count > 0 ? WorstGroupDelayMs(csharp.Points) : double.NaN,
                python.ResidualGroupDelayMs,
                limits.GroupDelayMs)
        };

        var points = new List<PythonReviewPointComparison>(csharp.Points.Count);
        foreach (SubIntegrationSolver.PointJunctionReading point in csharp.Points)
        {
            PythonReviewPoint? other = python.Points.FirstOrDefault(
                candidate => string.Equals(candidate.Side, point.Side, StringComparison.Ordinal) &&
                             string.Equals(candidate.PointId, point.PointId, StringComparison.Ordinal));
            if (other is null)
            {
                points.Add(new PythonReviewPointComparison(
                    point.Side, point.PointId, PythonReviewPlant.PositionOf(point.PointId),
                    Array.Empty<PythonReviewMetricComparison>(),
                    new PythonReviewCurveComparison(null, 0, 0, limits.SumDb, WithinTolerance: false),
                    new PythonReviewCurveComparison(null, 0, 0, limits.SumPhaseDeg, WithinTolerance: false),
                    WithinTolerance: false));
                continue;
            }

            var pointMetrics = new List<PythonReviewMetricComparison>
            {
                Metric("widthOct", point.WidthOct, other.WidthOct, limits.WidthOct),
                Metric("lossDb", point.LossDb, other.LossDb, limits.LossDb),
                Metric("dipDb", point.DipDb, other.DipDb, limits.DipDb),
                Metric("robustNullDb", point.RobustNullDb, other.RobustNullDb, limits.RobustNullDb),
                Metric("crossingHz", point.CrossingHz, other.CrossingHz, limits.CrossingHz),
                Metric("residualGroupDelayMs", point.ResidualGroupDelayMs, other.ResidualGroupDelayMs, limits.GroupDelayMs)
            };
            PythonReviewCurveComparison sumDb = Curve(point.SumDb, other.SumDb, limits.SumDb);
            PythonReviewCurveComparison sumPhase = Curve(
                point.SumPhaseDeg, other.SumPhaseDeg, limits.SumPhaseDeg, wrapDegrees: true);
            points.Add(new PythonReviewPointComparison(
                point.Side,
                point.PointId,
                PythonReviewPlant.PositionOf(point.PointId),
                Array.AsReadOnly(pointMetrics.ToArray()),
                sumDb,
                sumPhase,
                pointMetrics.All(metric => metric.WithinTolerance) && sumDb.WithinTolerance && sumPhase.WithinTolerance));
        }

        return new PythonReviewCandidateComparison(
            key,
            Array.AsReadOnly(metrics.ToArray()),
            Array.AsReadOnly(points.ToArray()),
            metrics.All(metric => metric.WithinTolerance) && points.All(point => point.WithinTolerance));
    }

    // The result per physical position: the order each engine gives the candidates when only that position's points are
    // read, so a preference that flips between the centre of the bench and a lateral point is visible.
    private static IReadOnlyList<PythonReviewPositionResult> PositionsOf(
        PythonReviewInput input,
        Dictionary<string, CSharpReading> csharpReadings,
        PythonReviewAnswer answer,
        PythonReviewTolerances limits)
    {
        var positions = new List<PythonReviewPositionResult>();
        foreach (string position in new[] { "central", "esquerdo", "direito" })
        {
            var csharpRanked = new List<RankedCandidate>();
            var pythonRanked = new List<RankedCandidate>();
            bool within = true;
            foreach (PythonReviewCandidateChains candidate in input.Candidates)
            {
                CSharpReading reading = csharpReadings[candidate.Key];
                PythonReviewCandidateReading? python = Find(answer, candidate.Key);
                if (python is null)
                {
                    within = false;
                    continue;
                }

                var csharpPoints = reading.Points
                    .Where(point => string.Equals(PythonReviewPlant.PositionOf(point.PointId), position, StringComparison.Ordinal))
                    .ToArray();
                var pythonPoints = python.Points
                    .Where(point => string.Equals(point.Position, position, StringComparison.Ordinal))
                    .ToArray();
                if (csharpPoints.Length == 0 || pythonPoints.Length == 0)
                {
                    continue;
                }

                double csharpWidth = csharpPoints.Min(point => point.WidthOct);
                double csharpLoss = csharpPoints.Min(point => point.LossDb);
                double csharpDip = Median(csharpPoints.Select(point => point.DipDb));
                double pythonWidth = pythonPoints.Min(point => point.WidthOct);
                double pythonLoss = pythonPoints.Min(point => point.LossDb);
                double pythonDip = Median(pythonPoints.Select(point => point.DipDb));

                if (Math.Abs(csharpWidth - pythonWidth) > limits.WidthOct ||
                    Math.Abs(csharpLoss - pythonLoss) > limits.LossDb ||
                    Math.Abs(csharpDip - pythonDip) > limits.DipDb)
                {
                    within = false;
                }

                csharpRanked.Add(new RankedCandidate(
                    candidate.Key, candidate.FrontShiftTicks, candidate.SubInvert, csharpWidth, csharpWidth,
                    csharpWidth, csharpLoss, csharpDip, csharpDip >= JunctionConstants.DipLimitDb));
                pythonRanked.Add(new RankedCandidate(
                    candidate.Key, candidate.FrontShiftTicks, candidate.SubInvert, pythonWidth, pythonWidth,
                    pythonWidth, pythonLoss, pythonDip, pythonDip >= JunctionConstants.DipLimitDb));
            }

            IReadOnlyList<string> csharpOrder = OrderOf(csharpRanked);
            IReadOnlyList<string> pythonOrder = OrderOf(pythonRanked);
            positions.Add(new PythonReviewPositionResult(
                position,
                csharpOrder,
                pythonOrder,
                csharpOrder.Count > 0 ? csharpOrder[0] : null,
                pythonOrder.Count > 0 ? pythonOrder[0] : null,
                csharpOrder.SequenceEqual(pythonOrder, StringComparer.Ordinal),
                within));
        }

        return Array.AsReadOnly(positions.ToArray());
    }

    private static IReadOnlyList<string> OrderOf(List<RankedCandidate> ranked)
    {
        var order = new List<string>(ranked.Count);
        foreach (RankedEntry entry in CandidateRanking.Rank(ranked))
        {
            order.Add(entry.Candidate.Key);
        }

        return Array.AsReadOnly(order.ToArray());
    }

    private static PythonReviewCandidateReading? Find(PythonReviewAnswer answer, string key) =>
        answer.Candidates.FirstOrDefault(
            candidate => string.Equals(candidate.Key, key, StringComparison.Ordinal));

    // The worst side's residual group delay over the per-point readings: the largest magnitude of the sides' medians,
    // which is what the solver's own worst-side rule reads.
    private static double WorstGroupDelayMs(IReadOnlyList<SubIntegrationSolver.PointJunctionReading> points)
    {
        var bySide = new Dictionary<string, List<double>>(StringComparer.Ordinal);
        foreach (SubIntegrationSolver.PointJunctionReading point in points)
        {
            if (!bySide.TryGetValue(point.Side, out List<double>? values))
            {
                values = new List<double>();
                bySide[point.Side] = values;
            }

            values.Add(point.ResidualGroupDelayMs);
        }

        double worst = double.NaN;
        foreach (List<double> values in bySide.Values)
        {
            double median = Median(values);
            if (double.IsFinite(median) && !(median < worst))
            {
                worst = median;
            }
        }

        return worst;
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = new List<double>();
        foreach (double value in values)
        {
            if (double.IsFinite(value))
            {
                sorted.Add(value);
            }
        }

        if (sorted.Count == 0)
        {
            return double.NaN;
        }

        sorted.Sort();
        int middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : 0.5 * (sorted[middle - 1] + sorted[middle]);
    }

    private static PythonReviewMetricComparison Metric(string name, double csharp, double? python, double tolerance)
    {
        bool bothAvailable = double.IsFinite(csharp) && python is { } value && double.IsFinite(value);
        double? difference = bothAvailable ? Math.Abs(csharp - python!.Value) : null;
        return new PythonReviewMetricComparison(
            name,
            double.IsFinite(csharp) ? csharp : null,
            python is { } p && double.IsFinite(p) ? p : null,
            difference,
            tolerance,
            bothAvailable && difference <= tolerance);
    }

    private static PythonReviewCurveComparison Curve(
        IReadOnlyList<double?> csharp, IReadOnlyList<double?> python, double tolerance, bool wrapDegrees = false)
    {
        int bins = 0;
        int beyond = 0;
        double maximum = 0.0;
        int length = Math.Min(csharp.Count, python.Count);
        for (int i = 0; i < length; i++)
        {
            if (csharp[i] is not { } a || python[i] is not { } b || !double.IsFinite(a) || !double.IsFinite(b))
            {
                continue;
            }

            bins++;
            double difference = wrapDegrees ? CircularDifferenceDeg(a, b) : Math.Abs(a - b);
            if (difference > maximum)
            {
                maximum = difference;
            }

            if (difference > tolerance)
            {
                beyond++;
            }
        }

        return new PythonReviewCurveComparison(
            bins > 0 ? maximum : null, bins, beyond, tolerance, bins > 0 && beyond == 0);
    }

    // The smallest angle between two phases, in [0°, 180°]: +179.9999° and −179.9999° are 0.0002° apart, not 359.9998°.
    // A plain subtraction would report a wrap as a huge divergence at the bins that straddle ±180° and could turn an
    // agreeing pair into a false calculation divergence. Internal so the test pins the arithmetic itself.
    internal static double CircularDifferenceDeg(double a, double b)
    {
        double difference = (a - b) % 360.0;
        if (difference > 180.0)
        {
            difference -= 360.0;
        }
        else if (difference < -180.0)
        {
            difference += 360.0;
        }

        return Math.Abs(difference);
    }

    // The Margin's frontier (Req. 13.3, T29): two candidates share it only when they dial the SAME polarity, level,
    // rotation and all-pass, and their delays are within the reach. The rotation and the all-pass are part of the
    // frontier because each changes the junction's response on its own: a candidate 0.1 ms away with 90° of rotation
    // does not compete with one without it, and letting it into the neighbourhood would report a Margin the ranking
    // never read. Comparing the all-pass by order, corner and Q keeps two settings that merely look alike apart.
    private static bool SameFrontier(
        PythonReviewCandidateChains left, PythonReviewCandidateChains right, int reachTicks) =>
        left.SubInvert == right.SubInvert &&
        Math.Abs(left.SubLevelDb - right.SubLevelDb) <= 1e-9 &&
        Math.Abs(left.FrontShiftTicks - right.FrontShiftTicks) <= reachTicks &&
        SameRotation(left.SubChain, right.SubChain) &&
        SameAllPass(left.SubChain, right.SubChain);

    private static bool SameRotation(PythonReviewChain left, PythonReviewChain right) =>
        Math.Abs((left.RotationDegrees ?? 0.0) - (right.RotationDegrees ?? 0.0)) <= 1e-9;

    private static bool SameAllPass(PythonReviewChain left, PythonReviewChain right)
    {
        PythonReviewAllPass? a = left.AllPass;
        PythonReviewAllPass? b = right.AllPass;
        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        return a.Order == b.Order &&
               Math.Abs(a.FrequencyHz - b.FrequencyHz) <= 1e-9 &&
               Math.Abs(a.Q - b.Q) <= 1e-9;
    }

    // The C# engine's reading of one candidate, kept together so the comparison and the per-position stage read the
    // same values.
    private sealed record CSharpReading(
        JunctionScore Score,
        IReadOnlyList<SubIntegrationSolver.PointJunctionReading> Points)
    {
        public double MarginOct { get; init; } = Score.MarginOct;
    }
}
