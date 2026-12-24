using System.Numerics;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>The last corrections of the DSP engine audit, plus the M01, M13 and M15 checks that fail on the old code.</summary>
public sealed class AuditClosingTests
{
    private static readonly DeviceProfile Profile = DeviceProfile.FromPreset("steg-ss-dsp12");

    // ---- R3: the EQ of a way that plays only part of the spectrum ----

    [Theory]
    [InlineData(-40.0)]
    [InlineData(-60.0)]
    [InlineData(-80.0)]
    public void AFlatBandLimitedWayIsNotDugByItsOwnStopband(double floorDb)
    {
        var points = new List<SignalPoint>();
        for (double hz = 20.0; hz <= 20_000.0; hz *= Math.Pow(2.0, 1.0 / 48.0))
        {
            double below = Math.Max(0.0, Math.Log2(80.0 / hz)) * 24.0;
            double above = Math.Max(0.0, Math.Log2(hz / 400.0)) * 24.0;
            points.Add(new SignalPoint(hz, Math.Max(floorDb, -below - above)));
        }

        ProductEqProposal proposal = ProductEqEngine.Propose(new ProductEqRequest(
            ProductEqSource.FromReferencedSolo("mb-left", points, 48_000), null, DeclaredPeqBank.ConfirmedEmpty,
            ProductEqCapabilities.FromProfile(Profile, captureSampleRateHz: 48_000, slotCount: 8), null, null));

        double[] inBand = proposal.TotalEqDb.Where(p => p.X is >= 100.0 and <= 320.0).Select(p => p.Y).ToArray();
        Assert.True(Math.Abs(inBand.Average()) < 1.0, $"mean EQ in the played band: {inBand.Average():F2} dB");
        Assert.InRange(proposal.LevelOffsetDb, -1.0, 1.0);
    }

    // ---- R4: search time ----

    [Fact]
    public void ACancelledSearchStops()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        SubSolveRequest request = SyntheticJunction.Request(80.0, 80.0) with { Cancellation = source.Token };

