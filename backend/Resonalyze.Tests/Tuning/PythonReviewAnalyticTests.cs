using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Review;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T29.3 bench: signals whose response is known analytically, so each engine's error can be measured against the
/// truth instead of against the other engine. A pure delay, a polarity inversion and a preference that flips between the
/// centre of the bench and a lateral point are exercised here; the tolerances each metric is held to are stated in
/// <see cref="PythonReviewTolerances"/> and pinned by <see cref="TheTolerancesAreTheOnesTheReviewShipsWith"/>.
/// </summary>
public sealed class PythonReviewAnalyticTests
{
    [Fact]
    public void TheTolerancesAreTheOnesTheReviewShipsWith()
    {
        // The tolerances are the contract of the comparison: a change here changes what counts as a divergence, so the
        // test pins them instead of letting a refactor move them silently.
        PythonReviewTolerances tolerances = PythonReviewTolerances.Default;
        Assert.Equal(1e-6, tolerances.SumDb);
        Assert.Equal(1e-3, tolerances.SumPhaseDeg);
        Assert.Equal(1e-3, tolerances.WidthOct);
        Assert.Equal(1e-3, tolerances.LossDb);
        Assert.Equal(1e-3, tolerances.DipDb);
        Assert.Equal(1e-3, tolerances.RobustNullDb);
        Assert.Equal(1e-3, tolerances.CrossingHz);
        Assert.Equal(1e-3, tolerances.GroupDelayMs);
        Assert.Equal(1e-3, tolerances.MarginOct);
    }

    [Fact]
    public void APureDelayIsRecoveredByTheCSharpEngine_ToTheToleranceOfTheGroupDelay()
    {
        // Two crossing ways, the midbass delayed by a known 0.5 ms: the residual group delay the C# engine reads is
        // tau_sub - tau_mid, so a LATER midbass reads NEGATIVE, and the sum at the crossing is coherent — no loss.
        const double delayMs = 0.5;
        SubSolveRequest request = CrossingJunction(midDelayMs: delayMs);
        IReadOnlyList<SubIntegrationSolver.PointJunctionReading> points =
            SubIntegrationSolver.ReadPoints(request, frontShiftTicks: 0, subInvert: false, subLevelDb: 0.0);

        Assert.NotEmpty(points);
        foreach (SubIntegrationSolver.PointJunctionReading point in points)
        {
            Assert.True(double.IsFinite(point.ResidualGroupDelayMs), "a crossing pair supports a group-delay estimate");
            Assert.InRange(point.ResidualGroupDelayMs, -delayMs - 1e-3, -delayMs + 1e-3);
            Assert.True(point.LossDb > -0.5, $"the coherent sum loses little, got {point.LossDb} dB");
        }
    }

    [Fact]
    public void APolarityInversionIsRecoveredByTheCSharpEngine_AsACancellation()
    {
        // The same flat pair, the sub inverted: the two ways cancel exactly, so the loss reads the floor and the width is
        // zero — the worst possible junction, never the best-scoring 0 dB.
        SubSolveRequest request = CrossingJunction(midDelayMs: 0.0);
        IReadOnlyList<SubIntegrationSolver.PointJunctionReading> points =
            SubIntegrationSolver.ReadPoints(request, frontShiftTicks: 0, subInvert: true, subLevelDb: 0.0);

        Assert.NotEmpty(points);
        foreach (SubIntegrationSolver.PointJunctionReading point in points)
        {
            // An inverted sub against a crossing midbass cancels deeply at the crossing and loses heavily across the
            // window: the loss is catastrophic, never the best-scoring 0 dB.
            Assert.True(point.LossDb < -10.0, $"the inverted pair loses heavily, got {point.LossDb} dB");
            Assert.Equal(0.0, point.WidthOct, 6);
        }
    }

