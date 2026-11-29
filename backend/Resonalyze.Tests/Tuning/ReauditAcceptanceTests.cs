using System.Numerics;
using Microsoft.AspNetCore.Http;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The acceptance trials of the re-audit of `bbfc25e` (criteria 1, 2, 4 and 5), each asserted through the production
/// path: two IRs with a common time reference driven through BuildSide → PlantOf → ReadDivided, an exact cancellation
/// refused by the solver's own candidate, a full chain saved and reopened and predicted through PlantOf, and a round with
/// one mandatory point refused.
/// </summary>
public sealed class ReauditAcceptanceTests
{
    private const int Rate = SyntheticJunction.ProcessorRate;
    private const string RoundId = "r1";

    // ── Criterion 1: the relative time through BuildSide → PlantOf → ReadDivided ─────────────────────────────────────

    [Fact]
    public void TwoIrsFiveMillisecondsApart_ThroughTheProductionPlantPath_KeepThe126DegreesAndTheComplexSum()
    {
        // Two identical impulses five milliseconds apart, with a COMMON time reference at t = 0 (the loopback). At 70 Hz
        // the physical phase difference is 360° × 70 × 0.005 = 126°, and the production plant path must keep it: the reader
        // crops around each peak but rotates by the segment's ABSOLUTE start, so the arrival survives.
        JunctionClass junction = JunctionClass.Bass;
        const int peak = 3_000;
        int delaySamples = (int)Math.Round(Rate * 0.005);
        int length = 65_536;

        // Each capture holds only ITS OWN way: the two impulses are two records, not one record with both, so the long
        // read window of one cannot swallow the other. Both share the loopback's t = 0, which is what makes the 5 ms
        // separation a real phase difference (Req. 13.1, 13.15).
        double[] earlyIr = new double[length];
        double[] lateIr = new double[length];
        const double amplitude = 0.5;
        earlyIr[peak] = amplitude;
        lateIr[peak + delaySamples] = amplitude;

        // The two IRs are the SUB and the MIDBASS of one point, five milliseconds apart, both on the loopback's common
        // reference. They are built into a side by the production gate — BuildSide → PlantOf → ReadDivided — so what is
        // compared below is what the endpoint itself would hand the solver, not a hand-assembled read (Req. 13.15).
        ProjectSnapshot project = JunctionProject();
        var documents = new[]
        {
            Capture("cap-sub-p1", "sub", "p1", earlyIr, peak),
            Capture("cap-mid-p1", "mb-l", "p1", lateIr, peak + delaySamples)
        };

        WizardEndpoints.BuiltSide built = WizardEndpoints.BuildSide(
            project, documents, RoundId,
            project.Car.Channels.First(channel => channel.ChannelId == "sub"),
            project.Car.Channels.First(channel => channel.ChannelId == "mb-l"),
            TransparentProfile());

        Assert.Empty(built.Refusals);
        JunctionPoint point = Assert.Single(built.Side.Points);
        PointSpectrum early = point.Sub.Spectrum;
        PointSpectrum late = point.Midbass.Spectrum;

        int at70 = NearestIndex(early, 70.0);
        Assert.True(early[at70].HasValue && late[at70].HasValue);

        Complex a = early[at70].Value!.Value;
        Complex b = late[at70].Value!.Value;
        Assert.InRange(Math.Abs(RelativePhaseDegrees(a, b)), 126.0 - 8.0, 126.0 + 8.0);

        // The reference is computed independently, on the SAME grid and with the SAME 1/6-octave vector average, from
        // the ANALYTIC phasors of the two impulses — e^(−j2πf·t) for a unit impulse at t — instead of from the reader's
        // own windowed transform. Use the injected amplitude to check both absolute components of the sum.
        double[] grid = JunctionReader.GridOf(junction);
        double tauEarly = peak / (double)Rate;
        double tauLate = (peak + delaySamples) / (double)Rate;
        var rawEarly = new Complex[grid.Length];
        var rawLate = new Complex[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            rawEarly[i] = Complex.FromPolarCoordinates(1.0, -Math.Tau * grid[i] * tauEarly);
            rawLate[i] = Complex.FromPolarCoordinates(1.0, -Math.Tau * grid[i] * tauLate);
        }

        // ±8 grid points is the 1/6-octave window at 96 points per octave. The window of an edge point is clipped by the
        // grid, so the comparison takes only the points whose window is whole.
        const int halfWindowPoints = 8;
        int compared = 0;
        double worstError = 0.0;
        double worstAt = 0.0;
        for (int i = halfWindowPoints; i < early.Count - halfWindowPoints; i++)
        {
            if (early[i].Value is not { } first || late[i].Value is not { } second)
            {
                continue;
            }

            Complex sum = first + second;
            Complex avgEarly = Complex.Zero;
            Complex avgLate = Complex.Zero;
            for (int j = i - halfWindowPoints; j <= i + halfWindowPoints; j++)
            {
                avgEarly += rawEarly[j];
                avgLate += rawLate[j];
            }

            const int windowLength = 2 * halfWindowPoints + 1;
            avgEarly /= windowLength;
            avgLate /= windowLength;

            Complex actual = sum;
            Complex expected = amplitude * (avgEarly + avgLate);
            double error = Math.Max(
                Math.Abs(actual.Real - expected.Real), Math.Abs(actual.Imaginary - expected.Imaginary));
            if (error > worstError)
            {
                worstError = error;
                worstAt = grid[i];
            }

            Assert.True(error < 1e-8,
                $"at {grid[i]:F1} Hz the sum is ({actual.Real:F4}, {actual.Imaginary:F4}) against the " +
                $"reference's ({expected.Real:F4}, {expected.Imaginary:F4})");
            compared++;
        }

        Assert.True(worstError < 1e-8, $"the worst real/imaginary error was {worstError:F4} at {worstAt:F1} Hz");
        Assert.True(compared > 50, $"only {compared} bins carried both readings");
    }

