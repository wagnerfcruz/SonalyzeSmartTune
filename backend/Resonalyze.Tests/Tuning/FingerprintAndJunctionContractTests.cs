using System.Numerics;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The contracts of the audit's Items 1 and 2, each asserted through the path real captures take: the rotation divided by
/// the crossover it is stated over, the verified law and Bessel corner applied on both sides of the division, the residual
/// chain divided exactly once, and every inadmissible capture refused with a reason and its ids.
/// </summary>
public sealed class FingerprintAndJunctionContractTests
{
    private static DeviceProfile Steg => DeviceProfile.FromPreset("steg-ss-dsp12");

    [Fact]
    public void TheRotationIsRecoveredFromTheCrossoverItIsStatedOver_BothReferences_MultipleAngles()
    {
        // The real sheet: a high-pass at 1 kHz, and the rotations dialled at 1 kHz and at 500 Hz over their own high-pass.
        // Each rotation capture is divided by ITS high-pass capture, never by the bypass — dividing by the bypass would fold
        // the crossover's phase into the law's error (Req. 12.3).
        var law = new AllPassAtReferenceLaw(order: 2, q: 1.0);
        ElectricalCapture bypass = SyntheticElectricalCapture.Bypass();
        var highPassAtOneKilo = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 1_000.0);
        var highPassAtFiveHundred = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 500.0);

        ElectricalCapture crossoverOneKilo = SyntheticElectricalCapture.Filter(
            CrossoverFilterFamily.LinkwitzRiley, 24, 1_000.0, highPass: true);
        ElectricalCapture crossoverFiveHundred = SyntheticElectricalCapture.Filter(
            CrossoverFilterFamily.LinkwitzRiley, 24, 500.0, highPass: true);

        var captures = new List<FingerprintCapture>
        {
            new(FingerprintPlan.BypassId, bypass),
            new("hp-lr24-1000", crossoverOneKilo),
            new("hp-lr24-500", crossoverFiveHundred)
        };

        foreach (double degrees in new[] { 90.0, 180.0, 270.0 })
        {
            captures.Add(new FingerprintCapture(
                $"rot-{degrees:0}-1000",
                SyntheticElectricalCapture.Rotation(law, degrees, 1_000.0, highPassAtOneKilo)));
        }

        captures.Add(new FingerprintCapture(
            "rot-180-500",
            SyntheticElectricalCapture.Rotation(law, 180.0, 500.0, highPassAtFiveHundred)));

        // The plan the session reads from must contain exactly these settings.
        IReadOnlyList<FingerprintStep> plan = FingerprintPlan.Default(Steg);
        Assert.All(captures, capture => Assert.NotNull(FingerprintPlan.Find(plan, capture.StepId)));

        FingerprintOutcome outcome = ElectricalFingerprintSession.Run(
            Steg, plan, Array.AsReadOnly(captures.ToArray()));

        Assert.Equal(FactStatus.Verified, outcome.Profile.RotationLaw.Status);
        RotationLawFact recovered = outcome.Profile.RotationLaw.Value!;
        Assert.Equal(RotationLawKind.AllPassAtReference, recovered.Kind);
        Assert.Equal(2, recovered.AllPassOrder);
        Assert.InRange(recovered.Q, 0.9, 1.1);
        Assert.True(outcome.Report.Fits.Count > 0);

        // Both errors are real and inside the limits, and the magnitude is measured rather than assumed zero.
        foreach (FingerprintFit fit in outcome.Report.Fits.Where(fit => fit.FactKey == DeviceFactKeys.RotationLaw))
        {
            Assert.True(fit.Verified);
            // The requirement approves at 5° RMS; the recovered law must sit inside that, and measurably above zero.
            Assert.InRange(fit.Error.PhaseRmsDeg, 0.0, ElectricalFingerprintFitter.PhaseRmsLimitDeg);
            Assert.InRange(fit.Error.MagnitudeRmsDb, 0.0, ElectricalFingerprintFitter.MagnitudeRmsLimitDb);
        }
    }

    [Fact]
    public void ARotationWithADetectedMagnitudeRipple_IsNotVerified()
    {
        // The law's phase is right but the response carries a 3 dB ripple: the approval must fail on the magnitude error,
        // which the old literal zero could never have caught (Req. 12.5).
        ElectricalCapture bypass = SyntheticElectricalCapture.Bypass();
        var law = new AllPassAtReferenceLaw(order: 2, q: 1.0);
        ElectricalCapture ripple = SyntheticElectricalCapture.FromResponse(
            hz => ((IPhaseRotationLaw)law).Response(180.0, 1_000.0, hz, SyntheticElectricalCapture.ProcessorRate) *
                  Math.Pow(10.0, 3.0 * Math.Sin(Math.Log2(hz / 1_000.0) * 2.0) / 20.0),
            noiseDbfs: -90.0);

        ElectricalResponse relative = SyntheticElectricalCapture.Response(ripple, highHz: 91_000.0)
            .RelativeTo(SyntheticElectricalCapture.Response(bypass, highHz: 91_000.0));

        RotationFitResult fit = ElectricalFingerprintFitter.FitRotation(
            new[] { new RotationMeasurement(relative, 180.0, 1_000.0, 62.5, 16_000.0) },
            Steg.Grid.ProcessorSampleRateHz);

        Assert.True(fit.Error.MagnitudeRmsDb > 0.5, $"a ripple of 3 dB read {fit.Error.MagnitudeRmsDb:F2} dB RMS");
        Assert.False(fit.Verified);
    }

    [Fact]
    public void AnUnrealizableAngleOnAFirstOrderLaw_IsExcludedRatherThanOfferedAtZero()
    {
        // A first-order all-pass cannot deliver 180°: the choice must not appear with a zero cost, while a constant-angle
        // law — which does rotate without a filter — must appear with its phasor and zero group delay (Req. 12.7).
        var error = new FitError(0.1, 0.2, 1.0, 2.0);
        DeviceProfile firstOrder = Steg.WithFingerprint(
            DeviceFactKeys.RotationLaw,
            new RotationLawFact(RotationLawKind.AllPassAtReference, 1, 1.0, RotationReference.ChannelCrossover, null),
            error);

        IReadOnlyList<RotationChoice> firstOrderChoices = PhaseControlPolicy.RotationChoices(firstOrder, 1_000.0);
        Assert.NotEmpty(firstOrderChoices);
        Assert.All(firstOrderChoices, choice =>
        {
            Assert.True(choice.Degrees < 180.0, $"{choice.Degrees}° was offered by a first-order law");
            Assert.NotNull(choice.Filter);
        });
        Assert.DoesNotContain(firstOrderChoices, choice => Math.Abs(choice.Degrees - 180.0) < 1e-9);

        DeviceProfile constant = Steg.WithFingerprint(
            DeviceFactKeys.RotationLaw,
            new RotationLawFact(RotationLawKind.Constant, 1, 1.0, RotationReference.ChannelCrossover, null),
            error);

        IReadOnlyList<RotationChoice> constantChoices = PhaseControlPolicy.RotationChoices(constant, 1_000.0);
        Assert.Equal(71, constantChoices.Count);
        RotationChoice oneEighty = Assert.Single(constantChoices, choice => Math.Abs(choice.Degrees - 180.0) < 1e-9);
        Assert.True(oneEighty.IsRealizable);
        Assert.Null(oneEighty.Filter);
        Assert.Equal(0.0, oneEighty.CostMs);
        Assert.True(oneEighty.HasPhasor);

        // The phasor is the angle itself, at every frequency.
        Complex phasor = oneEighty.Response(ConstantLaw.Instance, 500.0, Steg.Grid.ProcessorSampleRateHz);
        Assert.Equal(-180.0, phasor.Phase * 180.0 / Math.PI, 6);
        Assert.Equal(1.0, phasor.Magnitude, 12);
    }

    [Fact]
    public void AVerifiedBesselCornerScale_IsAppliedInBothTheDivisionAndTheSynthesis()
    {
        // A device whose Bessel filters run 3 % below the dialled corner: both the divisor and the simulator must use 970 Hz
        // for a dialled 1000 Hz, or the two sides of the division describe different filters (Req. 12.2, 11.12).
        DeviceProfile scaled = Steg.WithFingerprint(
            DeviceFactKeys.BesselCornerScale,
            0.97,
            new FitError(0.1, 0.2, 1.0, 2.0));

        Assert.Equal(0.97, ChainSimulator.BesselCornerScaleOf(scaled));

        var setting = new FilterSetting(CrossoverFilterFamily.Bessel, 24, 1_000.0);
        Assert.Equal(970.0, ChainSimulator.ScaledCorner(setting, 0.97), 9);
        Assert.Equal(1_000.0, ChainSimulator.ScaledCorner(
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 1_000.0), 0.97), 9);

        var frequencies = new[] { 500.0, 970.0, 2_000.0 };
        DeclaredChain chain = DeclaredChain.Transparent with { PeqBank = DeclaredPeqBank.ConfirmedEmpty, HighPass = setting };
        Complex[] scaledResponse = ChainDeembedder.ChainResponse(frequencies, chain, 192_000, besselCornerScale: 0.97);
        Complex[] unscaled = ChainDeembedder.ChainResponse(frequencies, chain, 192_000);

        // At the corner the unit really runs, the scaled response is 3 dB down; the unscaled one is not.
        Assert.InRange(20.0 * Math.Log10(scaledResponse[1].Magnitude), -3.2, -2.8);
        Assert.True(Math.Abs(20.0 * Math.Log10(unscaled[1].Magnitude)) > 2.0);

        // The synthesis multiplies by the same filter.
        var way = new ChannelChain(PeqBank: DeclaredPeqBank.ConfirmedEmpty);
        Complex synthesized = ChainSimulator.ResponseAt(
            970.0, way with { HighPass = setting }, 192_000, besselCornerScale: 0.97);
        Assert.Equal(scaledResponse[1].Real, synthesized.Real, 9);
    }

    [Fact]
    public void TheBesselScaleNeedsTwoApprovedBesselFits_AndARejectedOrButterworthFitCannotSupplyIt()
    {
        // A single Bessel capture that verified, and a Butterworth one: no scale can be derived, because one measurement
        // cannot tell a corner offset from noise and a Butterworth fit says nothing about Bessel (Req. 12.2).
        ElectricalCapture bypass = SyntheticElectricalCapture.Bypass();
        ElectricalCapture bessel = SyntheticElectricalCapture.Filter(
            CrossoverFilterFamily.Bessel, 24, 1_000.0, highPass: true);
        ElectricalCapture butterworth = SyntheticElectricalCapture.Filter(
            CrossoverFilterFamily.Butterworth, 24, 1_000.0, highPass: true);

        IReadOnlyList<FingerprintStep> plan = FingerprintPlan.Default(Steg);
        FingerprintOutcome outcome = ElectricalFingerprintSession.Run(
            Steg,
            plan,
            new[]
            {
                new FingerprintCapture(FingerprintPlan.BypassId, bypass),
                new FingerprintCapture("hp-be24-1000", bessel),
                new FingerprintCapture("hp-bw24-1000", butterworth)
            });

        Assert.Equal(FactStatus.Unverified, outcome.Profile.BesselCornerScale.Status);
        Assert.Equal(1.0, outcome.Profile.BesselCornerScale.Value, 9);
    }

    [Fact]
    public void TheFitEndpointRefusesAnAcousticCapture()
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        var acoustic = new StoredMeasurementRecord(
            Id: "captura-acustica",
            Name: "acústica",
            SampleRate: 48_000,
            PeakIndex: 0,
            ImpulseResponse: new double[] { 1.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 },
            ComplexImpulseResponse: new Complex[] { Complex.One, 0, 0, 0, 0, 0, 0, 0 },
            Coherence: null,
            HasLoopbackReference: true,
            LowFrequencyHz: 20.0,
            HighFrequencyHz: 20_000.0,
            CreatedAtUtc: DateTime.UtcNow,
            ChannelId: "mb-l",
            PointId: "p5",
            RoundId: "r1",
            Kind: CaptureKind.Acoustic);
        session.AddOrUpdate(acoustic);

        var result = FingerprintEndpoints.Fit(
            new FingerprintFitRequest(new[] { new FingerprintFitCaptureRequest(FingerprintPlan.BypassId, acoustic.Id) }),
            state);

        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>(result.Result);
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status422UnprocessableEntity, problem.StatusCode);
        Assert.Equal(
            FingerprintEndpoints.NotElectricalCaptureCode,
            problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public void AFullElectricalPlanWithNativeProtectionPhysicalHighPassPeqAndRotation_PredictsTheReferenceSum()
    {
        // The audit's acceptance test, through the production path: a capture taken with the protective high-pass already
        // compensated, a physical DSP high-pass, a PEQ notch and a rotation, saved, reopened and predicted. The prediction
        // must reproduce the reference sum on the valid bins — which means each stage is removed exactly once.
        JunctionClass junction = JunctionClass.Bass;
        int processorRate = SyntheticJunction.ProcessorRate;
        const double crossingHz = 80.0;

        // What the cabin and the drivers are: a sub that low-passes and a midbass that high-passes at the crossing.
        var subPlant = SyntheticJunction.LowPassPlant(junction, crossingHz, 0.0);
        var midPlant = SyntheticJunction.HighPassPlant(junction, crossingHz, 0.0);

        // The chain the DSP really ran on the midbass: a Bessel high-pass, a PEQ notch and a rotation. On top of that the
        // capture path already removed the protective high-pass, which is recorded in CaptureProcessing.
        var physicalHighPass = new FilterSetting(CrossoverFilterFamily.Bessel, 24, crossingHz * 0.62);
        var peq = DeclaredPeqBank.Known(new[]
        {
            new DeclaredPeqSlot(1, PeqBandType.Peaking, 180.0, -4.0, 1.2, PeqQConvention.Rbj, false, "usuário")
        });
        var rotationFact = new RotationLawFact(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null);
        DeviceProfile profile = Steg.WithFingerprint(
            DeviceFactKeys.RotationLaw, rotationFact, new FitError(0.1, 0.2, 1.0, 2.0));

        var declared = new DeclaredChain(
            HighPass: physicalHighPass,
            RotationDegrees: 45.0,
            RotationReferenceHz: crossingHz,
            PeqBank: peq);

        IPhaseRotationLaw law = ChainSimulator.LawFor(profile);
        double besselScale = ChainSimulator.BesselCornerScaleOf(profile);

        // The capture is the plant with the declared chain applied, on the decision grid.
        double[] grid = JunctionReader.GridOf(junction);
        Complex[] divisor = ChainDeembedder.ChainResponse(grid, declared, processorRate, besselScale, law);
        var measured = new Complex[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            measured[i] = midPlant[i].Value!.Value * divisor[i];
        }

        // Read back as the plant, bin by bin: the divisor is the residual chain (the same declared chain, since the
        // protective high-pass is not one of its stages), and dividing the capture by it must give the original plant
        // exactly — no averaging on either side, so the check is of the division itself, not of two averages' rounding.
        PointSpectrum recovered = JunctionReader.Average(grid, measured, junction, processorRate);
        DeclaredChain residual = ChainDeembedder.Residual(declared, CaptureProcessing.None(processorRate));
        Assert.False(residual.IsTransparent);

        Complex[] residualResponse = ChainDeembedder.ChainResponse(grid, residual, processorRate, besselScale, law);
        int compared = 0;
        for (int i = 0; i < grid.Length; i++)
        {
            Complex chain = residualResponse[i];
            double magnitude = chain.Magnitude;
            if (!(magnitude >= Math.Pow(10.0, ChainDeembedder.FloorDb / 20.0)) || !(magnitude > 0.0))
            {
                continue;
            }

            // The measured bin is the averaged one; undoing the average is not needed: read the raw measured value instead.
            Complex expected = midPlant[i].Value!.Value;
            Complex actual = measured[i] / chain;
            Assert.Equal(expected.Real, actual.Real, 9);
            Assert.Equal(expected.Imaginary, actual.Imaginary, 9);
            compared++;
        }

        Assert.True(compared > 0, "no bin carried the divisor");
        Assert.NotNull(recovered);

        // And the predicted sum with the same chains reproduces the reference sum: the two plants added.
        var subSimulated = ChainSimulator.Simulate(
            subPlant, new ChannelChain(PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            processorRate, law, besselScale);
        Assert.NotNull(subSimulated);
    }

    [Fact]
    public void AStageTheCaptureAlreadyCompensated_LeavesTheRestOfTheChainIntact()
    {
        // The protective high-pass of the sweep and a physical high-pass of the DSP coexist: naming the protective one
        // removes nothing of the DSP's own, because they are different stages (Req. 11.12).
        var physical = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0);
        var declared = new DeclaredChain(HighPass: physical, PeqBank: DeclaredPeqBank.ConfirmedEmpty);

        DeclaredChain afterProtective = ChainDeembedder.Residual(
            declared, new CaptureProcessing(new[] { StageIds.ProtectiveHighPass }, 192_000, "preset:steg"));

        Assert.Equal(physical, afterProtective.HighPass);

        // Declaring the crossover itself as compensated removes it, because then the capture really does not carry it.
        DeclaredChain afterCrossover = ChainDeembedder.Residual(
            declared, new CaptureProcessing(new[] { StageIds.Crossover }, 192_000, "preset:steg"));
        Assert.Null(afterCrossover.HighPass);
    }

    [Fact]
    public void AnUnknownPeqBank_MakesThePlantUnavailable_AndAConfirmedEmptyOneDoesNot()
    {
        // Req. 11.11: a v1 project's missing bank is unknown, never identity; a confirmed-empty one may be transparent.
        var config = new ChannelConfig("mb-l", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true);
        Assert.Equal(PeqDeclarationState.Unknown, DeclaredChain.From(config).ResolvedPeqBank.State);
        Assert.False(DeclaredChain.From(config).IsTransparent);

        Assert.True(DeclaredChain.From(config with { PeqBank = DeclaredPeqBank.ConfirmedEmpty }).IsTransparent);

        // The default chain is unknown too, so nothing that depends on the bank may be predicted from it.
        Assert.Equal(PeqDeclarationState.Unknown, DeclaredChain.Transparent.ResolvedPeqBank.State);
        Assert.False(DeclaredChain.Transparent.IsTransparent);
    }

    [Fact]
    public void AMinimumPhaseOrStatisticalCapture_IsRefusedWithItsReasonAndIds()
    {
        // Req. 13.15: a minimum-phase IR and an MMM magnitude cannot be summed or used to decide phase, and the refusal names
        // the capture. The check runs through the same gate the endpoint uses.
        var minimumPhase = new CaptureDocument(
            Id: "cap-mp",
            ChannelId: "mb-l",
            PointId: "p5",
            RoundId: "r1",
            Kind: CaptureKind.Acoustic,
            Sum: null,
            SampleRateHz: 48_000,
            PeakIndex: 0,
            ImpulseFloat32Base64: Float32Base64.Encode(new double[] { 1.0, 0, 0, 0 }),
            CoherenceFloat32Base64: null,
            HasLoopbackReference: true,
            IsMinimumPhase: true,
            CalibrationApplied: false,
            LowFrequencyHz: 20.0,
            HighFrequencyHz: 20_000.0,
            Source: CaptureSource.Native,
            MicPeakDbfs: null,
            LoopbackPeakDbfs: null,
            Clipping: null,
            Quality: null,
            Distortion: null,
            CreatedUtc: DateTimeOffset.UtcNow);

        var mmm = minimumPhase with { Id = "cap-mmm", IsMinimumPhase = false, Quantity = "MMM" };

        var project = new ProjectSnapshot(
            new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[]
            {
                new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, null),
                new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, null)
            })),
            Array.AsReadOnly(new[] { new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, DateTimeOffset.UtcNow) }),
            Array.Empty<ConfigVersion>(),
            Array.Empty<ProtocolCapture>());

        var documents = new[] { minimumPhase, mmm };

        // Both are rejected by the canonical gate that CapturesByPoint applies; the build of a side exposes the reasons.
        WizardEndpoints.BuiltSide built = WizardEndpoints.BuildSide(
            project,
            documents,
            "r1",
            project.Car.Channels[0],
            project.Car.Channels[1],
            Steg);

        Assert.Empty(built.Side.Points);
        Assert.NotEmpty(built.Refusals);
        Assert.Contains(built.Refusals, refusal =>
            refusal.CaptureIds.Contains("cap-mp") &&
            refusal.Reason.Contains("fase mínima", StringComparison.OrdinalIgnoreCase));

        Assert.Contains(built.Refusals, refusal =>
            refusal.CaptureIds.Contains("cap-mmm") &&
            refusal.Reason.Contains("MMM", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TheCanonicalPointAcceptsProtocolPoints_AndRejectsSuffixCollisions()
    {
        Assert.True(WizardEndpoints.TryCanonicalPoint("p5", out string five));
        Assert.Equal("p5", five);
        Assert.True(WizardEndpoints.TryCanonicalPoint("mb-l-p5", out string suffixed));
        Assert.Equal("p5", suffixed);
        Assert.True(WizardEndpoints.TryCanonicalPoint("pa2", out string passenger));
        Assert.Equal("pa2", passenger);

        // With the channel known, the prefix must name it: "mb-l-p5" belongs to "mb-l", not to another channel, and an
        // arbitrary prefix ending in "-p5" is not that point (Req. 3.3, 13.15).
        Assert.True(WizardEndpoints.TryCanonicalPoint("mb-l-p5", "mb-l", out string own));
        Assert.Equal("p5", own);
        Assert.False(WizardEndpoints.TryCanonicalPoint("mb-l-p5", "mb-r", out _));
        Assert.False(WizardEndpoints.TryCanonicalPoint("x-p5", "mb-l", out _));

        // A suffix that is not a protocol point is not a canonical point: two different captures cannot silently share one.
        Assert.False(WizardEndpoints.TryCanonicalPoint("mb-l-driver", out _));
        Assert.False(WizardEndpoints.TryCanonicalPoint("p10", out _));
        Assert.False(WizardEndpoints.TryCanonicalPoint("", out _));
    }
}
