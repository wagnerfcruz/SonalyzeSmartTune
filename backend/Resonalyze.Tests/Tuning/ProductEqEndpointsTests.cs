using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The product EQ's HTTP surface (T22.4): the Auto EQ's review of one channel or a pair, and the manual edit of a
/// channel's bank. Every payload is serialised, so a NaN or Infinity anywhere would fail here.
/// </summary>
public sealed class ProductEqEndpointsTests
{
    private const int SampleRate = 48_000;
    private const string ChannelId = "sub";

    private static WizardSessionState State(out string roundId)
    {
        roundId = "r1";
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project(roundId));
        return state;
    }

    private static ProjectDocument Project(string roundId) =>
        new(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "eq-projeto",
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
                    new ChannelSetup("mb-right", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, null),
                    new ChannelSetup("tw-left", "Tweeter L", 4, ChannelRole.Tweeter, ChannelSide.Left, null)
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
                        new ChannelConfig("mb-right", 0.0, false, 0.0, null, null, null, null, true),
                        new ChannelConfig("tw-left", 0.0, false, 0.0, null, null, null, null, true)
                    }))
            }),
            Rounds: Array.AsReadOnly(new[]
            {
                new RoundDocument(roundId, "v0", SampleRate, CaptureSource.Native,
                    new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
            }),
            Captures: Array.Empty<CaptureDocument>(),
            Variants: Array.Empty<VariantDocument>(),
            MmmObservations: Array.AsReadOnly(new[]
            {
                Observation("mmm-sub", "sub", 0.0),
                Observation("mmm-mb", "mb-left", 1.0),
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
            double value = resonanceDb * DigitalEqualizationResponse.MagnitudeDbAt(
                new PeqBand(90.0, 6.0, 1.0), hz, SampleRate) - 2.0 * Math.Log10(hz / 1_000.0);
            mean.Add(70.0 + value);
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
    public void ReviewingAChannelReturnsTheBandsTheCurvesAndTheErrors()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.Review(new ProductEqReviewRequest(ChannelId: ChannelId), state);

        JsonHttpResult<ProductEqProposalDto> success =
            Assert.IsType<JsonHttpResult<ProductEqProposalDto>>(result.Result);
        ProductEqProposalDto dto = success.Value!;

        Assert.Equal(ChannelId, dto.ChannelId);
        Assert.True(dto.SlotCount > 0);
        Assert.NotEmpty(dto.TotalEqDb);
        Assert.NotEmpty(dto.MaxGainMaskDb);
        Assert.NotNull(dto.RmsErrorBeforeDb);
        Assert.NotNull(dto.RmsErrorAfterDb);

        // Every band carries its own response and its slot, so the Auto PEQ Table can draw each one.
        foreach (ProductEqBandDto band in dto.Bands)
        {
            Assert.True(band.Slot >= 1);
            Assert.NotNull(band.ResponseDb);
            Assert.NotEmpty(band.ResponseDb!);
            Assert.InRange(band.Stage, 0, 2);
        }

        // The whole payload serialises: a NaN anywhere would throw here.
        string json = JsonSerializer.Serialize(dto);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ReviewingAPairReturnsBothSidesAndTheirDifference()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.Review(
            new ProductEqReviewRequest(ChannelId: "mb-left", PairedChannelId: "mb-right"), state);

        JsonHttpResult<ProductEqPairDto> success =
            Assert.IsType<JsonHttpResult<ProductEqPairDto>>(result.Result);
        ProductEqPairDto dto = success.Value!;

        Assert.Equal("mb-left", dto.Left.ChannelId);
        Assert.Equal("mb-right", dto.Right.ChannelId);
        Assert.NotNull(dto.DifferenceBeforeDb);
        Assert.NotNull(dto.DifferenceAfterDb);

        string json = JsonSerializer.Serialize(dto);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
    }

    [Fact]
    public void AChannelWithNoObservationIsRefused()
    {
        // The tweeter has no MMM observation in the fixture: a product EQ without a measurement would be a bank nobody
        // asked for, so the route refuses it.
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.Review(new ProductEqReviewRequest(ChannelId: "tw-left"), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(
            ProductEqEndpoints.NoMeasurementCode,
            (string)problem.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void AnUnknownChannelIsRefused()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.Review(new ProductEqReviewRequest(ChannelId: "nao-existe"), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(
            ProductEqEndpoints.UnknownChannelCode,
            (string)problem.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void AnObservationOfAnotherChannelIsRefused()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.Review(
            new ProductEqReviewRequest(ChannelId: "mb-left", ObservationId: "mmm-sub"), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(
            ProductEqEndpoints.NoMeasurementCode,
            (string)problem.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void AnUnknownBoostPolicyIsRefused()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.Review(
            new ProductEqReviewRequest(ChannelId: ChannelId, BoostPolicy: "Talvez"), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Fact]
    public void TheAllowedPolicyIsHonoured()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.Review(
            new ProductEqReviewRequest(ChannelId: ChannelId, BoostPolicy: "Allowed"), state);

        JsonHttpResult<ProductEqProposalDto> success =
            Assert.IsType<JsonHttpResult<ProductEqProposalDto>>(result.Result);
        Assert.NotNull(success.Value);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The manual edit
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void EditingABankReturnsTheSlotsAndTheirCascade()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.EditBank(
            ChannelId,
            new ProductEqEditRequest(new[]
            {
                new ProductEqSlotEdit(1, "Peaking", 60.0, -4.0, 1.2),
                new ProductEqSlotEdit(2, "LowShelf", 120.0, -2.0, 0.7)
            }),
            state);

        JsonHttpResult<ProductEqBankDto> success =
            Assert.IsType<JsonHttpResult<ProductEqBankDto>>(result.Result);
        ProductEqBankDto dto = success.Value!;

        Assert.Equal(ChannelId, dto.ChannelId);
        Assert.Equal("Known", dto.State);
        Assert.Equal(2, dto.Slots.Count);
        Assert.Equal(60.0, dto.Slots[0].FrequencyHz);
        Assert.Equal(-4.0, dto.Slots[0].GainDb);
        Assert.NotNull(dto.Slots[0].ResponseDb);
        Assert.NotEmpty(dto.TotalEqDb);

        string json = JsonSerializer.Serialize(dto);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptyListConfirmsTheChannelRunsNoPeq()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.EditBank(
            ChannelId, new ProductEqEditRequest(Array.Empty<ProductEqSlotEdit>()), state);

        JsonHttpResult<ProductEqBankDto> success =
            Assert.IsType<JsonHttpResult<ProductEqBankDto>>(result.Result);
        Assert.Equal("ConfirmedEmpty", success.Value!.State);
        Assert.Empty(success.Value.Slots);
    }

    [Fact]
    public void ASlotBeyondTheProfileCountIsRefused()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.EditBank(
            ChannelId,
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(999, "Peaking", 60.0, -4.0, 1.2) }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(
            ProductEqEndpoints.InvalidBankCode,
            (string)problem.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void TwoSlotsWithTheSameNumberAreRefused()
    {
        // The same rule a saved project is read with: a known bank lists each slot once.
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.EditBank(
            ChannelId,
            new ProductEqEditRequest(new[]
            {
                new ProductEqSlotEdit(1, "Peaking", 60.0, -4.0, 1.2),
                new ProductEqSlotEdit(1, "Peaking", 120.0, -3.0, 1.2)
            }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(
            ProductEqEndpoints.InvalidBankCode,
            (string)problem.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void AGainBeyondTheBandRangeIsRefused()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.EditBank(
            ChannelId,
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(1, "Peaking", 60.0, 99.0, 1.2) }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(
            ProductEqEndpoints.InvalidBankCode,
            (string)problem.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void AFrequencyAtOrAboveNyquistIsRefused()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.EditBank(
            ChannelId,
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(1, "Peaking", 200_000.0, -4.0, 1.2) }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(
            ProductEqEndpoints.InvalidBankCode,
            (string)problem.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void ANonPositiveQIsRefused()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.EditBank(
            ChannelId,
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(1, "Peaking", 60.0, -4.0, 0.0) }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(
            ProductEqEndpoints.InvalidBankCode,
            (string)problem.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void AnUnknownBandTypeIsRefused()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.EditBank(
            ChannelId,
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(1, "Notch", 60.0, -4.0, 1.2) }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(
            ProductEqEndpoints.InvalidBankCode,
            (string)problem.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void AnUnknownChannelIsRefusedByTheEdit()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.EditBank(
            "nao-existe",
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(1, "Peaking", 60.0, -4.0, 1.2) }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(
            ProductEqEndpoints.UnknownChannelCode,
            (string)problem.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void TheEditRecordsTheDialledConventionAndTheSource()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.EditBank(
            ChannelId,
            new ProductEqEditRequest(
                new[] { new ProductEqSlotEdit(1, "Peaking", 80.0, -5.0, 2.0) },
                DeclarationSource: "usuário"),
            state);

        JsonHttpResult<ProductEqBankDto> success =
            Assert.IsType<JsonHttpResult<ProductEqBankDto>>(result.Result);

        // The Q convention is the profile's own, and the slot is not bypassed.
        Assert.Equal("Rbj", success.Value!.Slots[0].Convention);
        Assert.False(success.Value.Slots[0].Bypassed);
    }

    [Fact]
    public void ABypassedSlotContributesNothingToTheCascade()
    {
        WizardSessionState state = State(out _);

        var result = ProductEqEndpoints.EditBank(
            ChannelId,
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(1, "Peaking", 80.0, -5.0, 2.0, Bypassed: true) }),
            state);

        JsonHttpResult<ProductEqBankDto> success =
            Assert.IsType<JsonHttpResult<ProductEqBankDto>>(result.Result);

        foreach (double?[] point in success.Value!.TotalEqDb)
        {
            Assert.Equal(0.0, point[1]!.Value, 9);
        }
    }
}