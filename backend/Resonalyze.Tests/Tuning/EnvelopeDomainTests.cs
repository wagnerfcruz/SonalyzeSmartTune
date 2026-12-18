using Resonalyze.Dsp;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Profiles;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>The T20 domain: the origin of a limit, the chain's gain map, the operational envelope and the rule that a
/// shared physical control invalidates every preset that uses it.</summary>
public class EnvelopeDomainTests
{
    [Fact]
    public void ALimitIsMeasuredOnlyWhenATestObservedIt()
    {
        // A test that observed the limit certifies it; one that did not certifies nothing.
        Assert.Equal(LimitOrigin.Measured, LimitOriginRules.FromMeasurement(observed: true));
        Assert.Equal(LimitOrigin.Unknown, LimitOriginRules.FromMeasurement(observed: false));

        // A datasheet states a nominal limit, never a measured one.
        Assert.Equal(LimitOrigin.Nominal, LimitOriginRules.FromSpecification(stated: true));
        Assert.Equal(LimitOrigin.Unknown, LimitOriginRules.FromSpecification(stated: false));
    }

    [Fact]
    public void CombiningLimitsCanOnlyLowerTheTrust()
    {
        Assert.Equal(LimitOrigin.Measured, LimitOriginRules.Weakest(LimitOrigin.Measured, LimitOrigin.Measured));
        Assert.Equal(LimitOrigin.Nominal, LimitOriginRules.Weakest(LimitOrigin.Measured, LimitOrigin.Nominal));
        Assert.Equal(LimitOrigin.Unknown, LimitOriginRules.Weakest(LimitOrigin.Nominal, LimitOrigin.Unknown));
        Assert.Equal(LimitOrigin.Unknown, LimitOriginRules.Weakest(LimitOrigin.Measured, LimitOrigin.Unknown));

        // A list with no limit is not trusted at all.
        Assert.Equal(LimitOrigin.Unknown, LimitOriginRules.Weakest(Array.Empty<LimitOrigin>()));
        Assert.Equal(
            LimitOrigin.Nominal,
            LimitOriginRules.Weakest(new[] { LimitOrigin.Measured, LimitOrigin.Nominal, LimitOrigin.Measured }));
    }

    [Fact]
    public void ANominalLimitNeverPassesForAMeasuredOne()
    {
        StageLimit nominal = StageLimit.Nominal(120.0);
        Assert.True(nominal.IsKnown);
        Assert.Equal(120.0, nominal.Value);
        Assert.Equal(LimitOrigin.Nominal, nominal.Origin);

        // The measured reading is the only one a caller may treat as observed; a nominal limit has none.
        Assert.Null(nominal.MeasuredValue);
        Assert.Equal(120.0, StageLimit.Measured(120.0).MeasuredValue);
        Assert.Null(StageLimit.Unknown.MeasuredValue);
    }

    [Fact]
    public void ALimitWithoutANumberIsUnknownWhateverOriginTheCallerPassed()
    {
        // A missing number can never be read as a measured one, even when the caller claims it measured it.
        StageLimit missing = StageLimit.Of(null, LimitOrigin.Measured);
        Assert.False(missing.IsKnown);
        Assert.Equal(LimitOrigin.Unknown, missing.Origin);
        Assert.Null(missing.MeasuredValue);

        Assert.Equal(LimitOrigin.Measured, StageLimit.Of(3.0, LimitOrigin.Measured).Origin);
        Assert.Equal(LimitOrigin.Nominal, StageLimit.Of(3.0, LimitOrigin.Nominal).Origin);
    }

    [Fact]
    public void AControlThatFeedsMoreThanOneChannelIsShared()
    {
        GainStageMap map = Map();

        Assert.True(map.IsShared("amp-front"));
        Assert.False(map.IsShared("amp-sub"));
        Assert.False(map.IsShared("nao-existe"));

        Assert.Equal(new[] { "midbass-l", "midbass-r" }, map.ChannelsOf("amp-front"));
        Assert.Empty(map.ChannelsOf("nao-existe"));
        Assert.Null(map.Control("nao-existe"));
    }

    [Fact]
    public void AChannelCanSitBehindMoreThanOneControl()
    {
        GainStageMap map = Map();

        // The midbass left is fed by the source's volume and by the front amplifier's dial.
        Assert.Equal(
            new[] { "fonte-volume", "amp-front" },
            map.ControlsOf("midbass-l").Select(control => control.ControlId));
        Assert.Empty(map.ControlsOf("nao-existe"));
    }

