using System.Globalization;
using Resonalyze.Tuning.Junctions;

namespace Resonalyze.Tuning.Review;

/// <summary>
/// The guided trial's planner (T30): it reads the T29 report and the measured repeatability and says whether a
/// discriminating trial is needed at all, and if so exactly which (candidate, way, position) combinations to measure.
/// </summary>
/// <remarks>
/// The rule the roadmap states is a two-part one, and both parts are required. A divergence that stays inside the
/// measured repeatability is not a divergence the car can show: two runs of the same configuration already differ by
/// that much, so measuring would only reproduce the noise. A divergence that exceeds the repeatability but leaves both
/// engines choosing the same candidate cannot change the decision either. Only when the difference is larger than the
/// car's own noise AND the choice flips does a trial have something to decide.
/// <para>The plan never names a device channel or a preset id: it names the ROLE of the way and the candidate's stable
/// key, both of which come from the contract and the profile's topology, so the same plan serves any hardware
/// (hardware neutrality).</para>
/// </remarks>
public static class GuidedMeasurementPlanner
{
    /// <summary>The positions a plan considers, in the order it considers them.</summary>
    public static IReadOnlyList<string> Positions { get; } = Array.AsReadOnly(
        new[] { "central", "esquerdo", "direito" });

    /// <summary>The junction class name of the bass junction, whose first trial the roadmap describes.</summary>
    public const string BassJunctionName = "grave";

    /// <summary>The bench's own centre point, where the fixed microphone of the first trial stands.</summary>
    public const string BenchPointId = "p5";

    /// <summary>
    /// Plans the trial the report justifies.
    /// </summary>
    /// <param name="report">The T29 report of the two engines.</param>
    /// <param name="repeatabilityDb">The measured repeatability of a level reading, in dB.</param>
    /// <param name="repeatabilityWidthOct">The measured repeatability of a width reading, in octaves.</param>
    /// <param name="currentCandidateKey">The candidate the car is dialled on; null takes the C# engine's choice.</param>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is null.</exception>
    /// <exception cref="GuidedDecisionRefusal">A repeatability is negative or not a finite number.</exception>
    public static GuidedMeasurementPlan Plan(
        PythonReviewReport report,
        double repeatabilityDb,
        double repeatabilityWidthOct,
        string? currentCandidateKey = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        RequireRepeatability(repeatabilityDb, repeatabilityWidthOct);

        var keys = new List<string>(report.Calculation.Count);
        foreach (PythonReviewCandidateComparison candidate in report.Calculation)
        {
            keys.Add(candidate.Key);
        }

        string? current = string.IsNullOrWhiteSpace(currentCandidateKey)
            ? report.Criterion.CSharpChosen
            : currentCandidateKey;
        if (string.IsNullOrWhiteSpace(current) && keys.Count > 0)
        {
            current = keys[0];
        }

        // A review that did not answer is not a divergence and never breaks the session: the plan says so and the
        // native flow carries on with the candidate it has.
        if (report.Status != PythonReviewStatus.Ok)
        {
            return NoTrial(
                report.Status == PythonReviewStatus.Unavailable
                    ? "O revisor Python não está disponível nesta máquina: não há segunda previsão para confrontar, e o " +
                      "ajuste nativo segue com o candidato atual. O ensaio guiado só é proposto quando os dois motores " +
                      "divergem."
                    : "O revisor Python falhou ao responder: não há segunda previsão para confrontar, e o ajuste nativo " +
                      "segue com o candidato atual. O ensaio guiado só é proposto quando os dois motores divergem.",
                keys,
                current);
        }

        if (report.Divergence is null)
        {
            return NoTrial(
                "Os dois motores concordam dentro da tolerância: não há divergência a decidir e o candidato atual é " +
                "mantido.",
                keys,
                current);
        }

        bool criterion = report.Divergence == PythonReviewDivergenceKind.Criterion;
        var divergent = new List<string>(Positions.Count);
        var exceeding = new List<string>(Positions.Count);
        string? discriminating = null;

        foreach (string position in Positions)
        {
            (double width, double loss) = DifferenceAt(report, position);
            bool exceeds = width > repeatabilityWidthOct || loss > repeatabilityDb;
            PythonReviewPositionResult? result = PositionOf(report, position);
            bool flips = result is { Agrees: false } &&
                         !string.Equals(result.CSharpChosen, result.PythonChosen, StringComparison.Ordinal);

            if (exceeds)
            {
                exceeding.Add(position);
            }

            // A calculation divergence needs BOTH: the difference must be larger than the car's noise and it must move
            // the choice. A criterion divergence agrees on every sum, so the only thing that separates the candidates is
            // the listening, and the flip itself is what justifies the trial.
            bool diverges = criterion ? flips : exceeds && flips;
            if (!diverges)
            {
                continue;
            }

            divergent.Add(position);
            discriminating ??= CandidateDiffering(result, current, keys);
        }

        if (divergent.Count == 0)
        {
            // Two different reasons look the same from here, and the operator needs to know which one it was: a
            // difference the car cannot show, or one that cannot move the choice.
            string reason = exceeding.Count == 0
                ? "A divergência está dentro da repetibilidade medida: a diferença entre os motores não é maior do que " +
                  "duas medições do mesmo ajuste, então não há ensaio que a resolva. O candidato atual é mantido."
                : "A divergência não muda a escolha entre os candidatos: os dois motores apontam o mesmo candidato nas " +
                  "posições medidas. O candidato atual é mantido.";
            return NoTrial(reason, keys, current);
        }

        discriminating ??= CandidateDiffering(PositionOf(report, divergent[0]), current, keys);
        IReadOnlyList<GuidedMeasurementStep> steps = StepsOf(
            report, divergent, discriminating, criterion, repeatabilityDb, repeatabilityWidthOct);

        return new GuidedMeasurementPlan(
            TrialNeeded: true,
            Reason: ReasonOf(report.Divergence!.Value, divergent, exceeding, current, discriminating),
            DivergentPositions: Array.AsReadOnly(divergent.ToArray()),
            CandidateKeys: Array.AsReadOnly(keys.ToArray()),
            Steps: steps,
            DiscriminatingCandidateKey: discriminating,
            RequiresListening: criterion);
    }

