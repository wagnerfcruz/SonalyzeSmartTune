using Resonalyze.Tuning.Review;
using Resonalyze.Tuning.Verification;
using Xunit;
using static Resonalyze.Tests.Tuning.GuidedDecisionFixtures;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T30 domain: when a trial is needed at all, exactly what it asks the operator to measure, and how the verdict is
/// reached. The reports are built by hand, so each rule is exercised on a divergence stated exactly instead of on
/// whatever a Python process happened to answer.
/// </summary>
public sealed class GuidedDecisionDomainTests
{
    // A divergence inside the measured repeatability is not something the car can show: two runs of the same
    // configuration already differ by that much. No trial is asked for, and the current candidate is kept.
    [Fact]
    public void ADivergenceInsideTheRepeatability_NeedsNoTrial()
    {
        PythonReviewReport report = DivergingReport(
            PythonReviewDivergenceKind.Calculation,
            new[]
            {
                new Reading("a", "p5", "central", 0.80, 0.80, -1.0, -1.0),
                new Reading("a", "p2", "esquerdo", 0.80, 0.82, -1.0, -1.2),
                new Reading("b", "p5", "central", 0.90, 0.90, -1.5, -1.5),
                new Reading("b", "p2", "esquerdo", 0.90, 0.92, -1.5, -1.7)
            },
            new[]
            {
                Position("central", "a", "a"),
                Position("esquerdo", "a", "b"),
                Position("direito", "a", "a")
            });

        GuidedMeasurementPlan plan = GuidedMeasurementPlanner.Plan(
            report, repeatabilityDb: 0.5, repeatabilityWidthOct: 0.05, currentCandidateKey: "a");

        Assert.False(plan.TrialNeeded);
        Assert.Empty(plan.Steps);
        Assert.Null(plan.DiscriminatingCandidateKey);
        Assert.Contains("repetibilidade", plan.Reason, StringComparison.OrdinalIgnoreCase);
    }

    // A divergence that exceeds the repeatability but leaves both engines on the same candidate cannot change the
    // decision either: the trial would measure a difference that does not move the choice.
    [Fact]
    public void ADivergenceThatDoesNotChangeTheChoice_NeedsNoTrial()
    {
        PythonReviewReport report = DivergingReport(
            PythonReviewDivergenceKind.Calculation,
            new[]
            {
                new Reading("a", "p5", "central", 0.80, 1.10, -1.0, -3.5),
                new Reading("b", "p5", "central", 0.90, 0.90, -1.5, -1.5)
            },
            new[]
            {
                Position("central", "a", "a"),
                Position("esquerdo", "a", "a"),
                Position("direito", "a", "a")
            });

        GuidedMeasurementPlan plan = GuidedMeasurementPlanner.Plan(
            report, repeatabilityDb: 0.5, repeatabilityWidthOct: 0.05, currentCandidateKey: "a");

        Assert.False(plan.TrialNeeded);
        Assert.Contains("não muda a escolha", plan.Reason, StringComparison.Ordinal);
    }

    // The divergence exceeds the repeatability AND flips the choice at one lateral position: the plan names exactly the
    // preset (candidate), the ways and the positions to measure.
    [Fact]
    public void ADivergenceAboveTheRepeatabilityThatFlipsTheChoice_NamesTheCandidateTheWaysAndThePositions()
    {
        PythonReviewReport report = DivergingReport(
            PythonReviewDivergenceKind.Calculation,
            new[]
            {
                new Reading("a", "p5", "central", 0.80, 0.80, -1.0, -1.0),
                new Reading("a", "p2", "esquerdo", 0.60, 1.05, -0.5, -3.0),
                new Reading("b", "p5", "central", 0.90, 0.90, -1.5, -1.5),
                new Reading("b", "p2", "esquerdo", 0.70, 1.15, -0.6, -3.1)
            },
            new[]
            {
                Position("central", "a", "a"),
                Position("esquerdo", "a", "b"),
                Position("direito", "a", "a")
            });

        GuidedMeasurementPlan plan = GuidedMeasurementPlanner.Plan(
            report, repeatabilityDb: 0.5, repeatabilityWidthOct: 0.05, currentCandidateKey: "a");

        Assert.True(plan.TrialNeeded);
        Assert.Equal(new[] { "esquerdo" }, plan.DivergentPositions);
        Assert.Equal("b", plan.DiscriminatingCandidateKey);
        Assert.Contains("a", plan.CandidateKeys);
        Assert.Contains("b", plan.CandidateKeys);
        Assert.Contains(plan.Steps, step => step.Id == "soma-esquerdo" && step.Position == "esquerdo");
        Assert.Contains(plan.Steps, step => step.Way == GuidedWay.MidbassLeft && step.Kind == GuidedTrialKind.NearfieldDoor);
        Assert.Contains(plan.Steps, step => step.Way == GuidedWay.Subwoofer && step.Kind == GuidedTrialKind.SoloSub);
        Assert.All(plan.Steps, step => Assert.Equal("b", step.CandidateKey));
        Assert.Single(plan.Steps, step => step.Position == "central" && step.Kind == GuidedTrialKind.Sum);
    }

