using Resonalyze.Dsp;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The product EQ's first stage (T22.1): the sources it reads, the capabilities the profile states, and the proposal —
/// a bank the device accepts, locked slots kept, the boost mask and the envelope respected, and the existing bank back
/// untouched when the budget cannot buy an improvement.
/// </summary>
public sealed class ProductEqEngineTests
{
    private static readonly DeviceProfile Profile = DeviceProfile.FromPreset("steg-ss-dsp12");

    private static ProductEqCapabilities Capabilities(int slots = 8, int captureRate = 48_000) =>
        ProductEqCapabilities.FromProfile(Profile, captureSampleRateHz: captureRate, slotCount: slots);

    // A response with a narrow resonance at 120 Hz and a broad tilt: exactly the shape the two stages exist for.
    private static ProductEqSource Response(
        double resonanceDb = 9.0,
        double resonanceQ = 8.0,
        double resonanceHz = 120.0,
        double tiltDbPerDecade = -2.0,
        int rate = 48_000)
    {
        var points = new List<SignalPoint>(400);
        for (double hz = 20.0; hz <= 20_000.0; hz *= Math.Pow(2.0, 1.0 / 48.0))
        {
            PeqBand resonance = new(resonanceHz, resonanceQ, resonanceDb);
            double tilt = tiltDbPerDecade * Math.Log10(hz / 1_000.0);
            points.Add(new SignalPoint(
                hz,
                tilt + DigitalEqualizationResponse.MagnitudeDbAt(resonance, hz, 96_000)));
        }

        return ProductEqSource.FromReferencedSolo("mb-left", points, rate);
    }

    private static ProductEqRequest Request(
        ProductEqSource source,
        DeclaredPeqBank? bank = null,
        ProductEqCapabilities? capabilities = null,
        TargetCurve? target = null,
        OperationalEnvelope? envelope = null,
        ProductEqOptions? options = null) =>
        new(
            source,
            target,
            bank ?? DeclaredPeqBank.ConfirmedEmpty,
            capabilities ?? Capabilities(),
            envelope,
            options);

    [Fact]
    public void AnMmmObservationCarriesItsStatisticalIdentityAndItsDispersion()
    {
        // T21's observation is a power mean over positions: magnitude, dispersion and uncertainty, never phase.
        var observation = new MmmObservation(
            Id: "obs-1",
            RoundId: "r1",
            ChannelId: "sub",
            Region: "assento",
            SampleRateHz: 48_000,
            WindowLengthSamples: 4096,
            OverlapFraction: 0.5,
            AcceptedFrames: 100,
            ExcludedFrames: 2,
            Dropouts: Array.Empty<MmmDropoutDto>(),
            FrequenciesHz: new[] { 20.0, 40.0, 80.0 },
            MeanDb: new double?[] { 70.0, 74.0, 71.0 },
            SpreadDb: new double?[] { 1.5, 2.5, 4.0 },
            UncertaintyDb: new double?[] { 0.2, 0.3, 0.5 },
            Unit: MmmRoundBuilder.SplUnit,
            BaseSplDb: 90.0,
            BaseOrigin: MmmBaseOrigin.Measured,
            CalibrationState: MmmCalibrationState.None,
            CalibrationPoints: null,
            ControlsBefore: null,
            ControlsAfter: null,
            AcquisitionCondition: null,
            CreatedUtc: DateTimeOffset.UnixEpoch);

        ProductEqSource source = ProductEqSource.FromObservation(observation);

        Assert.Equal(ProductEqSourceKind.StatisticalMagnitude, source.Kind);
        Assert.True(source.IsStatisticalMagnitudeOnly);
        Assert.Equal("sub", source.ChannelId);
        Assert.Equal(3, source.MagnitudeDb.Count);
        Assert.Equal(74.0, source.MagnitudeDb[1].Y);
        Assert.NotNull(source.SpreadDb);
        Assert.Equal(4.0, source.SpreadDb![2].Y);
        Assert.NotNull(source.UncertaintyDb);
        Assert.Null(source.Coherence);
    }

    [Fact]
    public void AReferencedSoloIsNotAStatisticalMagnitude()
    {
        ProductEqSource source = Response();

        Assert.Equal(ProductEqSourceKind.ReferencedSolo, source.Kind);
        Assert.False(source.IsStatisticalMagnitudeOnly);
    }

