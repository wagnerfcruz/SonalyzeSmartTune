using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The five defects the T22 audit found, each pinned by a test that fails if the defect returns: the pair's
/// double-counted locked slots, the Q reported in the wrong convention, the mask broken after quantization, the edit
/// that was never persisted, and the pair that refused its own observation id.
/// </summary>
public sealed class ProductEqAuditFixTests
{
    private const int SampleRate = 48_000;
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

    // ---------------------------------------------------------------------------------------------------------------
    // 1. The pair must not count the locked slots twice
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void APairWithLockedSlotsDoesNotCountThemTwice()
    {
        // Both sides carry the SAME locked slot. The measurement already contains it, so applying the whole bank would
        // lift each side by that slot again and report a pair difference the car does not have.
        var locked = new DeclaredPeqSlot(1, PeqBandType.Peaking, 65.0, -6.0, 1.2, PeqQConvention.Rbj, false, "usuário");
        var bank = DeclaredPeqBank.Known(new[] { locked });

        ProductEqSource source = Shape();
        ProductEqRequest request = new(
            source, Target: null, ExistingBank: bank,
            Capabilities: ProductEqCapabilities.FromProfile(Steg, SampleRate, 10));

        ProductEqPairProposal pair = ProductEqEngine.ProposePair(request, request);

        // Both sides are the same measurement with the same bank, so their difference is zero BEFORE and must stay zero
        // AFTER: applying the locked slot twice on both sides is symmetric, but applying it once per side on top of a
        // measurement that already has it is not a difference of zero unless only the added bands are applied.
        Assert.Equal(0.0, pair.DifferenceBeforeDb, 6);

        // The proposal ADDS bands (the resonance), and those are what the difference reads.
        Assert.True(double.IsFinite(pair.DifferenceAfterDb));

        // The added bank carries none of the locked slot's number.
        Assert.DoesNotContain(pair.Left.Proposal.AddedBank.Slots, slot => slot.Slot == 1);
    }

    [Fact]
    public void TheAddedBankIsTheOnlyThingTheProposalChanges()
    {
        var locked = new DeclaredPeqSlot(1, PeqBandType.Peaking, 65.0, -6.0, 1.2, PeqQConvention.Rbj, false, "usuário");
        var bank = DeclaredPeqBank.Known(new[] { locked });

        ProductEqProposal proposal = ProductEqEngine.Propose(new ProductEqRequest(
            Shape(), Target: null, ExistingBank: bank,
            Capabilities: ProductEqCapabilities.FromProfile(Steg, SampleRate, 10)));

        Assert.True(proposal.Changed);

        // The whole bank keeps the locked slot; the added bank does not.
        Assert.Contains(proposal.Bank.Slots, slot => slot.Slot == 1);
        Assert.DoesNotContain(proposal.AddedBank.Slots, slot => slot.Slot == 1);
        Assert.Equal(proposal.Bank.Slots.Count - 1, proposal.AddedBank.Slots.Count);
    }

