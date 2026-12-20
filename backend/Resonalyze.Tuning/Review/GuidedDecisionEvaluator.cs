using System.Globalization;

namespace Resonalyze.Tuning.Review;

/// <summary>
/// The guided decision's evaluator (T30): it confronts the predictions recorded BEFORE the presets were applied with the
/// measured sums and the levelled A/B, and classifies the outcome. It never forces a winner: a difference inside the
/// measured repeatability, a missing step, or a listening inside the residual the trim could not remove all end as a tie
/// or as inconclusive, with the reason written out.
/// </summary>
/// <remarks>
/// The evidence is read in the plan's own terms. A <see cref="GuidedTrialKind.Sum"/> step measures the junction the two
/// engines predicted, so it is what confronts a prediction with reality. The nearfield and solo steps do not decide the
/// candidate; they separate WHERE a bass mismatch was made, which is the first trial's other job — emission next to the
/// door, loss along the path to the bench, or cancellation at the junction.
/// </remarks>
public static class GuidedDecisionEvaluator
{
    /// <summary>
    /// Evaluates the decision the record describes. The record's predictions are never re-read from the car: they were
    /// written before the presets were applied, and the whole point of the trial is to compare them with what the
    /// microphone then measured.
    /// </summary>
    /// <param name="record">The decision, with its plan and its control measurements.</param>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is null.</exception>
    public static GuidedDecisionOutcome Evaluate(GuidedDecisionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        IReadOnlyList<string> missing = MissingStepsOf(record);
        if (missing.Count > 0)
        {
            return new GuidedDecisionOutcome(
                GuidedVerdict.Inconclusive,
                "Faltam medições obrigatórias do plano: " + PtBr.List(missing) + ". A decisão fica inconclusiva até " +
                "que elas sejam anexadas.",
                CorrectEngine: null,
                ErringEngine: null,
                RecommendedCandidateKey: null,
                Cause: GuidedCauseKind.None,
                CauseExplanation: null,
                MissingSteps: missing,
                Readings: Array.Empty<GuidedMetricReading>());
        }

        var readings = new List<GuidedMetricReading>();
        var errors = new EngineErrors();

        foreach (GuidedMeasurementStep step in record.Plan.Steps)
        {
            if (step.Kind != GuidedTrialKind.Sum)
            {
                continue;
            }

            GuidedMeasurement? measurement = record.MeasurementOf(step.Id);
            if (measurement is null)
            {
                continue;
            }

            // The measurement belongs to the candidate that was ACTUALLY dialled for it, never to whichever candidate
            // each engine happened to prefer. When the engines choose differently, reading each engine's favourite
            // would confront the physical sum of one candidate with the other's prediction — and could mark both
            // engines wrong on a sum one of them predicted exactly.
            string? key = measurement.CandidateKey ?? step.CandidateKey ?? record.Plan.DiscriminatingCandidateKey ??
                          record.CandidateKey;
            GuidedCandidatePrediction? prediction = record.Predictions.CandidateOf(key);
            if (prediction is null)
            {
                continue;
            }

            Read(prediction, GuidedEngine.CSharp, measurement, step, record, readings, errors);
            Read(prediction, GuidedEngine.Python, measurement, step, record, readings, errors);
        }

        (GuidedCauseKind cause, string? causeText) = CauseOf(record);

        if (errors.CSharpReadings == 0 && errors.PythonReadings == 0)
        {
            // The plan asked for no sum at all — a criterion divergence whose only evidence is the listening.
            return ListeningOutcome(record, readings, cause, causeText);
        }

        bool csharpFits = errors.CSharpReadings > 0 && !errors.CSharpExceeds;
        bool pythonFits = errors.PythonReadings > 0 && !errors.PythonExceeds;

        if (csharpFits && pythonFits)
        {
            return SumAgreesOutcome(record, readings, cause, causeText);
        }

        if (csharpFits != pythonFits)
        {
            GuidedEngine correct = csharpFits ? GuidedEngine.CSharp : GuidedEngine.Python;
            GuidedEngine erring = csharpFits ? GuidedEngine.Python : GuidedEngine.CSharp;
            string engineName = correct == GuidedEngine.CSharp ? "C#" : "Python";
            string erringName = erring == GuidedEngine.CSharp ? "C#" : "Python";

            // The recommendation is the CONFIRMED engine's own choice, never the candidate that was measured. The
            // measurement is what proves that engine right; the candidate the trial dialled is often the one the
            // refuted engine preferred, and recommending it would name the loser — and report a change the evidence
            // does not support. Only when the winning engine named no candidate does the one under trial stand.
            string? chosen = csharpFits ? record.Predictions.CSharpChosen : record.Predictions.PythonChosen;
            return new GuidedDecisionOutcome(
                GuidedVerdict.RevealedEngineError,
                $"A soma medida em {PtBr.List(PositionsOf(record))} confirma a previsão do motor {engineName} e " +
                $"refuta a do motor {erringName} além da repetibilidade de {PtBr.Number(record.RepeatabilityDb, 2)} dB e " +
                $"{PtBr.Number(record.RepeatabilityWidthOct, 2)} oct. A divergência era de cálculo, não de critério: " +
                (string.IsNullOrWhiteSpace(chosen)
                    ? $"vale a escolha do motor {engineName}, que é a do candidato em uso."
                    : $"vale a escolha do motor {engineName}, o candidato {chosen}."),
                CorrectEngine: correct,
                ErringEngine: erring,
                RecommendedCandidateKey: string.IsNullOrWhiteSpace(chosen) ? record.CandidateKey : chosen,
                Cause: cause,
                CauseExplanation: causeText,
                MissingSteps: Array.Empty<string>(),
                Readings: Array.AsReadOnly(readings.ToArray()));
        }

        return new GuidedDecisionOutcome(
            GuidedVerdict.RevealedEngineError,
            $"Nenhuma das duas previsões sobreviveu à soma medida além da repetibilidade de " +
            $"{PtBr.Number(record.RepeatabilityDb, 2)} dB e {PtBr.Number(record.RepeatabilityWidthOct, 2)} oct: o " +
            "ensaio revelou que as duas implementações erram a soma neste caso, e nenhuma escolha é recomendada.",
            CorrectEngine: null,
            ErringEngine: null,
            RecommendedCandidateKey: null,
            Cause: cause,
            CauseExplanation: causeText,
            MissingSteps: Array.Empty<string>(),
            Readings: Array.AsReadOnly(readings.ToArray()));
    }

