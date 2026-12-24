using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T20.2 propagation the audit demanded: the Fs floor is governed by the LARGEST Fs of the ways that share the
/// high-pass, and the car's own Fs and subsonic filter really reach the planner through
/// <see cref="WizardPlannerInputs.Build"/>.
/// </summary>
public class FsFloorPropagationTests
{
    [Fact]
    public void TheFloorIsGovernedByTheLargestFsOfThePair()
    {
        // A pair of 50 Hz and 60 Hz midbasses: the floor protects BOTH, so the 60 Hz driver sets it. 2×60 = 120 Hz, and a
        // 100 Hz high-pass — safe for the 50 Hz driver alone — is refused.
        var inputs = new PlannerInputs(
            JunctionSide.Empty,
            JunctionSide.Empty,
            MidbassChannelIds: new[] { "midbass-l", "midbass-r" },
            FsHzByChannel: new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["midbass-l"] = 50.0,
                ["midbass-r"] = 60.0
            });

        double? floor = CrossoverPlanner.FsFloorOfForTest(inputs, inputs.MidbassChannelIds);

        Assert.Equal(60.0, floor);
        Assert.Equal(120.0, DriverProtection.MinSafeHighPassHz(floor, 24));

        // 100 Hz clears 2×50 Hz but not 2×60 Hz, so it is refused.
        var hundred = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 100.0);
        var hundredTwenty = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 120.0);
        Assert.False(DriverProtection.IsSafeHighPass(hundred, floor));
        Assert.True(DriverProtection.IsSafeHighPass(hundredTwenty, floor));
    }

    [Fact]
    public void TheLargestFsWinsWhateverTheChannelOrder()
    {
        // The same pair with the channels listed the other way round: the answer cannot depend on the order.
        var inputs = new PlannerInputs(
            JunctionSide.Empty,
            JunctionSide.Empty,
            MidbassChannelIds: new[] { "midbass-r", "midbass-l" },
            FsHzByChannel: new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["midbass-l"] = 50.0,
                ["midbass-r"] = 60.0
            });

        Assert.Equal(60.0, CrossoverPlanner.FsFloorOfForTest(inputs, inputs.MidbassChannelIds));
    }

    [Fact]
    public void AChannelWithoutAnFsLeavesTheFloorToTheOthers()
    {
        var inputs = new PlannerInputs(
            JunctionSide.Empty,
            JunctionSide.Empty,
            MidbassChannelIds: new[] { "midbass-l", "midbass-r" },
            FsHzByChannel: new Dictionary<string, double>(StringComparer.Ordinal) { ["midbass-l"] = 50.0 });

        Assert.Equal(50.0, CrossoverPlanner.FsFloorOfForTest(inputs, inputs.MidbassChannelIds));
    }

    [Fact]
    public void NoChannelWithAnFsMeansNoFloor()
    {
        var inputs = new PlannerInputs(JunctionSide.Empty, JunctionSide.Empty);

        Assert.Null(CrossoverPlanner.FsFloorOfForTest(inputs, new[] { "midbass-l" }));
    }

    [Fact]
    public void TheCarSetupFsReachesThePlannerInputs()
    {
        // The propagation the audit found missing: a car that states Fs on its channels must reach PlannerInputs, so the
        // planner can refuse an unsafe high-pass instead of silently ignoring the declaration.
        ProjectSnapshot project = ProjectWith(
            new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null, FsHz: 28.0),
            new ChannelSetup("midbass-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, null, FsHz: 60.0),
            new ChannelSetup("midbass-r", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, null, FsHz: 50.0),
            new ChannelSetup("tweeter-l", "Tweeter L", 4, ChannelRole.Tweeter, ChannelSide.Left, null));

        PlannerInputs inputs = WizardPlannerInputs.Build(
            Inputs(project), Array.Empty<WizardWay>(), subWay: null, Array.Empty<WizardWay>(),
            Array.Empty<CaptureDocument>());

        Assert.NotNull(inputs.FsHzByChannel);
        // The subwoofer follows its subsonic policy, never the Fs multiples (N01).
        Assert.False(inputs.FsHzByChannel!.ContainsKey("sub"));
        Assert.Equal(60.0, inputs.FsHzByChannel["midbass-l"]);
        Assert.Equal(50.0, inputs.FsHzByChannel["midbass-r"]);

        // The tweeter states none and is left out: it has no floor to enforce.
        Assert.False(inputs.FsHzByChannel.ContainsKey("tweeter-l"));
    }

    [Fact]
    public void ACarThatStatesNoFsLeavesThePlannerWithoutAFloor()
    {
        ProjectSnapshot project = ProjectWith(
            new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null));

        PlannerInputs inputs = WizardPlannerInputs.Build(
            Inputs(project), Array.Empty<WizardWay>(), subWay: null, Array.Empty<WizardWay>(),
            Array.Empty<CaptureDocument>());

        Assert.Null(inputs.FsHzByChannel);
    }

    [Fact]
    public void TheSubsonicFilterOfTheSubReachesTheBassRequest()
    {
        // The subsonic high-pass the car declares on the subwoofer must enter the bass junction's request, because its
        // phase rotation moves the crossing. The request is built by the planner from the same inputs.
        var subsonic = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 30.0);
        var inputs = new PlannerInputs(
            JunctionSide.Empty,
            JunctionSide.Empty,
            SubChannelIds: new[] { "sub" },
            Subsonic: subsonic);

        Assert.Same(subsonic, inputs.Subsonic);

        // And the planner's own bass request carries it into SubFilters.
        SubSolveRequest request = CrossoverPlanner.BassRequestForTest(
            inputs,
            DeviceProfile.FromPreset("steg-ss-dsp12"),
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0),
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0));

        Assert.Same(subsonic, request.Filters.SubHighPass);
    }

    [Fact]
    public void ACarWithoutASubsonicLeavesTheBassRequestWithoutOne()
    {
        var inputs = new PlannerInputs(JunctionSide.Empty, JunctionSide.Empty, SubChannelIds: new[] { "sub" });

        SubSolveRequest request = CrossoverPlanner.BassRequestForTest(
            inputs,
            DeviceProfile.FromPreset("steg-ss-dsp12"),
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0),
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0));

        Assert.Null(request.Filters.SubHighPass);
    }

    private static ProjectSnapshot ProjectWith(params ChannelSetup[] channels) => new(
        new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, channels),
        Array.Empty<RoundDocument>(),
        Array.Empty<ConfigVersion>(),
        Array.Empty<Resonalyze.Tuning.Quality.ProtocolCapture>());

    private static WizardInputs Inputs(ProjectSnapshot project) => new(
        project,
        "r1",
        null,
        DeviceProfile.FromPreset("steg-ss-dsp12"),
        ListeningPosition.Driver,
        IncludeRearFill: false);
}