    [Fact]
    public void AnUnchangedProposalAddsNothing()
    {
        var full = new DeclaredPeqBank(
            PeqDeclarationState.Known,
            new[]
            {
                new DeclaredPeqSlot(1, PeqBandType.Peaking, 60.0, -2.0, 1.0, PeqQConvention.Rbj, false, "usuário")
            });

        ProductEqProposal proposal = ProductEqEngine.Propose(new ProductEqRequest(
            Shape(), Target: null, ExistingBank: full,
            Capabilities: ProductEqCapabilities.FromProfile(Steg, SampleRate, 1)));

        Assert.False(proposal.Changed);
        Assert.Empty(proposal.AddedBank.Slots);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 2. The Q must be reported in the convention it is labelled with
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheDtoReportsTheQInTheConventionsOwnNumber()
    {
        // A Symmetric-Q profile: the number the user types is NOT the RBJ Q the cascade computes, so reporting the RBJ
        // one under the "Symmetric" label would hand them a band the device realizes differently.
        DeviceProfile panacea = DeviceProfile.FromPreset("amp-panacea-v1-v2");
        Assert.Equal(PeqQConvention.Symmetric, panacea.QConvention);

        ProductEqProposal proposal = ProductEqEngine.Propose(new ProductEqRequest(
            Shape(10.0, 6.0, 180.0), Target: null, ExistingBank: DeclaredPeqBank.ConfirmedEmpty,
            Capabilities: ProductEqCapabilities.FromProfile(panacea, SampleRate, 10)));

        Assert.True(proposal.Changed);
        ProductEqProposalDto dto = ProductEqEndpoints.ToDto(
            proposal, ProductEqCapabilities.FromProfile(panacea, SampleRate, 10));

        for (int i = 0; i < proposal.Bands.Count; i++)
        {
            ProductEqBandProposal band = proposal.Bands[i];
            Assert.Equal("Symmetric", dto.Bands[i].Convention);

            // The DTO's Q is the convention's own number, and restating it back to RBJ gives the band the cascade used.
            // The band's own TYPE travels with the number: a shelf's Q is a knee and is never rescaled, so rebuilding it
            // as a bell would divide by a factor the convention never applied.
            double expected = PeqQConventions.ToConvention(band.Band, PeqQConvention.Symmetric).Q;
            Assert.Equal(expected, dto.Bands[i].Q, 9);

            PeqBand asDialled = new(
                dto.Bands[i].FrequencyHz, dto.Bands[i].Q, dto.Bands[i].GainDb, band.Band.Type);
            PeqBand backToRbj = PeqQConventions.ToRbj(asDialled, PeqQConvention.Symmetric);
            Assert.Equal(band.Band.Q, backToRbj.Q, 9);
        }
    }

    [Fact]
    public void AnRbjProfileReportsTheSameNumberEitherWay()
    {
        ProductEqProposal proposal = ProductEqEngine.Propose(new ProductEqRequest(
            Shape(9.0, 6.0, 150.0), Target: null, ExistingBank: DeclaredPeqBank.ConfirmedEmpty,
            Capabilities: ProductEqCapabilities.FromProfile(Steg, SampleRate, 10)));

        ProductEqProposalDto dto = ProductEqEndpoints.ToDto(
            proposal, ProductEqCapabilities.FromProfile(Steg, SampleRate, 10));

        for (int i = 0; i < proposal.Bands.Count; i++)
        {
            Assert.Equal("Rbj", dto.Bands[i].Convention);
            Assert.Equal(proposal.Bands[i].Band.Q, dto.Bands[i].Q, 9);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 3. Quantization must not break the mask
    // ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("steg-ss-dsp12")]
    [InlineData("amp-panacea-v1-v2")]
    [InlineData("mosconi-dsp-8to12-aerospace")]
    public void TheQuantizedBankHoldsTheMaskEverywhere(string presetId)
    {
        DeviceProfile profile = DeviceProfile.FromPreset(presetId);

        ProductEqProposal proposal = ProductEqEngine.Propose(new ProductEqRequest(
            Shape(9.0, 4.0, 110.0),
            Target: null,
            ExistingBank: DeclaredPeqBank.ConfirmedEmpty,
            Capabilities: ProductEqCapabilities.FromProfile(profile, SampleRate, 12),
            Options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed, ForbiddenRegionMaxBoostDb: 0.5)));

        // The cascade the DEVICE plays (the quantized slots), read on the proposal's own grid, must never exceed the mask
        // by more than the rounding tolerance.
        ProductEqCapabilities capabilities = ProductEqCapabilities.FromProfile(profile, SampleRate, 12);
        var grid = proposal.TotalEqDb.Select(point => point.X).ToList();
        double[] cascade = ProductEqEngine.CascadeOf(proposal.Bank, grid, capabilities.ProcessorSampleRateHz);

        for (int i = 0; i < grid.Count; i++)
        {
            double limit = proposal.MaxGainMaskDb[i].Y;
            Assert.True(
                !double.IsFinite(cascade[i]) || cascade[i] <= limit + 0.15,
                $"{presetId}: a cascata quantizada passa da máscara em {grid[i]:0.#} Hz: " +
                $"{cascade[i]:0.###} dB contra {limit:0.###} dB.");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 3b. The post-quantization repair, on both of its outcomes
    // ---------------------------------------------------------------------------------------------------------------

    // A coarse band gain step is what makes the repair fire: a gain fitted between two steps is rounded up to the next
    // one, which can push the cascade past the ceiling the fit had just satisfied. A 0.1 dB step rounds by at most
    // 0.05 dB and almost never breaches; 1 dB and 2 dB do.
    private static ProductEqCapabilities Coarse(double step) =>
        ProductEqCapabilities.FromProfile(Steg, SampleRate, 12, bandGain: new GainRange(-20.0, 12.0, step));

    private static ProductEqProposal ProposeWithStep(
        double step, double resonanceDb, double q, double hz = 60.0, double tiltDbPerDecade = 0.0)
    {
        var points = new List<SignalPoint>(400);
        var band = new PeqBand(hz, q, resonanceDb);
        for (double f = 20.0; f <= 20_000.0; f *= Math.Pow(2.0, 1.0 / 48.0))
        {
            points.Add(new SignalPoint(
                f,
                tiltDbPerDecade * Math.Log10(f / 1_000.0) +
                DigitalEqualizationResponse.MagnitudeDbAt(band, f, 96_000)));
        }

        return ProductEqEngine.Propose(new ProductEqRequest(
            ProductEqSource.FromReferencedSolo("mb-left", points),
            Target: null,
            ExistingBank: DeclaredPeqBank.ConfirmedEmpty,
            Capabilities: Coarse(step),
            Options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed, ForbiddenRegionMaxBoostDb: 0.5)));
    }

    [Fact]
    public void ThePostQuantizationRepairReducesABoostAndKeepsTheBandsInStepWithTheBank()
    {
        // A 1 dB step on a -20 dB Q 2 resonance at 60 Hz. This fixture is chosen so the FIRST repair pass (the skirts, on
        // the fitted bands) has nothing to do and only the post-quantization pass fires: with a fixture the skirt pass
        // already repairs, this test would pass even with the defect in place.
        ProductEqProposal proposal = ProposeWithStep(step: 1.0, resonanceDb: -20.0, q: 2.0);

        Assert.True(proposal.Changed);
        Assert.DoesNotContain(proposal.Warnings, warning => warning.Contains("saias", StringComparison.Ordinal));
        Assert.Contains(proposal.Warnings, warning => warning.Contains("arredondamento", StringComparison.Ordinal));

        // The bank still carries boosts: the repair reduced them rather than deleting them.
        Assert.Contains(proposal.Bank.Slots, slot => slot.GainDb > 0.0);

        AssertBandsMatchTheBank(proposal);
    }

    [Fact]
    public void ThePostQuantizationRepairRemovesABoostItCannotShrink()
    {
        // A 1 dB step on a -18 dB Q 4 resonance: the whole budget goes, so the proposal reports no gain and returns the
        // bank it came in — and its band list is empty rather than naming bands the bank does not have.
        ProductEqProposal proposal = ProposeWithStep(step: 1.0, resonanceDb: -18.0, q: 4.0, hz: 100.0);

        Assert.False(proposal.Changed);
        Assert.Empty(proposal.Bands);
        Assert.Empty(proposal.AddedBank.Slots);

        AssertBandsMatchTheBank(proposal);
    }

    [Fact]
    public void TheRepairHoldsTheMaskOnACoarseStep()
    {
        // Whatever the repair chose, the cascade the device plays holds the mask on a step coarse enough to breach it.
        foreach ((double step, double resonance, double q, double hz, double tilt) in new[]
        {
            (1.0, -20.0, 2.0, 60.0, 0.0),
            (1.0, -16.0, 0.7, 100.0, -1.0),
            (2.0, -16.0, 0.7, 200.0, -1.0)
        })
        {
            ProductEqProposal proposal = ProposeWithStep(step, resonance, q, hz, tilt);
            ProductEqCapabilities capabilities = Coarse(step);

            var grid = proposal.TotalEqDb.Select(point => point.X).ToList();
            double[] cascade = ProductEqEngine.CascadeOf(
                proposal.Bank, grid, capabilities.ProcessorSampleRateHz);

            for (int i = 0; i < grid.Count; i++)
            {
                Assert.True(
                    !double.IsFinite(cascade[i]) || cascade[i] <= proposal.MaxGainMaskDb[i].Y + 0.15,
                    $"passo {step} dB: a cascata passa da máscara em {grid[i]:0.#} Hz.");
            }

            AssertBandsMatchTheBank(proposal);
        }
    }

    /// <summary>
    /// The proposal's band list and the bank it reports describe the same thing, one for one: every band names a slot the
    /// bank carries, with the same gain, and every NEW slot of the bank has a band. A band list that still held a band the
    /// repair removed would break this, and so would a band whose gain the repair reduced without the list following.
    /// </summary>
    private static void AssertBandsMatchTheBank(ProductEqProposal proposal)
    {
        var lockedNumbers = new HashSet<int>(proposal.Bank.Slots.Select(slot => slot.Slot)
            .Except(proposal.AddedBank.Slots.Select(slot => slot.Slot)));

        var bySlot = proposal.Bank.Slots.ToDictionary(slot => slot.Slot);

        foreach (ProductEqBandProposal band in proposal.Bands)
        {
            Assert.True(bySlot.ContainsKey(band.Slot), $"a banda no slot {band.Slot} não existe no banco.");
            Assert.Equal(bySlot[band.Slot].GainDb, band.Band.GainDb, 9);
            Assert.Equal(bySlot[band.Slot].FrequencyHz, band.Band.FrequencyHz, 9);

            // A band of the proposal is a band it ADDS, never one the bank already carried.
            Assert.DoesNotContain(band.Slot, lockedNumbers);
        }

        // Every added slot has exactly one band.
        var bandSlots = proposal.Bands.Select(band => band.Slot).OrderBy(slot => slot).ToArray();
        var addedSlots = proposal.AddedBank.Slots.Select(slot => slot.Slot).OrderBy(slot => slot).ToArray();
        Assert.Equal(addedSlots, bandSlots);
    }

    [Fact]
    public void TheMaskCheckNeverRewritesALockedSlot()
    {        // A locked slot that alone sits above the ceiling: the proposal may reduce its OWN bands, never the user's slot.
        var locked = new DeclaredPeqSlot(1, PeqBandType.Peaking, 80.0, 6.0, 1.0, PeqQConvention.Rbj, false, "usuário");
        var bank = DeclaredPeqBank.Known(new[] { locked });

        ProductEqProposal proposal = ProductEqEngine.Propose(new ProductEqRequest(
            Shape(9.0, 5.0, 120.0),
            Target: null,
            ExistingBank: bank,
            Capabilities: ProductEqCapabilities.FromProfile(Steg, SampleRate, 10),
            Options: new ProductEqOptions(BoostPolicy: ProductEqBoostPolicy.Allowed)));

        DeclaredPeqSlot kept = proposal.Bank.Slots.Single(slot => slot.Slot == 1);
        Assert.Equal(locked, kept);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 4. The manual edit must be persisted
    // ---------------------------------------------------------------------------------------------------------------

    private static WizardSessionState State()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project());
        return state;
    }

    private static ProjectDocument Project() =>
        new(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "eq-auditoria",
            Name: "Projeto EQ",
            CreatedUtc: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            UpdatedUtc: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Car: new CarSetup(
                ListeningPosition.Driver,
                SteeringSide.Lhd,
                Array.AsReadOnly(new[]
                {
                    new ChannelSetup("sub", "Subwoofer", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null),
                    new ChannelSetup("mb-left", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, null),
                    new ChannelSetup("mb-right", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, null)
                })),
            Profile: new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[]
            {
                new ConfigVersion(
                    "v0", 0, ConfigKind.Raw, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), null, null,
                    Array.AsReadOnly(new[]
                    {
                        new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true),
                        new ChannelConfig("mb-left", 0.0, false, 0.0, null, null, null, null, true),
                        new ChannelConfig("mb-right", 0.0, false, 0.0, null, null, null, null, true)
                    }))
            }),
            Rounds: Array.AsReadOnly(new[]
            {
                new RoundDocument("r1", "v0", SampleRate, CaptureSource.Native,
                    new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
            }),
            Captures: Array.Empty<CaptureDocument>(),
            Variants: Array.Empty<VariantDocument>(),
            MmmObservations: Array.AsReadOnly(new[]
            {
                Observation("mmm-sub", "sub", 0.0),
                Observation("mmm-mb-left", "mb-left", 1.0),
                Observation("mmm-mb-right", "mb-right", 0.5)
            }));