    // A review that did not answer never breaks the session: the plan says so and keeps the candidate it has.
    [Fact]
    public void AReviewThatDidNotAnswer_KeepsTheCurrentCandidateAndSaysWhy()
    {
        GuidedMeasurementPlan plan = GuidedMeasurementPlanner.Plan(
            UnavailableReport(), repeatabilityDb: 0.5, repeatabilityWidthOct: 0.05);

        Assert.False(plan.TrialNeeded);
        Assert.Contains("não está disponível", plan.Reason, StringComparison.Ordinal);
        Assert.Empty(plan.Steps);
    }

    // A repeatability that cannot be one is refused with a stable code and the reason in Portuguese, never a silent
    // plan read against a value nobody measured.
    [Theory]
    [InlineData(-0.1, 0.05)]
    [InlineData(double.NaN, 0.05)]
    [InlineData(0.5, -1.0)]
    [InlineData(0.5, double.PositiveInfinity)]
    public void AnInvalidRepeatability_IsRefused(double db, double oct)
    {
        var refusal = Assert.Throws<GuidedDecisionRefusal>(
            () => GuidedMeasurementPlanner.Plan(AgreeingReport(), db, oct));

        Assert.Equal(GuidedDecisionCodes.InvalidRepeatabilityCode, refusal.Code);
    }

    // The first trial the roadmap describes: each door close up at the same level, then the ways alone and the sum with
    // the sub at a FIXED bench point. Without the fixed point the three causes cannot be separated.
    [Fact]
    public void TheFirstTrial_MeasuresEachDoorCloseUp_AndTheWaysAloneAtAFixedBenchPoint()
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

        GuidedMeasurementStep left = Assert.Single(plan.Steps, step => step.Id == "porta-esquerda");
        GuidedMeasurementStep right = Assert.Single(plan.Steps, step => step.Id == "porta-direita");
        Assert.Equal(GuidedWay.MidbassLeft, left.Way);
        Assert.Equal(GuidedWay.MidbassRight, right.Way);
        Assert.Null(left.PointId);
        Assert.Null(right.PointId);