    /// <summary>The required steps of the plan that carry no measurement, in Portuguese and in the plan's order.</summary>
    /// <param name="record">The decision.</param>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is null.</exception>
    public static IReadOnlyList<string> MissingStepsOf(GuidedDecisionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var missing = new List<string>();
        foreach (GuidedMeasurementStep step in record.Plan.RequiredSteps)
        {
            if (record.MeasurementOf(step.Id) is null)
            {
                missing.Add($"{step.Description} (etapa {step.Id})");
            }
        }

        return Array.AsReadOnly(missing.ToArray());
    }

    /// <summary>
    /// Separates where a bass mismatch was made, from the first trial's own readings: the emission next to the door, the
    /// loss along the path to the bench, or the cancellation at the junction. Returns
    /// <see cref="GuidedCauseKind.None"/> when the steps are not all there or when nothing explains the difference.
    /// </summary>
    /// <param name="record">The decision.</param>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is null.</exception>
    public static (GuidedCauseKind Cause, string? Explanation) CauseOf(GuidedDecisionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        GuidedMeasurement? doorLeft = record.MeasurementOf("porta-esquerda");
        GuidedMeasurement? doorRight = record.MeasurementOf("porta-direita");
        GuidedMeasurement? sub = record.MeasurementOf("banco-sub");
        GuidedMeasurement? midbassLeft = record.MeasurementOf("banco-midbass-esquerdo");
        GuidedMeasurement? midbassRight = record.MeasurementOf("banco-midbass-direito");
        GuidedMeasurement? sum = record.MeasurementOf("banco-soma");
        if (doorLeft is null || doorRight is null || sub is null ||
            midbassLeft is null || midbassRight is null || sum is null)
        {
            return (GuidedCauseKind.None, null);
        }

        double repeat = record.RepeatabilityDb;
        double doorAsymmetry = Math.Abs(doorLeft.LevelDb - doorRight.LevelDb);
        if (doorAsymmetry > repeat)
        {
            return (
                GuidedCauseKind.DoorEmission,
                $"A emissão junto às portas já difere: {PtBr.Number(doorLeft.LevelDb, 2)} dB à esquerda e " +
                $"{PtBr.Number(doorRight.LevelDb, 2)} dB à direita, uma assimetria de " +
                $"{PtBr.Number(doorAsymmetry, 2)} dB acima da repetibilidade de {PtBr.Number(repeat, 2)} dB. A " +
                "diferença nasce no próprio driver ou na porta, antes do trajeto.");
        }

        double leftPath = doorLeft.LevelDb - midbassLeft.LevelDb;
        double rightPath = doorRight.LevelDb - midbassRight.LevelDb;
        double pathAsymmetry = Math.Abs(leftPath - rightPath);
        if (pathAsymmetry > repeat)
        {
            return (
                GuidedCauseKind.PathLoss,
                $"As portas emitem no mesmo nível, mas o trajeto até o banco perde diferente: o midbass esquerdo perde " +
                $"{PtBr.Number(leftPath, 2)} dB da porta ao microfone e o direito perde " +
                $"{PtBr.Number(rightPath, 2)} dB, uma diferença de {PtBr.Number(pathAsymmetry, 2)} dB acima da " +
                "repetibilidade. A perda está no caminho, não na emissão.");
        }

        double powerSum = PowerSumDb(sub.LevelDb, midbassLeft.LevelDb, midbassRight.LevelDb);
        double cancellation = powerSum - sum.LevelDb;
        if (cancellation > repeat)
        {
            return (
                GuidedCauseKind.JunctionCancellation,
                $"As duas vias chegam ao banco, mas a soma perde {PtBr.Number(cancellation, 2)} dB em relação à soma de " +
                $"potência das vias isoladas ({PtBr.Number(powerSum, 2)} dB previstos contra " +
                $"{PtBr.Number(sum.LevelDb, 2)} dB medidos): o cancelamento está na junção.");
        }

        return (GuidedCauseKind.None, null);
    }