    // ── Criterion 2: the exact cancellation through the solver's candidate ───────────────────────────────────────────

    [Fact]
    public void AnOpposedPair_ThroughTheSolver_ReadsACatastrophicLoss_AndTheCandidateFailsTheDip()
    {
        // Two ways of equal magnitude in exact opposition at every bin, with NO cup in the magnitudes: the crossing
        // detector finds no descent through zero, so the candidate falls in the crossingless branch. The solver must keep
        // the physical cancellation as a catastrophic loss and a failed dip — never the 0 dB of loss that MinimumFinite
        // would give to a discarded −∞.
        JunctionClass junction = JunctionClass.Bass;
        double[] grid = JunctionReader.GridOf(junction);
        var plant = new PointSpectrum(
            Array.AsReadOnly(grid),
            Array.AsReadOnly(Enumerable.Repeat((Complex?)Complex.One, grid.Length).ToArray()),
            Rate);
        var inverted = new PointSpectrum(
            Array.AsReadOnly(grid),
            Array.AsReadOnly(Enumerable.Repeat((Complex?)(-Complex.One), grid.Length).ToArray()),
            Rate);
        var point = new JunctionPoint("p1", new WayPlant("p1", 0.0, plant), new WayPlant("p1", 0.0, inverted));

        var request = new SubSolveRequest(
            Left: new JunctionSide(Array.AsReadOnly(new[] { point })),
            Right: new JunctionSide(Array.AsReadOnly(new[] { point with { PointId = "p6" } })),
            Filters: new SubFilters(null, null, null, null, SubLevelHighDb: 0.0),
            Profile: SyntheticJunction.Profile,
            Front: new FrontBlock(0.0),
            JunctionClass: junction,
            TopN: 1);

        SubSolveResult result = SubIntegrationSolver.Solve(request);

        Assert.NotEmpty(result.Top);

        // The solver is free to ESCAPE the cancellation by inverting the sub — a normal-polarity pair that cancels becomes
        // a summing pair — so the trial reads the candidate in the polarity the plants really cancel in (the POSITIVE
        // shift is what the solver dialled to reach the aligned polarity; the aligned pair is sub + mid with no inversion).
        JunctionScore cancelling = SubIntegrationSolver.EvaluateAt(
            request, frontShiftTicks: 0, subInvert: false, subLevelDb: 0.0, rotation: null);

        // The loss is the catastrophic floor, never 0 dB (the best score a candidate could get).
        Assert.True(double.IsFinite(cancelling.WorstLossDb),
            "the loss of an exactly cancelling pair must be a number, not NaN");
        Assert.True(cancelling.WorstLossDb <= JunctionConstants.SumLossFloorDb + 1e-6,
            $"the opposed pair read {cancelling.WorstLossDb} dB of loss");
        Assert.True(cancelling.WorstLossDb < -100.0, "an exact cancellation is not a 0 dB loss");

        // The dip fails its limit: the candidate is refused, never presented as inside the limit.
        Assert.False(cancelling.MeetsDipLimit, "an exactly cancelling junction passed the dip limit");
        Assert.True(cancelling.MedianDipDb <= JunctionConstants.DipLimitDb,
            $"the Vale of an exactly cancelling junction read {cancelling.MedianDipDb} dB");

        // The isolated Vale metric agrees: it never skips the exactly-zero bin into a shallow reading.
        double dip = JunctionMetrics.DipDb(
            new Complex?[grid.Length].Select(_ => (Complex?)Complex.Zero).ToArray(),
            grid,
            grid.Select(_ => (double?)0.0).ToArray(),
            junction);
        Assert.True(dip <= JunctionConstants.SumLossFloorDb + 1e-6,
            $"a zero sum read a Vale of {dip} dB instead of the floor");
    }

    // ── Criterion 4: the full chain saved and reopened, predicted through PlantOf ────────────────────────────────────

