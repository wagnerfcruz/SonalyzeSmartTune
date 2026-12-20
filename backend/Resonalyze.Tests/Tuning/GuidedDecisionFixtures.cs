using Resonalyze.Tuning.Review;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The reports and records the T30 tests read (T30): a T29 report built by hand, so a divergence is stated exactly
/// instead of being produced by a Python process, and the guided records the plan and the verdict are exercised on.
/// </summary>
internal static class GuidedDecisionFixtures
{
    /// <summary>One candidate's reading at one point: the three metrics the guided flow compares.</summary>
    /// <param name="candidate">The candidate's key.</param>
    /// <param name="pointId">The microphone point.</param>
    /// <param name="position">"central", "esquerdo" or "direito".</param>
    /// <param name="csharpWidth">The C# width, in octaves.</param>
    /// <param name="pythonWidth">The Python width, in octaves.</param>
    /// <param name="csharpLoss">The C# loss, in dB.</param>
    /// <param name="pythonLoss">The Python loss, in dB.</param>
    internal sealed record Reading(
        string Candidate,
        string PointId,
        string Position,
        double CSharpWidth,
        double PythonWidth,
        double CSharpLoss,
        double PythonLoss)
    {
        /// <summary>True when every metric agrees to the T29 tolerance.</summary>
        public bool Agrees => Math.Abs(CSharpWidth - PythonWidth) <= 1e-3 && Math.Abs(CSharpLoss - PythonLoss) <= 1e-3;
    }

    /// <summary>A report with no divergence: both engines read every point the same.</summary>
    internal static PythonReviewReport AgreeingReport(params Reading[] readings) =>
        Report(_ => null, readings, Array.Empty<PythonReviewPositionResult>());

    /// <summary>
    /// A report whose engines disagree on the metrics at the given points, with the given per-position choices. The
    /// divergence kind is the criterion's when the sums agree and only the order differs, and the calculation's
    /// otherwise — exactly as the T29 report classifies it.
    /// </summary>
    internal static PythonReviewReport DivergingReport(
        PythonReviewDivergenceKind kind,
        IReadOnlyList<Reading> readings,
        IReadOnlyList<PythonReviewPositionResult> positions) =>
        Report(_ => kind, readings.ToArray(), positions);

    /// <summary>A report where the bench did not answer.</summary>
    internal static PythonReviewReport UnavailableReport() => new(
        PythonReviewStatus.Unavailable,
        "O revisor Python não está disponível: o interpretador não foi encontrado.",
        PythonReviewInput.CurrentVersion,
        "grave",
        PythonReviewTolerances.Default,
        Array.Empty<PythonReviewCandidateComparison>(),
        new PythonReviewCriterionStage(
            Array.Empty<string>(), Array.Empty<string>(), null, null, false, Compared: false),
        Array.Empty<PythonReviewPositionResult>(),
        Divergence: null,
        PythonReview.CSharpCriterionText,
        PythonReview.PythonCriterionText,
        PythonReview.SharedOriginText,
        0.0);

    /// <summary>One position's result with both engines' choices.</summary>
    internal static PythonReviewPositionResult Position(
        string position, string? csharp, string? python) =>
        new(
            position,
            csharp is null ? Array.Empty<string>() : new[] { csharp },
            python is null ? Array.Empty<string>() : new[] { python },
            csharp,
            python,
            string.Equals(csharp, python, StringComparison.Ordinal),
            WithinTolerance: true);

