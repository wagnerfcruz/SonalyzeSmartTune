using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Finetune;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Refinement;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests for Wave 3 of the independent acoustic engine audit (M07, M09, M05, M06, M10).
/// </summary>
public sealed class AcousticAuditWave3Tests
{
    private static DeviceProfile VerifiedConstantRotationProfile()
    {
        DeviceProfile steg = DeviceProfile.FromPreset("steg-ss-dsp12");
        return steg with
        {
            PhaseRotation = new DeviceFact<bool>(true, FactStatus.Verified),
            RotationLaw = new DeviceFact<RotationLawFact?>(
                new RotationLawFact(RotationLawKind.Constant, 1, 1.0, RotationReference.ChannelCrossover, null),
                FactStatus.Verified)
        };
    }

    private static DeviceProfile VerifiedHelixRotationProfile()
    {
        DeviceProfile steg = DeviceProfile.FromPreset("steg-ss-dsp12");
        return steg with
        {
            PhaseRotation = new DeviceFact<bool>(true, FactStatus.Verified),
            RotationLaw = new DeviceFact<RotationLawFact?>(
                new RotationLawFact(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null),
                FactStatus.Verified)
        };
    }

    [Fact]
    public void M07_ConstantLaw_IsHermitianSymmetricAcrossPositiveAndNegativeFrequencies()
    {
        Complex pos = ConstantLaw.Instance.Response(90.0, 80.0, 100.0, 48_000);
        Complex neg = ConstantLaw.Instance.Response(90.0, 80.0, -100.0, 48_000);
        Complex dc = ConstantLaw.Instance.Response(90.0, 80.0, 0.0, 48_000);

        Assert.Equal(Complex.Conjugate(pos).Real, neg.Real, 12);
        Assert.Equal(Complex.Conjugate(pos).Imaginary, neg.Imaginary, 12);
        Assert.Equal(0.0, dc.Imaginary, 12);
    }

    [Fact]
    public void M07_FineTuneEvaluator_Deembed_WithConstantLaw90Deg_RoundTripsSinusoidWithoutImaginaryLeak()
    {
        DeviceProfile profile = VerifiedConstantRotationProfile();
        const int sampleRate = 48_000;
        const int length = 2048;
        const double binFreq = 8.0 * sampleRate / length; // exact bin (187.5 Hz)

        // Real cosine shifted by -90 deg (sine) represents a capture taken through ConstantLaw(90 deg).
        var captured = new double[length];
        for (int n = 0; n < length; n++)
        {
            captured[n] = Math.Sin(Math.Tau * binFreq * n / sampleRate);
        }

        var declared = new DeclaredChain(
            RotationDegrees: 90.0,
            RotationReferenceHz: 80.0);
        var impulse = new WayImpulse(captured, sampleRate, PeakIndex: 0, Declared: declared);

        double[] plant = FineTuneEvaluator.Deembed(impulse, profile);

        Assert.Equal(length, plant.Length);
        // Dividing out -90 deg phase shift from sin(wt) must recover cos(wt) cleanly.
        double maxError = 0.0;
        for (int n = 0; n < length; n++)
        {
            double expected = Math.Cos(Math.Tau * binFreq * n / sampleRate);
            maxError = Math.Max(maxError, Math.Abs(plant[n] - expected));
        }

        Assert.True(maxError < 1e-6, $"Esperado erro < 1e-6 ao de-embedar ConstantLaw 90°, mas obtido {maxError}.");
    }

    [Fact]
    public void M09_ChainSimulator_Response_ThrowsInsteadOfSilentlyReturningIdentity_WhenRotationUnrealizable()
    {
        var firstOrderLaw = new AllPassAtReferenceLaw(order: 1, q: 1.0);
        var chain = new ChannelChain(RotationDegrees: 180.0, RotationReferenceHz: 80.0);

        Assert.False(ChainSimulator.CanSimulate(chain, 48_000, firstOrderLaw));
        Assert.Throws<ArgumentException>(() => ChainSimulator.Response(chain, 48_000, firstOrderLaw));
        Assert.Throws<ArgumentException>(() => ChainSimulator.ResponseAt(80.0, chain, 48_000, firstOrderLaw));
        Assert.Throws<ArgumentException>(() => ChainSimulator.Response(chain, 48_000, UnverifiedLaw.Instance));
    }

