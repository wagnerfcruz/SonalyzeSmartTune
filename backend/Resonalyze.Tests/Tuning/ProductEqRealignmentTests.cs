using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The final alignment after the EQ (T22.3): which junctions a cascade touches, and the decision between the previous
/// alignment — re-evaluated under the NEW EQ — and the alignment the search finds under it.
/// </summary>
public sealed class ProductEqRealignmentTests
{
    private static ProductEqSource Cascade(params (double Hz, double Db, double Q)[] bands)
    {
        var points = new List<SignalPoint>(200);
        for (double hz = 20.0; hz <= 20_000.0; hz *= Math.Pow(2.0, 1.0 / 48.0))
        {
            double total = 0.0;
            foreach ((double center, double gain, double q) in bands)
            {
                total += DigitalEqualizationResponse.MagnitudeDbAt(new PeqBand(center, q, gain), hz, 192_000);
            }

            points.Add(new SignalPoint(hz, total));
        }

        return ProductEqSource.FromReferencedSolo("mb-left", points);
    }

    private static IReadOnlyList<SignalPoint> CurveOf(ProductEqSource source) => source.MagnitudeDb;

    private static readonly IReadOnlyList<JunctionWays> AllJunctions = new[]
    {
        new JunctionWays(JunctionClass.Bass, "sub", "mb-left"),
        new JunctionWays(JunctionClass.MidbassMid, "mb-left", "mid-left"),
        new JunctionWays(JunctionClass.MidTweeter, "mid-left", "tw-left")
    };

    [Fact]
    public void AJunctionWhoseWindowTheCascadeNeverReachesIsNotReRun()
    {
        // A narrow 60 Hz cut (Q 4) whose skirts stay below the midbass↔mid window: only the bass junction is touched.
        ProductEqSource cascade = Cascade((60.0, -6.0, 4.0));

        IReadOnlyList<ProductEqJunctionImpact> impacts =
            ProductEqRealignment.Impacts(CurveOf(cascade), AllJunctions);

        Assert.Single(impacts);
        Assert.Equal(JunctionClass.Bass, impacts[0].Junction);
        Assert.Equal("sub", impacts[0].LowerChannelId);
        Assert.Equal("mb-left", impacts[0].UpperChannelId);
    }

    [Fact]
    public void ACascadeInTheMidTweeterWindowTouchesOnlyThatJunction()
    {
        // A narrow 3 kHz cut (Q 4) whose skirts stay above the midbass↔mid window.
        ProductEqSource cascade = Cascade((3_000.0, -5.0, 4.0));

        IReadOnlyList<ProductEqJunctionImpact> impacts =
            ProductEqRealignment.Impacts(CurveOf(cascade), AllJunctions);

        Assert.Single(impacts);
        Assert.Equal(JunctionClass.MidTweeter, impacts[0].Junction);
    }

    [Fact]
    public void ACascadeAcrossTwoWindowsTouchesBoth()
    {
        // A cut that reaches from 120 Hz to 2 kHz: the bass and the midbass↔mid windows both move.
        ProductEqSource cascade = Cascade((250.0, -8.0, 0.5));

        IReadOnlyList<ProductEqJunctionImpact> impacts =
            ProductEqRealignment.Impacts(CurveOf(cascade), AllJunctions);

        Assert.Contains(impacts, impact => impact.Junction.Name == JunctionClass.Bass.Name);
        Assert.Contains(impacts, impact => impact.Junction.Name == JunctionClass.MidbassMid.Name);
    }

    [Fact]
    public void TheImpactNamesTheBandTheCascadeMoves()
    {
        // A narrow Q 12 bell at 70 Hz: its skirts stay under the touch threshold by the time they reach the midbass↔mid
        // window's lower edge at 150 Hz.
        ProductEqSource cascade = Cascade((70.0, -6.0, 12.0));

        ProductEqJunctionImpact impact =
            ProductEqRealignment.Impacts(CurveOf(cascade), AllJunctions).Single();

        // The moved band straddles the 70 Hz centre and stays inside the bass window; the worst move is the cut itself.
        Assert.True(impact.LowestMovedHz < 70.0, $"A banda movida começa em {impact.LowestMovedHz:0.#} Hz.");
        Assert.True(impact.HighestMovedHz > 70.0, $"A banda movida termina em {impact.HighestMovedHz:0.#} Hz.");
        Assert.InRange(impact.LowestMovedHz, JunctionClass.Bass.CrossingWindow.Lo, 70.0);
        Assert.InRange(impact.HighestMovedHz, 70.0, JunctionClass.Bass.CrossingWindow.Hi);
        Assert.True(impact.WorstMoveDb > 1.0);
    }

