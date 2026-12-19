using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Review;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T29.2 classification: a divergence is a CALCULATION divergence when the sums differ beyond tolerance, and a
/// CRITERION divergence when the sums agree but the order does not. The tests inject the bench's answer, so each case is
/// exercised without a Python process and the classification is pinned exactly.
/// </summary>
public sealed class PythonReviewDivergenceTests
{
    [Fact]
    public void MatchingSumsWithADifferentOrder_IsACriterionDivergence()
    {
        // The bench's reading is the C# engine's own, so the first stage agrees; only the order is reversed. The report
        // must classify the divergence as the CRITERION, never as the calculation.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2, midDelayMs: 0.0, subDelayMs: 0.0);
        var candidates = new[]
        {
            new PythonReviewCandidate("a", 0, false, 0.0),
            new PythonReviewCandidate("b", 10, false, 0.0),
            new PythonReviewCandidate("c", 20, false, 0.0)
        };
        PythonReviewInput input = PythonReviewContract.Build(request, candidates);

        PythonReviewAnswer answer = HonestAnswer(input, request);
        var reversed = answer with { Order = answer.Order.Reverse().ToArray(), Chosen = answer.Order[^1] };
        PythonReviewReport report = PythonReview.Compare(
            input, request, new PythonReviewRun(PythonReviewStatus.Ok, reversed, null, 0.0));

        Assert.Equal(PythonReviewStatus.Ok, report.Status);
        Assert.True(report.CriterionDiverges, Describe(report));
        Assert.False(report.CalculationDiverges);
        Assert.Equal(PythonReviewDivergenceKind.Criterion, report.Divergence);
        Assert.All(report.Calculation, entry => Assert.True(entry.WithinTolerance, entry.Key));
        Assert.NotEqual(report.Criterion.CSharpOrder, report.Criterion.PythonOrder);
    }

    [Fact]
    public void ASumBeyondTolerance_IsACalculationDivergence_WhateverTheOrder()
    {
        // The bench's sum is perturbed beyond the tolerance at one point: the first stage fails, and the report must
        // classify the divergence as the CALCULATION even when the order happens to agree.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2, midDelayMs: 0.0, subDelayMs: 0.0);
        var candidates = new[]
        {
            new PythonReviewCandidate("a", 0, false, 0.0),
            new PythonReviewCandidate("b", 10, false, 0.0)
        };
        PythonReviewInput input = PythonReviewContract.Build(request, candidates);

        PythonReviewAnswer honest = HonestAnswer(input, request);
        PythonReviewCandidateReading first = honest.Candidates[0];
        PythonReviewPoint point = first.Points[0];
        var perturbedSum = point.SumDb.ToArray();
        perturbedSum[0] = (perturbedSum[0] ?? 0.0) + 1.0;
        var perturbedPoint = point with { SumDb = perturbedSum };
        var perturbedPoints = first.Points.ToArray();
        perturbedPoints[0] = perturbedPoint;
        var perturbedCandidate = first with { Points = perturbedPoints };
        var perturbedCandidates = honest.Candidates.ToArray();
        perturbedCandidates[0] = perturbedCandidate;
        var perturbed = honest with { Candidates = perturbedCandidates };

        PythonReviewReport report = PythonReview.Compare(
            input, request, new PythonReviewRun(PythonReviewStatus.Ok, perturbed, null, 0.0));

        Assert.Equal(PythonReviewStatus.Ok, report.Status);
        Assert.True(report.CalculationDiverges, Describe(report));
        Assert.False(report.CriterionDiverges);
        Assert.Equal(PythonReviewDivergenceKind.Calculation, report.Divergence);
        Assert.Contains(
            report.Calculation,
            entry => entry.Key == "a" && !entry.WithinTolerance);
    }