    [Fact]
    public void ChangingASharedControlInvalidatesEveryPresetThatUsesIt()
    {
        GainStageMap map = Map();
        var versions = new[]
        {
            new ConfigVersionRef("v0", new[] { "sub", "midbass-l", "midbass-r" }),
            new ConfigVersionRef("v1", new[] { "sub" }),
            new ConfigVersionRef("v2", new[] { "midbass-r" })
        };
        var variants = new[]
        {
            new VariantRef("variante-a", new[] { "midbass-l" }),
            new VariantRef("variante-b", new[] { "sub" })
        };

        SharedControlInvalidationResult result = SharedControlInvalidation.Of(map, "amp-front", versions, variants);

        Assert.Equal("amp-front", result.ControlId);
        Assert.Equal(new[] { "midbass-l", "midbass-r" }, result.Channels);

        // v0 uses both midbasses, v2 uses the right one; v1 uses only the sub, which the control does not feed.
        Assert.Equal(new[] { "v0", "v2" }, result.InvalidatedConfigVersionIds);
        Assert.Equal(new[] { "variante-a" }, result.InvalidatedVariantIds);
    }

    [Fact]
    public void ChangingAControlThatFeedsOneChannelInvalidatesOnlyThatChannelsPresets()
    {
        GainStageMap map = Map();
        var versions = new[]
        {
            new ConfigVersionRef("v0", new[] { "sub", "midbass-l" }),
            new ConfigVersionRef("v1", new[] { "midbass-l" })
        };

        SharedControlInvalidationResult result =
            SharedControlInvalidation.Of(map, "amp-sub", versions, Array.Empty<VariantRef>());

        Assert.Equal(new[] { "sub" }, result.Channels);
        Assert.Equal(new[] { "v0" }, result.InvalidatedConfigVersionIds);
        Assert.Empty(result.InvalidatedVariantIds);
    }

    [Fact]
    public void ChangingAControlTheMapDoesNotKnowInvalidatesNothing()
    {
        GainStageMap map = Map();
        var versions = new[] { new ConfigVersionRef("v0", new[] { "sub", "midbass-l" }) };

        SharedControlInvalidationResult result =
            SharedControlInvalidation.Of(map, "nao-existe", versions, Array.Empty<VariantRef>());

        Assert.Empty(result.Channels);
        Assert.Empty(result.InvalidatedConfigVersionIds);
        Assert.Empty(result.InvalidatedVariantIds);
    }

    [Fact]
    public void AnEnvelopeWithNoChannelHasEveryLimitUnknown()
    {
        ChannelEnvelope unknown = ChannelEnvelope.Unknown("sub");

        Assert.Equal("sub", unknown.ChannelId);
        Assert.All(
            new[]
            {
                unknown.DigitalHeadroomDb, unknown.ElectricalHeadroomDb, unknown.MaxGainCeilingDb,
                unknown.CompressionOnsetDb, unknown.ClippingOnsetDb, unknown.TestedRangeDb
            },
            limit =>
            {
                Assert.False(limit.IsKnown);
                Assert.Equal(LimitOrigin.Unknown, limit.Origin);
            });
    }

    [Fact]
    public void TheEnvelopeFindsItsChannelById()
    {
        var envelope = new OperationalEnvelope(new[]
        {
            ChannelEnvelope.Unknown("sub"),
            ChannelEnvelope.Unknown("midbass-l")
        });

        Assert.Equal("midbass-l", envelope.Channel("midbass-l")!.ChannelId);
        Assert.Null(envelope.Channel("nao-existe"));
        Assert.Empty(OperationalEnvelope.Empty.Channels);
    }

    [Fact]
    public void TheNeutralProfileIsTheFirstCatalogEntryAndStatesNoManufacturer()
    {
        DspProcessorPreset neutral = DspProcessorCatalog.NeutralPreset;

        Assert.Same(DspProcessorCatalog.Presets[0], neutral);
        Assert.Equal(DspProcessorCatalog.NeutralPresetId, neutral.Id);
        Assert.Equal("dsp-padrao-generico", neutral.Id);
        Assert.Equal(string.Empty, neutral.Manufacturer);
        Assert.Equal("DSP Padrão / Genérico", neutral.DisplayName);
        Assert.Null(neutral.Facts);
        Assert.Same(neutral, DspProcessorCatalog.Preset(DspProcessorCatalog.NeutralPresetId));
    }