    // The comparison of one prediction with one measured sum at one position: the width and the loss, each against its
    // own repeatability. A metric either side cannot read is not compared, so a missing number never counts as a match.
    private static void Read(
        GuidedCandidatePrediction? prediction,
        GuidedEngine engine,
        GuidedMeasurement measurement,
        GuidedMeasurementStep step,
        GuidedDecisionRecord record,
        ICollection<GuidedMetricReading> readings,
        EngineErrors errors)
    {
        if (prediction is null)
        {
            return;
        }

        // The step's own point wins when it has one: a plan that measured p2 is compared with the prediction at p2, not
        // with whichever point of the same ear group happened to come first. The position is the fallback, for a step
        // that names no point (a nearfield reading) or a prediction that does not carry that exact point.
        GuidedPointPrediction? point = step.PointId is { } pointId
            ? prediction.Points.FirstOrDefault(entry =>
                string.Equals(entry.PointId, pointId, StringComparison.Ordinal))
            : null;
        point ??= prediction.Points.FirstOrDefault(entry =>
            string.Equals(entry.Position, step.Position, StringComparison.Ordinal));
        if (point is null)
        {
            return;
        }

        int before = readings.Count;
        bool exceeds = false;
        Add("widthOct", engine, engine == GuidedEngine.CSharp ? point.CSharpWidthOct : point.PythonWidthOct,
            measurement.WidthOct, record.RepeatabilityWidthOct, readings, ref exceeds);
        Add("lossDb", engine, engine == GuidedEngine.CSharp ? point.CSharpLossDb : point.PythonLossDb,
            measurement.LossDb, record.RepeatabilityDb, readings, ref exceeds);

        // A metric either side cannot read is no evidence at all: it neither fits nor fails, and the engine is not
        // counted as having been compared. Counting an absent prediction as a failure would turn a capture nobody read
        // the metrics on into an engine error the trial never found.
        if (readings.Count == before)
        {
            return;
        }

        if (engine == GuidedEngine.CSharp)
        {
            errors.CSharpReadings++;
            errors.CSharpExceeds |= exceeds;
        }
        else
        {
            errors.PythonReadings++;
            errors.PythonExceeds |= exceeds;
        }
    }

    private static void Add(
        string metric,
        GuidedEngine engine,
        double? predicted,
        double? measured,
        double tolerance,
        ICollection<GuidedMetricReading> readings,
        ref bool exceeds)
    {
        if (predicted is not { } p || measured is not { } m || !double.IsFinite(p) || !double.IsFinite(m))
        {
            return;
        }

        double difference = Math.Abs(p - m);
        bool within = difference <= tolerance;
        if (!within)
        {
            exceeds = true;
        }

        readings.Add(new GuidedMetricReading(metric, engine, p, m, difference, tolerance, within));
    }