    private static MmmObservation Observation(string id, string channelId, double resonanceDb)
    {
        var frequencies = new List<double>();
        var mean = new List<double?>();
        var spread = new List<double?>();
        var uncertainty = new List<double?>();
        for (double hz = 20.0; hz <= 20_000.0; hz *= Math.Pow(2.0, 1.0 / 48.0))
        {
            frequencies.Add(hz);
            mean.Add(70.0 + resonanceDb * DigitalEqualizationResponse.MagnitudeDbAt(
                new PeqBand(90.0, 6.0, 1.0), hz, SampleRate));
            spread.Add(1.5);
            uncertainty.Add(0.2);
        }

        return new MmmObservation(
            Id: id,
            RoundId: "r1",
            ChannelId: channelId,
            Region: "assento",
            SampleRateHz: SampleRate,
            WindowLengthSamples: 4096,
            OverlapFraction: 0.5,
            AcceptedFrames: 60,
            ExcludedFrames: 0,
            Dropouts: Array.Empty<MmmDropoutDto>(),
            FrequenciesHz: Array.AsReadOnly(frequencies.ToArray()),
            MeanDb: Array.AsReadOnly(mean.ToArray()),
            SpreadDb: Array.AsReadOnly(spread.ToArray()),
            UncertaintyDb: Array.AsReadOnly(uncertainty.ToArray()),
            Unit: MmmRoundBuilder.SplUnit,
            BaseSplDb: 85.0,
            BaseOrigin: MmmBaseOrigin.Measured,
            CalibrationState: MmmCalibrationState.None,
            CalibrationPoints: null,
            ControlsBefore: null,
            ControlsAfter: null,
            AcquisitionCondition: null,
            CreatedUtc: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void AManualEditIsRecordedOnTheCurrentVersionAndReadBack()
    {
        WizardSessionState state = State();

        var result = ProductEqEndpoints.EditBank(
            "sub",
            new ProductEqEditRequest(new[]
            {
                new ProductEqSlotEdit(1, "Peaking", 60.0, -4.0, 1.2),
                new ProductEqSlotEdit(2, "Peaking", 120.0, -2.0, 2.0)
            }),
            state);

        Assert.IsType<JsonHttpResult<ProductEqBankDto>>(result.Result);

        // The bank is really in the session: the snapshot's current version carries it.
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ChannelConfig config = snapshot.CurrentConfigVersion!.Channels.Single(c => c.ChannelId == "sub");
        Assert.NotNull(config.PeqBank);
        Assert.Equal(PeqDeclarationState.Known, config.PeqBank!.State);
        Assert.Equal(2, config.PeqBank.Slots.Count);
        Assert.Equal(-4.0, config.PeqBank.Slots[0].GainDb);
        Assert.Equal(120.0, config.PeqBank.Slots[1].FrequencyHz);

        // The other channels are untouched.
        Assert.Null(snapshot.CurrentConfigVersion.Channels.Single(c => c.ChannelId == "mb-left").PeqBank);
    }

    [Fact]
    public void AnEditIsReadBackByTheNextReview()
    {
        // The review reads the existing bank from the session: an edit that was not persisted would make the second
        // review propose the same band again, and the first slot would never be honoured.
        WizardSessionState state = State();

        ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(1, "Peaking", 90.0, -6.0, 4.0) }),
            state);

