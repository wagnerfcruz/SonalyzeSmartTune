using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Review;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T29.3 scenarios the roadmap names: a preference that flips between the centre of the bench and a lateral point,
/// and a known delay read with different capture and DSP rates. The report carries the result per physical position, so
/// the flip is visible instead of averaged away.
/// </summary>
public sealed class PythonReviewPositionTests
{
    [Fact]
    public void APreferenceThatFlipsBetweenTheCentreAndALateralPoint_IsVisiblePerPosition()
    {
        // The centre of the bench (p5) needs no shift and the lateral point (p2) arrives 0.8 ms EARLY, so it needs a
        // 0.8 ms shift: the centre prefers the unshifted candidate and the lateral point prefers the shifted one. The
        // report must show the two orders separately, and the two engines must agree at each position.
        SubSolveRequest request = FlippedJunction();
        var candidates = new[]
        {
            new PythonReviewCandidate("unshifted", 0, false, 0.0),
            new PythonReviewCandidate("shifted", 80, false, 0.0)
        };
        PythonReviewInput input = PythonReviewContract.Build(request, candidates);
        PythonReviewReport report = PythonReview.Run(input, request);

        Assert.Equal(PythonReviewStatus.Ok, report.Status);
        Assert.True(report.Agrees, Describe(report));

        PythonReviewPositionResult centre = report.Positions.Single(position => position.Position == "central");
        PythonReviewPositionResult lateral = report.Positions.Single(position => position.Position == "esquerdo");

        // The centre prefers the unshifted candidate; the lateral point prefers the shifted one.
        Assert.Equal("unshifted", centre.CSharpChosen);
        Assert.Equal("shifted", lateral.CSharpChosen);
        Assert.NotEqual(centre.CSharpChosen, lateral.CSharpChosen);

        // Both engines agree at each position, so the flip is a property of the seat, not of an engine.
        Assert.True(centre.Agrees, "the engines agree at the centre");
        Assert.True(lateral.Agrees, "the engines agree at the lateral point");
        Assert.True(centre.WithinTolerance);
        Assert.True(lateral.WithinTolerance);
    }

    [Fact]
    public void AKnownDelayIsReadTheSameWithDifferentCaptureAndDspRates()
    {
        // The plants are read on the decision grid, which is the DSP's own; the capture rate only bounds the grid at
        // Nyquist. A 0.5 ms delay must read the same at 48 kHz and at 96 kHz of capture, because the grid and the
        // filters run at the DSP's rate in both cases.
        foreach (int captureRate in new[] { 48_000, 96_000 })
        {
            SubSolveRequest request = CrossingJunction(midDelayMs: 0.5, captureRateHz: captureRate);
            IReadOnlyList<SubIntegrationSolver.PointJunctionReading> points =
                SubIntegrationSolver.ReadPoints(request, frontShiftTicks: 0, subInvert: false, subLevelDb: 0.0);
            _ = points;

            Assert.NotEmpty(points);
            foreach (SubIntegrationSolver.PointJunctionReading point in points)
            {
                Assert.True(double.IsFinite(point.ResidualGroupDelayMs), $"capture {captureRate} Hz");
                Assert.InRange(point.ResidualGroupDelayMs, -0.5 - 1e-3, -0.5 + 1e-3);
            }
        }
    }

    [Fact]
    public void TheContractCarriesBothRates_AndTheBenchReadsTheSameDelayAtEach()
    {
        // The contract states the capture rate and the DSP rate separately; the bench reads the delay from the DSP's
        // grid, so the two capture rates give the same reading.
        foreach (int captureRate in new[] { 48_000, 96_000 })
        {
            SubSolveRequest request = CrossingJunction(midDelayMs: 0.5, captureRateHz: captureRate);
            PythonReviewInput input = PythonReviewContract.Build(
                request, new[] { new PythonReviewCandidate("c0", 0, false, 0.0) }, captureSampleRateHz: captureRate);

            Assert.Equal(captureRate, input.CaptureSampleRateHz);
            Assert.Equal(SyntheticJunction.ProcessorRate, input.ProcessorSampleRateHz);

            PythonReviewRun run = PythonReviewRunner.Run(input);
            Assert.True(run.IsOk, run.Message);
            PythonReviewCandidateReading reading = run.Answer!.Candidates.Single();
            Assert.All(reading.Points, point =>
            {
                Assert.NotNull(point.ResidualGroupDelayMs);
                Assert.InRange(point.ResidualGroupDelayMs!.Value, -0.5 - 1e-3, -0.5 + 1e-3);
            });
        }
    }

    // The centre of the bench (p5) needs no shift and the lateral point (p2) arrives 0.8 ms early, so it needs a
    // 0.8 ms shift: the two seats prefer different candidates.
    private static SubSolveRequest FlippedJunction()
    {
        JunctionClass junction = JunctionClass.Bass;
        var left = new List<JunctionPoint>
        {
            new("p5",
                new WayPlant("p5", 0.0, SyntheticJunction.LowPassPlant(junction, 80.0, 0.0)),
                new WayPlant("p5", 0.0, SyntheticJunction.HighPassPlant(junction, 80.0, 0.0)))
        };
        var right = new List<JunctionPoint>
        {
            new("p2",
                new WayPlant("p2", 0.0, SyntheticJunction.LowPassPlant(junction, 80.0, 0.0)),
                new WayPlant("p2", -0.8, SyntheticJunction.HighPassPlant(junction, 80.0, -0.8)))
        };

        return new SubSolveRequest(
            Left: new JunctionSide(Array.AsReadOnly(left.ToArray())),
            Right: new JunctionSide(Array.AsReadOnly(right.ToArray())),
            Filters: new SubFilters(null, null, null, null, SubLevelHighDb: 12.0),
            Profile: SyntheticJunction.Profile,
            Front: new FrontBlock(0.0),
            JunctionClass: junction);
    }

    // Two crossing ways, the midbass delayed by `midDelayMs`, read at `captureRateHz`.
    private static SubSolveRequest CrossingJunction(double midDelayMs, int captureRateHz)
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
        }

        return string.Join(" | ", lines);
    }
}
