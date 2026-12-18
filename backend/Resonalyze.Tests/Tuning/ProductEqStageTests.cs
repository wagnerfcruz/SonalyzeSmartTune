using Resonalyze.Dsp;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The product EQ's physical restrictions (T22.2): the two stages, the profile's own Q conventions, slots, budget and
/// grid, the DSP rate against the capture's, and the boost mask at the CENTRE and through the SKIRTS of overlapping
/// filters.
/// </summary>
public sealed class ProductEqStageTests
{
    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");
    private static readonly DeviceProfile Panacea = DeviceProfile.FromPreset("amp-panacea-v1-v2");
    private static readonly DeviceProfile Mosconi = DeviceProfile.FromPreset("mosconi-dsp-8to12-aerospace");

    private static ProductEqSource Shape(
        double resonanceDb,
        double resonanceQ,
        double resonanceHz,
        double tiltDbPerDecade = -1.5)
    {
        var points = new List<SignalPoint>(400);
        var resonance = new PeqBand(resonanceHz, resonanceQ, resonanceDb);
        for (double hz = 20.0; hz <= 20_000.0; hz *= Math.Pow(2.0, 1.0 / 48.0))
        {
            points.Add(new SignalPoint(
                hz,
                tiltDbPerDecade * Math.Log10(hz / 1_000.0) +
                DigitalEqualizationResponse.MagnitudeDbAt(resonance, hz, 96_000)));
        }

        return ProductEqSource.FromReferencedSolo("mb-left", points);
    }

    private static ProductEqProposal Propose(
        ProductEqSource source,
        DeviceProfile profile,
        int slots = 10,
        int captureRate = 48_000,
        ProductEqOptions? options = null,
        OperationalEnvelope? envelope = null,
        DeclaredPeqBank? bank = null) =>
        ProductEqEngine.Propose(new ProductEqRequest(
            source,
            Target: null,
            ExistingBank: bank ?? DeclaredPeqBank.ConfirmedEmpty,
            Capabilities: ProductEqCapabilities.FromProfile(profile, captureRate, slots),
            Envelope: envelope,
            Options: options));

    // ---------------------------------------------------------------------------------------------------------------
    // The two stages
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheNarrowResonanceIsHandledBeforeTheBroadShape()
    {
        // A 12 dB Q 10 resonance at 140 Hz is fine structure; the tilt is the broad shape. Stage one must take the
        // resonance and stage two must not spend its slots re-fitting it.
        ProductEqProposal proposal = Propose(Shape(12.0, 10.0, 140.0), Steg);

        Assert.True(proposal.Changed);
        Assert.Contains(proposal.Bands, band => band.Stage == 1);
        Assert.All(proposal.Bands.Where(band => band.Stage == 1), band => Assert.True(band.Band.Q >= 2.0));

        ProductEqBandProposal narrowest = proposal.Bands.OrderByDescending(band => band.Band.Q).First();
        Assert.Equal(1, narrowest.Stage);
        Assert.InRange(narrowest.Band.FrequencyHz, 120.0, 165.0);
        Assert.True(narrowest.Band.GainDb < -3.0);
    }

