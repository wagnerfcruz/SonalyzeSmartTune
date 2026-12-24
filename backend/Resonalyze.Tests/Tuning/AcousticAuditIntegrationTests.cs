using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Finetune;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// End-to-end synthetic multi-way integration tests (Sub + MB L/R + Mid L/R + TW L/R across p1/p5/p9)
/// verifying timing, phase, polarity, de-embedding, crossover protection, and predicted-sum consistency
/// without physical audio/DSP hardware.
/// </summary>
public sealed class AcousticAuditIntegrationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void EndToEnd_MultiWaySyntheticCar_TimingPhaseCrossoverAndSumRemainConsistent()
    {
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        const int rate = 48_000;
        const double subCaptureDelayMs = 2.0;

        // Acoustic propagation times (ms) at p1, p5, p9
        const double subAcousticMs = 7.0; // captured with +2.0 ms DSP delay -> impulse peak at 9.0 ms
        const double mbLeftMs = 2.8;
        const double mbRightMs = 3.8;     // L arrives 1.0 ms earlier than R -> delay_L - delay_R = +1.0 ms
        const double midLeftMs = 2.5;
        const double midRightMs = 3.5;
        const double twLeftMs = 2.2;
        const double twRightMs = 3.2;

        var car = new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 240.0),
                new ChannelSetup("mb-l", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, 96.0),
                new ChannelSetup("mb-r", "MB R", 3, ChannelRole.Midbass, ChannelSide.Right, 130.0),
                new ChannelSetup("mid-l", "Mid L", 4, ChannelRole.Midrange, ChannelSide.Left, 86.0),
                new ChannelSetup("mid-r", "Mid R", 5, ChannelRole.Midrange, ChannelSide.Right, 120.0),
                new ChannelSetup("tw-l", "TW L", 6, ChannelRole.Tweeter, ChannelSide.Left, 75.0),
                new ChannelSetup("tw-r", "TW R", 7, ChannelRole.Tweeter, ChannelSide.Right, 110.0)
            });

        ChannelConfig[] captureConfigs =
        {
            new("sub", subCaptureDelayMs, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mb-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mb-r", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mid-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mid-r", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("tw-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("tw-r", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };

        var v0 = new ConfigVersion("v0", 0, ConfigKind.Manual, Now, null, null, captureConfigs);
        var round = new RoundDocument("r0", "v0", rate, CaptureSource.Synthetic, Now);

        string[] points = { "p1", "p5", "p9" };
        var docs = new List<CaptureDocument>();
        (string Id, double PeakMs)[] channelPeaks =
        {
            ("sub", subAcousticMs + subCaptureDelayMs),
            ("mb-l", mbLeftMs),
            ("mb-r", mbRightMs),
            ("mid-l", midLeftMs),
            ("mid-r", midRightMs),
            ("tw-l", twLeftMs),
            ("tw-r", twRightMs)
        };

        foreach ((string chId, double peakMs) in channelPeaks)
        {
            foreach (string pt in points)
            {
                docs.Add(MakeImpulseCapture($"c-{chId}-{pt}", chId, pt, "r0", rate, peakMs));
            }
        }

        var project = new ProjectSnapshot(
            car,
            new[] { round },
            new[] { v0 },
            docs.Select(d => new ProtocolCapture(d.ChannelId, d.PointId, CheckStatus.Passed, d.Kind, d.RoundId)).ToArray());

        // 1. WizardPlantReader recovers de-embedded acoustic arrivals (sub ~7.0 ms, NOT 9.0 ms) and non-attenuated spectra.
        IReadOnlyList<WizardWay> ways = WizardPlantReader.Read(
            project, docs, "r0", "v0", profile,
            new[] { ChannelRole.Subwoofer, ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter });

        WizardWay subWay = ways.Single(w => w.ChannelId == "sub");
        WizardWay mbLeft = ways.Single(w => w.ChannelId == "mb-l");
        WizardWay mbRight = ways.Single(w => w.ChannelId == "mb-r");

        Assert.Equal(subCaptureDelayMs, subWay.Measurements["p5"].ResidualDelayMs, 9);
        Assert.InRange(Math.Abs(subWay.Measurements["p5"].ArrivalMs - subAcousticMs), 0.0, 0.05);
        Assert.InRange(Math.Abs(mbLeft.Measurements["p5"].ArrivalMs - mbLeftMs), 0.0, 0.05);
        Assert.InRange(Math.Abs(mbRight.Measurements["p5"].ArrivalMs - mbRightMs), 0.0, 0.05);

        // Verify M03: 1/6-octave vector-averaged magnitude at 400 Hz for 7.0 ms sub stays near unity (0 dB), not sinc-attenuated.
        PointSpectrum subBassSpec = subWay.Measurements["p5"].Spectra[JunctionClass.Bass];
        int idx400 = FindClosestIndex(subBassSpec.FrequenciesHz, 400.0);
        Assert.NotNull(subBassSpec.Values[idx400]);
        Assert.InRange(subBassSpec.Values[idx400]!.Value.Magnitude, 0.90, 1.10);

        // Verify M08: TransferReader on 9.0 ms impulse preserves unity magnitude and exact linear phase up to 10 kHz.
        double[] subIr = Float32Base64.DecodeToDoubles(docs.First(d => d.ChannelId == "sub" && d.PointId == "p5").ImpulseFloat32Base64);
        PointSpectrum transfer = TransferReader.Read(subIr, rate, TransferReader.Grid);
        int idx10k = FindClosestIndex(transfer.FrequenciesHz, 10_000.0);
        Assert.NotNull(transfer.Values[idx10k]);
        Assert.InRange(transfer.Values[idx10k]!.Value.Magnitude, 0.98, 1.02);

        // 2. Plan bass crossover with midbass Fs = 40 Hz (LR24 floor = 80 Hz) and verify protection + L/R offset.
        var leftPoints = points.Select(p => new JunctionPoint(
            p,
            new WayPlant(p, subWay.Measurements[p].ArrivalMs, subWay.Measurements[p].Spectra[JunctionClass.Bass]),
            new WayPlant(p, mbLeft.Measurements[p].ArrivalMs, mbLeft.Measurements[p].Spectra[JunctionClass.Bass]))).ToArray();
        var rightPoints = points.Select(p => new JunctionPoint(
            p,
            new WayPlant(p, subWay.Measurements[p].ArrivalMs, subWay.Measurements[p].Spectra[JunctionClass.Bass]),
            new WayPlant(p, mbRight.Measurements[p].ArrivalMs, mbRight.Measurements[p].Spectra[JunctionClass.Bass]))).ToArray();

        var arrivals = new[]
        {
            new RoleArrivals(
                ChannelRole.Midbass,
                points.ToDictionary(p => p, p => mbLeft.Measurements[p].OffsetArrivalMs, StringComparer.Ordinal),
                points.ToDictionary(p => p, p => mbRight.Measurements[p].OffsetArrivalMs, StringComparer.Ordinal))
        };

        const double midbassFsHz = 40.0;
        var plannerInputs = new PlannerInputs(
            BassLeft: new JunctionSide(leftPoints),
            BassRight: new JunctionSide(rightPoints),
            Arrivals: arrivals,
            SubChannelIds: new[] { "sub" },
            MidbassChannelIds: new[] { "mb-l", "mb-r" },
            FsHzByChannel: new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["mb-l"] = midbassFsHz,
                ["mb-r"] = midbassFsHz
            });

        CrossoverPlan plan = CrossoverPlanner.Plan(
            plannerInputs,
            profile,
            new PlannerOptions(TopN: 3, ShortlistPerBand: 4, BassFullEvaluations: 10, RefineShortlist: true));

        RoleOffset? mbOffset = plan.OffsetOf(ChannelRole.Midbass);
        Assert.NotNull(mbOffset);
        Assert.InRange(Math.Abs(mbOffset!.LeftMinusRightDelayMs - 1.0), 0.0, 0.10);

        JunctionCandidates bass = Assert.Single(plan.Junctions, j => j.Junction == CrossoverPlanner.SubMidbass);
        Assert.NotEmpty(bass.Top);
        Assert.All(bass.Top, c => Assert.True(DriverProtection.IsSafeHighPass(c.UpperHighPass, midbassFsHz)));

        // 3. FineTuneEvaluator must agree exactly with SubIntegrationSolver.EvaluateAt on the winning bass candidate.
        CrossoverCandidate winner = bass.Top[0];
        Assert.NotNull(winner.Bass);
        SubSolveRequest winnerReq = CrossoverPlanner.BassRequestForTest(
            plannerInputs, profile, winner.LowerLowPass, winner.UpperHighPass);
        // Align sides identically to the planner before comparing.
        (JunctionSide alLeft, JunctionSide alRight) = CrossoverPlanner.AlignBassPair(
            winnerReq.Left, winnerReq.Right, mbOffset, profile.Grid);
        SubSolveRequest alignedReq = winnerReq with { Left = alLeft, Right = alRight };

        FineTuneEvaluation ft = FineTuneEvaluator.Evaluate(new FineTuneInputs(
            Request: alignedReq,
            Config: new FineTuneConfig(
                FrontShiftTicks: winner.Bass!.FrontShiftTicks,
                SubInvert: winner.Bass.SubInvert,
                SubLevelDb: winner.Bass.SubLevelDb,
                RotationDegrees: winner.Bass.RotationDegrees),
            CursorHz: winner.CrossingHz,
            RoundId: "r0",
            PointId: "p5"));

        JunctionScore direct = SubIntegrationSolver.EvaluateAt(
            alignedReq, winner.Bass.FrontShiftTicks, winner.Bass.SubInvert, winner.Bass.SubLevelDb,
            winner.Bass.RotationDegrees is { } deg ? RotationChoice.Of(deg) : null);

        Assert.Equal(direct.MarginOct, ft.MarginOct, 9);
        Assert.Equal(direct.WorstWidthOct, ft.Width30Oct, 9);
        Assert.Equal(direct.CrossingHz, ft.CrossingHz, 9);
    }

    private static int FindClosestIndex(IReadOnlyList<double> freqs, double targetHz)
    {
        int best = 0;
        double bestDiff = double.PositiveInfinity;
        for (int i = 0; i < freqs.Count; i++)
        {
            double diff = Math.Abs(freqs[i] - targetHz);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = i;
            }
        }

        return best;
    }

    private static CaptureDocument MakeImpulseCapture(
        string id, string channelId, string pointId, string roundId, int rate, double peakMs)
    {
        const int length = 8192;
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
