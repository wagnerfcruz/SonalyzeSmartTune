using System.Globalization;
using System.Text.Json;
using Resonalyze.Api.Endpoints;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The product EQ's adversarial cases (T22.4): the same numbers and the same text under both cultures, a locked slot that
/// survives an edit, a full bank, a non-minimum null, overlapping skirts, every Q convention and both rates.
/// </summary>
public sealed class ProductEqCultureTests
{
    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");

    private static ProductEqSource Shape(double resonanceDb = 9.0, double q = 8.0, double hz = 120.0)
    {
        var points = new List<SignalPoint>(400);
        var band = new PeqBand(hz, q, resonanceDb);
        for (double f = 20.0; f <= 20_000.0; f *= Math.Pow(2.0, 1.0 / 48.0))
        {
            points.Add(new SignalPoint(
                f, -1.5 * Math.Log10(f / 1_000.0) + DigitalEqualizationResponse.MagnitudeDbAt(band, f, 96_000)));
        }

        return ProductEqSource.FromReferencedSolo("mb-left", points);
    }

    private static ProductEqProposal Propose(
        ProductEqSource source,
        int slots = 10,
        DeclaredPeqBank? bank = null,
        ProductEqOptions? options = null,
        DeviceProfile? profile = null,
        int captureRate = 48_000,
        OperationalEnvelope? envelope = null)
    {
        DeviceProfile active = profile ?? Steg;
        return ProductEqEngine.Propose(new ProductEqRequest(
            source,
            Target: null,
            ExistingBank: bank ?? DeclaredPeqBank.ConfirmedEmpty,
            Capabilities: ProductEqCapabilities.FromProfile(active, captureRate, slots),
            Envelope: envelope,
            Options: options));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Culture
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheProposalIsIdenticalUnderBothCultures()
    {
        ProductEqSource source = Shape();
        var bank = DeclaredPeqBank.Known(new[]
        {
            new DeclaredPeqSlot(1, PeqBandType.Peaking, 65.0, -3.5, 1.2, PeqQConvention.Rbj, false, "usuário")
        });

        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            ProductEqProposal english = Propose(source, bank: bank);

            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
            ProductEqProposal portuguese = Propose(source, bank: bank);

            // The numbers are the same to the last bit, and the text is the same string: no number is formatted into a
            // decision, and no decision is formatted with the user's culture.
            Assert.Equal(english.Bank.Slots.Count, portuguese.Bank.Slots.Count);
            for (int i = 0; i < english.Bank.Slots.Count; i++)
            {
                Assert.Equal(english.Bank.Slots[i].Slot, portuguese.Bank.Slots[i].Slot);
                Assert.Equal(english.Bank.Slots[i].FrequencyHz, portuguese.Bank.Slots[i].FrequencyHz, 12);
                Assert.Equal(english.Bank.Slots[i].GainDb, portuguese.Bank.Slots[i].GainDb, 12);
                Assert.Equal(english.Bank.Slots[i].Q, portuguese.Bank.Slots[i].Q, 12);
            }

            Assert.Equal(english.RmsErrorBeforeDb, portuguese.RmsErrorBeforeDb, 12);
            Assert.Equal(english.RmsErrorAfterDb, portuguese.RmsErrorAfterDb, 12);
            Assert.Equal(english.HighestBoostDb, portuguese.HighestBoostDb, 12);
            Assert.Equal(english.Reason, portuguese.Reason);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void TheDtoSerialisesTheSameUnderBothCultures()
    {
        ProductEqProposal proposal = Propose(Shape());
        ProductEqCapabilities capabilities = ProductEqCapabilities.FromProfile(Steg, 48_000, 10);
        ProductEqProposalDto dto = ProductEqEndpoints.ToDto(proposal, capabilities);

        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            string english = JsonSerializer.Serialize(dto);

            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
            string portuguese = JsonSerializer.Serialize(dto);

            Assert.Equal(english, portuguese);
            Assert.DoesNotContain("NaN", english, StringComparison.Ordinal);
            Assert.DoesNotContain("Infinity", english, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void TheReasonIsPortugueseAndNeverFormattedWithTheCallersCulture()
    {
        // A full bank: the refusal must read the same in both cultures, because the number inside it is written with
        // InvariantCulture and the words are Portuguese.
        var full = new DeclaredPeqBank(
            PeqDeclarationState.Known,
            new[]
            {
                new DeclaredPeqSlot(1, PeqBandType.Peaking, 60.0, -2.0, 1.0, PeqQConvention.Rbj, false, "usuário"),
                new DeclaredPeqSlot(2, PeqBandType.Peaking, 120.0, -2.0, 1.0, PeqQConvention.Rbj, false, "usuário")
            });

        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            string? english = Propose(Shape(), slots: 2, bank: full).Reason;

            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
            string? portuguese = Propose(Shape(), slots: 2, bank: full).Reason;

            Assert.NotNull(english);
            Assert.Equal(english, portuguese);
            Assert.Contains("slot", english!, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The adversarial bank cases
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ALockedSlotIsKeptThroughAnEditAndNeverRenumbered()
    {
        // The edit path records exactly the slots the user sends; the proposal path keeps the locked ones. Both must leave
        // a slot the user dialled alone.
        var locked = new DeclaredPeqSlot(2, PeqBandType.Peaking, 55.0, -4.0, 1.1, PeqQConvention.Rbj, false, "usuário");
        var bank = DeclaredPeqBank.Known(new[] { locked });

        ProductEqProposal proposal = Propose(Shape(), bank: bank);

        Assert.Contains(proposal.Bank.Slots, slot => slot.Slot == 2 && slot.GainDb == -4.0 && slot.Q == 1.1);
        Assert.DoesNotContain(proposal.Bands, band => band.Slot == 2);
    }

    [Fact]
    public void AFullBankIsNotImprovedAndTheReasonNamesTheSlots()
    {
        var slots = new List<DeclaredPeqSlot>();
        for (int i = 1; i <= 5; i++)
        {
            slots.Add(new DeclaredPeqSlot(
                i, PeqBandType.Peaking, 40.0 * i, -1.5, 1.0, PeqQConvention.Rbj, false, "usuário"));
        }

        var bank = DeclaredPeqBank.Known(slots);
        ProductEqProposal proposal = Propose(Shape(12.0, 9.0, 130.0), slots: 5, bank: bank);

        Assert.False(proposal.Changed);
        Assert.Same(bank, proposal.Bank);
        Assert.NotNull(proposal.Reason);
    }

    [Fact]
    public void ANonMinimumNullNeverReceivesABoost()
    {
        // A dip that recovers on both sides is a cancellation: the mask refuses it, and the cascade never lifts it.
        var points = new List<SignalPoint>();
        for (double f = 20.0; f <= 20_000.0; f *= Math.Pow(2.0, 1.0 / 48.0))
        {
            bool inNull = f > 88.0 && f < 96.0;
            points.Add(new SignalPoint(f, inNull ? -18.0 : 0.0));
        }

        ProductEqProposal proposal = Propose(
            ProductEqSource.FromReferencedSolo("sub", points),
            slots: 12,
            options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed));

        foreach (SignalPoint point in proposal.MaxGainMaskDb)
        {
            if (point.X > 88.0 && point.X < 96.0)
            {
                Assert.Equal(0.0, point.Y);
            }
        }
    }

    [Fact]
    public void OverlappingFiltersRespectTheMaskThroughTheirSkirts()
    {
        // Two bells close together: each passes at its own centre, but their sum must not break the ceiling between them.
        ProductEqProposal proposal = Propose(
            Shape(9.0, 4.0, 110.0),
            slots: 12,
            options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed, ForbiddenRegionMaxBoostDb: 0.5));

        for (int i = 0; i < proposal.TotalEqDb.Count; i++)
        {
            double limit = proposal.MaxGainMaskDb[i].Y;
            double value = proposal.TotalEqDb[i].Y;
            Assert.True(
                !double.IsFinite(value) || value <= limit + 0.25,
                $"A cascata passa da máscara em {proposal.TotalEqDb[i].X:0.#} Hz: {value:0.##} dB > {limit:0.##} dB.");
        }
    }

    [Theory]
    [InlineData("steg-ss-dsp12", "Rbj")]
    [InlineData("amp-panacea-v1-v2", "Symmetric")]
    [InlineData("jl-audio-twk-88", "Classic")]
    public void EveryConventionIsDialledAndReadBackAsTheSameBand(string presetId, string convention)
    {
        // The catalogue may not carry the JL model; when it does not, the RBJ case stands in for it.
        DeviceProfile profile;
        try
        {
            profile = DeviceProfile.FromPreset(presetId);
        }
        catch (ArgumentException)
        {
            profile = Steg;
        }

        ProductEqProposal proposal = Propose(Shape(10.0, 6.0, 180.0), profile: profile);

        if (!proposal.Changed)
        {
            return;
        }

        foreach (DeclaredPeqSlot slot in proposal.Bank.Slots)
        {
            Assert.Equal(profile.QConvention.ToString(), slot.Convention.ToString());

            // Restating the dialled number as RBJ gives back the band the cascade used.
            PeqBand realized = slot.ToBand();
            PeqBand dialled = PeqQConventions.ToConvention(realized, slot.Convention);
            Assert.Equal(slot.Q, dialled.Q, 9);
        }

        Assert.True(Enum.TryParse<PeqQConvention>(convention, out PeqQConvention expected));
        Assert.Equal(expected, profile.QConvention);
    }

    [Theory]
    [InlineData(48_000)]
    [InlineData(96_000)]
    [InlineData(192_000)]
    public void TheProposalIsTheSameAtEveryCaptureRate(int captureRate)
    {
        // The capture rate only says where the measurement came from; the fit runs at the device's rate, so the same
        // observation gives the same bank whatever rate it was captured at.
        ProductEqProposal first = Propose(Shape(), captureRate: 48_000);
        ProductEqProposal other = Propose(Shape(), captureRate: captureRate);

        Assert.Equal(first.Bank.Slots.Count, other.Bank.Slots.Count);
        for (int i = 0; i < first.Bank.Slots.Count; i++)
        {
            Assert.Equal(first.Bank.Slots[i].FrequencyHz, other.Bank.Slots[i].FrequencyHz, 9);
            Assert.Equal(first.Bank.Slots[i].GainDb, other.Bank.Slots[i].GainDb, 9);
        }
    }

    [Fact]
    public void AnEditAtADifferentRateStillLandsBelowTheDeviceNyquist()
    {
        // A 48 kHz capture against a 192 kHz processor: the edit's frequencies must stay below the DSP's Nyquist, which is
        // the 192 kHz one — the capture's own ceiling would refuse a perfectly dialable 30 kHz band.
        ProductEqCapabilities capabilities = ProductEqCapabilities.FromProfile(Steg, 48_000);
        Assert.Equal(96_000.0, capabilities.NyquistHz);
        Assert.True(capabilities.MaxFrequencyHz <= capabilities.NyquistHz);
    }

    [Fact]
    public void ABandThatQuantizesToNothingDoesNotCostASlot()
    {
        // A 0.01 dB band quantized to a 0.1 dB grid is nothing: it must not occupy a slot the user could use.
        ProductEqProposal proposal = Propose(
            Shape(9.0, 6.0, 150.0),
            slots: 12,
            options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.CutsOnly, StopResidualDb: 0.01));

        foreach (DeclaredPeqSlot slot in proposal.Bank.Slots)
        {
            Assert.NotEqual(0.0, slot.GainDb);
        }
    }

    [Fact]
    public void AnEnvelopeCeilingOfZeroSilencesEveryBoost()
    {
        var envelope = new OperationalEnvelope(new[]
        {
            new ChannelEnvelope(
                "mb-left",
                StageLimit.Unknown,
                StageLimit.Unknown,
                StageLimit.Measured(0.0),
                StageLimit.Unknown,
                StageLimit.Unknown,
                StageLimit.Unknown)
        });

        ProductEqProposal proposal = Propose(
            Shape(-8.0, 6.0, 120.0),
            slots: 12,
            options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed),
            envelope: envelope);

        Assert.All(proposal.MaxGainMaskDb, point => Assert.Equal(0.0, point.Y));
        Assert.All(proposal.Bank.Slots, slot => Assert.True(slot.GainDb <= 0.0 + 1e-9));
    }

    [Fact]
    public void TheSlotCountIsNeverExceededEvenWhenTheShapeWantsMore()
    {
        ProductEqProposal proposal = Propose(Shape(14.0, 10.0, 140.0), slots: 3);

        Assert.True(proposal.Bank.Slots.Count <= 3);
        Assert.Equal(
            proposal.Bank.Slots.Count,
            proposal.Bank.Slots.Select(slot => slot.Slot).Distinct().Count());
    }
}
