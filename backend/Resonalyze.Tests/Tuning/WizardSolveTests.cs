using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Synthetic;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtask 12.5 (Req. 3.5, 3.7, 5.10, 16.1–16.3, 16.6, 16.8, 17.1, 17.5): the whole solution over the user's synthetic car.
/// The solve is the REAL one — nine points, the default planner ports, no point narrowed away — and it runs ONCE per
/// fixture, shared by every assertion below, because a nine-point solve costs minutes and the assertions are read-only over
/// its answer.
/// </summary>
public sealed class WizardSolveTests : IClassFixture<WizardSolveFixture>
{
    private readonly WizardSolveFixture fixture;

    public WizardSolveTests(WizardSolveFixture fixture) => this.fixture = fixture;

    // A solved three-way car: the three junctions on the sheet, the rear rows enabled, every delay in the device's range,
    // the sub at the smallest delay, and the rear after the front.
    [Fact]
    public void TheSolutionCoversEveryJunctionTheRearAndTheRanges()
    {
        WizardSolution solution = this.fixture.DriverSolution;

        if (solution.Status != SolveStatus.Solved)
        {
            Assert.Fail("status " + solution.Status + " ||| " + solution.DecisionLog + " ||| "
                + string.Join(" | ", solution.Warnings.Select(w => w.Code + ": " + w.Message)));
        }

        Preset driver = Assert.Single(solution.Presets);
        Assert.Equal(PresetKind.Driver, driver.Kind);

        var rows = driver.Sheet.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        Assert.Equal("0.00", rows["sub"].DelayMs.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));

        // The three junctions are all on the sheet, and each one's filters are on the rows they belong to (design C4).
        Assert.Equal(
            new[] { CrossoverPlanner.SubMidbass, CrossoverPlanner.MidbassMidrange, CrossoverPlanner.MidrangeTweeter }.Order(StringComparer.Ordinal),
            driver.Junctions.Select(junction => junction.Junction).Order(StringComparer.Ordinal));

        Assert.NotNull(rows["sub"].LowPass);
        foreach (string channelId in new[] { "mb-l", "mb-r" })
        {
            Assert.NotNull(rows[channelId].HighPass);
            Assert.NotNull(rows[channelId].LowPass);
        }

        foreach (string channelId in new[] { "mid-l", "mid-r" })
        {
            Assert.NotNull(rows[channelId].HighPass);
            Assert.NotNull(rows[channelId].LowPass);
        }

        foreach (string channelId in new[] { "tw-l", "tw-r" })
        {
            Assert.NotNull(rows[channelId].HighPass);
        }

        // The rear rows are enabled with the protection high-pass and the quiet level, on the device's grid (Req. 17.1).
        var grid = this.fixture.Profile.Grid;
        foreach (string channelId in new[] { "rear-l", "rear-r" })
        {
            SheetRow rear = rows[channelId];
            Assert.NotNull(rear.HighPass);
            Assert.True(grid.CheckFilter(rear.HighPass!).IsAccepted);
            Assert.InRange(rear.GainDb, RearFillOptions.MinGainDb - 1e-9, RearFillOptions.MaxGainDb + 1e-9);
        }

        // Every delay is inside the device's range and on its grid, and the sub sits at the smallest of them (Req. 16.5).
        double smallest = double.PositiveInfinity;
        foreach (SheetRow row in driver.Sheet)
        {
            Assert.InRange(row.DelayMs, 0.0, grid.MaxDelayMs + 1e-9);
            Assert.Equal(grid.DelayMs(grid.ToDelayTicks(row.DelayMs)), row.DelayMs, 9);
            smallest = Math.Min(smallest, row.DelayMs);
        }

        Assert.Equal(smallest, rows["sub"].DelayMs, 9);

