using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T20.3 persistence and routes the audit demanded: the gain stage map and the step tests survive the project file,
/// and the HTTP routes really read and write them.
/// </summary>
public class EnvelopePersistenceTests
{
    [Fact]
    public void TheMapAndTheTrialsSurviveTheProjectFile()
    {
        ProjectDocument project = Project() with
        {
            EnvelopeMap = Map(),
            EnvelopeTrials = new[] { Trial() }
        };

        string json = ProjectSerializer.Serialize(project);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);

        Assert.True(loaded.IsLoaded, loaded.Message);
        ProjectDocument roundTrip = loaded.Project!;

        Assert.NotNull(roundTrip.EnvelopeMap);
        Assert.Equal("Pioneer DMH-1770NEX", roundTrip.EnvelopeMap!.Source.Name);
        Assert.Equal(3, roundTrip.EnvelopeMap.Controls.Count);
        Assert.True(roundTrip.EnvelopeMap.IsShared("amp-front"));
        Assert.Equal(new[] { "midbass-l", "midbass-r" }, roundTrip.EnvelopeMap.ChannelsOf("amp-front"));

        Assert.NotNull(roundTrip.EnvelopeTrials);
        StepTestTrial trial = Assert.Single(roundTrip.EnvelopeTrials!);
        Assert.Equal("sub", trial.ChannelId);
        Assert.Equal(3.0, trial.MaxGainCeilingDb);
        StepTestStep step = Assert.Single(trial.Steps);
        Assert.Equal(StepTestInstrument.Oscilloscope, step.Instrument);
        Assert.True(step.ClippingObserved);
    }

    [Fact]
    public void AProjectWithoutAMapOrTrialsStillLoads()
    {
        // The fields are optional, so a project written before T20 — and one that simply declares neither — reads back.
        ProjectDocument project = Project();

        string json = ProjectSerializer.Serialize(project);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);

        Assert.True(loaded.IsLoaded, loaded.Message);
        Assert.Null(loaded.Project!.EnvelopeMap);
        Assert.Null(loaded.Project.EnvelopeTrials);
    }

    [Fact]
    public void AMapWithAnEmptyControlIsRefusedBeforeItIsWritten()
    {
        // The validator refuses a control that names no channel, so a saved project opens again.
        ProjectDocument project = Project() with
        {
            EnvelopeMap = Map() with
            {
                Controls = new[] { new GainControl("vazio", "Vazio", GainControlKind.Amplifier, Array.Empty<string>()) }
            }
        };

        Assert.Throws<ArgumentException>(() => ProjectSerializer.Serialize(project));
    }

    [Fact]
    public void ATrialWithANonPositiveFrequencyIsRefusedBeforeItIsWritten()
    {
        ProjectDocument project = Project() with
        {
            EnvelopeTrials = new[]
            {
                new StepTestTrial(
                    "sub",
                    new[] { new StepTestStep(-3.0, 10.0, 4.0, false, 0.0, StepTestInstrument.Oscilloscope) })
            }
        };

        Assert.Throws<ArgumentException>(() => ProjectSerializer.Serialize(project));
    }

    [Fact]
    public void TheSessionCarriesTheMapAndTheTrialsThroughSaveAndLoad()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetEnvelopeMap(Map());
        state.AddEnvelopeTrial(Trial());

        ProjectDocument document = state.BuildProjectDocument("envelope");
        Assert.NotNull(document.EnvelopeMap);
        Assert.Single(document.EnvelopeTrials!);

        var restored = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(restored.LoadDocument(document).IsLoaded);

        WizardSessionSnapshot snapshot = restored.GetSnapshot();
        Assert.NotNull(snapshot.EnvelopeMap);
        Assert.Single(snapshot.EnvelopeTrials!);
    }

    [Fact]
    public void TheMapRouteDeclaresAndReadsTheMap()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        // Nothing declared yet: the read is a 404, not an empty map.
        Assert.IsType<ProblemHttpResult>(EnvelopeEndpoints.GetMap(state).Result);

        var put = Assert.IsType<JsonHttpResult<GainStageMapDto>>(
            EnvelopeEndpoints.PutMap(Request(), state).Result);
        Assert.Equal(StatusCodes.Status200OK, put.StatusCode);
        Assert.Equal("Pioneer DMH-1770NEX", put.Value!.SourceName);

        var get = Assert.IsType<JsonHttpResult<GainStageMapDto>>(EnvelopeEndpoints.GetMap(state).Result);
        Assert.Equal(StatusCodes.Status200OK, get.StatusCode);
        Assert.True(Assert.Single(get.Value!.Controls, control => control.ControlId == "amp-front").Shared);
    }

    [Fact]
    public void TheTrialRouteRecordsTheTrialAndReturnsTheEnvelope()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        string? revision = state.SetEnvelopeMap(Map());

        var result = Assert.IsType<JsonHttpResult<OperationalEnvelopeDto>>(
            EnvelopeEndpoints.PostTrial(TrialRequest() with { MapRevision = revision }, state).Result);

        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        ChannelEnvelopeDto sub = Assert.Single(result.Value!.Channels, channel => channel.ChannelId == "sub");
        Assert.Equal(3.0, sub.MaxGainCeilingDb.Value);
        Assert.Equal("Measured", sub.MaxGainCeilingDb.Origin);

        // The clipping was observed on an oscilloscope, which sees the amplifier's output, so it is certified.
        Assert.True(sub.CertifiesAmplifierClipping);
        Assert.False(sub.CertifiesExcursion);
        Assert.False(sub.CertifiesThermalLimit);

        // The trial was recorded in the session.
        Assert.Single(state.GetSnapshot().EnvelopeTrials!);
    }

    [Fact]
    public void TheTrialRouteRefusesADspMeterAsAClippingCertificate()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        string? revision = state.SetEnvelopeMap(Map());

        StepTestTrialRequest request = TrialRequest() with
        {
            MapRevision = revision,
            Steps = new[]
            {
                new StepTestStepDto(-3.0, null, null, false, 50.0, "DspMeter", null, null, true, true)
            }
        };

        var result = Assert.IsType<JsonHttpResult<OperationalEnvelopeDto>>(
            EnvelopeEndpoints.PostTrial(request, state).Result);

        ChannelEnvelopeDto sub = Assert.Single(result.Value!.Channels, channel => channel.ChannelId == "sub");
        Assert.False(sub.CertifiesAmplifierClipping);
        Assert.False(sub.CertifiesExcursion);
    }

    [Fact]
    public void TheTrialRouteNeedsAMapFirst()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        var problem = Assert.IsType<ProblemHttpResult>(EnvelopeEndpoints.PostTrial(TrialRequest(), state).Result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
    }

    [Fact]
    public void TheInvalidateRouteUsesTheProjectsRealVersionsAndVariants()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project() with
        {
            ConfigVersions = new[]
            {
                Version("v0", "sub", "midbass-l", "midbass-r"),
                Version("v1", "sub")
            },
            Variants = new[] { Variant("variante-a", "midbass-r") },
            EnvelopeMap = Map()
        });

        var result = Assert.IsType<JsonHttpResult<SharedControlInvalidationDto>>(
            EnvelopeEndpoints.Invalidate("amp-front", state).Result);

        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.Equal(new[] { "midbass-l", "midbass-r" }, result.Value!.Channels);
        Assert.Equal(new[] { "v0" }, result.Value.InvalidatedConfigVersionIds);
        Assert.Equal(new[] { "variante-a" }, result.Value.InvalidatedVariantIds);
    }

    [Fact]
    public void TheInvalidateRouteRefusesAnUnknownControl()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetEnvelopeMap(Map());

        var problem = Assert.IsType<ProblemHttpResult>(EnvelopeEndpoints.Invalidate("nao-existe", state).Result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);
    }

    [Fact]
    public void TheJunctionLimitsRestrictTheChannelsToTheJunctionsOwn()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetCarSetup(new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null, FsHz: 28.0),
                new ChannelSetup("midbass-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, null, FsHz: 60.0),
                new ChannelSetup("tweeter-l", "Tweeter L", 3, ChannelRole.Tweeter, ChannelSide.Left, null, FsHz: 900.0)
            }));

        IReadOnlyList<JunctionSafeLimitsDto> junctions = EnvelopeEndpoints.ToJunctionLimits(state.GetSnapshot());

        // The bass junction is about the sub and the midbasses; the tweeter belongs to the top junction only.
        JunctionSafeLimitsDto bass = Assert.Single(junctions, junction => junction.Junction == "sub-midbass");
        Assert.Equal(
            new[] { "midbass-l", "sub" },
            bass.FsHzByChannel.Keys.Order(StringComparer.Ordinal));
        Assert.False(bass.FsHzByChannel.ContainsKey("tweeter-l"));
        // The subwoofer follows its subsonic policy and has no Fs floor.
        Assert.Equal(new[] { "midbass-l" }, bass.MinSafeHighPassHzByChannel.Keys);

        JunctionSafeLimitsDto top = Assert.Single(junctions, junction => junction.Junction == "midrange-tweeter");
        Assert.Equal(new[] { "tweeter-l" }, top.FsHzByChannel.Keys);

        // No distortion was measured, so no crossing is reported — an empty map, never a zero.
        Assert.Empty(bass.ThdCrossingHzByChannel);
    }

    [Fact]
    public void TheJunctionLimitsReportTheFrequencyWhereTheThdCrossesTheJunctionsLimit()
    {
        // A measured THD that rises above the bass junction's 10 % at 60 Hz: the crossing is reported for the sub, and
        // only for the junction the sub belongs to.
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project() with
        {
            Car = new CarSetup(
                ListeningPosition.Driver,
                SteeringSide.Lhd,
                new[]
                {
                    new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null, FsHz: 28.0),
                    new ChannelSetup("midbass-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, null, FsHz: 60.0)
                }),
            ConfigVersions = new[] { Version("v0", "sub", "midbass-l") },
            Rounds = new[] { new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, DateTimeOffset.UnixEpoch) },
            Captures = new[] { Capture("cap-sub", "sub", "r1", new DistortionRecord(
                FrequenciesHz: new[] { 30.0, 40.0, 60.0, 80.0 },
                FundamentalDb: new double?[] { -20.0, -20.0, -20.0, -20.0 },
                HarmonicRatio: new Dictionary<int, double?[]>(),
                ThdRatio: new double?[] { 0.02, 0.05, 0.12, 0.15 },
                NoiseFloorRatio: new double?[] { 0.001, 0.001, 0.001, 0.001 },
                UnreliableOrders: Array.Empty<int>(),
                Warnings: Array.Empty<string>())) }
        });

        IReadOnlyList<JunctionSafeLimitsDto> junctions = EnvelopeEndpoints.ToJunctionLimits(state.GetSnapshot());

        JunctionSafeLimitsDto bass = Assert.Single(junctions, junction => junction.Junction == "sub-midbass");
        Assert.Equal(60.0, bass.ThdCrossingHzByChannel["sub"]);

        // The top junction does not carry the sub, so it reports no crossing for it.
        JunctionSafeLimitsDto top = Assert.Single(junctions, junction => junction.Junction == "midrange-tweeter");
        Assert.Empty(top.ThdCrossingHzByChannel);
    }

    [Fact]
    public void AThdThatNeverCrossesTheLimitReportsNoCrossing()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project() with
        {
            Car = new CarSetup(
                ListeningPosition.Driver,
                SteeringSide.Lhd,
                new[] { new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null) }),
            ConfigVersions = new[] { Version("v0", "sub") },
            Rounds = new[] { new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, DateTimeOffset.UnixEpoch) },
            Captures = new[] { Capture("cap-sub", "sub", "r1", new DistortionRecord(
                FrequenciesHz: new[] { 30.0, 40.0, 60.0 },
                FundamentalDb: new double?[] { -20.0, -20.0, -20.0 },
                HarmonicRatio: new Dictionary<int, double?[]>(),
                ThdRatio: new double?[] { 0.02, 0.05, 0.08 },
                NoiseFloorRatio: new double?[] { 0.001, 0.001, 0.001 },
                UnreliableOrders: Array.Empty<int>(),
                Warnings: Array.Empty<string>())) }
        });

        IReadOnlyList<JunctionSafeLimitsDto> junctions = EnvelopeEndpoints.ToJunctionLimits(state.GetSnapshot());

        JunctionSafeLimitsDto bass = Assert.Single(junctions, junction => junction.Junction == "sub-midbass");
        Assert.Empty(bass.ThdCrossingHzByChannel);
    }

    private static CaptureDocument Capture(
        string id, string channelId, string roundId, DistortionRecord distortion) => new(
        Id: id,
        ChannelId: channelId,
        PointId: "p5",
        RoundId: roundId,
        Kind: CaptureKind.Acoustic,
        Sum: null,
        SampleRateHz: 48_000,
        PeakIndex: 0,
        ImpulseFloat32Base64: Float32Base64.Encode(new[] { 1.0f }),
        CoherenceFloat32Base64: null,
        HasLoopbackReference: true,
        IsMinimumPhase: false,
        CalibrationApplied: false,
        LowFrequencyHz: 20.0,
        HighFrequencyHz: 20_000.0,
        Source: CaptureSource.Native,
        MicPeakDbfs: -20.0,
        LoopbackPeakDbfs: -20.0,
        Clipping: false,
        Quality: null,
        Distortion: distortion,
        CreatedUtc: DateTimeOffset.UnixEpoch,
        Processing: null,
        Quantity: null,
        GroupId: null,
        MemberChannelIds: null);

    private static ProjectDocument Project() => new(
        ProjectDocument.CurrentFormatVersion,
        "envelope",
        "Envelope",
        DateTimeOffset.UnixEpoch,
        DateTimeOffset.UnixEpoch,
        new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.Empty<ChannelSetup>()),
        new ProfileState(
            "steg-ss-dsp12",
            new Dictionary<string, FactState>(StringComparer.Ordinal),
            null),
        null,
        Array.Empty<ConfigVersion>(),
        Array.Empty<RoundDocument>(),
        Array.Empty<CaptureDocument>(),
        Array.Empty<VariantDocument>());

    private static GainStageMap Map() => new(
        new SourceStage("Pioneer DMH-1770NEX", 4.0, "fonte-volume"),
        Array.Empty<DspInputStage>(),
        Array.Empty<DspOutputStage>(),
        new[]
        {
            new AmplifierStage("amp-front", "Amplificador frontal", "midbass-l", false, 100.0, 4.0, 0.0, 6.0),
            new AmplifierStage("amp-sub", "Amplificador do sub", "sub", true, 500.0, 4.0, 0.0, 6.0)
        },
        new[]
        {
            new DriverStage("sub", "Subwoofer", 500.0, 4.0, 28.0),
            new DriverStage("midbass-l", "Midbass L", 100.0, 4.0, 60.0),
            new DriverStage("midbass-r", "Midbass R", 100.0, 4.0, 50.0)
        },
        new[]
        {
            new GainControl("fonte-volume", "Volume da fonte", GainControlKind.Source, new[] { "midbass-l", "midbass-r" }),
            new GainControl("amp-front", "Ganho frontal", GainControlKind.Amplifier, new[] { "midbass-l", "midbass-r" }),
            new GainControl("amp-sub", "Ganho do sub", GainControlKind.Amplifier, new[] { "sub" })
        });

    private static GainStageMapRequest Request() => new(
        new SourceStageDto("Pioneer DMH-1770NEX", 4.0, "fonte-volume"),
        Array.Empty<DspInputStageDto>(),
        Array.Empty<DspOutputStageDto>(),
        new[]
        {
            new AmplifierStageDto("amp-front", "Amplificador frontal", "midbass-l", false, 100.0, 4.0, 0.0, 6.0),
            new AmplifierStageDto("amp-sub", "Amplificador do sub", "sub", true, 500.0, 4.0, 0.0, 6.0)
        },
        new[]
        {
            new DriverStageDto("sub", "Subwoofer", 500.0, 4.0, 28.0),
            new DriverStageDto("midbass-l", "Midbass L", 100.0, 4.0, 60.0),
            new DriverStageDto("midbass-r", "Midbass R", 100.0, 4.0, 50.0)
        },
        new[]
        {
            new GainControlDto("fonte-volume", "Volume da fonte", "Source", true, new[] { "midbass-l", "midbass-r" }),
            new GainControlDto("amp-front", "Ganho frontal", "Amplifier", true, new[] { "midbass-l", "midbass-r" }),
            new GainControlDto("amp-sub", "Ganho do sub", "Amplifier", false, new[] { "sub" })
        });

    private static StepTestTrial Trial() => new(
        "sub",
        new[]
        {
            new StepTestStep(-3.0, 10.0, 4.0, false, 50.0, StepTestInstrument.Oscilloscope,
                NoiseFloorDbfs: -80.0, ReferenceLevelDbfs: -6.0, CompressionObserved: true, ClippingObserved: true)
        },
        DigitalHeadroomDb: 6.0,
        ElectricalHeadroomDb: 3.0,
        MaxGainCeilingDb: 3.0,
        ObservedCompressionOnsetDb: -3.0,
        ObservedClippingOnsetDb: -3.0,
        TestedRangeDb: 9.0);

    private static StepTestTrialRequest TrialRequest() => new(
        "sub",
        new[]
        {
            new StepTestStepDto(-3.0, 10.0, 4.0, false, 50.0, "Oscilloscope", -80.0, -6.0, true, true)
        },
        DigitalHeadroomDb: 6.0,
        ElectricalHeadroomDb: 3.0,
        MaxGainCeilingDb: 3.0,
        TestedRangeDb: 9.0);

    private static ConfigVersion Version(string id, params string[] channels) => new(
        id,
        int.Parse(id[1..], System.Globalization.CultureInfo.InvariantCulture),
        ConfigKind.Raw,
        DateTimeOffset.UnixEpoch,
        null,
        null,
        channels.Select(channel => new ChannelConfig(
            channel, 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true)).ToArray());

    private static VariantDocument Variant(string id, params string[] channels) => new(
        id,
        id,
        "v0",
        channels.Select(channel => new ChannelConfig(
            channel, 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true)).ToArray(),
        "teste");
}