        Assert.ThrowsAny<OperationCanceledException>(() => SubIntegrationSolver.Solve(request));
    }

    [Fact]
    public void TheBassBudgetVisitsEveryBandBeforeRepeatingOne()
    {
        List<SubSolveRequest> all = Evaluated(budget: int.MaxValue, fsHz: null, refine: false);
        List<SubSolveRequest> few = Evaluated(budget: 6, fsHz: null, refine: false);

        // Unbounded, the order is band by band: its first six pairs all belong to the strongest band.
        Assert.Equal(6, few.Count);
        Assert.Equal(all[0].Filters, few[0].Filters);
        Assert.NotEqual(all.Take(6).Select(r => r.Filters), few.Select(r => r.Filters));
    }

    [Fact]
    public void TheMemoAnswersTheSameQuestionOnceAndANewCaptureAsksAgain()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(ProjectOf(Version("v0", 0, 0.0)));
        var question = new SolveQuestion("r1", PresetIntent.NewTuning, null, true, 0.0);
        int solves = 0;
        WizardSolution Solve(PlannerOptions _)
        {
            solves++;
            return new WizardSolution("sol", SolveStatus.Solved, [], [], [], null, [], [], "", PresetIntent.NewTuning, null, "v0");
        }

        state.Solves.GetOrSolve(state.GetSnapshot(), question, new PlannerOptions(TopN: 5), Solve);
        state.AppendConfigVersion(Version("v1", 1, -2.0));
        state.Solves.GetOrSolve(state.GetSnapshot(), question, null, Solve);
        Assert.Equal(1, solves);

        // Another budget asked explicitly, another question or another project state is another search.
        state.Solves.GetOrSolve(state.GetSnapshot(), question, new PlannerOptions(TopN: 1), Solve);
        state.Solves.GetOrSolve(state.GetSnapshot(), question with { SubAdjustDb = 1.0 }, null, Solve);
        WizardSessionSnapshot now = state.GetSnapshot();
        state.Solves.GetOrSolve(now with { Captures = [null!] }, question with { SubAdjustDb = 1.0 }, null, Solve);
        Assert.Equal(4, solves);
    }

    [Fact]
    public void ASearchWithoutAStatedBudgetIsBounded()
    {
        // The whole list takes hours; the screen states no budget, so the default is the one that runs in the car.
        Assert.Equal(48, Evaluated(new PlannerOptions().BassFullEvaluations, fsHz: null, refine: true).Count);
    }

    // ---- M01 and M13: what the planner really evaluates ----

    [Fact]
    public void NoRefinedBassPairCrossesTheFsFloor()
    {
        const double fsHz = 40.0;
        List<SubSolveRequest> evaluated = Evaluated(int.MaxValue, fsHz, refine: true);

        // The floor of 24 dB/oct is 2·Fs, written out here instead of asked of the production rule: one refinement step
        // below 80 Hz is 76 Hz, the pair that used to go through.
        FilterSetting[] highPasses = evaluated.Select(r => r.Filters.MidbassHighPass!).ToArray();
        Assert.Contains(highPasses, hp => hp.SlopeDbPerOctave == 24 && hp.FrequencyHz == 80.0);
        Assert.DoesNotContain(highPasses, hp => hp.SlopeDbPerOctave == 24 && hp.FrequencyHz < 80.0);
    }

    [Fact]
    public void RefinedSubLowPassesAbove125HzAreEvaluated()
    {
        var lattice = CrossoverCandidateSpace.BassPairs(Profile).Select(p => p.SubLp.FrequencyHz).ToHashSet();
        List<SubSolveRequest> evaluated = Evaluated(int.MaxValue, fsHz: null, refine: true);

        Assert.Contains(evaluated, r =>
            r.Filters.SubLowPass!.FrequencyHz > 125.0 && !lattice.Contains(r.Filters.SubLowPass.FrequencyHz));
        Assert.All(evaluated, r => Assert.InRange(r.Filters.MidbassHighPass!.FrequencyHz, 40.0, 125.0));
    }

    // ---- M15: both polarities are refined ----

    [Theory]
    [InlineData(0.0)]
    [InlineData(70.0)]
    [InlineData(110.0)]
    public void NegatingOneWaySwapsThePolarityScoresExactly(double phaseDeg)
    {
        // The delay sits between two steps of the sweep, so a polarity left unrefined scores lower than its mirror.
        const double crossoverHz = 100.0;
        const double delayMs = 0.5 * 10.0 / 128.0;
        const int rate = 48_000;
        int n = JunctionPhaseAlignment.AnalysisLengthFor(rate);
        var upper = new Complex[n];
        var lower = new Complex[n];
        var negated = new Complex[n];
        for (int i = 1; i < n / 2; i++)
        {
            double hz = (double)i * rate / n;
            upper[i] = Complex.One;
            lower[i] = Complex.FromPolarCoordinates(1.0, phaseDeg * Math.PI / 180.0 - Math.Tau * hz * delayMs / 1000.0);
            negated[i] = -lower[i];
        }

        JunctionPhaseResult plain = JunctionPhaseAlignment.AnalyzeSpectra(lower, upper, rate, crossoverHz, 60.0, 160.0)!;
        JunctionPhaseResult mirror = JunctionPhaseAlignment.AnalyzeSpectra(negated, upper, rate, crossoverHz, 60.0, 160.0)!;

        Assert.Equal(ScoreOf(plain, invert: false), ScoreOf(mirror, invert: true), 9);
        Assert.Equal(ScoreOf(plain, invert: true), ScoreOf(mirror, invert: false), 9);
    }

    private static double ScoreOf(JunctionPhaseResult result, bool invert) =>
        result.BestInvert == invert ? result.BestScore : result.OppositePolarityScore;

    private static List<SubSolveRequest> Evaluated(int? budget, double? fsHz, bool refine)
    {
        SubSolveRequest synthetic = SyntheticJunction.Request(80.0, 80.0);
        var evaluated = new List<SubSolveRequest>();
        PlannerPorts ports = PlannerPorts.Default with
        {
            BassSolve = request =>
            {
                evaluated.Add(request);
                return new SubSolveResult([], [], null!, string.Empty);
            }
        };
        var inputs = new PlannerInputs(
            synthetic.Left,
            synthetic.Right,
            SubChannelIds: ["sub"],
            MidbassChannelIds: ["mb-l"],
            FsHzByChannel: fsHz is { } fs ? new Dictionary<string, double> { ["mb-l"] = fs } : null);
        CrossoverPlanner.Plan(inputs, Profile, new PlannerOptions(BassFullEvaluations: budget, RefineShortlist: refine), ports);
        return evaluated;
    }

    private static ConfigVersion Version(string id, int sequence, double gainDb) => new(
        id, sequence, sequence == 0 ? ConfigKind.Raw : ConfigKind.Solution, DateTimeOffset.UnixEpoch.AddMinutes(sequence), null, null,
        [new ChannelConfig("sub", 0.0, false, gainDb, null, null, null, null, true)]);

    private static ProjectDocument ProjectOf(ConfigVersion version) => new(
        ProjectDocument.CurrentFormatVersion, "closing", "Closing", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
        new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd,
            [new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0)]),
        ProjectMapper.ToProfileState(Profile), null, [version],
        [new RoundDocument("r1", "v0", 48_000, CaptureSource.Synthetic, DateTimeOffset.UnixEpoch)], [], []);
}
