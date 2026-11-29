using FsCheck.Xunit;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Properties 29–31 (Req. 15.1, 15.4–15.8, 15.12, 15.13): the validity of the crossover candidates, the left/right symmetry
/// and the flat sum of the ideal Linkwitz-Riley 24 dB/oct pair.
/// </summary>
public sealed class CrossoverPlannerPropertyTests
{
    private static readonly DeviceProfile Profile = DeviceProfile.FromPreset("steg-ss-dsp12");

    // Feature: car-audio-alignment-wizard, Property 29: Candidatos de crossover válidos
    // **Validates: Requirements 15.1, 15.4, 15.7, 15.8, 15.13**
    [Property(MaxTest = 100)]
    public void EveryCandidateOfTheSpace_IsOnTheDeviceGrid_AndTheSeparationRuleHoldsItsSide(int seed)
    {
        // Req. 15.1, 15.13: for any corner and any family/slope the device offers, the lattice hands back a filter the
        // grid accepts, and a filter off the lattice is accepted only when it is on the grid too.
        int rate = CrossoverCandidateSpace.ProcessorSampleRateHz;
        double low = 40.0 + Math.Abs(seed % 200);
        double high = low + Math.Abs(seed % 400);
        foreach (FilterFamilySlopes family in Profile.Grid.Filters)
        {
            foreach (int slope in family.Slopes)
            {
                foreach (double hz in new[] { low, high })
                {
                    GridResult<FilterSetting> checkedFilter =
                        Profile.Grid.CheckFilter(new FilterSetting(family.Family, slope, hz));
                    Assert.Equal(checkedFilter.IsAccepted, CrossoverPlanner.IsOnGrid(Profile, checkedFilter.Value));
                }
            }
        }

        foreach (FilterSetting filter in CrossoverCandidateSpace.Lattice(Profile, (low, high)))
        {
            Assert.True(CrossoverPlanner.IsOnGrid(Profile, filter));
        }

        // Req. 15.8: a pair of DIFFERENT corners cannot separate both ways round, because the two readings at fc/2 and
        // 2·fc would ask each way to be under the other at the same frequency. Coincident corners are the exception: they
        // are the symmetric LR24 case, and both directions must pass.
        if (Math.Abs(low - high) > 1e-9)
        {
            var first = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, Math.Min(low, high));
            var second = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, Math.Max(low, high));
            Assert.False(
                CrossoverPlanner.MeetsSeparation(first, second, rate) &&
                CrossoverPlanner.MeetsSeparation(second, first, rate),
                "both directions of a pair of different corners cannot separate");
        }

        var coincident = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, low);
        Assert.True(CrossoverPlanner.MeetsSeparation(coincident, coincident, rate));

        // Req. 15.2, 15.3: the seeds are always in the space the bass junction searches, on the grid.
        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> seeds = CrossoverCandidateSpace.BassSeeds(Profile);
        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> pairs = CrossoverCandidateSpace.BassPairs(Profile);
        foreach ((FilterSetting subLp, FilterSetting mbHp) in seeds)
        {
            Assert.True(CrossoverPlanner.IsOnGrid(Profile, subLp));
            Assert.True(CrossoverPlanner.IsOnGrid(Profile, mbHp));
            Assert.Contains(pairs, pair =>
                pair.SubLp.Equals(subLp) && pair.MbHp.Equals(mbHp));
        }
    }

    [Fact]
    public void EveryCandidateThePlanEmits_IsOnTheGrid_AndRespectsTheBassMarginProtection()
    {
        // Req. 15.1, 15.4, 15.7, 15.13, read on the plan itself with the REAL engines: the emitted filters are on the
        // device's grid, a bass candidate whose sub leaks into the midbass's band never appears, and no upper candidate
        // costs the bass junction more than 0.1 octave.
        CrossoverPlan plan = Plan();
        Assert.NotEmpty(plan.Junctions[0].Top);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JunctionCandidates junction in plan.Junctions)
        {
            foreach (CrossoverCandidate candidate in junction.Top)
            {
                Assert.True(CrossoverPlanner.IsOnGrid(Profile, candidate.LowerLowPass), "the low-pass is off the grid");
                Assert.True(CrossoverPlanner.IsOnGrid(Profile, candidate.UpperHighPass), "the high-pass is off the grid");
                Assert.InRange(candidate.BassMarginDropOct, 0.0, 0.1 + 1e-9);
                if (junction.Junction != CrossoverPlanner.SubMidbass)
                {
                    Assert.True(CrossoverPlanner.MeetsSeparation(
                        candidate.LowerLowPass, candidate.UpperHighPass, CrossoverCandidateSpace.ProcessorSampleRateHz));
                }
                else
                {
                    Assert.NotNull(candidate.Bass);
                    Assert.False(candidate.Bass!.Leak is { Leaks: true }, "a leaking bass candidate was emitted");
                }

                Assert.True(seen.Add($"{junction.Junction}|{candidate.Rank}"));
            }
        }
    }

    // Built once per class: the planner is a pure function of its inputs, so the second reading cannot disagree with the
    // first, and the plan's own cost is paid once rather than once per example.
    private static readonly Lazy<CrossoverPlan> Planned = new(() =>
    {
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.5);
        return CrossoverPlanner.Plan(
            new PlannerInputs(request.Left, request.Right) with
            {
                MidbassMid = CrossoverPlannerGenerators
                    .BuildUpper(JunctionClass.MidbassMid, 300, 300, 0.0, 0.0, 2).ToInputs()
            },
            Profile,
            new PlannerOptions(BassFullEvaluations: 1));
    });

    private static CrossoverPlan Plan() => Planned.Value;

    // Feature: car-audio-alignment-wizard, Property 30: Simetria esquerda/direita
    // **Validates: Requirements 15.5, 15.6**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(CrossoverPlannerGenerators) })]
    public void TheChosenCandidate_MaximizesTheWorstSide_AndTheDifferenceCancelsTheArrivals(MinimaxCase sample)
    {
        // Req. 15.5: the choice maximizes the worst side, whatever order the table comes in.
        SymmetricChoice choice = CrossoverPlanner.ChooseMinimax(sample.Candidates);
        double worstOfChoice = double.NegativeInfinity;
        foreach (SideScores candidate in sample.Candidates)
        {
            worstOfChoice = Math.Max(worstOfChoice, Math.Min(candidate.Left, candidate.Right));
        }

        Assert.Equal(worstOfChoice, choice.WorstSideScore, 9);

        // The tie-break is deterministic: the same table reversed picks the same candidate.
        SymmetricChoice reversed = CrossoverPlanner.ChooseMinimax(sample.Candidates.Reverse());
        Assert.Equal(choice.Key, reversed.Key);

        // Req. 15.6: the proposed left/right difference is on the grid and within 0.10 ms of the opposite of the raw
        // arrival difference.
        int offset = (sample.Candidates[0].Key.Length % 7) * 3;
        double leftArrival = offset * 0.1;
        double rightArrival = leftArrival + (sample.Candidates.Count % 5) * 0.05;
        int ticks = CrossoverPlanner.LeftRightDifferenceTicks(leftArrival, rightArrival, Profile.Grid);
        double differenceMs = Profile.Grid.DelayMs(ticks);
        Assert.InRange(differenceMs, -Profile.Grid.MaxDelayMs, Profile.Grid.MaxDelayMs);
        Assert.True(Math.Abs(differenceMs - -(leftArrival - rightArrival)) <= JunctionConstants.LrOffsetToleranceMs,
            $"the difference {differenceMs} ms is more than 0.10 ms from {-(leftArrival - rightArrival)} ms");
    }

    // Feature: car-audio-alignment-wizard, Property 31: Soma plana do LR24 ideal
    // **Validates: Requirements 15.12**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(CrossoverPlannerGenerators) })]
    public void TheIdealLinkwitzRiley24Pair_SumsFlatWithinHalfADecibel(Lr24Case sample)
    {
        // Req. 15.12: for any crossing from 40 Hz to 5 kHz and any of the processor's rates, one octave either side the
        // sum stays within ±0.5 dB. A crossing above Nyquist has no octave to read and is skipped.
        if (sample.CrossingHz >= sample.ProcessorSampleRateHz / 2.0)
        {
            return;
        }

        double worst = CrossoverPlanner.Lr24WorstDeviationDb(sample.CrossingHz, sample.ProcessorSampleRateHz);

        Assert.True(worst <= 0.5,
            $"LR24 at {sample.CrossingHz} Hz and {sample.ProcessorSampleRateHz} Hz deviates {worst:F3} dB");
    }

    private static PlannerInputs MinimalInputs()
    {
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.5);
        return new PlannerInputs(request.Left, request.Right);
    }

    // One exact evaluation per pair, by the solver's own metrics, instead of its whole search: Property 29 is about what
    // the plan emits, not about how many delays the solver tried to get there.
    private static PlannerPorts CheapPorts() => PlannerPorts.Default with
    {
        BassSolve = request =>
        {
            JunctionScore score = SubIntegrationSolver.EvaluateAt(request, 0, subInvert: false, subLevelDb: 0.0, null);
            var candidate = new SubCandidate(
                FrontShiftTicks: 0, FrontShiftMs: 0.0, FrontShiftCm: 0.0, SubInvert: false, SubLevelDb: 0.0,
                SubGainDb: 0.0, FrontGainDb: 0.0, MarginOct: score.MarginOct, WorstWidthOct: score.WorstWidthOct,
                MedianWidthOct: score.MedianWidthOct, WorstLossDb: score.WorstLossDb, MedianLossDb: score.MedianLossDb,
                MedianDipDb: score.MedianDipDb, MeetsDipLimit: score.MeetsDipLimit, RobustNullDb: score.RobustNullDb,
                CrossingHz: score.CrossingHz, ResidualGroupDelayMs: double.NaN, ResidualGroupDelayDispersionMs: double.NaN,
                ResidualGroupDelayWorstMs: double.NaN, ResidualGroupDelayReason: "não lido",
                ResidualGroupDelays: Array.AsReadOnly(Array.Empty<SideGroupDelay>()), PowerSumDb: double.NaN, Leak: null,
                CycleSkips: Array.AsReadOnly(Array.Empty<CycleSkip>()), TapeSigmas: double.NaN, TapeDeltaCm: double.NaN,
                RotationDegrees: null, RotationCostMs: 0.0, AllPass: null, AllPassCostMs: 0.0,
                PredictedSumDb: score.PredictedSumDb);
            return new SubSolveResult(
                Array.AsReadOnly(new[] { candidate }), Array.Empty<string>(),
                ArrivalReading.Unavailable("não lido"), string.Empty);
        }
    };
}
