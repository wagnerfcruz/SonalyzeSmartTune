using System.Numerics;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Examples of the electrical fingerprint (Req. 1.7, 12.1, 12.5, 12.6, 26.1): a filter whose fit stays inside the limits
/// verifies its fact, one outside them leaves the fact as it was and still reports the best hypothesis, the plan is the
/// sheet the user is asked to dial, and a rotation's cost below 200 Hz is the one the design states.
/// </summary>
public sealed class FingerprintExampleTests
{
    private const string StegId = "steg-ss-dsp12";
    private const int SampleRate = SyntheticElectricalCapture.ProcessorRate;

    /// <summary>The top of the band the fit reads: just under the processor's Nyquist.</summary>
    private const double BandHz = SyntheticElectricalCapture.ProcessorRate / 2.0 * 0.95;

    private static DeviceProfile Steg => DeviceProfile.FromPreset(StegId);

    [Fact]
    public void FitWithinTheLimits_VerifiesTheFilterFact()
    {
        // A Linkwitz-Riley 24 dB/oct high-pass at 1 kHz, measured through the converter chain with −90 dB of noise.
        ElectricalCapture bypass = SyntheticElectricalCapture.Bypass(SampleRate);
        ElectricalCapture capture = SyntheticElectricalCapture.Filter(
            CrossoverFilterFamily.LinkwitzRiley, 24, 1_000.0, highPass: true, SampleRate);

        ElectricalResponse relative = SyntheticElectricalCapture.Response(capture)
            .RelativeTo(SyntheticElectricalCapture.Response(bypass));

        FilterFitResult fit = ElectricalFingerprintFitter.FitFilter(
            relative,
            Steg.FilterGrid.Value,
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 1_000.0),
            FingerprintFilterEdge.HighPass,
            Steg.Grid.ProcessorSampleRateHz);

        Assert.Equal(CrossoverFilterFamily.LinkwitzRiley, fit.Best.Family);
        Assert.Equal(24, fit.Best.SlopeDbPerOctave);
        Assert.InRange(fit.Best.FrequencyHz, 990.0, 1_010.0);
        Assert.True(fit.Error.MagnitudeRmsDb <= ElectricalFingerprintFitter.MagnitudeRmsLimitDb);
        Assert.True(fit.Error.PhaseRmsDeg <= ElectricalFingerprintFitter.PhaseRmsLimitDeg);
        Assert.True(fit.Verified);