    // Both engines' predictions fit the measured sum: the trial cannot tell them apart. The choice is then the sum's
    // own, and the listening only breaks a tie the sums left open.
    private static GuidedDecisionOutcome SumAgreesOutcome(
        GuidedDecisionRecord record,
        List<GuidedMetricReading> readings,
        GuidedCauseKind cause,
        string? causeText)
    {
        string? csharp = record.Predictions.CSharpChosen;
        string? python = record.Predictions.PythonChosen;
        bool sameChoice = !string.IsNullOrWhiteSpace(csharp) &&
                          string.Equals(csharp, python, StringComparison.Ordinal);

        if (sameChoice)
        {
            string chosen = csharp!;
            bool keeps = string.Equals(chosen, record.CandidateKey, StringComparison.Ordinal);
            return new GuidedDecisionOutcome(
                keeps ? GuidedVerdict.KeptOriginal : GuidedVerdict.ConfirmedChange,
                $"As duas previsões coincidem com a soma medida dentro da repetibilidade, e os dois motores apontam o " +
                $"candidato {chosen}. " +
                (keeps
                    ? "O candidato atual fica confirmado."
                    : "A mudança para esse candidato fica confirmada pela medição."),
                CorrectEngine: null,
                ErringEngine: null,
                RecommendedCandidateKey: chosen,
                Cause: cause,
                CauseExplanation: causeText,
                MissingSteps: Array.Empty<string>(),
                Readings: Array.AsReadOnly(readings.ToArray()));
        }

        // The engines agree on the sum but not on the candidate, or one of them named none: the sums cannot decide. The
        // levelled listening is then the only evidence left — and only when it is conclusive; a preference inside the
        // residual is not evidence, and forcing one would be inventing it.
        if (record.Ab is { IsConclusive: true })
        {
            return ListeningOutcome(record, readings, cause, causeText);
        }

        return new GuidedDecisionOutcome(
            GuidedVerdict.Tie,
            $"As duas previsões coincidem com a soma medida dentro da repetibilidade de " +
            $"{PtBr.Number(record.RepeatabilityDb, 2)} dB e {PtBr.Number(record.RepeatabilityWidthOct, 2)} oct, então a " +
            $"soma não separa os candidatos {Describe(record.Predictions.CSharpChosen, record.Predictions.PythonChosen)}. " +
            "Um empate é registrado em vez de forçar um vencedor; a escuta A/B nivelada é o que pode desempatar.",
            CorrectEngine: null,
            ErringEngine: null,
            RecommendedCandidateKey: null,
            Cause: cause,
            CauseExplanation: causeText,
            MissingSteps: Array.Empty<string>(),
            Readings: Array.AsReadOnly(readings.ToArray()));
    }