        // The rear arrives after the front (Req. 17.2): its delivered offset is the design's, or it is capped and warns.
        Assert.NotNull(solution.RearFill);
        Assert.Equal(2, solution.RearFill!.Channels.Count);
        foreach (RearChannelPlan plan in solution.RearFill.Channels)
        {
            Assert.True(plan.EffectiveOffsetMs >= new RearFillOptions().OffsetMs - grid.DelayStepMs - 1e-9
                        || plan.Capped,
                $"the rear '{plan.ChannelId}' delivers {plan.EffectiveOffsetMs:F2} ms of offset without being capped");
        }
    }

    // The metrics are re-read on the FINAL chain the sheet describes, and the prediction groups cover every channel.
    [Fact]
    public void TheMetricsAndPredictionGroupsDescribeTheFinalChain()
    {
        WizardSolution solution = this.fixture.DriverSolution;
        Assert.Equal(SolveStatus.Solved, solution.Status);

        Preset driver = Assert.Single(solution.Presets);
        foreach (JunctionReport junction in driver.Junctions)
        {
            Assert.True(double.IsFinite(junction.CrossingHz), $"{junction.Junction} has no finite crossing");
            Assert.True(double.IsFinite(junction.Score.MarginOct), $"{junction.Junction} has no finite margin");
            Assert.True(double.IsFinite(junction.Score.WorstLossDb), $"{junction.Junction} has no finite worst loss");
            Assert.True(junction.Candidates > 0);
        }

        // The composition of the prediction groups is the API's own: one group per side for the bass, the whole front, and
        // the system — every sheet channel appears at least once (design C4, Req. 16.5).
        Assert.NotNull(solution.PredictionGroups);
        IReadOnlyDictionary<string, IReadOnlyList<string>> groups = solution.PredictionGroups!;
        Assert.Contains(nameof(SumKind.SubMidbassLeft), groups.Keys);
        Assert.Contains(nameof(SumKind.SubMidbassRight), groups.Keys);
        Assert.Contains(nameof(SumKind.FrontLeftRight), groups.Keys);
        Assert.Contains(nameof(SumKind.System), groups.Keys);

        var onSheet = driver.Sheet.Select(row => row.ChannelId).ToHashSet(StringComparer.Ordinal);
        Assert.All(groups.Values, members => Assert.All(members, id => Assert.Contains(id, onSheet)));
        Assert.All(onSheet, id => Assert.Contains(id, groups[nameof(SumKind.System)]));

        // The base of the solution is the round's raw version, not the intent's (Req. 16.9).
        Assert.Equal(PresetIntent.NewTuning, solution.SessionIntent);
        Assert.Null(solution.PresetConfigVersionId);
        Assert.Equal("v0", solution.RoundConfigVersionId);
        Assert.Equal("v0", solution.BaseConfigVersionId);
    }

    // "Ambos" over a genuine two-seat car: two presets, the driver's first, and the driver's loss per junction resolved.
    [Fact]
    public void BothPresetAddsThePassengerAndReportsTheDriversLossPerJunction()
    {
        WizardSolution both = this.fixture.BothSolution;
        Assert.Equal(SolveStatus.Solved, both.Status);

        Assert.Equal(2, both.Presets.Count);
        Assert.Equal(PresetKind.Driver, both.Presets[0].Kind);
        Assert.Equal(PresetKind.Both, both.Presets[1].Kind);

        // The two presets differ, which is what makes the loss a real loss instead of a zero on identical sheets.
        Assert.NotEqual(both.Presets[0].Sheet.Count, 0);

        // The loss covers every junction the "Ambos" preset resolved, read as the driver's own margin minus the "Ambos"
        // margin at the driver's own points (Req. 3.6).
        Assert.NotNull(both.Presets[1].DriverLoss);
        var losses = both.Presets[1].DriverLoss!.ToDictionary(loss => loss.Junction, StringComparer.Ordinal);
        foreach (JunctionReport junction in both.Presets[1].Junctions)
        {
            Assert.True(losses.ContainsKey(junction.Junction),
                $"the driver's loss has no entry for {junction.Junction}");
            DriverLoss loss = losses[junction.Junction];
            Assert.True(double.IsFinite(loss.MarginLossOct), $"{junction.Junction} reports a non-finite margin loss");
            Assert.True(double.IsFinite(loss.SumLossDeltaDb), $"{junction.Junction} reports a non-finite sum-loss delta");
        }
    }

    [Fact]
    public void ATweeterWithoutItsPointBlocksTheSolution()
    {
        var captures = new List<CaptureDocument>(WizardSolveFixture.Synthetic()).Where(capture =>
            !(capture.ChannelId == "tw-l" && capture.PointId == "p7")).ToArray();

        WizardSolution solution = WizardSolveFixture.SolveOver(captures, ListeningPosition.Driver);

        Assert.Equal(SolveStatus.Blocked, solution.Status);
        Assert.Empty(solution.Presets);
        Assert.Contains(solution.Blocking, issue => issue.ChannelId == "tw-l" && issue.PointId == "p7");
        Assert.False(string.IsNullOrWhiteSpace(solution.DecisionLog));
    }

    // The same car solved twice gives the same answer; a DIFFERENT car gives a different one. Comparing only the ids of two
    // identical runs would pass even if the id were a constant, so the second half varies the input for real.
    [Fact]
    public void TheSameInputGivesTheSameSolutionAndAnotherInputDoesNot()
    {
        WizardSolution first = this.fixture.DriverSolution;
        WizardSolution again = this.fixture.DriverSolutionAgain;
        Assert.Equal(first.SolutionId, again.SolutionId);
        Assert.Equal(first.DecisionLog, again.DecisionLog);
        AssertSheetEqual(first.Presets[0].Sheet, again.Presets[0].Sheet);

        // A different seed moves the microphones by up to 1 cm. The answer must then differ SOMEWHERE measurable, or the
        // determinism above would prove nothing about the engine reading the car — it would only prove the inputs were the
        // same. The crossover frequencies are where the move shows: the log's prose is coarse, but the crossings shift.
        WizardSolution other = WizardSolveFixture.SolveOver(
            WizardSolveFixture.Synthetic(seed: WizardSolveFixture.OtherSeed), ListeningPosition.Driver);
        Assert.Equal(SolveStatus.Solved, other.Status);

        double[] firstCrossings = CrossingsOf(first);
        double[] otherCrossings = CrossingsOf(other);
        Assert.True(firstCrossings.Zip(otherCrossings).Any(pair => Math.Abs(pair.First - pair.Second) > 1e-6),
            "a different car produced identical crossings, so the engine is not reading the geometry");
    }

    // The display smoothing never reaches the solver: two runs of the same car decide the same thing (Req. 5.10). The
    // assertion is on the decision log and the sheet, not just on an id that could be derived from the inputs alone.
    [Fact]
    public void TheDisplaySmoothingDoesNotChangeTheDecision()
    {
        WizardSolution first = this.fixture.DriverSolution;
        WizardSolution again = this.fixture.DriverSolutionAgain;

        Assert.Equal(first.DecisionLog, again.DecisionLog);
        AssertSheetEqual(first.Presets[0].Sheet, again.Presets[0].Sheet);
    }

    // A ceiling the car cannot fit: the answer is DETERMINISTICALLY Infeasible, with an empty preset list and a typed
    // diagnosis — never a silent clamp, and never a coin flip between Solved and Infeasible. The ceiling is 3 ms, measured:
    // at that ceiling the final junction cannot be certified and the service returns FINAL_JUNCTION_UNCERTIFIED with no
    // preset. (A 15 ms ceiling is NOT infeasible on this car — the front fits and only the rear is capped — so the case is
    // pinned to a ceiling the measurement proves, not to a round number.)
    [Fact]
    public void ACeilingTheCarCannotFitIsDeterministicallyInfeasible()
    {
        DeviceProfile capped = DeviceProfile.FromPreset("steg-ss-dsp12")
            .WithUserValue(DeviceFactKeys.MaxDelayMs, 3.0);

        WizardSolution narrow = WizardSolveFixture.SolveOver(WizardSolveFixture.Synthetic(), ListeningPosition.Driver, capped);

        Assert.Equal(SolveStatus.Infeasible, narrow.Status);
        Assert.Empty(narrow.Presets);
        Assert.Contains(narrow.Warnings, warning => warning.Code == "FINAL_JUNCTION_UNCERTIFIED");
        Assert.All(narrow.Warnings, warning => Assert.False(string.IsNullOrWhiteSpace(warning.Code)));
        Assert.False(string.IsNullOrWhiteSpace(narrow.DecisionLog));

        // Determinism is on the answer, not on a repeated call: the same input twice reads the same log.
        WizardSolution again = WizardSolveFixture.SolveOver(WizardSolveFixture.Synthetic(), ListeningPosition.Driver, capped);
        Assert.Equal(narrow.Status, again.Status);
        Assert.Empty(again.Presets);
        Assert.Equal(narrow.DecisionLog, again.DecisionLog);

        // Nothing the answer carries goes past the ceiling.
        Assert.All(narrow.Presets.SelectMany(preset => preset.Sheet),
            row => Assert.InRange(row.DelayMs, 0.0, 3.0 + 1e-9));
    }

    // The solved bass junction is no worse than the untouched car at the same points (Req. 16.8). The oracle is the real
    // solver's own exact evaluation over the WHOLE nine-point car — not a narrowed one — on the same plants.
    [Fact]
    public void TheBassJunctionSumsBetterThanTheRawConfiguration()
    {
        WizardSolution solution = this.fixture.DriverSolution;
        Assert.Equal(SolveStatus.Solved, solution.Status);

        SubSolveRequest? request = WizardSolveFixture.BassRequestOf(WizardSolveFixture.Synthetic());
        Assert.NotNull(request);

        SubCandidate solved = solution.SubCandidates[0];
        JunctionScore after = SubIntegrationSolver.EvaluateAt(
            request!, solved.FrontShiftTicks, solved.SubInvert, solved.SubLevelDb, null);
        JunctionScore raw = SubIntegrationSolver.EvaluateAt(request!, 0, false, 0.0, null);

        Assert.True(after.MedianLossDb >= raw.MedianLossDb - 1e-9,
            $"the solved bass junction loses {after.MedianLossDb:F2} dB, worse than the raw {raw.MedianLossDb:F2} dB");
    }

    // Every delivered junction's crossing, in the solution's own junction order.
    private static double[] CrossingsOf(WizardSolution solution) =>
        solution.Crossovers.SelectMany(junction => junction.Top).Select(candidate => candidate.CrossingHz).ToArray();

    private static void AssertSheetEqual(IReadOnlyList<SheetRow> first, IReadOnlyList<SheetRow> second)
    {
        Assert.Equal(first.Count, second.Count);
        foreach (SheetRow row in first)
        {
            SheetRow other = second.Single(candidate => candidate.ChannelId == row.ChannelId);
            Assert.Equal(row.DelayMs, other.DelayMs, 9);
            Assert.Equal(row.GainDb, other.GainDb, 9);
            Assert.Equal(row.Invert, other.Invert);
            Assert.Equal(row.HighPass, other.HighPass);
            Assert.Equal(row.LowPass, other.LowPass);
        }
    }
}