    [Fact]
    public void AFullChainSavedAndReopened_PredictsTheReferenceSumOnTheValidBins()
    {
        // The audit's acceptance test through the production path: a capture taken with the protective high-pass already
        // compensated, a physical DSP high-pass, a PEQ notch and a rotation. The project is SAVED as JSON, REOPENED via
        // ProjectSerializer/ProjectMapper, and its plants are read through PlantOf. The sum of the two ways must reproduce
        // the reference sum on the valid bins — each stage removed exactly once.
        JunctionClass junction = JunctionClass.Bass;
        const double crossingHz = 80.0;
        var physicalHighPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, crossingHz * 0.62);
        var peq = DeclaredPeqBank.Known(new[]
        {
            new DeclaredPeqSlot(1, PeqBandType.Peaking, 180.0, -4.0, 1.2, PeqQConvention.Rbj, false, "usuário")
        });
        // A constant-angle law: the unit rotates by the same phasor at every frequency, which is a verified law of its own
        // and — unlike an all-pass — adds no group delay, so the capture's peak does not move away from the window.
        var rotationFact = new RotationLawFact(
            RotationLawKind.Constant, 1, 1.0, RotationReference.ChannelCrossover, null);
        DeviceProfile profile = SyntheticJunction.Profile.WithFingerprint(
            DeviceFactKeys.RotationLaw, rotationFact, new FitError(0.1, 0.2, 1.0, 2.0));

        var declared = new DeclaredChain(
            HighPass: physicalHighPass,
            RotationDegrees: 45.0,
            RotationReferenceHz: crossingHz,
            PeqBank: peq,
            DelayMs: 0.0,
            GainDb: 0.0);

        IPhaseRotationLaw law = ChainSimulator.LawFor(profile);
        double besselScale = ChainSimulator.BesselCornerScaleOf(profile);
        var processorRate = profile.Grid.ProcessorSampleRateHz;

        // The two plants of the car, on the decision grid: a sub that low-passes and a midbass that high-passes at the
        // crossing.
        double[] grid = JunctionReader.GridOf(junction);
        PointSpectrum subPlant = SyntheticJunction.LowPassPlant(junction, crossingHz, 0.0);
        PointSpectrum midPlant = SyntheticJunction.HighPassPlant(junction, crossingHz, 0.0);

        // Both plants carry the same common delay (20 ms), so every record's peak sits well after the window's 5 ms of
        // pre-roll and BOTH windows are whole — the common delay appears in the reference and in the measurement alike and
        // cannot bias the comparison.
        const double commonDelayMs = 20.0;
        double[] subReferenceIr = ImpulseOf(
            Enumerable.Range(0, grid.Length)
                .Select(i => subPlant[i].Value * Complex.FromPolarCoordinates(1.0, -Math.Tau * grid[i] * commonDelayMs / 1000.0))
                .ToArray(),
            grid, processorRate);
        double[] midReferenceIr = ImpulseOf(
            Enumerable.Range(0, grid.Length)
                .Select(i => midPlant[i].Value * Complex.FromPolarCoordinates(1.0, -Math.Tau * grid[i] * commonDelayMs / 1000.0))
                .ToArray(),
            grid, processorRate);


        // The midbass's CAPTURE is the bare plant run through the DSP's chain in the TIME domain — the cascade of the
        // high-pass, the PEQ and the rotation the device really dialled — exactly as a sweep deconvolution would recover
        // it. Building it that way (instead of laying a spectrum on bins) is what makes the reopen testable: the chain is
        // real, its group delay moves the peak, and dividing it out must give the bare plant back.
        double[] midIr = ConvolveInPlace(midReferenceIr, ChainImpulseOf(declared, processorRate, besselScale, law));
        double[] subIr = subReferenceIr;

