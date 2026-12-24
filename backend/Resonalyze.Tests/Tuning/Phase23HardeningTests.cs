using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Export;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Review;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests for the 8 audit findings across T22, T25 and T30 (branch fix/phase2-3-hardening).
/// </summary>
public sealed class Phase23HardeningTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");

    private static CarSetup SingleMidbassCar() => new(
        ListeningPosition.Driver,
        SteeringSide.Lhd,
        Array.AsReadOnly(new[]
        {
            new ChannelSetup("mb-left", "Midbass L", 1, ChannelRole.Midbass, ChannelSide.Left, 70.0)
        }));

    private static ProjectDocument BaseProject(ChannelConfig channel) => new(
        FormatVersion: ProjectDocument.CurrentFormatVersion,
        ProjectId: "hardening-proj",
        Name: "Hardening",
        CreatedUtc: Now,
        UpdatedUtc: Now,
        Car: SingleMidbassCar(),
        Profile: new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
        Target: null,
        ConfigVersions: Array.AsReadOnly(new[]
        {
            new ConfigVersion("v0", 0, ConfigKind.Raw, Now, "Base", null, Array.AsReadOnly(new[] { channel }))
        }),
        Rounds: Array.AsReadOnly(new[]
        {
            new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, Now)
        }),
        Captures: Array.Empty<CaptureDocument>(),
        Variants: Array.Empty<VariantDocument>());

    // ---------------------------------------------------------------------------------------------------------------
    // T22 — Finding #1: Boost ceiling quantized DOWN onto the device gain step
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void T22_QuantizedBoostCeilingFloorsOntoGainStep()
    {
        var capabilities = new ProductEqCapabilities(
            SlotCount: 10,
            AllowedTypes: new[] { PeqBandType.Peaking },
            QConvention: PeqQConvention.Rbj,
            BandGainStepDb: 0.1,
            BandGainMinDb: -12.0,
            BandGainMaxDb: 12.0,
            FrequencyStepHz: 1.0,
            ProcessorSampleRateHz: 48_000);

        Assert.Equal(1.9, capabilities.QuantizedBoostCeilingDb(1.96), 9);
        Assert.Equal(2.0, capabilities.QuantizedBoostCeilingDb(2.0), 9);
        Assert.Equal(0.0, capabilities.QuantizedBoostCeilingDb(-1.0), 9);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // T22 — Finding #2 & #3: Manual EditBank enforces operational envelope + frequency range + gain step
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void T22_ManualEditBankRefusesBoostAboveEnvelopeAndOffGridSlot()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        var channel = new ChannelConfig(
            "mb-left", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
            PeqBank: DeclaredPeqBank.ConfirmedEmpty);
        state.LoadDocument(BaseProject(channel));

        // Declare an operational envelope with a +2.0 dB nominal ceiling on mb-left.
        var map = new GainStageMap(
            new SourceStage("HU"),
            Array.Empty<DspInputStage>(),
            Array.Empty<DspOutputStage>(),
            new[] { new AmplifierStage("amp-1", "Amp Front", "mb-left", MaxGainDb: 2.0) },
            new[] { new DriverStage("mb-left", "Midbass L") },
            Array.Empty<GainControl>());
        state.SetEnvelopeMap(map);

        // 1) +8 dB violates the +2 dB envelope even though the profile allows +12 dB.
        var overEnvelope = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(1, "Peaking", 100.0, 8.0, 1.0) }),
            state);
        Assert.IsType<ProblemHttpResult>(overEnvelope.Result);
        Assert.Empty(state.GetSnapshot().CurrentConfigVersion!.Channels[0].PeqBank.Slots);

        // 2) 22000 Hz (> 20000 Hz MaxFrequencyHz) and -2.04 dB (off 0.1 dB step) are both refused.
        var overFreq = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(1, "Peaking", 22_000.0, -2.0, 1.0) }),
            state);
        Assert.IsType<ProblemHttpResult>(overFreq.Result);

        var offStep = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(new[] { new ProductEqSlotEdit(1, "Peaking", 100.0, -2.04, 1.0) }),
            state);
        Assert.IsType<ProblemHttpResult>(offStep.Result);

        // 3) Two narrow Q=50 bells at 1000 Hz, +2 dB each peak at +4 dB between 24-pt/oct display bins and must be refused.
        var narrowCascade = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(new[]
            {
                new ProductEqSlotEdit(1, "Peaking", 1000.0, 2.0, 50.0),
                new ProductEqSlotEdit(2, "Peaking", 1000.0, 2.0, 50.0)
            }),
            state);
        Assert.IsType<ProblemHttpResult>(narrowCascade.Result);
        Assert.Empty(state.GetSnapshot().CurrentConfigVersion!.Channels[0].PeqBank.Slots);

        // 4) Two adjacent ultra-narrow Q=100 bells (1000 Hz +1.3 dB and 1005 Hz +1.2 dB) peak at ~2.001 dB around
        // 1001.78 Hz; numerical refinement of local maxima must catch and refuse the overshoot.
        var adjacentNarrowCascade = ProductEqEndpoints.EditBank(
            "mb-left",
            new ProductEqEditRequest(new[]
            {
                new ProductEqSlotEdit(1, "Peaking", 1000.0, 1.3, 100.0),
                new ProductEqSlotEdit(2, "Peaking", 1005.0, 1.2, 100.0)
            }),
            state);
        Assert.IsType<ProblemHttpResult>(adjacentNarrowCascade.Result);
        Assert.Empty(state.GetSnapshot().CurrentConfigVersion!.Channels[0].PeqBank.Slots);
    }

    [Fact]
    public void T22_T25_CapabilitiesRefuseFrequencyNotAlignedToFrequencyStepHz()
    {
        var capabilities = new ProductEqCapabilities(
            SlotCount: 10,
            AllowedTypes: new[] { PeqBandType.Peaking },
            QConvention: PeqQConvention.Rbj,
            BandGainStepDb: 0.1,
            BandGainMinDb: -12.0,
            BandGainMaxDb: 12.0,
            FrequencyStepHz: 10.0,
            ProcessorSampleRateHz: 48_000);

        Assert.NotNull(capabilities.FindSlotParameterProblem(1, 103.0, -2.0, 1.0, "mb-left"));
        Assert.Null(capabilities.FindSlotParameterProblem(1, 100.0, -2.0, 1.0, "mb-left"));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // T25 — Finding #4 & #5: Off-grid delay refusal + round-trip never Equivalent with omitted polarity/HPF
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void T25_ExporterRefusesOffGridDelayAndOffGridPeqSlot()
    {
        CarSetup car = SingleMidbassCar();
        IEqProfileFormat format = DspExporter.Format("equalizer-apo");

        // Delay 0.149 ms on a 0.01 ms grid is off-grid and must be refused instead of silently truncated.
        var offDelayVersion = new ConfigVersion(
            "v1", 1, ConfigKind.Manual, Now, "OffDelay", null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("mb-left", 0.149, false, 0.0, null, null, null, null, FiltersDeclared: true,
                    PeqBank: DeclaredPeqBank.ConfirmedEmpty)
            }));

        DspExportRefusal delayEx = Assert.Throws<DspExportRefusal>(() =>
            DspExporter.Export(offDelayVersion, Steg, car, format));
        Assert.Equal(DspExportCodes.OffGridCode, delayEx.Code);

        // Off-step PEQ gain (-2.04 dB) must also be refused by the shared validator.
        var offPeqVersion = new ConfigVersion(
            "v2", 2, ConfigKind.Manual, Now, "OffPeq", null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("mb-left", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                    PeqBank: DeclaredPeqBank.Known(new[]
                    {
                        new DeclaredPeqSlot(1, PeqBandType.Peaking, 100.0, -2.04, 1.0, Steg.QConvention, false, "manual")
                    }))
            }));

        DspExportRefusal peqEx = Assert.Throws<DspExportRefusal>(() =>
            DspExporter.Export(offPeqVersion, Steg, car, format));
        Assert.Equal(DspExportCodes.OffGridCode, peqEx.Code);
    }

    [Fact]
    public void T25_RoundTripIsNeverEquivalentWhenPolarityOrHighPassIsOmitted()
    {
        CarSetup car = SingleMidbassCar();
        IEqProfileFormat format = DspExporter.Format("equalizer-apo");
        ProductEqCapabilities capabilities = ProductEqCapabilities.FromProfile(Steg);

        var version = new ConfigVersion(
            "v1", 1, ConfigKind.Manual, Now, "Protected", null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig(
                    "mb-left",
                    0.0,
                    Invert: true,
                    0.0,
                    HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0),
                    LowPass: null,
                    RotationDegrees: null,
                    AllPass: null,
                    FiltersDeclared: true,
                    PeqBank: DeclaredPeqBank.Known(new[]
                    {
                        new DeclaredPeqSlot(1, PeqBandType.Peaking, 100.0, -3.0, 1.0, Steg.QConvention, false, "manual")
                    }))
            }));

        DspExportPackage package = DspExporter.Export(version, Steg, car, format);
        string content = package.Files.Single(file => file.ChannelId == "mb-left").Content;

        DspRoundTripResult result = DspRoundTripVerifier.Verify(
            package, format, content, "mb-left", Steg, capabilities);

        Assert.Equal(DspRoundTripVerdict.Divergent, result.Verdict);
        Assert.Contains(result.Divergences, d => d.Code == DspDivergenceCodes.ChannelControlOmitted);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // T30 — Finding #6: Unlevelled preferred candidate cannot be conclusive
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void T30_AbPreferenceForCandidateNotLevelledByT18IsNotConclusive()
    {
        AbVariant[] levelledOnlyAAndB =
        {
            new("a", "Candidato A", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("b", "Candidato B", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };

        GuidedAbResult ab = GuidedAbResult.FromLeveled(
            levelledOnlyAAndB,
            preferredCandidateKey: "c",
            comparisons: 3,
            candidateKeys: new[] { "a", "b", "c" },
            requiredCandidateKeys: new[] { "a", "c" });

        Assert.False(ab.PairLevelled);
        Assert.False(ab.IsConclusive);
        Assert.Contains("efetivamente niveladas", ab.InconclusiveReason!, StringComparison.Ordinal);
    }

    [Fact]
    public void T30_AbMapsStructuredAcousticKeyToPersistedVariantId()
    {
        const string keyA = "0|0|0.000|0.000|0:0.000:0.000";
        const string keyB = "1|0|0.000|0.000|0:0.000:0.000";
        AbVariant[] levelled =
        {
            new("variant-a", "Variante A", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("variant-b", "Variante B", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };
        var map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [keyA] = "variant-a",
            [keyB] = "variant-b"
        };

        GuidedAbResult ab = GuidedAbResult.FromLeveled(
            levelled,
            preferredCandidateKey: keyB,
            comparisons: 3,
            candidateKeys: new[] { keyA, keyB },
            requiredCandidateKeys: new[] { keyA, keyB },
            candidateVariantIds: map);

        Assert.True(ab.PairLevelled);
        Assert.True(ab.IsConclusive);
        Assert.Equal(keyB, ab.PreferredCandidateKey);
    }

    [Fact]
    public void T30_AbRefusesAliasedVariantIdForTwoDistinctCandidates()
    {
        AbVariant[] levelled =
        {
            new("variant-a", "Variante A", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("variant-b", "Variante B", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };
        var aliasedMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["A"] = "variant-a",
            ["C"] = "variant-a"
        };

        GuidedAbResult ab = GuidedAbResult.FromLeveled(
            levelled,
            preferredCandidateKey: "C",
            comparisons: 3,
            candidateKeys: new[] { "A", "B", "C" },
            requiredCandidateKeys: new[] { "A", "C" },
            candidateVariantIds: aliasedMap);

        Assert.False(ab.PairLevelled);
        Assert.False(ab.IsConclusive);
    }

    [Fact]
    public void T30_ResolveCandidateVariantIdsRejectsForgedClientAssociation()
    {
        var car = new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            Array.AsReadOnly(new[]
            {
                new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 80.0),
                new ChannelSetup("mb-left", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 80.0)
            }));
        var baseChannels = Array.AsReadOnly(new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-left", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty)
        });
        var variantAChannels = baseChannels;
        var variantBChannels = Array.AsReadOnly(new[]
        {
            new ChannelConfig("sub", 0.0, true, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-left", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty)
        });
        var doc = new ProjectDocument(
            ProjectDocument.CurrentFormatVersion, "p", "P", Now, Now, car,
            new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
            null,
            Array.AsReadOnly(new[] { new ConfigVersion("v0", 0, ConfigKind.Raw, Now, "Base", null, baseChannels) }),
            Array.AsReadOnly(new[] { new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, Now) }),
            Array.Empty<CaptureDocument>(),
            Array.AsReadOnly(new[]
            {
                new VariantDocument("variant-a", "Var A", "v0", variantAChannels, "manual"),
                new VariantDocument("variant-b", "Var B", "v0", variantBChannels, "manual")
            }));
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(doc);

        const string keyA = "0|0|0.000|0.000|0:0.000:0.000";
        const string keyC = "5|0|0.000|0.000|0:0.000:0.000";
        var record = new GuidedDecisionRecord(
            "d1", "r1", "v0", keyA, Now, null, 0.1, 0.1,
            new GuidedPredictionSnapshot(Now, "1.0", "grave", "Ok", null, "Criterion", keyA, keyC, keyA,
                Array.Empty<GuidedPositionChoice>(), Array.Empty<GuidedCandidatePrediction>()),
            new GuidedMeasurementPlan(true, "Diverge", new[] { "central" }, new[] { keyA, keyC },
                Array.Empty<GuidedMeasurementStep>(), keyC, true),
            Array.Empty<GuidedMeasurement>(), null, null);

        // Client attempts to forge C -> variant-a (alias) and C -> variant-b (wrong acoustic config).
        var forgedAlias = GuidedDecisionEndpoints.ResolveCandidateVariantIds(
            state.GetSnapshot(), record,
            new Dictionary<string, string>(StringComparer.Ordinal) { [keyA] = "variant-a", [keyC] = "variant-a" });
        Assert.False(forgedAlias.ContainsKey(keyC));

        var forgedMismatch = GuidedDecisionEndpoints.ResolveCandidateVariantIds(
            state.GetSnapshot(), record,
            new Dictionary<string, string>(StringComparer.Ordinal) { [keyA] = "variant-a", [keyC] = "variant-b" });
        Assert.False(forgedMismatch.ContainsKey(keyC));
        Assert.Equal("variant-a", forgedMismatch[keyA]);
    }

    [Fact]
    public void T30_ResolveCandidateVariantIdsReconstructsRelativeSubLevelAndRejectsAsymmetricFront()
    {
        var car = new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            Array.AsReadOnly(new[]
            {
                new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 80.0),
                new ChannelSetup("mb-left", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 80.0),
                new ChannelSetup("mb-right", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, 80.0)
            }));
        var baseChannels = Array.AsReadOnly(new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-left", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-right", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty)
        });
        // Asymmetric gain (L=-4 dB, R=0 dB): must NOT match the +4 dB candidate!
        var asymmetricGainChannels = Array.AsReadOnly(new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-left", 0.0, false, -4.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-right", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty)
        });
        // Asymmetric delay (L=+1 ms, R=0 ms): must NOT match any front-block shift candidate!
        var asymmetricDelayChannels = Array.AsReadOnly(new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-left", 1.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-right", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty)
        });
        // Non-zero sub delay (sub=5 ms, L=0 ms, R=0 ms): 180 deg phase error at 100 Hz; must NOT match 0 ms candidate!
        var delayedSubChannels = Array.AsReadOnly(new[]
        {
            new ChannelConfig("sub", 5.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-left", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-right", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty)
        });
        // Valid cut-only DSP +4 dB candidate: sub=0 dB, BOTH L=-4 dB and R=-4 dB.
        var symmetricPlus4Channels = Array.AsReadOnly(new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-left", 0.0, false, -4.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-right", 0.0, false, -4.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty)
        });
        var doc = new ProjectDocument(
            ProjectDocument.CurrentFormatVersion, "p-cut", "P", Now, Now, car,
            new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
            null,
            Array.AsReadOnly(new[] { new ConfigVersion("v0", 0, ConfigKind.Raw, Now, "Base", null, baseChannels) }),
            Array.AsReadOnly(new[] { new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, Now) }),
            Array.Empty<CaptureDocument>(),
            Array.AsReadOnly(new[]
            {
                new VariantDocument("variant-delayed-sub", "Sub 5ms", "v0", delayedSubChannels, "manual"),
                new VariantDocument("variant-0db", "0 dB", "v0", baseChannels, "manual"),
                new VariantDocument("variant-asym-gain", "Asym Gain", "v0", asymmetricGainChannels, "manual"),
                new VariantDocument("variant-asym-delay", "Asym Delay", "v0", asymmetricDelayChannels, "manual"),
                new VariantDocument("variant-plus4db", "+4 dB", "v0", symmetricPlus4Channels, "manual")
            }));
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(doc);

        const string key0 = "0|0|0.000|0.000|0:0.000:0.000";
        const string keyPlus4 = "0|0|4.000|0.000|0:0.000:0.000";
        var record = new GuidedDecisionRecord(
            "d1", "r1", "v0", key0, Now, null, 0.1, 0.1,
            new GuidedPredictionSnapshot(Now, "1.0", "grave", "Ok", null, "Criterion", key0, keyPlus4, key0,
                Array.Empty<GuidedPositionChoice>(), Array.Empty<GuidedCandidatePrediction>()),
            new GuidedMeasurementPlan(true, "Diverge", new[] { "central" }, new[] { key0, keyPlus4 },
                Array.Empty<GuidedMeasurementStep>(), keyPlus4, true),
            Array.Empty<GuidedMeasurement>(), null, null);

        IReadOnlyDictionary<string, string> resolved =
            GuidedDecisionEndpoints.ResolveCandidateVariantIds(state.GetSnapshot(), record, explicitMap: null);

        Assert.Equal("variant-0db", resolved[key0]);
        Assert.Equal("variant-plus4db", resolved[keyPlus4]);
        Assert.DoesNotContain("variant-delayed-sub", resolved.Values);
        Assert.DoesNotContain("variant-asym-gain", resolved.Values);
        Assert.DoesNotContain("variant-asym-delay", resolved.Values);

        AbVariant[] levelled =
        {
            new("variant-0db", "0 dB", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("variant-plus4db", "+4 dB", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };
        GuidedAbResult ab = GuidedAbResult.FromLeveled(
            levelled,
            preferredCandidateKey: keyPlus4,
            comparisons: 3,
            candidateKeys: new[] { key0, keyPlus4 },
            requiredCandidateKeys: new[] { key0, keyPlus4 },
            candidateVariantIds: resolved);

        Assert.True(ab.PairLevelled);
        Assert.True(ab.IsConclusive);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // T30 — Finding #7: Planner selects the point where the engines actually diverge (normalized by repeatability)
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void T30_PlannerSelectsDiscriminatingPointNormalizedByRepeatability()
    {
        var okCurve = new PythonReviewCurveComparison(0.0, 1, 0, 1e-6, WithinTolerance: true);
        var candA = new PythonReviewCandidateComparison(
            "a",
            Array.Empty<PythonReviewMetricComparison>(),
            new[]
            {
                new PythonReviewPointComparison("esquerdo", "p1", "central", new[]
                {
                    new PythonReviewMetricComparison("widthOct", 0.5, 0.5, 0.0, 0.05, true),
                    new PythonReviewMetricComparison("lossDb", 1.0, 1.0, 0.0, 0.05, true)
                }, okCurve, okCurve, WithinTolerance: true),
                new PythonReviewPointComparison("esquerdo", "p5", "central", new[]
                {
                    new PythonReviewMetricComparison("widthOct", 0.5, 0.5, 0.0, 0.05, true),
                    new PythonReviewMetricComparison("lossDb", 1.0, 1.0, 0.0, 0.05, true)
                }, okCurve, okCurve, WithinTolerance: true)
            },
            WithinTolerance: true);

        // Repeatability is 0.1 oct and 1.0 dB: p1 exceeds repeatability (0.3 oct = 3x), while p5 stays within (0.8 dB = 0.8x).
        var candB = new PythonReviewCandidateComparison(
            "b",
            Array.Empty<PythonReviewMetricComparison>(),
            new[]
            {
                new PythonReviewPointComparison("esquerdo", "p1", "central", new[]
                {
                    new PythonReviewMetricComparison("widthOct", 0.2, 0.5, 0.3, 0.05, false),
                    new PythonReviewMetricComparison("lossDb", 1.0, 1.0, 0.0, 0.05, true)
                }, okCurve, okCurve, WithinTolerance: false),
                new PythonReviewPointComparison("esquerdo", "p5", "central", new[]
                {
                    new PythonReviewMetricComparison("widthOct", 0.9, 0.9, 0.0, 0.05, true),
                    new PythonReviewMetricComparison("lossDb", 1.0, 1.8, 0.8, 0.05, false)
                }, okCurve, okCurve, WithinTolerance: false)
            },
            WithinTolerance: false);

        var report = new PythonReviewReport(
            PythonReviewStatus.Ok,
            Message: null,
            ContractVersion: "1.0",
            JunctionClassName: "grave",
            Tolerances: PythonReviewTolerances.Default,
            Calculation: new[] { candA, candB },
            Criterion: new PythonReviewCriterionStage(
                new[] { "a", "b" }, new[] { "b", "a" }, "a", "b", Agrees: false, Compared: false),
            Positions: new[]
            {
                new PythonReviewPositionResult(
                    "central", new[] { "a", "b" }, new[] { "b", "a" }, "a", "b", Agrees: false, WithinTolerance: false)
            },
            Divergence: PythonReviewDivergenceKind.Calculation,
            CSharpCriteria: "C#",
            PythonCriteria: "Python",
            SharedOrigin: "Shared",
            ElapsedMs: 1.0);

        GuidedMeasurementPlan plan = GuidedMeasurementPlanner.Plan(
            report, repeatabilityDb: 1.0, repeatabilityWidthOct: 0.1, currentCandidateKey: "a");

        Assert.True(plan.TrialNeeded);
        Assert.Contains(plan.Steps, step =>
            step.Kind == GuidedTrialKind.Sum &&
            step.Position == "central" &&
            step.PointId == "p1");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // T30 — Finding #8: Atomic DecideGuidedDecision prevents concurrent measurement interleaving
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task T30_ConcurrentDecideCallsNeverInterleaveMeasurements()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        var channel = new ChannelConfig(
            "mb-left", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
            PeqBank: DeclaredPeqBank.ConfirmedEmpty);
        state.LoadDocument(BaseProject(channel));

        var predictions = new GuidedPredictionSnapshot(
            Now, "1.0", "outro", "Ok", null, "Calculation", "a", "b", "a",
            new[] { new GuidedPositionChoice("central", "a", "b", false) },
            new[]
            {
                new GuidedCandidatePrediction("b", null, null, new[]
                {
                    new GuidedPointPrediction("central", "p1", "left", null, null, 2.0, 5.0, null, null)
                })
            });
        var step = new GuidedMeasurementStep(
            "soma-central", GuidedTrialKind.Sum, GuidedWay.Sum, "central", "p1", "b", "Medir soma", Required: true);
        var plan = new GuidedMeasurementPlan(
            true, "Diverge", new[] { "central" }, new[] { "a", "b" }, new[] { step }, "b", false);
        var record = new GuidedDecisionRecord(
            "d1", "r1", "v0", "a", Now, null, 0.1, 0.1,
            predictions, plan, Array.Empty<GuidedMeasurement>(), null, null);
        state.AddGuidedDecision(record);

        var m1 = new GuidedMeasurement("soma-central", GuidedTrialKind.Sum, GuidedWay.Sum, "central", "b", 80.0, LossDb: 2.0);
        var m2 = new GuidedMeasurement("soma-central", GuidedTrialKind.Sum, GuidedWay.Sum, "central", "b", 80.0, LossDb: 5.0);

        Task<(GuidedDecisionRecord? Record, string? Error)> t1 = Task.Run(() =>
        {
            try { return (state.DecideGuidedDecision("d1", new[] { m1 }), (string?)null); }
            catch (GuidedDecisionRefusal ex) { return ((GuidedDecisionRecord?)null, ex.Code); }
        });
        Task<(GuidedDecisionRecord? Record, string? Error)> t2 = Task.Run(() =>
        {
            try { return (state.DecideGuidedDecision("d1", new[] { m2 }), (string?)null); }
            catch (GuidedDecisionRefusal ex) { return ((GuidedDecisionRecord?)null, ex.Code); }
        });

        var results = await Task.WhenAll(t1, t2);
        var winner = Assert.Single(results, r => r.Record is not null).Record!;
        var loser = Assert.Single(results, r => r.Error is not null);

        Assert.Equal(GuidedDecisionCodes.AlreadyFinalizedCode, loser.Error);
        Assert.Single(winner.Measurements);
        double measuredLoss = winner.Measurements[0].LossDb!.Value;
        GuidedEngine expectedCorrect = Math.Abs(measuredLoss - 2.0) < 1e-6 ? GuidedEngine.CSharp : GuidedEngine.Python;
        Assert.Equal(expectedCorrect, winner.Outcome!.CorrectEngine);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // T30 — Contract fix: FromLeveled never bypasses candidateVariantIds when a validated map is supplied
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void T30_FromLeveled_DoesNotBypassRejectedVariantWhoseIdEqualsAcousticKey()
    {
        const string key0 = "0|0|0.000|0.000|0:0.000:0.000";
        const string keyPlus4 = "0|0|4.000|0.000|0:0.000:0.000";

        var car = new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            Array.AsReadOnly(new[]
            {
                new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 80.0),
                new ChannelSetup("mb-left", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 80.0),
                new ChannelSetup("mb-right", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, 80.0)
            }));
        var baseChannels = Array.AsReadOnly(new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-left", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-right", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty)
        });
        // Variant whose Id coincides with key0, but has 5 ms sub delay and is therefore rejected by the resolver.
        var rejectedChannels = Array.AsReadOnly(new[]
        {
            new ChannelConfig("sub", 5.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-left", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-right", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty)
        });
        var validPlus4Channels = Array.AsReadOnly(new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-left", 0.0, false, -4.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-right", 0.0, false, -4.0, null, null, null, null, FiltersDeclared: true,
                PeqBank: DeclaredPeqBank.ConfirmedEmpty)
        });
        var doc = new ProjectDocument(
            ProjectDocument.CurrentFormatVersion, "p-bypass", "P", Now, Now, car,
            new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
            null,
            Array.AsReadOnly(new[] { new ConfigVersion("v0", 0, ConfigKind.Raw, Now, "Base", null, baseChannels) }),
            Array.AsReadOnly(new[] { new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, Now) }),
            Array.Empty<CaptureDocument>(),
            Array.AsReadOnly(new[]
            {
                new VariantDocument(key0, "Sub 5ms Coincident ID", "v0", rejectedChannels, "manual"),
                new VariantDocument("variant-plus4db", "+4 dB", "v0", validPlus4Channels, "manual")
            }));
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(doc);

        var record = new GuidedDecisionRecord(
            "d1", "r1", "v0", key0, Now, null, 0.1, 0.1,
            new GuidedPredictionSnapshot(Now, "1.0", "grave", "Ok", null, "Criterion", key0, keyPlus4, key0,
                Array.Empty<GuidedPositionChoice>(), Array.Empty<GuidedCandidatePrediction>()),
            new GuidedMeasurementPlan(true, "Diverge", new[] { "central" }, new[] { key0, keyPlus4 },
                Array.Empty<GuidedMeasurementStep>(), keyPlus4, true),
            Array.Empty<GuidedMeasurement>(), null, null);

        IReadOnlyDictionary<string, string> validatedMap =
            GuidedDecisionEndpoints.ResolveCandidateVariantIds(state.GetSnapshot(), record, explicitMap: null);
        Assert.False(validatedMap.ContainsKey(key0));
        Assert.Equal("variant-plus4db", validatedMap[keyPlus4]);

        AbVariant[] levelled =
        {
            new(key0, "Sub 5ms Coincident ID", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("variant-plus4db", "+4 dB", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };
        GuidedAbResult ab = GuidedAbResult.FromLeveled(
            levelled,
            preferredCandidateKey: keyPlus4,
            comparisons: 3,
            candidateKeys: new[] { key0, keyPlus4 },
            requiredCandidateKeys: new[] { key0, keyPlus4 },
            candidateVariantIds: validatedMap);

        Assert.False(ab.PairLevelled);
        Assert.False(ab.IsConclusive);
    }

    [Fact]
    public void T30_FromLeveled_EmptyValidatedMapDoesNotFallbackToDirectId()
    {
        AbVariant[] levelled =
        {
            new("a", "Variante A", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("b", "Variante B", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };
        var emptyMap = new Dictionary<string, string>(StringComparer.Ordinal);

        GuidedAbResult ab = GuidedAbResult.FromLeveled(
            levelled,
            preferredCandidateKey: "b",
            comparisons: 3,
            candidateKeys: new[] { "a", "b" },
            requiredCandidateKeys: new[] { "a", "b" },
            candidateVariantIds: emptyMap);

        Assert.False(ab.PairLevelled);
        Assert.False(ab.IsConclusive);
    }

    [Fact]
    public void T30_FromLeveled_ValidMapWithTwoDistinctLevelledVariantsIsConclusive()
    {
        const string keyA = "0|0|0.000|0.000|0:0.000:0.000";
        const string keyB = "0|1|0.000|0.000|0:0.000:0.000";
        AbVariant[] levelled =
        {
            new("var-1", "Var 1", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("var-2", "Var 2", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };
        var validMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [keyA] = "var-1",
            [keyB] = "var-2"
        };

        GuidedAbResult ab = GuidedAbResult.FromLeveled(
            levelled,
            preferredCandidateKey: keyB,
            comparisons: 3,
            candidateKeys: new[] { keyA, keyB },
            requiredCandidateKeys: new[] { keyA, keyB },
            candidateVariantIds: validMap);

        Assert.True(ab.PairLevelled);
        Assert.True(ab.IsConclusive);
    }

    [Fact]
    public void T30_FromLeveled_TwoCandidatesMappedToSameVariantIdIsInconclusive()
    {
        const string keyA = "0|0|0.000|0.000|0:0.000:0.000";
        const string keyB = "0|1|0.000|0.000|0:0.000:0.000";
        AbVariant[] levelled =
        {
            new("var-1", "Var 1", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("var-2", "Var 2", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };
        var duplicateMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [keyA] = "var-1",
            [keyB] = "var-1"
        };

        GuidedAbResult ab = GuidedAbResult.FromLeveled(
            levelled,
            preferredCandidateKey: keyB,
            comparisons: 3,
            candidateKeys: new[] { keyA, keyB },
            requiredCandidateKeys: new[] { keyA, keyB },
            candidateVariantIds: duplicateMap);

        Assert.False(ab.PairLevelled);
        Assert.False(ab.IsConclusive);
    }

    [Fact]
    public void T30_FromLeveled_NullMapPreservesLegacyDirectIdMatch()
    {
        AbVariant[] levelled =
        {
            new("a", "Candidato A", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("b", "Candidato B", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };

        GuidedAbResult ab = GuidedAbResult.FromLeveled(
            levelled,
            preferredCandidateKey: "b",
            comparisons: 3,
            candidateKeys: new[] { "a", "b" },
            requiredCandidateKeys: new[] { "a", "b" },
            candidateVariantIds: null);

        Assert.True(ab.PairLevelled);
        Assert.True(ab.IsConclusive);
    }

    [Fact]
    public void T30_FromLeveled_ValidatedMapTakesPrecedenceOverCoincidentVariantId()
    {
        const string keyA = "0|0|0.000|0.000|0:0.000:0.000";
        const string keyB = "0|1|0.000|0.000|0:0.000:0.000";
        AbVariant[] levelled =
        {
            new("variant-a", "Var A", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new("variant-b", "Var B", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false),
            new(keyB, "Coincident ID", "v0", LevelDb: 80.0, TrimDb: 0.0, ResidualDb: 0.0, Clamped: false)
        };

        // 1) Validated map points keyB to "variant-b" (levelled) -> accepted via validated map.
        var explicitValidMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [keyA] = "variant-a",
            [keyB] = "variant-b"
        };
        GuidedAbResult abValid = GuidedAbResult.FromLeveled(
            levelled,
            preferredCandidateKey: keyB,
            comparisons: 3,
            candidateKeys: new[] { keyA, keyB },
            requiredCandidateKeys: new[] { keyA, keyB },
            candidateVariantIds: explicitValidMap);
        Assert.True(abValid.PairLevelled);
        Assert.True(abValid.IsConclusive);

        // 2) Validated map points keyB to an unlevelled ID: must NOT fall back to the coincident levelled ID keyB.
        var explicitUnlevelledMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [keyA] = "variant-a",
            [keyB] = "variant-not-levelled"
        };
        GuidedAbResult abRejected = GuidedAbResult.FromLeveled(
            levelled,
            preferredCandidateKey: keyB,
            comparisons: 3,
            candidateKeys: new[] { keyA, keyB },
            requiredCandidateKeys: new[] { keyA, keyB },
            candidateVariantIds: explicitUnlevelledMap);
        Assert.False(abRejected.PairLevelled);
        Assert.False(abRejected.IsConclusive);
    }
}