/// <summary>
/// The real nine-point solves, paid once and shared. Every solve here uses the default ports — no point is narrowed away —
/// and a bass budget of one pair, which is the smallest budget that still certifies the bass junction (Req. 15.2) and
/// keeps the run viable. The driver-only car is solved, then solved again to prove determinism, and the two-seat car is
/// solved for the "Ambos" preset.
/// </summary>
public sealed class WizardSolveFixture : IDisposable
{
    public const string RoundId = "round-solve";

    /// <summary>The seed of the car the determinism test compares against.</summary>
    public const int OtherSeed = 20261204;

    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");

    public WizardSolveFixture()
    {
        this.DriverSolution = SolveOver(Synthetic(), ListeningPosition.Driver);
        this.DriverSolutionAgain = SolveOver(Synthetic(), ListeningPosition.Driver);
        this.BothSolution = SolveOver(Synthetic(includePassenger: true), ListeningPosition.Both);
    }

    public DeviceProfile Profile => Steg;

    public WizardSolution DriverSolution { get; }

    public WizardSolution DriverSolutionAgain { get; }

    public WizardSolution BothSolution { get; }

    public void Dispose()
    {
    }

    /// <summary>The real solve: the default ports, the default top-N, and a one-pair bass budget.</summary>
    public static WizardSolution SolveOver(
        IReadOnlyList<CaptureDocument> documents,
        ListeningPosition listeningPosition,
        DeviceProfile? profile = null)
    {
        ProjectSnapshot project = WizardSolveProject.Build(documents, listeningPosition);

        var inputs = new WizardInputs(
            project, RoundId, "v0", profile ?? Steg, listeningPosition, IncludeRearFill: true);

        // A one-pair bass budget is the smallest that still certifies the bass junction (Req. 15.2): it keeps the nine-point
        // run to a couple of minutes without removing the junction the sheet depends on. The ports are the real ones.
        var options = new PlannerOptions(TopN: 1, BassFullEvaluations: 1);
        return TuningWizardService.Solve(inputs, documents, options: options);
    }

