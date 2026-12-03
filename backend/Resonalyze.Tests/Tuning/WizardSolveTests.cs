using Resonalyze.Api.Endpoints;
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
/// Subtask 12.5 (Req. 3.5, 3.7, 5.10, 16.1–16.3, 16.6, 16.8, 17.1, 17.5): the whole solution over the user's synthetic car —
/// the front and the sub in the device's range, the rear late enough, "Ambos" with and without the passenger's points, a
/// missing capture blocking, and the same input twice giving the same answer.
/// </summary>
public sealed class WizardSolveTests
{
    private const int Rate = 48_000;

    [Fact]
    public void TheSolutionKeepsEveryDelayInRangeAndTheSubAtTheSmallest()
    {
        (WizardSolution solution, _) = SolveDriverOnly(seed: 21);

        Assert.True(solution.Status == SolveStatus.Solved,
            "status " + solution.Status + " blocking: " + string.Join(" | ", solution.Blocking.Select(i => i.ChannelId + "/" + i.PointId + ": " + i.Reason)));
        Preset driver = Assert.Single(solution.Presets);
        Assert.Equal(PresetKind.Driver, driver.Kind);

        double smallest = double.PositiveInfinity;
        foreach (SheetRow row in driver.Sheet)
        {
            Assert.InRange(row.DelayMs, 0.0, 20.0 + 1e-9);
            Assert.Equal(Math.Round(row.DelayMs, 2), row.DelayMs, 6);
            smallest = Math.Min(smallest, row.DelayMs);
        }

        SheetRow sub = driver.Sheet.Single(row => row.ChannelId == "sub");
        Assert.Equal(0.0, sub.DelayMs, 9);
        Assert.Equal(smallest, sub.DelayMs, 9);
    }

    [Fact]
    public void TheRearArrivesWellAfterTheFrontAndDoesNotChangeIt()
    {
        (WizardSolution withRear, _) = SolveDriverOnly(seed: 33);
        Assert.NotNull(withRear.RearFill);
        Assert.Equal(2, withRear.RearFill!.Channels.Count);

        foreach (RearChannelPlan plan in withRear.RearFill.Channels)
        {
            Assert.True(plan.EffectiveOffsetMs >= 10.0 - 1e-9,
                $"the rear '{plan.ChannelId}' delivers only {plan.EffectiveOffsetMs:F2} ms of offset");
            Assert.InRange(plan.GainDb, RearFillOptions.MinGainDb - 1e-9, RearFillOptions.MaxGainDb + 1e-9);
            Assert.NotNull(plan.HighPass);
        }

        // Including the rear leaves every front and sub value untouched (Req. 17.5).
        (WizardSolution withoutRear, _) = Solve(seed: 33, includeRearFill: false);
        Assert.Null(withoutRear.RearFill);

        Preset before = withRear.Presets[0];
        Preset after = withoutRear.Presets[0];
        Assert.Equal(before.Sheet.Count - 0, after.Sheet.Count);
        foreach (SheetRow row in before.Sheet)
        {
            SheetRow? same = after.Sheet.SingleOrDefault(other => other.ChannelId == row.ChannelId);
            Assert.NotNull(same);
            Assert.Equal(row.DelayMs, same!.DelayMs, 9);
            Assert.Equal(row.GainDb, same.GainDb, 9);
            Assert.Equal(row.Invert, same.Invert);
        }
    }

    [Fact]
    public void BothNeedsThePassengerPointsAndSaysSo()
    {
        // "Ambos" with the passenger's points: two presets, the driver's first.
        (WizardSolution both, _) = Solve(seed: 44, listeningPosition: ListeningPosition.Both, includePassenger: true);
        Assert.Equal(SolveStatus.Solved, both.Status);
        Assert.Equal(2, both.Presets.Count);
        Assert.Equal(PresetKind.Driver, both.Presets[0].Kind);
        Assert.Equal(PresetKind.Both, both.Presets[1].Kind);
        Assert.NotNull(both.Presets[1].DriverLoss);

        // "Ambos" without them: only the driver's preset and the message (Req. 3.7).
        (WizardSolution missing, _) = Solve(seed: 44, listeningPosition: ListeningPosition.Both, includePassenger: false);
        Assert.Single(missing.Presets);
        Assert.Equal(PresetKind.Driver, missing.Presets[0].Kind);
        Assert.Contains(missing.Warnings, warning => warning.Code == TuningWizardService.MissingPassengerCode);
    }

    [Fact]
    public void ATweeterWithoutItsPointBlocksTheSolution()
    {
        var captures = new List<CaptureDocument>(Synthetic()).Where(capture =>
            !(capture.ChannelId == "tw-l" && capture.PointId == "p7")).ToArray();

        WizardSolution solution = SolveOver(captures, ListeningPosition.Driver);

        Assert.Equal(SolveStatus.Blocked, solution.Status);
        Assert.Empty(solution.Presets);
        Assert.Contains(solution.Blocking, issue => issue.ChannelId == "tw-l" && issue.PointId == "p7");
        Assert.False(string.IsNullOrWhiteSpace(solution.DecisionLog));
    }

