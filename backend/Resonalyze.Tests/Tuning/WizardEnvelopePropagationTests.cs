using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T20.2 propagation end to end: a car that states Fs on its channels really filters the planner's candidates
/// through <see cref="WizardPlannerInputs.Build"/>, and the subsonic filter it declares really reaches the bass request
/// the planner hands the solver. The engines are stubbed so the test runs without the solver's own search.
/// </summary>
public class WizardEnvelopePropagationTests
{
    private const int Rate = 192_000;

    [Fact]
    public void TheCarsFsFloorReachesThePlannerAndRefusesTheUnsafeBassHighPasses()
    {
        // A 60 Hz midbass needs 120 Hz at 24 dB/oct: the floor refuses every bass pair whose high-pass sits below that,
        // and the candidates that survive all sit at or above it. Without the propagation, the same car would deliver
        // the lattice's lowest high-passes and the declaration would be silently ignored.
        PlannerInputs inputs = Build(midbassFsHz: 60.0);

        Assert.NotNull(inputs.FsHzByChannel);
        Assert.Equal(60.0, inputs.FsHzByChannel!["midbass-l"]);

        CrossoverPlan plan = CrossoverPlanner.Plan(inputs, Profile(), new PlannerOptions(BassFullEvaluations: 1), Ports());

        JunctionCandidates bass = Assert.Single(
            plan.Junctions, junction => junction.Junction == CrossoverPlanner.SubMidbass);
        Assert.NotEmpty(bass.Top);
        Assert.All(bass.Top, candidate =>
            Assert.True(candidate.UpperHighPass.FrequencyHz >= 120.0 - 1e-9,
                $"a high-pass de {candidate.UpperHighPass.FrequencyHz} Hz está abaixo do piso de 120 Hz"));

        // The reason the floor applied is stated in the decision log, not left implicit.
        Assert.Contains("piso de Fs", plan.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void AMidbassWhoseFloorExceedsTheBassWindowDeliversNoCandidate()
    {
        // A 70 Hz midbass needs 140 Hz at 24 dB/oct, and the bass window stops at 125 Hz — so the floor refuses every
        // bass pair the lattice offers, and the planner delivers no candidate rather than an unsafe one.
        PlannerInputs inputs = Build(midbassFsHz: 70.0);

        CrossoverPlan plan = CrossoverPlanner.Plan(inputs, Profile(), new PlannerOptions(BassFullEvaluations: 1), Ports());

        JunctionCandidates? bass = plan.Junctions.FirstOrDefault(junction => junction.Junction == CrossoverPlanner.SubMidbass);
        Assert.NotNull(bass);
        Assert.Empty(bass!.Top);
        Assert.Contains("piso de Fs", plan.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void ACarWithoutAnFsDeliversTheBassCandidate()
    {
        // The control: the same car with no Fs stated keeps the whole lattice and delivers a candidate.
        PlannerInputs inputs = Build(midbassFsHz: null);

        Assert.Null(inputs.FsHzByChannel);

        CrossoverPlan plan = CrossoverPlanner.Plan(inputs, Profile(), new PlannerOptions(BassFullEvaluations: 1), Ports());

        JunctionCandidates bass = Assert.Single(
            plan.Junctions, junction => junction.Junction == CrossoverPlanner.SubMidbass);
        Assert.NotEmpty(bass.Top);
    }

    [Fact]
    public void TheCarsSubsonicFilterReachesTheBassRequest()
    {
        // The subsonic high-pass the car declares on the subwoofer must be in the request the planner builds, because its
        // phase rotation moves the crossing.
        var subsonic = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 30.0);
        PlannerInputs inputs = Build(midbassFsHz: null, subsonic: subsonic);

        Assert.Same(subsonic, inputs.Subsonic);

        SubSolveRequest request = CrossoverPlanner.BassRequestForTest(
            inputs,
            Profile(),
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0),
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0));

        Assert.Same(subsonic, request.Filters.SubHighPass);
    }

    // The car: a sub, two midbasses and a subsonic filter on the sub when the caller states one.
    private static PlannerInputs Build(double? midbassFsHz, FilterSetting? subsonic = null)
    {
        ChannelSetup sub = new("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null);
        ChannelSetup left = new("midbass-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, null, FsHz: midbassFsHz);
        ChannelSetup right = new("midbass-r", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, null, FsHz: midbassFsHz);

        ChannelConfig subConfig = new("sub", 0.0, false, 0.0, subsonic, null, null, null, FiltersDeclared: true);
        ChannelConfig midConfig = new("midbass-l", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true);

        var project = new ProjectSnapshot(
            new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, new[] { sub, left, right }),
            Array.Empty<RoundDocument>(),
            new[]
            {
                new ConfigVersion("v0", 0, ConfigKind.Raw, DateTimeOffset.UnixEpoch, null, null,
                    new[] { subConfig, midConfig })
            },
            Array.Empty<ProtocolCapture>());

        var inputs = new WizardInputs(
            project,
            "r1",
            "v0",
            Profile(),
            ListeningPosition.Driver,
            IncludeRearFill: false);

        // The ways are handed in directly: this test is about the propagation of the car's declarations, not about the
        // plant reader, and the plants are a flat delay so the planner's own rules decide.
        var front = new[]
        {
            Way(left, "p5"),
            Way(right, "p5")
        };

        return WizardPlannerInputs.Build(inputs, front, Way(sub, "p5", subsonic), front, Array.Empty<CaptureDocument>());
    }

    private static WizardWay Way(ChannelSetup channel, string point, FilterSetting? highPass = null)
    {
        double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
        var spectrum = new PointSpectrum(
            Array.AsReadOnly(grid),
            Array.AsReadOnly(grid.Select(_ => (Complex?)new Complex(1.0, 0.0)).ToArray()),
            Rate);

        var measurement = new WizardMeasurement(
            Capture(spectrum, point, channel.ChannelId),
            0.0,
            0.0,
            new Dictionary<JunctionClass, PointSpectrum> { [JunctionClass.Bass] = spectrum });

        return new WizardWay(
            channel.ChannelId,
            channel,
            new ChannelConfig(channel.ChannelId, 0.0, false, 0.0, highPass, null, null, null, FiltersDeclared: true),
            new Dictionary<string, WizardMeasurement>(StringComparer.Ordinal) { [point] = measurement });
    }

    // The measurement record only has to exist for the way to carry its point; the spectrum above is what the planner
    // reads, and the capture's impulse is never decoded here.
    private static CaptureDocument Capture(PointSpectrum spectrum, string point, string channelId) => new(
        Id: $"{channelId}-{point}",
        ChannelId: channelId,
        PointId: point,
        RoundId: "r1",
        Kind: CaptureKind.Acoustic,
        Sum: null,
        SampleRateHz: Rate,
        PeakIndex: 0,
        ImpulseFloat32Base64: Float32Base64.Encode(new[] { 1.0f }),
        CoherenceFloat32Base64: null,
        HasLoopbackReference: true,
        IsMinimumPhase: false,
        CalibrationApplied: false,
        LowFrequencyHz: 20.0,
        HighFrequencyHz: 20_000.0,
        Source: CaptureSource.Native,
        MicPeakDbfs: -20.0,
        LoopbackPeakDbfs: -20.0,
        Clipping: false,
        Quality: null,
        Distortion: null,
        CreatedUtc: DateTimeOffset.UnixEpoch,
        Processing: null,
        Quantity: null,
        GroupId: null,
        MemberChannelIds: null);

    private static DeviceProfile Profile() => DeviceProfile.FromPreset("steg-ss-dsp12");

    // The engines, stubbed so the plan costs a moment: the bass solver reads the junction at the zero shift, and the
    // upper tuner proposes nothing, which is all this test needs.
    private static PlannerPorts Ports() => PlannerPorts.Default with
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
                ResidualGroupDelays: Array.AsReadOnly(Array.Empty<SideGroupDelay>()), PowerSumDb: double.NaN,
                // The leak gate needs a finite reading on both numbers; a clean one lets the candidate through.
                Leak: new LeakReading(PointDb: -40.0, WorstBandDb: -45.0, AnchorHz: 80.0, Leaks: false, Reason: null),
                CycleSkips: Array.AsReadOnly(Array.Empty<CycleSkip>()), TapeSigmas: double.NaN, TapeDeltaCm: double.NaN,
                RotationDegrees: null, RotationCostMs: 0.0, AllPass: null, AllPassCostMs: 0.0,
                PredictedSumDb: score.PredictedSumDb);
            return new SubSolveResult(
                Array.AsReadOnly(new[] { candidate }), Array.Empty<string>(),
                ArrivalReading.Unavailable("não lido"), string.Empty);
        },
        UpperTune = (sides, options) =>
        {
            var edge = new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, 300.0, 24);
            var candidate = new JunctionTuneCandidate(
                edge, edge, Array.AsReadOnly(Array.Empty<JunctionTuneReading>()),
                Array.AsReadOnly(Array.Empty<JunctionTuneReading>()), 300.0 / Math.Sqrt(2.0), 300.0 * Math.Sqrt(2.0));
            return new JunctionTuneResult(
                candidate, candidate, Changed: false,
                Array.AsReadOnly(Array.Empty<JunctionTuneCandidate>()),
                Array.AsReadOnly(Array.Empty<JunctionTuneAlignment>()),
                Array.AsReadOnly(Array.Empty<JunctionTuneAlignment>()),
                CandidatesEvaluated: 1, RankingBandLowHz: 300.0 / Math.Sqrt(2.0),
                RankingBandHighHz: 300.0 * Math.Sqrt(2.0),
                DriverSlopes: Array.AsReadOnly(Array.Empty<JunctionDriverSlopes>()));
        }
    };
}