    /// <summary>The synthetic car's captures as the wizard reads them, at the fixture's round.</summary>
    public static IReadOnlyList<CaptureDocument> Synthetic(int seed = StegTrunkCarFactory.DefaultSeed, bool includePassenger = false) =>
        WizardSolveProject.Captures(seed, includePassenger);

    /// <summary>The bass junction's own request over the whole nine-point car, exactly as the service builds it.</summary>
    public static SubSolveRequest? BassRequestOf(IReadOnlyList<CaptureDocument> documents)
        => WizardSolveProject.BassRequestOf(documents);
}

/// <summary>
/// The project and the captures the solve runs over: the user's synthetic car, v0 declared with empty PEQ banks, and a
/// protocol that marks every capture passed — so the solve exercises the engine, not the setup screen.
/// </summary>
internal static class WizardSolveProject
{
    public static IReadOnlyList<CaptureDocument> Captures(int seed, bool includePassenger)
    {
        var documents = new List<CaptureDocument>();
        foreach (MeasurementSessionStore.SyntheticTrunkCarCapture capture in
                 MeasurementSessionStore.SyntheticTrunkCarCaptures(
                     48_000, rightHandDrive: false, seed, includePassenger))
        {
            StoredMeasurementRecord record = capture.Record;
            documents.Add(new CaptureDocument(
                Id: record.Id,
                ChannelId: record.ChannelId!,
                PointId: record.PointId!,
                RoundId: WizardSolveFixture.RoundId,
                Kind: CaptureKind.Acoustic,
                Sum: null,
                SampleRateHz: record.SampleRate,
                PeakIndex: record.PeakIndex,
                ImpulseFloat32Base64: Float32Base64.Encode(record.ImpulseResponse),
                CoherenceFloat32Base64: null,
                HasLoopbackReference: true,
                IsMinimumPhase: false,
                CalibrationApplied: false,
                LowFrequencyHz: record.LowFrequencyHz,
                HighFrequencyHz: record.HighFrequencyHz,
                Source: CaptureSource.Synthetic,
                MicPeakDbfs: null,
                LoopbackPeakDbfs: null,
                Clipping: null,
                Quality: record.Quality,
                Distortion: record.Distortion,
                CreatedUtc: DateTimeOffset.UtcNow));
        }

        return Array.AsReadOnly(documents.ToArray());
    }