    [Fact]
    public void AMetricBeyondTolerance_IsACalculationDivergence()
    {
        // A metric (the width) perturbed beyond its tolerance, with the sums intact: the first stage still fails, because
        // the metrics are read on the same sum and a different width means a different junction.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2, midDelayMs: 0.0, subDelayMs: 0.0);
        var candidates = new[] { new PythonReviewCandidate("a", 0, false, 0.0) };
        PythonReviewInput input = PythonReviewContract.Build(request, candidates);

        PythonReviewAnswer honest = HonestAnswer(input, request);
        PythonReviewCandidateReading first = honest.Candidates[0];
        var perturbed = honest with
        {
            Candidates = new[] { first with { WorstWidthOct = first.WorstWidthOct + 0.5 } }
        };

        PythonReviewReport report = PythonReview.Compare(
            input, request, new PythonReviewRun(PythonReviewStatus.Ok, perturbed, null, 0.0));

        Assert.True(report.CalculationDiverges, Describe(report));
        Assert.Equal(PythonReviewDivergenceKind.Calculation, report.Divergence);
    }

    [Fact]
    public void TheResultIsReportedPerPhysicalPosition_AndAPreferenceThatFlipsIsVisible()
    {
        // The report carries the centre of the bench and both lateral points separately, so a preference that flips
        // between them is visible instead of averaged away. The honest answer agrees at every position.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 3, midDelayMs: 0.0, subDelayMs: 0.0);
        var candidates = new[]
        {
            new PythonReviewCandidate("a", 0, false, 0.0),
            new PythonReviewCandidate("b", 10, false, 0.0)
        };
        PythonReviewInput input = PythonReviewContract.Build(request, candidates);

        PythonReviewReport report = PythonReview.Compare(
            input, request, new PythonReviewRun(PythonReviewStatus.Ok, HonestAnswer(input, request), null, 0.0));

        Assert.Equal(3, report.Positions.Count);
        Assert.Contains(report.Positions, position => position.Position == "central");
        Assert.Contains(report.Positions, position => position.Position == "esquerdo");
        Assert.Contains(report.Positions, position => position.Position == "direito");
        Assert.All(report.Positions, position => Assert.True(position.Agrees, position.Position));
        Assert.All(report.Positions, position => Assert.True(position.WithinTolerance, position.Position));
    }

    [Fact]
    public void TheReportPublishesBothCriteriaAndTheSharedOrigin()
    {
        // The roadmap asks the report to document each engine's criterion and the shared origin of the formulas.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.0, subDelayMs: 0.0);
        PythonReviewInput input = PythonReviewContract.Build(
            request, new[] { new PythonReviewCandidate("a", 0, false, 0.0) });

        PythonReviewReport report = PythonReview.Compare(
            input, request, new PythonReviewRun(PythonReviewStatus.Ok, HonestAnswer(input, request), null, 0.0));

        Assert.False(string.IsNullOrWhiteSpace(report.CSharpCriteria));
        Assert.False(string.IsNullOrWhiteSpace(report.PythonCriteria));
        Assert.False(string.IsNullOrWhiteSpace(report.SharedOrigin));
        Assert.Contains("THIRD-PARTY-NOTICES", report.SharedOrigin, StringComparison.Ordinal);
    }

    // The bench's answer as the C# engine itself reads the contract: the honest answer the divergence tests perturb.
    private static PythonReviewAnswer HonestAnswer(PythonReviewInput input, SubSolveRequest request)
    {
        PythonReviewRun run = PythonReviewRunner.Run(input);
        Assert.True(run.IsOk, run.Message);
        _ = request;
        return run.Answer!;
    }

    private static string Describe(PythonReviewReport report)
    {
        var lines = new List<string> { $"status={report.Status} divergence={report.Divergence}" };
        foreach (PythonReviewCandidateComparison entry in report.Calculation)
        {
            foreach (PythonReviewMetricComparison metric in entry.Metrics)
            {
                if (!metric.WithinTolerance)
                {
                    lines.Add($"{entry.Key}.{metric.Metric}: C#={metric.CSharp} py={metric.Python} diff={metric.Difference}");
                }
            }
        }

        return string.Join(" | ", lines);
    }
}