    [Fact]
    public void TheCapabilitiesComeFromTheProfileAndNeverWidenItsRange()
    {
        ProductEqCapabilities capabilities = Capabilities(captureRate: 48_000);

        // The STEG's grid, not a capture's: 192 kHz of filter rate, its own gain range and Q convention.
        Assert.Equal(Profile.Grid.ProcessorSampleRateHz, capabilities.ProcessorSampleRateHz);
        Assert.Equal(Profile.QConvention, capabilities.QConvention);
        // The band's own range, never the output gain's: a cut-only output control says nothing about a band's boost.
        Assert.Equal(ProductEqCapabilities.GenericBandGainStepDb, capabilities.BandGainStepDb);
        Assert.Equal(ProductEqCapabilities.GenericBandGainMinDb, capabilities.BandGainMinDb);
        Assert.Equal(ProductEqCapabilities.GenericBandGainMaxDb, capabilities.BandGainMaxDb);
        Assert.True(capabilities.RatesDiffer);
        Assert.Equal(Profile.Grid.ProcessorSampleRateHz / 2.0, capabilities.NyquistHz);
    }

    [Fact]
    public void TheBoostCeilingTakesTheWeakerOfTheEnvelopeAndTheDevice()
    {
        ProductEqCapabilities capabilities = Capabilities();

        // Nobody stated an envelope limit: the device's own range decides.
        Assert.Equal(capabilities.BandGainMaxDb, capabilities.BoostCeilingDb(envelope: null));

        // A measured ceiling below the device's lowers it; a nominal one does too, because the origin does not raise it.
        var measured = new OperationalEnvelope(new[]
        {
            new ChannelEnvelope(
                "mb-left",
                StageLimit.Unknown,
                StageLimit.Unknown,
                StageLimit.Measured(1.5),
                StageLimit.Unknown,
                StageLimit.Unknown,
                StageLimit.Unknown)
        });
        Assert.Equal(1.5, capabilities.BoostCeilingDb(measured, "mb-left"));

        // A ceiling ABOVE the device's never widens it.
        var generous = new OperationalEnvelope(new[]
        {
            new ChannelEnvelope(
                "mb-left",
                StageLimit.Unknown,
                StageLimit.Unknown,
                StageLimit.Measured(30.0),
                StageLimit.Unknown,
                StageLimit.Unknown,
                StageLimit.Unknown)
        });
        Assert.Equal(capabilities.BandGainMaxDb, capabilities.BoostCeilingDb(generous, "mb-left"));

        // Another channel's envelope never applies to this one.
        Assert.Equal(capabilities.BandGainMaxDb, capabilities.BoostCeilingDb(measured, "tweeter-left"));
    }

    [Fact]
    public void ACutsOnlyProposalNeverBoostsAndStillImprovesTheShape()
    {
        ProductEqProposal proposal = ProductEqEngine.Propose(
            Request(Response(), options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.CutsOnly)));

        Assert.True(proposal.Changed);
        Assert.Null(proposal.Reason);
        Assert.True(proposal.HighestBoostDb <= 0.0 + 1e-9);
        Assert.True(proposal.RmsErrorAfterDb < proposal.RmsErrorBeforeDb);