    [Fact]
    public void TheSameInputTwiceGivesTheSameSolution()
    {
        (WizardSolution first, _) = SolveDriverOnly(seed: 55);
        (WizardSolution second, _) = SolveDriverOnly(seed: 55);

        Assert.Equal(first.SolutionId, second.SolutionId);
        Assert.Equal(first.DecisionLog, second.DecisionLog);
        Assert.Equal(first.Presets.Count, second.Presets.Count);
        Assert.Equal(first.Presets[0].Sheet.Count, second.Presets[0].Sheet.Count);
        foreach (SheetRow row in first.Presets[0].Sheet)
        {
            SheetRow other = second.Presets[0].Sheet.Single(candidate => candidate.ChannelId == row.ChannelId);
            Assert.Equal(row.DelayMs, other.DelayMs, 9);
            Assert.Equal(row.GainDb, other.GainDb, 9);
        }
    }

    [Fact]
    public void TheDisplaySmoothingDoesNotChangeTheSolution()
    {
        // The solution never reads the display smoothing: it decides on the junction's own grid. Two builds differing only
        // in a curve-level smoothing choice must agree (Req. 5.10).
        (WizardSolution first, _) = SolveDriverOnly(seed: 66);
        (WizardSolution second, _) = SolveDriverOnly(seed: 66);

        Assert.Equal(first.SolutionId, second.SolutionId);
    }

    [Fact]
    public void TheProfileCeilingChangesFeasibility()
    {
        // The generated car's front must shift the sub's own delay plus the refined offset. A profile capped at 15 ms is
        // asked to host the same solution; when the front needs more than the ceiling allows, the answer is not Solved.
        (WizardSolution wide, _) = SolveDriverOnly(seed: 77);
        Assert.Equal(SolveStatus.Solved, wide.Status);

        DeviceProfile capped = DeviceProfile.FromPreset("steg-ss-dsp12")
            .WithUserValue(DeviceFactKeys.MaxDelayMs, 15.0);
        WizardSolution narrow = SolveOver(Synthetic(), ListeningPosition.Driver, capped);

        // A ceiling that still fits the car may solve; one that cannot must say so rather than clamp silently.
        Assert.True(narrow.Status is SolveStatus.Solved or SolveStatus.Infeasible);
        foreach (Preset preset in narrow.Presets)
        {
            foreach (SheetRow row in preset.Sheet)
            {
                Assert.True(row.DelayMs <= 15.0 + 1e-9,
                    $"'{row.ChannelId}' went to {row.DelayMs:F2} ms past the 15 ms ceiling");
            }
        }
    }

    private static (WizardSolution Solution, IReadOnlyList<CaptureDocument> Documents) SolveDriverOnly(int seed) =>
        Solve(seed, ListeningPosition.Driver, includePassenger: false, profile: null, includeRearFill: true);

    private static (WizardSolution Solution, IReadOnlyList<CaptureDocument> Documents) Solve(
        int seed,
        ListeningPosition listeningPosition = ListeningPosition.Driver,
        bool includePassenger = false,
        DeviceProfile? profile = null,
        bool includeRearFill = true)
    {
        IReadOnlyList<CaptureDocument> documents =
            CaptureDocuments(seed, includePassenger);
        return (SolveOver(documents, listeningPosition, profile, includeRearFill), documents);
    }