        // The project: the car, one round under one configuration version whose channels declare the chains, and the two
        // captures with the protective high-pass already compensated.
        var processing = new CaptureProcessing(new[] { StageIds.ProtectiveHighPass }, processorRate, "preset:steg-ss-dsp12",
            PhaseRotationLaws.RevisionOf(profile));
        var subwoofer = new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0);
        var midbass = new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0);
        var car = new CarSetup(
            Resonalyze.Tuning.ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[] { subwoofer, midbass }));

        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0",
            null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig(
                    "mb-l", 0.0, false, 0.0, physicalHighPass, null, 45.0, null, true, peq)
            }));

        var round = new RoundDocument(RoundId, "v0", processorRate, CaptureSource.Native, DateTimeOffset.UtcNow);
        var captures = new[]
        {
            Capture("cap-sub", "sub", "p1", subIr, processing: processing),
            Capture("cap-mid", "mb-l", "p1", midIr, processing: processing)
        };

        var document = new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "reabertura-juncao",
            Name: "Reabertura",
            CreatedUtc: DateTimeOffset.UtcNow,
            UpdatedUtc: DateTimeOffset.UtcNow,
            Car: car,
            Profile: ProjectMapper.ToProfileState(profile),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[] { version }),
            Rounds: Array.AsReadOnly(new[] { round }),
            Captures: Array.AsReadOnly(captures),
            Variants: Array.Empty<VariantDocument>());

        // Save as JSON and reopen.
        string json = ProjectSerializer.Serialize(document);
        ProjectLoadResult load = ProjectSerializer.Deserialize(json);
        Assert.True(load.IsLoaded, load.Message);
        ProjectDocument reopened = load.Project!;

        DeviceProfile reopenedProfile = ProjectMapper.ToDeviceProfile(reopened.Profile);
        IReadOnlyList<CaptureDocument> reopenedCaptures = ProjectMapper.ToCaptureDocuments(
            ProjectMapper.ToSessionRecords(reopened.Captures, reopened.Car));

        var snapshot = new ProjectSnapshot(
            reopened.Car, reopened.Rounds, reopened.ConfigVersions, Array.Empty<ProtocolCapture>());

        CaptureDocument reopenedSub = Assert.Single(reopenedCaptures, capture => capture.Id == "cap-sub");
        CaptureDocument reopenedMid = Assert.Single(reopenedCaptures, capture => capture.Id == "cap-mid");

        PointSpectrum? subRead = WizardEndpoints.PlantOf(
            snapshot, reopenedCaptures, RoundId, reopenedSub, reopenedProfile, junction, out string? subReason);
        PointSpectrum? midRead = WizardEndpoints.PlantOf(
            snapshot, reopenedCaptures, RoundId, reopenedMid, reopenedProfile, junction, out string? midReason);
        Assert.Null(subReason);
        Assert.Null(midReason);
        Assert.NotNull(subRead);
        Assert.NotNull(midRead);

        // Reapply the saved settings, then compare with the two captured IRs as the preset played them.
        PointSpectrum WithPreset(PointSpectrum plant, CaptureDocument capture)
        {
            DeclaredChain saved = snapshot.DeclaredChainFor(RoundId, capture.ChannelId);
            var chain = new ChannelChain(saved.HighPass, saved.LowPass, saved.PeqBank, saved.Invert, saved.GainDb,
                saved.DelayMs, saved.RotationDegrees, saved.RotationReferenceHz, saved.AllPass);
            return ChainSimulator.Simulate(plant, chain, reopenedProfile.Grid.ProcessorSampleRateHz,
                ChainSimulator.LawFor(reopenedProfile), ChainSimulator.BesselCornerScaleOf(reopenedProfile));
        }

        PointSpectrum subPrediction = WithPreset(subRead, reopenedSub);
        PointSpectrum midPrediction = WithPreset(midRead, reopenedMid);
        PointSpectrum referenceSub = JunctionReader.Read(subIr.Select(x => new Complex(x, 0)).ToArray(), processorRate, junction);
        PointSpectrum referenceMid = JunctionReader.Read(midIr.Select(x => new Complex(x, 0)).ToArray(), processorRate, junction);

        var stale = reopenedMid with { Processing = processing with { RotationLawRevision = "outra-lei" } };
        Assert.Null(WizardEndpoints.PlantOf(snapshot, reopenedCaptures, RoundId, stale, reopenedProfile, junction, out string? mismatch));
        Assert.Contains("revisão", mismatch);

        // The comparison is restricted to the bins the junction's decision really uses: inside the class's crossing
        // window, where both ways carry a level of their own. Two octaves below the crossing one way is nearly a hundred
        // decibels down and the division amplifies the capture's noise there — a difference outside the decision band is a
        // property of the measurement, not of the chain, and no metric reads it.
        double peakReference = 0.0;
        for (int i = 0; i < grid.Length; i++)
        {
            if (referenceSub![i].Value is { } subPeak && referenceMid![i].Value is { } midPeak)
            {
                peakReference = Math.Max(peakReference, (subPeak + midPeak).Magnitude);
            }
        }

        double referenceFloor = peakReference * Math.Pow(10.0, -40.0 / 20.0);
        int compared = 0;
        double worstMagnitude = 0.0;
        double worstPhase = 0.0;
        double worstMagnitudeAt = 0.0;
        for (int i = 0; i < grid.Length; i++)
        {
            if (subPrediction[i].Value is not { } sub || midPrediction[i].Value is not { } mid ||
                referenceSub![i].Value is not { } referenceSubValue ||
                referenceMid![i].Value is not { } referenceMidValue)
            {
                continue;
            }

            Complex reference = referenceSubValue + referenceMidValue;
            if (!(reference.Magnitude >= referenceFloor) ||
                grid[i] < junction.CrossingWindow.Lo || grid[i] > junction.CrossingWindow.Hi)
            {
                continue;
            }

            Complex actual = sub + mid;
            double magnitudeError = Math.Abs(20.0 * Math.Log10(actual.Magnitude / reference.Magnitude));
            double phaseError = Math.Abs(RelativePhaseDegrees(reference, actual));
            if (magnitudeError > worstMagnitude)
            {
                worstMagnitude = magnitudeError;
                worstMagnitudeAt = grid[i];
            }

            worstPhase = Math.Max(worstPhase, phaseError);
            compared++;
        }

        // Both predicted ways now carry the reopened preset.
        // The tolerance covers what the READ itself introduces — the measure window is placed on each capture's own peak,
        // and a chain with group delay moves that peak — never a stage applied twice, which would be many decibels.
        Assert.True(worstMagnitude < 0.3,
            $"the reopened sum differs by up to {worstMagnitude:F3} dB at {worstMagnitudeAt:F1} Hz from the reference " +
            "on the decision band");
        Assert.True(worstPhase < 3.0,
            $"the reopened sum differs by up to {worstPhase:F2}° from the reference on the decision band");
        Assert.True(compared > 50, $"only {compared} bins carried both reopened plants");
    }

    // ── Criterion 5: a mandatory point refused refuses the round, with its ids ──────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThreeSubPointsAndNinePointsPerMidbass_AreAcceptedUnlessAMandatoryCaptureFails(bool refuseLeftP3)
    {
        double[] subIr = ImpulseAt(3_000, 0.5);
        double[] midIr = ImpulseAt(3_500, 0.5);

        var subwoofer = new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0);
        var midbass = new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0);
        var midbassRight = new ChannelSetup("mb-r", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, 95.0);
        var car = new CarSetup(
            Resonalyze.Tuning.ListeningPosition.Driver, SteeringSide.Lhd,
            Array.AsReadOnly(new[] { subwoofer, midbass, midbassRight }));

        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0",
            null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-l", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-r", SyntheticJunction.Profile.Grid.MaxDelayMs, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
            }));

        var round = new RoundDocument(RoundId, "v0", Rate, CaptureSource.Native, DateTimeOffset.UtcNow);
        var captures = new List<CaptureDocument>();
        foreach (string point in new[] { "p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9" })
        {
            if (point is "p1" or "p5" or "p9")
            {
                captures.Add(Capture($"sub-{point}", "sub", point, subIr, 3_000));
            }
            captures.Add(Capture($"ml-{point}", "mb-l", point, midIr, 3_500));
            captures.Add(Capture($"mr-{point}", "mb-r", point, midIr, 3_500));
        }

        if (refuseLeftP3)
        {
            int index = captures.FindIndex(c => c.ChannelId == "mb-l" && c.PointId == "p3");
            captures[index] = captures[index] with { Id = "ml-p3-minphase", PointId = "mb-l-p3", IsMinimumPhase = true };
        }

        var document = new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "rodada-incompleta",
            Name: "Rodada incompleta",
            CreatedUtc: DateTimeOffset.UtcNow,
            UpdatedUtc: DateTimeOffset.UtcNow,
            Car: car,
            Profile: ProjectMapper.ToProfileState(SyntheticJunction.Profile),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[] { version }),
            Rounds: Array.AsReadOnly(new[] { round }),
            Captures: Array.AsReadOnly(captures.ToArray()),
            Variants: Array.Empty<VariantDocument>());

        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        state.LoadDocument(document);

        var result = WizardEndpoints.SubCandidates(new SubCandidatesRequest(), state);

        if (!refuseLeftP3)
        {
            var success = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<SubCandidatesDto>>(result.Result);
            Assert.NotEmpty(success.Value!.Top);
            return;
        }

        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        string detail = System.Text.Json.JsonSerializer.Serialize(problem.ProblemDetails);

        Assert.Contains("p3", detail, StringComparison.Ordinal);
        Assert.Contains("ml-p3-minphase", detail, StringComparison.Ordinal);
        Assert.Contains("incompleta", detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ASuffixedPointOfAnotherChannel_IsNotCanonical_AndAPrefixedOneOfItsOwnIs()
    {
        // "mb-l-p5" is canonical only for the channel "mb-l": a suffix that follows another channel's prefix must not
        // collapse onto p5 (Req. 3.3, 13.15).
        Assert.True(WizardEndpoints.TryCanonicalPoint("mb-l-p5", "mb-l", out string own));
        Assert.Equal("p5", own);

        Assert.False(WizardEndpoints.TryCanonicalPoint("mb-l-p5", "mb-r", out _));
        Assert.False(WizardEndpoints.TryCanonicalPoint("outro-p5", "mb-l", out _));
        Assert.True(WizardEndpoints.TryCanonicalPoint("p5", "mb-l", out string bare));
        Assert.Equal("p5", bare);
    }

    [Fact]
    public void AFrontAlreadyAboveTheCeilingHasNoFeasibleCandidate()
    {
        var request = SyntheticJunction.Request(80, 80);
        var over = request with { Front = new FrontBlock(request.Profile.Grid.MaxDelayMs + 0.001) };
        SubSolveResult result = SubIntegrationSolver.Solve(over);
        Assert.Empty(result.Top);
        Assert.Contains(result.Warnings, warning => warning.Contains("inviável", StringComparison.Ordinal));
    }

    [Fact]
    public void WhenBothFailTheDipTheCloserOneWinsEvenWithinTheNearTieTolerances()
    {
        var far = new RankedCandidate("far", 0, false, 1, 1, 1, -2, -8, false);
        var close = far with { Key = "close", DelayTicks = 20, MedianDipDb = -3.6 };
        Assert.Equal("close", CandidateRanking.Rank(new[] { far, close })[0].Candidate.Key);
    }

    [Fact]
    public void AnInfiniteFrontDelayIsRefusedAsInfeasible_NotThrownByTheGrid()
    {
        // NaN and ±∞ are not delays: the solver must refuse the block with the reason, before ToDelayTicks sees them.
        foreach (double delay in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var request = SyntheticJunction.Request(80, 80);
            SubSolveResult result = SubIntegrationSolver.Solve(request with { Front = new FrontBlock(delay) });
            Assert.Empty(result.Top);
            Assert.Contains(result.Warnings, warning => warning.Contains("inviável", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void AWideContiguousPlateau_TakesOnlyOneOfTheTopPlaces()
    {
        // A gentle Butterworth pair holds the crossing's worst-case width over a run far longer than twice the reach, so
        // the plateau's ticks can sit more than one reach apart — the distance IsDistinct still accepts. Two of them in
        // the Top spent two of the three places on delays that deliver the same junction; the plateau must deliver exactly
        // one, its centre.
        JunctionClass junction = JunctionClass.Bass;
        SubSolveRequest request = GentleEdgeRequest(junction);

        SubSolveResult result = SubIntegrationSolver.Solve(request);
        Assert.Equal(3, result.Top.Count);

        for (int i = 0; i < result.Top.Count; i++)
        {
            for (int j = i + 1; j < result.Top.Count; j++)
            {
                SubCandidate first = result.Top[i];
                SubCandidate second = result.Top[j];
                if (first.SubInvert != second.SubInvert ||
                    Math.Abs(first.SubLevelDb - second.SubLevelDb) > 1e-9 ||
                    Math.Abs(first.MarginOct - second.MarginOct) > 1e-9)
                {
                    continue;
                }

                // The two places share a frontier AND a margin: they are the same plateau only if every delay between them
                // keeps that margin too.
                int low = Math.Min(first.FrontShiftTicks, second.FrontShiftTicks);
                int high = Math.Max(first.FrontShiftTicks, second.FrontShiftTicks);
                bool samePlateau = true;
                for (int tick = low + 1; tick < high; tick++)
                {
                    double margin = SubIntegrationSolver.EvaluateAt(
                        request, tick, first.SubInvert, first.SubLevelDb, null).MarginOct;
                    if (Math.Abs(margin - first.MarginOct) > 1e-9)
                    {
                        samePlateau = false;
                        break;
                    }
                }

                Assert.False(samePlateau,
                    $"places {i} and {j} are the same plateau: ticks {first.FrontShiftTicks} and " +
                    $"{second.FrontShiftTicks} of level {first.SubLevelDb}, margin {first.MarginOct}");
            }
        }
    }

    [Fact]
    public void APlateauTheSharpLeaderHidesBeyondTheWindow_IsStillCollapsedToItsCentre()
    {
        // A sharp leader can fill the first places with ticks that IsDistinct discards as near copies of ONE another, and
        // the plateau that matters then starts BELOW them. A pass that only inspects the first `TopN + 2` entries of the
        // order never reaches it, and the run delivers two of the Top for a single junction: 604 and 622 here are the two
        // ends of one plateau, more than a reach apart, with the leader's own narrow peak ahead of both.
        JunctionClass junction = JunctionClass.Bass;
        SubSolveRequest request = CollapseRequest(junction, subLpHz: 110.0, midHpHz: 60.0, subSlope: 12, midSlope: 12,
            subGainDb: -22.0, midGainDb: -6.0, subDelayMs: 0.08);

        SubSolveResult result = SubIntegrationSolver.Solve(request);
        Assert.Equal(3, result.Top.Count);
        AssertNoSharedPlateau(result, request);
    }

    [Fact]
    public void APlateauWhoseCentreIsNotEligible_KeepsOnlyItsBestRepresentative_AndTheNextPlateauIsStillCollapsed()
    {
        // The plateau [623..648] of level +12 dB has a centre that WORSENS the dip it already carries, so the centre cannot
        // replace the leader. The plateau must still fall back to its best ranked representative — spending ONE place, not
        // the two the old code gave it by aborting the whole pass at the first ineligible centre. The second plateau
        // [649..687] must then be recentred as usual, so the delivered Top never carries two ticks of the same run.
        JunctionClass junction = JunctionClass.Bass;
        SubSolveRequest request = CollapseRequest(junction, subLpHz: 70.0, midHpHz: 100.0, subSlope: 12, midSlope: 18,
            subGainDb: -26.0, midGainDb: 0.0, subDelayMs: 0.82);

        SubSolveResult result = SubIntegrationSolver.Solve(request);
        Assert.Equal(3, result.Top.Count);
        AssertNoSharedPlateau(result, request);
    }

    // Every plateau of a delivered candidate is walked on the solver's own metric and tolerance: two places of one
    // frontier whose delay sits inside the SAME contiguous run of equal Margin deliver the same junction and may not both
    // be spent.
    private static void AssertNoSharedPlateau(SubSolveResult result, SubSolveRequest request)
    {
        for (int i = 0; i < result.Top.Count; i++)
        {
            for (int j = i + 1; j < result.Top.Count; j++)
            {
                SubCandidate first = result.Top[i];
                SubCandidate second = result.Top[j];
                if (first.SubInvert != second.SubInvert ||
                    Math.Abs(first.SubLevelDb - second.SubLevelDb) > 1e-9 ||
                    Math.Abs(first.MarginOct - second.MarginOct) > 1e-9)
                {
                    continue;
                }

                int low = Math.Min(first.FrontShiftTicks, second.FrontShiftTicks);
                int high = Math.Max(first.FrontShiftTicks, second.FrontShiftTicks);
                bool samePlateau = true;
                for (int tick = low + 1; tick < high && samePlateau; tick++)
                {
                    double margin = SubIntegrationSolver
                        .EvaluateAt(request, tick, first.SubInvert, first.SubLevelDb, null).MarginOct;
                    samePlateau = double.IsFinite(margin) && Math.Abs(margin - first.MarginOct) <= 1e-9;
                }

                Assert.False(samePlateau,
                    $"places {i} and {j} are one plateau: ticks {first.FrontShiftTicks} and " +
                    $"{second.FrontShiftTicks} of level {first.SubLevelDb}, margin {first.MarginOct}");
            }
        }
    }

    // A junction whose two ways are steep and badly level-matched: the pass-band of the sum is narrow and the dip is deep,
    // which is what produces a wide plateau whose centre is not eligible and a narrow leader that hides it.
    private static SubSolveRequest CollapseRequest(
        JunctionClass junction, double subLpHz, double midHpHz, int subSlope, int midSlope,
        double subGainDb, double midGainDb, double subDelayMs)
    {
        PointSpectrum sub = SyntheticJunction.LowPassPlant(
            junction, subLpHz, subDelayMs, slope: subSlope, family: CrossoverFilterFamily.Butterworth,
            gainDb: subGainDb);
        PointSpectrum mid = SyntheticJunction.HighPassPlant(
            junction, midHpHz, 0.0, slope: midSlope, family: CrossoverFilterFamily.Butterworth,
            gainDb: midGainDb);
        var point = new JunctionPoint("p1", new WayPlant("p1", 0.0, sub), new WayPlant("p1", 0.0, mid));
        return new SubSolveRequest(
            Left: new JunctionSide(Array.AsReadOnly(new[] { point })),
            Right: JunctionSide.Empty,
            Filters: new SubFilters(null, null, null, null, SubLevelHighDb: 12.0),
            Profile: SyntheticJunction.Profile,
            Front: new FrontBlock(0.0),
            JunctionClass: junction,
            TopN: 3);
    }

    [Fact]
    public void AfterCentringThePlateau_TheDeliveredTopIsStillInTheRankingsOrder()
    {
        // The recentred plateau is NOT forced to the front: it re-enters the junction's own ordering, so the delivered Top
        // reads exactly as CandidateRanking would order those same candidates. Forcing the centre to place 0 (or leaving
        // the old leader ahead of a candidate that beats it) produced a Top whose order disagreed with the ranking — this
        // request reproduces that, with a plateau wide enough for the centring to move the leader.
        JunctionClass junction = JunctionClass.Bass;
        SubSolveRequest request = GentleEdgeRequest(junction, edgeHz: 100.0, subDelayMs: 0.0);

        SubSolveResult result = SubIntegrationSolver.Solve(request);
        Assert.Equal(3, result.Top.Count);

        var delivered = result.Top
            .Select(candidate => new RankedCandidate(
                Key: candidate.FrontShiftTicks.ToString(System.Globalization.CultureInfo.InvariantCulture),
                DelayTicks: candidate.FrontShiftTicks,
                Invert: candidate.SubInvert,
                MarginOct: candidate.MarginOct,
                WorstWidthOct: candidate.WorstWidthOct,
                MedianWidthOct: candidate.MedianWidthOct,
                MedianLossDb: candidate.MedianLossDb,
                MedianDipDb: candidate.MedianDipDb,
                MeetsDipLimit: candidate.MeetsDipLimit,
                PowerSumDb: candidate.PowerSumDb))
            .ToList();

        string[] deliveredOrder = delivered.Select(candidate => candidate.Key).ToArray();
        string[] rankingOrder = CandidateRanking.Rank(delivered)
            .Select(entry => entry.Candidate.Key)
            .ToArray();

        Assert.Equal(rankingOrder, deliveredOrder);
    }

    // A sub and a midbass with gentle Butterworth edges: the crossing's worst-case width holds over a plateau much wider
    // than twice the reach, which is what a duplicated plateau needs to reproduce.
    private static SubSolveRequest GentleEdgeRequest(JunctionClass junction, double edgeHz = 80.0, double subDelayMs = 0.5)
    {
        PointSpectrum sub = SyntheticJunction.LowPassPlant(
            junction, edgeHz, subDelayMs, slope: 6, family: CrossoverFilterFamily.Butterworth);
        PointSpectrum mid = SyntheticJunction.HighPassPlant(
            junction, edgeHz, 0.0, slope: 6, family: CrossoverFilterFamily.Butterworth);
        var point = new JunctionPoint("p1", new WayPlant("p1", 0.0, sub), new WayPlant("p1", 0.0, mid));
        return new SubSolveRequest(
            Left: new JunctionSide(Array.AsReadOnly(new[] { point })),
            Right: JunctionSide.Empty,
            Filters: new SubFilters(null, null, null, null, SubLevelHighDb: 12.0),
            Profile: SyntheticJunction.Profile,
            Front: new FrontBlock(0.0),
            JunctionClass: junction,
            TopN: 3);
    }

    // ── Helpers ────────────────���──────────────────────────────────────────────────────────────────────────────────────

    private static DeviceProfile TransparentProfile() => SyntheticJunction.Profile;

    // A minimal two-channel project — the subwoofer and the left midbass — with both chains declared transparent, so the
    // plants BuildSide produces are the captures themselves, read through the production path.
    private static ProjectSnapshot JunctionProject()
    {
        var subwoofer = new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0);
        var midbass = new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0);
        var car = new CarSetup(
            Resonalyze.Tuning.ListeningPosition.Driver, SteeringSide.Lhd,
            Array.AsReadOnly(new[] { subwoofer, midbass }));
        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0",
            null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-l", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
            }));
        return new ProjectSnapshot(
            car,
            Array.AsReadOnly(new[] { new RoundDocument(RoundId, "v0", Rate, CaptureSource.Native, DateTimeOffset.UtcNow) }),
            Array.AsReadOnly(new[] { version }),
            Array.Empty<ProtocolCapture>());
    }

    private static CaptureDocument Capture(
        string id, string channelId, string pointId, double[] impulse, int? peakIndex = null,
        CaptureProcessing? processing = null)
    {
        int peak = peakIndex ?? JunctionReader.PeakIndex(
            Array.AsReadOnly(impulse.Select(value => new Complex(value, 0.0)).ToArray()));
        return new CaptureDocument(
            Id: id,
            ChannelId: channelId,
            PointId: pointId,
            RoundId: RoundId,
            Kind: CaptureKind.Acoustic,
            Sum: null,
            SampleRateHz: Rate,
            PeakIndex: peak,
            ImpulseFloat32Base64: Float32Base64.Encode(impulse),
            CoherenceFloat32Base64: null,
            HasLoopbackReference: true,
            IsMinimumPhase: false,
            CalibrationApplied: false,
            LowFrequencyHz: 20.0,
            HighFrequencyHz: 20_000.0,
            Source: CaptureSource.Native,
            MicPeakDbfs: null,
            LoopbackPeakDbfs: null,
            Clipping: null,
            Quality: null,
            Distortion: null,
            CreatedUtc: DateTimeOffset.UtcNow,
            Processing: processing);
    }

    private static double[] ImpulseAt(int peak, double value)
    {
        var impulse = new double[65_536];
        impulse[peak] = value;
        return impulse;
    }

    // The impulse response of a declared chain: its complex response sampled on the FFT's own bins and transformed back,
    // so the cascade the capture carries in time is exactly the chain the division will remove.
    private static double[] ChainImpulseOf(
        DeclaredChain chain, int processorRateHz, double besselScale, IPhaseRotationLaw law)
    {
        const int length = 1_048_576;
        var bins = new Complex[length];
        for (int bin = 1; bin < length / 2; bin++)
        {
            double hz = (double)bin * processorRateHz / length;
            Complex value = ChainDeembedder.ChainResponse(new[] { hz }, chain, processorRateHz, besselScale, law)[0];
            bins[bin] = value;
            bins[length - bin] = Complex.Conjugate(value);
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            bins, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        var impulse = new double[length];
        for (int i = 0; i < length; i++)
        {
            impulse[i] = bins[i].Real;
        }

        return impulse;
    }

    // The linear convolution of a record with a chain's impulse, truncated back to the record's own length. The spectral
    // form (both records transformed, multiplied, transformed back) is exact for the band the record holds and costs one
    // pass per capture.
    private static double[] ConvolveInPlace(double[] record, double[] kernel)
    {
        int length = record.Length;
        var signalSpectrum = new Complex[length];
        var kernelSpectrum = new Complex[length];
        for (int i = 0; i < length; i++)
        {
            signalSpectrum[i] = new Complex(record[i], 0.0);
            kernelSpectrum[i] = new Complex(kernel[i], 0.0);
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Forward(
            signalSpectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);
        MathNet.Numerics.IntegralTransforms.Fourier.Forward(
            kernelSpectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        for (int i = 0; i < length; i++)
        {
            signalSpectrum[i] *= kernelSpectrum[i];
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            signalSpectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        var result = new double[length];
        for (int i = 0; i < length; i++)
        {
            result[i] = signalSpectrum[i].Real;
        }

        return result;
    }

    // The impulse of a spectrum on the decision grid: the bins laid on an FFT's own bins and transformed back, so the
    // record carries exactly what the model says at those frequencies.
    //
    // The record is LONG on purpose. The junction's long read window runs from 5 ms before the peak to 500 ms after it, so
    // a record shorter than ~0.5 s has its window clipped — the transform then reads a step at the cut as a broadband
    // smear, and the low bins drift. A 5.5 s record at 192 kHz also puts the FFT's own bin width at 0.18 Hz, so the 96
    // points per octave of the decision grid land on distinct bins even at 20 Hz.
    private static double[] ImpulseOf(Complex?[] spectrum, double[] frequencies, int sampleRateHz)
    {
        const int length = 1_048_576;
        var bins = new Complex[length];
        for (int i = 0; i < frequencies.Length; i++)
        {
            if (spectrum[i] is not { } value)
            {
                continue;
            }

            int bin = (int)Math.Round(frequencies[i] / sampleRateHz * length);
            if (bin <= 0 || bin >= length / 2)
            {
                continue;
            }

            bins[bin] += value;
            bins[length - bin] += Complex.Conjugate(value);
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            bins, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        var impulse = new double[length];
        for (int i = 0; i < length; i++)
        {
            impulse[i] = bins[i].Real;
        }

        return impulse;
    }

    private static int NearestIndex(PointSpectrum spectrum, double hz)
    {
        int best = 0;
        double distance = double.PositiveInfinity;
        for (int i = 0; i < spectrum.Count; i++)
        {
            double current = Math.Abs(spectrum.FrequenciesHz[i] - hz);
            if (current < distance)
            {
                distance = current;
                best = i;
            }
        }

        return best;
    }

    private static double RelativePhaseDegrees(Complex a, Complex b)
    {
        Complex ratio = b * Complex.Conjugate(a);
        return Math.Atan2(ratio.Imaginary, ratio.Real) * 180.0 / Math.PI;
    }
}