    /// <summary>
    /// The repeatability a plan and a verdict are read with, refused when it cannot be one: a negative or non-finite
    /// repeatability would let any difference look decisive.
    /// </summary>
    /// <param name="repeatabilityDb">The level repeatability, in dB.</param>
    /// <param name="repeatabilityWidthOct">The width repeatability, in octaves.</param>
    /// <exception cref="GuidedDecisionRefusal">Either value is negative or not finite.</exception>
    public static void RequireRepeatability(double repeatabilityDb, double repeatabilityWidthOct)
    {
        if (!double.IsFinite(repeatabilityDb) || repeatabilityDb < 0.0)
        {
            throw new GuidedDecisionRefusal(
                GuidedDecisionCodes.InvalidRepeatabilityCode,
                "A repetibilidade medida em dB precisa ser um número finito maior ou igual a zero; recebi " +
                $"{Number(repeatabilityDb)} dB.");
        }

        if (!double.IsFinite(repeatabilityWidthOct) || repeatabilityWidthOct < 0.0)
        {
            throw new GuidedDecisionRefusal(
                GuidedDecisionCodes.InvalidRepeatabilityCode,
                "A repetibilidade medida em oitavas precisa ser um número finito maior ou igual a zero; recebi " +
                $"{Number(repeatabilityWidthOct)} oct.");
        }
    }