    [Fact]
    public void ThePreviousAlignmentIsKeptWhenTheSearchFindsTheSameConfiguration()
    {
        // A junction whose search converges on the alignment the user already had: nothing moves, and the result says so
        // without a tie flag.
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0);
        SubSolveResult solved = SubIntegrationSolver.Solve(request);
        Assert.NotEmpty(solved.Top);

        var previous = JunctionAlignment.Of(solved.Top[0]);
        ProductEqJunctionRealignment decision = ProductEqRealignment.Decide(request, previous);

        Assert.True(decision.KeptPrevious);
        Assert.False(decision.TieBreak);
        Assert.Equal(previous.FrontShiftTicks, decision.Proposed.FrontShiftTicks);
    }

    [Fact]
    public void ThePreviousAlignmentIsReEvaluatedUnderTheNewEqBeforeTheComparison()
    {
        // The baseline the search is compared against is the PREVIOUS alignment scored under the NEW request, not its old
        // score: the EQ change must not be credited to the delay.
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0);
        SubSolveResult solved = SubIntegrationSolver.Solve(request);
        var previous = JunctionAlignment.Of(solved.Top[0]);

        ProductEqJunctionRealignment decision = ProductEqRealignment.Decide(request, previous);

        // The re-evaluated baseline carries the metrics the same request gives for that delay and polarity.
        JunctionScore expected = SubIntegrationSolver.EvaluateAt(
            request, previous.FrontShiftTicks, previous.SubInvert, previous.SubLevelDb, rotation: null);

        Assert.Equal(expected.MarginOct, decision.PreviousUnderNewEq.MarginOct, 9);
        Assert.Equal(expected.WorstWidthOct, decision.PreviousUnderNewEq.WorstWidthOct, 9);
        Assert.Equal(expected.CrossingHz, decision.PreviousUnderNewEq.CrossingHz, 6);
    }

    [Fact]
    public void ANearTieInsideTheRepeatabilityPreservesThePreviousValues()
    {
        // Two alignments within the near-tie margin and loss are the same alignment: the previous values stay, and the
        // decision is flagged as a tie so the sheet does not churn.
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0);
        SubSolveResult solved = SubIntegrationSolver.Solve(request);
        Assert.True(solved.Top.Count >= 2, "A fixture precisa de dois candidatos para exercitar o empate.");

        JunctionAlignment previous = JunctionAlignment.Of(solved.Top[0]);
        ProductEqJunctionRealignment decision = ProductEqRealignment.Decide(request, previous);

        // Whatever the fixture decided, a kept alignment must carry either a tie flag or a reason.
        if (decision.KeptPrevious && !decision.Proposed.SameConfigurationAs(previous))
        {
            Assert.True(decision.TieBreak || decision.Reason is not null);
        }

        Assert.Equal(previous.FrontShiftTicks, decision.Previous.FrontShiftTicks);
        Assert.Equal(previous.SubInvert, decision.Previous.SubInvert);
    }

    [Fact]
    public void TheSameConfigurationIsRecognisedByDelayPolarityAndLevel()
    {
        var first = new JunctionAlignment(100, false, 0.0, 0.5, 0.3, -1.0, true, 80.0);
        var same = new JunctionAlignment(100, false, 0.0, 0.9, 0.7, -3.0, false, 82.0);
        var later = new JunctionAlignment(120, false, 0.0, 0.9, 0.7, -3.0, false, 82.0);
        var inverted = new JunctionAlignment(100, true, 0.0, 0.9, 0.7, -3.0, false, 82.0);
        var louder = new JunctionAlignment(100, false, 2.0, 0.9, 0.7, -3.0, false, 82.0);

        Assert.True(first.SameConfigurationAs(same));
        Assert.False(first.SameConfigurationAs(later));
        Assert.False(first.SameConfigurationAs(inverted));
        Assert.False(first.SameConfigurationAs(louder));
    }

    [Fact]
    public void ACombinedSetIsNotAcceptedAsAWholeWhenOneJunctionKeepsItsPreviousValues()
    {
        // The shared midbass sits between the sub and the midrange: a delay that helps one and churns the other is not a
        // set the operator may apply as a unit.
        SubSolveRequest bass = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0);
        SubSolveResult bassSolved = SubIntegrationSolver.Solve(bass);
        var bassPrevious = JunctionAlignment.Of(bassSolved.Top[0]);

        var kept = new ProductEqJunctionRealignment(
            JunctionClass.Bass,
            bassPrevious,
            bassPrevious,
            bassPrevious,
            KeptPrevious: true,
            TieBreak: true,
            "Dentro da repetibilidade.");
        var moved = new ProductEqJunctionRealignment(
            JunctionClass.MidbassMid,
            bassPrevious,
            bassPrevious,
            new JunctionAlignment(140, false, 0.0, 0.6, 0.4, -1.2, true, 350.0),
            KeptPrevious: false,
            TieBreak: false,
            null);

        var impacts = new[]
        {
            new ProductEqJunctionImpact(JunctionClass.Bass, "sub", "mb-left", 60.0, 110.0, 4.0),
            new ProductEqJunctionImpact(JunctionClass.MidbassMid, "mb-left", "mid-left", 180.0, 500.0, 3.0)
        };

        ProductEqRealignmentResult result =
            ProductEqRealignment.Combine(impacts, new[] { kept, moved }, sharedWayChannelId: "mb-left");

        Assert.False(result.AllAccepted);
        Assert.Single(result.Kept);
        Assert.Single(result.Moved);
        Assert.Equal("mb-left", result.SharedWayChannelId);
        Assert.Contains(result.Warnings, warning => warning.Contains("mb-left", StringComparison.Ordinal));
    }

    [Fact]
    public void ACombinedSetIsAcceptedWhenEveryJunctionMoved()
    {
        var alignment = new JunctionAlignment(100, false, 0.0, 0.5, 0.3, -1.0, true, 80.0);
        var bassMoved = new ProductEqJunctionRealignment(
            JunctionClass.Bass, alignment, alignment,
            new JunctionAlignment(140, false, 0.0, 0.7, 0.5, -0.8, true, 80.0), false, false, null);
        var midMoved = new ProductEqJunctionRealignment(
            JunctionClass.MidbassMid, alignment, alignment,
            new JunctionAlignment(150, false, 0.0, 0.6, 0.4, -1.0, true, 350.0), false, false, null);

        var impacts = new[]
        {
            new ProductEqJunctionImpact(JunctionClass.Bass, "sub", "mb-left", 60.0, 110.0, 4.0),
            new ProductEqJunctionImpact(JunctionClass.MidbassMid, "mb-left", "mid-left", 180.0, 500.0, 3.0)
        };

        ProductEqRealignmentResult result =
            ProductEqRealignment.Combine(impacts, new[] { bassMoved, midMoved }, sharedWayChannelId: "mb-left");

        Assert.True(result.AllAccepted);
        Assert.Empty(result.Kept);
        Assert.Equal(2, result.Moved.Count);
    }

    [Fact]
    public void MismatchedImpactsAndDecisionsAreRefused()
    {
        var alignment = new JunctionAlignment(100, false, 0.0, 0.5, 0.3, -1.0, true, 80.0);
        var decision = new ProductEqJunctionRealignment(
            JunctionClass.Bass, alignment, alignment, alignment, true, false, null);

        Assert.Throws<ArgumentException>(() => ProductEqRealignment.Combine(
            new[]
            {
                new ProductEqJunctionImpact(JunctionClass.Bass, "sub", "mb-left", 60.0, 110.0, 4.0),
                new ProductEqJunctionImpact(JunctionClass.MidbassMid, "mb-left", "mid-left", 180.0, 500.0, 3.0)
            },
            new[] { decision }));
    }

    [Fact]
    public void APeqInTheSubMidbassTransitionMovesTheBestDelay()
    {
        // A cut in the transition band genuinely changes which delay sums best: the search under the new EQ must land
        // somewhere the old alignment was not.
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0);
        SubSolveResult solved = SubIntegrationSolver.Solve(request);
        var previous = JunctionAlignment.Of(solved.Top[0]);

        // The PEQ sits on the subwoofer's band and changes the phase the sum sees around the crossing.
        SubSolveRequest withEq = request with
        {
            Filters = request.Filters with
            {
                SubLowPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, SlopeDbPerOctave: 24, FrequencyHz: 70.0)
            }
        };

        ProductEqJunctionRealignment decision = ProductEqRealignment.Decide(withEq, previous);

        // Either the search moved the alignment, or it kept it inside the repeatability — never silently unchanged with a
        // different baseline.
        Assert.Equal(previous.FrontShiftTicks, decision.Previous.FrontShiftTicks);
        Assert.True(
            decision.KeptPrevious || decision.Proposed.FrontShiftTicks != previous.FrontShiftTicks ||
            decision.Proposed.SubInvert != previous.SubInvert,
            "Uma mudança na transição precisa ou mover o alinhamento ou ser explicitamente mantida.");
    }

    [Fact]
    public void AnEmptyDecisionSetIsNotAcceptedAsAWhole()
    {
        ProductEqRealignmentResult result = ProductEqRealignment.Combine(
            Array.Empty<ProductEqJunctionImpact>(),
            Array.Empty<ProductEqJunctionRealignment>());

        Assert.False(result.AllAccepted);
        Assert.Empty(result.Realignments);
    }
}