        GuidedMeasurementStep sub = Assert.Single(plan.Steps, step => step.Id == "banco-sub");
        GuidedMeasurementStep midbassLeft = Assert.Single(plan.Steps, step => step.Id == "banco-midbass-esquerdo");
        GuidedMeasurementStep midbassRight = Assert.Single(plan.Steps, step => step.Id == "banco-midbass-direito");
        GuidedMeasurementStep sum = Assert.Single(plan.Steps, step => step.Id == "banco-soma");
        Assert.Equal("p5", sub.PointId);
        Assert.Equal(sub.PointId, midbassLeft.PointId);
        Assert.Equal(sub.PointId, midbassRight.PointId);
        Assert.Equal(sub.PointId, sum.PointId);
        Assert.Equal(GuidedTrialKind.Sum, sum.Kind);
    }

    // The three causes the first trial separates, read from its own levels.
    [Fact]
    public void TheFirstTrial_SeparatesTheEmissionAtTheDoor_FromThePathLoss_FromTheJunctionCancellation()
    {
        GuidedDecisionRecord doorCase = Finalized(record => WithLevels(
            record, doorLeft: 80.0, doorRight: 72.0, sub: 60.0, midbassLeft: 55.0, midbassRight: 54.0, sum: 61.0));
        Assert.Equal(GuidedCauseKind.DoorEmission, doorCase.Outcome!.Cause);

        GuidedDecisionRecord pathCase = Finalized(record => WithLevels(
            record, doorLeft: 80.0, doorRight: 80.0, sub: 60.0, midbassLeft: 50.0, midbassRight: 56.0, sum: 61.0));
        Assert.Equal(GuidedCauseKind.PathLoss, pathCase.Outcome!.Cause);

        GuidedDecisionRecord junctionCase = Finalized(record => WithLevels(
            record, doorLeft: 80.0, doorRight: 80.0, sub: 60.0, midbassLeft: 60.0, midbassRight: 60.0, sum: 50.0));
        Assert.Equal(GuidedCauseKind.JunctionCancellation, junctionCase.Outcome!.Cause);
        Assert.Contains("junção", junctionCase.Outcome!.CauseExplanation!, StringComparison.Ordinal);
    }

    // A missing required step is inconclusive, and the verdict says exactly what is missing.
    [Fact]
    public void AMissingMeasurement_IsInconclusive_AndNamesWhatIsMissing()
    {
        GuidedDecisionRecord record = RecordOfTrial();
        GuidedMeasurementStep first = record.Plan.RequiredSteps[0];
        GuidedDecisionRecord partial = record.WithMeasurement(Measurement(first, 0.0));

        GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(partial);

        Assert.Equal(GuidedVerdict.Inconclusive, outcome.Verdict);
        Assert.NotEmpty(outcome.MissingSteps);
        Assert.Equal(record.Plan.RequiredSteps.Count - 1, outcome.MissingSteps.Count);
        Assert.DoesNotContain(outcome.MissingSteps, entry => entry.Contains(first.Description, StringComparison.Ordinal));
        Assert.Contains(outcome.MissingSteps, entry => entry.Contains("porta direita", StringComparison.Ordinal));
        Assert.Empty(outcome.Readings);
    }

    // A difference inside the repeatability is never a winner: the sums agree and the verdict is a tie or a kept
    // candidate, never a change the evidence does not support.
    [Fact]
    public void AResultInsideTheUncertainty_IsNeverAForcedWinner()
    {
        GuidedDecisionRecord record = RecordOfTrial();
        // The measured sum sits exactly on the C# engine's reading of the candidate the trial measured, so nothing is
        // forced: the verdict names the candidate the evidence supports and never invents one.
        GuidedDecisionRecord measured = WithLevels(
            record, doorLeft: 80.0, doorRight: 80.0, sub: 60.0, midbassLeft: 60.0, midbassRight: 60.0, sum: 65.0,
            widthOct: 0.70, lossDb: -0.6);

        GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(measured);

        Assert.Equal(GuidedVerdict.RevealedEngineError, outcome.Verdict);
        Assert.Equal("a", outcome.RecommendedCandidateKey);
        Assert.NotEqual(GuidedVerdict.Tie, outcome.Verdict);
    }

    // The measured sum confirms one engine's prediction and refutes the other's beyond the repeatability: the verdict
    // says which engine was right, which was wrong, and that the divergence was one of calculation.
    [Fact]
    public void TheMeasuredSumRevealingOneEngineWrong_IsARevealedEngineError()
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
        GuidedPredictionSnapshot predictions = GuidedPredictionSnapshot.FromReport(report, "a");
        GuidedDecisionRecord record = Record(plan, predictions, "a");

        // The trial measures the discriminating candidate, and the measured sum is the C# engine's own reading of it:
        // 0.70 oct and −0.6 dB at p5. The Python bench predicted 1.15 oct and −3.1 dB there, so the microphone confirms
        // one engine and refutes the other.
        GuidedDecisionRecord measured = WithLevels(
            record, doorLeft: 80.0, doorRight: 80.0, sub: 60.0, midbassLeft: 60.0, midbassRight: 60.0, sum: 65.0,
            widthOct: 0.70, lossDb: -0.6);

        GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(measured);

        Assert.Equal(GuidedVerdict.RevealedEngineError, outcome.Verdict);
        Assert.Equal(GuidedEngine.CSharp, outcome.CorrectEngine);
        Assert.Equal(GuidedEngine.Python, outcome.ErringEngine);
        Assert.Equal("a", outcome.RecommendedCandidateKey);
        Assert.NotEmpty(outcome.Readings);
        Assert.All(outcome.Readings, reading => Assert.True(double.IsFinite(reading.Difference)));
    }

    // A criterion divergence with no sum is decided by the levelled listening, and a preference inside the residual is
    // not evidence.
    [Fact]
    public void ACriterionDivergence_IsDecidedByTheLevelledListening_AndNotInsideTheResidual()
    {
        PythonReviewReport report = DivergingReport(
            PythonReviewDivergenceKind.Criterion,
            new[]
            {
                new Reading("a", "p5", "central", 0.80, 0.80, -1.0, -1.0),
                new Reading("b", "p5", "central", 0.90, 0.90, -1.5, -1.5)
            },
            new[]
            {
                Position("central", "a", "b"),
                Position("esquerdo", "a", "a"),
                Position("direito", "a", "a")
            });

        GuidedMeasurementPlan plan = GuidedMeasurementPlanner.Plan(
            report, repeatabilityDb: 0.5, repeatabilityWidthOct: 0.05, currentCandidateKey: "a");
        Assert.True(plan.RequiresListening);

        GuidedDecisionRecord record = WithAllSteps(Record(plan, GuidedPredictionSnapshot.FromReport(report, "a"), "a"));

        GuidedDecisionOutcome noListening = GuidedDecisionEvaluator.Evaluate(record);
        Assert.Equal(GuidedVerdict.Inconclusive, noListening.Verdict);

        // A residual the trim could not remove, above the loudness tolerance, leaves the variants heard at different
        // levels: the preference is not evidence and the verdict is a tie.
        GuidedDecisionOutcome aboveTolerance = GuidedDecisionEvaluator.Evaluate(
            record with { Ab = new GuidedAbResult("b", 0.2, 0.9, 5, LevelledVariants: 2) });
        Assert.Equal(GuidedVerdict.Tie, aboveTolerance.Verdict);

        // Heard at equal loudness, the same preference decides.
        GuidedDecisionOutcome decided = GuidedDecisionEvaluator.Evaluate(
            record with { Ab = new GuidedAbResult("b", 0.2, 0.2, 5, LevelledVariants: 2) });
        Assert.Equal(GuidedVerdict.ConfirmedChange, decided.Verdict);
        Assert.Equal("b", decided.RecommendedCandidateKey);
    }

    // The benchmark counts, over the retained cases, exactly what the roadmap asks it to report.
    [Fact]
    public void TheBenchmark_CountsErrorsChangesTiesInconclusiveTimeAndRemeasurements()
    {
        var start = new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

        // A trial that revealed an engine error, with one step measured twice.
        GuidedDecisionRecord errorCase = Finalized(
            record => record,
            id: "g1",
            createdUtc: start,
            finalizedUtc: start.AddMinutes(20),
            widthOct: 0.60,
            lossDb: -0.5);
        errorCase = errorCase with
        {
            Measurements = Array.AsReadOnly(
                errorCase.Measurements.Concat(new[] { errorCase.Measurements[0] }).ToArray())
        };

        // A criterion divergence decided by the listening inside the residual: a tie.
        GuidedDecisionRecord tieCase = FinalizedCriterion(
            ab: new GuidedAbResult(null, 0.1, 0.4, 4),
            id: "g2",
            createdUtc: start,
            finalizedUtc: start.AddMinutes(10));

        // A trial missing one required step: inconclusive.
        GuidedDecisionRecord inconclusive = FinalizedPartial(
            id: "g3", createdUtc: start, finalizedUtc: start.AddMinutes(30));

        // A trial still open.
        GuidedDecisionRecord pending = WithAllSteps(RecordOfTrial(id: "g4", createdUtc: start));

        GuidedDecisionSummary summary = GuidedDecisionBenchmark.Summarize(
            new[] { errorCase, tieCase, inconclusive, pending });

        Assert.Equal(4, summary.Cases.Count);
        Assert.Equal(1, summary.EngineErrorsRevealed);
        Assert.Equal(1, summary.Ties);
        Assert.Equal(1, summary.Inconclusive);
        Assert.Equal(1, summary.Pending);
        Assert.Equal(1, summary.Remeasurements);
        Assert.Equal(60.0, summary.TotalMinutes, 6);
        Assert.Equal(20.0, summary.MeanMinutes!.Value, 6);
        Assert.Equal(4, summary.TrialsNeeded);
        Assert.False(string.IsNullOrWhiteSpace(summary.Conclusion));
        Assert.True(summary.WorthExtending);
    }

    // The predictions are sealed once a control measurement is attached: a prediction can never be rewritten to match
    // what was measured, and a verdict is written once.
    [Fact]
    public void ThePredictionsAreSealedOnceAMeasurementIsAttached_AndTheVerdictIsWrittenOnce()
    {
        GuidedDecisionRecord record = RecordOfTrial();
        GuidedDecisionRecord measured = record.WithMeasurement(Measurement(record.Plan.RequiredSteps[0], 0.0));

        var sealedRefusal = Assert.Throws<GuidedDecisionRefusal>(
            () => measured.WithPredictions(record.Predictions));
        Assert.Equal(GuidedDecisionCodes.SealedPredictionsCode, sealedRefusal.Code);

        GuidedDecisionRecord finalized = WithAllSteps(record);
        GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(finalized);
        GuidedDecisionRecord done = finalized.WithOutcome(outcome);
        var second = Assert.Throws<GuidedDecisionRefusal>(() => done.WithOutcome(outcome));
        Assert.Equal(GuidedDecisionCodes.AlreadyFinalizedCode, second.Code);
    }

    // A measurement naming a step the plan does not have is refused, so the evidence is always the plan's own.
    [Fact]
    public void AMeasurementOfAnUnknownStep_IsRefused()
    {
        GuidedDecisionRecord record = RecordOfTrial();
        var refusal = Assert.Throws<GuidedDecisionRefusal>(() => record.WithMeasurement(
            new GuidedMeasurement("não-existe", GuidedTrialKind.Sum, GuidedWay.Sum, "central", "a", 0.0)));
        Assert.Equal(GuidedDecisionCodes.UnknownStepCode, refusal.Code);
    }

    // The record's own content rules: a negative repeatability, a verdict without its candidate, and a verdict that
    // claims completeness while naming missing steps are all refused.
    [Fact]
    public void TheRecordRefusesAContradictoryVerdict()
    {
        GuidedDecisionRecord record = RecordOfTrial();
        Assert.NotNull(GuidedDecisionRecord.FindProblem(record with { RepeatabilityDb = -1.0 }));

        // A decided record holds together, and the two contradictions are refused: a change with no candidate, and a
        // decided verdict that also claims missing steps.
        GuidedDecisionRecord done = Finalized(record => record);
        Assert.Equal(GuidedVerdict.RevealedEngineError, done.Verdict);
        Assert.Null(GuidedDecisionRecord.FindProblem(done));
        Assert.NotNull(GuidedDecisionRecord.FindProblem(
            done with
            {
                Outcome = done.Outcome! with
                {
                    Verdict = GuidedVerdict.ConfirmedChange, RecommendedCandidateKey = null
                }
            }));
        Assert.NotNull(GuidedDecisionRecord.FindProblem(
            done with { Outcome = done.Outcome! with { MissingSteps = new[] { "algo" } } }));
    }

    // The audit's counterexample (T30): the C# engine chooses candA and the Python bench chooses candB, and the trial
    // measures candB. The physical sum at candB is the C# engine's own prediction for candB, so the verdict must confirm
    // the C# engine and refute the Python one — never mark both wrong by comparing the candB measurement with candA's
    // prediction.
    [Fact]
    public void TheSumIsReadAgainstTheCandidateThatWasMeasured_NotEachEnginesFavourite()
    {
        PythonReviewReport report = DivergingReport(
            PythonReviewDivergenceKind.Calculation,
            new[]
            {
                new Reading("candA", "p5", "central", 0.50, 0.50, -0.5, -0.5),
                new Reading("candB", "p5", "central", 0.10, 0.90, -0.5, -0.5)
            },
            new[]
            {
                Position("central", "candA", "candB"),
                Position("esquerdo", "candA", "candA"),
                Position("direito", "candA", "candA")
            });

        GuidedMeasurementPlan plan = GuidedMeasurementPlanner.Plan(
            report, repeatabilityDb: 0.5, repeatabilityWidthOct: 0.05, currentCandidateKey: "candA");
        Assert.True(plan.TrialNeeded);
        Assert.Equal("candB", plan.DiscriminatingCandidateKey);

        GuidedDecisionRecord record = Record(
            plan, GuidedPredictionSnapshot.FromReport(report, "candA"), "candA");

        // Every step is measured under candB, and the sum at the bench reads exactly the C# engine's prediction for it.
        GuidedDecisionRecord measured = record;
        foreach (GuidedMeasurementStep step in record.Plan.RequiredSteps)
        {
            bool isSum = step.Kind == GuidedTrialKind.Sum;
            measured = measured.WithMeasurement(new GuidedMeasurement(
                step.Id, step.Kind, step.Way, step.Position, step.CandidateKey,
                LevelDb: step.Id switch
                {
                    "porta-esquerda" => 80.0,
                    "porta-direita" => 80.0,
                    "banco-sub" => 60.0,
                    "banco-midbass-esquerdo" => 60.0,
                    "banco-midbass-direito" => 60.0,
                    _ => 65.0
                },
                WidthOct: isSum ? 0.10 : null,
                LossDb: isSum ? -0.5 : null));
        }

        GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(measured);

        Assert.Equal(GuidedVerdict.RevealedEngineError, outcome.Verdict);
        Assert.Equal(GuidedEngine.CSharp, outcome.CorrectEngine);
        Assert.Equal(GuidedEngine.Python, outcome.ErringEngine);

        // The recommendation is the CONFIRMED engine's choice — candA — never the candidate the trial dialled. candB
        // is the candidate the microphone just proved worse: recommending it would name the loser.
        Assert.Equal("candA", outcome.RecommendedCandidateKey);
        Assert.Contains("vale a escolha do motor C#, o candidato candA", outcome.Explanation, StringComparison.Ordinal);

        // Both readings are of candB: the C# one at 0.10 (the measurement) and the Python one at 0.90.
        Assert.Contains(outcome.Readings, reading =>
            reading.Engine == GuidedEngine.CSharp && Math.Abs(reading.Predicted - 0.10) < 1e-9 &&
            reading.WithinTolerance);
        Assert.Contains(outcome.Readings, reading =>
            reading.Engine == GuidedEngine.Python && Math.Abs(reading.Predicted - 0.90) < 1e-9 &&
            !reading.WithinTolerance);
        Assert.DoesNotContain(outcome.Readings, reading => Math.Abs(reading.Predicted - 0.50) < 1e-9);

        // The benchmark reads the same case: the car was on candA and the recommendation is candA, so the decision
        // did not change — the trial confirmed the engine, not a new candidate.
        GuidedDecisionRecord finalized = measured.WithOutcome(outcome);
        GuidedDecisionSummary summary = GuidedDecisionBenchmark.Summarize(new[] { finalized });
        GuidedDecisionCase entry = Assert.Single(summary.Cases);
        Assert.False(entry.ChangedDecision);
        Assert.Equal(1, summary.EngineErrorsRevealed);
        Assert.Equal(0, summary.ChangesConfirmed);
    }

    // The sum is matched to the step's OWN point first: a plan that measured p2 must be compared with the prediction at
    // p2, even when another point of the same ear group carries a different number.
    [Fact]
    public void TheSumIsMatchedByItsOwnPoint_NotOnlyByPosition()
    {
        PythonReviewReport report = DivergingReport(
            PythonReviewDivergenceKind.Calculation,
            new[]
            {
                new Reading("a", "p2", "esquerdo", 0.30, 0.60, -0.5, -0.5),
                new Reading("a", "p3", "esquerdo", 0.90, 1.20, -0.5, -0.5),
                new Reading("b", "p2", "esquerdo", 0.40, 0.70, -0.5, -0.5),
                new Reading("b", "p3", "esquerdo", 1.00, 1.30, -0.5, -0.5)
            },
            new[]
            {
                Position("central", "a", "a"),
                Position("esquerdo", "a", "b"),
                Position("direito", "a", "a")
            });

        GuidedMeasurementPlan plan = GuidedMeasurementPlanner.Plan(
            report, repeatabilityDb: 0.5, repeatabilityWidthOct: 0.05, currentCandidateKey: "a");
        GuidedDecisionRecord record = Record(plan, GuidedPredictionSnapshot.FromReport(report, "a"), "a");
        GuidedMeasurementStep sum = record.Plan.RequiredSteps.First(step =>
            step.Kind == GuidedTrialKind.Sum && string.Equals(step.PointId, "p2", StringComparison.Ordinal));

        // The operator measured the CURRENT candidate, so the measurement names it: the sum at p2 reads 0.30, which is
        // candidate a's own prediction at p2 — and never p3's 0.90, the other point of the same ear group.
        GuidedDecisionRecord measured = record;
        foreach (GuidedMeasurementStep step in record.Plan.RequiredSteps)
        {
            bool isSum = step.Kind == GuidedTrialKind.Sum;
            measured = measured.WithMeasurement(new GuidedMeasurement(
                step.Id, step.Kind, step.Way, step.Position, "a", 0.0,
                isSum ? (step.Id == sum.Id ? 0.30 : 0.90) : null, isSum ? -0.5 : null));
        }

        GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(measured);

        Assert.Contains(outcome.Readings, reading =>
            string.Equals(reading.Metric, "widthOct", StringComparison.Ordinal) &&
            Math.Abs(reading.Predicted - 0.30) < 1e-9 && reading.WithinTolerance);
        Assert.Contains(outcome.Readings, reading =>
            reading.Metric == "widthOct" && Math.Abs(reading.Predicted - 0.90) < 1e-9 && reading.WithinTolerance);
        Assert.DoesNotContain(outcome.Readings, reading =>
            reading.Metric == "widthOct" && reading.Engine == GuidedEngine.CSharp && !reading.WithinTolerance);
    }

    // Two variants heard at exactly the same loudness are the case the A/B exists for: a preference heard there is
    // evidence, and it decides between the candidates.
    [Fact]
    public void AnAbHeardAtEqualLoudness_IsConclusive_AndDecidesTheCandidate()
    {
        AbVariant[] levelled =
        {
            new("a", "Candidato A", "v0", LevelDb: -3.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("b", "Candidato B", "v0", LevelDb: -3.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };

        GuidedAbResult ab = GuidedAbResult.FromLeveled(levelled, "b", comparisons: 3, candidateKeys: new[] { "a", "b" });

        Assert.True(ab.IsConclusive, ab.InconclusiveReason);
        Assert.Equal(0.0, ab.LevelDifferenceDb, 9);
        Assert.Equal(0.0, ab.ResidualDb, 9);
        Assert.Equal(2, ab.LevelledVariants);
        Assert.False(ab.Clamped);
        Assert.Null(ab.InconclusiveReason);

        GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(
            WithAllSteps(CriterionRecord("a", "b")) with { Ab = ab });
        Assert.Equal(GuidedVerdict.ConfirmedChange, outcome.Verdict);
        Assert.Equal("b", outcome.RecommendedCandidateKey);

        GuidedDecisionOutcome kept = GuidedDecisionEvaluator.Evaluate(
            WithAllSteps(CriterionRecord("a", "b")) with { Ab = ab with { PreferredCandidateKey = "a" } });
        Assert.Equal(GuidedVerdict.KeptOriginal, kept.Verdict);
    }

    // A cut that stopped at the gain floor, or a level difference above the loudness tolerance, leaves the variants
    // heard at different loudness: the preference is then not evidence, and the verdict is a tie.
    [Fact]
    public void AnAbHeardOverAnUnequalLevel_IsNotEvidence_AndTies()
    {
        AbVariant[] clamped =
        {
            new("a", "Candidato A", "v0", LevelDb: -3.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("b", "Candidato B", "v0", LevelDb: 3.0, TrimDb: -6.0, ResidualDb: 2.0, Clamped: true)
        };
        GuidedAbResult clampedAb = GuidedAbResult.FromLeveled(
            clamped, "b", comparisons: 4, candidateKeys: new[] { "a", "b" });

        Assert.True(clampedAb.Clamped);
        Assert.False(clampedAb.IsConclusive);
        Assert.Contains("piso de ganho", clampedAb.InconclusiveReason!, StringComparison.Ordinal);

        AbVariant[] uneven =
        {
            new("a", "Candidato A", "v0", LevelDb: -3.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("b", "Candidato B", "v0", LevelDb: -1.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };
        GuidedAbResult unevenAb = GuidedAbResult.FromLeveled(
            uneven, "b", comparisons: 4, candidateKeys: new[] { "a", "b" });

        Assert.False(unevenAb.IsConclusive);
        Assert.Contains("tolerância de igualdade", unevenAb.InconclusiveReason!, StringComparison.Ordinal);

        GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(
            WithAllSteps(CriterionRecord("a", "b")) with { Ab = unevenAb });
        Assert.Equal(GuidedVerdict.Tie, outcome.Verdict);
        Assert.Contains("não vale como evidência", outcome.Explanation, StringComparison.Ordinal);
    }

    // Too few switches, or a single levelled variant, is not evidence either.
    [Fact]
    public void AnAbWithTooFewSwitchesOrNoLevelling_IsNotEvidence()
    {
        AbVariant[] levelled =
        {
            new("a", "Candidato A", "v0", LevelDb: -3.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("b", "Candidato B", "v0", LevelDb: -3.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };

        Assert.False(GuidedAbResult.FromLeveled(levelled, "b", 2, new[] { "a", "b" }).IsConclusive);
        Assert.False(GuidedAbResult.FromLeveled(levelled, "b", 3, new[] { "a", "b" }) with
        {
            LevelledVariants = 1
        } is { IsConclusive: true });
        Assert.False(GuidedAbResult.FromLeveled(Array.Empty<AbVariant>(), "b", 3, new[] { "a", "b" }).IsConclusive);
    }

    private static GuidedDecisionRecord CriterionRecord(string current, string discriminating)
    {
        PythonReviewReport report = DivergingReport(
            PythonReviewDivergenceKind.Criterion,
            new[]
            {
                new Reading(current, "p5", "central", 0.80, 0.80, -1.0, -1.0),
                new Reading(discriminating, "p5", "central", 0.90, 0.90, -1.5, -1.5)
            },
            new[]
            {
                Position("central", current, discriminating),
                Position("esquerdo", current, current),
                Position("direito", current, current)
            });

        GuidedMeasurementPlan plan = GuidedMeasurementPlanner.Plan(
            report, repeatabilityDb: 0.5, repeatabilityWidthOct: 0.05, currentCandidateKey: current);
        return Record(plan, GuidedPredictionSnapshot.FromReport(report, current), current);
    }

    private static GuidedDecisionRecord RecordOfTrial(string id = "guided-1", DateTimeOffset? createdUtc = null) =>
        Trial(id, createdUtc);

    // A criterion trial: the sums agree and only the order differs, so the only evidence is the levelled listening.
    private static GuidedDecisionRecord RecordOfCriterionTrial(
        string id = "guided-1", DateTimeOffset? createdUtc = null)
    {
        PythonReviewReport report = DivergingReport(
            PythonReviewDivergenceKind.Criterion,
            new[]
            {
                new Reading("a", "p5", "central", 0.80, 0.80, -1.0, -1.0),
                new Reading("b", "p5", "central", 0.90, 0.90, -1.5, -1.5)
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

    // A record with every required step measured at the given levels: the nearfield and solo steps get their own
    // levels, and the sum step gets the one the verdict compares.
    private static GuidedDecisionRecord WithLevels(
        GuidedDecisionRecord record,
        double doorLeft,
        double doorRight,
        double sub,
        double midbassLeft,
        double midbassRight,
        double sum,
        double? widthOct = 0.60,
        double? lossDb = -0.5)
    {
        GuidedDecisionRecord result = record;
        foreach (GuidedMeasurementStep step in record.Plan.RequiredSteps)
        {
            double level = step.Id switch
            {
                "porta-esquerda" => doorLeft,
                "porta-direita" => doorRight,
                "banco-sub" => sub,
                "banco-midbass-esquerdo" => midbassLeft,
                "banco-midbass-direito" => midbassRight,
                _ => sum
            };

            bool isSum = step.Kind == GuidedTrialKind.Sum;
            result = result.WithMeasurement(new GuidedMeasurement(
                step.Id, step.Kind, step.Way, step.Position, step.CandidateKey, level,
                isSum ? widthOct : null, isSum ? lossDb : null, null, null));
        }

        return result;
    }

    private static GuidedDecisionRecord Finalized(
        Func<GuidedDecisionRecord, GuidedDecisionRecord> shape,
        string id = "guided-1",
        DateTimeOffset? createdUtc = null,
        DateTimeOffset? finalizedUtc = null,
        double? widthOct = 0.60,
        double? lossDb = -0.5)
    {
        GuidedDecisionRecord record = RecordOfTrial(id, createdUtc);
        GuidedDecisionRecord measured = WithLevels(record, 80.0, 80.0, 60.0, 60.0, 60.0, 65.0, widthOct, lossDb);
        GuidedDecisionRecord shaped = shape(measured);
        GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(shaped);
        return shaped.WithOutcome(
            outcome, finalizedUtc ?? new DateTimeOffset(2026, 12, 19, 10, 30, 0, TimeSpan.Zero));
    }

    private static GuidedDecisionRecord FinalizedCriterion(
        GuidedAbResult? ab,
        string id = "guided-1",
        DateTimeOffset? createdUtc = null,
        DateTimeOffset? finalizedUtc = null)
    {
        GuidedDecisionRecord record = WithAllSteps(RecordOfCriterionTrial(id, createdUtc));
        GuidedDecisionRecord shaped = record with { Ab = ab };
        GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(shaped);
        return shaped.WithOutcome(
            outcome, finalizedUtc ?? new DateTimeOffset(2026, 12, 19, 10, 30, 0, TimeSpan.Zero));
    }

    // A trial whose last required step was never measured: the verdict is inconclusive and names what is missing.
    private static GuidedDecisionRecord FinalizedPartial(
        string id = "guided-1",
        DateTimeOffset? createdUtc = null,
        DateTimeOffset? finalizedUtc = null)
    {
        GuidedDecisionRecord record = RecordOfTrial(id, createdUtc);
        GuidedDecisionRecord partial = record;
        foreach (GuidedMeasurementStep step in record.Plan.RequiredSteps.Take(record.Plan.RequiredSteps.Count - 1))
        {
            partial = partial.WithMeasurement(Measurement(step, 0.0));
        }

        GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(partial);
        return partial.WithOutcome(
            outcome, finalizedUtc ?? new DateTimeOffset(2026, 12, 19, 10, 30, 0, TimeSpan.Zero));
    }
}