    /// <summary>
    /// A guided record opened from a plan and predictions, with the given repeatability. The candidate under trial is the
    /// first candidate's key unless another is named.
    /// </summary>
    internal static GuidedDecisionRecord Record(
        GuidedMeasurementPlan plan,
        GuidedPredictionSnapshot predictions,
        string candidateKey,
        double repeatabilityDb = 0.5,
        double repeatabilityWidthOct = 0.05,
        string id = "guided-1",
        DateTimeOffset? createdUtc = null) =>
        new(
            id,
            "r0",
            "v0",
            candidateKey,
            createdUtc ?? new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero),
            FinalizedUtc: null,
            repeatabilityDb,
            repeatabilityWidthOct,
            predictions,
            plan,
            Array.Empty<GuidedMeasurement>(),
            Ab: null,
            Outcome: null);

    /// <summary>
    /// The trial the first case exercises: a calculation divergence that flips the choice at the bench's centre, so the
    /// plan asks for the whole first trial (both doors, the ways alone and the sum at a fixed point).
    /// </summary>
    internal static GuidedDecisionRecord Trial(string id = "guided-1", DateTimeOffset? createdUtc = null)
    {
        PythonReviewReport report = DivergingReport(
            PythonReviewDivergenceKind.Calculation,
            new[]
            {
                new Reading("a", "p5", "central", 0.60, 1.05, -0.5, -3.0),
                new Reading("b", "p5", "central", 0.70, 1.15, -0.6, -3.1)
            },
            new[]
            {
                Position("central", "a", "b"),
                Position("esquerdo", "a", "a"),
                Position("direito", "a", "a")
            });

        GuidedMeasurementPlan plan = GuidedMeasurementPlanner.Plan(
            report, repeatabilityDb: 0.5, repeatabilityWidthOct: 0.05, currentCandidateKey: "a");
        return Record(plan, GuidedPredictionSnapshot.FromReport(report, "a"), "a", id: id, createdUtc: createdUtc);
    }

    /// <summary>One measurement of a step, at the given level and with the metrics the verdict reads.</summary>
    internal static GuidedMeasurement Measurement(
        GuidedMeasurementStep step, double levelDb, double? widthOct = null, double? lossDb = null) =>
        new(step.Id, step.Kind, step.Way, step.Position, step.CandidateKey, levelDb, widthOct, lossDb, null, null);

    /// <summary>Every required measurement of a plan, at one level, so a record can be finalized.</summary>
    internal static GuidedDecisionRecord WithAllSteps(GuidedDecisionRecord record, double levelDb = 0.0)
    {
        GuidedDecisionRecord result = record;
        foreach (GuidedMeasurementStep step in record.Plan.RequiredSteps)
        {
            result = result.WithMeasurement(Measurement(step, levelDb));
        }

        return result;
    }

    private static PythonReviewReport Report(
        Func<PythonReviewDivergenceKind?, PythonReviewDivergenceKind?> divergence,
        IReadOnlyList<Reading> readings,
        IReadOnlyList<PythonReviewPositionResult> positions)
    {
        var byCandidate = new Dictionary<string, List<Reading>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (Reading reading in readings)
        {
            if (!byCandidate.TryGetValue(reading.Candidate, out List<Reading>? list))
            {
                list = new List<Reading>();
                byCandidate[reading.Candidate] = list;
                order.Add(reading.Candidate);
            }

            list.Add(reading);
        }

        var calculation = new List<PythonReviewCandidateComparison>(order.Count);
        bool allAgree = true;
        foreach (string key in order)
        {
            var points = new List<PythonReviewPointComparison>(byCandidate[key].Count);
            bool candidateAgrees = true;
            foreach (Reading reading in byCandidate[key])
            {
                var metrics = new List<PythonReviewMetricComparison>
                {
                    Metric("widthOct", reading.CSharpWidth, reading.PythonWidth, 1e-3),
                    Metric("lossDb", reading.CSharpLoss, reading.PythonLoss, 1e-3),
                    Metric("dipDb", -3.0, -3.0, 1e-3)
                };
                bool within = reading.Agrees;
                candidateAgrees &= within;
                points.Add(new PythonReviewPointComparison(
                    reading.Position == "direito" ? "direito" : "esquerdo",
                    reading.PointId,
                    reading.Position,
                    Array.AsReadOnly(metrics.ToArray()),
                    new PythonReviewCurveComparison(0.0, 1, 0, 1e-6, WithinTolerance: true),
                    new PythonReviewCurveComparison(0.0, 1, 0, 1e-3, WithinTolerance: true),
                    within));
            }

            allAgree &= candidateAgrees;
            calculation.Add(new PythonReviewCandidateComparison(
                key,
                Array.AsReadOnly(new[]
                {
                    Metric("marginOct", 0.4, 0.4, 1e-3),
                    Metric("worstWidthOct", 0.8, 0.8, 1e-3)
                }),
                Array.AsReadOnly(points.ToArray()),
                candidateAgrees));
        }

        PythonReviewDivergenceKind? kind = divergence(null);
        return new PythonReviewReport(
            PythonReviewStatus.Ok,
            null,
            PythonReviewInput.CurrentVersion,
            "grave",
            PythonReviewTolerances.Default,
            Array.AsReadOnly(calculation.ToArray()),
            new PythonReviewCriterionStage(
                order,
                order,
                order.Count > 0 ? order[0] : null,
                order.Count > 0 ? order[0] : null,
                Agrees: true,
                Compared: allAgree),
            positions,
            kind,
            PythonReview.CSharpCriterionText,
            PythonReview.PythonCriterionText,
            PythonReview.SharedOriginText,
            12.0);
    }

    private static PythonReviewMetricComparison Metric(string name, double csharp, double python, double tolerance)
    {
        double difference = Math.Abs(csharp - python);
        return new PythonReviewMetricComparison(
            name, csharp, python, difference, tolerance, difference <= tolerance);
    }
}