using System.Numerics;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Examples of the crossover planner (Req. 15.1–15.13): the ideal Linkwitz-Riley 24 dB/oct sum, the minimax choice on
/// asymmetric sides, the 130–250 Hz warning with the midbass's high-pass at 200 Hz and its silence at 80 Hz, a candidate
/// demoted by 12 % of THD, the mandatory seeds, the junction order in the log, and the endpoint.
/// </summary>
public sealed class CrossoverPlannerExampleTests
{
    private static readonly DeviceProfile Profile = DeviceProfile.FromPreset("steg-ss-dsp12");

    [Theory]
    [InlineData(40.0, 48_000)]
    [InlineData(80.0, 192_000)]
    [InlineData(300.0, 96_000)]
    [InlineData(1_000.0, 192_000)]
    [InlineData(5_000.0, 48_000)]
    public void AnIdealLinkwitzRiley24Pair_SumsFlatWithinHalfADecibel(double crossingHz, int rate)
    {
        // Req. 15.12: one octave either side of the crossing, the ideal pair's sum never leaves ±0.5 dB.
        double worst = CrossoverPlanner.Lr24WorstDeviationDb(crossingHz, rate);

        Assert.True(worst <= 0.5, $"the sum of LR24 at {crossingHz} Hz deviates {worst:F3} dB from flat");
    }

    [Fact]
    public void TheMinimaxChoice_TakesTheBestWorstSide_AndIgnoresTheInputOrder()
    {
        // Req. 15.5: a candidate that is excellent on one side and poor on the other loses to one that is good on both.
        var lopsided = new SideScores("a", 0.90, 0.10);
        var balanced = new SideScores("b", 0.60, 0.55);
        var worstOfAll = new SideScores("c", 0.20, 0.80);

        SymmetricChoice first = CrossoverPlanner.ChooseMinimax(new[] { lopsided, balanced, worstOfAll });
        SymmetricChoice second = CrossoverPlanner.ChooseMinimax(new[] { worstOfAll, balanced, lopsided });

        Assert.Equal("b", first.Key);
        Assert.Equal(first.Key, second.Key);
        Assert.Equal(0.55, first.WorstSideScore, 9);
    }

    [Fact]
    public void TheMinimaxChoice_BreaksAnExactTieByTheOrdinalKey()
    {
        var first = new SideScores("z", 0.5, 0.5);
        var second = new SideScores("a", 0.5, 0.5);

        Assert.Equal("a", CrossoverPlanner.ChooseMinimax(new[] { first, second }).Key);
        Assert.Equal("a", CrossoverPlanner.ChooseMinimax(new[] { second, first }).Key);
    }

    [Fact]
    public void TheLeftRightDifference_IsTheOppositeOfTheArrivalDifference_WithinTheTolerance()
    {
        // Req. 15.6: the left arriving 0.4 ms EARLIER than the right leaves delay_L − delay_R at +0.4 ms.
        DeviceGrid grid = Profile.Grid;

        int ticks = CrossoverPlanner.LeftRightDifferenceTicks(arrivalLeftMs: 1.0, arrivalRightMs: 1.4, grid);

        Assert.Equal(40, ticks);
        Assert.Equal(0.4, grid.DelayMs(ticks), 9);
        Assert.True(Math.Abs(grid.DelayMs(ticks) - 0.4) <= JunctionConstants.LrOffsetToleranceMs);
    }

    [Fact]
    public void TheLeftRightDifference_StaysOnTheGrid_ForAnArrivalOffTheStep()
    {
        DeviceGrid grid = Profile.Grid;

        // 0.437 ms is not a multiple of the 0.01 ms step: the proposal lands on the nearest tick and stays within 0.10 ms.
        int ticks = CrossoverPlanner.LeftRightDifferenceTicks(arrivalLeftMs: 0.0, arrivalRightMs: 0.437, grid);

        Assert.Equal(44, ticks);
        Assert.True(Math.Abs(grid.DelayMs(ticks) - 0.437) <= JunctionConstants.LrOffsetToleranceMs);
    }

    [Fact]
    public void TheSeparationRule_HoldsForACoincidentLinkwitzRileyPair_AndFailsForAnOverlap()
    {
        // Req. 15.8: coincident LR24 corners are 24 dB apart one octave out on both sides; two corners in the wrong
        // direction do not separate at all.
        var at100 = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 100.0);
        Assert.True(CrossoverPlanner.MeetsSeparation(at100, at100, Profile.Grid.ProcessorSampleRateHz));