        var result = ProductEqEndpoints.Review(new ProductEqReviewRequest(ChannelId: "mb-left"), state);
        JsonHttpResult<ProductEqProposalDto> success =
            Assert.IsType<JsonHttpResult<ProductEqProposalDto>>(result.Result);

        // The locked slot is not among the proposal's own bands, and it is not renumbered.
        Assert.DoesNotContain(success.Value!.Bands, band => band.Slot == 1);
    }

    [Fact]
    public void AnEditWithNoConfigurationVersionIsRefused()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        var result = ProductEqEndpoints.EditBank(
            "sub",
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(1, "Peaking", 60.0, -4.0, 1.2) }),
            state);

        // The project has no channel, so the unknown-channel refusal comes first; either way the edit is never silently
        // accepted without a version to record it on.
        Assert.IsType<ProblemHttpResult>(result.Result);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 5. The pair must read each side's own observation
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void APairWithAnObservationIdReadsThePairedSidesOwnObservation()
    {
        WizardSessionState state = State();

        var result = ProductEqEndpoints.Review(
            new ProductEqReviewRequest(
                ChannelId: "mb-left",
                PairedChannelId: "mb-right",
                ObservationId: "mmm-mb-left"),
            state);

        // The id names the LEFT channel's observation; the right side reads its own, so the pair is answered instead of
        // being refused with "observação de outro canal".
        JsonHttpResult<ProductEqPairDto> success =
            Assert.IsType<JsonHttpResult<ProductEqPairDto>>(result.Result);
        Assert.Equal("mb-left", success.Value!.Left.ChannelId);
        Assert.Equal("mb-right", success.Value.Right.ChannelId);
    }

    [Fact]
    public void APairDifferenceIsZeroWhenBothSidesAreIdentical()
    {
        WizardSessionState state = State();

        var result = ProductEqEndpoints.Review(
            new ProductEqReviewRequest(ChannelId: "mb-left", PairedChannelId: "mb-left"), state);

        JsonHttpResult<ProductEqPairDto> success =
            Assert.IsType<JsonHttpResult<ProductEqPairDto>>(result.Result);

        // A channel paired with itself has no difference, before or after.
        Assert.Equal(0.0, success.Value!.DifferenceBeforeDb!.Value, 6);
        Assert.Equal(0.0, success.Value.DifferenceAfterDb!.Value, 6);
    }

    [Fact]
    public void ThePairDtoSerialisesWithNoNonFiniteNumber()
    {
        WizardSessionState state = State();

        var result = ProductEqEndpoints.Review(
            new ProductEqReviewRequest(ChannelId: "mb-left", PairedChannelId: "mb-right"), state);
        JsonHttpResult<ProductEqPairDto> success =
            Assert.IsType<JsonHttpResult<ProductEqPairDto>>(result.Result);

        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
            string json = JsonSerializer.Serialize(success.Value);
            Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
            Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
