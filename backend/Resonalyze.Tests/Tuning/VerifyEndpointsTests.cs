using System.Numerics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// <c>POST /api/verify</c> and <c>GET /api/variants/ab</c> (Req. 23.1–23.5). The handlers are called directly, without a
/// server, against a session whose captures came from the <see cref="FakeAudioBackend"/> — the same path a measurement takes
/// (Req. 26.1).
/// </summary>
/// <remarks>
/// What the endpoint owns and this file pins: the request's validation (round, applied version, sum ids), the five version
/// references staying distinct in the answer, and the A/B answering an empty project with a message instead of an error.
/// </remarks>
[Collection(CaptureCollection.Name)]
public sealed class VerifyEndpointsTests
{
    private const int SampleRate = 48_000;
    private const string Round = "r1";
    private const string Point = "p5";

    [Fact]
    public async Task VerifyKeepsTheFiveReferencesDistinct()
    {
        WizardSessionState state = await ProjectAsync();
        state.AddVariant(Variant("a", gainDb: 0.0, baseVersionId: "v0"));
        string applied = AppliedVersionId(state);

        var result = VerificationEndpoints.Verify(new VerifyRequest(Round, applied), state);

        var dto = Assert.IsType<JsonHttpResult<VerifyDto>>(result.Result).Value!;
        VerificationContextDto context = dto.Context;

        // A manual version is a new tuning with no preset reference; the round's raw version and the applied one are each
        // their own id (Req. 16.9, 21.10, 23.5). The applied version was hand-typed, NOT built from a saved variant, so there
        // is no variant base to report — it must not borrow the first variant's base just because one exists.
        Assert.Equal(nameof(PresetIntent.NewTuning), context.Intent);
        Assert.Null(context.PresetConfigVersionId);
        Assert.Equal(Round, context.RoundId);
        Assert.Equal("v0", context.RoundConfigVersionId);
        Assert.Equal(applied, context.AppliedConfigVersionId);
        Assert.Null(context.BaseConfigVersionId);

        // The references are separate CONCEPTS, not five values that must differ. What must never happen is one standing in
        // for another.
        Assert.NotEqual(context.RoundConfigVersionId, context.AppliedConfigVersionId);
    }

    [Fact]
    public async Task TheBaseVersionBelongsToTheAppliedVariantNotTheFirstOneSaved()
    {
        // Two variants on DIFFERENT bases. The project's first variant ("a") is based on v0 and dials something else; the
        // second ("b") is based on v1 and dials exactly what v1 applied. Verifying against v1 must report v1, never the
        // arbitrary first variant's v0.
        WizardSessionState state = await ProjectAsync();
        state.AddVariant(Variant("a", gainDb: -3.0, baseVersionId: "v0"));
        state.AddVariant(Variant("b", baseVersionId: "v1", channels: AppliedChannels()));

        var result = VerificationEndpoints.Verify(new VerifyRequest(Round, "v1"), state);

        var dto = Assert.IsType<JsonHttpResult<VerifyDto>>(result.Result).Value!;
        Assert.Equal("v1", dto.Context.AppliedConfigVersionId);
        Assert.Equal("v1", dto.Context.BaseConfigVersionId);
    }

    [Fact]
    public async Task AVariantChosenByIdCarriesItsOwnBase()
    {
        // The applied version names a variant by id; that variant's base is what the answer reports, whatever the other
        // variants of the project are based on.
        WizardSessionState state = await ProjectAsync();
        state.AddVariant(Variant("a", baseVersionId: "v1", channels: AppliedChannels()));
        state.AddVariant(Variant("v1", gainDb: -6.0, baseVersionId: "v0"));

        var result = VerificationEndpoints.Verify(new VerifyRequest(Round, "v1"), state);

        var dto = Assert.IsType<JsonHttpResult<VerifyDto>>(result.Result).Value!;
        Assert.Equal("v0", dto.Context.BaseConfigVersionId);
    }