    [Fact]
    public void ThePythonBenchRecoversTheSamePureDelayAndTheSameCancellation()
    {
        // The bench is run over the contract of the same two signals: its reading must match the analytic truth, not only
        // the C# engine's. The delay is read as the group delay; the inversion as the loss floor.
        SubSolveRequest request = CrossingJunction(midDelayMs: 0.5);
        PythonReviewInput input = PythonReviewContract.Build(
            request,
            new[]
            {
                new PythonReviewCandidate("aligned", 0, false, 0.0),
                new PythonReviewCandidate("inverted", 0, true, 0.0)
            });

        PythonReviewRun run = PythonReviewRunner.Run(input);
        Assert.True(run.IsOk, run.Message);

        PythonReviewCandidateReading aligned = run.Answer!.Candidates.Single(c => c.Key == "aligned");
        PythonReviewCandidateReading inverted = run.Answer.Candidates.Single(c => c.Key == "inverted");

        Assert.All(aligned.Points, point =>
        {
            Assert.NotNull(point.ResidualGroupDelayMs);
            Assert.InRange(point.ResidualGroupDelayMs!.Value, -0.5 - 1e-3, -0.5 + 1e-3);
            Assert.True(point.LossDb > -0.5, $"the coherent sum loses little, got {point.LossDb} dB");
        });

        Assert.All(inverted.Points, point =>
        {
            Assert.True(point.LossDb < -10.0, $"the inverted pair loses heavily, got {point.LossDb} dB");
            Assert.Equal(0.0, point.WidthOct, 6);
        });
    }

    [Fact]
    public void TheTwoEnginesAgreeOnTheSameAdjustment_WithinTheTolerances()
    {
        // The first stage of the review: the same candidate, the same plants, the same chains. The two engines must read
        // the same sum, the same metrics and the same order — a divergence here would be a calculation divergence.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 3, midDelayMs: 0.0, subDelayMs: 0.0);
        var candidates = new[]
        {
            new PythonReviewCandidate("c0", 0, false, 0.0),
            new PythonReviewCandidate("c1", 10, false, 0.0),
            new PythonReviewCandidate("c2", 20, false, 0.0),
            new PythonReviewCandidate("c3", 0, true, 0.0)
        };

        PythonReviewInput input = PythonReviewContract.Build(request, candidates);
        PythonReviewReport report = PythonReview.Run(input, request);

        Assert.Equal(PythonReviewStatus.Ok, report.Status);
        Assert.True(report.Agrees, Describe(report));
        Assert.Null(report.Divergence);
        Assert.All(report.Calculation, entry => Assert.True(entry.WithinTolerance, entry.Key));
        Assert.Equal(report.Criterion.CSharpOrder, report.Criterion.PythonOrder);
    }

    [Fact]
    public void TheContractRoundTripsThroughItsJson_AndTheEngineReadsTheSameRequestBack()
    {
        // The contract is the ONE input both engines read: it must survive its own JSON and rebuild the solver's request
        // with the same plants, the same grid and the same chains.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2, midDelayMs: 0.0, subDelayMs: 0.0);
        var candidates = new[] { new PythonReviewCandidate("c0", 0, false, 0.0) };

        PythonReviewInput input = PythonReviewContract.Build(request, candidates);
        string json = input.ToJson();
        PythonReviewInput? restored = PythonReviewInput.FromJson(json);

        Assert.NotNull(restored);
        Assert.Equal(input.ContractVersion, restored!.ContractVersion);
        Assert.Equal(input.JunctionClassName, restored.JunctionClassName);
        Assert.Equal(input.ProcessorSampleRateHz, restored.ProcessorSampleRateHz);
        Assert.Equal(input.Candidates.Count, restored.Candidates.Count);
        Assert.Equal(input.Left.Sub.Count, restored.Left.Sub.Count);

        SubSolveRequest rebuilt = PythonReviewContract.ToRequest(restored, request.Profile);
        Assert.Equal(request.Left.Points.Count, rebuilt.Left.Points.Count);
        Assert.Equal(request.Right.Points.Count, rebuilt.Right.Points.Count);
        Assert.Equal(request.Filters.SubLevelHighDb, rebuilt.Filters.SubLevelHighDb);
        Assert.Equal(request.Front.LargestInternalDelayMs, rebuilt.Front.LargestInternalDelayMs);
    }