    [Fact]
    public void TheNeutralProfileAnswersWithTheCatalogGenericDefaults()
    {
        DeviceProfile neutral = DeviceProfile.FromPreset(DspProcessorCatalog.NeutralPresetId);

        Assert.Equal(DspProcessorCatalog.NeutralPresetId, neutral.PresetId);
        Assert.Equal("DSP Padrão / Genérico", neutral.DisplayName);
        Assert.Equal(48_000, neutral.SampleRateHz.Value);
        Assert.Equal(PeqQConvention.Rbj, neutral.QConvention);
        Assert.False(neutral.HasDelayStep);
        Assert.Equal(1000.0 / 48_000, neutral.Grid.DelayStepMs);
        Assert.Equal(AutoAlignmentEngine.DefaultMaxDelayMs, neutral.MaxDelayMs.Value);

        // Every fact is unverified: the neutral profile states nothing about a device nobody named.
        Assert.All(neutral.Facts.Values, fact => Assert.Equal(FactStatus.Unverified, fact.Status));
        Assert.False(neutral.CanProposeRotation);
        Assert.False(neutral.CanProposeAllPass);
    }

    [Fact]
    public void TheStegStaysInTheCatalogWithItsOwnFacts()
    {
        // The neutral profile is added, not swapped in: the STEG keeps its entry, its facts and its grid.
        DspProcessorPreset steg = Assert.Single(DspProcessorCatalog.Presets, preset => preset.Id == "steg-ss-dsp12");

        Assert.Equal("STEG", steg.Manufacturer);
        Assert.Equal("SS-DSP12", steg.ModelName);
        Assert.Equal(192_000, steg.SampleRateHz);
        Assert.Equal(0.01, steg.DelayStepMs);
        Assert.Equal(20.0, steg.MaxDelayMs);
        Assert.Same(DspDeviceFacts.Steg, steg.Facts);

        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        Assert.Equal(0.01, profile.Grid.DelayStepMs);
        Assert.Equal(2000, profile.Grid.MaxDelayTicks);
    }

    [Fact]
    public void EveryCatalogIdIsUniqueAndTheNeutralOneIsNotDerivedFromItsName()
    {
        // The neutral entry's name carries accents and a slash, so its id is stated rather than derived: a derived id
        // would be "dsp-padr-o-gen-rico" and would change with the display name.
        Assert.Equal(
            DspProcessorCatalog.Presets.Count,
            DspProcessorCatalog.Presets.Select(preset => preset.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(
            DspProcessorCatalog.Presets,
            preset => preset.Id.Contains("padr-o", StringComparison.Ordinal));
    }

    // The chain the tests read: a source volume feeding both midbasses, a front amplifier dial feeding both midbasses,
    // and a subwoofer amplifier feeding only the sub. Shared with the step-test tests, which read the same chain.
    internal static GainStageMap Map() => new(
        Source: new SourceStage("Pioneer DMH-1770NEX", MaxOutputLevelDbu: 4.0, VolumeControlId: "fonte-volume"),
        DspInputs: new[] { new DspInputStage(1, "Entrada A", SensitivityDbu: 2.0) },
        DspOutputs: new[]
        {
            new DspOutputStage(1, "sub"),
            new DspOutputStage(2, "midbass-l"),
            new DspOutputStage(3, "midbass-r")
        },
        Amplifiers: new[]
        {
            new AmplifierStage("amp-front", "Amplificador frontal", "midbass-l", Bridged: false, NominalPowerW: 100.0,
                NominalLoadOhms: 4.0, MinGainDb: 0.0, MaxGainDb: 6.0),
            new AmplifierStage("amp-sub", "Amplificador do sub", "sub", Bridged: true, NominalPowerW: 500.0,
                NominalLoadOhms: 4.0, MinGainDb: 0.0, MaxGainDb: 6.0)
        },
        Drivers: new[]
        {
            new DriverStage("sub", "Subwoofer 12\"", NominalPowerW: 500.0, ImpedanceOhms: 4.0, FsHz: 28.0),
            new DriverStage("midbass-l", "Midbass esquerdo", NominalPowerW: 100.0, ImpedanceOhms: 4.0, FsHz: 70.0),
            new DriverStage("midbass-r", "Midbass direito", NominalPowerW: 100.0, ImpedanceOhms: 4.0, FsHz: 70.0)
        },
        Controls: new[]
        {
            new GainControl("fonte-volume", "Volume da fonte", GainControlKind.Source, new[] { "midbass-l", "midbass-r" }),
            new GainControl("amp-front", "Ganho do amplificador frontal", GainControlKind.Amplifier,
                new[] { "midbass-l", "midbass-r" }),
            new GainControl("amp-sub", "Ganho do amplificador do sub", GainControlKind.Amplifier, new[] { "sub" })
        });
}