    /// <summary>
    /// The largest metric difference between the two engines at one position, in octaves and in dB. Zero when the
    /// position carries no comparable point, so a position nobody measured never looks divergent.
    /// </summary>
    /// <param name="report">The review's report.</param>
    /// <param name="position">"central", "esquerdo" or "direito".</param>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is null.</exception>
    public static (double WidthOct, double LossDb) DifferenceAt(PythonReviewReport report, string position)
    {
        ArgumentNullException.ThrowIfNull(report);

        double width = 0.0;
        double loss = 0.0;
        foreach (PythonReviewCandidateComparison candidate in report.Calculation)
        {
            foreach (PythonReviewPointComparison point in candidate.Points)
            {
                if (!string.Equals(point.Position, position, StringComparison.Ordinal))
                {
                    continue;
                }

                width = Math.Max(width, DifferenceOf(point, "widthOct"));
                loss = Math.Max(loss, DifferenceOf(point, "lossDb"));
            }
        }

        return (width, loss);
    }

    /// <summary>The position's result in the report; null when the report carries none.</summary>
    /// <param name="report">The review's report.</param>
    /// <param name="position">The position's name.</param>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is null.</exception>
    public static PythonReviewPositionResult? PositionOf(PythonReviewReport report, string position)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report.Positions.FirstOrDefault(entry =>
            string.Equals(entry.Position, position, StringComparison.Ordinal));
    }

    /// <summary>
    /// The fixed bench point of a position: the protocol's own centre (<see cref="BenchPointId"/>) when the position
    /// carries it, otherwise the first point of that position in the report's order. Null when the position carries no
    /// point at all.
    /// </summary>
    /// <param name="report">The review's report.</param>
    /// <param name="position">The position's name.</param>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is null.</exception>
    public static string? BenchPointOf(PythonReviewReport report, string position)
    {
        ArgumentNullException.ThrowIfNull(report);

        string? first = null;
        foreach (PythonReviewCandidateComparison candidate in report.Calculation)
        {
            foreach (PythonReviewPointComparison point in candidate.Points)
            {
                if (!string.Equals(point.Position, position, StringComparison.Ordinal))
                {
                    continue;
                }

                if (string.Equals(point.PointId, BenchPointId, StringComparison.Ordinal))
                {
                    return BenchPointId;
                }

                first ??= point.PointId;
            }
        }

        return first;
    }

    /// <summary>
    /// The point in <paramref name="position"/> where the two engines diverge the most for
    /// <paramref name="discriminating"/> after normalizing each metric by its measured repeatability (preferring
    /// points that actually exceed repeatability and handling zero tolerance explicitly; falling back to all
    /// candidates in that position, then <see cref="BenchPointOf"/>).
    /// </summary>
    public static string? DiscriminatingPointOf(
        PythonReviewReport report,
        string position,
        string? discriminating,
        double repeatabilityDb = 0.0,
        double repeatabilityWidthOct = 0.0)
    {
        ArgumentNullException.ThrowIfNull(report);

        static double Normalized(double diff, double tolerance)
        {
            if (!(diff > 0.0))
            {
                return 0.0;
            }

            return tolerance > 0.0 ? diff / tolerance : double.PositiveInfinity;
        }

        string? bestPoint = null;
        bool bestExceeds = false;
        double bestNormalized = 0.0;
        double bestRaw = 0.0;

        void ScanCandidate(PythonReviewCandidateComparison candidate)
        {
            foreach (PythonReviewPointComparison point in candidate.Points)
            {
                if (!string.Equals(point.Position, position, StringComparison.Ordinal))
                {
                    continue;
                }

                double widthDiff = DifferenceOf(point, "widthOct");
                double lossDiff = DifferenceOf(point, "lossDb");
                double raw = Math.Max(widthDiff, lossDiff);
                if (!(raw > 0.0))
                {
                    continue;
                }

                bool exceeds = widthDiff > repeatabilityWidthOct || lossDiff > repeatabilityDb;
                double normalized = Math.Max(
                    Normalized(widthDiff, repeatabilityWidthOct),
                    Normalized(lossDiff, repeatabilityDb));

                bool better = bestPoint is null ||
                              (exceeds && !bestExceeds) ||
                              (exceeds == bestExceeds &&
                               (normalized > bestNormalized ||
                                (normalized == bestNormalized && raw > bestRaw)));
                if (better)
                {
                    bestPoint = point.PointId;
                    bestExceeds = exceeds;
                    bestNormalized = normalized;
                    bestRaw = raw;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(discriminating))
        {
            foreach (PythonReviewCandidateComparison candidate in report.Calculation)
            {
                if (string.Equals(candidate.Key, discriminating, StringComparison.Ordinal))
                {
                    ScanCandidate(candidate);
                }
            }
        }

        if (bestPoint is null)
        {
            foreach (PythonReviewCandidateComparison candidate in report.Calculation)
            {
                ScanCandidate(candidate);
            }
        }

        return bestPoint ?? BenchPointOf(report, position);
    }

    private static GuidedMeasurementPlan NoTrial(string reason, List<string> keys, string? current) =>
        new(
            TrialNeeded: false,
            Reason: reason,
            DivergentPositions: Array.Empty<string>(),
            CandidateKeys: Array.AsReadOnly(keys.ToArray()),
            Steps: Array.Empty<GuidedMeasurementStep>(),
            DiscriminatingCandidateKey: null,
            RequiresListening: false);

    // The first trial the roadmap describes, then one sum per divergent position. The nearfield and solo steps are what
    // let the verdict separate emission next to the door, loss along the path and cancellation at the junction: without
    // them the measured sum says a mismatch exists but never where it was made.
    private static IReadOnlyList<GuidedMeasurementStep> StepsOf(
        PythonReviewReport report,
        List<string> divergent,
        string? discriminating,
        bool criterion,
        double repeatabilityDb,
        double repeatabilityWidthOct)
    {
        var steps = new List<GuidedMeasurementStep>();
        bool bass = string.Equals(report.JunctionClassName, BassJunctionName, StringComparison.Ordinal) ||
                    string.Equals(report.JunctionClassName, JunctionClass.Bass.Name, StringComparison.Ordinal);
        string? bench = BenchPointOf(report, "central") ?? BenchPointOf(report, divergent[0]);

        if (bass)
        {
            steps.Add(new GuidedMeasurementStep(
                "porta-esquerda",
                GuidedTrialKind.NearfieldDoor,
                GuidedWay.MidbassLeft,
                "porta-esquerda",
                null,
                discriminating,
                "Aproxime o microfone da porta esquerda, na altura do midbass, e meça o midbass esquerdo sozinho no " +
                "mesmo nível do outro lado.",
                Required: true));
            steps.Add(new GuidedMeasurementStep(
                "porta-direita",
                GuidedTrialKind.NearfieldDoor,
                GuidedWay.MidbassRight,
                "porta-direita",
                null,
                discriminating,
                "Aproxime o microfone da porta direita, na mesma distância da outra porta, e meça o midbass direito " +
                "sozinho no mesmo nível.",
                Required: true));

            if (bench is not null)
            {
                steps.Add(new GuidedMeasurementStep(
                    "banco-sub",
                    GuidedTrialKind.SoloSub,
                    GuidedWay.Subwoofer,
                    "central",
                    bench,
                    discriminating,
                    $"Com o microfone parado em {bench}, meça o subwoofer sozinho.",
                    Required: true));
                steps.Add(new GuidedMeasurementStep(
                    "banco-midbass-esquerdo",
                    GuidedTrialKind.SoloMidbass,
                    GuidedWay.MidbassLeft,
                    "central",
                    bench,
                    discriminating,
                    $"Sem mover o microfone de {bench}, meça o midbass esquerdo sozinho.",
                    Required: true));
                steps.Add(new GuidedMeasurementStep(
                    "banco-midbass-direito",
                    GuidedTrialKind.SoloMidbass,
                    GuidedWay.MidbassRight,
                    "central",
                    bench,
                    discriminating,
                    $"Sem mover o microfone de {bench}, meça o midbass direito sozinho.",
                    Required: true));
                steps.Add(new GuidedMeasurementStep(
                    "banco-soma",
                    GuidedTrialKind.Sum,
                    GuidedWay.Sum,
                    "central",
                    bench,
                    discriminating,
                    $"Sem mover o microfone de {bench}, meça a soma do subwoofer com os midbasses no candidato " +
                    $"{discriminating}.",
                    Required: true));
            }
        }

        // One sum per divergent position: select the point where the engines actually diverge for the discriminating
        // candidate. If the bass first trial already measured that exact point at the bench, do not duplicate it; if
        // the divergence lives at another point (e.g. p1 while bench is p5), keep both so the trial separates them.
        foreach (string position in divergent)
        {
            string? point = criterion
                ? BenchPointOf(report, position)
                : DiscriminatingPointOf(report, position, discriminating, repeatabilityDb, repeatabilityWidthOct);
            if (point is null)
            {
                continue;
            }

            if (string.Equals(position, "central", StringComparison.Ordinal) && bass && bench is not null &&
                string.Equals(point, bench, StringComparison.Ordinal))
            {
                continue;
            }

            string id = string.Create(CultureInfo.InvariantCulture, $"soma-{position}");
            steps.Add(new GuidedMeasurementStep(
                id,
                GuidedTrialKind.Sum,
                GuidedWay.Sum,
                position,
                point,
                discriminating,
                criterion
                    ? $"Meça a soma em {point} (posição {position}) e ouça o A/B nivelado entre o candidato atual e " +
                      $"{discriminating}."
                    : $"Meça a soma em {point} (posição {position}) no candidato {discriminating}: é onde os motores " +
                      "preveem resultados diferentes.",
                Required: true));
        }

        return Array.AsReadOnly(steps.ToArray());
    }

    private static string ReasonOf(
        PythonReviewDivergenceKind kind,
        List<string> divergent,
        List<string> exceeding,
        string? current,
        string? discriminating)
    {
        string positions = PtBr.List(divergent);
        string header = kind == PythonReviewDivergenceKind.Calculation
            ? $"Os motores divergem no cálculo em {positions}, acima da repetibilidade medida"
            : $"Os motores concordam na soma e discordam no critério em {positions}";
        string tail = string.IsNullOrWhiteSpace(discriminating) || string.Equals(discriminating, current, StringComparison.Ordinal)
            ? "O ensaio mede as posições divergentes para confirmar o candidato atual."
            : $"O ensaio mede as posições divergentes para decidir entre o candidato atual ({current}) e {discriminating}.";
        string within = exceeding.Count == 0 && kind == PythonReviewDivergenceKind.Criterion
            ? " A diferença de soma fica dentro da repetibilidade; o que decide é a escuta A/B nivelada."
            : string.Empty;
        return $"{header}.{within} {tail}";
    }

    // The candidate the trial must decide on: the engine's choice that is NOT the current candidate, at the first
    // divergent position. Null when both engines already name the current one.
    private static string? CandidateDiffering(
        PythonReviewPositionResult? position, string? current, List<string> keys)
    {
        if (position is null)
        {
            return keys.Count > 1 && !string.Equals(keys[0], current, StringComparison.Ordinal) ? keys[0] : null;
        }

        if (!string.IsNullOrWhiteSpace(position.PythonChosen) &&
            !string.Equals(position.PythonChosen, current, StringComparison.Ordinal))
        {
            return position.PythonChosen;
        }

        if (!string.IsNullOrWhiteSpace(position.CSharpChosen) &&
            !string.Equals(position.CSharpChosen, current, StringComparison.Ordinal))
        {
            return position.CSharpChosen;
        }

        return null;
    }

    private static double DifferenceOf(PythonReviewPointComparison point, string metric)
    {
        foreach (PythonReviewMetricComparison comparison in point.Metrics)
        {
            if (string.Equals(comparison.Metric, metric, StringComparison.Ordinal) &&
                comparison.Difference is { } difference &&
                double.IsFinite(difference))
            {
                return Math.Abs(difference);
            }
        }

        return 0.0;
    }

    private static string Number(double value) => Tuning.PtBr.Number(value, 2);
}