        // The converters' own level and delay are in the bypass capture too, so the ratio carries neither: the fit finds
        // them at zero and does not fold them into the error.
        Assert.InRange(fit.GainDb, -0.2, 0.2);
        Assert.InRange(fit.ResidualDelayMs, -0.02, 0.02);
        Assert.Contains("Linkwitz-Riley", fit.Label);
    }

    [Fact]
    public void AFitOfZeroPointFourDecibelsAndFourDegreesIsVerified_AndAPhasePastFiveDegreesIsNot()
    {
        // The design's own example (task 9.5): 0.4 dB RMS and 4° RMS are inside the limits, so the fact becomes
        // "verificado"; 8° RMS is past them, so the status stays and only the best hypothesis is shown.
        var inside = new FitError(MagnitudeRmsDb: 0.4, MagnitudeMaxDb: 1.2, PhaseRmsDeg: 4.0, PhaseMaxDeg: 9.0);
        var past = new FitError(MagnitudeRmsDb: 0.4, MagnitudeMaxDb: 1.2, PhaseRmsDeg: 8.0, PhaseMaxDeg: 15.0);
        var magnitudePast = new FitError(MagnitudeRmsDb: 0.6, MagnitudeMaxDb: 1.2, PhaseRmsDeg: 1.0, PhaseMaxDeg: 2.0);

        Assert.True(ElectricalFingerprintFitter.IsApproved(inside));
        Assert.False(ElectricalFingerprintFitter.IsApproved(past));
        Assert.False(ElectricalFingerprintFitter.IsApproved(magnitudePast));

        // The limits are the ones the requirement names.
        Assert.Equal(0.5, ElectricalFingerprintFitter.MagnitudeRmsLimitDb);
        Assert.Equal(5.0, ElectricalFingerprintFitter.PhaseRmsLimitDeg);

        var law = new RotationLawFact(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null);
        DeviceProfile verified = Steg.WithFingerprint(DeviceFactKeys.RotationLaw, law, inside);
        Assert.Equal(FactStatus.Verified, verified.RotationLaw.Status);
        Assert.Equal(inside, verified.RotationLaw.Error);
        Assert.True(verified.CanProposeRotation);

        // A failing fit never reaches WithFingerprint, and a profile that never applied one keeps its catalog status.
        Assert.Equal(FactStatus.Unverified, Steg.RotationLaw.Status);
        Assert.False(Steg.CanProposeRotation);
    }

    [Fact]
    public void AnErrorInsideTheLimitsVerifiesTheLaw_AndAnOffsetPastThemDoesNot()
    {
        // A rotation law of the Helix family, measured the way the sheet dials it — 90°, 180° and 270° at the 1 kHz
        // crossover and 180° at 500 Hz. The second crossover is what tells a law stated at the channel's crossover from
        // one stated at a fixed frequency: with only the 1 kHz reference the two are the same filter.
        var law = new AllPassAtReferenceLaw(order: 2, q: 1.0);
        ElectricalResponse bypass = SyntheticElectricalCapture.Response(
            SyntheticElectricalCapture.Bypass(SampleRate), highHz: BandHz);

        var measurements = new List<RotationMeasurement>();
        foreach (double referenceHz in new[] { 1_000.0, 500.0 })
        {
            foreach (double degrees in referenceHz > 600.0 ? new[] { 90.0, 180.0, 270.0 } : new[] { 180.0 })
            {
                ElectricalCapture capture = SyntheticElectricalCapture.Rotation(law, degrees, referenceHz, sampleRateHz: SampleRate);
                measurements.Add(new RotationMeasurement(
                    SyntheticElectricalCapture.Response(capture, highHz: BandHz).RelativeTo(bypass),
                    degrees,
                    referenceHz,
                    referenceHz / 16.0,
                    Math.Min(referenceHz * 16.0, BandHz)));
            }
        }

        RotationFitResult good = ElectricalFingerprintFitter.FitRotation(measurements, Steg.Grid.ProcessorSampleRateHz);

        Assert.Equal(RotationLawKind.AllPassAtReference, good.BestLaw.Fact.Kind);
        Assert.Equal(2, good.BestLaw.Fact.AllPassOrder);
        Assert.InRange(good.BestLaw.Fact.Q, 0.9, 1.1);
        Assert.True(good.Error.PhaseRmsDeg <= 1.0);
        Assert.True(good.Verified);

        // The same settings on a unit that turns 15° more than the law says: the error is past the 5° limit, the fit still
        // finds the best hypothesis, and nothing is verified. (An 8° offset lands at 4.6° RMS — inside the limit — because
        // the requirement is on the RMS over the band, not on the worst bin: that is exactly the case Req. 12.5 approves.)
        var offsetMeasurements = new List<RotationMeasurement>();
        foreach (double referenceHz in new[] { 1_000.0, 500.0 })
        {
            foreach (double degrees in referenceHz > 600.0 ? new[] { 90.0, 180.0, 270.0 } : new[] { 180.0 })
            {
                ElectricalCapture capture = SyntheticElectricalCapture.Rotation(
                    new AllPassAtReferenceLaw(order: 2, q: 1.0), degrees + 15.0, referenceHz, sampleRateHz: SampleRate);
                offsetMeasurements.Add(new RotationMeasurement(
                    SyntheticElectricalCapture.Response(capture, highHz: BandHz).RelativeTo(bypass),
                    degrees,
                    referenceHz,
                    referenceHz / 16.0,
                    Math.Min(referenceHz * 16.0, BandHz)));
            }
        }

        RotationFitResult offset = ElectricalFingerprintFitter.FitRotation(
            offsetMeasurements, Steg.Grid.ProcessorSampleRateHz);

        Assert.True(offset.Error.PhaseRmsDeg > ElectricalFingerprintFitter.PhaseRmsLimitDeg);
        Assert.False(offset.Verified);
        Assert.NotEmpty(offset.Hypotheses);
        Assert.True(offset.Hypotheses[0].Error.PhaseRmsDeg <= offset.Hypotheses[^1].Error.PhaseRmsDeg);
    }

    [Fact]
    public void AFactOutsideTheLimitsKeepsItsStatus_AndTheReportShowsTheBestHypothesis()
    {
        // The profile is verified by a run, then a second run beyond the limits must leave it exactly as it was.
        var verifiedError = new FitError(MagnitudeRmsDb: 0.2, MagnitudeMaxDb: 0.5, PhaseRmsDeg: 2.0, PhaseMaxDeg: 4.0);
        var rotationLaw = new RotationLawFact(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null);
        DeviceProfile verified = Steg.WithFingerprint(DeviceFactKeys.RotationLaw, rotationLaw, verifiedError);
        Assert.True(verified.CanProposeRotation);

        ElectricalResponse bypass = SyntheticElectricalCapture.Response(SyntheticElectricalCapture.Bypass(SampleRate));
        // The capture is a law the sheet does not model: a magnitude tilt no all-pass can produce, which puts the phase
        // error well past 5°.
        ElectricalCapture wild = SyntheticElectricalCapture.FromResponse(
            hz => Complex.FromPolarCoordinates(1.0, 1.2 * Math.Sin(Math.Log(hz))), SampleRate);
        ElectricalResponse relative = SyntheticElectricalCapture.Response(wild).RelativeTo(bypass);

        RotationFitResult fit = ElectricalFingerprintFitter.FitRotation(
            new[]
            {
                new RotationMeasurement(relative, 180.0, 1_000.0, 62.5, 16_000.0)
            },
            Steg.Grid.ProcessorSampleRateHz);

        Assert.False(fit.Verified);
        Assert.NotEmpty(fit.Hypotheses);

        FingerprintFit record = new(
            "rot-180-1000",
            DeviceFactKeys.RotationLaw,
            System.Text.Json.JsonSerializer.SerializeToElement(180.0),
            System.Text.Json.JsonSerializer.SerializeToElement(fit.BestLaw.Fact),
            fit.Error,
            Verified: false,
            Message: "O erro passou do limite; o fato ficou como estava.");
        Assert.False(record.Verified);
        Assert.False(string.IsNullOrWhiteSpace(record.Message));

        // Nothing about the verified profile changed by the mere fact of a failing measurement.
        Assert.Equal(FactStatus.Verified, verified.RotationLaw.Status);
        Assert.Equal(rotationLaw, verified.RotationLaw.Value);
        Assert.Equal(verifiedError, verified.RotationLaw.Error);
    }

    [Fact]
    public void TheDefaultPlanIsTheDesignsSheet_WithTheBypassFirst()
    {
        IReadOnlyList<FingerprintStep> plan = FingerprintPlan.Default(Steg);

        Assert.Equal(FingerprintPlan.BypassId, plan[0].Id);
        Assert.Equal(FingerprintTestKind.Bypass, plan[0].Kind);
        Assert.Contains(plan, step => step.Id == "hp-lr24-1000");
        Assert.Contains(plan, step => step.Id == "hp-bw12-1000");
        Assert.Contains(plan, step => step.Id == "hp-bw48-1000");
        Assert.Contains(plan, step => step.Id == "hp-be24-1000");
        Assert.Contains(plan, step => step.Id == "lp-lr24-1000");
        Assert.Contains(plan, step => step.Id == "lp-be24-1000");
        Assert.Contains(plan, step => step.Id == "hp-lr24-500");
        Assert.Contains(plan, step => step.Id == "rot-90-1000");
        Assert.Contains(plan, step => step.Id == "rot-180-1000");
        Assert.Contains(plan, step => step.Id == "rot-270-1000");
        Assert.Contains(plan, step => step.Id == "rot-180-500");

        // Every step names a baseline the sheet itself contains — the bypass for a filter, the same high-pass for a
        // rotation — and every title is in Portuguese.
        var ids = plan.Select(step => step.Id).ToHashSet(StringComparer.Ordinal);
        foreach (FingerprintStep step in plan.Skip(1))
        {
            Assert.Contains(step.BaselineId, ids);
            Assert.NotEqual(step.Id, step.BaselineId);
            Assert.False(string.IsNullOrWhiteSpace(step.Title));
        }

        Assert.Contains(plan, step => step.Title.StartsWith("Passa-altas", StringComparison.Ordinal));
        Assert.Contains(plan, step => step.Title.StartsWith("Passa-baixas", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePlanOfAProfileWithoutRotationOrAllPass_LeavesThoseStepsOut()
    {
        // A catalog model without phase control and without an all-pass: the sheet only asks for what the model offers.
        DeviceProfile plain = DeviceProfile.FromPreset("helix-dsp-ultra-s");
        IReadOnlyList<FingerprintStep> plan = FingerprintPlan.Default(plain);

        Assert.Equal(FingerprintPlan.BypassId, plan[0].Id);
        if (!plain.PhaseRotation.Value)
        {
            Assert.DoesNotContain(plan, step => step.Kind == FingerprintTestKind.Rotation);
        }

        Assert.DoesNotContain(plan, step => step.Kind == FingerprintTestKind.AllPass);
        Assert.DoesNotContain(plan, step => step.NominalFilter is { } filter && !FingerprintPlan.IsOnGrid(plain, filter));
    }

    [Fact]
    public void ARotationOfOneHundredAndEightyDegreesAtFiveHundredHertz_CostsAboutZeroPointSixFourMilliseconds()
    {
        // The design's own figure: 2/(Q·ω₀) at 500 Hz with Q = 1 is 0.6366 ms, and the average below 200 Hz is close to it.
        AllPassSpec? filter = HelixLaw.Instance.Realize(180.0, 500.0, 48_000);

        double costMs = PhaseControlPolicy.CostMs(filter!, 48_000);

        Assert.InRange(costMs, 0.55, 0.70);
    }

    [Fact]
    public void ThePolicyOffersNoRotationUntilTheLawIsVerified()
    {
        // A catalog profile: the law is unverified, so nothing may be proposed (Req. 12.7).
        Assert.False(PhaseControlPolicy.CanProposeRotation(Steg));
        Assert.Empty(PhaseControlPolicy.RotationChoices(Steg, 1_000.0));
        Assert.Empty(PhaseControlPolicy.AllPassChoices(Steg, 1_000.0));

        var error = new FitError(0.2, 0.4, 1.5, 3.0);
        DeviceProfile verified = Steg
            .WithFingerprint(
                DeviceFactKeys.RotationLaw,
                new RotationLawFact(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null),
                error)
            .WithFingerprint(
                DeviceFactKeys.AllPassLaw,
                new AllPassLawFact(Order: 2, QDefault: 1.0, FrequencyScale: 1.0),
                error);

        Assert.True(PhaseControlPolicy.CanProposeRotation(verified));
        Assert.True(PhaseControlPolicy.CanProposeAllPass(verified));

        IReadOnlyList<RotationChoice> rotations = PhaseControlPolicy.RotationChoices(verified, 1_000.0);
        Assert.Equal(71, rotations.Count); // 5° steps up to 355°.
        Assert.All(rotations, choice =>
        {
            Assert.Equal(0.0, Math.IEEERemainder(choice.Degrees, 5.0), 9);
            Assert.True(choice.CostMs >= 0.0);
        });

        IReadOnlyList<AllPassChoice> allPasses = PhaseControlPolicy.AllPassChoices(verified, 1_000.0);
        AllPassChoice allPass = Assert.Single(allPasses);
        Assert.Equal(1_000.0, allPass.Setting.FrequencyHz);
        Assert.True(allPass.CostMs > 0.0);
    }

    [Fact]
    public void ThePlanEndpointListsTheSheetInPortuguese()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        // The STEG is asked for by id: a new session now starts on the brand-neutral profile (T20), and this test reads
        // the STEG's own sheet — its 5° rotation steps and its rot-180-1000 step.
        var result = FingerprintEndpoints.PostPlan(presetId: StegId, state);

        var dto = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<FingerprintPlanDto>>(result.Result).Value!;
        Assert.Equal(StegId, dto.PresetId);
        Assert.Contains("saída do DSP", dto.Wiring, StringComparison.Ordinal);
        Assert.Equal(ElectricalCaptureDefaults.LowFrequencyHz, dto.SweepLowHz);
        Assert.Equal(FingerprintPlan.BypassId, dto.Steps[0].Id);
        Assert.Contains(dto.Steps, step => step.Id == "rot-180-1000" && step.Degrees is 180.0);
    }

    [Fact]
    public void OneApprovedFilterStep_DoesNotVerifyTheWholeGrid_AndTwoAgreeingStepsDo()
    {
        // A single high-pass capture is evidence about THAT setting, not about the device's whole filter grid: the fact
        // stays as it was and the run says why. Two approved fits that agree on the same family and slope are what promote
        // the grid (Req. 12.2, 12.6).
        IReadOnlyList<FingerprintStep> plan = FingerprintPlan.Default(Steg);
        ElectricalCapture bypass = SyntheticElectricalCapture.Bypass(SampleRate);
        ElectricalCapture lowPass = SyntheticElectricalCapture.Filter(
            CrossoverFilterFamily.LinkwitzRiley, 24, 1_000.0, highPass: false, SampleRate);
        ElectricalCapture highPass = SyntheticElectricalCapture.Filter(
            CrossoverFilterFamily.LinkwitzRiley, 24, 1_000.0, highPass: true, SampleRate);

        var stamp = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

        FingerprintOutcome single = ElectricalFingerprintSession.Run(
            Steg,
            plan,
            new[]
            {
                new FingerprintCapture(FingerprintPlan.BypassId, bypass),
                new FingerprintCapture("hp-lr24-1000", highPass)
            },
            stamp);

        Assert.Equal(FactStatus.Unverified, single.Profile.FilterGrid.Status);
        Assert.NotEmpty(single.Report.Fits);
        Assert.All(single.Report.Fits, fit => Assert.True(fit.Verified));
        Assert.Contains("hp-bw12-1000", single.MissingStepIds);
        Assert.Contains(single.Messages, message => message.Contains("não foi medida", StringComparison.Ordinal));
        Assert.Contains(single.Messages, message => message.Contains("Uma única configuração", StringComparison.Ordinal));

        // The laws were not touched: nothing about them was measured, and a missing capture never un-verifies a fact.
        Assert.Equal(FactStatus.Unverified, single.Profile.RotationLaw.Status);
        Assert.Equal(FactStatus.Unverified, single.Profile.AllPassLaw.Status);

        // Two approved fits — one high-pass and one low-pass, each recovered as the family and slope dialled — are evidence
        // that the unit realizes what is dialled, and the fact is verified with the worse of their two errors.
        FingerprintOutcome twice = ElectricalFingerprintSession.Run(
            Steg,
            plan,
            new[]
            {
                new FingerprintCapture(FingerprintPlan.BypassId, bypass),
                new FingerprintCapture("hp-lr24-1000", highPass),
                new FingerprintCapture("lp-lr24-1000", lowPass)
            },
            stamp);

        Assert.Equal(FactStatus.Verified, twice.Profile.FilterGrid.Status);
        Assert.NotNull(twice.Profile.FilterGrid.Error);
        Assert.DoesNotContain(twice.Messages, message => message.Contains("Uma única configuração", StringComparison.Ordinal));
    }

    [Fact]
    public void WithoutTheBypass_NoFitRuns_AndTheProfileIsUnchanged()
    {
        FingerprintOutcome outcome = ElectricalFingerprintSession.Run(
            Steg,
            FingerprintPlan.Default(Steg),
            new[]
            {
                new FingerprintCapture(
                    "hp-lr24-1000",
                    SyntheticElectricalCapture.Filter(
                        CrossoverFilterFamily.LinkwitzRiley, 24, 1_000.0, highPass: true, SampleRate))
            });

        Assert.Empty(outcome.Report.Fits);
        Assert.Contains(FingerprintPlan.BypassId, outcome.MissingStepIds);
        Assert.Contains(outcome.Messages, message => message.Contains("bypass", StringComparison.Ordinal));
        Assert.Equal(FactStatus.Unverified, outcome.Profile.FilterGrid.Status);
    }
}
