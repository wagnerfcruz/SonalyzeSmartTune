using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Review;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The three T29 audit findings: a non-positive timeout must never reach the process (nor the route), the candidate's
/// key and the Margin's frontier must carry the rotation and the all-pass, and the phase comparison must be circular
/// at ±180°. Each test fails against the code the audit flagged.
/// </summary>
public sealed class PythonReviewAuditFixTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-2)]
    public void TheRunnerRefusesANonPositiveTimeout_InsteadOfWaitingForever(int timeoutMs)
    {
        // WaitForExit(-1) waits forever and WaitForExit(-2) throws: neither may be reached with a value the caller gave.
        PythonReviewInput input = Contract();

        ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(
            () => PythonReviewRunner.Run(input, timeoutMs: timeoutMs));

        Assert.Equal("timeoutMs", error.ParamName);
        Assert.Contains("positivo", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-2)]
    public void TheReviewRefusesANonPositiveTimeout_BeforeRunningTheBench(int timeoutMs)
    {
        // The review delegates to the runner, which refuses the value: the review must surface the same refusal instead
        // of starting a process.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.0, subDelayMs: 0.0);
        PythonReviewInput input = PythonReviewContract.Build(
            request, new[] { new PythonReviewCandidate("c0", 0, false, 0.0) });

        Assert.Throws<ArgumentOutOfRangeException>(
            () => PythonReview.Run(input, request, timeoutMs: timeoutMs));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-2)]
    public void TheEndpointAnswers400_ForANonPositiveTimeout_WithoutA500(int timeoutMs)
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        var result = PythonReviewEndpoints.Review(new PythonReviewRequest(TimeoutMs: timeoutMs), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        var extensions = problem.ProblemDetails.Extensions;
        Assert.Equal(PythonReviewEndpoints.InvalidRequestCode, extensions[ApiProblems.CodeKey]);
        string message = Assert.IsType<string>(extensions[ApiProblems.MessageKey]);
        Assert.Contains("positivo", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(timeoutMs.ToString(CultureInfo.InvariantCulture), message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCandidateKeyCarriesTheRotationAndTheAllPass_SoTwoFrontiersNeverCollide()
    {
        // The same (ticks, polarity, level) with a different rotation, and with a different all-pass: the keys must differ,
        // or the contract's dictionary and the report's comparison would merge two different chains.
        SubCandidate plain = Candidate(rotation: null, allPass: null);
        SubCandidate rotated = Candidate(rotation: 90.0, allPass: null);
        SubCandidate rotatedOther = Candidate(rotation: 180.0, allPass: null);
        SubCandidate allPassed = Candidate(rotation: null, allPass: new AllPassSetting(2, 120.0, 1.0));
        SubCandidate allPassedOther = Candidate(rotation: null, allPass: new AllPassSetting(1, 120.0, 1.0));

        string[] keys =
        {
            PythonReviewEndpoints.CandidateKeyOf(plain),
            PythonReviewEndpoints.CandidateKeyOf(rotated),
            PythonReviewEndpoints.CandidateKeyOf(rotatedOther),
            PythonReviewEndpoints.CandidateKeyOf(allPassed),
            PythonReviewEndpoints.CandidateKeyOf(allPassedOther)
        };

        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());

        // The key is invariant: it never depends on the machine's culture.
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
            Assert.Equal(keys[1], PythonReviewEndpoints.CandidateKeyOf(rotated));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void TheMarginNeverMixesTwoFrontiers_WhenOnlyTheRotationOrTheAllPassDiffer()
    {
        // Two candidates at the same ticks, polarity and level but different rotations: the second must not lower the
        // first's Margin, because it is a different frontier. The report's C# Margin and the bench's must agree on both.
        // The rotation lane must be VERIFIED, or the solver would refuse to simulate a rotation at all (Req. 12.7).
        DeviceProfile verified = SyntheticJunction.Profile.WithFingerprint(
            DeviceFactKeys.RotationLaw,
            new RotationLawFact(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null),
            new FitError(0.1, 0.2, 1.0, 2.0));
        Assert.True(verified.CanProposeRotation, "the test needs the rotation lane verified or it asserts nothing");

        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2, midDelayMs: 0.0, subDelayMs: 0.0)
            with { Profile = verified };
        var candidates = new[]
        {
            new PythonReviewCandidate("plain", 0, false, 0.0),
            new PythonReviewCandidate("rotated", 0, false, 0.0, RotationDegrees: 90.0)
        };
        PythonReviewInput input = PythonReviewContract.Build(request, candidates);

        PythonReviewRun run = PythonReviewRunner.Run(input);
        Assert.True(run.IsOk, run.Message);

        PythonReviewReport report = PythonReview.Compare(input, request, run);
        Assert.Equal(PythonReviewStatus.Ok, report.Status);
        Assert.True(report.Agrees, Describe(report));

        // Each candidate's Margin is its own width: the rotated one is not in the plain one's neighbourhood.
        foreach (PythonReviewCandidateReading reading in run.Answer!.Candidates)
        {
            Assert.Equal(reading.WorstWidthOct, reading.MarginOct, 9);
        }

        Assert.All(report.Calculation, entry => Assert.True(entry.WithinTolerance, entry.Key));
    }

    [Fact]
    public void ThePhaseComparisonIsCircularAt180Degrees()
    {
        // +179.9999° and −179.9999° are 0.0002° apart: a plain subtraction would report 359.9998° and flag a divergence
        // that does not exist. The audit's exact case, pinned on the arithmetic itself.
        double nearWrap = PythonReview.CircularDifferenceDeg(179.9999, -179.9999);
        Assert.InRange(nearWrap, 0.0001, 0.0003);
        Assert.True(nearWrap <= 1e-3, "a tenth of a degree apart is inside the 1e-3° tolerance");

        // +179° and −179° are 2° apart and must still be flagged.
        double acrossWrap = PythonReview.CircularDifferenceDeg(179.0, -179.0);
        Assert.InRange(acrossWrap, 1.999, 2.001);
        Assert.True(acrossWrap > 1e-3, "two degrees apart is outside the 1e-3° tolerance");

        // The identity and the symmetry the formula must keep.
        Assert.Equal(0.0, PythonReview.CircularDifferenceDeg(37.0, 37.0), 12);
        Assert.Equal(
            PythonReview.CircularDifferenceDeg(10.0, 350.0),
            PythonReview.CircularDifferenceDeg(350.0, 10.0),
            12);
        Assert.Equal(20.0, PythonReview.CircularDifferenceDeg(10.0, 350.0), 9);
    }

    [Fact]
    public void A360DegreeShiftIsTheSamePhase_InTheReport()
    {
        // The wrap is also exercised end to end: a bench phase shifted by a whole turn must not turn an agreeing pair
        // into a calculation divergence.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.0, subDelayMs: 0.0);
        var candidates = new[] { new PythonReviewCandidate("c0", 0, false, 0.0) };
        PythonReviewInput input = PythonReviewContract.Build(request, candidates);

        PythonReviewRun honest = PythonReviewRunner.Run(input);
        Assert.True(honest.IsOk, honest.Message);

        PythonReviewAnswer answer = honest.Answer!;
        PythonReviewCandidateReading first = answer.Candidates[0];
        PythonReviewPoint point = first.Points[0];
        var phase = point.SumPhaseDeg.ToArray();
        int index = Array.FindIndex(phase, value => value is not null);
        Assert.True(index >= 0, "the summed response carries at least one phase bin");

        phase[index] = phase[index]!.Value + 360.0;
        var perturbedPoint = point with { SumPhaseDeg = phase };
        var perturbedPoints = first.Points.ToArray();
        perturbedPoints[0] = perturbedPoint;
        var perturbedCandidate = first with { Points = perturbedPoints };
        var perturbedCandidates = answer.Candidates.ToArray();
        perturbedCandidates[0] = perturbedCandidate;
        PythonReviewAnswer wrapped = answer with { Candidates = perturbedCandidates };

        PythonReviewReport report = PythonReview.Compare(
            input, request, new PythonReviewRun(PythonReviewStatus.Ok, wrapped, null, 0.0));

        PythonReviewPointComparison comparison = report.Calculation.Single().Points[0];
        Assert.True(
            comparison.SumPhaseDeg.WithinTolerance,
            $"a 360° shift is the same phase, got max {comparison.SumPhaseDeg.MaxDifference}");
    }

    private static SubCandidate Candidate(double? rotation, AllPassSetting? allPass) => new(
        FrontShiftTicks: 10,
        FrontShiftMs: 0.1,
        FrontShiftCm: 3.43,
        SubInvert: false,
        SubLevelDb: 0.0,
        SubGainDb: 0.0,
        FrontGainDb: 0.0,
        MarginOct: 0.5,
        WorstWidthOct: 1.0,
        MedianWidthOct: 1.2,
        WorstLossDb: -0.2,
        MedianLossDb: -0.1,
        MedianDipDb: -1.0,
        MeetsDipLimit: true,
        RobustNullDb: -6.0,
        CrossingHz: 80.0,
        ResidualGroupDelayMs: 0.0,
        ResidualGroupDelayDispersionMs: 0.0,
        ResidualGroupDelayWorstMs: 0.0,
        ResidualGroupDelayReason: null,
        ResidualGroupDelays: Array.Empty<SideGroupDelay>(),
        PowerSumDb: double.NaN,
        Leak: null,
        CycleSkips: Array.Empty<CycleSkip>(),
        TapeSigmas: double.NaN,
        TapeDeltaCm: double.NaN,
        RotationDegrees: rotation,
        RotationCostMs: 0.0,
        AllPass: allPass,
        AllPassCostMs: 0.0,
        PredictedSumDb: Array.Empty<Resonalyze.Tuning.Curves.CurveValue>());

    private static PythonReviewInput Contract()
    {
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.0, subDelayMs: 0.0);
        return PythonReviewContract.Build(
            request, new[] { new PythonReviewCandidate("c0", 0, false, 0.0) });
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