using System.Globalization;
using System.Numerics;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Audit;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Diagnosis;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Import;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;
using Xunit;
using static Resonalyze.Tuning.Verification.CauseSearch;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests of the core-math audit of Resonalyze.Tuning: each one reproduces a counterexample the audit found,
/// so the bug it pins cannot come back. One test per audited finding, named after the behaviour it pins.
/// </summary>
public sealed class CoreMathAuditRegressionTests
{
    private static readonly DeviceProfile Profile = DeviceProfile.FromPreset("steg-ss-dsp12");

    // ---------------------------------------------------------------------------------------------------------------
    // Group A — phase policy, subwoofer rotation reference, all-pass in BassMarginDrop
    // ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void TargetGridRejectsANonfiniteFrequencyAnywhere(double invalid)
    {
        double[] valid = [100, 200];
        double[] corrupt = [100, invalid];
        double?[] target = [0, 6];
        Assert.Null(CrossoverPlanner.TargetAtForTest(target, 0, 2, valid, corrupt));
        Assert.Null(CrossoverPlanner.TargetAtForTest(target, 0, 2, corrupt, valid));
        Assert.Null(CrossoverPlanner.TargetAtForTest(target, 0, 2, corrupt, corrupt));
        Assert.Equal(6.0, CrossoverPlanner.TargetAtForTest(target, 1, 2, valid, valid));
    }

    [Theory]
    [InlineData(true, FactStatus.Unverified)]
    [InlineData(true, FactStatus.UserProvided)]
    [InlineData(true, FactStatus.Verified)]
    [InlineData(false, FactStatus.Unverified)]
    [InlineData(false, FactStatus.UserProvided)]
    [InlineData(false, FactStatus.Verified)]
    public void TheAuditRequiresAVerifiedLawForEachActivePhaseControl(bool rotation, FactStatus status)
    {
        string fact = rotation ? DeviceFactKeys.RotationLaw : DeviceFactKeys.AllPassLaw;
        object law = rotation
            ? new RotationLawFact(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null)
            : new AllPassLawFact(2, 0.707, 1.0);
        DeviceProfile profile = status switch
        {
            FactStatus.UserProvided => Profile.WithUserValue(fact, law),
            FactStatus.Verified => Profile.WithFingerprint(fact, law, new FitError(0, 0, 0, 0)),
            _ => Profile
        };
        ProjectDocument project = AuditFixtures.Project() with { Profile = ProjectMapper.ToProfileState(profile) };
        DspSheet sheet = AuditFixtures.SheetWith(project, "sub", row => row with
        {
            RotationDegrees = rotation ? 90 : null,
            LowPass = new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 70),
            AllPass = rotation ? null : new AllPassSetting(2, 70, 0.707)
        });