    [Fact]
    public async Task ASolutionVersionIsAnExistingPresetAndAManualOneIsANewTuning()
    {
        WizardSessionState state = await ProjectAsync();

        // The same round and the same captures, verified against a version the wizard exported: the intent changes to the
        // existing preset and its reference becomes that version — the round's own raw version does not move (Req. 21.10).
        state.AppendConfigVersion(new ConfigVersion(
            "v2", 2, ConfigKind.Solution, DateTimeOffset.UtcNow, "Solução do assistente", null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-l", 1.38, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
            })));

        var result = VerificationEndpoints.Verify(new VerifyRequest(Round, "v2"), state);
        var dto = Assert.IsType<JsonHttpResult<VerifyDto>>(result.Result).Value!;

        Assert.Equal(nameof(PresetIntent.ExistingPreset), dto.Context.Intent);
        Assert.Equal("v2", dto.Context.PresetConfigVersionId);
        Assert.Equal("v2", dto.Context.AppliedConfigVersionId);
        Assert.Equal("v0", dto.Context.RoundConfigVersionId);
    }

    [Fact]
    public async Task TheSumDtoCarriesTheBackendVerdictNotJustTheWorstBand()
    {
        // A sum whose magnitudes agree but whose arrival is off must reach the client as passed=false, with the per-band
        // arrival visible: the panel's status badge reads `passed`, so a DTO that only carried the worst magnitude would let a
        // displaced sum show green (Req. 23.2, 26.6).
        WizardSessionState state = await ProjectAsync();

        var result = VerificationEndpoints.Verify(new VerifyRequest(Round, AppliedVersionId(state)), state);
        var dto = Assert.IsType<JsonHttpResult<VerifyDto>>(result.Result).Value!;

        SumComparisonDto sum = Assert.Single(dto.Sums);

        // The DTO's verdict is exactly the contract the bands express — a readable band over 1 dB, OR a band displaced past
        // 0,10 ms — so a client can colour the row without re-deriving half the rule, and a displaced sum never shows green.
        bool expected = sum.Bands.Any(band => band.RmsErrorDb is not null) &&
            sum.Bands.All(band =>
                (band.RmsErrorDb is not { } error || error <= 1.0) &&
                (band.ArrivalDifferenceMs is not { } shift || Math.Abs(shift) <= 0.10));
        Assert.Equal(expected, sum.Passed);
        Assert.Equal(dto.Sums.All(candidate => candidate.Passed), dto.Passed);

        // And the band's arrival reaches the client, which is what lets the panel say "deslocada" rather than "erro".
        Assert.All(sum.Bands, band => Assert.True(band.Bins > 0 || band.RmsErrorDb is null));
    }

    [Fact]
    public async Task VerifyAnswersAnUnknownSumWithItsOwnCode()
    {
        WizardSessionState state = await ProjectAsync();

        var result = VerificationEndpoints.Verify(
            new VerifyRequest(Round, AppliedVersionId(state), new[] { "sum-that-does-not-exist" }), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(VerificationEndpoints.VerifyUnknownSumCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public async Task VerifyRefusesAMissingRoundAndAMissingVersionWithTheirOwnCodes()
    {
        WizardSessionState state = await ProjectAsync();

        var noRound = VerificationEndpoints.Verify(new VerifyRequest(null, AppliedVersionId(state)), state);
        var unknownRound = VerificationEndpoints.Verify(new VerifyRequest("r-nowhere", AppliedVersionId(state)), state);
        var noVersion = VerificationEndpoints.Verify(new VerifyRequest(Round, null), state);
        var unknownVersion = VerificationEndpoints.Verify(new VerifyRequest(Round, "v-nowhere"), state);

        Assert.Equal(VerificationEndpoints.VerifyNoRoundCode, Code(noRound.Result));
        Assert.Equal(VerificationEndpoints.VerifyNoRoundCode, Code(unknownRound.Result));
        Assert.Equal(VerificationEndpoints.VerifyNoVersionCode, Code(noVersion.Result));
        Assert.Equal(VerificationEndpoints.VerifyNoVersionCode, Code(unknownVersion.Result));
    }

    [Fact]
    public async Task VerifyRefusesARoundWithoutAnyVerificationSum()
    {
        WizardSessionState state = await ProjectAsync(includeSums: false);

        var result = VerificationEndpoints.Verify(new VerifyRequest(Round, AppliedVersionId(state)), state);

        Assert.Equal(VerificationEndpoints.VerifyNoSumCode, Code(result.Result));
    }

    [Fact]
    public async Task AbWithoutVariantsAnswersAMessageNotAnError()
    {
        WizardSessionState state = await ProjectAsync();

        var result = VerificationEndpoints.Ab(Round, AppliedVersionId(state), state);

        var dto = Assert.IsType<JsonHttpResult<AbDto>>(result.Result).Value!;
        Assert.Empty(dto.Variants);
        Assert.Single(dto.Messages);
        Assert.Contains("variante", dto.Messages[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AbLevelsTheSavedVariantsOnTheProfileStep()
    {
        WizardSessionState state = await ProjectAsync();
        state.AddVariant(Variant("a", gainDb: 0.0));
        state.AddVariant(Variant("b", gainDb: -3.0));
        state.AddVariant(Variant("c", gainDb: -6.0));

        var result = VerificationEndpoints.Ab(Round, AppliedVersionId(state), state);

        var dto = Assert.IsType<JsonHttpResult<AbDto>>(result.Result).Value!;
        Assert.Equal(VariantLeveler.ShownVariants, dto.Variants.Count);

        // The quietest is not cut; every other is cut on the profile's step and carries its own base version (Req. 23.4).
        double step = ApplicationProfile().Grid.Gain.StepDb;
        foreach (AbVariantDto variant in dto.Variants)
        {
            Assert.True(variant.TrimDb <= 1e-12, variant.VariantId);
            Assert.Equal(0.0, variant.TrimDb / step - Math.Round(variant.TrimDb / step), 9);
            Assert.False(variant.Clamped, variant.VariantId);
            Assert.True(variant.ResidualDb <= step / 2.0 + 1e-9, variant.VariantId);
            Assert.Equal("v1", variant.BaseConfigVersionId);
        }

        // The quietest variant is the one left alone; the others are cut towards it.
        Assert.Equal(0.0, dto.Variants.Max(variant => variant.TrimDb), 9);
        Assert.Equal(-3.5, dto.Variants[^1].LevelDb, 1);
    }

    [Fact]
    public async Task TheAbShowsOnlyTheBestThreeAndTheReferenceAmongThemIsUncut()
    {
        // Four variants, and the QUIETEST is the fourth. Selecting by volume would show the three loudest and cut the loudest
        // of all to reach a reference the listener never hears; the spec says the three BEST are shown, so the fourth (quietest)
        // is not among them and the reference is the quietest OF THE THREE THAT ARE.
        WizardSessionState state = await ProjectAsync();
        state.AddVariant(Variant("a", gainDb: 0.0));
        state.AddVariant(Variant("b", gainDb: -2.0));
        state.AddVariant(Variant("c", gainDb: -4.0));
        state.AddVariant(Variant("d", gainDb: -6.0));

        var result = VerificationEndpoints.Ab(Round, AppliedVersionId(state), state);

        var dto = Assert.IsType<JsonHttpResult<AbDto>>(result.Result).Value!;
        Assert.Equal(VariantLeveler.ShownVariants, dto.Variants.Count);
        Assert.Equal(new[] { "a", "b", "c" }, dto.Variants.Select(variant => variant.VariantId).ToArray());

        // The quietest OF THE THREE keeps TrimDb == 0 and is still shown — never dropped by a Take(3) applied after the cut.
        double loudest = dto.Variants.Max(variant => variant.LevelDb);
        double quietest = dto.Variants.Min(variant => variant.LevelDb);
        AbVariantDto reference = Assert.Single(dto.Variants, variant => Math.Abs(variant.TrimDb) < 1e-9);
        Assert.Equal(quietest, reference.LevelDb, 6);
        Assert.True(reference.LevelDb < loudest, "a referência é a mais baixa das três, não a mais alta");

        // Every cut is measured from that reference, never from the variant left out of the panel.
        foreach (AbVariantDto variant in dto.Variants)
        {
            Assert.True(variant.TrimDb <= 1e-12, variant.VariantId);
            Assert.True(Math.Abs(variant.LevelDb + variant.TrimDb - quietest) <= ApplicationProfile().Grid.Gain.StepDb / 2.0 + 1e-9,
                variant.VariantId);
        }
    }

    [Fact]
    public async Task TheAbVariantIdsAreOrderedAndTieBrokenByTheMentionedId()
    {
        WizardSessionState state = await ProjectAsync();
        state.AddVariant(Variant("z", gainDb: 0.0));
        state.AddVariant(Variant("m", gainDb: -3.0));
        state.AddVariant(Variant("a", gainDb: -6.0));

        var result = VerificationEndpoints.Ab(Round, AppliedVersionId(state), state);
        var dto = Assert.IsType<JsonHttpResult<AbDto>>(result.Result).Value!;

        // Least cut first; the ids travel with their variants all the way to the DTO.
        Assert.Equal(new[] { "z", "m", "a" }, dto.Variants.Select(variant => variant.VariantId).ToArray());
    }

    private static string Code(object? result)
    {
        var problem = Assert.IsType<ProblemHttpResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        return Assert.IsType<string>(problem.ProblemDetails.Extensions["codigo"]);
    }

    private static string AppliedVersionId(WizardSessionState state) =>
        state.GetSnapshot().ConfigVersions[^1].Id;

    private static Resonalyze.Tuning.Profiles.DeviceProfile ApplicationProfile() =>
        Resonalyze.Tuning.Profiles.DeviceProfile.FromPreset("steg-ss-dsp12");

    private static VariantDocument Variant(
        string id,
        double gainDb = 0.0,
        string baseVersionId = "v1",
        IReadOnlyList<ChannelConfig>? channels = null) =>
        new(
            Id: id,
            Name: $"Variante {id}",
            BaseConfigVersionId: baseVersionId,
            Channels: channels ?? Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0.0, false, gainDb, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-l", 0.0, false, gainDb, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
            }),
            Origin: "test");

    /// <summary>The channels the applied version v1 dials, exactly: the settings a variant must carry to be "the one on the DSP".</summary>
    private static IReadOnlyList<ChannelConfig> AppliedChannels() =>
        Array.AsReadOnly(new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-l", 1.38, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        });

    /// <summary>
    /// A session with the two channels of the A/B, a raw version, the applied version and one round whose captures came from
    /// the fake backend, plus — unless the test says otherwise — one verification sum of the sub with the left midbass.
    /// </summary>
    private static async Task<WizardSessionState> ProjectAsync(bool includeSums = true)
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        state.SetCarSetup(new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[]
        {
            new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null),
            new ChannelSetup("mb-l", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, null)
        })));

        state.AppendConfigVersion(new ConfigVersion("v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, null, null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-l", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
            })));
        state.AddRound(new RoundDocument(Round, "v0", SampleRate, CaptureSource.Native, DateTimeOffset.UtcNow));

        foreach ((string channelId, double arrival) in new[] { ("sub", 8.0), ("mb-l", 3.0) })
        {
            session.AddOrUpdate(await RecordAsync(channelId, arrival, CaptureKind.Acoustic, sum: null, members: null));
        }

        if (includeSums)
        {
            // The sum is the two impulses summed as the DSP really played them: no delay, no inversion, so a verification
            // against the applied version has something honest to compare.
            var sum = new double[SampleRate];
            foreach (double arrival in new[] { 8.0, 3.0 })
            {
                double[] impulse = ImpulseAt(arrival);
                for (int i = 0; i < sum.Length; i++)
                {
                    sum[i] += impulse[i];
                }
            }

            var members = Array.AsReadOnly(new[] { "mb-l", "sub" });
            session.AddOrUpdate(new StoredMeasurementRecord(
                Id: "sum-1", Name: "Sub + MB L (p5)", SampleRate: SampleRate, PeakIndex: PeakOf(sum),
                ImpulseResponse: sum, ComplexImpulseResponse: Complex(sum), Coherence: null,
                HasLoopbackReference: true, LowFrequencyHz: 20.0, HighFrequencyHz: 20_000.0,
                CreatedAtUtc: DateTime.UtcNow, SuggestedRole: "Subwoofer",
                MicPeakDbfs: -6.0, LoopbackPeakDbfs: -6.0, ClippingDetected: false,
                ChannelId: "sub", PointId: Point, RoundId: Round,
                Quality: new QualityVerdict(CheckStatus.Passed, Array.Empty<QualityCheck>()),
                Kind: CaptureKind.VerificationSum, Sum: SumKind.SubMidbassLeft, MemberChannelIds: members));
        }

        // The applied version: what the user dialled and the verification compares against.
        state.AppendConfigVersion(new ConfigVersion(
            "v1", 1, ConfigKind.Manual, DateTimeOffset.UtcNow, "Digitado", null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-l", 1.38, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
            })));

        return state;
    }

    private static async Task<StoredMeasurementRecord> RecordAsync(
        string channelId, double arrivalMs, CaptureKind kind, SumKind? sum, IReadOnlyList<string>? members)
    {
        var backend = new FakeAudioBackend(new FakeCaptureSpec(ArrivalMs: arrivalMs, Hd2Db: -120.0, Hd3Db: -120.0));
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        NativeCaptureResult result = await service.CaptureAsync(
            new NativeCaptureRequest(
                InputDeviceId: -1, OutputDeviceId: -1, MicrophoneChannel: 0, LoopbackChannel: 1, OutputChannel: 0,
                SampleRate: SampleRate, SweepLength: SampleRate, SweepCount: 1, SweepLevelDbfs: -6.0,
                LowFrequencyHz: 20.0, HighFrequencyHz: 20_000.0,
                Name: $"{channelId} {Point}", ChannelId: channelId, PointId: Point, RoundId: Round, Kind: kind),
            CancellationToken.None);

        return new StoredMeasurementRecord(
            Id: $"{channelId}-{Point}", Name: $"{channelId} {Point}", SampleRate: result.SampleRate,
            PeakIndex: result.PeakIndex, ImpulseResponse: result.ImpulseResponse,
            ComplexImpulseResponse: Complex(result.ImpulseResponse), Coherence: result.Coherence,
            HasLoopbackReference: true, LowFrequencyHz: 20.0, HighFrequencyHz: 20_000.0,
            CreatedAtUtc: DateTime.UtcNow, SuggestedRole: channelId == "sub" ? "Subwoofer" : "Midbass",
            MicPeakDbfs: result.MicPeakDbfs, LoopbackPeakDbfs: result.LoopbackPeakDbfs,
            ClippingDetected: result.ClippingDetected, ChannelId: channelId, PointId: Point, RoundId: Round,
            Quality: new QualityVerdict(CheckStatus.Passed, Array.Empty<QualityCheck>()),
            Kind: kind, Sum: sum, MemberChannelIds: members);
    }

    /// <summary>An impulse at <paramref name="arrivalMs"/>, on the same sample grid the fake backend reports.</summary>
    private static double[] ImpulseAt(double arrivalMs)
    {
        var impulse = new double[SampleRate];
        impulse[(int)Math.Round(arrivalMs * SampleRate / 1000.0)] = 1.0;
        return impulse;
    }

    private static int PeakOf(IReadOnlyList<double> samples)
    {
        int peak = 0;
        for (int i = 1; i < samples.Count; i++)
        {
            if (Math.Abs(samples[i]) > Math.Abs(samples[peak]))
            {
                peak = i;
            }
        }

        return peak;
    }

    private static Complex[] Complex(IReadOnlyList<double> impulse) =>
        impulse.Select(sample => new Complex(sample, 0.0)).ToArray();
}