    [Fact]
    public void TheBroadStagePlacesOnlyWideBands()
    {
        ProductEqProposal proposal = Propose(Shape(9.0, 8.0, 120.0), Steg);

        foreach (ProductEqBandProposal band in proposal.Bands.Where(band => band.Stage == 2))
        {
            Assert.True(band.Band.Q <= 3.0 + 1e-9);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Q conventions
    // ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("steg-ss-dsp12")]
    [InlineData("amp-panacea-v1-v2")]
    public void TheDialledNumbersRealizeTheSameCascadeInEveryConvention(string presetId)
    {
        // The fit computes in RBJ; the slot carries the device's own Q. Reading the slot back must give the same band,
        // whatever the convention, or the sheet would dial a filter nobody simulated.
        DeviceProfile profile = DeviceProfile.FromPreset(presetId);
        ProductEqProposal proposal = Propose(Shape(10.0, 6.0, 180.0), profile);

        Assert.True(proposal.Changed);
        foreach (DeclaredPeqSlot slot in proposal.Bank.Slots)
        {
            Assert.Equal(profile.QConvention, slot.Convention);

            // Restating the slot as RBJ gives back a band whose response is the one the cascade used.
            PeqBand realized = slot.ToBand();
            Assert.Equal(slot.FrequencyHz, realized.FrequencyHz, 9);
            Assert.Equal(slot.GainDb, realized.GainDb, 9);

            if (!slot.Bypassed && slot.Type == PeqBandType.Peaking)
            {
                // The RBJ restatement is exact: ToConvention then ToRbj is the identity on Q.
                PeqBand roundTrip = PeqQConventions.ToConvention(realized, slot.Convention);
                Assert.Equal(slot.Q, roundTrip.Q, 9);
            }
        }
    }

    [Fact]
    public void TheClassicConventionNarrowsACutAndWidensABoost()
    {
        // Classic uses the SIGNED gain, so the same Q number means different widths in the two directions. The slot's
        // dialled Q must reflect that, not be copied from the RBJ band.
        var rbj = new PeqBand(120.0, 2.0, -6.0);
        PeqBand classic = PeqQConventions.ToConvention(rbj, PeqQConvention.Classic);
        PeqBand symmetric = PeqQConventions.ToConvention(rbj, PeqQConvention.Symmetric);

        Assert.True(classic.Q < rbj.Q);
        Assert.True(symmetric.Q > rbj.Q);

        var boost = new PeqBand(120.0, 2.0, 6.0);
        Assert.True(PeqQConventions.ToConvention(boost, PeqQConvention.Classic).Q > boost.Q);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Rates: capture against DSP
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ACaptureAt48kHzAgainstADspAt192kHzIsFittedAtTheDeviceRate()
    {
        ProductEqProposal proposal = Propose(Shape(9.0, 8.0, 120.0), Steg, captureRate: 48_000);

        Assert.True(proposal.Changed);

        // The proposal's curve runs to the device's own ceiling, not the capture's: a 48 kHz capture has no reading above
        // 24 kHz, and nothing above it may be claimed.
        double deviceCeiling = Math.Min(20_000.0, Steg.Grid.ProcessorSampleRateHz * 0.49);
        Assert.All(proposal.TotalEqDb, point => Assert.True(point.X <= deviceCeiling + 1e-6));
        Assert.All(proposal.TotalEqDb, point => Assert.True(point.X < Steg.Grid.ProcessorSampleRateHz / 2.0));
    }

    [Theory]
    [InlineData("steg-ss-dsp12", 192_000)]
    [InlineData("amp-panacea-v1-v2", 96_000)]
    [InlineData("mosconi-dsp-8to12-aerospace", 192_000)]
    public void TheProcessorRateIsTheProfilesOwnAndNeverTheCaptures(string presetId, int expectedRate)
    {
        ProductEqCapabilities capabilities =
            ProductEqCapabilities.FromProfile(DeviceProfile.FromPreset(presetId), captureSampleRateHz: 48_000);

        Assert.Equal(expectedRate, capabilities.ProcessorSampleRateHz);
        Assert.True(capabilities.RatesDiffer);
        Assert.Equal(expectedRate / 2.0, capabilities.NyquistHz);
    }

    [Fact]
    public void TheSameBankAtTwoRatesDiffersAboveTheLowerNyquistOnly()
    {
        // A band realized at 96 kHz and at 192 kHz agrees to a tiny fraction of a dB well below either Nyquist, and parts
        // company above the lower one: the rate is part of the arithmetic, not a label. The residual at 1 kHz is the
        // bilinear warp itself (about 2·10⁻⁵ dB here), so it is bounded rather than asserted equal.
        var band = new PeqBand(20_000.0, 3.0, -8.0);
        double at96 = DigitalEqualizationResponse.MagnitudeDbAt(band, 1_000.0, 96_000);
        double at192 = DigitalEqualizationResponse.MagnitudeDbAt(band, 1_000.0, 192_000);
        Assert.InRange(Math.Abs(at96 - at192), 0.0, 0.01);

        // At 30 kHz — above the 96 kHz unit's Nyquist, inside the 192 kHz one's — the two realizations genuinely differ.
        double highAt96 = DigitalEqualizationResponse.MagnitudeDbAt(band, 30_000.0, 96_000);
        double highAt192 = DigitalEqualizationResponse.MagnitudeDbAt(band, 30_000.0, 192_000);
        Assert.True(
            Math.Abs(highAt96 - highAt192) > 0.1,
            $"As duas taxas deveriam divergir em 30 kHz, mas dão {highAt96:0.####} e {highAt192:0.####} dB.");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The boost mask, at the centre and through the skirts
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheFinishedCascadeNeverBreaksTheCeilingAnywhere()
    {
        // Overlapping bands can each pass at their own centre and break the ceiling between them: the skirt repair must
        // hold the SUM, not the individual bands.
        ProductEqProposal proposal = Propose(
            Shape(9.0, 5.0, 100.0),
            Steg,
            slots: 12,
            options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed, ForbiddenRegionMaxBoostDb: 0.5));

        double ceiling = proposal.Bands.Count == 0
            ? 0.0
            : ProductEqCapabilities.FromProfile(Steg).BandGainMaxDb;

        for (int i = 0; i < proposal.TotalEqDb.Count; i++)
        {
            double limit = proposal.MaxGainMaskDb[i].Y;
            double value = proposal.TotalEqDb[i].Y;
            Assert.True(
                !double.IsFinite(value) || value <= limit + 0.25,
                $"A cascata passa da máscara em {proposal.TotalEqDb[i].X:0.#} Hz: " +
                $"{value:0.##} dB contra {limit:0.##} dB.");
        }

        Assert.True(ceiling >= 0.0);
    }

    [Fact]
    public void ANarrowDeepNullIsNeverBoosted()
    {
        // A narrow dip that recovers on BOTH sides within a quarter octave is a cancellation: a boost there digs one seat
        // and lifts another. The mask must refuse it, and the bank must not lift it.
        var points = new List<SignalPoint>(400);
        for (double hz = 20.0; hz <= 20_000.0; hz *= Math.Pow(2.0, 1.0 / 48.0))
        {
            bool inNull = hz > 88.0 && hz < 96.0;
            points.Add(new SignalPoint(hz, inNull ? -18.0 : 0.0));
        }

        ProductEqProposal proposal = Propose(
            ProductEqSource.FromReferencedSolo("sub", points),
            Steg,
            slots: 12,
            options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed));

        foreach (SignalPoint point in proposal.MaxGainMaskDb)
        {
            if (point.X > 88.0 && point.X < 96.0)
            {
                Assert.Equal(0.0, point.Y);
            }
        }

        // And the total cascade does not lift the null's own band either.
        foreach (SignalPoint point in proposal.TotalEqDb)
        {
            if (point.X > 88.0 && point.X < 96.0 && double.IsFinite(point.Y))
            {
                Assert.True(point.Y <= 0.25, $"A cascata levanta {point.Y:0.##} dB no nulo em {point.X:0.#} Hz.");
            }
        }
    }

    [Fact]
    public void ACoherenceBelowTheFloorRefusesTheBoost()
    {
        var magnitude = new List<SignalPoint>();
        var coherence = new List<SignalPoint>();
        for (double hz = 20.0; hz <= 20_000.0; hz *= Math.Pow(2.0, 1.0 / 48.0))
        {
            bool inDip = hz > 55.0 && hz < 75.0;
            magnitude.Add(new SignalPoint(hz, inDip ? -10.0 : 0.0));
            coherence.Add(new SignalPoint(hz, inDip ? 0.1 : 0.95));
        }

        ProductEqProposal proposal = Propose(
            ProductEqSource.FromReferencedSolo(
                "sub", magnitude, 48_000, Array.AsReadOnly(coherence.ToArray())),
            Steg,
            slots: 12,
            options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed, CoherenceFloor: 0.5));

        foreach (SignalPoint point in proposal.MaxGainMaskDb)
        {
            if (point.X > 55.0 && point.X < 75.0)
            {
                Assert.Equal(0.0, point.Y);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Slots, budget and the device grid
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheProposalNeverExceedsTheSlotCountAndNeverReusesALockedNumber()
    {
        var bank = DeclaredPeqBank.Known(new[]
        {
            new DeclaredPeqSlot(1, PeqBandType.Peaking, 45.0, -3.0, 1.0, PeqQConvention.Rbj, false, "usuário"),
            new DeclaredPeqSlot(3, PeqBandType.Peaking, 200.0, -2.0, 1.0, PeqQConvention.Rbj, false, "usuário")
        });

        ProductEqProposal proposal = Propose(Shape(11.0, 9.0, 130.0), Steg, slots: 5, bank: bank);

        Assert.True(proposal.Bank.Slots.Count <= 5);
        Assert.Equal(proposal.Bank.Slots.Count, proposal.Bank.Slots.Select(slot => slot.Slot).Distinct().Count());

        // Both locked slots survive with their own numbers.
        Assert.Equal(-3.0, proposal.Bank.Slots.Single(slot => slot.Slot == 1).GainDb);
        Assert.Equal(-2.0, proposal.Bank.Slots.Single(slot => slot.Slot == 3).GainDb);

        // The new bands took 2, 4 and 5 — never 1 or 3.
        foreach (ProductEqBandProposal band in proposal.Bands)
        {
            Assert.DoesNotContain(band.Slot, new[] { 1, 3 });
        }
    }

    [Fact]
    public void EveryProposedNumberIsOnTheDeviceGridAndInItsConvention()
    {
        ProductEqProposal proposal = Propose(Shape(10.0, 7.0, 160.0), Panacea);

        Assert.True(proposal.Changed);
        ProductEqCapabilities capabilities = ProductEqCapabilities.FromProfile(Panacea);

        foreach (DeclaredPeqSlot slot in proposal.Bank.Slots)
        {
            double steps = slot.GainDb / capabilities.BandGainStepDb;
            Assert.Equal(Math.Round(steps), steps, 6);
            Assert.InRange(slot.GainDb, capabilities.BandGainMinDb, capabilities.BandGainMaxDb);

            double frequencySteps = slot.FrequencyHz / capabilities.FrequencyStepHz;
            Assert.Equal(Math.Round(frequencySteps), frequencySteps, 6);
            Assert.True(slot.FrequencyHz < capabilities.NyquistHz);

            Assert.Equal(Panacea.QConvention, slot.Convention);
            Assert.Equal(PeqQConvention.Symmetric, slot.Convention);
        }
    }

    [Fact]
    public void AProfileWithFewerShapesOnlyGetsTheShapesItDeclares()
    {
        // A processor whose slots realize bells only never receives a shelf, however much the tilt would like one.
        ProductEqCapabilities capabilities = ProductEqCapabilities.FromProfile(
            Steg, 48_000, slotCount: 10, allowedTypes: new[] { PeqBandType.Peaking });

        ProductEqProposal proposal = ProductEqEngine.Propose(new ProductEqRequest(
            Shape(9.0, 6.0, 150.0, tiltDbPerDecade: -3.0),
            Target: null,
            ExistingBank: DeclaredPeqBank.ConfirmedEmpty,
            Capabilities: capabilities));

        Assert.All(proposal.Bank.Slots, slot => Assert.Equal(PeqBandType.Peaking, slot.Type));
    }

    [Fact]
    public void TheEnvelopeCeilingBoundsEveryBand()
    {
        // A measured ceiling of 2 dB: no band may reach above it, whatever the device would accept.
        var envelope = new OperationalEnvelope(new[]
        {
            new ChannelEnvelope(
                "mb-left",
                StageLimit.Unknown,
                StageLimit.Unknown,
                StageLimit.Measured(2.0),
                StageLimit.Unknown,
                StageLimit.Unknown,
                StageLimit.Unknown)
        });

        ProductEqProposal proposal = Propose(
            Shape(-6.0, 6.0, 120.0),
            Steg,
            slots: 12,
            options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed),
            envelope: envelope);

        foreach (DeclaredPeqSlot slot in proposal.Bank.Slots)
        {
            Assert.True(slot.GainDb <= 2.0 + 1e-9, $"A banda em {slot.FrequencyHz:0} Hz chega a {slot.GainDb:0.##} dB.");
        }

        Assert.All(proposal.MaxGainMaskDb, point => Assert.True(point.Y <= 2.0 + 1e-9));
    }

    [Fact]
    public void AnEnvelopeWithNoChannelOfThatIdDoesNotBoundAnything()
    {
        // Another channel's reserve never applies: a 0 dB ceiling on the tweeter must not silence the midbass.
        var envelope = new OperationalEnvelope(new[]
        {
            new ChannelEnvelope(
                "tweeter-left",
                StageLimit.Unknown,
                StageLimit.Unknown,
                StageLimit.Measured(0.0),
                StageLimit.Unknown,
                StageLimit.Unknown,
                StageLimit.Unknown)
        });

        ProductEqProposal bounded = Propose(
            Shape(-6.0, 6.0, 120.0), Steg, slots: 12,
            options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed), envelope: envelope);

        ProductEqProposal unbounded = Propose(
            Shape(-6.0, 6.0, 120.0), Steg, slots: 12,
            options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed));

        Assert.Equal(unbounded.Bank.Slots.Count, bounded.Bank.Slots.Count);
        for (int i = 0; i < bounded.Bank.Slots.Count; i++)
        {
            Assert.Equal(unbounded.Bank.Slots[i].GainDb, bounded.Bank.Slots[i].GainDb, 9);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Budget and the untouched bank
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AFullBankOfLockedSlotsComesBackExactlyAsItWent()
    {
        var slots = new List<DeclaredPeqSlot>();
        for (int slot = 1; slot <= 4; slot++)
        {
            slots.Add(new DeclaredPeqSlot(
                slot, PeqBandType.Peaking, 40.0 * slot, -2.0, 1.0, PeqQConvention.Rbj, false, "usuário"));
        }

        var bank = DeclaredPeqBank.Known(slots);
        ProductEqProposal proposal = Propose(Shape(12.0, 9.0, 130.0), Steg, slots: 4, bank: bank);

        Assert.False(proposal.Changed);
        Assert.Same(bank, proposal.Bank);
        Assert.NotNull(proposal.Reason);
        Assert.Contains("slot", proposal.Reason!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(proposal.Bands);
    }

    [Fact]
    public void ACutsOnlyProposalCannotDigPastTheDevicesOwnFloor()
    {
        ProductEqProposal proposal = Propose(
            Shape(16.0, 8.0, 110.0, tiltDbPerDecade: -4.0),
            Steg,
            slots: 12,
            options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.CutsOnly));

        ProductEqCapabilities capabilities = ProductEqCapabilities.FromProfile(Steg);
        foreach (DeclaredPeqSlot slot in proposal.Bank.Slots)
        {
            Assert.True(slot.GainDb >= capabilities.BandGainMinDb - 1e-9);
            Assert.True(slot.GainDb <= 0.0 + 1e-9);
        }
    }

    [Fact]
    public void TheSameRequestTwiceGivesTheSameBankAndTheSameNumbers()
    {
        ProductEqSource source = Shape(9.0, 7.0, 145.0);

        ProductEqProposal first = Propose(source, Steg);
        ProductEqProposal second = Propose(source, Steg);

        Assert.Equal(first.Bank.Slots.Count, second.Bank.Slots.Count);
        for (int i = 0; i < first.Bank.Slots.Count; i++)
        {
            Assert.Equal(first.Bank.Slots[i].Slot, second.Bank.Slots[i].Slot);
            Assert.Equal(first.Bank.Slots[i].FrequencyHz, second.Bank.Slots[i].FrequencyHz, 9);
            Assert.Equal(first.Bank.Slots[i].GainDb, second.Bank.Slots[i].GainDb, 9);
            Assert.Equal(first.Bank.Slots[i].Q, second.Bank.Slots[i].Q, 9);
        }

        Assert.Equal(first.RmsErrorAfterDb, second.RmsErrorAfterDb, 12);
        Assert.Equal(first.HighestBoostDb, second.HighestBoostDb, 12);
    }

    [Fact]
    public void AnEmptyBankWithNoBudgetSaysSoInsteadOfReturningSilence()
    {
        ProductEqProposal proposal = Propose(Shape(9.0, 6.0, 120.0), Steg, slots: 1);

        // One slot may or may not buy an improvement; either way the result is explicit about which.
        if (!proposal.Changed)
        {
            Assert.NotNull(proposal.Reason);
            Assert.False(string.IsNullOrWhiteSpace(proposal.Reason));
        }
        else
        {
            Assert.Single(proposal.Bank.Slots);
        }
    }
}