    [Fact]
    public void TheContractNeverCarriesANonFiniteNumber()
    {
        // A plant with a null bin and a candidate whose metrics are unavailable: the JSON must carry null, never NaN or
        // an infinity, so the bench's answer is always valid JSON.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.0, subDelayMs: 0.0);
        PythonReviewInput input = PythonReviewContract.Build(
            request, new[] { new PythonReviewCandidate("c0", 0, false, 0.0) });

        string json = input.ToJson();
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
        Assert.DoesNotContain("-Infinity", json, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReviewReportsUnavailabilityWithoutThrowing_WhenTheInterpreterIsMissing()
    {
        // The native flow never depends on Python: a missing interpreter is a state the report carries, not an exception.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.0, subDelayMs: 0.0);
        PythonReviewInput input = PythonReviewContract.Build(
            request, new[] { new PythonReviewCandidate("c0", 0, false, 0.0) });

        PythonReviewReport report = PythonReview.Run(
            input, request, interpreter: "/nonexistent/python-that-does-not-exist");

        Assert.Equal(PythonReviewStatus.Unavailable, report.Status);
        Assert.False(report.Agrees);
        Assert.Null(report.Divergence);
        Assert.False(string.IsNullOrWhiteSpace(report.Message));
        Assert.Empty(report.Calculation);
    }

    [Fact]
    public void TheReviewReportsAFailureWithoutThrowing_WhenTheScriptIsMissing()
    {
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.0, subDelayMs: 0.0);
        PythonReviewInput input = PythonReviewContract.Build(
            request, new[] { new PythonReviewCandidate("c0", 0, false, 0.0) });

        PythonReviewReport report = PythonReview.Run(
            input, request, scriptPath: "/nonexistent/t29_python_review.py");

        Assert.Equal(PythonReviewStatus.Unavailable, report.Status);
        Assert.False(report.Agrees);
        Assert.False(string.IsNullOrWhiteSpace(report.Message));
    }

    // Two crossing ways at the same level — the sub a low-pass and the midbass a high-pass of the same corner, so the
    // pair crosses exactly there — with the midbass delayed by `midDelayMs`: the analytic pair the delay and the
    // inversion are read on.
    private static SubSolveRequest CrossingJunction(double midDelayMs)
    {
        JunctionClass junction = JunctionClass.Bass;
        var left = new List<JunctionPoint>
        {
            new("p5",
                new WayPlant("p5", 0.0, SyntheticJunction.LowPassPlant(junction, 80.0, 0.0)),
                new WayPlant("p5", midDelayMs, SyntheticJunction.HighPassPlant(junction, 80.0, midDelayMs)))
        };
        var right = new List<JunctionPoint>
        {
            new("p1",
                new WayPlant("p1", 0.0, SyntheticJunction.LowPassPlant(junction, 80.0, 0.0)),
                new WayPlant("p1", midDelayMs, SyntheticJunction.HighPassPlant(junction, 80.0, midDelayMs)))
        };

        return new SubSolveRequest(
            Left: new JunctionSide(Array.AsReadOnly(left.ToArray())),
            Right: new JunctionSide(Array.AsReadOnly(right.ToArray())),
            Filters: new SubFilters(null, null, null, null, SubLevelHighDb: 12.0),
            Profile: SyntheticJunction.Profile,
            Front: new FrontBlock(0.0),
            JunctionClass: junction);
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

            foreach (PythonReviewPointComparison point in entry.Points)
            {
                if (!point.WithinTolerance)
                {
                    lines.Add($"{entry.Key}.{point.PointId}: sumDb max={point.SumDb.MaxDifference} beyond={point.SumDb.BinsBeyondTolerance}");
                }
            }
        }

        return string.Join(" | ", lines);
    }
}