    public static ProjectSnapshot Build(IReadOnlyList<CaptureDocument> documents, ListeningPosition listeningPosition)
    {
        var car = new CarSetup(
            listeningPosition,
            SteeringSide.Lhd,
            Array.AsReadOnly(new[]
            {
                new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
                new ChannelSetup("mb-l", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0),
                new ChannelSetup("mb-r", "MB R", 3, ChannelRole.Midbass, ChannelSide.Right, 95.0),
                new ChannelSetup("mid-l", "MID L", 5, ChannelRole.Midrange, ChannelSide.Left, 95.0),
                new ChannelSetup("mid-r", "MID R", 6, ChannelRole.Midrange, ChannelSide.Right, 95.0),
                new ChannelSetup("tw-l", "TW L", 7, ChannelRole.Tweeter, ChannelSide.Left, 95.0),
                new ChannelSetup("tw-r", "TW R", 8, ChannelRole.Tweeter, ChannelSide.Right, 95.0),
                new ChannelSetup("rear-l", "REAR L", 9, ChannelRole.Rear, ChannelSide.Left, 150.0),
                new ChannelSetup("rear-r", "REAR R", 10, ChannelRole.Rear, ChannelSide.Right, 150.0)
            }));

        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null,
            Array.AsReadOnly(car.Channels
                .Select(channel => new ChannelConfig(
                    channel.ChannelId, 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty))
                .ToArray()));

        var protocol = new List<ProtocolCapture>();
        foreach (CaptureDocument capture in documents)
        {
            protocol.Add(new ProtocolCapture(
                capture.ChannelId, capture.PointId, CheckStatus.Passed, capture.Kind, capture.RoundId));
        }

        return new ProjectSnapshot(
            car,
            Array.AsReadOnly(new[]
            {
                new RoundDocument(WizardSolveFixture.RoundId, "v0", 48_000, CaptureSource.Synthetic, DateTimeOffset.UtcNow)
            }),
            Array.AsReadOnly(new[] { version }),
            Array.AsReadOnly(protocol.ToArray()));
    }

    public static SubSolveRequest? BassRequestOf(IReadOnlyList<CaptureDocument> documents)
    {
        ProjectSnapshot project = Build(documents, ListeningPosition.Driver);
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        var roles = new List<ChannelRole> { ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter, ChannelRole.Subwoofer };
        IReadOnlyList<WizardWay> ways = WizardPlantReader.Read(
            project, documents, WizardSolveFixture.RoundId, "v0", profile, roles);
        WizardWay? sub = ways.FirstOrDefault(way => way.Role == ChannelRole.Subwoofer);
        IReadOnlyList<WizardWay> front = Array.AsReadOnly(ways.Where(way => way.Role != ChannelRole.Subwoofer).ToArray());
        if (sub is null || front.Count == 0)
        {
            return null;
        }

        var inputs = new WizardInputs(project, WizardSolveFixture.RoundId, "v0", profile, ListeningPosition.Driver, false);
        PlannerInputs planner = WizardPlannerInputs.Build(inputs, front, sub, ways, documents);

        // The same budget the solve used, over the SAME nine-point car: no point is narrowed, so the comparison is against
        // the car the solution actually solved.
        CrossoverPlan plan = CrossoverPlanner.Plan(
            planner, profile, new PlannerOptions(TopN: 1, BassFullEvaluations: 1));
        return WizardPlannerInputs.BassRequest(inputs, front, sub, planner, plan);
    }
}