        AuditReport report = AuditFixtures.Audit(project, sheet);
        AuditSection cycle = report.Sections.Single(section => section.Key == AuditService.CycleSkipKey);
        AuditItem loss = report.Sections.Single(section => section.Key == AuditService.JunctionLossKey)
            .Items.Single(item => item.Key == CrossoverPlanner.SubMidbass + ".loss");
        AuditItem polarity = report.Sections.Single(section => section.Key == AuditService.JunctionPolarityKey)
            .Items.Single(item => item.Key == CrossoverPlanner.SubMidbass + ".polarity");
        if (status == FactStatus.Verified)
        {
            Assert.NotNull(loss.Metric.Value);
            Assert.NotNull(polarity.Metric.Value);
        }
        else
        {
            string code = rotation ? "UNVERIFIED_ROTATION" : "UNVERIFIED_ALLPASS";
            Assert.Equal(AuditStatus.NotEvaluated, cycle.Status);
            foreach (AuditItem item in new[] { loss, polarity, Assert.Single(cycle.Items) })
            {
                Assert.Null(item.Metric.Value);
                Assert.Equal(code, item.Metric.ReasonCode);
                Assert.Contains("não está verificada", item.Metric.Reason);
                Assert.Contains("'sub'", item.Detail);
            }
        }
    }

    [Fact]
    public void AnUnverifiedRotationLaw_IsRefusedByTheSimulator()
    {
        // The STEG catalog profile has no verified rotation law, so a chain that dials a rotation must be refused instead of
        // being simulated at the Helix model's assumed angle (Req. 12.7).
        Assert.False(Profile.CanProposeRotation);
        Assert.Null(ChainSimulator.VerifiedLawFor(Profile));

        var chain = new ChannelChain(RotationDegrees: 90.0, RotationReferenceHz: 80.0);
        PointSpectrum plant = SyntheticJunction.FlatPlant(JunctionClass.Bass, 0.0);

        Assert.Throws<ArgumentException>(() => ChainSimulator.Simulate(plant, chain, Profile.Grid.ProcessorSampleRateHz));
        Assert.Throws<ArgumentException>(() => ChainSimulator.Response(chain, Profile.Grid.ProcessorSampleRateHz, law: null));
        Assert.Throws<ArgumentException>(() => ChainSimulator.ResponseAt(80.0, chain, Profile.Grid.ProcessorSampleRateHz));

        // A chain with no rotation is still simulated with the assumed law: nothing is being predicted at an angle.
        ChainSimulator.Simulate(plant, new ChannelChain(), Profile.Grid.ProcessorSampleRateHz);
    }

    [Fact]
    public void EvaluateAt_RefusesARotationOnAnUnverifiedProfile()
    {
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1);
        var rotation = RotationChoice.Of(90.0);

        Assert.Throws<ArgumentException>(() =>
            SubIntegrationSolver.EvaluateAt(request, 0, subInvert: false, subLevelDb: 0.0, rotation));
    }

    [Fact]
    public void SumPredictor_RefusesASumWhoseChainDialsAnUnverifiedRotation()
    {
        // A member whose applied chain dials a rotation on an unverified profile makes the whole sum unpredictable: the
        // alternative — simulating at an assumed angle — would predict a chain the DSP does not run (Req. 12.7).
        DeviceProfile unverified = Profile;
        Assert.False(unverified.CanProposeRotation);

        var applied = new ChannelConfig(
            "sub", DelayMs: 0.0, Invert: false, GainDb: 0.0,
            HighPass: null,
            // The rotation's reference comes from the channel's own crossover, so the chain only DIALS the rotation when the
            // channel carries one: a config with no filters states no reference and asks for no angle.
            LowPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 70.0),
            RotationDegrees: 90.0, AllPass: null, FiltersDeclared: true);

        var chains = new Dictionary<string, ChannelChain>
        {
            ["sub"] = SumPredictor.ChainOf(applied, unverified, ChannelRole.Subwoofer)
        };

        var plant = new ChannelPlant("sub", "p1", SyntheticJunction.FlatPlant(JunctionClass.Bass, 0.0));
        Assert.Null(SumPredictor.Sum(unverified, new[] { plant }, chains, new[] { "sub" }, "p1"));
    }

    [Fact]
    public void TheSubwoofersRotationReference_IsItsLowPass_NotItsSubsonicHighPass()
    {
        // The audit's counterexample: a subwoofer with a subsonic high-pass at 20 Hz and a low-pass at 70 Hz had its
        // rotation stated at 20 Hz, and the engine then reported an artificial 145.5° error at the 70 Hz crossing.
        var config = new ChannelConfig(
            "sub", DelayMs: 0.0, Invert: false, GainDb: 0.0,
            HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 20.0),
            LowPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 70.0),
            RotationDegrees: null, AllPass: null, FiltersDeclared: true);

        Assert.Equal(70.0, DeclaredChain.RotationReferenceOf(config, ChannelRole.Subwoofer));
        Assert.Equal(70.0, DeclaredChain.From(config, role: ChannelRole.Subwoofer).RotationReferenceHz);
        Assert.Equal(70.0, SumPredictor.ChainOf(config, Profile, ChannelRole.Subwoofer).RotationReferenceHz);

        SubSolveRequest request = SyntheticJunction.Request(80, 80, pointsPerSide: 1);
        var highPassOnly = request with
        {
            Filters = request.Filters with { SubHighPass = config.HighPass, SubLowPass = null }
        };
        Assert.Equal(20.0, Resonalyze.Tuning.Finetune.FineTuneEvaluator.RotationReferenceOf(highPassOnly, JunctionClass.Bass));

        // Every other way keeps the high-pass first: the corner the control is listed next to on the DSP.
        Assert.Equal(20.0, DeclaredChain.RotationReferenceOf(config, ChannelRole.Midbass));
        Assert.Equal(20.0, SumPredictor.ChainOf(config, Profile, ChannelRole.Midbass).RotationReferenceHz);
    }

    [Fact]
    public void BassMarginDrop_CertifiesACandidateThatCarriesAnAllPass()
    {
        // The audit's finding: a delivered bass candidate with a verified all-pass made BassMarginDrop return NaN — the
        // midbass↔midrange junction was then refused wholesale instead of being protected. The re-read must reproduce the
        // chain that is delivered, ALL-PASS INCLUDED, and the drop it publishes must be finite.
        //
        // BOTH laws are verified: the all-pass lane is its own fact, and a profile whose AllPassLaw is unverified proposes
        // no all-pass at all — a test that only verified RotationLaw could pass while asserting nothing.
        DeviceProfile verified = Profile
            .WithFingerprint(
                DeviceFactKeys.RotationLaw,
                new RotationLawFact(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null),
                new FitError(0.1, 0.2, 1.0, 2.0))
            .WithFingerprint(
                DeviceFactKeys.AllPassLaw,
                new AllPassLawFact(2, 0.7, 1.0),
                new FitError(0.1, 0.2, 1.0, 2.0));
        Assert.True(verified.CanProposeRotation);
        Assert.True(verified.CanProposeAllPass, "the test needs the all-pass lane verified or it asserts nothing");

        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1)
            with { Profile = verified };

        // The candidate the test hands to the protection: the solver's own best reading, plus the all-pass the lane offers.
        // Building the delivered chain this way is what makes the assertion unconditional — the solver's Top-N ranks by
        // Margin and an all-pass candidate need not reach it, so taking Top[0] would test nothing.
        SubSolveResult solved = SubIntegrationSolver.Solve(request);
        Assert.NotEmpty(solved.Top);
        SubCandidate best = solved.Top[0];
        IReadOnlyList<AllPassChoice> offered = PhaseControlPolicy.AllPassChoices(
            verified, best.CrossingHz);
        Assert.NotEmpty(offered);
        AllPassSetting setting = offered[0].Setting;

        SubCandidate candidate = best with { AllPass = setting };
        double drop = CrossoverPlanner.BassMarginDropForTest(
            request, candidate, new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 300.0),
            PlannerPorts.Default);

        Assert.True(double.IsFinite(drop), $"the published drop must be finite with an all-pass, not {drop}");
        Assert.True(drop >= 0.0);

        // The re-read reproduced the delivered chain: evaluating the SAME request with the SAME all-pass gives a finite
        // Margin, and the drop is exactly the delivered Margin less that re-read (floored at zero).
        var spec = new AllPassSpec(
            setting.Order == 1 ? AllPassType.FirstOrder : AllPassType.SecondOrder,
            setting.FrequencyHz,
            setting.Order == 1 ? 1.0 : setting.Q);
        var allPass = new AllPassChoice(
            setting, spec, PhaseControlPolicy.CostMs(spec, verified.Grid.ProcessorSampleRateHz));
        JunctionScore delivered = SubIntegrationSolver.EvaluateAt(
            request, candidate.FrontShiftTicks, candidate.SubInvert, candidate.SubLevelDb, rotation: null, allPass);
        Assert.True(double.IsFinite(delivered.MarginOct));

        var withLowPass = request with
        {
            Filters = request.Filters with
            {
                MidbassLowPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 300.0)
            }
        };
        JunctionScore reread = SubIntegrationSolver.EvaluateAt(
            withLowPass, candidate.FrontShiftTicks, candidate.SubInvert, candidate.SubLevelDb, rotation: null, allPass);

        // The published drop is the DELIVERED candidate's own Margin less the re-read's, floored at zero — the number the
        // protection reports has to be the number the two readings give.
        double expected = Math.Max(0.0, candidate.MarginOct - reread.MarginOct);
        Assert.Equal(expected, drop, 6);
        _ = delivered;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Group B — cycle-skip labels, even medians, reach ticks
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void CycleSkipLabels_CompareAgainstTheDeliveredCandidatesOnly_AndDeduplicate()
    {
        // A comb of candidates a whole cycle apart at 80 Hz (12.5 ms): every candidate below the leader must carry exactly
        // ONE label per (cycles, direction), counted against the candidates the user actually sees — not one per discarded
        // neighbour of the raw order (Req. 14.5).
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2);
        SubSolveResult result = SubIntegrationSolver.Solve(request with { TopN = 3 });

        Assert.NotEmpty(result.Top);
        foreach (SubCandidate candidate in result.Top)
        {
            var seen = new HashSet<(int Cycles, bool SubLate)>();
            foreach (CycleSkip label in candidate.CycleSkips)
            {
                Assert.True(seen.Add((label.Cycles, label.SubLate)),
                    $"the candidate at {candidate.FrontShiftMs} ms repeats the label {label.Cycles} cycles");
            }
        }

        // The leader carries no label at all: nothing outranks it.
        Assert.Empty(result.Top[0].CycleSkips);
    }

    [Fact]
    public void TheCycleSkipPeriod_IsTheLeadersOwnCrossing()
    {
        // The label is stated in cycles of the LEADER's measured crossing: a 12.5 ms difference at an 80 Hz crossing is
        // exactly one cycle, whatever the candidate's own crossing reads.
        CycleSkip label = SubIntegrationSolver.LabelCycleSkipAt(12.5, 80.0);
        Assert.True(label.IsCycleSkip);
        Assert.Equal(1, label.Cycles);
        Assert.False(label.SubLate);

        CycleSkip backwards = SubIntegrationSolver.LabelCycleSkipAt(-12.5, 80.0);
        Assert.True(backwards.IsCycleSkip);
        Assert.True(backwards.SubLate);

        // A quarter of a cycle away from a whole number is not a skip.
        Assert.False(SubIntegrationSolver.LabelCycleSkipAt(12.5 + 3.2, 80.0).IsCycleSkip);
        Assert.False(SubIntegrationSolver.LabelCycleSkipAt(12.5, double.NaN).IsCycleSkip);
    }

    [Fact]
    public void TheResidualGroupDelayMedian_AveragesTheTwoCentralElementsOnAnEvenCount()
    {
        // Four readings 1, 2, 3, 10: the true median is 2.5, not 3 — the upper central element alone biases every even
        // sample toward the later half. The assertion is on the PRODUCTION aggregation (Summarize), never on a median the
        // test computes itself: recomputing 0.5·(2 + 3) here would pass with the defect present.
        ResidualGroupDelay even = JunctionMetrics.SummarizeForTest(new[] { 1.0, 2.0, 3.0, 10.0 });
        Assert.True(even.IsAvailable);
        Assert.Equal(2.5, even.MedianMs, 9);

        // The median absolute deviation is a true median too: deviations 1.5, 0.5, 0.5, 7.5 sort to 0.5, 0.5, 1.5, 7.5,
        // whose two central elements average to 1.0.
        Assert.Equal(1.0, even.DispersionMs, 9);
        Assert.Equal(10.0, even.WorstMs, 9);

        // An ODD count keeps its single central element, so the fix did not shift the odd case.
        ResidualGroupDelay odd = JunctionMetrics.SummarizeForTest(new[] { 1.0, 2.0, 3.0, 4.0, 100.0 });
        Assert.Equal(3.0, odd.MedianMs, 9);

        // Two different even samples with different central pairs give different medians — the reading really follows the
        // middle of the sample and not a fixed slot.
        ResidualGroupDelay other = JunctionMetrics.SummarizeForTest(new[] { 1.0, 4.0, 5.0, 10.0 });
        Assert.Equal(4.5, other.MedianMs, 9);
        Assert.NotEqual(even.MedianMs, other.MedianMs);

        // And through the public metric: a flat pair has zero residual group delay, an even or odd count alike.
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var lower = new Complex[grid.Length];
        var upper = new Complex[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            lower[i] = Complex.One;
            upper[i] = Complex.One;
        }

        ResidualGroupDelay reading = JunctionMetrics.ResidualGroupDelayMs(lower, upper, grid, (30.0, 200.0));
        if (reading.IsAvailable)
        {
            Assert.True(Math.Abs(reading.MedianMs) < 1e-9, $"a flat pair read {reading.MedianMs} ms");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Group C — null preservation in the metrics and the target
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void SumLossDb_WithNoUsableBin_IsNaN_NeverZero()
    {
        // A window with no bin where both ways carry a reading is UNAVAILABLE: 0 dB is the best score there is and must not
        // be handed to a pair nobody measured.
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var lower = new Complex?[grid.Length];
        var upper = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            lower[i] = null;
            upper[i] = null;
        }

        double loss = JunctionMetrics.SumLossDb(lower, upper, Array.AsReadOnly(grid), 80.0);
        Assert.True(double.IsNaN(loss), $"an empty window read {loss} dB instead of NaN");
    }

    [Fact]
    public void SumLossDb_SkipsBinsWhereEitherWayIsNull()
    {
        // One way null on a bin: the bin is skipped, never read as a cancellation. The remaining bins decide.
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var lower = new Complex?[grid.Length];
        var upper = new Complex?[grid.Length];
        int inWindow = 0;
        for (int i = 0; i < grid.Length; i++)
        {
            bool window = grid[i] >= 80.0 / Math.Sqrt(2.0) && grid[i] <= 80.0 * Math.Sqrt(2.0);
            lower[i] = Complex.One;
            upper[i] = window && (inWindow++ % 2 == 0) ? null : Complex.One;
        }

        double loss = JunctionMetrics.SumLossDb(lower, upper, Array.AsReadOnly(grid), 80.0);
        Assert.True(double.IsFinite(loss), "the bins both ways carry must still be read");
        Assert.True(loss <= 1e-9, $"an in-phase pair read {loss} dB of loss");
    }

    [Fact]
    public void PowerSumDb_WithNoUsableBin_IsNaN_AndAnUnmeasuredEarPropagates()
    {
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var lower = new Complex?[grid.Length];
        var upper = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            lower[i] = null;
            upper[i] = null;
        }

        var group = new PowerSumGroup("ouvido", new[] { lower }, new[] { upper });
        double powerSum = JunctionMetrics.PowerSumDb(group, Array.AsReadOnly(grid), 0.0, 80.0);
        Assert.True(double.IsNaN(powerSum), $"an empty group read {powerSum} dB instead of NaN");

        // A group with points but no readable bin makes the WORST-case reading NaN: an ear nobody measured is not an ear
        // that summed perfectly.
        double worst = JunctionMetrics.WorstGroupPowerSumDb(
            new[] { group }, Array.AsReadOnly(grid), 0.0, 80.0);
        Assert.True(double.IsNaN(worst), $"an unmeasured ear read {worst} dB instead of NaN");
    }

    [Fact]
    public void TheDip_IgnoresBinsWhereTheTargetIsNull()
    {
        // A Curva_Alvo with nulls in the dip band: those bins are "no target here" and never 0 dB. With every target bin
        // null the dip is unavailable (NaN), not a perfect 0 dB.
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var sum = new Complex?[grid.Length];
        var target = new double?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            sum[i] = Complex.One;
            target[i] = null;
        }

        double dip = JunctionMetrics.DipDb(sum, Array.AsReadOnly(grid), Array.AsReadOnly(target), JunctionClass.Bass);
        Assert.True(double.IsNaN(dip), $"a null target read a dip of {dip} dB instead of NaN");
    }

    [Fact]
    public void TargetOn_PreservesTheTargetsNulls_AndRefusesAMisalignedGrid()
    {
        // The solver's own reading: a target of another length than the decision grid is not indexed by raw position —
        // its bins read null, and the dip is then unavailable rather than measured against the wrong curve.
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1)
            with { TargetDb = Array.AsReadOnly(new double?[] { 0.0, 0.0, 0.0 }) };

        JunctionScore score = SubIntegrationSolver.EvaluateAt(request, 0, subInvert: false, subLevelDb: 0.0, rotation: null);
        Assert.True(double.IsNaN(score.MedianDipDb), "a three-bin target on a full grid must not be read by index");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Group C — the plateau guard of the 130–250 Hz warning
    // ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(70.0, 250.0, false)]   // LR24 @ 250 Hz over a 70 Hz high-pass: the LP's own skirt, no warning
    [InlineData(150.0, 320.0, true)]   // LR24 @ 320 Hz over a 150 Hz high-pass: a genuine cut, warning
    [InlineData(150.0, 400.0, true)]   // LR24 @ 400 Hz over a 150 Hz high-pass: a genuine cut, warning
    public void TheMidbassCutWarning_SeparatesTheLowPassSkirtFromARealCut(
        double highPassHz, double lowPassHz, bool expected)
    {
        // The audit's pair of counterexamples: a valid LR24 low-pass at 250 Hz must NOT trip the warning for attenuating
        // the top of the 130–250 Hz band (that is its job), while a low-pass at 320–400 Hz over a 150 Hz high-pass — which
        // guts the band — must trip it. The guard levels on the window's own median and falls back to the plateau only
        // when the window sits on a ramp.
        PlannerInputs inputs = FlatMidbassInputs();
        var highPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, highPassHz);
        var lowPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, lowPassHz);

        Assert.Equal(expected, CrossoverPlanner.MidbassTooCut(highPass, lowPass, inputs, Profile));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Group C — rear channels out of the side groups
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void SideMembers_ExcludeTheRearFill()
    {
        // Req. 16.5 and 23.5: the "L" and "R" groups hold the front channels of that side, never the rear fill — the same
        // composition MembersOf(System) states.
        var car = new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("mb-l", "Midbass L", 1, ChannelRole.Midbass, ChannelSide.Left, null),
                new ChannelSetup("mb-r", "Midbass R", 2, ChannelRole.Midbass, ChannelSide.Right, null),
                new ChannelSetup("rear-l", "Traseiro L", 3, ChannelRole.Rear, ChannelSide.Left, null),
                new ChannelSetup("rear-r", "Traseiro R", 4, ChannelRole.Rear, ChannelSide.Right, null),
                new ChannelSetup("sub", "Subwoofer", 5, ChannelRole.Subwoofer, ChannelSide.Mono, null)
            });

        IReadOnlyList<string> left = SumTarget.SideMembers(ChannelSide.Left, car);
        Assert.Equal(new[] { "mb-l" }, left);
        Assert.DoesNotContain(left, id => id.StartsWith("rear", StringComparison.Ordinal));

        IReadOnlyList<string> right = SumTarget.SideMembers(ChannelSide.Right, car);
        Assert.Equal(new[] { "mb-r" }, right);

        // And the system's sum keeps the front block plus the sub, rear fill out.
        IReadOnlyList<string> system = SumTarget.MembersOf(SumKind.System, car);
        Assert.Equal(new[] { "mb-l", "mb-r", "sub" }, system);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Group B — the left/right offset the evaluation actually uses
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheBassEvaluationUsesTheProposedLeftMinusRightDifference_NotTheSidesRawDifference()
    {
        // The audit's counterexample: a right midbass that arrives 1 ms LATE must be evaluated at delay_L − delay_R = +1 ms.
        // The offset is a TARGET difference, so a pair whose channels already state it is left alone, and a pair that starts
        // symmetric takes the whole of it. An assertion on the candidate's reported offset would pass either way; this test
        // reads the delay the SIMULATION used, through the side the solver hands to the chain.
        //
        // Case 1: both channels at 0 ms, the arrivals 1 ms apart. The pair must be brought to +1 ms.
        (JunctionSide left, JunctionSide right) = CrossoverPlanner.AlignSidesForTest(
            Side(delayMs: 0.0), Side(delayMs: 0.0), new RoleOffset(ChannelRole.Midbass, 100, 1.0));
        Assert.Equal(1.0, left.SideDelayMs - right.SideDelayMs, 9);

        // Case 2: the channels ALREADY state +1 ms. The difference is the offset, so nothing is added — the old code put the
        // pair at +2 ms and scored a car nobody dialled.
        (JunctionSide alignedLeft, JunctionSide alignedRight) = CrossoverPlanner.AlignSidesForTest(
            Side(delayMs: 1.0), Side(delayMs: 0.0), new RoleOffset(ChannelRole.Midbass, 100, 1.0));
        Assert.Equal(1.0, alignedLeft.SideDelayMs - alignedRight.SideDelayMs, 9);

        // The common delay is what the solver's own search covers, so the pair may be lifted but never made negative.
        (JunctionSide liftedLeft, JunctionSide liftedRight) = CrossoverPlanner.AlignSidesForTest(
            Side(delayMs: 0.0), Side(delayMs: 0.0), new RoleOffset(ChannelRole.Midbass, -200, -2.0));
        Assert.True(liftedLeft.SideDelayMs >= 0.0 && liftedRight.SideDelayMs >= 0.0);
        Assert.Equal(-2.0, liftedLeft.SideDelayMs - liftedRight.SideDelayMs, 9);
    }

    [Fact]
    public void TheBassSum_IsReadAtTheAlignedSides_NotAtTheUnalignedPair()
    {
        // The sum the solver reports must move when the sides are brought to the offset: two midbasses 1 ms apart sum
        // differently from two that are together. This reads the solver's own evaluation through the planner's request.
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1);
        JunctionScore together = SubIntegrationSolver.EvaluateAt(request, 0, false, 0.0, null);

        JunctionSide shifted = request.Right with { SideDelayMs = 1.0 };
        JunctionScore apart = SubIntegrationSolver.EvaluateAt(
            request with { Right = shifted }, 0, false, 0.0, null);

        Assert.True(double.IsFinite(together.MedianWidthOct));
        Assert.True(double.IsFinite(apart.MedianWidthOct));
        Assert.NotEqual(together.MedianWidthOct, apart.MedianWidthOct);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Group B — the upper junction's published sum follows its alignment
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheUpperJunctionPublishesTheSumOfTheChainItWasScoredOn()
    {
        // A pair whose upper way arrives 1.40 ms late is aligned before its widths and its Margin are read. The sum the
        // plan PUBLISHES has to be that same chain: read at the unshifted pair it would be a curve for a junction nobody
        // dials, and the sheet's prediction would disagree with the junction's own numbers.
        //
        // The assertion is on the published sum's own arithmetic, at a 1.40 ms flight difference: the aligned pair sums
        // near 0 dB at the crossing, while the unaligned pair cancels. Read through the same function the planner uses.
        JunctionClass junction = JunctionClass.MidbassMid;
        double[] grid = JunctionReader.GridOf(junction);
        var values = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            values[i] = Complex.One;
        }

        var spectrum = new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(values), SyntheticJunction.ProcessorRate);
        var pairs = new (PointSpectrum Lower, PointSpectrum Upper)[] { (spectrum, spectrum) };

        IReadOnlyList<CurveValue> unaligned = CrossoverPlanner.MedianSumOfForTest(pairs, 0.0);
        IReadOnlyList<CurveValue> aligned = CrossoverPlanner.MedianSumOfForTest(pairs, 1.40);
        Assert.Equal(unaligned.Count, aligned.Count);

        // Somewhere in the band the two differ: a shift of 1.40 ms changes the sum of a flat pair at every bin above DC.
        bool moved = false;
        for (int i = 0; i < unaligned.Count; i++)
        {
            if (unaligned[i].Y is { } before && aligned[i].Y is { } after && Math.Abs(before - after) > 1e-6)
            {
                moved = true;
                break;
            }
        }

        Assert.True(moved, "the published sum did not move with the alignment: it is the unshifted pair's");

        // The shift is applied ONCE, as a phasor on the upper way: at bin i the sum is |a + b·e^(−j2πf·τ)|, so a pair of
        // identical ways reads 20·log10(2·|cos(πf·τ)|). Recomputing that here pins both the shift's presence and its being
        // applied a single time — a sum taken at the unshifted pair, or shifted twice, does not match.
        int mid = grid.Length / 2;
        double expectedAtMid = 20.0 * Math.Log10(2.0 * Math.Abs(Math.Cos(Math.PI * grid[mid] * 1.40 / 1000.0)));
        Assert.Equal(expectedAtMid, aligned[mid].Y ?? double.NaN, 6);

        // And the unshifted pair of identical ways is the coherent +6.02 dB, which is what makes the difference above real.
        Assert.Equal(20.0 * Math.Log10(2.0), unaligned[mid].Y ?? double.NaN, 6);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Adendo — the left/right alignment in the device's own ticks, and the ceiling recomputed after it
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheLeftRightAlignmentLandsOnTheGrid_AndTheResidualIsExactlyOneTick()
    {
        // The audit's counterexample: L/R at 1,00/1,00 ms with a requested offset of +0,01 ms. Splitting the residual ±half
        // puts the pair at 1,005/0,995 ms — half a tick each, on a 0,01 ms grid — and neither channel is on the grid at all.
        // The difference must be EXACTLY one tick, with both sides on the grid.
        (JunctionSide left, JunctionSide right) = CrossoverPlanner.AlignSidesForTest(
            Side(delayMs: 1.00), Side(delayMs: 1.00), new RoleOffset(ChannelRole.Midbass, 1, 0.01));

        int leftTicks = Profile.Grid.ToDelayTicks(left.SideDelayMs);
        int rightTicks = Profile.Grid.ToDelayTicks(right.SideDelayMs);
        Assert.Equal(1, leftTicks - rightTicks);
        Assert.Equal(Profile.Grid.DelayMs(leftTicks), left.SideDelayMs, 12);
        Assert.Equal(Profile.Grid.DelayMs(rightTicks), right.SideDelayMs, 12);
        Assert.Equal(0.01, left.SideDelayMs - right.SideDelayMs, 9);

        // An ODD residual is not split: the whole tick goes to one side, so the pair never sits between two settings.
        (JunctionSide oddLeft, JunctionSide oddRight) = CrossoverPlanner.AlignSidesForTest(
            Side(delayMs: 0.0), Side(delayMs: 0.0), new RoleOffset(ChannelRole.Midbass, 3, 0.03));
        Assert.Equal(3, Profile.Grid.ToDelayTicks(oddLeft.SideDelayMs) - Profile.Grid.ToDelayTicks(oddRight.SideDelayMs));
        Assert.Equal(Profile.Grid.DelayMs(Profile.Grid.ToDelayTicks(oddLeft.SideDelayMs)), oddLeft.SideDelayMs, 12);
        Assert.Equal(Profile.Grid.DelayMs(Profile.Grid.ToDelayTicks(oddRight.SideDelayMs)), oddRight.SideDelayMs, 12);
    }

    [Fact]
    public void TheBassRequestLimitsTheCommonShiftByTheFrontReadAfterTheLeftRightAdjustment()
    {
        // The audit's counterexample: one side already at 1 ms and a 20 ms ceiling. The solver adds its common shift on top of
        // each side's own delay, so only 19 ms of shift remain. Limiting the shift by the front's delay alone would let the
        // pair walk past the ceiling. The request is read through the planner's own bass resolution.
        // The left midbass arrives 1 ms LATE, so the pair's target difference is delay_L − delay_R = −1 ms: the left channel
        // takes the extra delay and the right one stays at 0.
        PlannerInputs inputs = FlatBassInputs() with
        {
            BassLeft = Side(delayMs: 1.0),
            BassRight = Side(delayMs: 0.0),
            Arrivals = Array.AsReadOnly(new[]
            {
                new RoleArrivals(
                    ChannelRole.Midbass,
                    new Dictionary<string, double> { ["p5"] = 2.0 },
                    new Dictionary<string, double> { ["p5"] = 1.0 })
            })
        };

        CrossoverPlan plan = CrossoverPlanner.Plan(inputs, Profile, new PlannerOptions(BassFullEvaluations: 1));
        RoleOffset offset = Assert.Single(plan.Offsets);
        Assert.Equal(-100, offset.LeftMinusRightDelayTicks);

        // The delivered candidate's shift plus the side's own delay never passes the ceiling.
        JunctionCandidates bass = plan.Junctions[0];
        Assert.NotEmpty(bass.Top);
        foreach (CrossoverCandidate candidate in bass.Top)
        {
            Assert.NotNull(candidate.Bass);
            double largestSide = Math.Max(1.0, 0.0);
            Assert.True(candidate.Bass!.FrontShiftMs + largestSide <= Profile.Grid.MaxDelayMs + 1e-9,
                $"o deslocamento {candidate.Bass.FrontShiftMs} ms mais o lado de {largestSide} ms passa do teto");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Adendo — the upper junction's alignment in BOTH directions
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheUpperAlignmentIsSigned_AndThePublishedSumIsTheChainItScored()
    {
        // The audit's counterexample, revised: the upper way arrives 1 ms AFTER the lower one. The physical alignment is a
        // NEGATIVE relative tick — delay the LOWER way — and the sheet realizes it: every front way carries its own delay in
        // [0, MaxDelayMs], so `WizardSheetEvaluation` factors the common UPPER delay out and the lower way keeps the
        // difference. The earlier positive-only walk could not reach the negative side and landed a whole cycle away
        // (+233 ticks at 0.01 ms, 3.33 ms at 300 Hz), publishing a sum for a chain nobody dials. What the test pins now is
        // that the signed search finds the negative alignment AND that the published sum is the sum of the chain it SCORED —
        // never the unaligned pair's.
        JunctionClass junction = JunctionClass.MidbassMid;
        double[] grid = JunctionReader.GridOf(junction);
        var lowerValues = new Complex?[grid.Length];
        var lateUpper = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            lowerValues[i] = Complex.One;
            lateUpper[i] = Complex.FromPolarCoordinates(1.0, -Math.Tau * grid[i] * 1.0 / 1000.0);
        }

        var lower = new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(lowerValues), SyntheticJunction.ProcessorRate);
        var upper = new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(lateUpper), SyntheticJunction.ProcessorRate);
        var pairs = new (PointSpectrum Lower, PointSpectrum Upper)[] { (lower, upper) };
        int column = Array.FindIndex(grid, hz => hz >= 300.0);

        int ticks = CrossoverPlanner.BestAlignmentTicksForTest(pairs, column, Profile.Grid);
        // The signed alignment: negative, within the device's range, and never a whole cycle away. The exact tick is the
        // coarse walk's lobe refined on the device's own step, so the assertion is the SIGN and the bound, not the exact
        // −100 — the closed form below pins the sum itself.
        Assert.True(ticks < 0, $"o alinhamento não atrasou a via inferior: {ticks} ticks");
        Assert.True(ticks >= -Profile.Grid.MaxDelayTicks, $"o alinhamento saiu do teto do dispositivo: {ticks} ticks");
        Assert.True(ticks > -150, $"o alinhamento saltou um ciclo: {ticks} ticks");

        // The published sum is read at THAT tick, not at the unaligned pair: the two differ at every bin above DC.
        IReadOnlyList<CurveValue> aligned = CrossoverPlanner.MedianSumOfForTest(pairs, Profile.Grid.DelayMs(ticks));
        IReadOnlyList<CurveValue> unaligned = CrossoverPlanner.MedianSumOfForTest(pairs, 0.0);
        // The pair already carries the upper way's own 1 ms in its spectrum, and the sum shifts it ONCE more by the
        // alignment: the closed form has to use the total, 1 ms + the tick.
        int high = grid.Length - 1;
        double totalMs = 1.0 + Profile.Grid.DelayMs(ticks);
        double expected = 20.0 * Math.Log10(2.0 * Math.Abs(Math.Cos(Math.PI * grid[high] * totalMs / 1000.0)));
        Assert.Equal(expected, aligned[high].Y ?? double.NaN, 6);
        Assert.NotEqual(unaligned[high].Y ?? double.NaN, aligned[high].Y ?? double.NaN);

        // And the mirrored case — the upper way arriving EARLY — is the one the search can and must fix: a positive tick.
        var earlyUpper = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            earlyUpper[i] = Complex.FromPolarCoordinates(1.0, Math.Tau * grid[i] * 1.0 / 1000.0);
        }

        var earlyPairs = new (PointSpectrum Lower, PointSpectrum Upper)[]
        {
            (lower, new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(earlyUpper), SyntheticJunction.ProcessorRate))
        };
        int earlyTicks = CrossoverPlanner.BestAlignmentTicksForTest(earlyPairs, column, Profile.Grid);
        Assert.True(earlyTicks > 0, $"o alinhamento não corrigiu a via que chega antes: {earlyTicks} ticks");
        IReadOnlyList<CurveValue> earlyAligned = CrossoverPlanner.MedianSumOfForTest(earlyPairs, Profile.Grid.DelayMs(earlyTicks));
        Assert.True(earlyAligned[column].Y is { } earlyDb && earlyDb > 5.9, $"a soma alinhada leu {earlyAligned[column].Y} dB");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Adendo — the cycle skip outside the solver
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheCycleSkipIsCountedAtTheLeadersCrossing_AndOnlyBetweenTheSamePolarity()
    {
        // The audit's counterexample: the leader crosses at 80 Hz (12,5 ms per cycle) while the current configuration
        // crosses at 50 Hz (20 ms). Dividing the same 12,5 ms by the CURRENT period gives 0,63 of a cycle and the finding
        // disappears; at the leader's own crossing it is exactly one cycle, with the sub early.
        DiagnosisInputs inputs = Inputs() with
        {
            Current = new DiagnosisCandidate(FrontShiftMs: 12.5, WorstWidthOct: 1.5, CrossingHz: 50.0),
            Best = new DiagnosisCandidate(FrontShiftMs: 0.0, WorstWidthOct: 1.5, CrossingHz: 80.0)
        };

        DiagnosisFinding top = TrunkBassDiagnosis.Run(inputs)[0];
        Assert.Equal(DiagnosisCause.CycleSkip, top.Cause);
        Assert.Contains("1 ciclo(s)", top.Title);
        Assert.Contains("sub está adiantado", top.Detail);
        Assert.Contains("80 Hz", top.Detail);
        Assert.Contains("12,50 ms", top.Detail);
        Assert.Contains("Reduza o atraso de toda a frente em 12,50 ms", top.Action);

        // Opposite polarities are not one cycle apart: there is no label at all, not even "no cycle skip".
        DiagnosisInputs opposite = inputs with
        {
            Current = inputs.Current! with { SubInvert = true }
        };
        Assert.DoesNotContain(TrunkBassDiagnosis.Run(opposite), finding => finding.Cause == DiagnosisCause.CycleSkip);
        Assert.DoesNotContain(
            TrunkBassDiagnosis.Run(opposite),
            finding => finding.Detail.Contains("salto de ciclo inteiro", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Adendo — the verification sum keeps a bin null when ANY member is missing, in any order
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheVerificationSum_KeepsABinNullWhenAnyMemberIsMissing_InAnyOrder()
    {
        // The audit's counterexample: a null summed into the accumulator is also "no value yet", so a later member used to
        // overwrite it with its own reading. Both orders must give null, and a real cancellation must stay a complex zero.
        double[] frequencies = { 50.0, 80.0, 120.0 };
        var present = new Complex?[] { Complex.One, Complex.One, Complex.One };
        var missing = new Complex?[] { null, Complex.One, Complex.One };

        PointSpectrum first = Spectrum(frequencies, missing);
        PointSpectrum second = Spectrum(frequencies, present);
        var chains = new Dictionary<string, ChannelChain>
        {
            ["a"] = new ChannelChain(),
            ["b"] = new ChannelChain()
        };

        PredictedSum? nullFirst = SumPredictor.Sum(
            Profile,
            new[] { new ChannelPlant("a", "p5", first), new ChannelPlant("b", "p5", second) },
            chains,
            new[] { "a", "b" },
            "p5");
        PredictedSum? nullLast = SumPredictor.Sum(
            Profile,
            new[] { new ChannelPlant("a", "p5", second), new ChannelPlant("b", "p5", first) },
            chains,
            new[] { "a", "b" },
            "p5");

        Assert.NotNull(nullFirst);
        Assert.NotNull(nullLast);
        Assert.Null(nullFirst!.Spectrum.Values[0]);
        Assert.Null(nullLast!.Spectrum.Values[0]);
        Assert.Equal(2.0, nullFirst.Spectrum.Values[1]!.Value.Real, 9);
        Assert.Equal(2.0, nullLast.Spectrum.Values[1]!.Value.Real, 9);

        // A real cancellation is NOT an absence: +1 and −1 sum to complex zero, which the metrics read as the floor.
        var inverted = new Complex?[] { -Complex.One, -Complex.One, -Complex.One };
        PredictedSum? cancelled = SumPredictor.Sum(
            Profile,
            new[] { new ChannelPlant("a", "p5", second), new ChannelPlant("b", "p5", Spectrum(frequencies, inverted)) },
            chains,
            new[] { "a", "b" },
            "p5");
        Assert.NotNull(cancelled);
        Assert.NotNull(cancelled!.Spectrum.Values[0]);
        Assert.Equal(0.0, cancelled.Spectrum.Values[0]!.Value.Magnitude, 9);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Adendo — the dip without a reference, and the reading's own limits
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheDipIsUnavailable_WhenTheWholeFittingBandIsAbsent()
    {
        // The audit's counterexample: valid data at 80 Hz and the entire 100–250 Hz fitting band absent. The dip cannot be
        // levelled, so it is not measured — a number against an unlevelled 0 dB would describe a band nothing was read in.
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var sum = new Complex?[grid.Length];
        var target = new double?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            bool inFitBand = grid[i] >= 100.0 && grid[i] <= 250.0;
            sum[i] = inFitBand ? null : Complex.One;
            target[i] = 0.0;
        }

        Assert.True(double.IsNaN(JunctionMetrics.DipDb(
            sum, Array.AsReadOnly(grid), Array.AsReadOnly(target), JunctionClass.Bass)));

        // A genuinely MEASURED cancellation keeps the floor: the fit band carries readings, and the dip band's zero is the
        // worst possible dip, not an absence.
        for (int i = 0; i < grid.Length; i++)
        {
            sum[i] = grid[i] >= 45.0 && grid[i] <= 110.0 ? Complex.Zero : Complex.One;
        }

        double measured = JunctionMetrics.DipDb(sum, Array.AsReadOnly(grid), Array.AsReadOnly(target), JunctionClass.Bass);
        Assert.True(double.IsFinite(measured));
        Assert.True(measured <= JunctionConstants.SumLossFloorDb + 1e-9, $"a cancellation read {measured} dB");
    }

    [Fact]
    public void TheJunctionReadingNeverPublishesAtOrAboveNyquist()
    {
        // The audit's counterexample: a 32 kHz capture. The class's grid reaches 20 kHz, but nothing at or above 16 kHz may
        // be published — at Nyquist the transform has no phase, and past it the bin is an alias of a lower frequency.
        const int rate = 32_000;
        var ir = new Complex[rate / 2];
        ir[0] = Complex.One;

        PointSpectrum reading = JunctionReader.ReadRaw(ir, rate, JunctionClass.MidTweeter);
        Assert.NotEmpty(reading.FrequenciesHz);
        for (int i = 0; i < reading.Count; i++)
        {
            if (reading.FrequenciesHz[i] >= rate / 2.0)
            {
                Assert.Null(reading.Values[i]);
            }
        }

        Assert.Contains(Enumerable.Range(0, reading.Count), i => reading.FrequenciesHz[i] < rate / 2.0 && reading.Values[i] is not null);

        // And the grid itself never ends past the class's own limit.
        foreach (JunctionClass junction in JunctionClass.All)
        {
            double[] grid = JunctionReader.GridOf(junction);
            Assert.True(grid[^1] <= junction.Grid.Hi, $"{junction.Name}: a grade termina em {grid[^1]} Hz");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Adendo — the residual rotation through the real verification path
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task TheVerificationRefusesACaptureTakenThroughAnUnverifiedRotation()
    {
        // The audit's counterexample: a capture at 90° / 70 Hz on a profile whose rotation law is Unverified, with the applied
        // configuration at 0°. Passing a null law to the de-embedder still triggers its assumed model, so the plant would be
        // a cabin with a GUESSED rotation removed. The capture must be refused with a reason.
        Assert.False(Profile.CanProposeRotation);

        (double[] impulse, int peak) = await VerificationCases.CaptureAsync("sub", "p5", arrivalMs: 8.0);
        VerificationCaseData data = VerificationCases.Build(
            new[] { new VerificationWay("sub", "p5", impulse, peak, ReportedDelayMs: 0.0, ActualDelayMs: 0.0) },
            Array.Empty<VerificationCases.SumSpec>(),
            points: new[] { "p5" });

        // The round's own version declares the rotation the capture was taken through; the applied version dials none.
        var rotated = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig(
                    "sub", 0.0, false, 0.0, null,
                    new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 70.0),
                    90.0, null, true, DeclaredPeqBank.ConfirmedEmpty)
            }));
        var applied = new ConfigVersion(
            "v1", 1, ConfigKind.Manual, DateTimeOffset.UtcNow, "Digitado", null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0.0, false, 0.0, null, null, 0.0, null, true, DeclaredPeqBank.ConfirmedEmpty)
            }));

        VerificationInputs inputs = VerificationCaseInputs.Of(data) with
        {
            Project = new ProjectSnapshot(
                data.Car, new[] { data.Round }, new[] { rotated, applied }, Array.Empty<ProtocolCapture>()),
            AppliedChannels = applied.Channels
        };

        var refusals = new List<CaptureIssue>();
        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(inputs, refusals);

        Assert.Empty(plants);
        CaptureIssue refusal = Assert.Single(refusals);
        Assert.Equal("UNVERIFIED_ROTATION", refusal.Code);
        Assert.Contains("90°", refusal.Reason);
        Assert.Contains("70 Hz", refusal.Reason);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Adendo — the levelling and the verification floor
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheLevellingOffsetIsUnavailable_WhenTheBandCarriesNoReading()
    {
        // The audit's counterexample: zero valid bins between 300 Hz and 3 kHz. The offset was not measured, so it is NaN —
        // never a 0 dB that levels the whole comparison against a level the capture never had.
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var response = new CurveValue[grid.Length];
        var target = new double?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            bool inBand = grid[i] >= 300.0 && grid[i] <= 3_000.0;
            response[i] = new CurveValue(grid[i], inBand ? null : 0.0);
            target[i] = 0.0;
        }

        Assert.True(double.IsNaN(TrunkBassDiagnosis.LevellingOffsetDb(
            response, target, TrunkBassDiagnosis.LevellingBand)));

        // With the band read, the offset is the band's own level.
        for (int i = 0; i < grid.Length; i++)
        {
            response[i] = new CurveValue(grid[i], 6.0);
        }

        Assert.Equal(6.0, TrunkBassDiagnosis.LevellingOffsetDb(
            response, target, TrunkBassDiagnosis.LevellingBand), 9);
    }

    [Fact]
    public void TheVerificationFloorIsRelativeToThePredictedPeak()
    {
        // The audit's counterexample: the framework's bar is configurable and is read RELATIVE TO THE PREDICTED PEAK in the
        // band. A measured sum 30 dB under a prediction that peaks at 0 dB has no level to compare at a −20 dB bar, while the
        // same pair at a −40 dB bar is compared normally.
        double[] frequencies = { 50.0, 80.0, 120.0 };
        var predicted = new Complex?[frequencies.Length];
        var measured = new Complex?[frequencies.Length];
        for (int i = 0; i < frequencies.Length; i++)
        {
            predicted[i] = Complex.One;
            measured[i] = new Complex(Math.Pow(10.0, -30.0 / 20.0), 0.0);
        }

        PointSpectrum predictedSpectrum = Spectrum(frequencies, predicted);
        PointSpectrum measuredSpectrum = Spectrum(frequencies, measured);

        (double _, int strict) = VerificationErrorReader.MagnitudeRatios(
            predictedSpectrum, measuredSpectrum, 40.0, 160.0, frameworkDb: -20.0);
        Assert.Equal(0, strict);

        (double squared, int lenient) = VerificationErrorReader.MagnitudeRatios(
            predictedSpectrum, measuredSpectrum, 40.0, 160.0, frameworkDb: -40.0);
        Assert.Equal(frequencies.Length, lenient);
        Assert.Equal(30.0, Math.Sqrt(squared / lenient), 6);

        // The band's own reading follows the same criterion: unavailable under the strict bar, 30 dB under the lenient one.
        Assert.True(VerificationErrorReader.Read(predictedSpectrum, measuredSpectrum, 40.0, 160.0, -20.0).IsUnreadable);
        Assert.Equal(30.0, VerificationErrorReader.Read(predictedSpectrum, measuredSpectrum, 40.0, 160.0, -40.0).RmsErrorDb, 6);
    }

    [Fact]
    public void TheDisplacementAndComplexRatios_UseTheSameRelativeFloorAsTheMagnitude()
    {
        // The audit's counterexample, part 1: a band whose prediction peaks at −30 dB with a −20 dB bar. The magnitude
        // reading is relative to the peak, so the band IS readable; the displacement search and the complex ratios used the
        // bar as an ABSOLUTE dB threshold, so every bin sat below −20 dB and both came back empty — the round's shift and the
        // channel attribution were thrown away on a band the framework had promised to read.
        double[] frequencies = { 50.0, 80.0, 120.0 };
        double quiet = Math.Pow(10.0, -30.0 / 20.0);
        var predicted = new Complex?[frequencies.Length];
        var measured = new Complex?[frequencies.Length];
        for (int i = 0; i < frequencies.Length; i++)
        {
            predicted[i] = new Complex(quiet, 0.0);
            // The measurement is the prediction delayed by 0.50 ms: same magnitude, phase turned by −ωΔt.
            double angle = -Math.Tau * frequencies[i] * 0.50 / 1000.0;
            measured[i] = new Complex(quiet * Math.Cos(angle), quiet * Math.Sin(angle));
        }

        PointSpectrum predictedSpectrum = Spectrum(frequencies, predicted);
        PointSpectrum measuredSpectrum = Spectrum(frequencies, measured);

        ErrorReading reading = VerificationErrorReader.Read(
            predictedSpectrum, measuredSpectrum, 40.0, 160.0, frameworkDb: -20.0);
        Assert.False(reading.IsUnreadable, "a banda legítima a −30 dB não pôde ser lida com a barra a −20 dB");
        Assert.NotNull(reading.ArrivalDifferenceMs);
        Assert.Equal(0.50, reading.ArrivalDifferenceMs!.Value, 2);

        (double _, int complexBins) = VerificationErrorReader.ComplexRatios(
            predictedSpectrum, measuredSpectrum, 40.0, 160.0, frameworkDb: -20.0);
        Assert.True(complexBins > 0, $"ComplexRatios leu {complexBins} bins numa banda que a magnitude leu");

        // Part 2, the mirror: a prediction peaking at +20 dB with a −120 dB bar and noise bins at −115 dB. The noise sits
        // 135 dB under the peak, so the relative floor (−100 dB) must keep it out of the complex ratios and the
        // displacement search — an absolute −120 dB floor let it in, and the readings described two absences.
        double loud = Math.Pow(10.0, 20.0 / 20.0);
        double noise = Math.Pow(10.0, -115.0 / 20.0);
        var loudPredicted = new Complex?[frequencies.Length];
        var noiseMeasured = new Complex?[frequencies.Length];
        for (int i = 0; i < frequencies.Length; i++)
        {
            loudPredicted[i] = new Complex(loud, 0.0);
            noiseMeasured[i] = new Complex(noise, 0.0);
        }

        PointSpectrum loudSpectrum = Spectrum(frequencies, loudPredicted);
        PointSpectrum noiseSpectrum = Spectrum(frequencies, noiseMeasured);

        (double _, int noiseComplexBins) = VerificationErrorReader.ComplexRatios(
            loudSpectrum, noiseSpectrum, 40.0, 160.0, frameworkDb: -120.0);
        Assert.Equal(0, noiseComplexBins);

        ErrorReading noiseReading = VerificationErrorReader.Read(
            loudSpectrum, noiseSpectrum, 40.0, 160.0, frameworkDb: -120.0);
        Assert.True(noiseReading.IsUnreadable, "os bins de ruído a −115 dB entraram na leitura");
    }

    [Fact]
    public void UpperAlignmentBalancesTheWorstMeasuredPointAcrossGaps()
    {
        double[] frequencies = [299, 300, 301];
        var lower = Spectrum(frequencies, [Complex.One, Complex.One, Complex.One]);
        Complex Phase(double hz, double ms) => Complex.FromPolarCoordinates(1, -Math.Tau * hz * ms / 1000);
        var early = Spectrum(frequencies, frequencies.Select(hz => (Complex?)Phase(hz, -0.6)).ToArray());
        var late = Spectrum(frequencies, [null, Phase(300, 0.6), null]);
        DeviceGrid grid = Profile.WithUserValue(DeviceFactKeys.MaxDelayMs, 0.3).Grid;

        // The points straddle zero by 0.60 ms. The 30° widths tie throughout this small device range.
        // At zero their losses agree. Moving a tick helps one point and hurts the other.
        Assert.Equal(0, CrossoverPlanner.BestAlignmentTicksForTest([(lower, early), (lower, late)], 1, grid));
        Assert.Equal(0, CrossoverPlanner.BestAlignmentTicksForTest([(lower, late), (lower, early)], 1, grid));
    }

    [Fact]
    public void TheUpperAlignmentIsSigned_WhenTheUpperWayArrivesLate()
    {
        // The audit's counterexample: the upper way arrives 1.00 ms AFTER the lower one at a 300 Hz crossing. The physical
        // alignment is −100 ticks of 0.01 ms — delay the LOWER way — and the sum then reads the coherent +6.02 dB. A
        // positive-only walk cannot reach it and lands a whole cycle away (+233 ticks, 3.33 ms at 300 Hz), publishing a sum
        // for a chain the sheet cannot dial.
        JunctionClass junction = JunctionClass.MidbassMid;
        double[] grid = JunctionReader.GridOf(junction);
        var lowerValues = new Complex?[grid.Length];
        var lateUpper = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            lowerValues[i] = Complex.One;
            lateUpper[i] = Complex.FromPolarCoordinates(1.0, -Math.Tau * grid[i] * 1.0 / 1000.0);
        }

        var lower = new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(lowerValues), SyntheticJunction.ProcessorRate);
        var upper = new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(lateUpper), SyntheticJunction.ProcessorRate);
        var pairs = new (PointSpectrum Lower, PointSpectrum Upper)[] { (lower, upper) };
        int column = Array.FindIndex(grid, hz => hz >= 300.0);

        int ticks = CrossoverPlanner.BestAlignmentTicksForTest(pairs, column, Profile.Grid);
        // The signed alignment: exactly −100 ticks (−1,00 ms), the delay the lower way needs. The width metric holds a
        // plateau of whole bins there, so the tie-break is the SUM at the crossing — which is 0,0 dB of loss only at the
        // exact alignment — and a walk that settles the plateau by anything else lands off it.
        Assert.Equal(-100, ticks);

        // The aligned sum at the crossing: two unit ways in phase read +6.02 dB, never the cycle-skip's cancellation.
        IReadOnlyList<CurveValue> aligned = CrossoverPlanner.MedianSumOfForTest(pairs, Profile.Grid.DelayMs(ticks));
        Assert.True(aligned[column].Y is { } db && db > 5.9, $"a soma alinhada leu {aligned[column].Y} dB");
    }

    [Fact]
    public void TheAuditSurvivesASheetThatDialsAnUnverifiedRotation()
    {
        // The audit's counterexample: a Folha_STEG that dials a 90° rotation on the subwoofer, on a profile whose rotation law
        // is not Verified. `WizardSheetEvaluation.Read` refuses the chain through `ChainSimulator` (Req. 12.7), and the
        // refusal used to escape `AuditService.Run` as an `ArgumentException`. The audit must complete and report the
        // affected sections as NotEvaluated with a reason in Portuguese — never throw (Req. 24.4).
        ProjectDocument project = AuditFixtures.Project();
        DspSheet sheet = AuditFixtures.SheetWith(project, "sub", row => row with
        {
            RotationDegrees = 90.0,
            LowPass = new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 70.0)
        });

        AuditRunResult result = AuditService.Run(new AuditInputs(project, sheet, AuditFixtures.RoundId));
        Assert.True(result.IsCompleted, result.Message);

        AuditReport report = result.Report!;
        Assert.Contains(report.Sections, section => section.Status == AuditStatus.NotEvaluated);
        AuditItem? refused = report.Sections
            .SelectMany(section => section.Items)
            .FirstOrDefault(item => item.Metric.ReasonCode == AuditService.UnverifiedRotationCode);
        Assert.NotNull(refused);
        Assert.Contains("rotação", refused.Detail, StringComparison.Ordinal);
        Assert.Contains("não está verificada", refused.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCycleSkipIsAuditedAgainstTheSheetsOwnBassChain()
    {
        // The audit's counterexample: a sheet whose midbasses dial their own delays and filters, different from the round's
        // raw v0. The Salto_de_Ciclo used to hand the solver the planner's v0 sides — `planner.BassLeft`/`BassRight` with
        // v0's `SideDelayMs` and `Filters` — so the audit compared the solver's candidates against a chain nobody dialled.
        //
        // The second defect this pins: the internal delay must be measured from the sub PLUS the junction's shift, because
        // the solver simulates each midbass at `shift + SideDelayMs`. With the sub at 0,00 ms, mb-l at 1,50 ms, mb-r at
        // 2,00 ms and the sheet's shift at 1,50 ms, the sides must read 0,00 / 0,50 ms — NOT 1,50 / 2,00 ms, which the
        // solver would add the shift to and score at 3,00 / 3,50 ms.
        ProjectDocument project = AuditFixtures.Project();
        DspSheet sheet = AuditFixtures.Sheet(project);
        // Every front way at 1,50 ms and the right midbass at 2,00 ms: the junction's shift is the SMALLEST front delay
        // less the sub's (1,50 − 0,00), so the base the sides are measured from is 1,50 ms.
        sheet = sheet with
        {
            Rows = Array.AsReadOnly(sheet.Rows
                .Select(row => row.ChannelId switch
                {
                    "mb-r" => row with { DelayMs = 2.00 },
                    "mb-l" or "mid-l" or "mid-r" or "tw-l" or "tw-r" => row with { DelayMs = 1.50 },
                    _ => row
                })
                .ToArray())
        };

        AuditRunResult result = AuditService.Run(new AuditInputs(project, sheet, AuditFixtures.RoundId));
        Assert.True(result.IsCompleted, result.Message);
        AuditSection cycleSkip = result.Report!.Sections.Single(section => section.Key == AuditService.CycleSkipKey);
        Assert.NotEqual(AuditStatus.NotEvaluated, cycleSkip.Status);

        // The request the section really hands the solver: the internal delays are the sheet's offsets ABOVE the shift.
        SubSolveRequest request = AuditService.BassRequestForTest(
            project, sheet, DeviceProfile.FromPreset("steg-ss-dsp12"), AuditFixtures.RoundId)!;
        Assert.Equal(0.0, request.Left.SideDelayMs, 6);
        Assert.Equal(0.50, request.Right.SideDelayMs, 6);

        // The front block's spread is the LARGEST front delay above the same base: 2,00 − 1,50 = 0,50 ms, never 2,00 ms
        // (which would spend the sheet's whole shift twice) nor 1,50 ms (which would leave the shift unaccounted).
        Assert.Equal(0.50, request.Front.LargestInternalDelayMs, 6);

        var hp70 = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 70);
        var asymmetric = sheet with
        {
            Rows = sheet.Rows.Select(row => row.ChannelId switch
            {
                "mb-l" => row with { HighPass = hp70, LowPass = null },
                "mb-r" => row with { HighPass = null, LowPass = null },
                _ => row
            }).ToArray()
        };
        var filtered = AuditService.BassRequestForTest(project, asymmetric, Profile, AuditFixtures.RoundId)!;
        Assert.Equal(new MidbassFilters(hp70, null), filtered.Left.Filters);
        Assert.Equal(new MidbassFilters(null, null), filtered.Right.Filters);
    }

    [Fact]
    public void TheRoundCreditIgnoresANoiseBinFarBelowThePredictedPeak()
    {
        // The audit's counterexample: a prediction peaking at +20 dB with frameworkDb = −120 dB, so the floor sits at
        // −100 dB. A noise bin at −115 dB — 135 dB under the peak — must not enter the round's credit: an absolute floor
        // let it in, and the credit then described a shift between two absences, offering a different-round hypothesis the
        // measurement did not support.
        double[] frequencies = { 50.0, 80.0, 120.0 };
        double loud = Math.Pow(10.0, 20.0 / 20.0);
        double noise = Math.Pow(10.0, -115.0 / 20.0);
        var predicted = new Complex?[frequencies.Length];
        var measured = new Complex?[frequencies.Length];
        for (int i = 0; i < frequencies.Length; i++)
        {
            predicted[i] = new Complex(loud, 0.0);
            // A phase the shift cannot explain: a constant π, the signature of an inversion, not of a round.
            measured[i] = new Complex(-noise, 0.0);
        }

        bool readable = CauseSearch.TryShiftedComplexRatioForTest(
            Spectrum(frequencies, predicted), Spectrum(frequencies, measured),
            40.0, 160.0, shiftMs: 0.5, frameworkDb: -120.0,
            out double unshifted, out double shifted, out int bins);

        // No bin survives the floor, so the band carries nothing the credit can be computed over — the hypothesis is
        // withdrawn instead of being credited by noise.
        Assert.False(readable);
        Assert.Equal(0, bins);
        Assert.Equal(0.0, unshifted);
        Assert.Equal(0.0, shifted);
    }

    private static PointSpectrum Spectrum(double[] frequencies, Complex?[] values) =>
        new(Array.AsReadOnly(frequencies), Array.AsReadOnly(values), SyntheticJunction.ProcessorRate);

    private static UpperJunctionPoint UpperPoint(double upperDelayMs)
    {
        JunctionClass junction = JunctionClass.MidbassMid;
        double[] grid = JunctionReader.GridOf(junction);
        var values = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            values[i] = Complex.One;
        }

        var spectrum = new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(values), SyntheticJunction.ProcessorRate);
        return new UpperJunctionPoint(
            new WayPlant("p5", 0.0, spectrum),
            new WayPlant("p5", upperDelayMs, spectrum));
    }

    private static double ValueAt(IReadOnlyList<CurveValue> curve, double hz)
    {
        foreach (CurveValue point in curve)
        {
            if (point.HasValue && Math.Abs(point.X - hz) < 1e-9)
            {
                return point.Y!.Value;
            }
        }

        return double.NaN;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Group C — the metrics read nulls as "no reading", never as a zero
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheSolverMetrics_ExcludeBinsWhereEitherWayIsNull()
    {
        // The audit's counterexample: at a point whose only bins are (1, null), the loss must be NaN — a zero would sum as a
        // perfect cancellation and hand the pair the worst reading there is, while the truth is that nothing was measured.
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var lower = new Complex?[grid.Length];
        var upper = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            lower[i] = Complex.One;
            upper[i] = null;
        }

        Assert.True(double.IsNaN(JunctionMetrics.SumLossDb(lower, upper, Array.AsReadOnly(grid), 80.0)));
        Assert.True(double.IsNaN(JunctionMetrics.RobustWorstNullDb(
            lower, upper, Array.AsReadOnly(grid), (35.0, 200.0))));

        // With valid bins MIXED IN, only those enter: the null bins are skipped and the reading is the in-phase pair's own
        // (0 dB), not a cancellation dragged in by the zeros.
        for (int i = 0; i < grid.Length; i++)
        {
            upper[i] = i % 2 == 0 ? Complex.One : null;
        }

        double mixed = JunctionMetrics.SumLossDb(lower, upper, Array.AsReadOnly(grid), 80.0);
        Assert.True(double.IsFinite(mixed));
        Assert.True(mixed <= 1e-9, $"an in-phase pair read {mixed} dB of loss");
    }

    [Fact]
    public void TheTargetIsRefusedWhenItsGridIsNotTheResponsesGrid()
    {
        // Two grids of the SAME LENGTH at different frequencies are different grids. Reading one by the other's position
        // compares a level at one frequency against a reading at another, so the comparison must be unavailable instead.
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        double[] shiftedGrid = new double[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            shiftedGrid[i] = grid[i] * 1.5;
        }

        var values = new Complex?[grid.Length];
        var target = new double?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            values[i] = Complex.One;
            target[i] = 0.0;
        }

        var spectrum = new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(values), SyntheticJunction.ProcessorRate);

        // A target of the same length but another grid: the dip is unavailable, never measured against the wrong curve.
        double? wrongGrid = CrossoverPlanner.TargetAtForTest(
            Array.AsReadOnly(target), 100, grid.Length, Array.AsReadOnly(grid), Array.AsReadOnly(shiftedGrid));
        Assert.Null(wrongGrid);

        // The same curve on ITS OWN grid is read normally, and an internal null stays "no target here".
        double? aligned = CrossoverPlanner.TargetAtForTest(
            Array.AsReadOnly(target), 100, grid.Length, Array.AsReadOnly(grid), Array.AsReadOnly(grid));
        Assert.Equal(0.0, aligned);

        target[100] = null;
        Assert.Null(CrossoverPlanner.TargetAtForTest(
            Array.AsReadOnly(target), 100, grid.Length, Array.AsReadOnly(grid), Array.AsReadOnly(grid)));

        // And the solver's own path: a request whose target was sampled on another grid reads an unavailable dip.
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1)
            with
            {
                TargetDb = Array.AsReadOnly(target),
                TargetFrequenciesHz = Array.AsReadOnly(shiftedGrid)
            };
        JunctionScore score = SubIntegrationSolver.EvaluateAt(request, 0, false, 0.0, null);
        Assert.True(double.IsNaN(score.MedianDipDb));
        _ = spectrum;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Group D — DigitSwap, the diagnosis text, the verification floor, the import message
    // ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(250.0, 205.0)]   // a whole-hertz crossover typo: the old ×100 code swapped two padding zeros
    [InlineData(1.38, 1.83)]
    [InlineData(1.20, 2.10)]
    public void DigitSwap_PermutesTheLastTwoDigitsOfTheNaturalRepresentation(double value, double expected)
    {
        Assert.Equal(expected, DigitSwap(value));
    }

    [Theory]
    [InlineData(5.0)]      // fewer than two digits
    [InlineData(0.0)]
    [InlineData(2500.0)]  // the last two digits are equal: no different number to make
    public void DigitSwap_ReturnsNullWhenItCannotMakeADifferentNumber(double value)
    {
        Assert.Null(DigitSwap(value));
    }

    [Fact]
    public void TheDiagnosis_NeverPrintsNaN_AndSeparatesTheResidualDelayFromTheDelaySlack()
    {
        // An unavailable residual group delay is stated as such; the text never shows "NaN ms". The DSP's spare delay is a
        // different number and is only reported when the caller supplied both halves.
        DiagnosisInputs inputs = Inputs(residualMs: double.NaN, residualReason: null);
        IReadOnlyList<DiagnosisFinding> findings = TrunkBassDiagnosis.Run(inputs);

        foreach (DiagnosisFinding finding in findings)
        {
            Assert.DoesNotContain("NaN", finding.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain("NaN", finding.Action, StringComparison.Ordinal);
        }

        // With the ceiling and the front delay, the spare delay is named as its own number.
        DiagnosisInputs withBudget = Inputs(residualMs: double.NaN, residualReason: null, maxDelayMs: 20.0, frontDelayMs: 3.5);
        IReadOnlyList<DiagnosisFinding> budgeted = TrunkBassDiagnosis.Run(withBudget);
        Assert.Contains(budgeted, f => f.Detail.Contains("folga de delay", StringComparison.Ordinal));
    }

    [Fact]
    public void TheVerificationReader_IgnoresBinsBelowTheFrameworkFloor()
    {
        // Two bins at −200 dB — noise, not signal — must not enter the reading: the earlier "any magnitude above zero"
        // test let them report a 0 dB "match" of two absences.
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var predicted = new Complex?[grid.Length];
        var measured = new Complex?[grid.Length];
        double noise = Math.Pow(10.0, -200.0 / 20.0);
        for (int i = 0; i < grid.Length; i++)
        {
            // The prediction peaks at 0 dB; the measured bins sit at −200 dB — noise, not signal — and fall under the bar.
            predicted[i] = Complex.One;
            measured[i] = new Complex(noise, 0);
        }

        var predictedSpectrum = new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(predicted), 48_000);
        var measuredSpectrum = new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(measured), 48_000);

        (double squared, int bins) = VerificationErrorReader.MagnitudeRatios(
            predictedSpectrum, measuredSpectrum, grid[0], grid[^1]);
        Assert.Equal(0, bins);
    }

    [Fact]
    public void ArrivalBeforeReference_StatesThePositiveDisplacement()
    {
        // The message names the magnitude of the displacement towards the reference; a leading minus sign would read as a
        // second, contradictory direction.
        RewImportFailure failure = RewImportMessages.ArrivalBeforeReference(0.002083);
        Assert.Contains("2,083 ms", failure.Message, StringComparison.Ordinal);

        // The FIRST sentence states the magnitude; the second legitimately names the negative REW offset the user must type.
        int firstSentenceEnd = failure.Message.IndexOf("Use um deslocamento", StringComparison.Ordinal);
        Assert.True(firstSentenceEnd > 0, failure.Message);
        string firstSentence = failure.Message[..firstSentenceEnd];
        Assert.DoesNotContain("−2,083", firstSentence, StringComparison.Ordinal);
        Assert.DoesNotContain("-2,083", firstSentence, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Group E — determinism of the candidate keys under pt-BR
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheBassCandidateKey_IsTheSameUnderPtBrAndEnUs()
    {
        // The key is a cache and RANKING identity: under pt-BR the default formatting writes "0,500" and the same
        // candidate would miss its own entry, reorder against its neighbours, or be dropped from the Top-N as a duplicate.
        // The test therefore exercises the planner's own IDENTITY AND ORDER, not just a delay rendered by the test.
        PlannerInputs inputs = FlatBassInputs();

        string underEnUs = RunUnder(CultureInfo.GetCultureInfo("en-US"));
        string underPtBr = RunUnder(CultureInfo.GetCultureInfo("pt-BR"));

        Assert.Equal(underEnUs, underPtBr);
        Assert.False(string.IsNullOrWhiteSpace(underEnUs));
        return;

        string RunUnder(CultureInfo culture)
        {
            CultureInfo previous = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = culture;
            try
            {
                CrossoverPlan plan = CrossoverPlanner.Plan(
                    inputs, Profile, new PlannerOptions(BassFullEvaluations: 2));

                // The identity the ranking and the cache use, then the order the sheet publishes: a culture-dependent key
                // changes both. Rendered invariantly here — the point is the ENGINE's answer, not the test's formatting.
                var text = new System.Text.StringBuilder();
                foreach (JunctionCandidates junction in plan.Junctions)
                {
                    text.Append(junction.Junction).Append(':');
                    foreach (CrossoverCandidate candidate in junction.Top)
                    {
                        text.Append(string.Format(
                            System.Globalization.CultureInfo.InvariantCulture,
                            "{0}|{1:F3}|{2:F3}|{3:F6}|{4:F6};",
                            candidate.Rank, candidate.LowerLowPass.FrequencyHz, candidate.UpperHighPass.FrequencyHz,
                            candidate.WorstMarginOct, candidate.MedianWidthOct));
                    }
                }

                return text.ToString();
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------------

    private static PlannerInputs FlatMidbassInputs()
    {
        JunctionClass junction = JunctionClass.Bass;
        double[] grid = JunctionReader.GridOf(junction);
        var values = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            values[i] = Complex.One;
        }

        WayPlant sub = new("p1", 0.0, new PointSpectrum(
            Array.AsReadOnly(grid), Array.AsReadOnly(values), SyntheticJunction.ProcessorRate));
        WayPlant midbass = new("p6", 0.5, sub.Spectrum);
        return new PlannerInputs(
            new JunctionSide(Array.AsReadOnly(new[] { new JunctionPoint("p1", sub, sub) })),
            new JunctionSide(Array.AsReadOnly(new[] { new JunctionPoint("p6", midbass, midbass) })));
    }

    // A car whose bass sides have real plants, so the planner's own bass junction resolves and its candidates carry a key,
    // an order and a Margin. The two midbasses arrive together and the sub is a mono plant on both sides.
    private static PlannerInputs FlatBassInputs()
    {
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var flat = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            flat[i] = Complex.One;
        }

        var spectrum = new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(flat), SyntheticJunction.ProcessorRate);
        WayPlant subLeft = new("p5", 0.0, spectrum);
        WayPlant subRight = new("p5", 0.0, spectrum);
        WayPlant midLeft = new("p5", 0.0, spectrum);
        WayPlant midRight = new("p5", 0.0, spectrum);
        return new PlannerInputs(
            new JunctionSide(Array.AsReadOnly(new[] { new JunctionPoint("p5", subLeft, midLeft) })),
            new JunctionSide(Array.AsReadOnly(new[] { new JunctionPoint("p5", subRight, midRight) })));
    }

    // A bass side with one real point and the channel delay the sheet would dial on it.
    private static JunctionSide Side(double delayMs)
    {
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var values = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            values[i] = Complex.One;
        }

        var spectrum = new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(values), SyntheticJunction.ProcessorRate);
        WayPlant sub = new("p5", 0.0, spectrum);
        WayPlant midbass = new("p5", 0.0, spectrum);
        return new JunctionSide(Array.AsReadOnly(new[] { new JunctionPoint("p5", sub, midbass) }), SideDelayMs: delayMs);
    }

    private static DiagnosisInputs Inputs(
        double residualMs = 0.0,
        string? residualReason = null,
        double? maxDelayMs = null,
        double? frontDelayMs = null) =>
        new(
            Current: null,
            Best: null,
            Leak: null,
            SubLevelOverTargetDb: null,
            Distortion: null,
            SubsonicWarning: null,
            SubsonicSlopeDbPerOctave: null,
            ResidualGroupDelayMs: residualMs,
            ResidualGroupDelayReason: residualReason,
            MidbassRawDb: Array.Empty<CurveValue>(),
            TargetDb: Array.Empty<double?>(),
            MidbassFilteredDb: Array.Empty<CurveValue>(),
            Location: DiagnosisLocation.Undetermined,
            MaxDelayMs: maxDelayMs,
            FrontDelayMs: frontDelayMs);
}