    [Fact]
    public void M06_JunctionAlignment_DistinguishesRotationAndAllPass_AndDecidePreservesThem()
    {
        DeviceProfile profile = VerifiedHelixRotationProfile();
        double[] freqs = JunctionReader.GridOf(JunctionClass.Bass);

        var subValues = new Complex?[freqs.Length];
        var midValues = new Complex?[freqs.Length];
        for (int i = 0; i < freqs.Length; i++)
        {
            subValues[i] = Complex.One;
            midValues[i] = Complex.One;
        }

        var subSpec = new PointSpectrum(freqs, subValues, 48_000);
        var midSpec = new PointSpectrum(freqs, midValues, 48_000);
        var point = new JunctionPoint("p5", new WayPlant("p5", 0.0, subSpec), new WayPlant("p5", 0.0, midSpec));
        var side = new JunctionSide(new[] { point });

        var request = new SubSolveRequest(
            Left: side,
            Right: side,
            Filters: new SubFilters(
                SubHighPass: null,
                SubLowPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0),
                MidbassHighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0),
                MidbassLowPass: null),
            Profile: profile,
            Front: new FrontBlock(0.0),
            JunctionClass: JunctionClass.Bass);

        var previousWithRotation = new JunctionAlignment(
            FrontShiftTicks: 0,
            SubInvert: false,
            SubLevelDb: 0.0,
            MarginOct: 1.0,
            WorstWidthOct: 1.0,
            MedianLossDb: 0.0,
            MeetsDipLimit: true,
            CrossingHz: 80.0,
            RotationDegrees: 90.0,
            AllPass: null);

        var previousWithoutRotation = previousWithRotation with { RotationDegrees = null };
        Assert.False(previousWithRotation.SameConfigurationAs(previousWithoutRotation));

        ProductEqJunctionRealignment decision = ProductEqRealignment.Decide(request, previousWithRotation);

        Assert.Equal(90.0, decision.PreviousUnderNewEq.RotationDegrees);
        Assert.Null(decision.PreviousUnderNewEq.AllPass);

        // Score under new EQ must match EvaluateAt WITH the 90° rotation, not with rotation: null.
        JunctionScore expectedWithRot = SubIntegrationSolver.EvaluateAt(
            request, 0, false, 0.0, RotationChoice.Of(90.0));
        Assert.Equal(expectedWithRot.MarginOct, decision.PreviousUnderNewEq.MarginOct, 9);
        Assert.Equal(expectedWithRot.MedianLossDb, decision.PreviousUnderNewEq.MedianLossDb, 9);
    }

    [Fact]
    public void M10_ElectricalResponse_RelativeTo_ThrowsWhenGridsHaveSameLengthButDifferentFrequencies()
    {
        var freqsA = new double[] { 20.0, 40.0, 80.0, 160.0 };
        var freqsB = new double[] { 100.0, 200.0, 400.0, 800.0 };
        var ones = new[] { Complex.One, Complex.One, Complex.One, Complex.One };

        ElectricalResponse a = ElectricalResponse.FromGrid(freqsA, ones);
        ElectricalResponse b = ElectricalResponse.FromGrid(freqsB, ones);

        Assert.Throws<ArgumentException>(() => a.RelativeTo(b));

        // Identical grid (within relative tolerance) must succeed.
        ElectricalResponse same = ElectricalResponse.FromGrid(freqsA, ones);
        ElectricalResponse ratio = a.RelativeTo(same);
        Assert.Equal(freqsA.Length, ratio.Count);
        Assert.Equal(1.0, ratio[0].Real, 9);
    }

    [Fact]
    public void M05_RefinementRetime_SynchronizesSubwooferRotationAndAllPassWithSolverWinner()
    {
        DeviceProfile profile = VerifiedHelixRotationProfile();
        const int rate = 48_000;
        DateTimeOffset now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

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
            new("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mb-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mb-r", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };
        ChannelConfig[] baseChannels =
        {
            new("sub", 0.0, false, 0.0, null, subLp, 135.0, new AllPassSetting(1, 80.0, 1.0), true, DeclaredPeqBank.ConfirmedEmpty),
            new("mb-l", 0.0, false, 0.0, mbHp, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mb-r", 0.0, false, 0.0, mbHp, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };

        var v0 = new ConfigVersion("v0", 0, ConfigKind.Manual, now, null, null, captureChannels);
        var round = new RoundDocument("r0", "v0", rate, CaptureSource.Synthetic, now);
        CaptureDocument[] docs =
        {
            MakeImpulseCapture("c-sub-p5", "sub", "p5", "r0", rate, 4.0, now),
            MakeImpulseCapture("c-mbl-p5", "mb-l", "p5", "r0", rate, 2.0, now),
            MakeImpulseCapture("c-mbr-p5", "mb-r", "p5", "r0", rate, 2.0, now)
        };

        var project = new ProjectSnapshot(
            car,
            new[] { round },
            new[] { v0 },
            docs.Select(d => new ProtocolCapture(d.ChannelId, d.PointId, CheckStatus.Passed, d.Kind, d.RoundId)).ToArray());

        var ctx = new RefinementCandidateContext(
            Profile: profile,
            Car: car,
            Envelope: null,
            Target: null,
            Capabilities: ProductEqCapabilities.FromProfile(profile),
            PointId: "p5",
            BaseRevision: RefinementRevision.Base(v0),
            TargetDb: null)
        {
            Project = project,
            Captures = docs,
            RoundId = "r0"
        };

        IReadOnlyList<ChannelConfig>? retimed =
            RefinementCandidateBuilder.Retime(baseChannels, Array.Empty<ChannelPlant>(), ctx);

        Assert.NotNull(retimed);
        ChannelConfig subOut = retimed!.Single(c => c.ChannelId == "sub");
        Assert.Null(subOut.RotationDegrees);
        Assert.Null(subOut.AllPass);
    }

    private static CaptureDocument MakeImpulseCapture(
        string id, string channelId, string pointId, string roundId, int rate, double peakMs, DateTimeOffset now)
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
            CreatedUtc: now);
    }
}
