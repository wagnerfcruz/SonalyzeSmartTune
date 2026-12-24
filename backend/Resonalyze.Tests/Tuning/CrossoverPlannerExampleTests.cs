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
    public void TheWarningReadsTheHighPass_SoAValidLowPassAt250HzDoesNotFire()
    {
        // Req. 15.9: the rule asks whether the midbass is cut too much BETWEEN 130 and 250 Hz by the chain the plan hands
        // it — and the low-pass's own skirt is the crossover doing its job, not a cut. An LR24 at 250 Hz is −3 dB at 250 Hz
        // and −12 dB at 183 Hz by design; charging that to the warning made every legitimate 250 Hz crossover look like a
        // gutted midbass. The warning therefore reads the response WITHOUT the candidate's low-pass, so the same low-pass
        // over a flat high-pass stays silent while a real high-pass cut in the band still fires.
        PlannerInputs inputs = FlatMidbassInputs();
        var lowPassAt250 = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 250.0);
        var flatHighPass = new FilterSetting(CrossoverFilterFamily.Butterworth, 6, 30.0);
        var cutHighPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 220.0);

        Assert.False(
            CrossoverPlanner.MidbassTooCut(flatHighPass, lowPassAt250, inputs, Profile),
            "a valid 24 dB/oct low-pass at 250 Hz must NOT trip the 130–250 Hz warning");

        // The same low-pass with a high-pass that really guts the band: the warning still fires, so the rule did not simply
        // stop looking at 250 Hz.
        Assert.True(
            CrossoverPlanner.MidbassTooCut(cutHighPass, lowPassAt250, inputs, Profile),
            "a high-pass at 220 Hz under the same low-pass must still trip the warning");
    }

    [Fact]
    public void TheMidbassWarning_StaysSilentForAResponseFlatUpToThreeHundredFiftyHertz()
    {
        // Req. 15.9: the warning is about a DEPRESSION between 130 and 250 Hz. A midbass that runs flat to 350 Hz and then
        // falls is not cut in the warning's band, and the closing band — which now reaches above 250 Hz — must not turn a
        // healthy passband into a warning.
        PlannerInputs inputs = FlatMidbassInputs();
        var flatHighPass = new FilterSetting(CrossoverFilterFamily.Butterworth, 12, 40.0);
        var lowPassAt350 = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 350.0);

        Assert.False(CrossoverPlanner.MidbassTooCut(flatHighPass, lowPassAt350, inputs, Profile));
        Assert.False(CrossoverPlanner.MidbassTooCut(flatHighPass, midbassLowPass: null, inputs, Profile));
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
        // Req. 15.10, on ONE junction and ONE plan: the distortion is LOCALISED in frequency — 12 % around 2 kHz, under
        // 1 % from 3 kHz up — and the junction's window spans candidates whose crossing sits BELOW the 12 % (reading the
        // dirty band) and above it (reading only the clean part). Both coexist in the SAME result, and the clean one must
        // come first. A global "everything is 12 %" reading made the test unfalsifiable: the ordering it checked was the
        // insertion order, not the THD demotion.
        UpperJunctionInputs junction = CrossoverPlannerGenerators
            .BuildUpper(JunctionClass.MidTweeter, 2_500, 5_000, 0.0, 0.0, 3).ToInputs() with
            {
                LowerChannelIds = Array.AsReadOnly(new[] { "mid-l", "mid-r" }),
                UpperChannelIds = Array.AsReadOnly(new[] { "tw-l", "tw-r" })
            };
        var thd = new List<ChannelThd>
        {
            new("mid-l", Array.AsReadOnly(new[]
            {
                new SignalPoint(2_350.0, 12.0),
                new SignalPoint(2_450.0, 12.0),
                new SignalPoint(2_700.0, 0.4),
                new SignalPoint(3_500.0, 0.4)
            })),
            new("tw-l", Array.AsReadOnly(new[]
            {
                new SignalPoint(2_000.0, 0.3),
                new SignalPoint(3_500.0, 0.5)
            }))
        };

        CrossoverPlan plan = CrossoverPlanner.Plan(
            MinimalInputs() with { MidTweeter = junction, Thd = thd },
            Profile,
            new PlannerOptions(BassFullEvaluations: 1, TopN: 8));

        IReadOnlyList<CrossoverCandidate> candidates = Junction(plan, CrossoverPlanner.MidrangeTweeter);
        CrossoverCandidate? clean = candidates.FirstOrDefault(candidate => !candidate.ThdWarning);
        CrossoverCandidate? distorted = candidates.FirstOrDefault(candidate => candidate.ThdWarning);

        Assert.NotNull(clean);
        Assert.NotNull(distorted);
        Assert.True(distorted!.ThdPercent >= 12.0);
        int cleanIndex = IndexOf(candidates, clean!);
        int distortedIndex = IndexOf(candidates, distorted);
        Assert.True(
            cleanIndex < distortedIndex,
            $"the clean candidate is at {cleanIndex} and the 12 % one at {distortedIndex}: the demotion did not order them");
    }

    private static int IndexOf(IReadOnlyList<CrossoverCandidate> candidates, CrossoverCandidate candidate)
    {
        for (int i = 0; i < candidates.Count; i++)
        {
            if (ReferenceEquals(candidates[i], candidate))
            {
                return i;
            }
        }

        return -1;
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
        // Req. 15.11, 15.12 on what the planner actually DELIVERS, through the real plan: a profile whose only offered
        // edge is the ideal Linkwitz-Riley 24 dB/oct at one corner, unit plants on both ways, and nothing else left for the
        // pipeline to choose. The candidate's own PredictedSum must carry the Grade_Log's points and stay inside ±0.5 dB
        // one octave either side of the crossing. Injecting +6 dB anywhere in the delivered path fails this immediately —
        // which a check on freshly built filters never could.
        const double cornerHz = 3_000.0;
        int rate = 192_000;
        DeviceProfile narrow = NarrowProfile(cornerHz, rate);
        UpperJunctionInputs junction = CrossoverPlannerGenerators
            .BuildUpper(JunctionClass.MidTweeter, cornerHz, cornerHz, 0.0, 0.0, 3).ToInputs() with
            {
                Left = UnitPlants(0.0, rate),
                Right = UnitPlants(0.0, rate),
                TuneSides = Array.AsReadOnly(new[]
                {
                    new JunctionTuneSide("esquerdo", [], DspChannelChain.Identity, [], DspChannelChain.Identity, rate),
                    new JunctionTuneSide("direito", [], DspChannelChain.Identity, [], DspChannelChain.Identity, rate)
                })
            };

        CrossoverPlan plan = CrossoverPlanner.Plan(
            MinimalInputs() with { MidTweeter = junction },
            narrow,
            new PlannerOptions(BassFullEvaluations: 1),
            PinnedProposal(cornerHz));
        CrossoverCandidate candidate = Assert.Single(
            Junction(plan, CrossoverPlanner.MidrangeTweeter).Take(1));

        Assert.Equal(LogGrid.Default.Count, candidate.PredictedSum.Count);
        Assert.InRange(candidate.CrossingHz, 1_200.0, 7_000.0);

        // The delivered curve is the Grade_Log's own: one point per grid frequency, the grid's exact frequencies, and a
        // finite level around the crossing (Req. 15.11).
        var readings = new List<(double Hz, double Db)>();
        for (int i = 0; i < candidate.PredictedSum.Count; i++)
        {
            CurveValue point = candidate.PredictedSum[i];
            Assert.Equal(LogGrid.Default[i], point.X, 9);
            if (point.Y is { } y && double.IsFinite(y) &&
                point.X >= cornerHz / 2.0 && point.X <= cornerHz * 2.0)
            {
                readings.Add((point.X, y));
            }
        }

        Assert.True(readings.Count >= 8, "the delivered sum has too few points around the crossing");

        foreach ((double hz, double db) in readings)
        {
            Assert.True(
                Math.Abs(db) <= 0.5,
                $"the delivered sum reads {db:F3} dB at {hz:F1} Hz, corner {cornerHz:F1} Hz");
        }
    }

    // The STEG reduced to a single offered edge — Linkwitz-Riley 24 dB/oct at one corner, at one rate — so the real plan
    // runs its whole pipeline over a candidate space of one instead of thousands.
    // The STEG with its filter grid reduced to ONE family/slope — Linkwitz-Riley 24 dB/oct — so the real plan runs its
    // whole pipeline over a handful of lattice corners instead of thousands. The step stays the catalog's 1 Hz, which is
    // what puts the requested corner on the grid.
    private static DeviceProfile NarrowProfile(double cornerHz, int rate) =>
        DeviceProfile.FromPreset(
            "steg-ss-dsp12",
            ProfileOverrides.Empty
                .With(DeviceFactKeys.FilterGrid,
                    new[] { new FilterFamilySlopes(CrossoverFilterFamily.LinkwitzRiley, [24]) },
                    FactStatus.UserProvided)
                .With(DeviceFactKeys.SampleRateHz, rate, FactStatus.UserProvided));

    // The fallback (no TuneSides) walks each (family, slope) group's corners in ROUNDS and, within a group, offers the pairs
    // from the widest inward. This guards the edge that a middle±offset/2 walk got wrong: it produced (1,1) and (1,2) for a
    // two-corner group — so (0,1) never entered — and stopped short of (0, last) for an even-length group. The widest pair
    // (at[0], at[last]) must be offered for every group with at least two corners, and no inverted or duplicated pair may be.
    [Fact]
    public void TheFallbackWithoutTuneSides_OffersTheWidestPairOfEveryGroup_AndNoInvertedOrDuplicatePair()
    {
        // A profile whose mid↔tweeter lattice is exactly [2000, 3000, 4000, 5000] — FOUR corners, an even length, which is the
        // shape the old middle±offset/2 walk failed: it stopped before (0, last) and so never offered 2000/5000.
        //
        // The two-corner shape is checked on the lattice directly, below, and not through Plan: the fallback only runs when
        // the junction carries NO TuneSides, and a narrow window can only be pinned through ResolveWindow, which needs
        // TuneSides with magnitudes — the two conditions exclude each other. With the STEG's 1 kHz maximum crossover step the
        // mid↔tweeter window is never narrower than four corners, so a two-corner GROUP can only arise for a narrower
        // window than this profile can express; the enumeration that fixes it is the same one the four-corner case exercises.
        foreach ((double stepHz, double[] expectedCorners) in new (double, double[])[]
                 {
                     (1_000.0, [2_000.0, 3_000.0, 4_000.0, 5_000.0])
                 })
        {
            DeviceProfile profile = StepProfile(stepHz);
            IReadOnlyList<FilterSetting> lattice =
                CrossoverCandidateSpace.Lattice(profile, JunctionClass.MidTweeter.LowPassBounds);
            Assert.Equal(expectedCorners, lattice.Select(edge => edge.FrequencyHz).Order().ToArray());

            IReadOnlyList<CrossoverCandidate> candidates = Junction(
                CrossoverPlanner.Plan(
                    FallbackInputs(profile.Grid.ProcessorSampleRateHz),
                    profile,
                    new PlannerOptions(BassFullEvaluations: 1, TopN: 30)),
                CrossoverPlanner.MidrangeTweeter);

            Assert.NotEmpty(candidates);

            // The widest pair is the extremes of the group, and it must be among what the plan delivered.
            double lowest = expectedCorners[0];
            double highest = expectedCorners[^1];
            Assert.Contains(
                candidates,
                candidate => candidate.LowerLowPass.FrequencyHz == lowest &&
                             candidate.UpperHighPass.FrequencyHz == highest);

            // No delivered pair is inverted (a low-pass above its high-pass), and no pair of edges is delivered twice.
            var seen = new HashSet<(double, double)>();
            foreach (CrossoverCandidate candidate in candidates)
            {
                Assert.True(
                    candidate.LowerLowPass.FrequencyHz <= candidate.UpperHighPass.FrequencyHz,
                    $"the pair {candidate.LowerLowPass.FrequencyHz} / {candidate.UpperHighPass.FrequencyHz} is inverted");
                Assert.True(
                    seen.Add((candidate.LowerLowPass.FrequencyHz, candidate.UpperHighPass.FrequencyHz)),
                    $"the pair {candidate.LowerLowPass.FrequencyHz} / {candidate.UpperHighPass.FrequencyHz} is delivered twice");
            }
        }
    }

    // The pair enumeration itself, for the group lengths the old middle±offset/2 walk got wrong: two corners (where it produced
    // (1,1) and (1,2) and never (0,1)), four corners (where it stopped before (0,3)), and an odd length for completeness. Every
    // group of at least two corners must include (0, last), and no pair may be inverted or repeated.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(9)]
    public void SeparatePairsInOrder_AlwaysOffersTheWidestPair_AndOnlyValidDistinctPairs(int count)
    {
        var corners = new List<FilterSetting>(count);
        for (int i = 0; i < count; i++)
        {
            corners.Add(new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 100.0 + i));
        }

        IReadOnlyList<(int Low, int High)> pairs =
            CrossoverPlanner.SeparatePairsInOrder(Array.AsReadOnly(corners.ToArray()));

        // Every unordered pair exactly once: count * (count - 1) / 2, all with low < high.
        Assert.Equal(count * (count - 1) / 2, pairs.Count);
        var seen = new HashSet<(int, int)>();
        foreach ((int low, int high) in pairs)
        {
            Assert.True(low < high, $"the pair ({low}, {high}) is inverted or degenerate");
            Assert.InRange(low, 0, count - 1);
            Assert.InRange(high, 0, count - 1);
            Assert.True(seen.Add((low, high)), $"the pair ({low}, {high}) appears twice");
        }

        // The widest pair is always offered — the guarantee the old middle-walk broke — while the pairs near the middle keep
        // the first slots, which is the order a THD example depends on.
        Assert.Contains((0, count - 1), pairs);
        var middlePartner = (count / 2 - 1, count / 2);
        if (count >= 2)
        {
            Assert.Contains(pairs[0], new[] { middlePartner, (count / 2, count / 2 + 1) });
        }
    }

    // The STEG reduced to Linkwitz-Riley 24 dB/oct at one crossover step, so the mid↔tweeter lattice has exactly the corners
    // the step draws over 1600–5000 Hz.
    private static DeviceProfile StepProfile(double stepHz) =>
        DeviceProfile.FromPreset(
            "steg-ss-dsp12",
            ProfileOverrides.Empty
                .With(DeviceFactKeys.FilterGrid,
                    new[] { new FilterFamilySlopes(CrossoverFilterFamily.LinkwitzRiley, [24]) },
                    FactStatus.UserProvided)
                .With(DeviceFactKeys.SampleRateHz, 192_000, FactStatus.UserProvided)
                .With(DeviceFactKeys.CrossoverFrequencyStepHz, stepHz, FactStatus.UserProvided));

    // Inputs for the FALLBACK path: the mid↔tweeter junction carries NO TuneSides, so the planner uses the profile's own
    // lattice instead of the tuner. The ways are unit plants on the junction's grid, and the bass junction is a real
    // low-pass/high-pass pair at 80 Hz so the plan has a reference and does not drown in its own leak gate.
    private static PlannerInputs FallbackInputs(int rate)
    {
        IReadOnlyList<UpperJunctionPoint> unitPoints = UnitOn(JunctionClass.MidTweeter, rate);
        var junction = new UpperJunctionInputs(JunctionClass.MidTweeter, unitPoints, unitPoints);

        IReadOnlyList<JunctionPoint> bassPoints = BassPairAt(80.0, rate);
        var side = new JunctionSide(Array.AsReadOnly(bassPoints.ToArray()));
        return new PlannerInputs(side, side) with { MidTweeter = junction };
    }

    private static IReadOnlyList<UpperJunctionPoint> UnitOn(JunctionClass junction, int rate)
    {
        double[] grid = JunctionReader.GridOf(junction);
        var values = new System.Numerics.Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            values[i] = System.Numerics.Complex.One;
        }

        WayPlant plant = new("p1", 0.0, new PointSpectrum(
            Array.AsReadOnly(grid), Array.AsReadOnly(values), rate));
        return Array.AsReadOnly(new[] { new UpperJunctionPoint(plant, plant) });
    }

    private static IReadOnlyList<JunctionPoint> BassPairAt(double cornerHz, int rate)
    {
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var sub = new System.Numerics.Complex?[grid.Length];
        var mid = new System.Numerics.Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            sub[i] = CrossoverFilter.Response(
                new CrossoverSpec(CrossoverKind.LowPass,
                    LowPassEdge: new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, cornerHz, 24)),
                grid[i], rate);
            mid[i] = CrossoverFilter.Response(
                new CrossoverSpec(CrossoverKind.HighPass,
                    HighPassEdge: new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, cornerHz, 24)),
                grid[i], rate) * System.Numerics.Complex.FromPolarCoordinates(
                    1.0, -Math.Tau * grid[i] * 0.5 / 1000.0);
        }

        return Array.AsReadOnly(new[]
        {
            new JunctionPoint(
                "p1",
                new WayPlant("p1", 0.0, new PointSpectrum(
                    Array.AsReadOnly(grid), Array.AsReadOnly(sub), rate)),
                new WayPlant("p1", 0.5, new PointSpectrum(
                    Array.AsReadOnly(grid), Array.AsReadOnly(mid), rate)))
        });
    }

    // The tuner's view narrowed to the ONE pair this example is about — the ideal coincident Linkwitz-Riley 24 dB/oct at
    // the corner — while everything else the plan does stays real: the separation gate, the acoustic score, the spatial
    // aggregation and the resampling. The bass junction is read exactly at the zero shift rather than by the solver's
    // delay search, which is Property 26's subject and would only make this example slow.
    private static PlannerPorts PinnedProposal(double cornerHz) => PlannerPorts.Default with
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
        },
        UpperTune = (sides, options) =>
        {
            var edge = new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, cornerHz, 24);
            var candidate = new JunctionTuneCandidate(
                edge, edge, Array.AsReadOnly(Array.Empty<JunctionTuneReading>()),
                Array.AsReadOnly(Array.Empty<JunctionTuneReading>()), cornerHz / Math.Sqrt(2.0), cornerHz * Math.Sqrt(2.0));
            return new JunctionTuneResult(
                candidate, candidate, Changed: false,
                Array.AsReadOnly(Array.Empty<JunctionTuneCandidate>()),
                Array.AsReadOnly(Array.Empty<JunctionTuneAlignment>()),
                Array.AsReadOnly(Array.Empty<JunctionTuneAlignment>()),
                CandidatesEvaluated: 1, RankingBandLowHz: cornerHz / Math.Sqrt(2.0),
                RankingBandHighHz: cornerHz * Math.Sqrt(2.0),
                DriverSlopes: Array.AsReadOnly(Array.Empty<JunctionDriverSlopes>()));
        }
    };

    // Two unit plants on the mid↔tweeter grid: the delivered sum then carries only the pair of edges.
    private static IReadOnlyList<UpperJunctionPoint> UnitPlants(double delayMs, int rate)
    {
        double[] grid = JunctionReader.GridOf(JunctionClass.MidTweeter);
        var values = new System.Numerics.Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            values[i] = System.Numerics.Complex.FromPolarCoordinates(
                1.0, -Math.Tau * grid[i] * delayMs / 1000.0);
        }

        WayPlant plant = new("p1", delayMs, new PointSpectrum(
            Array.AsReadOnly(grid), Array.AsReadOnly(values), rate));
        return Array.AsReadOnly(new[] { new UpperJunctionPoint(plant, plant) });
    }

    [Fact]
    public void TheTunerOptionGroups_KeepEverySlopeEachFamilyOffers_AndNeverMixFamilyWithAForeignSlope()
    {
        // Req. 15.1: the tuner reads families and slopes as two flat lists, so ONE call can only be honest when the families
        // share a slope list. An INTERSECTION loses the slopes a family alone offers (Butterworth 6/18 on a profile that is
        // otherwise 12/24); a UNION lets a family borrow one it does not have (Linkwitz-Riley 12 on an LR24 profile). The
        // grouping keeps each family with exactly its own slopes, and no group pairs a family with a slope it lacks.
        IReadOnlyList<JunctionTuneOptions> groups = CrossoverCandidateSpace.TuneOptionGroups(Profile, 150.0, 600.0);

        Assert.NotEmpty(groups);
        var seen = new HashSet<(CrossoverFilterFamily, int)>();
        foreach (JunctionTuneOptions group in groups)
        {
            Assert.NotEmpty(group.Families);
            foreach (CrossoverFilterFamily family in group.Families)
            {
                IReadOnlyList<int> own = CrossoverCandidateSpace.SlopesOf(Profile, family);
                Assert.Equal(own.Order().ToArray(), group.Slopes!.Order().ToArray());
                foreach (int slope in group.Slopes!)
                {
                    Assert.Contains(slope, own);
                    Assert.True(seen.Add((family, slope)), "a family/slope pair appears in two groups");
                }
            }
        }

        // Every pair the device really offers is in exactly one group — the STEG's 6 and 18 dB/oct included.
        foreach (FilterFamilySlopes entry in Profile.Grid.Filters)
        {
            foreach (int slope in entry.Slopes)
            {
                Assert.True(seen.Contains((entry.Family, slope)), $"{entry.Family} {slope} dB/oct is not offered to the tuner");
            }
        }

        Assert.Contains((CrossoverFilterFamily.Butterworth, 6), seen);
        Assert.Contains((CrossoverFilterFamily.Butterworth, 18), seen);
        Assert.Contains((CrossoverFilterFamily.Bessel, 18), seen);
    }

    [Fact]
    public void ALinkwitzRiley12IsNeverOfferedOnAProfileWhoseLinkwitzRileyIsTwentyFourOnly()
    {
        // The scenario the audit named: a profile that offers BW12/24 and LR24. Linkwitz-Riley 12 must not reach the plan,
        // and Butterworth 12 must stay — the two rules a union and an intersection each break in opposite directions.
        DeviceProfile butterworthAndLinkwitzRiley = DeviceProfile.FromPreset(
            "steg-ss-dsp12",
            Resonalyze.Tuning.Profiles.ProfileOverrides.Empty.With(
                Resonalyze.Tuning.Profiles.DeviceFactKeys.FilterGrid,
                new[]
                {
                    new FilterFamilySlopes(CrossoverFilterFamily.Butterworth, [12, 24]),
                    new FilterFamilySlopes(CrossoverFilterFamily.LinkwitzRiley, [24])
                },
                FactStatus.UserProvided));

        IReadOnlyList<JunctionTuneOptions> groups =
            CrossoverCandidateSpace.TuneOptionGroups(butterworthAndLinkwitzRiley, 150.0, 600.0);

        var offered = new HashSet<(CrossoverFilterFamily, int)>();
        foreach (JunctionTuneOptions group in groups)
        {
            foreach (CrossoverFilterFamily family in group.Families)
            {
                foreach (int slope in group.Slopes!)
                {
                    offered.Add((family, slope));
                }
            }
        }

        Assert.Contains((CrossoverFilterFamily.Butterworth, 12), offered);
        Assert.Contains((CrossoverFilterFamily.Butterworth, 24), offered);
        Assert.Contains((CrossoverFilterFamily.LinkwitzRiley, 24), offered);
        Assert.DoesNotContain((CrossoverFilterFamily.LinkwitzRiley, 12), offered);
    }

    [Fact]
    public void EveryProposedUpperPair_IsSeparatedAcoustically_AndOnTheOfferedGrid()
    {
        // Req. 15.1, 15.8 on the fallback path (no tuner view): the lattice sweep must yield pairs the device really offers
        // AND that clear the one-octave separation rule, which a blind even stride over the flat lattice did not. The
        // mid↔tweeter junction is the one the audit read: its window sits far from the bass junction's, so no upper
        // candidate costs the bass margin and the separation rule is the only filter under test here.
        UpperJunctionInputs junction = CrossoverPlannerGenerators
            .BuildUpper(JunctionClass.MidTweeter, 3_000.0, 3_500.0, 0.0, 0.0, 2).ToInputs();

        CrossoverPlan plan = CrossoverPlanner.Plan(
            MinimalInputs() with { MidTweeter = junction },
            Profile,
            new PlannerOptions(BassFullEvaluations: 1, TopN: 2));

        IReadOnlyList<CrossoverCandidate> candidates = Junction(plan, CrossoverPlanner.MidrangeTweeter);
        Assert.NotEmpty(candidates);
        foreach (CrossoverCandidate candidate in candidates)
        {
            Assert.True(CrossoverCandidateSpace.IsOfferedBy(Profile, candidate.LowerLowPass));
            Assert.True(CrossoverCandidateSpace.IsOfferedBy(Profile, candidate.UpperHighPass));
            Assert.True(
                CrossoverPlanner.MeetsSeparation(
                    candidate.LowerLowPass, candidate.UpperHighPass, Profile.Grid.ProcessorSampleRateHz,
                    octaves: CrossoverPlanner.SeparationOctaves,
                    left: junction.Left, right: junction.Right),
                "a delivered pair does not clear the acoustic separation");
        }
    }

    // A minimal bass input: the synthetic 80/80 junction at one point per side, so the solver's own search is small.
    [Fact]
    public void TheMidTweeterScore_SeesACancellationAtTheCentreOfTheHead_NotOnlyPerChannel()
    {
        // Req. 13.11: the power sum is taken on the PHYSICAL ear groups — left p2–p4, right p6–p8, centre p1/p5/p9 — and the
        // score is the WORST of them. A cancellation planted on the centre points (p1, p5, p9) of BOTH channels must therefore
        // move the score, even though each channel keeps a healthy pair of its own. Reading the groups per CHANNEL instead
        // splits the centre across two groups and halves the null in each, so the defect would slip through; that is the
        // regression this test exists for.
        int rate = CrossoverCandidateSpace.ProcessorSampleRateHz;
        var clean = CrossoverPlannerGenerators
            .BuildUpper(JunctionClass.MidTweeter, 3_000, 3_500, 0.0, 0.0, 4).ToInputs();
        var cancelling = CancellingAtCentre(clean, rate);

        CrossoverPlan cleanPlan = CrossoverPlanner.Plan(
            MinimalInputs() with { MidTweeter = clean }, Profile, new PlannerOptions(BassFullEvaluations: 1));
        CrossoverPlan cancellingPlan = CrossoverPlanner.Plan(
            MinimalInputs() with { MidTweeter = cancelling }, Profile, new PlannerOptions(BassFullEvaluations: 1));

        CrossoverCandidate cleanBest = Assert.Single(Junction(cleanPlan, CrossoverPlanner.MidrangeTweeter).Take(1));
        CrossoverCandidate cancellingBest = Assert.Single(Junction(cancellingPlan, CrossoverPlanner.MidrangeTweeter).Take(1));

        // The null at the centre is a real loss the score must report: the plan's power-sum reading for the cancelling
        // junction is strictly WORSE (smaller) than the clean one's, at the same edges.
        Assert.NotNull(cleanBest.PowerSumDb);
        Assert.NotNull(cancellingBest.PowerSumDb);
        Assert.True(
            cancellingBest.PowerSumDb < cleanBest.PowerSumDb,
            $"the centre cancellation did not reach the score: clean {cleanBest.PowerSumDb:F2} dB, " +
            $"cancelling {cancellingBest.PowerSumDb:F2} dB");
    }

    // The same junction with the UPPER way inverted on the centre points only: a cancellation at the middle of the head that
    // leaves each channel's own points intact, so a per-channel grouping cannot see it.
    private static UpperJunctionInputs CancellingAtCentre(UpperJunctionInputs inputs, int rate)
    {
        IReadOnlyList<UpperJunctionPoint> Flip(IReadOnlyList<UpperJunctionPoint> points) =>
            Array.AsReadOnly(points.Select(point =>
            {
                bool centre = WizardPoints.TryCanonical(point.Lower.PointId, out string canonical) &&
                              canonical is "p1" or "p5" or "p9";
                if (!centre)
                {
                    return point;
                }

                var values = new System.Numerics.Complex?[point.Upper.Spectrum.Count];
                for (int i = 0; i < values.Length; i++)
                {
                    values[i] = point.Upper.Spectrum.Values[i] is { } value ? -value : null;
                }

                WayPlant inverted = point.Upper with
                {
                    Spectrum = new PointSpectrum(
                        point.Upper.Spectrum.FrequenciesHz, Array.AsReadOnly(values), rate)
                };
                return new UpperJunctionPoint(point.Lower, inverted);
            }).ToArray());

        return inputs with { Left = Flip(inputs.Left), Right = Flip(inputs.Right) };
    }

    private static PlannerInputs MinimalInputs()
    {
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.5);
        return new PlannerInputs(request.Left, request.Right);
    }

    // A bass input whose MIDBASS plant is flat, so the response's own shape is exactly the filters it runs: the warning's
    // test then reads the filter's third-octave band, not the plant's own roll-off stacked on top of it.
    private static PlannerInputs FlatMidbassInputs()
    {
        JunctionClass junction = JunctionClass.Bass;
        double[] grid = JunctionReader.GridOf(junction);
        var values = new System.Numerics.Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            values[i] = System.Numerics.Complex.One;
        }

        WayPlant sub = new("p1", 0.0, new PointSpectrum(
            Array.AsReadOnly(grid), Array.AsReadOnly(values), SyntheticJunction.ProcessorRate));
        WayPlant midbass = new("p6", 0.5, sub.Spectrum);
        return new PlannerInputs(
            new JunctionSide(Array.AsReadOnly(new[] { new JunctionPoint("p1", sub, sub) })),
            new JunctionSide(Array.AsReadOnly(new[] { new JunctionPoint("p6", midbass, midbass) })));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // INTEGRATION of ResolveBass and MidbassMid (Req. 15.2, 15.4, 15.7, 15.11) over the three processor rates.
    //
    // Neither test stubs a solver reading: SubIntegrationSolver.Solve and EvaluateAt, the real leak test and
    // ResampleToDisplay all run. What the tests pin is the PROPOSAL of the upper junction and the ceiling of the device's
    // delay grid, which is what makes the run affordable; the bass search, the leak gate and the margin re-read are the
    // engine's own.
    // ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0.01, 2)]
    [InlineData(0.012, 1)]
    [InlineData(0.05, 1)]
    public void UpperReachUsesOnlyAdmissibleTicks(double stepMs, int expected)
    {
        Assert.Equal(expected, CrossoverPlanner.ReachTicks(0.02, stepMs));
        Assert.Equal(0, CrossoverPlanner.ReachTicks(0.0, stepMs));
    }

    [Fact]
    public void BassRefinementMeasuresNewNeighboursAtP5()
    {
        const int rate = 48_000;
        DeviceProfile profile = RangedProfile(rate, 0.1);
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass).Where(hz => hz >= 70 && hz <= 83).ToArray();
        var flat = new PointSpectrum(grid, grid.Select(_ => (Complex?)Complex.One).ToArray(), rate);
        var way = new WayPlant("p5", 0, flat);
        var side = new JunctionSide([new JunctionPoint("p5", way, way)]);
        var evaluated = new List<(double, double)>();
        var ports = PlannerPorts.Default with
        {
            BassSolve = request =>
            {
                evaluated.Add((request.Filters.SubLowPass!.FrequencyHz, request.Filters.MidbassHighPass!.FrequencyHz));
                return new SubSolveResult([], [], ArrivalReading.Unavailable("fixture"), string.Empty);
            }
        };

        CrossoverPlanner.Plan(new PlannerInputs(side, side), profile, new PlannerOptions(), ports);
        Assert.Contains((80.0, 80.0), evaluated);
        Assert.Contains((76.0, 76.0), evaluated);
        Assert.DoesNotContain((85.0, 85.0), evaluated);
        Assert.Equal(evaluated.Count, evaluated.Distinct().Count());
    }

    [Fact]
    public void AcousticSeparationOfAMidbassMidPairUsesItsClassEvenInsideTheBassCrossingWindow()
    {
        const int rate = 192_000;
        double[] grid = JunctionReader.GridOf(JunctionClass.MidbassMid);
        WayPlant Flat(double gain) => new("p5", 0, new PointSpectrum(grid,
            grid.Select(_ => (Complex?)new Complex(gain, 0)).ToArray(), rate));
        var point = new UpperJunctionPoint(Flat(16), Flat(1));
        var edge = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 175);
        // A 16:1 plant ratio pushes this LR24 acoustic crossing to about 350 Hz.
        Assert.True(CrossoverPlanner.MeetsSeparation(edge, edge, rate, left: [point], right: [point]));
    }

    [Fact]
    public void UpperSeparationAndPublishedFrequencyUseTheSameInClassCrossing()
    {
        const int rate = 192_000;
        const double crossing = 3023.0;
        double[] grid = JunctionReader.GridOf(JunctionClass.MidTweeter);
        var edge = new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, 3000, 24);
        var lp = new CrossoverSpec(CrossoverKind.LowPass, LowPassEdge: edge);
        var hp = new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: edge);
        // After the electrical filters there is a second, out-of-class handover at 1 kHz.
        // Only the crossing at 3023 Hz satisfies the separation on both sides.
        Complex?[] lower = grid.Select(hz =>
        {
            double db = hz < 1150 ? 30 * Math.Log2(1000 / hz) : 30 * Math.Log2(crossing / hz);
            return (Complex?)(Math.Pow(10, db / 20) / CrossoverFilter.Response(lp, hz, rate));
        }).ToArray();
        Complex?[] upper = grid.Select(hz => (Complex?)(1.0 / CrossoverFilter.Response(hp, hz, rate))).ToArray();
        var point = new UpperJunctionPoint(
            new WayPlant("p5", 0, new PointSpectrum(grid, lower, rate)),
            new WayPlant("p5", 0, new PointSpectrum(grid, upper, rate)));
        var inputs = MinimalInputs() with
        {
            MidTweeter = TuneableView(new UpperJunctionInputs(JunctionClass.MidTweeter, [point], [point]))
        };

        var plan = CrossoverPlanner.Plan(inputs, RangedProfile(rate, 0.1), new PlannerOptions(BassFullEvaluations: 0),
            PinnedUpperPair(3000, 3000));
        var candidate = Assert.Single(Junction(plan, CrossoverPlanner.MidrangeTweeter));
        Assert.Equal(crossing, candidate.CrossingHz, 5);
        Assert.Equal(candidate.CrossingHz,
            Assert.Single(WizardEndpoints.ToCrossoversDto(plan).Junctions.Last().Top).CrossingHz);
    }

    [Fact]
    public void VerifiedBesselScaleControlsElectricalSeparationAndThePublishedAcousticSum()
    {
        const double scale = 0.8;
        const int rate = 192_000;
        DeviceProfile profile = Profile.WithFingerprint(DeviceFactKeys.BesselCornerScale, scale, new FitError(0.1, 0.2, 1, 2));
        var lp = new FilterSetting(CrossoverFilterFamily.Bessel, 24, 2000);
        var hp = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 4500);
        var low = new CrossoverSpec(CrossoverKind.LowPass,
            LowPassEdge: new CrossoverEdge(lp.Family, lp.FrequencyHz * scale, 24));
        var high = new CrossoverSpec(CrossoverKind.HighPass,
            HighPassEdge: new CrossoverEdge(hp.Family, hp.FrequencyHz, 24));
        double Ratio(double hz) => 20 * Math.Log10(
            CrossoverFilter.Response(low, hz, rate).Magnitude / CrossoverFilter.Response(high, hz, rate).Magnitude);
        double center = Math.Sqrt(lp.FrequencyHz * hp.FrequencyHz);
        double limit = Math.Min(Ratio(center / 2), -Ratio(center * 2));
        Assert.True(CrossoverPlanner.MeetsSeparation(lp, hp, rate, limit - 0.001, besselCornerScale: scale));
        Assert.False(CrossoverPlanner.MeetsSeparation(lp, hp, rate, limit + 0.001, besselCornerScale: scale));

        var unit = UnitOn(JunctionClass.MidTweeter, rate);
        var upper = TuneableView(new UpperJunctionInputs(JunctionClass.MidTweeter, unit, unit));
        var plan = CrossoverPlanner.Plan(MinimalInputs() with { MidTweeter = upper }, profile,
            new PlannerOptions(BassFullEvaluations: 0), PinnedUpperPair(lp.FrequencyHz, hp.FrequencyHz, lp.Family));
        var candidate = Assert.Single(Junction(plan, CrossoverPlanner.MidrangeTweeter));

        // The published sum is read at the SAME alignment `ScoreUpper` scored it at: the pair is asymmetric (Bessel 24 at
        // 1600 Hz against LR 24 at 4500 Hz), so the search finds a nonzero relative delay and `MedianSumOf(pairs, alignmentMs)`
        // applies it once. Comparing the curve against a ZERO-shift reference measured a different chain and read 0.34 dB
        // off. The reference must carry the same shift, and the assertion must still fail if the Bessel corner scale is not
        // the verified 0.8 — which it does, because the shift is read from the plan's own plants and the filters below are
        // built at the scaled corner.
        DeviceGrid grid = profile.Grid;
        double[] frequencies = JunctionReader.GridOf(JunctionClass.MidTweeter);
        var pair = (
            new PointSpectrum(Array.AsReadOnly(frequencies),
                Array.AsReadOnly(frequencies
                    .Select(hz => (System.Numerics.Complex?)CrossoverFilter.Response(low, hz, rate))
                    .ToArray()), rate),
            new PointSpectrum(Array.AsReadOnly(frequencies),
                Array.AsReadOnly(frequencies
                    .Select(hz => (System.Numerics.Complex?)CrossoverFilter.Response(high, hz, rate))
                    .ToArray()), rate));
        int alignmentTicks = CrossoverPlanner.BestAlignmentTicksForTest(
            new[] { pair }, JunctionClass.MidTweeter, grid);
        double alignmentMs = grid.DelayMs(alignmentTicks);
        var point = candidate.PredictedSum.MinBy(p => Math.Abs(p.X - lp.FrequencyHz))!;
        double db = 20 * Math.Log10((CrossoverFilter.Response(low, point.X, rate) +
            CrossoverFilter.Response(high, point.X, rate) *
            System.Numerics.Complex.FromPolarCoordinates(1.0, -Math.Tau * point.X * alignmentMs / 1000.0)).Magnitude);
        Assert.True(point.Y.HasValue);
        Assert.InRange(Math.Abs(point.Y.Value - db), 0, 0.02);
    }

    // The STEG reduced to ONE family/slope (Linkwitz-Riley 24 dB/oct), one rate, and a delay ceiling just wide enough for the
    // coincident pair. The crossover step stays the catalog's 1 Hz, so the corner the tests pin is offered exactly.
    private static DeviceProfile RangedProfile(int rate, double maxDelayMs) =>
        DeviceProfile.FromPreset(
            "steg-ss-dsp12",
            Resonalyze.Tuning.Profiles.ProfileOverrides.Empty
                .With(Resonalyze.Tuning.Profiles.DeviceFactKeys.FilterGrid,
                    new[] { new FilterFamilySlopes(CrossoverFilterFamily.LinkwitzRiley, [24]) },
                    FactStatus.UserProvided)
                .With(Resonalyze.Tuning.Profiles.DeviceFactKeys.SampleRateHz, rate, FactStatus.UserProvided)
                .With(Resonalyze.Tuning.Profiles.DeviceFactKeys.MaxDelayMs, maxDelayMs, FactStatus.UserProvided));

    // A bass point whose ways are UNIT plants on the bass decision grid: the shape the sum carries is the crossover the
    // candidate dials, and nothing else, so the delivered curve is the ideal pair's and the leak is a property of the edges.
    private static JunctionPoint UnitBassPoint(int rate, string pointId)
    {
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var values = new System.Numerics.Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            values[i] = System.Numerics.Complex.One;
        }

        PointSpectrum spectrum = new(Array.AsReadOnly(grid), Array.AsReadOnly(values), rate);
        WayPlant plant = new(pointId, 0.0, spectrum);
        return new JunctionPoint(pointId, plant, plant);
    }

    // The independent sum oracle of the delivered bass chain: the sub's level times its low-pass plus the midbass's gain and
    // delay times its high-pass, summed as complex numbers at one frequency. It reads the filters, the level and the shift,
    // never the curve the solver resampled.
    private static double BassChainSumDb(
        FilterSetting subLowPass, FilterSetting midbassHighPass, double subGainDb, double frontGainDb,
        double frontShiftMs, int rate, double hz)
    {
        var sub = new CrossoverSpec(
            CrossoverKind.LowPass,
            LowPassEdge: new CrossoverEdge(subLowPass.Family, subLowPass.FrequencyHz, subLowPass.SlopeDbPerOctave));
        var mid = new CrossoverSpec(
            CrossoverKind.HighPass,
            HighPassEdge: new CrossoverEdge(
                midbassHighPass.Family, midbassHighPass.FrequencyHz, midbassHighPass.SlopeDbPerOctave));
        double sumReal = Math.Pow(10.0, subGainDb / 20.0) * CrossoverFilter.Response(sub, hz, rate).Real +
                         Math.Pow(10.0, frontGainDb / 20.0) *
                         (CrossoverFilter.Response(mid, hz, rate) *
                          System.Numerics.Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * frontShiftMs / 1000.0)).Real;
        double sumImag = Math.Pow(10.0, subGainDb / 20.0) * CrossoverFilter.Response(sub, hz, rate).Imaginary +
                         Math.Pow(10.0, frontGainDb / 20.0) *
                         (CrossoverFilter.Response(mid, hz, rate) *
                          System.Numerics.Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * frontShiftMs / 1000.0)).Imaginary;
        return 20.0 * Math.Log10(Math.Sqrt(sumReal * sumReal + sumImag * sumImag));
    }

    // A junction tuner pinned to ONE pair of edges, so the MidbassMid test pays a single proposal instead of the 24 the real
    // tuner offers. The TuneSides the plan is given live in the widely-used <see cref="TuneableView"/> below.
    private static PlannerPorts PinnedUpperPair(double lowPassHz, double highPassHz,
        CrossoverFilterFamily lowerFamily = CrossoverFilterFamily.LinkwitzRiley)
    {
        var low = new CrossoverEdge(lowerFamily, lowPassHz, 24);
        var high = new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, highPassHz, 24);
        return PlannerPorts.Default with
        {
            UpperTune = (sides, options) =>
            {
                var candidate = new JunctionTuneCandidate(
                    low, high, Array.AsReadOnly(Array.Empty<JunctionTuneReading>()),
                    Array.AsReadOnly(Array.Empty<JunctionTuneReading>()),
                    lowPassHz / Math.Sqrt(2.0), highPassHz * Math.Sqrt(2.0));
                return new JunctionTuneResult(
                    candidate, candidate, Changed: false,
                    Array.AsReadOnly(Array.Empty<JunctionTuneCandidate>()),
                    Array.AsReadOnly(Array.Empty<JunctionTuneAlignment>()),
                    Array.AsReadOnly(Array.Empty<JunctionTuneAlignment>()),
                    CandidatesEvaluated: 1, RankingBandLowHz: lowPassHz / Math.Sqrt(2.0),
                    RankingBandHighHz: highPassHz * Math.Sqrt(2.0),
                    DriverSlopes: Array.AsReadOnly(Array.Empty<JunctionDriverSlopes>()));
            }
        };
    }

    private static UpperJunctionInputs TuneableView(UpperJunctionInputs inputs)
    {
        int rate = CrossoverCandidateSpace.ProcessorSampleRateHz;
        return inputs with
        {
            TuneSides = Array.AsReadOnly(new[]
            {
                new JunctionTuneSide("esquerdo", [], DspChannelChain.Identity, [], DspChannelChain.Identity, rate),
                new JunctionTuneSide("direito", [], DspChannelChain.Identity, [], DspChannelChain.Identity, rate)
            })
        };
    }

    // Req. 15.2, 15.7, 15.11 through the REAL ResolveBass: a unit sub and a unit midbass, the coincident Linkwitz-Riley pair
    // the solver ranks first, and the whole path — SubIntegrationSolver.Solve, the real leak test, and the predicted sum
    // resampled to the Grade_Log — untouched. At all three rates the plan delivers the (40, 40) pair, non-inverted, with its
    // front shift inside the two ticks a 2 ms ceiling allows.
    [Theory]
    [InlineData(48_000)]
    [InlineData(96_000)]
    [InlineData(192_000)]
    public void TheRealBassSolve_DeliversTheCoincidentPair_WithAGradedCurveAndARealLeak(int rate)
    {
        DeviceProfile profile = RangedProfile(rate, maxDelayMs: 2.0);
        JunctionSide side = new(Array.AsReadOnly(new[] { UnitBassPoint(rate, "p5") }));

        CrossoverPlan plan = CrossoverPlanner.Plan(
            new PlannerInputs(side, side),
            profile,
            new PlannerOptions(BassFullEvaluations: 8, ShortlistPerBand: 1, TopN: 1));

        CrossoverCandidate delivered = Assert.Single(plan.Junctions[0].Top);
        SubCandidate best = delivered.Bass!;

        // The pair, the polarity and the shift the real solver returned.
        Assert.Equal(CrossoverFilterFamily.LinkwitzRiley, delivered.LowerLowPass.Family);
        Assert.Equal(CrossoverFilterFamily.LinkwitzRiley, delivered.UpperHighPass.Family);
        Assert.Equal(24, delivered.LowerLowPass.SlopeDbPerOctave);
        Assert.Equal(24, delivered.UpperHighPass.SlopeDbPerOctave);
        // The solver ranks by its own rules, so the corner it picks moves with the rate (measured: 45/45 at 48 kHz, 40/40 at
        // 192 kHz). What must hold is the PAIR: both edges coincident, which is the shape that sums flat.
        Assert.Equal(delivered.LowerLowPass.FrequencyHz, delivered.UpperHighPass.FrequencyHz, 9);
        Assert.False(best.SubInvert, "the coincident LR24 pair must not need the sub inverted");
        Assert.InRange(best.FrontShiftTicks, 0, 2);

        // The leak the real test took, on these unit plants: the sub is 31–40 dB under the midbass at the anchored point and
        // over the band (the solver's own numbers, -31.84 dB at 100 Hz and -39.64 dB at 125 Hz with the shift at zero).
        Assert.NotNull(best.Leak);
        Assert.False(best.Leak!.Leaks, "a leaking pair must never be delivered");
        Assert.True(double.IsFinite(best.Leak.PointDb) && double.IsFinite(best.Leak.WorstBandDb));
        // The limits the gate itself uses (JunctionConstants.LeakDb / UpperLeakDb), read against the measured readings. The
        // corner moves with the rate (45/45 at 48 and 96 kHz, 40/40 at 192 kHz), so the anchor frequency moves with it and the
        // exact number is not asserted; that it CLEARS both limits is what a delivered candidate means.
        Assert.True(best.Leak.PointDb < -24.0, $"the sub sits only {best.Leak.PointDb:F2} dB under the midbass");
        Assert.True(best.Leak.WorstBandDb < -30.0, $"the sub reaches {best.Leak.WorstBandDb:F2} dB into the band");
        Assert.InRange(best.Leak.PointDb, -40.0, -24.0);
        Assert.InRange(best.Leak.WorstBandDb, -48.0, -30.0);

        // The curve is the Grade_Log's, one point per grid frequency.
        Assert.Equal(LogGrid.Default.Count, delivered.PredictedSum.Count);
        for (int i = 0; i < delivered.PredictedSum.Count; i++)
        {
            Assert.Equal(LogGrid.Default[i], delivered.PredictedSum[i].X, 9);
        }

        // The delivered sum, read against the INDEPENDENT complex sum of the chain the candidate states, over every Grade_Log
        // bin of [20, 80] Hz. A gain or a resampling error anywhere in ResolveBass shows up here; the winner's own level is
        // whatever the solver chose (measured -2 dB on unit plants), so the oracle is the chain, not a flat zero.
        int inside = 0;
        double subGain = best.SubGainDb;
        foreach (CurveValue point in delivered.PredictedSum)
        {
            if (point.X < 20.0 || point.X > 80.0)
            {
                continue;
            }

            inside++;
            Assert.True(point.Y is { } value && double.IsFinite(value), $"no reading at {point.X:F1} Hz");
            double oracle = BassChainSumDb(
                delivered.LowerLowPass, delivered.UpperHighPass, subGain, best.FrontGainDb,
                best.FrontShiftMs, rate, point.X);
            Assert.True(
                Math.Abs(point.Y!.Value - oracle) <= 0.5,
                $"at {point.X:F1} Hz the delivered sum reads {point.Y:F3} dB but the chain sums to {oracle:F3} dB");
        }

        Assert.True(inside >= 200, $"only {inside} Grade_Log points fall in [20, 80] Hz");

        // And the direct check the task asks for: the solver's OWN EvaluateAt at level 0, shift 0, on the delivered pair,
        // is flat within ±0.5 dB over the whole [20, 80] Hz band on the decision grid. This is the ideal pair with nothing
        // but its edges, so a non-flat reading here is a bug in the sum itself — never in the ranking that picked a level.
        FilterSetting edge = delivered.LowerLowPass;
        var request = new SubSolveRequest(
            Left: new JunctionSide(side.Points, 0.0, new MidbassFilters(edge, null)),
            Right: new JunctionSide(side.Points, 0.0, new MidbassFilters(edge, null)),
            Filters: new SubFilters(null, edge, edge, null, profile.Grid.Gain.MaxDb),
            Profile: profile,
            Front: new FrontBlock(0.0),
            JunctionClass: JunctionClass.Bass);
        JunctionScore flat = SubIntegrationSolver.EvaluateAt(request, 0, subInvert: false, subLevelDb: 0.0, null);
        int decisionBins = 0;
        foreach (CurveValue point in flat.PredictedSumDb)
        {
            if (point.X < 20.0 || point.X > 80.0 || point.Y is not { } value)
            {
                continue;
            }

            decisionBins++;
            Assert.True(
                Math.Abs(value) <= 0.5,
                $"the ideal 40/40 LR24 pair sums to {value:F3} dB at {point.X:F1} Hz on the decision grid");
        }

        Assert.True(decisionBins > 100, $"only {decisionBins} decision bins fall in [20, 80] Hz");
    }

    // Req. 15.4 through the REAL BassEvaluate, the refusal: the device can delay the front by only 0.1 ms, so the ~2 ms the
    // 200 Hz low-pass adds to the midbass cannot be taken back and the bass junction really is lost.
    [Theory]
    [InlineData(48_000)]
    [InlineData(96_000)]
    [InlineData(192_000)]
    public void TheRealBassMarginProtection_RefusesALowPassTheDelayCannotCompensate_AndSaysWhy(int rate)
    {
        const double MaxDelayMs = 0.1;
        DeviceProfile profile = RangedProfile(rate, MaxDelayMs);
        PointSpectrum subPlant = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 80.0, 0.0);
        PointSpectrum midbassPlant = SyntheticJunction.HighPassPlant(JunctionClass.Bass, 80.0, 0.0);
        var side = new JunctionSide(Array.AsReadOnly(new[]
        {
            new JunctionPoint("p5", new WayPlant("p5", 0.0, subPlant), new WayPlant("p5", 0.0, midbassPlant))
        }));

        CrossoverPlan plan = CrossoverPlanner.Plan(
            new PlannerInputs(side, side)
            {
                MidTweeter = rate == 96_000 ? TuneableView(CrossoverPlannerGenerators
                    .BuildUpper(JunctionClass.MidTweeter, 3000, 3000, 0, 0, 1).ToInputs()) : null,
                MidbassMid = TuneableView(CrossoverPlannerGenerators
                    .BuildUpper(JunctionClass.MidbassMid, 200, 300, 0.0, 0.0, 3).ToInputs())
            },
            profile,
            new PlannerOptions(BassFullEvaluations: 8, ShortlistPerBand: 1, TopN: 1),
            PinnedUpperPair(200.0, 300.0));

        CrossoverCandidate bass = Assert.Single(plan.Junctions[0].Top);
        SubCandidate best = bass.Bass!;
        Assert.True(double.IsFinite(best.MarginOct) && best.MarginOct > 0.1,
            $"the reference holds {best.MarginOct:F3} oct: with nothing to lose the refusal would prove nothing");
        Assert.Empty(Junction(plan, CrossoverPlanner.MidbassMidrange));
        Assert.Contains(plan.Warnings, warning =>
            warning.Code == CrossoverPlanner.NoCandidatesCode && warning.Junction == CrossoverPlanner.MidbassMidrange);
        Assert.Equal(rate == 96_000, plan.Warnings.Any(warning => warning.Code == CrossoverPlanner.ChainDependencyCode));
        Assert.Empty(Junction(plan, CrossoverPlanner.MidrangeTweeter));
        Assert.Contains(
            plan.Log.Split(Environment.NewLine),
            line => line.Contains("custa", StringComparison.Ordinal) &&
                    line.Contains("da margem do grave", StringComparison.Ordinal));

        // Independent of the engine: the phase between the two complex ways leaves ±30° inside ±½ octave of the crossing at
        // EVERY front delay the device offers, so no setting would have kept the octave.
        for (double frontMs = 0.0; frontMs <= MaxDelayMs + 1e-9; frontMs += 0.01)
        {
            double worstDegrees = 0.0;
            for (double octave = -0.5; octave <= 0.5; octave += 0.05)
            {
                double hz = best.CrossingHz * Math.Pow(2.0, octave);
                System.Numerics.Complex sub = Edge(CrossoverKind.LowPass, 80.0, hz, SyntheticJunction.ProcessorRate) *
                    Edge(CrossoverKind.LowPass, bass.LowerLowPass.FrequencyHz, hz, rate) * (best.SubInvert ? -1.0 : 1.0);
                System.Numerics.Complex midbass = Edge(CrossoverKind.HighPass, 80.0, hz, SyntheticJunction.ProcessorRate) *
                    Edge(CrossoverKind.HighPass, bass.UpperHighPass.FrequencyHz, hz, rate) *
                    Edge(CrossoverKind.LowPass, 200.0, hz, rate) *
                    System.Numerics.Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * frontMs / 1000.0);
                worstDegrees = Math.Max(worstDegrees, Math.Abs((sub * System.Numerics.Complex.Conjugate(midbass)).Phase) * 180.0 / Math.PI);
            }

            Assert.True(worstDegrees > 30.0, $"at {frontMs:F2} ms the ways stay within {worstDegrees:F1}°: the refusal is unexplained");
        }
    }

    // Req. 15.4: the midbass low-pass delays the midbass by a millisecond or more. Reading the bass junction at the OLD
    // shift made that delay look like a lost junction and refused every low-pass, although the final solve re-times the front.
    // The oracle never calls the engine's evaluation: it sums the two ways as complex numbers and scans the front delay.
    [Theory]
    [InlineData(1.0)]
    [InlineData(-1.0)]
    public void TheBassProtection_RetimesTheFrontForTheLowPass_BeforeRefusing(double subWiring)
    {
        const int Rate = 96_000;
        const double SubDelayMs = 4.0;
        PointSpectrum subPlant = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 40.0, SubDelayMs);
        subPlant = subPlant with
        {
            Values = Array.AsReadOnly(subPlant.Values.Select(v => v * subWiring).ToArray())
        };
        PointSpectrum midbassPlant = SyntheticJunction.HighPassPlant(JunctionClass.Bass, 100.0, 0.0);
        var side = new JunctionSide(Array.AsReadOnly(new[]
        {
            new JunctionPoint("p5", new WayPlant("p5", 0.0, subPlant), new WayPlant("p5", 0.0, midbassPlant))
        }));

        CrossoverPlan plan = CrossoverPlanner.Plan(
            new PlannerInputs(side, side)
            {
                MidbassMid = TuneableView(CrossoverPlannerGenerators
                    .BuildUpper(JunctionClass.MidbassMid, 400, 600, 0.0, 0.0, 3).ToInputs())
            },
            RangedProfile(Rate, maxDelayMs: 10.0),
            new PlannerOptions(BassFullEvaluations: 2, ShortlistPerBand: 1, TopN: 1),
            PinnedUpperPair(400.0, 600.0));

        CrossoverCandidate bass = Assert.Single(plan.Junctions[0].Top);
        SubCandidate best = bass.Bass!;
        CrossoverCandidate upper = Assert.Single(Junction(plan, CrossoverPlanner.MidbassMidrange));

        double WorstLossDb(double frontMs)
        {
            double worst = 0.0;
            for (double octave = -0.5; octave <= 0.5; octave += 0.05)
            {
                double hz = best.CrossingHz * Math.Pow(2.0, octave);
                System.Numerics.Complex sub = Edge(CrossoverKind.LowPass, 40.0, hz, SyntheticJunction.ProcessorRate) *
                    Edge(CrossoverKind.LowPass, bass.LowerLowPass.FrequencyHz, hz, Rate) *
                    System.Numerics.Complex.FromPolarCoordinates(
                        Math.Pow(10.0, best.SubLevelDb / 20.0), -Math.Tau * hz * SubDelayMs / 1000.0) *
                    subWiring * (best.SubInvert ? -1.0 : 1.0);
                System.Numerics.Complex midbass =
                    Edge(CrossoverKind.HighPass, 100.0, hz, SyntheticJunction.ProcessorRate) *
                    Edge(CrossoverKind.HighPass, bass.UpperHighPass.FrequencyHz, hz, Rate) *
                    Edge(CrossoverKind.LowPass, upper.LowerLowPass.FrequencyHz, hz, Rate) *
                    System.Numerics.Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * frontMs / 1000.0);
                worst = Math.Min(worst, 20.0 * Math.Log10(
                    (sub + midbass).Magnitude / (sub.Magnitude + midbass.Magnitude)));
            }

            return worst;
        }

        double retimed = Enumerable.Range(0, 1001).Max(tick => WorstLossDb(tick / 100.0));
        Assert.True(retimed > -0.5, $"the junction the plan emitted sums {retimed:F2} dB short at its best front delay");
    }

    private static System.Numerics.Complex Edge(CrossoverKind kind, double cornerHz, double hz, int rate)
    {
        var edge = new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, cornerHz, 24);
        return CrossoverFilter.Response(
            kind == CrossoverKind.LowPass
                ? new CrossoverSpec(kind, LowPassEdge: edge)
                : new CrossoverSpec(kind, HighPassEdge: edge),
            hz, rate);
    }

    [Theory]
    [InlineData(1.0, 1.2, 3.0, 3.0, true)] // wide reference, large drop, still ±½ octave in phase
    [InlineData(0.99, 1.2, 3.0, 3.0, false)] // below the floor and far from the reference
    [InlineData(1.2, 0.99, 3.0, 3.0, false)] // the median counts too
    [InlineData(0.35, 0.45, 0.45, 0.55, true)] // narrow reference: losing 0.1 octave is still allowed
    [InlineData(0.34, 0.45, 0.45, 0.55, false)]
    [InlineData(double.NaN, 1.2, 3.0, 3.0, false)]
    public void PreservesBass_AcceptsTheFloorOrTheAllowedDrop(
        double margin, double median, double referenceMargin, double referenceMedian, bool expected) =>
        Assert.Equal(expected, new PlannerOptions().PreservesBass(margin, median, referenceMargin, referenceMedian));
}