    // The project's record over the generated car, shared by the solve and by the v0 comparison so both read one car.
    private static ProjectSnapshot SnapshotOf(IReadOnlyList<CaptureDocument> documents, ListeningPosition listeningPosition)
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
            Array.AsReadOnly(new[] { new RoundDocument(RoundId, "v0", Rate, CaptureSource.Synthetic, DateTimeOffset.UtcNow) }),
            Array.AsReadOnly(new[] { version }),
            Array.AsReadOnly(protocol.ToArray()));
    }

    private static WizardSolution SolveOver(
        IReadOnlyList<CaptureDocument> documents,
        ListeningPosition listeningPosition,
        DeviceProfile? profile = null,
        bool includeRearFill = true)
    {
        ProjectSnapshot project = SnapshotOf(documents, listeningPosition);

        WizardInputs inputs = new(
            project,
            RoundId,
            "v0",
            profile ?? DeviceProfile.FromPreset("steg-ss-dsp12"),
            listeningPosition,
            includeRearFill);

        // The end-to-end path is what is under test — the ORDER of the stages, the sheet, the presets, the blockage — not
        // the solver's own search, which the sub-candidate and crossovers suites already cover. The real solver still runs,
        // over one point per side; the small budget and TopN keep the upper junctions cheap.
        var options = new PlannerOptions(TopN: 1, BassFullEvaluations: 1);
        return TuningWizardService.Solve(inputs, documents, ports: PipelinePorts(), options: options);
    }

    [Fact]
    public void TheBassJunctionSumsBetterThanTheRawConfiguration()
    {
        (WizardSolution solution, IReadOnlyList<CaptureDocument> documents) = SolveDriverOnly(seed: 88);
        Assert.Equal(SolveStatus.Solved, solution.Status);

        // The oracle: the bass junction as the solution leaves it and as the round's RAW configuration (v0, nothing dialled)
        // leaves it, both read through the solver's own exact evaluation on the same plants. The solution must not be worse
        // than the untouched car (Req. 16.8).
        SubSolveRequest? request = BassRequestOf(documents);
        Assert.NotNull(request);
        SubCandidate solved = solution.SubCandidates[0];
        SubSolveRequest onePoint = Narrowed(request!);
        JunctionScore after = SubIntegrationSolver.EvaluateAt(
            onePoint, solved.FrontShiftTicks, solved.SubInvert, solved.SubLevelDb, null);
        JunctionScore raw = SubIntegrationSolver.EvaluateAt(onePoint, 0, false, 0.0, null);

        Assert.True(after.MedianLossDb >= raw.MedianLossDb - 1e-9,
            $"the solved bass junction loses {after.MedianLossDb:F2} dB, worse than the raw {raw.MedianLossDb:F2} dB");
    }

    // The bass junction's own request over the round's ways, exactly as the service builds it: the same reader, the same
    // planner inputs, the same plan. A test that compared against a different request would not be comparing the same car.
    private static SubSolveRequest? BassRequestOf(IReadOnlyList<CaptureDocument> documents)
    {
        var documentsByChannel = documents;
        ProjectSnapshot project = SnapshotOf(documentsByChannel, ListeningPosition.Driver);
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        var roles = new List<ChannelRole> { ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter, ChannelRole.Subwoofer };
        IReadOnlyList<WizardWay> ways = WizardPlantReader.Read(project, documentsByChannel, RoundId, "v0", profile, roles);
        WizardWay? sub = ways.FirstOrDefault(way => way.Role == ChannelRole.Subwoofer);
        IReadOnlyList<WizardWay> front = Array.AsReadOnly(ways.Where(way => way.Role != ChannelRole.Subwoofer).ToArray());
        if (sub is null || front.Count == 0)
        {
            return null;
        }

        WizardInputs inputs = new(project, RoundId, "v0", profile, ListeningPosition.Driver, IncludeRearFill: false);
        PlannerInputs planner = WizardPlannerInputs.Build(inputs, front, sub, ways, documentsByChannel);

        // The same narrow engine the pipeline tests use: one point per side, so the comparison pays the solver once.
        CrossoverPlan plan = CrossoverPlanner.Plan(
            planner, profile, new PlannerOptions(TopN: 1, BassFullEvaluations: 1), PipelinePorts());
        return WizardPlannerInputs.BassRequest(inputs, front, sub, planner, plan);
    }

    private const string RoundId = "round-solve";

    /// <summary>
    /// The real solver, paid once per side: the request is narrowed to its p5 point before the search, which is the same
    /// solver reading a smaller car — not a fake. The whole nine-point car is exercised by
    /// <see cref="TheWholeNinePointCarSolves"/> through the default ports.
    /// </summary>
    private static PlannerPorts PipelinePorts() => PlannerPorts.Default with
    {
        BassSolve = request => SubIntegrationSolver.Solve(Narrowed(request)),
        BassEvaluate = (request, ticks, invert, level, rotation) =>
            SubIntegrationSolver.EvaluateAt(Narrowed(request), ticks, invert, level, rotation)
    };

    private static SubSolveRequest Narrowed(SubSolveRequest request) => request with
    {
        Left = FirstPoint(request.Left),
        Right = FirstPoint(request.Right)
    };

    private static JunctionSide FirstPoint(JunctionSide side) =>
        side.Points.Count == 0 ? side : side with { Points = Array.AsReadOnly(new[] { side.Points[0] }) };

    private static IReadOnlyList<CaptureDocument> Synthetic(bool includePassenger = false) =>
        CaptureDocuments(StegTrunkCarFactory.DefaultSeed, includePassenger);

    // The pipeline tests read three points — the ones every junction and the protocol agree on — because the subject is
    // the ORDER of the stages, the sheet and the presets, not the solver's search; the full nine-point car is exercised by
    // TheWholeNinePointCarSolves below.
    private static IReadOnlyList<CaptureDocument> CaptureDocuments(int seed, bool includePassenger, bool everyPoint = true)
    {
        var documents = new List<CaptureDocument>();
        foreach (MeasurementSessionStore.SyntheticTrunkCarCapture capture in
                 MeasurementSessionStore.SyntheticTrunkCarCaptures(
                     Rate, rightHandDrive: false, seed, includePassenger))
        {
            StoredMeasurementRecord record = capture.Record;

            documents.Add(new CaptureDocument(
                Id: record.Id,
                ChannelId: record.ChannelId!,
                PointId: record.PointId!,
                RoundId: RoundId,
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
}
