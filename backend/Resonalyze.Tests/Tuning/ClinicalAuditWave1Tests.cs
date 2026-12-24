using System.Buffers.Binary;
using System.Numerics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Export;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Refinement;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Clinical audit Wave 1 regression tests covering N01 (mechanical driver protection across all paths),
/// N02 (immutability of measured configuration versions on PEQ edits), and N04 (incomplete verification cannot pass).
/// </summary>
public sealed class ClinicalAuditWave1Tests
{
    private const int SampleRate = 48_000;
    private static readonly DateTimeOffset Now = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");

    // ===============================================================================================================
    // N01 — PROTEÇÃO MECÂNICA DE DRIVERS EM TODOS OS CAMINHOS
    // ===============================================================================================================

    [Fact]
    public void N01_CarFsIsEnforcedWithoutEnvelopeMap()
    {
        CarSetup car = new(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("mb-left", "Midbass L", 1, ChannelRole.Midbass, ChannelSide.Left, 70.0, FsHz: 50.0)
            });

        // Counterexample from audit: Fs = 50 Hz in CarSetup, GainStageMap = null, LR24 floor = 2 * 50 = 100 Hz.
        ResolvedDriverFs resolved = DriverProtection.ResolveFs("mb-left", car, envelopeMap: null);
        Assert.True(resolved.EffectiveFsHz is not null);
        Assert.Equal(50.0, resolved.EffectiveFsHz);
        Assert.False(resolved.SourcesDisagree);