    // The plan asked for no sum: the only evidence is the levelled listening, which is what a criterion divergence
    // needs. A listening inside the residual the trim left is not evidence.
    private static GuidedDecisionOutcome ListeningOutcome(
        GuidedDecisionRecord record,
        List<GuidedMetricReading> readings,
        GuidedCauseKind cause,
        string? causeText)
    {
        GuidedAbResult? ab = record.Ab;
        string discriminating = record.Plan.DiscriminatingCandidateKey ?? record.CandidateKey;

        if (ab is null)
        {
            return new GuidedDecisionOutcome(
                GuidedVerdict.Inconclusive,
                "O plano pede a escuta A/B nivelada e ela não foi registrada. Sem a escuta, a divergência de critério " +
                "não pode ser decidida: a decisão fica inconclusiva.",
                CorrectEngine: null,
                ErringEngine: null,
                RecommendedCandidateKey: null,
                Cause: cause,
                CauseExplanation: causeText,
                MissingSteps: Array.AsReadOnly(new[]
                {
                    "a escuta A/B nivelada entre o candidato atual e " + discriminating
                }),
                Readings: Array.AsReadOnly(readings.ToArray()));
        }

        if (!ab.IsConclusive)
        {
            // The reason names the one thing that failed — no preference, too few switches, no valid levelling, a clamped
            // cut, or a level difference above the loudness tolerance — so the operator knows what to redo.
            return new GuidedDecisionOutcome(
                GuidedVerdict.Tie,
                $"A escuta A/B não separou os candidatos: {PtBr.Number(ab.Comparisons)} troca(s), diferença de nível " +
                $"{PtBr.Number(ab.LevelDifferenceDb, 2)} dB e resíduo de nivelamento {PtBr.Number(ab.ResidualDb, 2)} dB. " +
                $"A escuta não vale como evidência porque {ab.InconclusiveReason}. " +
                "Um empate é registrado em vez de forçar um vencedor.",
                CorrectEngine: null,
                ErringEngine: null,
                RecommendedCandidateKey: null,
                Cause: cause,
                CauseExplanation: causeText,
                MissingSteps: Array.Empty<string>(),
                Readings: Array.AsReadOnly(readings.ToArray()));
        }

        bool prefersDiscriminating = string.Equals(
            ab.PreferredCandidateKey, discriminating, StringComparison.Ordinal);
        bool prefersCurrent = string.Equals(ab.PreferredCandidateKey, record.CandidateKey, StringComparison.Ordinal);
        string? recommended = prefersDiscriminating ? discriminating : prefersCurrent ? record.CandidateKey : null;
        if (recommended is null)
        {
            return new GuidedDecisionOutcome(
                GuidedVerdict.Tie,
                $"A escuta A/B preferiu o candidato {ab.PreferredCandidateKey}, que não é nem o atual " +
                $"({record.CandidateKey}) nem o ensaiado ({discriminating}): o resultado não decide entre os dois e um " +
                "empate é registrado.",
                CorrectEngine: null,
                ErringEngine: null,
                RecommendedCandidateKey: null,
                Cause: cause,
                CauseExplanation: causeText,
                MissingSteps: Array.Empty<string>(),
                Readings: Array.AsReadOnly(readings.ToArray()));
        }

        return new GuidedDecisionOutcome(
            prefersCurrent ? GuidedVerdict.KeptOriginal : GuidedVerdict.ConfirmedChange,
            $"A escuta A/B nivelada preferiu o candidato {recommended} em {PtBr.Number(ab.Comparisons)} troca(s), com as " +
            $"variantes a {PtBr.Number(ab.LevelDifferenceDb, 2)} dB de diferença e resíduo de " +
            $"{PtBr.Number(ab.ResidualDb, 2)} dB, ambos dentro da tolerância de igualdade de " +
            $"{PtBr.Number(GuidedAbResult.LoudnessToleranceDb, 2)} dB. " +
            (prefersCurrent
                ? "O candidato atual fica confirmado."
                : "A mudança para o candidato ensaiado fica confirmada com benefício."),
            CorrectEngine: null,
            ErringEngine: null,
            RecommendedCandidateKey: recommended,
            Cause: cause,
            CauseExplanation: causeText,
            MissingSteps: Array.Empty<string>(),
            Readings: Array.AsReadOnly(readings.ToArray()));
    }

    private static string Describe(string? csharp, string? python) => (csharp, python) switch
    {
        (null, null) => "em disputa",
        (null, { } p) => $"em disputa (o Python escolheu {p})",
        ({ } c, null) => $"em disputa (o C# escolheu {c})",
        ({ } c, { } p) when string.Equals(c, p, StringComparison.Ordinal) => c,
        ({ } c, { } p) => $"{c} (C#) e {p} (Python)"
    };

    // The power sum of the levels, in dB: 10·log10(Σ10^(L/10)). A level that is not finite is left out, so a missing
    // reading never contributes energy that was not measured.
    private static double PowerSumDb(params double[] levels)
    {
        double power = 0.0;
        foreach (double level in levels)
        {
            if (double.IsFinite(level))
            {
                power += Math.Pow(10.0, level / 10.0);
            }
        }

        return power > 0.0 ? 10.0 * Math.Log10(power) : double.NaN;
    }

    private static string Number(double value) => Tuning.PtBr.Number(value, 2);

    // Which engine's predictions fit the measured sums, and whether either could be read at all.
    private sealed class EngineErrors
    {
        public int CSharpReadings { get; set; }

        public int PythonReadings { get; set; }

        public bool CSharpExceeds { get; set; }

        public bool PythonExceeds { get; set; }
    }

    // The positions the decision measured sums at, in the plan's order and without repeats. A plan with no sum still
    // reads as the bench's centre, so the verdict's text always names a position.
    private static IReadOnlyList<string> PositionsOf(GuidedDecisionRecord record)
    {
        var positions = new List<string>();
        foreach (GuidedMeasurementStep step in record.Plan.Steps)
        {
            if (step.Kind == GuidedTrialKind.Sum && !positions.Contains(step.Position, StringComparer.Ordinal))
            {
                positions.Add(step.Position);
            }
        }

        return positions.Count > 0 ? positions : new List<string> { "central" };
    }
}