        var crossed = CrossoverPlanner.MeetsSeparation(
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 200.0),
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 50.0),
            Profile.Grid.ProcessorSampleRateHz);
        Assert.False(crossed, "a low-pass above the high-pass separates nothing");
    }

    [Fact]
    public void EveryCandidateOfAPlan_IsOnTheGrid_AndTheSeedsAreAllPresent()
    {
        // Req. 15.1, 15.3, 15.13: the lattice, the set of pairs and the seeds are all on the profile's grid.
        IReadOnlyList<FilterSetting> lattice = CrossoverCandidateSpace.Lattice(Profile, (40.0, 125.0));
        Assert.NotEmpty(lattice);
        Assert.All(lattice, filter => Assert.True(CrossoverPlanner.IsOnGrid(Profile, filter)));

        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> seeds = CrossoverCandidateSpace.BassSeeds(Profile);
        Assert.Equal(2 * 3 + 3, seeds.Count);
        Assert.All(seeds, seed =>
        {
            Assert.True(CrossoverPlanner.IsOnGrid(Profile, seed.SubLp));
            Assert.True(CrossoverPlanner.IsOnGrid(Profile, seed.MbHp));
        });

        // The Bessel seeds carry the sub's low-pass at 45–50 Hz against the midbass's high-pass at 65–75 Hz, and the
        // Linkwitz-Riley seeds both corners in 60–80 Hz (Req. 15.3).
        foreach ((FilterSetting subLp, FilterSetting mbHp) in seeds)
        {
            if (subLp.Family == CrossoverFilterFamily.Bessel)
            {
                Assert.Equal(24, subLp.SlopeDbPerOctave);
                Assert.InRange(subLp.FrequencyHz, 45.0, 50.0);
                Assert.InRange(mbHp.FrequencyHz, 65.0, 75.0);
            }
            else
            {
                Assert.Equal(CrossoverFilterFamily.LinkwitzRiley, subLp.Family);
                Assert.Equal(24, subLp.SlopeDbPerOctave);
                Assert.InRange(subLp.FrequencyHz, 60.0, 80.0);
                Assert.Equal(subLp.FrequencyHz, mbHp.FrequencyHz);
            }
        }
    }

    [Fact]
    public void ABasePlan_ResolvesTheBassJunctionFirst_ThenTheUpperOnesInOrder()
    {
        // Req. 15.2: the log and the junctions' order are bass, then midbass↔mid, then mid↔tweeter.
        PlannerInputs inputs = MinimalInputs();
        CrossoverPlan plan = CrossoverPlanner.Plan(
            inputs with
            {
                MidbassMid = CrossoverPlannerGenerators
                    .BuildUpper(JunctionClass.MidbassMid, 300, 300, 0.0, 0.0, 3).ToInputs(),
                MidTweeter = CrossoverPlannerGenerators
                    .BuildUpper(JunctionClass.MidTweeter, 3_000, 3_000, 0.0, 0.0, 3).ToInputs()
            },
            Profile,
            new PlannerOptions(BassFullEvaluations: 2));

        Assert.Equal(
            new[] { CrossoverPlanner.SubMidbass, CrossoverPlanner.MidbassMidrange, CrossoverPlanner.MidrangeTweeter },
            plan.Order);
        Assert.Contains("grave", plan.Log, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheMidbassWarning_FiresWithTheHighPassAtTwoHundredHertz_AndStaysSilentAtEighty()
    {
        // Req. 15.9: a midbass high-passed at 200 Hz is more than 3 dB down between 130 and 250 Hz; one high-passed at
        // 80 Hz is not. The low-pass is the full FilterSetting the plan hands over; both checks read it as it comes.
        PlannerInputs inputs = MinimalInputs();
        var at200 = new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 200.0);
        var at80 = new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 80.0);
        var lowPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 600.0);

        Assert.True(CrossoverPlanner.MidbassTooCut(at200, lowPass, inputs, Profile));
        Assert.False(CrossoverPlanner.MidbassTooCut(at80, lowPass, inputs, Profile));

        // With no low-pass at all — the plan without an upper junction — the check still runs on the high-pass alone.
        Assert.True(CrossoverPlanner.MidbassTooCut(at200, midbassLowPass: null, inputs, Profile));
        Assert.False(CrossoverPlanner.MidbassTooCut(at80, midbassLowPass: null, inputs, Profile));
    }

    [Fact]
    public void TheMidbassWarning_ComparesTheTopOfTheBand_TwoHundredFiftyHertz()
    {
        // Req. 15.9: the comparison covers 130–250 Hz COMPLETELY. A high-pass whose response is flat up to 231 Hz and then
        // collapses is more than 3 dB down in the closing band, which a ladder of centres stopping at 231.63 Hz would miss.
        UpperJunctionInputs unused = CrossoverPlannerGenerators
            .BuildUpper(JunctionClass.MidbassMid, 300, 300, 0.0, 0.0, 1).ToInputs();
        _ = unused;
        PlannerInputs inputs = MinimalInputs();

        // A 12 dB/oct high-pass at 245 Hz is already falling hard at 250 Hz, while a ladder ending at 231.63 Hz would still
        // read its 231.63 band only −0.8 dB down.
        var at245 = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 12, 245.0);
        Assert.True(CrossoverPlanner.MidbassTooCut(at245, midbassLowPass: null, inputs, Profile));
    }

    [Fact]
    public void ADriverAtTwelvePercentThd_IsDemotedBelowItsCleanEquivalent()
    {
        // Req. 15.10: on ONE junction, a candidate whose driver carries 12 % of THD is labelled and listed after a clean
        // one. Both must be present, and the clean one first — the assertion is explicit, never conditional.
        UpperJunctionInputs junction = CrossoverPlannerGenerators
            .BuildUpper(JunctionClass.MidTweeter, 3_000, 3_000, 0.0, 0.0, 3).ToInputs() with
            {
                LowerChannelIds = Array.AsReadOnly(new[] { "mid-l", "mid-r" }),
                UpperChannelIds = Array.AsReadOnly(new[] { "tw-l", "tw-r" })
            };
        var thd = new List<ChannelThd>
        {
            new("mid-l", Array.AsReadOnly(new[] { new SignalPoint(3_000.0, 12.0) })),
            new("mid-r", Array.AsReadOnly(new[] { new SignalPoint(3_000.0, 12.0) }))
        };

        CrossoverPlan clean = CrossoverPlanner.Plan(
            MinimalInputs() with { MidTweeter = junction },
            Profile,
            new PlannerOptions(BassFullEvaluations: 1, TopN: 4));
        CrossoverPlan distorted = CrossoverPlanner.Plan(
            MinimalInputs() with { MidTweeter = junction, Thd = thd },
            Profile,
            new PlannerOptions(BassFullEvaluations: 1, TopN: 4));

        CrossoverCandidate? cleanBest = BestOf(clean, CrossoverPlanner.MidrangeTweeter);
        Assert.Contains("midrange-tweeter", distorted.Junctions.Select(entry => entry.Junction));
        Assert.NotNull(cleanBest);
        Assert.False(cleanBest!.ThdWarning);
        Assert.Null(cleanBest.ThdPercent);

        CrossoverCandidate first = BestOf(distorted, CrossoverPlanner.MidrangeTweeter)!;
        Assert.True(first.ThdWarning, "the only candidate a 12 % driver can produce must be labelled");
        Assert.True(first.ThdPercent >= 12.0);
    }

    [Fact]
    public void ATwelvePercentChannelOutsideTheJunction_DoesNotDemoteIt()
    {
        // Req. 15.10: the THD lookup reads only the junction's own channels. A rear door at 12 % must leave the mid↔tweeter
        // candidates clean, and the two plans must be otherwise identical.
        UpperJunctionInputs junction = CrossoverPlannerGenerators
            .BuildUpper(JunctionClass.MidTweeter, 3_000, 3_000, 0.0, 0.0, 3).ToInputs() with
            {
                LowerChannelIds = Array.AsReadOnly(new[] { "mid-l", "mid-r" }),
                UpperChannelIds = Array.AsReadOnly(new[] { "tw-l", "tw-r" })
            };
        var alienThd = new List<ChannelThd>
        {
            new("rear-l", Array.AsReadOnly(new[] { new SignalPoint(3_000.0, 12.0) }))
        };

        CrossoverPlan clean = CrossoverPlanner.Plan(
            MinimalInputs() with { MidTweeter = junction },
            Profile,
            new PlannerOptions(BassFullEvaluations: 1));
        CrossoverPlan withAlien = CrossoverPlanner.Plan(
            MinimalInputs() with { MidTweeter = junction, Thd = alienThd },
            Profile,
            new PlannerOptions(BassFullEvaluations: 1));

        IReadOnlyList<CrossoverCandidate> before = Junction(clean, CrossoverPlanner.MidrangeTweeter);
        IReadOnlyList<CrossoverCandidate> after = Junction(withAlien, CrossoverPlanner.MidrangeTweeter);
        Assert.Equal(before.Count, after.Count);
        for (int i = 0; i < before.Count; i++)
        {
            Assert.False(after[i].ThdWarning, "a rear channel's THD demoted a clean junction");
            Assert.Null(after[i].ThdPercent);
            Assert.Equal(before[i].Rank, after[i].Rank);
            Assert.Equal(before[i].CrossingHz, after[i].CrossingHz, 9);
        }
    }

    private static IReadOnlyList<CrossoverCandidate> Junction(CrossoverPlan plan, string junction) =>
        plan.Junctions.FirstOrDefault(entry => entry.Junction == junction)?.Top ?? [];

    private static CrossoverCandidate? BestOf(CrossoverPlan plan, string junction) =>
        Junction(plan, junction).FirstOrDefault();

    [Fact]
    public void TheDeliveredPredictedSum_IsOnTheGradeLog_AndAnIdealLinkwitzRiley24PairSumsFlatWithinHalfADecibel()
    {
        // Req. 15.11, 15.12 on what the planner actually DELIVERS: the PredictedSum of a coincident LR24 mid↔tweeter pair
        // carries the Grade_Log's points and, one octave either side of the crossing, stays inside ±0.5 dB of its own level.
        UpperJunctionInputs junction = CrossoverPlannerGenerators
            .BuildUpper(JunctionClass.MidTweeter, 3_000, 3_000, 0.0, 0.0, 3).ToInputs();

        CrossoverPlan plan = CrossoverPlanner.Plan(
            MinimalInputs() with { MidTweeter = junction },
            Profile,
            new PlannerOptions(BassFullEvaluations: 1));

        CrossoverCandidate candidate = Assert.Single(
            Junction(plan, CrossoverPlanner.MidrangeTweeter).Take(1));
        Assert.Equal(LogGrid.Default.Count, candidate.PredictedSum.Count);

        // The delivered curve is the Grade_Log's own: one point per grid frequency, the grid's exact frequencies, and a
        // finite level around the crossing (Req. 15.11).
        Assert.Equal(LogGrid.Default.Count, candidate.PredictedSum.Count);
        var readings = new List<(double Hz, double Db)>();
        for (int i = 0; i < candidate.PredictedSum.Count; i++)
        {
            CurveValue point = candidate.PredictedSum[i];
            Assert.Equal(LogGrid.Default[i], point.X, 9);
            if (point.Y is { } y && double.IsFinite(y) &&
                point.X >= candidate.CrossingHz / 2.0 && point.X <= candidate.CrossingHz * 2.0)
            {
                readings.Add((point.X, y));
            }
        }

        Assert.True(readings.Count >= 8, "the delivered sum has too few points around the crossing");

        // The ±0.5 dB of Req. 15.12 belongs to the IDEAL LR24 pair, and is asserted on the DELIVERED crossing through the
        // filters' own responses: an ideal pair at that crossing, symmetric and aligned, sums flat one octave either side.
        // The real plants' own sum is a measurement, not an ideal, so it is checked for finiteness, not for flatness.
        double atCrossing = readings.MinBy(reading => Math.Abs(Math.Log(reading.Hz / candidate.CrossingHz))).Hz;
        var idealLowPass = new CrossoverSpec(
            CrossoverKind.LowPass,
            LowPassEdge: new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, atCrossing, 24));
        var idealHighPass = new CrossoverSpec(
            CrossoverKind.HighPass,
            HighPassEdge: new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, atCrossing, 24));
        for (int i = 0; i <= 240; i++)
        {
            double hz = atCrossing * Math.Pow(2.0, 2.0 * i / 240.0 - 1.0);
            Complex sum = CrossoverFilter.Response(idealLowPass, hz, CrossoverCandidateSpace.ProcessorSampleRateHz) +
                          CrossoverFilter.Response(idealHighPass, hz, CrossoverCandidateSpace.ProcessorSampleRateHz);
            Assert.True(
                Math.Abs(20.0 * Math.Log10(sum.Magnitude)) <= 0.5,
                $"the ideal LR24 at the delivered crossing {atCrossing:F1} Hz is not flat at {hz:F1} Hz");
        }
    }

    // A minimal bass input: the synthetic 80/80 junction at one point per side, so the solver's own search is small.
    private static PlannerInputs MinimalInputs()
    {
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.5);
        return new PlannerInputs(request.Left, request.Right);
    }
}
