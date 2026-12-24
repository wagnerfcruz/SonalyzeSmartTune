using System.Numerics;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Refinement;
using Resonalyze.Tuning.Synthetic;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests for Wave 1 of the acoustic engine audit:
/// M01 (driver Fs protection enforced during bass shortlist refinement and evaluation),
/// M18 (L/R offset projection respects both 0 and MaxDelayTicks),
/// M02 (consistent acoustic-plant timing reference across spectra, arrivals, seed, and sub triangulation),
/// M04 (refinement bass solve preserves round capture ConfigVersion for de-embedding).
/// </summary>
public sealed class AcousticAuditWave1Tests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // M01 — Driver protection enforced in bass refinement and evaluation
    // =========================================================================

    [Fact]
    public void M01_BassRefinementAndEvaluationNeverAdmitHighPassBelowFsFloor()
    {
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        SubSolveRequest synthetic = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2, midDelayMs: 0.0, subDelayMs: 0.0);

        const double midbassFsHz = 40.0; // LR24 floor = 2 * 40 = 80 Hz; 80 / 2^(1/12) = 75.51 Hz -> 76 Hz must be blocked
        var evaluatedHighPasses = new List<FilterSetting>();

        PlannerPorts spyPorts = PlannerPorts.Default with
        {
            BassSolve = req =>
            {
                if (req.Filters.MidbassHighPass is { } hp)
                {
                    evaluatedHighPasses.Add(hp);
                }

                return SubIntegrationSolver.Solve(req);
            }
        };

        var inputs = new PlannerInputs(
            BassLeft: synthetic.Left,
            BassRight: synthetic.Right,
            SubChannelIds: new[] { "sub" },
            MidbassChannelIds: new[] { "mb-l", "mb-r" },
            FsHzByChannel: new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["mb-l"] = midbassFsHz,
                ["mb-r"] = midbassFsHz
            });

        var options = new PlannerOptions(
            TopN: 3,
            ShortlistPerBand: 4,
            BassFullEvaluations: 12,
            RefineShortlist: true);

        CrossoverPlan plan = CrossoverPlanner.Plan(inputs, profile, options, spyPorts);

        Assert.NotEmpty(evaluatedHighPasses);
        Assert.All(evaluatedHighPasses, hp =>
            Assert.True(
                DriverProtection.IsSafeHighPass(hp, midbassFsHz),
                $"High-pass {hp.Family} {hp.SlopeDbPerOctave} dB/oct @ {hp.FrequencyHz} Hz violates Fs={midbassFsHz} Hz floor."));

        JunctionCandidates bass = Assert.Single(plan.Junctions, j => j.Junction == CrossoverPlanner.SubMidbass);
        Assert.All(bass.Top, c =>
            Assert.True(
                DriverProtection.IsSafeHighPass(c.UpperHighPass, midbassFsHz),
                $"Published candidate HPF {c.UpperHighPass.FrequencyHz} Hz violates Fs={midbassFsHz} Hz floor."));
    }

    // =========================================================================
    // M18 — AlignSides respects MaxDelayTicks and preserves exact L-R offset
    // =========================================================================

    [Fact]
    public void M18_AlignSidesNearCeilingSubtractsOppositeSideInsteadOfExceedingMaxDelayTicks()
    {
        DeviceGrid grid = DeviceProfile.FromPreset("steg-ss-dsp12").Grid;
        double maxMs = grid.MaxDelayMs; // 20.0 ms (2000 ticks at 0.01 ms)
        var left = new JunctionSide(Array.Empty<JunctionPoint>(), SideDelayMs: maxMs);
        var right = new JunctionSide(Array.Empty<JunctionPoint>(), SideDelayMs: maxMs);

        // Target L - R = +1.0 ms (+100 ticks): cannot add to L (already at 20.0 ms), must subtract from R -> (20.0, 19.0).
        int targetTicks = grid.ToDelayTicks(1.0);
        var offset = new RoleOffset(ChannelRole.Midbass, targetTicks, grid.DelayMs(targetTicks));

        (JunctionSide alignedLeft, JunctionSide alignedRight) =
            CrossoverPlanner.AlignSidesForTest(left, right, offset, grid);

        int lTicks = grid.ToDelayTicks(alignedLeft.SideDelayMs);
        int rTicks = grid.ToDelayTicks(alignedRight.SideDelayMs);
        Assert.InRange(lTicks, 0, grid.MaxDelayTicks);
        Assert.InRange(rTicks, 0, grid.MaxDelayTicks);
        Assert.Equal(targetTicks, lTicks - rTicks);
        Assert.Equal(grid.MaxDelayTicks, lTicks);
        Assert.Equal(grid.MaxDelayTicks - targetTicks, rTicks);
    }

    [Fact]
    public void M18_AlignSidesNegativeOffsetNearCeilingAndFeasibleSegmentProjectionStayInBounds()
    {
        DeviceGrid grid = DeviceProfile.FromPreset("steg-ss-dsp12").Grid;
        double maxMs = grid.MaxDelayMs;

        // Negative target L - R = -1.0 ms at (max, max) -> must produce (max - 1.0, max).
        var leftAtMax = new JunctionSide(Array.Empty<JunctionPoint>(), SideDelayMs: maxMs);
        var rightAtMax = new JunctionSide(Array.Empty<JunctionPoint>(), SideDelayMs: maxMs);
        int negTarget = -grid.ToDelayTicks(1.0);
        var negOffset = new RoleOffset(ChannelRole.Midbass, negTarget, grid.DelayMs(negTarget));

        (JunctionSide alNeg, JunctionSide arNeg) =
            CrossoverPlanner.AlignSidesForTest(leftAtMax, rightAtMax, negOffset, grid);
        Assert.InRange(grid.ToDelayTicks(alNeg.SideDelayMs), 0, grid.MaxDelayTicks);
        Assert.InRange(grid.ToDelayTicks(arNeg.SideDelayMs), 0, grid.MaxDelayTicks);
        Assert.Equal(negTarget, grid.ToDelayTicks(alNeg.SideDelayMs) - grid.ToDelayTicks(arNeg.SideDelayMs));

        // Split projection: L=19.5 ms, R=0.5 ms, target = +20.0 ms (MaxDelayTicks) -> must project to (20.0, 0.0).
        var splitLeft = new JunctionSide(Array.Empty<JunctionPoint>(), SideDelayMs: maxMs - 0.5);
        var splitRight = new JunctionSide(Array.Empty<JunctionPoint>(), SideDelayMs: 0.5);
        var fullRangeOffset = new RoleOffset(ChannelRole.Midbass, grid.MaxDelayTicks, maxMs);

        (JunctionSide alSplit, JunctionSide arSplit) =
            CrossoverPlanner.AlignSidesForTest(splitLeft, splitRight, fullRangeOffset, grid);
        Assert.Equal(grid.MaxDelayTicks, grid.ToDelayTicks(alSplit.SideDelayMs));
        Assert.Equal(0, grid.ToDelayTicks(arSplit.SideDelayMs));

        // Infeasible target (|targetTicks| > MaxDelayTicks) leaves sides untouched.
        var infeasible = new RoleOffset(ChannelRole.Midbass, grid.MaxDelayTicks + 10, maxMs + 0.1);
        (JunctionSide alInf, JunctionSide arInf) =
            CrossoverPlanner.AlignSidesForTest(splitLeft, splitRight, infeasible, grid);
        Assert.Equal(splitLeft.SideDelayMs, alInf.SideDelayMs);
        Assert.Equal(splitRight.SideDelayMs, arInf.SideDelayMs);
    }

    // =========================================================================
    // M02 — Absolute timing reference consistent with residual.DelayMs
    // =========================================================================

    [Fact]
    public void M02_WizardPlantReaderRemovesResidualDelayFromArrivalsAndMatchesUndelayedCapture()
    {
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        const int rate = 48_000;
        const double acousticMs = 3.0;
        const double residualDelayMs = 2.0;

        // Baseline: acoustic plant at 3.0 ms captured with 0 ms DSP delay.
        (ProjectSnapshot flatProj, CaptureDocument[] flatDocs) =
            SingleMidbassProject(rate, peakMs: acousticMs, declaredDelayMs: 0.0);
        // Delayed: same acoustic plant at 3.0 ms captured with +2.0 ms DSP delay (impulse peak at 5.0 ms).
        (ProjectSnapshot delayedProj, CaptureDocument[] delayedDocs) =
            SingleMidbassProject(rate, peakMs: acousticMs + residualDelayMs, declaredDelayMs: residualDelayMs);

        WizardWay flatWay = Assert.Single(WizardPlantReader.Read(
            flatProj, flatDocs, "r0", "v0", profile, new[] { ChannelRole.Midbass }));
        WizardWay delayedWay = Assert.Single(WizardPlantReader.Read(
            delayedProj, delayedDocs, "r0", "v0", profile, new[] { ChannelRole.Midbass }));

        WizardMeasurement flatM = flatWay.Measurements["p5"];
        WizardMeasurement delayedM = delayedWay.Measurements["p5"];

        Assert.Equal(0.0, flatM.ResidualDelayMs, 9);
        Assert.Equal(residualDelayMs, delayedM.ResidualDelayMs, 9);
        Assert.InRange(Math.Abs(delayedM.ArrivalMs - flatM.ArrivalMs), 0.0, 0.05);
        Assert.InRange(Math.Abs(delayedM.OffsetArrivalMs - flatM.OffsetArrivalMs), 0.0, 0.05);

        // Complex spectra must also agree in phase after de-embedding.
        PointSpectrum sFlat = flatM.Spectra[JunctionClass.Bass];
        PointSpectrum sDelayed = delayedM.Spectra[JunctionClass.Bass];
        int midIdx = sFlat.Count / 2;
        Complex ratio = sDelayed.Values[midIdx]!.Value / sFlat.Values[midIdx]!.Value;
        Assert.InRange(Math.Abs(ratio.Phase), 0.0, 0.05);
    }

    // =========================================================================
    // M04 — Refinement SolveBass preserves round ConfigVersion for de-embedding
    // =========================================================================

    [Fact]
    public void M04_RefinementRetimeDeembedsRoundV1CaptureVersionInsteadOfTransparent()
    {
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        const int rate = 48_000;

        // Build a synthetic car with round "r1" bound to "v1" (NOT "v0") where sub was captured with +2.0 ms DSP delay.
        // Acoustic plants: sub at 4.0 ms, mb-l & mb-r at 2.0 ms (so acoustic sub is 2.0 ms behind midbasses).
        // Under v1 (sub DelayMs = 2.0 ms), captured sub impulse peaks at 6.0 ms; de-embedding v1 recovers 4.0 ms.
        // If M04 bug were present (overwriting ConfigVersions with only "v0"), ConfigVersionOfRound("r1") would be null
        // -> DeclaredChain.Transparent -> sub would appear at 6.0 ms instead of 4.0 ms, shifting retimed front delay by +2.0 ms!
        (RefinementCandidateContext ctxV1, ChannelConfig[] baseV1, IReadOnlyList<ChannelPlant> plantsV1) =
            BuildRefinementScenario(profile, rate, roundVersionId: "v1", subCaptureDelayMs: 2.0, subAcousticMs: 4.0, mbAcousticMs: 2.0);
        (RefinementCandidateContext ctxFlat, ChannelConfig[] baseFlat, IReadOnlyList<ChannelPlant> plantsFlat) =
            BuildRefinementScenario(profile, rate, roundVersionId: "v0", subCaptureDelayMs: 0.0, subAcousticMs: 4.0, mbAcousticMs: 2.0);

        IReadOnlyList<ChannelConfig>? retimedV1 = RefinementCandidateBuilder.Retime(baseV1, plantsV1, ctxV1);
        IReadOnlyList<ChannelConfig>? retimedFlat = RefinementCandidateBuilder.Retime(baseFlat, plantsFlat, ctxFlat);

        Assert.NotNull(retimedV1);
        Assert.NotNull(retimedFlat);

        double mbDelayV1 = retimedV1!.Single(c => c.ChannelId == "mb-l").DelayMs;
        double mbDelayFlat = retimedFlat!.Single(c => c.ChannelId == "mb-l").DelayMs;
        Assert.InRange(Math.Abs(mbDelayV1 - mbDelayFlat), 0.0, 0.25);
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static (ProjectSnapshot Project, CaptureDocument[] Docs) SingleMidbassProject(
        int rate, double peakMs, double declaredDelayMs)
    {
        var car = new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[] { new ChannelSetup("mb-l", "MB L", 1, ChannelRole.Midbass, ChannelSide.Left, 95.0) });

        var v0 = new ConfigVersion("v0", 0, ConfigKind.Manual, Now, null, null, new[]
        {
            new ChannelConfig("mb-l", declaredDelayMs, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        });

        var round = new RoundDocument("r0", "v0", rate, CaptureSource.Synthetic, Now);
        CaptureDocument cap = MakeImpulseCapture("c-mb-l-p5", "mb-l", "p5", "r0", rate, peakMs);
        var project = new ProjectSnapshot(
            car,
            new[] { round },
            new[] { v0 },
            new[] { new ProtocolCapture(cap.ChannelId, cap.PointId, CheckStatus.Passed, cap.Kind, cap.RoundId) });
        return (project, new[] { cap });
    }

    private static (RefinementCandidateContext Context, ChannelConfig[] BaseChannels, IReadOnlyList<ChannelPlant> Plants)
        BuildRefinementScenario(
            DeviceProfile profile, int rate, string roundVersionId,
            double subCaptureDelayMs, double subAcousticMs, double mbAcousticMs)
    {
        var car = new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
                new ChannelSetup("mb-l", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0),
                new ChannelSetup("mb-r", "MB R", 3, ChannelRole.Midbass, ChannelSide.Right, 130.0)
            });

        var subLp = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0);
        var mbHp = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0);

        ChannelConfig[] captureChannels =
        {
            new("sub", subCaptureDelayMs, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mb-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mb-r", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };

        ChannelConfig[] baseChannels =
        {
            new("sub", 0.0, false, 0.0, null, subLp, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mb-l", 0.0, false, 0.0, mbHp, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mb-r", 0.0, false, 0.0, mbHp, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };

        var captureVersion = new ConfigVersion(roundVersionId, 1, ConfigKind.Manual, Now, null, null, captureChannels);
        var versions = new List<ConfigVersion>();
        if (!string.Equals(roundVersionId, "v0", StringComparison.Ordinal))
        {
            versions.Add(new ConfigVersion("v0", 0, ConfigKind.Raw, Now.AddMinutes(-10), null, null, baseChannels));
        }
        versions.Add(captureVersion);

        string roundId = string.Equals(roundVersionId, "v1", StringComparison.Ordinal) ? "r1" : "r0";
        var round = new RoundDocument(roundId, roundVersionId, rate, CaptureSource.Synthetic, Now);

        CaptureDocument[] docs =
        {
            MakeImpulseCapture("c-sub-p5", "sub", "p5", roundId, rate, subAcousticMs + subCaptureDelayMs),
            MakeImpulseCapture("c-mbl-p5", "mb-l", "p5", roundId, rate, mbAcousticMs),
            MakeImpulseCapture("c-mbr-p5", "mb-r", "p5", roundId, rate, mbAcousticMs)
        };

        var project = new ProjectSnapshot(
            car,
            new[] { round },
            Array.AsReadOnly(versions.ToArray()),
            docs.Select(d => new ProtocolCapture(d.ChannelId, d.PointId, CheckStatus.Passed, d.Kind, d.RoundId)).ToArray());

        var baseRev = RefinementRevision.Base(captureVersion);
        var ctx = new RefinementCandidateContext(
            Profile: profile,
            Car: car,
            Envelope: null,
            Target: null,
            Capabilities: ProductEqCapabilities.FromProfile(profile),
            PointId: "p5",
            BaseRevision: baseRev,
            TargetDb: null)
        {
            Project = project,
            Captures = docs,
            RoundId = roundId
        };

        return (ctx, baseChannels, Array.Empty<ChannelPlant>());
    }

    private static CaptureDocument MakeImpulseCapture(
        string id, string channelId, string pointId, string roundId, int rate, double peakMs)
    {
        int length = 8192;
        var samples = new double[length];
        int peakIdx = (int)Math.Round(peakMs * rate / 1000.0);
        samples[peakIdx] = 1.0;

        var bytes = new byte[length * sizeof(float)];
        for (int i = 0; i < length; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(i * sizeof(float), sizeof(float)), (float)samples[i]);
        }

        return new CaptureDocument(
            Id: id,
            ChannelId: channelId,
            PointId: pointId,
            RoundId: roundId,
            Kind: CaptureKind.Acoustic,
            Sum: null,
            SampleRateHz: rate,
            PeakIndex: peakIdx,
            ImpulseFloat32Base64: Convert.ToBase64String(bytes),
            CoherenceFloat32Base64: null,
            HasLoopbackReference: true,
            IsMinimumPhase: false,
            CalibrationApplied: true,
            LowFrequencyHz: 20.0,
            HighFrequencyHz: 20_000.0,
            Source: CaptureSource.Synthetic,
            MicPeakDbfs: -12.0,
            LoopbackPeakDbfs: -12.0,
            Clipping: false,
            Quality: new QualityVerdict(CheckStatus.Passed, Array.Empty<QualityCheck>()),
            Distortion: null,
            CreatedUtc: Now);
    }
}