        var current = new ChannelConfig(
            "mb-left", 0.0, false, 0.0,
            HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 110.0),
            LowPass: null, RotationDegrees: null, AllPass: null, FiltersDeclared: true,
            PeqBank: DeclaredPeqBank.ConfirmedEmpty);

        RefinementCandidateContext context = BuildRefinementContext(car, current, envelopeMap: null);

        // Candidate 80 Hz LR24 (< 100 Hz floor) must be rejected even when EnvelopeMap is null.
        ChannelConfig moved = RefinementCandidateBuilder.MovedHighPass(current, 80.0, context);
        Assert.Equal(110.0, moved.HighPass!.FrequencyHz);
        Assert.False(RefinementCandidateBuilder.HighPassAllowed(
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0), "mb-left", car, map: null));
    }

    [Fact]
    public void N01_EnvelopeFsIsEnforcedWithoutCarFs()
    {
        CarSetup car = new(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("mb-left", "Midbass L", 1, ChannelRole.Midbass, ChannelSide.Left, 70.0, FsHz: null)
            });
        GainStageMap envelopeMap = EnvelopeMapWithDriverFs("mb-left", 55.0);

        ResolvedDriverFs resolved = DriverProtection.ResolveFs("mb-left", car, envelopeMap);
        Assert.True(resolved.EffectiveFsHz is not null);
        Assert.Equal(55.0, resolved.EffectiveFsHz);

        ProjectSnapshot snapshot = new(car, Array.Empty<RoundDocument>(), Array.Empty<ConfigVersion>(), Array.Empty<ProtocolCapture>());
        // Through the production entry point, so the map is proven to reach the planner.
        IReadOnlyDictionary<string, double> plannerFs = WizardPlannerInputs.Build(
            new WizardInputs(snapshot, "r1", null, Steg, ListeningPosition.Driver, false, EnvelopeMap: envelopeMap),
            Array.Empty<WizardWay>(), subWay: null, Array.Empty<WizardWay>(), Array.Empty<CaptureDocument>()).FsHzByChannel!;
        Assert.True(plannerFs.TryGetValue("mb-left", out double resolvedPlannerFs));
        Assert.Equal(55.0, resolvedPlannerFs);

        // Floor for LR24 at 55 Hz is 110 Hz; 90 Hz must be refused in both refinement and export.
        Assert.False(RefinementCandidateBuilder.HighPassAllowed(
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 90.0), "mb-left", car, envelopeMap));

        ConfigVersion unsafeVersion = new(
            "v1", 1, ConfigKind.Manual, Now, null, null,
            new[]
            {
                new ChannelConfig(
                    "mb-left", 0.0, false, 0.0,
                    HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 90.0),
                    LowPass: null, RotationDegrees: null, AllPass: null, FiltersDeclared: true,
                    PeqBank: DeclaredPeqBank.ConfirmedEmpty)
            });

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() =>
            DspExporter.Export(unsafeVersion, Steg, car, DspExporter.Format("equalizer-apo"), revision: null, envelopeMap));
        Assert.Equal(DspExportCodes.DriverProtectionCode, refusal.Code);
    }

    [Fact]
    public void N01_HigherValidFsWinsWhenSourcesDisagree()
    {
        CarSetup car = new(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("mb-left", "Midbass L", 1, ChannelRole.Midbass, ChannelSide.Left, 70.0, FsHz: 50.0)
            });
        GainStageMap envelopeMap = EnvelopeMapWithDriverFs("mb-left", 65.0);

        ResolvedDriverFs resolved = DriverProtection.ResolveFs("mb-left", car, envelopeMap);
        Assert.True(resolved.EffectiveFsHz is not null);
        Assert.True(resolved.SourcesDisagree);
        Assert.Equal(65.0, resolved.EffectiveFsHz);
        Assert.False(string.IsNullOrWhiteSpace(resolved.Warning));

        // 120 Hz LR24 would pass for 50 Hz (floor 100 Hz) but fails for 65 Hz (floor 130 Hz).
        Assert.False(DriverProtection.IsSafeHighPass(
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 120.0), resolved.EffectiveFsHz, ChannelRole.Midbass));
        Assert.True(DriverProtection.IsSafeHighPass(
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 130.0), resolved.EffectiveFsHz, ChannelRole.Midbass));

        // Non-finite or non-positive values must be ignored as invalid sources.
        CarSetup invalidCar = new(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("mb-left", "Midbass L", 1, ChannelRole.Midbass, ChannelSide.Left, 70.0, FsHz: double.NaN)
            });
        ResolvedDriverFs ignoredInvalid = DriverProtection.ResolveFs("mb-left", invalidCar, envelopeMap);
        Assert.Equal(65.0, ignoredInvalid.EffectiveFsHz);
        Assert.False(ignoredInvalid.SourcesDisagree);
    }

    [Fact]
    public void N01_UnsafeHighPassCannotBePublishedOrExported()
    {
        CarSetup car = new(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("tw-left", "Tweeter L", 1, ChannelRole.Tweeter, ChannelSide.Left, 60.0, FsHz: 1_200.0)
            });

        // LR24 floor for tweeter Fs = 1200 Hz is 2400 Hz; 1800 Hz is unsafe.
        ConfigVersion unsafeVersion = new(
            "v1", 1, ConfigKind.Manual, Now, null, null,
            new[]
            {
                new ChannelConfig(
                    "tw-left", 0.0, false, 0.0,
                    HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 1_800.0),
                    LowPass: null, RotationDegrees: null, AllPass: null, FiltersDeclared: true,
                    PeqBank: DeclaredPeqBank.ConfirmedEmpty)
            });

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() =>
            DspExporter.Export(unsafeVersion, Steg, car, DspExporter.Format("equalizer-apo")));
        Assert.Equal(DspExportCodes.DriverProtectionCode, refusal.Code);
    }

    [Theory]
    [InlineData(ChannelRole.Tweeter, 1_200.0, true, true)]
    [InlineData(ChannelRole.Midbass, 60.0, true, true)]
    [InlineData(ChannelRole.Tweeter, null, false, true)]
    [InlineData(ChannelRole.Midbass, null, false, false)]
    [InlineData(ChannelRole.Subwoofer, 32.0, false, false)]
    public void R5_AWayWithoutHighPass_NeedsConfirmation_AndStaysWarned(
        ChannelRole role, double? fsHz, bool needsConfirmation, bool warned)
    {
        var car = new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd,
            new[] { new ChannelSetup("way", "Via", 1, role, ChannelSide.Left, 60.0, FsHz: fsHz) });
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetCarSetup(car);
        state.AppendConfigVersion(new ConfigVersion("v0", 0, ConfigKind.Manual, Now, null, null, new[]
        {
            new ChannelConfig("way", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        }));

        var request = new DspExportRequest(FormatId: "equalizer-apo");
        IResult first = DspExportEndpoints.Export(request, state).Result;
        if (needsConfirmation)
        {
            ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(first);
            Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
            Assert.Equal("DSP_EXPORT_MISSING_HIGH_PASS", problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
            Assert.Empty(state.GetSnapshot().Exports);
            first = DspExportEndpoints.Export(request with { ConfirmMissingHighPass = true }, state).Result;
        }

        DspExportFileDto file = Assert.Single(Assert.IsType<JsonHttpResult<DspExportDto>>(first).Value!.Files);
        Assert.Equal(warned, file.OmittedOrManualFields.Any(field => field.Field == "missingHighPass"));
        // The warning is on the stored record too, not only on the answer of the call that made it.
        Assert.Equal(warned, Assert.Single(state.GetSnapshot().Exports).Files[0].OmittedOrManualFields
            .Any(field => field.Field == "missingHighPass"));
    }

    [Theory]
    [InlineData(12.0, 0.0, "24,0")]
    [InlineData(10.0, -20.0, null)]
    [InlineData(-6.0, 0.0, null)]
    public void R5_AChainThatCanExceedFullScale_IsWarned(double bandGainDb, double outputGainDb, string? expectedDb)
    {
        // Two peaking bands at the same frequency add their gains there: 2 × 12 = 24 dB.
        var car = new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd,
            new[] { new ChannelSetup("mb-left", "MB", 1, ChannelRole.Midbass, ChannelSide.Left, 70.0) });
        DeclaredPeqBank bank = DeclaredPeqBank.Known(new[]
        {
            new DeclaredPeqSlot(1, PeqBandType.Peaking, 1_000.0, bandGainDb, 1.0, PeqQConvention.Rbj, false, null),
            new DeclaredPeqSlot(2, PeqBandType.Peaking, 1_000.0, bandGainDb, 1.0, PeqQConvention.Rbj, false, null)
        });
        var version = new ConfigVersion("v1", 1, ConfigKind.Manual, Now, null, null, new[]
        {
            new ChannelConfig("mb-left", 0.0, false, outputGainDb, null, null, null, null, true, bank)
        });

        DspOmittedField? warning = Assert.Single(
                DspExporter.Export(version, Steg, car, DspExporter.Format("equalizer-apo")).Files)
            .OmittedOrManualFields.SingleOrDefault(field => field.Field == "headroom");

        Assert.Equal(expectedDb is not null, warning is not null);
        if (expectedDb is not null)
        {
            Assert.Contains(expectedDb, warning!.Reason, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void N01_QuantizationCannotMoveHighPassBelowProtectionFloor()
    {
        // Coarse 10 Hz crossover step and 1.0 ms delay step, both user-provided so the grid reflects them.
        DeviceProfile coarseProfile = DeviceProfile.FromPreset("steg-ss-dsp12", ProfileOverrides.Empty
            .With(DeviceFactKeys.CrossoverFrequencyStepHz, 10.0, FactStatus.UserProvided)
            .With(DeviceFactKeys.DelayStepMs, 1.0, FactStatus.UserProvided));

        CarSetup car = new(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("mb-left", "Midbass L", 1, ChannelRole.Midbass, ChannelSide.Left, 70.0, FsHz: 52.0)
            });

        FilterSetting nominal = new(CrossoverFilterFamily.LinkwitzRiley, 24, 104.0);
        // Nominal 104 Hz is >= 2*52 = 104 Hz, but quantized to 10 Hz step becomes 100 Hz (< 104 Hz).
        Assert.True(DriverProtection.IsSafeHighPass(nominal, 52.0, ChannelRole.Midbass));
        Assert.False(DriverProtection.IsSafeQuantizedHighPass(nominal, coarseProfile.Grid, 52.0, ChannelRole.Midbass));

        var current = new ChannelConfig(
            "mb-left", 0.0, false, 0.0,
            HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 120.0),
            LowPass: null, RotationDegrees: null, AllPass: null, FiltersDeclared: true,
            PeqBank: DeclaredPeqBank.ConfirmedEmpty);
        RefinementCandidateContext context = BuildRefinementContext(car, current, envelopeMap: null, profile: coarseProfile);

        ChannelConfig moved = RefinementCandidateBuilder.MovedHighPass(current, 104.0, context);
        Assert.Equal(120.0, moved.HighPass!.FrequencyHz);
    }

    [Fact]
    public void N01_SafeHighPassExactlyAtFloorIsAccepted()
    {
        CarSetup car = new(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("mb-left", "Midbass L", 1, ChannelRole.Midbass, ChannelSide.Left, 70.0, FsHz: 50.0)
            });

        // 24 dB/oct -> 2*Fs = 100 Hz; 12 dB/oct -> 3*Fs = 150 Hz; 6 dB/oct -> 4*Fs = 200 Hz.
        Assert.True(DriverProtection.IsSafeHighPass(
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 100.0), 50.0, ChannelRole.Midbass));
        Assert.True(DriverProtection.IsSafeHighPass(
            new FilterSetting(CrossoverFilterFamily.Butterworth, 12, 150.0), 50.0, ChannelRole.Midbass));
        Assert.True(DriverProtection.IsSafeHighPass(
            new FilterSetting(CrossoverFilterFamily.Butterworth, 6, 200.0), 50.0, ChannelRole.Midbass));

        ConfigVersion atFloorVersion = new(
            "v1", 1, ConfigKind.Manual, Now, null, null,
            new[]
            {
                new ChannelConfig(
                    "mb-left", 0.0, false, 0.0,
                    HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 100.0),
                    LowPass: null, RotationDegrees: null, AllPass: null, FiltersDeclared: true,
                    PeqBank: DeclaredPeqBank.ConfirmedEmpty)
            });

        DspExportPackage package = DspExporter.Export(atFloorVersion, Steg, car, DspExporter.Format("equalizer-apo"));
        Assert.Single(package.Files);
    }

    [Theory]
    [InlineData(55.0, false)]
    [InlineData(45.0, true)]
    public void N01_SheetBuilderEnforcesTheEffectiveFs(double fsHz, bool built)
    {
        // LR24 at 90 Hz: floor 110 Hz at Fs 55, 90 Hz at Fs 45. The car itself states no Fs.
        WizardWay Way(string id, ChannelRole role, FilterSetting? highPass) => new(
            id, new ChannelSetup(id, id, 1, role, ChannelSide.Left, null),
            new ChannelConfig(id, 0.0, false, 0.0, highPass, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new Dictionary<string, WizardMeasurement>());
        var candidate = new SubCandidate(
            0, 0.0, 0.0, false, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, true, 0.0, 80.0, 0.0, 0.0, 0.0, null,
            [], 0.0, null, [], 0.0, 0.0, null, 0.0, null, 0.0, []);

        IReadOnlyList<SheetRow>? sheet = WizardSheetBuilder.Build(
            Steg.Grid,
            new[] { Way("mb-left", ChannelRole.Midbass, new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 90.0)) },
            Way("sub", ChannelRole.Subwoofer, null), candidate,
            new Dictionary<string, double> { ["mb-left"] = fsHz });

        Assert.Equal(built, sheet is not null);
    }

    [Theory]
    [InlineData(null, 120.0)]
    [InlineData(40.0, 120.0)]
    [InlineData(60.0, 180.0)]
    public void N01_RearHighPassIsRaisedToTheDriversFloor(double? fsHz, double expectedHz)
    {
        RearFillReport report = RearFillPlanner.Plan(0.0, 0.0, new[] { new RearArrival("rear-l", 3.0, fsHz) }, Steg);
        Assert.Equal(expectedHz, Assert.Single(report.Channels).HighPass.FrequencyHz);
    }

    [Theory]
    [InlineData(ConfigKind.Solution, false)]
    [InlineData(ConfigKind.Manual, true)]
    public void N01_OnlyAnUnsafeSolutionIsRefusedAsAVersion(ConfigKind kind, bool accepted)
    {
        WizardSessionState state = CreateMeasuredPeqSession(out _);
        state.SetEnvelopeMap(EnvelopeMapWithDriverFs("mb-left", 55.0));
        var unsafeChannel = new ChannelConfig(
            "mb-left", 0.0, false, 0.0, new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 90.0),
            null, null, null, true, DeclaredPeqBank.ConfirmedEmpty);

        var response = ProjectEndpoints.AppendConfigVersion(
            new AppendConfigVersionRequest(kind, null, null, new[] { unsafeChannel }), state);

        Assert.Equal(accepted, response.Result is JsonHttpResult<ConfigVersion>);
        Assert.Equal(accepted ? 2 : 1, state.GetSnapshot().ConfigVersions.Count);
    }

    [Fact]
    public void N01_UnknownFsDoesNotBecomeInventedProtection()
    {
        CarSetup car = new(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("mb-left", "Midbass L", 1, ChannelRole.Midbass, ChannelSide.Left, 70.0, FsHz: null)
            });

        ResolvedDriverFs resolved = DriverProtection.ResolveFs("mb-left", car, envelopeMap: null);
        Assert.False(resolved.EffectiveFsHz is not null);
        Assert.Null(resolved.EffectiveFsHz);
        Assert.False(resolved.SourcesDisagree);

        ProjectSnapshot snapshot = new(car, Array.Empty<RoundDocument>(), Array.Empty<ConfigVersion>(), Array.Empty<ProtocolCapture>());
        Assert.Null(WizardPlannerInputs.FsOf(snapshot, envelopeMap: null));
    }

    [Fact]
    public void N01_SubwooferProtectionUsesItsOwnPolicy()
    {
        CarSetup car = new(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup(
                    "sub", "Subwoofer", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 140.0,
                    FsHz: 32.0, SubBox: SubBoxKind.Vented, SubTuningHz: 34.0)
            });

        // A vented subwoofer with Fs = 32 Hz and a 28 Hz LR24 subsonic filter must NOT be subjected to
        // the tweeter/midbass 2 * Fs = 64 Hz rule.
        Assert.True(DriverProtection.IsSafeHighPass(
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 28.0), 32.0, ChannelRole.Subwoofer));
        Assert.Empty(DriverProtection.ResolveFsByChannel(car, EnvelopeMapWithDriverFs("sub", 32.0)));

        ConfigVersion subVersion = new(
            "v1", 1, ConfigKind.Manual, Now, null, null,
            new[]
            {
                new ChannelConfig(
                    "sub", 0.0, false, 0.0,
                    HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 28.0),
                    LowPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0),
                    RotationDegrees: null, AllPass: null, FiltersDeclared: true,
                    PeqBank: DeclaredPeqBank.ConfirmedEmpty)
            });

        DspExportPackage package = DspExporter.Export(
            subVersion, Steg, car, DspExporter.Format("equalizer-apo"),
            revision: null, envelopeMap: EnvelopeMapWithDriverFs("sub", 32.0));
        Assert.Single(package.Files);
    }

    // ===============================================================================================================
    // N02 — IMUTABILIDADE DA CONFIGURAÇÃO USADA NA MEDIÇÃO
    // ===============================================================================================================

    [Fact]
    public void N02_EditingPeqPreservesPreviouslyMeasuredConfigVersion()
    {
        WizardSessionState state = CreateMeasuredPeqSession(out string roundId);
        WizardSessionSnapshot before = state.GetSnapshot();
        Assert.Single(before.ConfigVersions);
        Assert.Equal("v0", before.Rounds.Single(r => r.Id == roundId).ConfigVersionId);
        Assert.Equal(PeqDeclarationState.ConfirmedEmpty,
            before.ConfigVersions[0].Channels.Single(c => c.ChannelId == "mb-left").PeqBank!.State);

        var result = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(new[]
            {
                new ProductEqSlotEdit(1, "Peaking", 1_000.0, -6.0, 2.0)
            }),
            state);

        Assert.IsType<JsonHttpResult<ProductEqBankDto>>(result.Result);

        WizardSessionSnapshot after = state.GetSnapshot();
        Assert.Equal(2, after.ConfigVersions.Count);
        Assert.Equal("v0", after.ConfigVersions[0].Id);
        Assert.Equal("v1", after.ConfigVersions[1].Id);
        Assert.Equal("v1", after.CurrentConfigVersion!.Id);

        // Historical v0 and round r1 binding remain completely untouched.
        Assert.Equal("v0", after.Rounds.Single(r => r.Id == roundId).ConfigVersionId);
        Assert.Equal(PeqDeclarationState.ConfirmedEmpty,
            after.ConfigVersions[0].Channels.Single(c => c.ChannelId == "mb-left").PeqBank!.State);
        Assert.Equal(PeqDeclarationState.Known,
            after.ConfigVersions[1].Channels.Single(c => c.ChannelId == "mb-left").PeqBank!.State);
    }

    [Fact]
    public void N02_PreviousPlantIsIdenticalAfterManualPeqEdit()
    {
        WizardSessionState state = CreateMeasuredPeqSession(out string roundId);
        PointSpectrum plantBefore = ReadPlant(state.GetSnapshot(), roundId, "mb-left", "p5");

        // Counterexample from audit: add -6 dB PEQ at 1000 Hz after r1 was measured under v0 (ConfirmedEmpty).
        var result = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(new[]
            {
                new ProductEqSlotEdit(1, "Peaking", 1_000.0, -6.0, 2.0)
            }),
            state);
        Assert.IsType<JsonHttpResult<ProductEqBankDto>>(result.Result);

        PointSpectrum plantAfter = ReadPlant(state.GetSnapshot(), roundId, "mb-left", "p5");
        AssertSpectraIdentical(plantBefore, plantAfter);
    }

    [Fact]
    public void N02_HistoricalPlantSurvivesSaveAndReload()
    {
        WizardSessionState state = CreateMeasuredPeqSession(out string roundId);
        PointSpectrum plantBefore = ReadPlant(state.GetSnapshot(), roundId, "mb-left", "p5");

        var editResult = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(new[]
            {
                new ProductEqSlotEdit(1, "Peaking", 1_000.0, -6.0, 2.0)
            }),
            state);
        Assert.IsType<JsonHttpResult<ProductEqBankDto>>(editResult.Result);

        ProjectDocument doc = state.BuildProjectDocument("n02-project", "Projeto N02", Now);
        string json = ProjectSerializer.Serialize(doc);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);
        Assert.True(loaded.IsLoaded);

        var reloadedState = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(reloadedState.LoadDocument(loaded.Project!).IsLoaded);

        WizardSessionSnapshot reloaded = reloadedState.GetSnapshot();
        Assert.Equal(2, reloaded.ConfigVersions.Count);
        Assert.Equal("v0", reloaded.Rounds.Single(r => r.Id == roundId).ConfigVersionId);

        PointSpectrum plantAfterReload = ReadPlant(reloaded, roundId, "mb-left", "p5");
        AssertSpectraIdentical(plantBefore, plantAfterReload);
    }

    [Fact]
    public void N02_ConcurrentPeqEditsCannotSilentlyOverwrite()
    {
        WizardSessionState state = CreateMeasuredPeqSession(out _);
        string baseVersionId = state.GetSnapshot().CurrentConfigVersion!.Id;

        var first = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(
                new[] { new ProductEqSlotEdit(1, "Peaking", 800.0, -3.0, 2.0) },
                ExpectedConfigVersionId: baseVersionId),
            state);
        Assert.IsType<JsonHttpResult<ProductEqBankDto>>(first.Result);

        // Second editor still expects the stale base version v0 -> must fail with 409 Conflict.
        var second = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(
                new[] { new ProductEqSlotEdit(1, "Peaking", 1_200.0, -4.0, 2.0) },
                ExpectedConfigVersionId: baseVersionId),
            state);

        ProblemHttpResult conflict = Assert.IsType<ProblemHttpResult>(second.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);

        WizardSessionSnapshot after = state.GetSnapshot();
        Assert.Equal(2, after.ConfigVersions.Count);
        Assert.Equal(800.0, after.CurrentConfigVersion!.Channels.Single(c => c.ChannelId == "mb-left").PeqBank!.Slots[0].FrequencyHz);
    }

    [Fact]
    public void N02_RejectedPeqEditLeavesNoOrphanConfigVersion()
    {
        WizardSessionState state = CreateMeasuredPeqSession(out _);
        int countBefore = state.GetSnapshot().ConfigVersions.Count;

        // Invalid gain beyond profile bounds must be refused with zero new versions appended.
        var invalid = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(1, "Peaking", 1_000.0, 99.0, 2.0) }),
            state);
        Assert.IsType<ProblemHttpResult>(invalid.Result);
        Assert.Equal(countBefore, state.GetSnapshot().ConfigVersions.Count);

        // Under-lock validation rejection must also leave zero orphan versions.
        PeqBankEditOutcome rejected = state.UpdateChannelPeqBank(
            "mb-left",
            DeclaredPeqBank.Known(new[]
            {
                new DeclaredPeqSlot(1, PeqBandType.Peaking, 1_000.0, 3.0, 2.0, Steg.QConvention, false, "manual")
            }),
            validateUnderLock: _ => ("Recusado", ProductEqEndpoints.InvalidBankCode, "Acima do teto."));

        Assert.Equal(PeqBankEditStatus.ValidationRejected, rejected.Status);
        Assert.Equal(countBefore, state.GetSnapshot().ConfigVersions.Count);
    }

    [Fact]
    public void N02_EnvelopeChangeIsCheckedUnderLockBeforePublishingPeq()
    {
        WizardSessionState state = CreateMeasuredPeqSession(out _);
        string? initialRevision = state.SetEnvelopeMap(EnvelopeMapWithDriverFs("mb-left", 50.0));
        Assert.False(string.IsNullOrWhiteSpace(initialRevision));

        // Simulate concurrent envelope map update before the PEQ edit is submitted.
        string? updatedRevision = state.SetEnvelopeMap(EnvelopeMapWithDriverFs("mb-left", 60.0));
        Assert.NotEqual(initialRevision, updatedRevision);

        var staleEdit = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(
                new[] { new ProductEqSlotEdit(1, "Peaking", 1_000.0, -2.0, 2.0) },
                ExpectedEnvelopeMapRevision: initialRevision),
            state);

        ProblemHttpResult conflict = Assert.IsType<ProblemHttpResult>(staleEdit.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        Assert.Single(state.GetSnapshot().ConfigVersions);
    }

    [Fact]
    public void N02_EditingPeqPreservesOtherChannelsAndParameters()
    {
        WizardSessionState state = CreateMeasuredPeqSession(out _);
        var hpf = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 100.0);
        var lpf = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 2_500.0);
        var allPass = new AllPassSetting(2, 300.0, 0.8);

        ConfigVersion richBase = state.AppendConfigVersion(new ConfigVersion(
            "v1", 1, ConfigKind.Manual, Now, "base rica", null,
            new[]
            {
                new ChannelConfig("sub", 4.2, true, -3.5, null,
                    new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0),
                    RotationDegrees: 45.0, AllPass: null, FiltersDeclared: true,
                    PeqBank: DeclaredPeqBank.Known(new[]
                    {
                        new DeclaredPeqSlot(1, PeqBandType.Peaking, 55.0, -4.0, 3.0, Steg.QConvention, false, "manual")
                    })),
                new ChannelConfig("mb-left", 1.38, false, -1.5, hpf, lpf,
                    RotationDegrees: 15.0, AllPass: allPass, FiltersDeclared: true,
                    PeqBank: DeclaredPeqBank.ConfirmedEmpty)
            }));

        var result = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(new[]
            {
                new ProductEqSlotEdit(1, "Peaking", 500.0, -2.5, 1.5)
            }),
            state);
        Assert.IsType<JsonHttpResult<ProductEqBankDto>>(result.Result);

        ConfigVersion updated = state.GetSnapshot().CurrentConfigVersion!;
        Assert.NotEqual(richBase.Id, updated.Id);

        // Other channel ("sub") is preserved bit-for-bit.
        ChannelConfig subAfter = updated.Channels.Single(c => c.ChannelId == "sub");
        Assert.Equal(4.2, subAfter.DelayMs);
        Assert.True(subAfter.Invert);
        Assert.Equal(-3.5, subAfter.GainDb);
        Assert.Equal(45.0, subAfter.RotationDegrees);
        Assert.Single(subAfter.PeqBank!.Slots);

        // Edited channel ("mb-left") preserves delay, gain, polarity, crossovers, rotation, all-pass, FiltersDeclared.
        ChannelConfig mbAfter = updated.Channels.Single(c => c.ChannelId == "mb-left");
        Assert.Equal(1.38, mbAfter.DelayMs);
        Assert.False(mbAfter.Invert);
        Assert.Equal(-1.5, mbAfter.GainDb);
        Assert.Equal(hpf, mbAfter.HighPass);
        Assert.Equal(lpf, mbAfter.LowPass);
        Assert.Equal(15.0, mbAfter.RotationDegrees);
        Assert.Equal(allPass, mbAfter.AllPass);
        Assert.True(mbAfter.FiltersDeclared);
        Assert.Single(mbAfter.PeqBank!.Slots);
    }

    // ===============================================================================================================
    // N04 — VERIFICAÇÃO INCOMPLETA NÃO PODE SER APROVADA
    // ===============================================================================================================

    [Fact]
    public void N04_IncompleteVerificationCannotPassWhenOneSumIsUnresolved()
    {
        // Two verification sums requested: SubMidbassLeft (complete, passes) and SubMidbassRight (missing mb-right plant).
        VerificationInputs inputs = BuildVerificationScenario(
            includeMbRightPlant: false,
            includeMbRightApplied: true,
            includeSubMbRightSum: true,
            targetSumIds: null);

        VerificationReport report = VerificationService.Verify(inputs);

        Assert.False(report.Passed);
        Assert.Single(report.Sums);
        Assert.True(report.Sums[0].MagnitudePassed);
        VerificationRefusal refusal = Assert.Single(report.UnresolvedSums);
        Assert.Equal("sum-sub-mb-r", refusal.MeasurementId);
        Assert.Equal(VerificationFailureReason.MissingPlant, refusal.Reason);
    }

    [Fact]
    public void N04_MissingPlantRefusalIsExplicitAndTraceable()
    {
        VerificationInputs inputs = BuildVerificationScenario(
            includeMbRightPlant: false,
            includeMbRightApplied: true,
            includeSubMbRightSum: true,
            targetSumIds: new[] { "sum-sub-mb-r" });

        VerificationReport report = VerificationService.Verify(inputs);

        Assert.False(report.Passed);
        Assert.Empty(report.Sums);
        VerificationRefusal refusal = Assert.Single(report.UnresolvedSums);
        Assert.Equal("sum-sub-mb-r", refusal.MeasurementId);
        Assert.Equal("p5", refusal.PointId);
        Assert.Equal(VerificationFailureReason.MissingPlant, refusal.Reason);
        Assert.NotNull(refusal.MissingChannelIds);
        Assert.Contains("mb-right", refusal.MissingChannelIds!);
    }

    [Fact]
    public void N04_MissingAppliedChannelRefusalIsExplicitAndTraceable()
    {
        VerificationInputs inputs = BuildVerificationScenario(
            includeMbRightPlant: true,
            includeMbRightApplied: false,
            includeSubMbRightSum: true,
            targetSumIds: new[] { "sum-sub-mb-r" });

        VerificationReport report = VerificationService.Verify(inputs);

        Assert.False(report.Passed);
        Assert.Empty(report.Sums);
        VerificationRefusal refusal = Assert.Single(report.UnresolvedSums);
        Assert.Equal(VerificationFailureReason.MissingAppliedConfig, refusal.Reason);
        Assert.NotNull(refusal.MissingChannelIds);
        Assert.Contains("mb-right", refusal.MissingChannelIds!);
    }

    [Fact]
    public void N04_UnknownRequestedSumPreventsApproval()
    {
        VerificationReport report = VerificationService.Verify(BuildVerificationScenario(
            includeMbRightPlant: true, includeMbRightApplied: true, includeSubMbRightSum: false,
            targetSumIds: new[] { "sum-sub-mb-l", "inexistente" }));

        Assert.False(report.Passed);
        Assert.True(Assert.Single(report.Sums).MagnitudePassed);
        VerificationRefusal refusal = Assert.Single(report.UnresolvedSums);
        Assert.Equal("inexistente", refusal.MeasurementId);
        Assert.Equal(VerificationFailureReason.UnknownMeasurement, refusal.Reason);
    }

    [Theory]
    [InlineData(VerificationFailureReason.InvalidPoint)]
    [InlineData(VerificationFailureReason.UnresolvedTarget)]
    [InlineData(VerificationFailureReason.InvalidImpulse)]
    public void N04_UnreadableSumCaptureIsRefusedWithItsReason(VerificationFailureReason reason)
    {
        VerificationInputs inputs = BuildVerificationScenario(
            includeMbRightPlant: true, includeMbRightApplied: true, includeSubMbRightSum: false, targetSumIds: null);
        CaptureDocument Broken(CaptureDocument capture) => reason switch
        {
            VerificationFailureReason.InvalidPoint => capture with { PointId = "ponto-x" },
            VerificationFailureReason.UnresolvedTarget => capture with { Sum = null },
            _ => capture with { ImpulseFloat32Base64 = EncodeFloat32Base64(new[] { 1.0, double.NaN }) }
        };

        VerificationReport report = VerificationService.Verify(inputs with
        {
            Captures = inputs.Captures.Select(c => c.Kind == CaptureKind.VerificationSum ? Broken(c) : c).ToArray()
        });

        Assert.False(report.Passed);
        Assert.Empty(report.Sums);
        Assert.Equal(reason, Assert.Single(report.UnresolvedSums).Reason);
    }

    // ===============================================================================================================
    // R2, R6, R7 — A VERIFICAÇÃO SÓ ACEITA MEDIÇÃO VÁLIDA, A MAIS NOVA, E EQUALIZAÇÃO CONHECIDA
    // ===============================================================================================================

    private static VerificationInputs LeftBassScenario() => BuildVerificationScenario(
        includeMbRightPlant: true, includeMbRightApplied: true, includeSubMbRightSum: false, targetSumIds: null);

    private static CaptureDocument Spoil(CaptureDocument capture, string defect) => defect switch
    {
        "loopback" => capture with { HasLoopbackReference = false },
        "minimum-phase" => capture with { IsMinimumPhase = true },
        "mmm" => capture with { Quantity = "MMM" },
        "clipping" => capture with
        {
            Quality = new QualityVerdict(CheckStatus.Failed,
                new[] { new QualityCheck(QualityGates.ClippingCode, CheckStatus.Failed, "Saturou.", 0.0, -1.0) })
        },
        "silent" => capture with { ImpulseFloat32Base64 = EncodeFloat32Base64(new double[4096]) },
        _ => throw new ArgumentOutOfRangeException(nameof(defect))
    };

    [Theory]
    [InlineData("cap-sub", "loopback", VerificationFailureReason.UnusableTimeReference)]
    [InlineData("cap-sub", "minimum-phase", VerificationFailureReason.UnusableTimeReference)]
    [InlineData("cap-sub", "mmm", VerificationFailureReason.UnusableTimeReference)]
    [InlineData("cap-sub", "clipping", VerificationFailureReason.FailedQuality)]
    [InlineData("cap-sub", "silent", VerificationFailureReason.InvalidImpulse)]
    [InlineData("sum-sub-mb-l", "loopback", VerificationFailureReason.UnusableTimeReference)]
    [InlineData("sum-sub-mb-l", "minimum-phase", VerificationFailureReason.UnusableTimeReference)]
    [InlineData("sum-sub-mb-l", "mmm", VerificationFailureReason.UnusableTimeReference)]
    [InlineData("sum-sub-mb-l", "clipping", VerificationFailureReason.FailedQuality)]
    [InlineData("sum-sub-mb-l", "silent", VerificationFailureReason.InvalidImpulse)]
    public void R2_AnInvalidCapture_IsRefusedWithItsReason(string captureId, string defect, VerificationFailureReason reason)
    {
        VerificationInputs inputs = LeftBassScenario();
        Assert.True(VerificationService.Verify(inputs).Passed);

        VerificationReport report = VerificationService.Verify(inputs with
        {
            Captures = inputs.Captures.Select(c => c.Id == captureId ? Spoil(c, defect) : c).ToArray()
        });

        Assert.False(report.Passed);
        Assert.Empty(report.Sums);
        Assert.Equal(reason, Assert.Single(report.UnresolvedSums).Reason);
    }

    [Fact]
    public void R2_ADriftAgainstASoloCapture_DoesNotRefuseASum()
    {
        // The drift gate compares the sum with one channel playing alone, so its failure says nothing about the sum.
        VerificationInputs inputs = LeftBassScenario();
        var drift = new QualityVerdict(CheckStatus.Failed,
            new[] { new QualityCheck(QualityGates.DriftCode, CheckStatus.Failed, "Deriva.", 0.5, 0.05) });

        Assert.True(VerificationService.Verify(inputs with
        {
            Captures = inputs.Captures
                .Select(c => c.Kind == CaptureKind.VerificationSum ? c with { Quality = drift } : c).ToArray()
        }).Passed);
    }

    [Fact]
    public void R6_TheNewestValidPlantWins_WhateverItsId()
    {
        VerificationInputs inputs = LeftBassScenario();
        CaptureDocument good = inputs.Captures.Single(c => c.Id == "cap-sub");
        CaptureDocument wrong = good with
        {
            ImpulseFloat32Base64 = EncodeFloat32Base64(DeltaImpulse(4096, peakIndex: 700, gain: 0.05)), PeakIndex = 700
        };
        VerificationReport With(params CaptureDocument[] subs) => VerificationService.Verify(inputs with
        {
            Captures = inputs.Captures.Where(c => c.Id != "cap-sub").Concat(subs).ToArray()
        });

        // The old measurement sorts first by id, and must not be read once the channel was measured again.
        Assert.True(With(wrong with { Id = "a-old" }, good with { Id = "z-new", CreatedUtc = Now.AddMinutes(1) }).Passed);
        Assert.False(With(good with { Id = "a-old" }, wrong with { Id = "z-new", CreatedUtc = Now.AddMinutes(1) }).Passed);
        Assert.True(With(wrong with { Id = "z-old" }, good with { Id = "a-new", CreatedUtc = Now.AddMinutes(1) }).Passed);

        // A newer capture that is unusable does not erase the older usable one, as in the wizard.
        Assert.True(With(good with { Id = "a-old" },
            wrong with { Id = "z-new", CreatedUtc = Now.AddMinutes(1), HasLoopbackReference = false }).Passed);
    }

    [Fact]
    public void R6_ASumMeasuredAgain_ReplacesTheEarlierOne_UnlessNamedById()
    {
        VerificationInputs inputs = LeftBassScenario();
        CaptureDocument good = inputs.Captures.Single(c => c.Kind == CaptureKind.VerificationSum);
        CaptureDocument spoiled = Spoil(good, "loopback") with { Id = "sum-old", CreatedUtc = Now.AddMinutes(-1) };
        VerificationInputs both = inputs with { Captures = inputs.Captures.Append(spoiled).ToArray() };

        VerificationReport report = VerificationService.Verify(both);
        Assert.True(report.Passed);
        Assert.Equal(good.Id, Assert.Single(report.Sums).MeasurementId);

        Assert.False(VerificationService.Verify(both with { TargetSumIds = new[] { "sum-old" } }).Passed);

        // The newest one decides even when it is the unusable one: an earlier pass is not a verification of now.
        Assert.False(VerificationService.Verify(inputs with
        {
            Captures = inputs.Captures.Append(spoiled with { CreatedUtc = Now.AddMinutes(1) }).ToArray()
        }).Passed);
    }

    [Theory]
    [InlineData("applied-peq")]
    [InlineData("applied-filters")]
    [InlineData("raw-peq")]
    [InlineData("raw-filters")]
    public void R7_AnUnknownChain_IsRefused_NeverReadAsFlat(string unknown)
    {
        VerificationInputs inputs = LeftBassScenario();
        ChannelConfig[] Forget(IReadOnlyList<ChannelConfig> channels) => channels.Select(c => c.ChannelId != "sub" ? c
            : unknown.EndsWith("peq", StringComparison.Ordinal) ? c with { PeqBank = null }
            : c with { FiltersDeclared = false }).ToArray();

        VerificationReport report = VerificationService.Verify(unknown.StartsWith("applied", StringComparison.Ordinal)
            ? inputs with { AppliedChannels = Forget(inputs.AppliedChannels) }
            : inputs with
            {
                Project = inputs.Project with
                {
                    ConfigVersions = inputs.Project.ConfigVersions
                        .Select(v => v.Id == "v0" ? v with { Channels = Forget(v.Channels) } : v).ToArray()
                }
            });

        Assert.False(report.Passed);
        Assert.Empty(report.Sums);
        Assert.Equal(VerificationFailureReason.IndeterminateChain, Assert.Single(report.UnresolvedSums).Reason);
    }

    [Fact]
    public void N04_UnverifiedRotationLawRefusalIsExplicitAndTraceable()
    {
        DeviceProfile neutralWithoutVerifiedLaw = DeviceProfile.FromPreset(DspProcessorCatalog.NeutralPresetId);
        VerificationInputs inputs = BuildVerificationScenario(
            includeMbRightPlant: true,
            includeMbRightApplied: true,
            includeSubMbRightSum: false,
            targetSumIds: new[] { "sum-sub-mb-l" },
            profile: neutralWithoutVerifiedLaw,
            subRotationDegrees: 45.0);

        VerificationReport report = VerificationService.Verify(inputs);

        Assert.False(report.Passed);
        Assert.Empty(report.Sums);
        VerificationRefusal refusal = Assert.Single(report.UnresolvedSums);
        Assert.Equal(VerificationFailureReason.MismatchedRotationLaw, refusal.Reason);
    }

    [Fact]
    public void N04_IncompleteVerificationDoesNotInventCausesForMissingMeasurements()
    {
        VerificationInputs inputs = BuildVerificationScenario(
            includeMbRightPlant: false,
            includeMbRightApplied: true,
            includeSubMbRightSum: true,
            targetSumIds: null);

        VerificationReport report = VerificationService.Verify(inputs);

        Assert.False(report.Passed);
        Assert.NotEmpty(report.UnresolvedSums);
        // The resolved sum passed, and the other sum was missing a plant: no phantom acoustic causes may be invented.
        Assert.Empty(report.Causes);
    }

    [Fact]
    public void N04_ExplicitValidSubsetCanStillPass()
    {
        // Even though mb-right lacks a plant, explicitly requesting ONLY sum-sub-mb-l (which is complete and valid)
        // must still be allowed to pass.
        VerificationInputs inputs = BuildVerificationScenario(
            includeMbRightPlant: false,
            includeMbRightApplied: true,
            includeSubMbRightSum: true,
            targetSumIds: new[] { "sum-sub-mb-l" });

        VerificationReport report = VerificationService.Verify(inputs);

        Assert.True(report.Passed);
        Assert.Single(report.Sums);
        Assert.Empty(report.UnresolvedSums);
    }

    [Fact]
    public void N04_VerifyEndpointDtoExposesRefusalsAndFalsePassed()
    {
        VerificationInputs inputs = BuildVerificationScenario(
            includeMbRightPlant: false,
            includeMbRightApplied: true,
            includeSubMbRightSum: true,
            targetSumIds: null);

        VerificationReport report = VerificationService.Verify(inputs);
        VerifyDto dto = VerificationEndpoints.ToVerifyDto(report);

        Assert.False(dto.Passed);
        Assert.NotNull(dto.Refusals);
        VerificationRefusalDto refusal = Assert.Single(dto.Refusals!);
        Assert.Equal("sum-sub-mb-r", refusal.MeasurementId);
        Assert.Equal(nameof(VerificationFailureReason.MissingPlant), refusal.Reason);
    }

    // ===============================================================================================================
    // Helpers
    // ===============================================================================================================

    private static GainStageMap EnvelopeMapWithDriverFs(string channelId, double fsHz) =>
        new(
            Source: new SourceStage("HeadUnit"),
            DspInputs: new[] { new DspInputStage(1, "In 1") },
            DspOutputs: new[] { new DspOutputStage(1, channelId) },
            Amplifiers: new[] { new AmplifierStage("amp-1", "Amp 1", channelId) },
            Drivers: new[] { new DriverStage(channelId, "Driver", FsHz: fsHz) },
            Controls: Array.Empty<GainControl>());

    private static RefinementCandidateContext BuildRefinementContext(
        CarSetup car,
        ChannelConfig channel,
        GainStageMap? envelopeMap,
        DeviceProfile? profile = null)
    {
        DeviceProfile effectiveProfile = profile ?? Steg;
        var version = new ConfigVersion("v0", 0, ConfigKind.Raw, Now, null, null, new[] { channel });
        var project = new ProjectSnapshot(
            car,
            Array.Empty<RoundDocument>(),
            new[] { version },
            Array.Empty<ProtocolCapture>());

        return new RefinementCandidateContext(
            Profile: effectiveProfile,
            Car: car,
            Envelope: null,
            Target: null,
            Capabilities: ProductEqCapabilities.FromProfile(effectiveProfile),
            PointId: "p5",
            BaseRevision: RefinementRevision.Base(version),
            TargetDb: null,
            EnvelopeMap: envelopeMap)
        {
            Project = project,
            Captures = Array.Empty<CaptureDocument>(),
            RoundId = "r1"
        };
    }

    private static WizardSessionState CreateMeasuredPeqSession(out string roundId)
    {
        roundId = "r1";
        var car = new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("sub", "Subwoofer", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 140.0),
                new ChannelSetup("mb-left", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 70.0)
            });

        var v0 = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, Now, null, null,
            new[]
            {
                new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-left", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
            });

        var impulse = DeltaImpulse(4096, peakIndex: 240, gain: 1.0);
        var capture = AcousticCapture("cap-mb-l", "mb-left", "p5", roundId, impulse, 240);

        var doc = new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "n02-project",
            Name: "Projeto N02",
            CreatedUtc: Now,
            UpdatedUtc: Now,
            Car: car,
            Profile: new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
            Target: null,
            ConfigVersions: new[] { v0 },
            Rounds: new[] { new RoundDocument(roundId, "v0", SampleRate, CaptureSource.Native, Now) },
            Captures: new[] { capture },
            Variants: Array.Empty<VariantDocument>());

        var state = new WizardSessionState(new InMemoryCaptureSession());
        ProjectLoadResult loaded = state.LoadDocument(doc);
        Assert.True(loaded.IsLoaded);
        return state;
    }

    private static PointSpectrum ReadPlant(WizardSessionSnapshot snapshot, string roundId, string channelId, string pointId)
    {
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);
        IReadOnlyList<CaptureDocument> captures = ProjectMapper.ToCaptureDocuments(snapshot.Captures);
        var context = new VerificationContext(
            Intent: nameof(PresetIntent.NewTuning),
            PresetConfigVersionId: null,
            RoundId: roundId,
            RoundConfigVersionId: project.Round(roundId)!.ConfigVersionId,
            AppliedConfigVersionId: snapshot.CurrentConfigVersion!.Id,
            BaseConfigVersionId: null);
        var inputs = new VerificationInputs(
            project,
            captures,
            context,
            snapshot.CurrentConfigVersion!.Channels,
            snapshot.Profile,
            snapshot.Variants,
            TargetSumIds: null,
            PlantRoundId: roundId);

        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(inputs, refusals: null);
        return plants.Single(p => p.ChannelId == channelId && p.PointId == pointId).Spectrum;
    }

    private static void AssertSpectraIdentical(PointSpectrum expected, PointSpectrum actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected.FrequenciesHz[i], actual.FrequenciesHz[i]);
            Assert.Equal(expected.Values[i].HasValue, actual.Values[i].HasValue);
            if (expected.Values[i] is { } a && actual.Values[i] is { } b)
            {
                Assert.Equal(a.Real, b.Real, 10);
                Assert.Equal(a.Imaginary, b.Imaginary, 10);
            }
        }
    }

    internal static VerificationInputs BuildVerificationScenario(
        bool includeMbRightPlant,
        bool includeMbRightApplied,
        bool includeSubMbRightSum,
        IReadOnlyList<string>? targetSumIds,
        DeviceProfile? profile = null,
        double? subRotationDegrees = null)
    {
        DeviceProfile effectiveProfile = profile ?? Steg;
        var car = new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("sub", "Subwoofer", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 140.0),
                new ChannelSetup("mb-left", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 70.0),
                new ChannelSetup("mb-right", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, 80.0)
            });

        var v0 = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, Now, null, null,
            new[]
            {
                new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-left", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-right", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
            });

        var appliedChannels = new List<ChannelConfig>
        {
            new("sub", 0.0, false, 0.0, null,
                subRotationDegrees.HasValue ? new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0) : null,
                subRotationDegrees, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mb-left", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };
        if (includeMbRightApplied)
        {
            appliedChannels.Add(new ChannelConfig("mb-right", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty));
        }

        var v1 = new ConfigVersion("v1", 1, ConfigKind.Manual, Now, null, null, Array.AsReadOnly(appliedChannels.ToArray()));
        var r1 = new RoundDocument("r1", "v0", SampleRate, CaptureSource.Synthetic, Now);

        double[] subIr = DeltaImpulse(4096, peakIndex: 384, gain: 0.5);
        double[] mbLeftIr = DeltaImpulse(4096, peakIndex: 144, gain: 0.5);
        double[] mbRightIr = DeltaImpulse(4096, peakIndex: 154, gain: 0.5);

        double[] sumLeftIr = AddImpulses(subIr, mbLeftIr);
        double[] sumRightIr = AddImpulses(subIr, mbRightIr);

        var captures = new List<CaptureDocument>
        {
            AcousticCapture("cap-sub", "sub", "p5", "r1", subIr, 384),
            AcousticCapture("cap-mb-l", "mb-left", "p5", "r1", mbLeftIr, 144),
            VerificationSumCapture("sum-sub-mb-l", SumKind.SubMidbassLeft, "p5", "r1", sumLeftIr, 144)
        };

        if (includeMbRightPlant)
        {
            captures.Add(AcousticCapture("cap-mb-r", "mb-right", "p5", "r1", mbRightIr, 154));
        }

        if (includeSubMbRightSum)
        {
            captures.Add(VerificationSumCapture("sum-sub-mb-r", SumKind.SubMidbassRight, "p5", "r1", sumRightIr, 154));
        }

        var project = new ProjectSnapshot(car, new[] { r1 }, new[] { v0, v1 }, Array.Empty<ProtocolCapture>());
        var context = new VerificationContext(
            Intent: nameof(PresetIntent.NewTuning),
            PresetConfigVersionId: null,
            RoundId: "r1",
            RoundConfigVersionId: "v0",
            AppliedConfigVersionId: "v1",
            BaseConfigVersionId: null);

        return new VerificationInputs(
            project,
            Array.AsReadOnly(captures.ToArray()),
            context,
            v1.Channels,
            effectiveProfile,
            Array.Empty<VariantDocument>(),
            TargetSumIds: targetSumIds,
            PlantRoundId: "r1");
    }

    private static CaptureDocument AcousticCapture(
        string id, string channelId, string pointId, string roundId, double[] impulse, int peakIndex) =>
        new(
            Id: id,
            ChannelId: channelId,
            PointId: pointId,
            RoundId: roundId,
            Kind: CaptureKind.Acoustic,
            Sum: null,
            SampleRateHz: SampleRate,
            PeakIndex: peakIndex,
            ImpulseFloat32Base64: EncodeFloat32Base64(impulse),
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
            Quality: null,
            Distortion: null,
            CreatedUtc: Now);

    private static CaptureDocument VerificationSumCapture(
        string id, SumKind sum, string pointId, string roundId, double[] impulse, int peakIndex) =>
        new(
            Id: id,
            ChannelId: "sub",
            PointId: pointId,
            RoundId: roundId,
            Kind: CaptureKind.VerificationSum,
            Sum: sum,
            SampleRateHz: SampleRate,
            PeakIndex: peakIndex,
            ImpulseFloat32Base64: EncodeFloat32Base64(impulse),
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
            Quality: null,
            Distortion: null,
            CreatedUtc: Now);

    private static double[] DeltaImpulse(int length, int peakIndex, double gain)
    {
        var impulse = new double[length];
        impulse[peakIndex] = gain;
        return impulse;
    }

    private static double[] AddImpulses(double[] a, double[] b)
    {
        var sum = new double[a.Length];
        for (int i = 0; i < sum.Length; i++)
        {
            sum[i] = a[i] + b[i];
        }

        return sum;
    }

    private static string EncodeFloat32Base64(double[] samples)
    {
        var bytes = new byte[samples.Length * sizeof(float)];
        for (int i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * sizeof(float), sizeof(float)), (float)samples[i]);
        }

        return Convert.ToBase64String(bytes);
    }
}