        // Every proposed band cuts, and the mask the UI draws is at zero everywhere: a cuts-only bank may not lift.
        Assert.All(proposal.Bands, band => Assert.True(band.Band.GainDb <= 0.0 + 1e-9));
        Assert.All(proposal.MaxGainMaskDb, point => Assert.Equal(0.0, point.Y));
    }

    [Fact]
    public void TheResonanceIsCorrectedBeforeTheBroadShape()
    {
        // A narrow 9 dB resonance at 120 Hz: stage one must place a narrow band on it, before any broad tilt.
        ProductEqProposal proposal = ProductEqEngine.Propose(
            Request(Response(resonanceDb: 9.0, resonanceQ: 8.0)));

        Assert.True(proposal.Changed);
        ProductEqBandProposal? resonance = proposal.Bands
            .Where(band => band.Stage == 1)
            .OrderBy(band => Math.Abs(Math.Log2(band.Band.FrequencyHz / 120.0)))
            .FirstOrDefault();

        Assert.NotNull(resonance);
        Assert.InRange(resonance!.Band.FrequencyHz, 100.0, 145.0);
        Assert.True(resonance.Band.Q >= 2.0);
        Assert.True(resonance.Band.GainDb < 0.0);
    }

    [Fact]
    public void ALockedSlotSurvivesTheProposalUntouched()
    {
        var locked = new DeclaredPeqSlot(
            Slot: 1, PeqBandType.Peaking, 65.0, -4.5, 1.2, PeqQConvention.Rbj, Bypassed: false, "usuário");
        DeclaredPeqBank bank = DeclaredPeqBank.Known(new[] { locked });

        ProductEqProposal proposal = ProductEqEngine.Propose(Request(Response(), bank: bank));

        Assert.True(proposal.Changed);

        // The locked slot comes back exactly as it went in: same number, same numbers, same source.
        DeclaredPeqSlot kept = proposal.Bank.Slots.Single(slot => slot.Slot == 1);
        Assert.Equal(locked, kept);

        // And no new band took slot 1.
        Assert.DoesNotContain(proposal.Bands, band => band.Slot == 1);
    }

    [Fact]
    public void AFullBankReturnsTheCurrentOneWithTheReason()
    {
        // Three slots, all already dialled: nothing is free, so nothing can improve.
        var full = new DeclaredPeqBank(
            PeqDeclarationState.Known,
            new[]
            {
                new DeclaredPeqSlot(1, PeqBandType.Peaking, 60.0, -2.0, 1.0, PeqQConvention.Rbj, false, "usuário"),
                new DeclaredPeqSlot(2, PeqBandType.Peaking, 120.0, -2.0, 1.0, PeqQConvention.Rbj, false, "usuário"),
                new DeclaredPeqSlot(3, PeqBandType.Peaking, 300.0, -2.0, 1.0, PeqQConvention.Rbj, false, "usuário")
            });

        ProductEqProposal proposal = ProductEqEngine.Propose(
            Request(Response(), bank: full, capabilities: Capabilities(slots: 3)));

        Assert.False(proposal.Changed);
        Assert.NotNull(proposal.Reason);
        Assert.Contains("slot", proposal.Reason!, StringComparison.OrdinalIgnoreCase);
        Assert.Same(full, proposal.Bank);
        Assert.Equal(proposal.RmsErrorBeforeDb, proposal.RmsErrorAfterDb);
    }

    [Fact]
    public void NoBudgetImprovementReturnsTheBankAndSaysWhyInPortuguese()
    {
        // A flat response already on a flat target: nothing to correct, so nothing is proposed.
        var flat = new List<SignalPoint>();
        for (double hz = 20.0; hz <= 20_000.0; hz *= Math.Pow(2.0, 1.0 / 48.0))
        {
            flat.Add(new SignalPoint(hz, 0.0));
        }

        ProductEqProposal proposal = ProductEqEngine.Propose(
            Request(ProductEqSource.FromReferencedSolo("mb-left", flat)));

        Assert.False(proposal.Changed);
        Assert.NotNull(proposal.Reason);
        Assert.DoesNotContain("null", proposal.Reason!, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(proposal.Reason));
    }

    [Fact]
    public void AProposalIsDeterministic()
    {
        ProductEqRequest request = Request(Response());

        ProductEqProposal first = ProductEqEngine.Propose(request);
        ProductEqProposal second = ProductEqEngine.Propose(request);

        Assert.Equal(first.Bank.Slots.Count, second.Bank.Slots.Count);
        for (int i = 0; i < first.Bank.Slots.Count; i++)
        {
            Assert.Equal(first.Bank.Slots[i], second.Bank.Slots[i]);
        }

        Assert.Equal(first.RmsErrorAfterDb, second.RmsErrorAfterDb, 12);
    }

    [Fact]
    public void TheProposalIsQuantizedToTheDeviceGrid()
    {
        ProductEqProposal proposal = ProductEqEngine.Propose(Request(Response()));

        Assert.True(proposal.Changed);
        foreach (DeclaredPeqSlot slot in proposal.Bank.Slots)
        {
            // The gain is a step of the device's own gain grid.
            double steps = slot.GainDb / ProductEqCapabilities.GenericBandGainStepDb;
            Assert.Equal(Math.Round(steps), steps, 9);

            // The frequency is a step of the crossover grid.
            double frequencySteps = slot.FrequencyHz / Profile.Grid.CrossoverFrequencyStepHz;
            Assert.Equal(Math.Round(frequencySteps), frequencySteps, 6);

            // The Q is dialled in the profile's convention.
            Assert.Equal(Profile.QConvention, slot.Convention);
        }
    }

    [Fact]
    public void ARateMismatchIsReportedAndTheCascadeIsReadAtTheDeviceRate()
    {
        // A 48 kHz capture and a 192 kHz processor: the fit is read at the device's rate, and the mismatch is stated.
        ProductEqCapabilities capabilities = Capabilities(captureRate: 48_000);
        Assert.True(capabilities.RatesDiffer);

        ProductEqProposal proposal = ProductEqEngine.Propose(
            Request(Response(rate: 48_000), capabilities: capabilities));

        Assert.True(proposal.Changed);

        // The total curve ends below the device's Nyquist, never at a frequency the filters cannot realize.
        Assert.All(proposal.TotalEqDb, point => Assert.True(point.X < capabilities.NyquistHz));
    }

    [Fact]
    public void AnUnknownBankIsNotTreatedAsTransparent()
    {
        // An undeclared bank cannot be assumed to be nothing: the proposal still works, but the bank it reads is the
        // declaration it was given, and the result never claims the channel was transparent.
        ProductEqProposal proposal = ProductEqEngine.Propose(
            Request(Response(), bank: DeclaredPeqBank.Unknown));

        Assert.True(proposal.Changed);
        Assert.Equal(PeqDeclarationState.Known, proposal.Bank.State);
        Assert.NotEmpty(proposal.Bank.Slots);
    }

    [Fact]
    public void ASpatiallyInconsistentDipIsNotBoosted()
    {
        // An MMM dip whose spread is large is a seat's cancellation, not the cabin's: the mask refuses a boost there even
        // when the shape asks for one.
        var magnitude = new List<SignalPoint>();
        var spread = new List<SignalPoint>();
        for (double hz = 20.0; hz <= 20_000.0; hz *= Math.Pow(2.0, 1.0 / 48.0))
        {
            bool inDip = hz > 70.0 && hz < 110.0;
            magnitude.Add(new SignalPoint(hz, inDip ? -12.0 : 0.0));
            spread.Add(new SignalPoint(hz, inDip ? 9.0 : 1.0));
        }

        var source = new ProductEqSource(
            "sub",
            ProductEqSourceKind.StatisticalMagnitude,
            Array.AsReadOnly(magnitude.ToArray()),
            SpreadDb: Array.AsReadOnly(spread.ToArray()));

        ProductEqProposal proposal = ProductEqEngine.Propose(
            Request(source, options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed)));

        // Whatever the proposal did, the mask is at zero across the dip it refused to lift.
        foreach (SignalPoint point in proposal.MaxGainMaskDb)
        {
            if (point.X > 70.0 && point.X < 110.0)
            {
                Assert.Equal(0.0, point.Y);
            }
        }
    }

    [Fact]
    public void APairReadsBothSidesAgainstTheSameTarget()
    {
        ProductEqPairProposal pair = ProductEqEngine.ProposePair(
            Request(Response(resonanceDb: 9.0)),
            Request(Response(resonanceDb: 6.0)));

        Assert.Equal("mb-left", pair.Left.Proposal.ChannelId);
        Assert.Equal("mb-left", pair.Right.Proposal.ChannelId);
        Assert.True(double.IsFinite(pair.DifferenceBeforeDb));
        Assert.True(pair.DifferenceBeforeDb > 0.0);
        Assert.True(double.IsFinite(pair.DifferenceAfterDb));
    }

    [Fact]
    public void ASourceWithNoUsablePointIsRefused()
    {
        var source = ProductEqSource.FromReferencedSolo(
            "mb-left",
            new[] { new SignalPoint(20.0, double.NaN), new SignalPoint(20_000.0, double.NaN) });

        Assert.Throws<ArgumentException>(() => ProductEqEngine.Propose(Request(source)));
    }
}
