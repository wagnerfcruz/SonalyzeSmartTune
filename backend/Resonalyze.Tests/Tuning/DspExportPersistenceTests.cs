using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Export;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Refinement;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T25.3 layer: the export record survives the project file, a project written before the exports still loads, the
/// validator and the integrity check refuse a broken record, the routes export and confer and persist what they
/// answered, and the DTOs never carry NaN or an infinity. Every read is checked under a pt-BR and an en-US culture,
/// because an export's numbers and order must not depend on the machine.
/// </summary>
public sealed class DspExportPersistenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 2, 8, 0, 0, TimeSpan.Zero);

    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");

    private static CarSetup Car() => new(
        ListeningPosition.Driver,
        SteeringSide.Lhd,
        new[]
        {
            new ChannelSetup("mb-left", "Midbass esquerdo", 2, ChannelRole.Midbass, ChannelSide.Left, 70.0),
            new ChannelSetup("tw-left", "Tweeter esquerdo", 1, ChannelRole.Tweeter, ChannelSide.Left, 62.0)
        });

    private static DeclaredPeqBank Bank() => DeclaredPeqBank.Known(new[]
    {
        new DeclaredPeqSlot(1, PeqBandType.Peaking, 120.0, -4.5, 6.0, PeqQConvention.Rbj, false, "teste"),
        new DeclaredPeqSlot(2, PeqBandType.LowShelf, 80.0, 3.0, 0.707, PeqQConvention.Rbj, false, "teste")
    });

    private static ChannelConfig Channel(string channelId, double delayMs = 0.0, double gainDb = 0.0) =>
        new(channelId, delayMs, false, gainDb, null, null, null, null, FiltersDeclared: true,
            PeqBank: channelId == "mb-left" ? Bank() : DeclaredPeqBank.Known(Array.Empty<DeclaredPeqSlot>()));

    private static ConfigVersion Version() =>
        new("v0", 0, ConfigKind.Manual, Now, "preset", null,
            Array.AsReadOnly(new[] { Channel("mb-left", delayMs: 1.38, gainDb: -3.0), Channel("tw-left") }));

    private static ProjectDocument Project() => new(
        ProjectDocument.CurrentFormatVersion,
        "projeto-t25",
        "Projeto T25",
        Now,
        Now,
        Car(),
        new ProfileState(Steg.PresetId, new Dictionary<string, FactState>(StringComparer.Ordinal), null),
        Target: null,
        ConfigVersions: Array.AsReadOnly(new[] { Version() }),
        Rounds: Array.AsReadOnly(new[] { new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, Now) }),
        Captures: Array.Empty<CaptureDocument>(),
        Variants: Array.Empty<VariantDocument>());

    private static DspExportPackage Package(ConfigVersion version) =>
        DspExporter.Export(version, Steg, Car(), DspExporter.Format("equalizer-apo"));

    private static DspExportRecord Record(string id = "exp-1") =>
        DspExportRecord.From(id, Package(Version()), Now);

    private static WizardSessionState State()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(Project()).IsLoaded);
        return state;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Persistence
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheExportRecordSurvivesTheProjectFile()
    {
        ProjectDocument project = Project() with { DspExports = new[] { Record() } };

        string json = ProjectSerializer.Serialize(project);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);

        Assert.True(loaded.IsLoaded, loaded.Message);
        DspExportRecord record = Assert.Single(loaded.Project!.Exports);
        Assert.Equal("exp-1", record.Id);
        Assert.Equal("v0", record.ConfigVersionId);
        Assert.Equal(RefinementRevision.BaseRevisionId, record.RevisionId);
        Assert.Equal(RefinementMemorySlot.A, record.Slot);
        Assert.Equal("equalizer-apo", record.FormatId);
        Assert.Equal(DspRoundTripVerdict.Pending, record.RoundTripVerdict);
        Assert.Null(record.VerifiedUtc);
        Assert.Equal(2, record.Files.Count);
        Assert.Equal(64, record.Files[0].ContentSha256.Length);
        Assert.Equal(2, record.Sheet.Count);
        Assert.Equal(2, record.Sheet[0].Slots.Count);
        Assert.Equal(PeqQConvention.Rbj, record.Sheet[0].QConvention);
        Assert.Contains(record.Files[0].OmittedOrManualFields, field => field.Field == "delay");
    }

    [Fact]
    public void AProjectWrittenBeforeTheExportsStillLoads()
    {
        // The member is optional: an old file has no dspExports key at all, and it reads as none.
        JsonObject root = JsonNode.Parse(ProjectSerializer.Serialize(Project()))!.AsObject();
        Assert.True(root.Remove("dspExports"));
        string withoutExports = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        Assert.DoesNotContain("dspExports", withoutExports, StringComparison.Ordinal);

        ProjectLoadResult loaded = ProjectSerializer.Deserialize(withoutExports);

        Assert.True(loaded.IsLoaded, loaded.Message);
        Assert.Empty(loaded.Project!.Exports);
        Assert.Null(loaded.Project.DspExports);
    }

    [Fact]
    public void AnExportNamingAVersionTheProjectLacksIsRefused()
    {
        ProjectDocument project = Project() with { DspExports = new[] { Record() with { ConfigVersionId = "v9" } } };

        string? problem = ProjectIntegrity.FindProblem(project);

        Assert.NotNull(problem);
        Assert.Contains("configVersions", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void ADuplicateExportIdIsRefused()
    {
        ProjectDocument project = Project() with { DspExports = new[] { Record(), Record() } };

        Assert.NotNull(ProjectIntegrity.FindProblem(project));
    }

    [Fact]
    public void AnEquivalentChannelWithDivergencesIsRefused()
    {
        DspExportRecord record = Record();
        DspExportFileRecord broken = record.Files[0] with
        {
            RoundTripVerdict = DspRoundTripVerdict.Equivalent,
            Divergences = new[] { new DspRoundTripDivergence(DspDivergenceCodes.BandMissing, "faltou") },
            VerifiedUtc = Now,
            ReadContentSha256 = record.Files[0].ContentSha256
        };
        DspExportRecord withBroken = record with { Files = new[] { broken, record.Files[1] } };

        Assert.NotNull(ProjectIntegrity.FindProblem(Project() with { DspExports = new[] { withBroken } }));
        Assert.Throws<ArgumentException>(
            () => ProjectSerializer.Serialize(Project() with { DspExports = new[] { withBroken } }));
    }

    [Fact]
    public void AVerifiedChannelWithoutItsTimestampIsRefused()
    {
        DspExportRecord record = Record();
        DspExportFileRecord broken = record.Files[0] with { RoundTripVerdict = DspRoundTripVerdict.Unsupported };
        DspExportRecord withBroken = record with { Files = new[] { broken, record.Files[1] } };

        Assert.NotNull(ProjectIntegrity.FindProblem(Project() with { DspExports = new[] { withBroken } }));
        Assert.Throws<ArgumentException>(
            () => ProjectSerializer.Serialize(Project() with { DspExports = new[] { withBroken } }));
    }

    [Fact]
    public void AVerifiedChannelWithoutItsReadHashIsRefused()
    {
        DspExportRecord record = Record();
        DspExportFileRecord broken = record.Files[0] with
        {
            RoundTripVerdict = DspRoundTripVerdict.Equivalent,
            VerifiedUtc = Now
        };
        DspExportRecord withBroken = record with { Files = new[] { broken, record.Files[1] } };

        Assert.NotNull(ProjectIntegrity.FindProblem(Project() with { DspExports = new[] { withBroken } }));
    }

    [Fact]
    public void ANonFiniteSheetNumberIsRefused()
    {
        DspExportRecord record = Record();
        DspExportSheetRow row = record.Sheet[0] with { DelayMs = double.NaN };
        DspExportRecord broken = record with { Sheet = new[] { row } };

        Assert.Throws<ArgumentException>(
            () => ProjectSerializer.Serialize(Project() with { DspExports = new[] { broken } }));
    }

    [Fact]
    public void AHashThatIsNotSixtyFourHexDigitsIsRefused()
    {
        DspExportRecord record = Record();
        DspExportFileRecord file = record.Files[0] with { ContentSha256 = "abc" };
        DspExportRecord broken = record with { Files = new[] { file } };

        Assert.NotNull(ProjectIntegrity.FindProblem(Project() with { DspExports = new[] { broken } }));
        Assert.Throws<ArgumentException>(
            () => ProjectSerializer.Serialize(Project() with { DspExports = new[] { broken } }));
    }

    [Fact]
    public void TheStateRoundTripsTheExportThroughSaveAndLoad()
    {
        WizardSessionState state = State();
        DspExportRecord stored = state.AddDspExport(Record());

        ProjectDocument document = state.BuildProjectDocument("projeto-t25");
        var restored = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(restored.LoadDocument(document).IsLoaded);

        DspExportRecord record = Assert.Single(restored.GetSnapshot().Exports);
        Assert.Equal(stored.Id, record.Id);
        Assert.Equal(stored.Files[0].ContentSha256, record.Files[0].ContentSha256);
        Assert.Equal(DspRoundTripVerdict.Pending, record.RoundTripVerdict);
    }

    [Fact]
    public void TheStateRefusesAnExportOfAVersionItDoesNotHave()
    {
        WizardSessionState state = State();

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(
            () => state.AddDspExport(Record() with { ConfigVersionId = "v9" }));
        Assert.Equal(DspExportCodes.NoConfigVersionCode, refusal.Code);
    }

    [Fact]
    public void TheStateRefusesADuplicateExportId()
    {
        WizardSessionState state = State();
        state.AddDspExport(Record());

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() => state.AddDspExport(Record()));
        Assert.Equal(DspExportCodes.UnknownExportCode, refusal.Code);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // HTTP contracts
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheFormatsRouteListsEveryFormatWithItsReaderAndManualFields()
    {
        IReadOnlyList<DspExportFormatInfo> formats =
            Assert.IsType<JsonHttpResult<IReadOnlyList<DspExportFormatInfo>>>(DspExportEndpoints.Formats()).Value!;

        Assert.Equal(EqProfileFormats.All.Count, formats.Count);
        DspExportFormatInfo apo = formats.Single(format => format.Id == "equalizer-apo");
        Assert.True(apo.HasRoundTripReader);
        Assert.True(apo.CarriesPreamp);
        Assert.Equal(new[] { 2 }, apo.AllPassOrders);
        Assert.Contains(apo.ManualFields, field => field.StartsWith("delay", StringComparison.Ordinal));

        // miniDSP's coefficients are rate-specific, so each device rate is its own entry, and none of them reads back.
        DspExportFormatInfo mini = formats.Single(format => format.Id == "mini-dsp-48000");
        Assert.False(mini.HasRoundTripReader);
        Assert.Contains(formats, format => format.Id == "mini-dsp-96000");
        Assert.Contains(formats, format => format.Id == "mini-dsp-192000");

        // GraphicEQ is a sampled magnitude curve: the whole curve travels, so a shelf's effect is in it, but no band
        // structure and no all-pass do, and there is no reader.
        DspExportFormatInfo graphic = formats.Single(format => format.Id == "graphic-eq");
        Assert.False(graphic.HasRoundTripReader);
        Assert.Empty(graphic.AllPassOrders);
        Assert.Contains(graphic.ManualFields, field => field.StartsWith("all-pass", StringComparison.Ordinal));

        DspExportFormatInfo fischer = formats.Single(format => format.Id == "audiotec-fischer");
        Assert.False(fischer.CarriesPreamp);
        Assert.Contains(fischer.ManualFields, field => field.StartsWith("preamp", StringComparison.Ordinal));
    }

    [Fact]
    public void TheExportRouteWritesTheFileAndPersistsTheRecord()
    {
        WizardSessionState state = State();

        var result = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.Export(new DspExportRequest(FormatId: "equalizer-apo", ExportId: "exp-1"), state).Result);

        Assert.Equal(StatusCodes.Status201Created, result.StatusCode);
        DspExportDto dto = result.Value!;
        Assert.Equal("exp-1", dto.Id);
        Assert.Equal("v0", dto.ConfigVersionId);
        Assert.Equal("A", dto.Slot);
        Assert.Equal("Pending", dto.RoundTripVerdict);
        Assert.Equal(2, dto.Files.Count);
        Assert.Equal(2, dto.Contents.Count);
        Assert.Contains("Preamp: -3.0 dB", dto.Contents["mb-left"], StringComparison.Ordinal);
        Assert.Equal(DspExporter.Sha256(dto.Contents["mb-left"]), dto.Files.Single(f => f.ChannelId == "mb-left").ContentSha256);

        // The record is in the session, not only in the answer.
        DspExportRecord stored = Assert.Single(state.GetSnapshot().Exports);
        Assert.Equal("exp-1", stored.Id);
        Assert.Equal(DspRoundTripVerdict.Pending, stored.RoundTripVerdict);
    }

    [Fact]
    public void TheExportRouteRefusesAnUnknownFormatAndAnOffGridParameter()
    {
        WizardSessionState state = State();

        var unknown = Assert.IsType<ProblemHttpResult>(
            DspExportEndpoints.Export(new DspExportRequest(FormatId: "nao-existe"), state).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, unknown.StatusCode);
        Assert.Equal(DspExportEndpoints.UnknownFormatCode, (string)unknown.ProblemDetails.Extensions[ApiProblems.CodeKey]!);

        var missing = Assert.IsType<ProblemHttpResult>(
            DspExportEndpoints.Export(new DspExportRequest(), state).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, missing.StatusCode);
        Assert.Equal(DspExportEndpoints.InvalidRequestCode, (string)missing.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void TheExportRouteExportsTheAcceptedRefinementMemory()
    {
        WizardSessionState state = State();
        ChannelConfig[] baseChannels = { Channel("mb-left", delayMs: 1.38, gainDb: -3.0), Channel("tw-left") };
        RefinementRevision baseRevision = RefinementRevision.Base(Version());
        RefinementDelta delta = RefinementDelta.Create(
            "delta-minimal", RefinementDeltaKind.Minimal, baseRevision, baseChannels,
            new[] { Channel("mb-left", delayMs: 1.38, gainDb: -1.5), Channel("tw-left") }, "ajuste");

        var metrics = new RefinementMetrics(null, null, null, new Dictionary<string, double?>(), null, 0);
        RefinementCandidate candidate = new(
            delta.Kind,
            delta,
            metrics,
            RefinementMetricsReader.Compare(metrics, metrics with { ChangeCount = delta.ChangeCount }),
            Recommended: false,
            Preserved: false,
            Reason: "candidato");
        RefinementCandidate unchanged = candidate with
        {
            Kind = RefinementDeltaKind.Unchanged,
            Delta = RefinementDelta.Unchanged(baseRevision, delta.Channels, "delta-a")
        };
        state.AddRefinementSession(RefinementSessionLog.Create(
            "ref-1", "r1", "v0", baseRevision,
            new RefinementEvaluation(metrics, new[] { unchanged, candidate }, unchanged, PreservedBase: true, "justificativa"),
            Now));
        state.ApplyRefinementDelta("ref-1", delta, "rev-b1", null, Now);

        var result = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.Export(
                new DspExportRequest(FormatId: "equalizer-apo", RefinementSessionId: "ref-1", Slot: "B"),
                state).Result);

        Assert.Equal(StatusCodes.Status201Created, result.StatusCode);
        Assert.Equal("rev-b1", result.Value!.RevisionId);
        Assert.Equal("B", result.Value.Slot);
        Assert.Equal(delta.Fingerprint, result.Value.Fingerprint);
        Assert.Contains("Preamp: -1.5 dB", result.Value.Contents["mb-left"], StringComparison.Ordinal);
    }

    [Fact]
    public void TheRoundTripRouteAttestsAFaithfulFileAndPersistsTheVerdict()
    {
        WizardSessionState state = State();
        DspExportDto exported = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.Export(new DspExportRequest(FormatId: "equalizer-apo", ExportId: "exp-1"), state).Result)
            .Value!;

        var result = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.VerifyRoundTrip(
                "exp-1",
                new DspRoundTripRequest("mb-left", exported.Contents["mb-left"]),
                state).Result);

        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);

        // The export has two channels and only one was read back: the aggregate is still pending, and the channel that
        // was conferred carries its own verdict.
        Assert.Equal("Pending", result.Value!.RoundTripVerdict);
        DspExportFileDto conferred = result.Value.Files.Single(file => file.ChannelId == "mb-left");
        Assert.Equal("Equivalent", conferred.RoundTripVerdict);
        Assert.Empty(conferred.Divergences);
        Assert.Contains("medição de controle", conferred.RoundTripNote!, StringComparison.Ordinal);
        Assert.NotNull(conferred.VerifiedUtc);
        Assert.Equal("Pending", result.Value.Files.Single(file => file.ChannelId == "tw-left").RoundTripVerdict);

        DspExportRecord stored = Assert.Single(state.GetSnapshot().Exports);
        Assert.Equal(DspRoundTripVerdict.Pending, stored.RoundTripVerdict);
        Assert.NotNull(stored.VerifiedUtc);
    }

    [Fact]
    public void TheRoundTripRouteListsEveryDivergenceOfAChangedFile()
    {
        WizardSessionState state = State();
        DspExportDto exported = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.Export(new DspExportRequest(FormatId: "equalizer-apo", ExportId: "exp-1"), state).Result)
            .Value!;

        // The device's software saved the file without the preamp and with the bell moved.
        string changed = exported.Contents["mb-left"]
            .Replace("Preamp: -3.0 dB", "Preamp: 0.0 dB", StringComparison.Ordinal)
            .Replace("Fc 120 Hz Gain -4.5 dB Q 6", "Fc 150 Hz Gain -4.5 dB Q 6", StringComparison.Ordinal);

        var result = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.VerifyRoundTrip("exp-1", new DspRoundTripRequest("mb-left", changed), state).Result);

        Assert.Equal("Divergent", result.Value!.RoundTripVerdict);
        Assert.Contains(result.Value.Divergences, divergence => divergence.Code == DspDivergenceCodes.PreampDivergent);
        Assert.Contains(result.Value.Divergences, divergence => divergence.Code == DspDivergenceCodes.BandMissing);
        Assert.All(result.Value.Divergences, divergence => Assert.Equal("mb-left", divergence.ChannelId));
        Assert.Equal(DspRoundTripVerdict.Divergent, Assert.Single(state.GetSnapshot().Exports).RoundTripVerdict);
    }

    [Fact]
    public void TheRoundTripRouteDeclaresAFormatWithoutAReader()
    {
        WizardSessionState state = State();
        DspExportDto exported = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.Export(new DspExportRequest(FormatId: "mini-dsp-48000", ExportId: "exp-1"), state).Result)
            .Value!;

        var result = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.VerifyRoundTrip(
                "exp-1", new DspRoundTripRequest("mb-left", exported.Contents["mb-left"]), state).Result);

        Assert.Equal("Unsupported", result.Value!.RoundTripVerdict);
        Assert.Contains("Leitura não suportada", result.Value.RoundTripNote!, StringComparison.Ordinal);
        Assert.Equal(
            "Unsupported",
            result.Value.Files.Single(file => file.ChannelId == "mb-left").RoundTripVerdict);
        Assert.Equal(DspRoundTripVerdict.Unsupported, Assert.Single(state.GetSnapshot().Exports).RoundTripVerdict);
    }

    [Fact]
    public void TheRoundTripRouteRecordsWhichFileTheVerdictWasMadeOn()
    {
        WizardSessionState state = State();
        DspExportDto exported = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.Export(new DspExportRequest(FormatId: "equalizer-apo", ExportId: "exp-1"), state).Result)
            .Value!;

        // The device's software re-saved the file: its text is not the exported one, and that is exactly what the
        // conference exists to catch. The verdict is made on the text read back, and the record keeps its hash.
        string edited = exported.Contents["mb-left"].Replace("Preamp: -3.0 dB", "Preamp: -1.0 dB", StringComparison.Ordinal);

        var result = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.VerifyRoundTrip("exp-1", new DspRoundTripRequest("mb-left", edited), state).Result);

        Assert.Equal("Divergent", result.Value!.RoundTripVerdict);
        DspExportFileDto conferred = result.Value.Files.Single(file => file.ChannelId == "mb-left");
        Assert.Equal(DspExporter.Sha256(edited), conferred.ReadContentSha256);
        Assert.NotEqual(exported.Files.Single(f => f.ChannelId == "mb-left").ContentSha256, conferred.ReadContentSha256);
        Assert.Equal(
            DspExporter.Sha256(edited),
            Assert.Single(state.GetSnapshot().Exports).FileOf("mb-left")!.ReadContentSha256);
    }

    [Fact]
    public void TheRoundTripRouteRefusesASecondConference()
    {
        WizardSessionState state = State();
        DspExportDto exported = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.Export(new DspExportRequest(FormatId: "equalizer-apo", ExportId: "exp-1"), state).Result)
            .Value!;
        DspExportEndpoints.VerifyRoundTrip(
            "exp-1", new DspRoundTripRequest("mb-left", exported.Contents["mb-left"]), state);

        var second = Assert.IsType<ProblemHttpResult>(
            DspExportEndpoints.VerifyRoundTrip(
                "exp-1", new DspRoundTripRequest("mb-left", exported.Contents["mb-left"]), state).Result);

        Assert.Equal(StatusCodes.Status409Conflict, second.StatusCode);
        Assert.Equal(DspExportEndpoints.AlreadyVerifiedCode, (string)second.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void TheExportRouteRefusesARevisionWhoseVersionTheProjectLost()
    {
        // The session names a version the project no longer has: the route answers 409 with the stable code, and never
        // throws — the message names the revision's own version, not a null one.
        WizardSessionState state = State();
        ChannelConfig[] baseChannels = { Channel("mb-left", delayMs: 1.38, gainDb: -3.0), Channel("tw-left") };
        RefinementRevision baseRevision = RefinementRevision.Base(Version());
        RefinementDelta delta = RefinementDelta.Create(
            "delta-minimal", RefinementDeltaKind.Minimal, baseRevision, baseChannels,
            new[] { Channel("mb-left", delayMs: 1.38, gainDb: -1.5), Channel("tw-left") }, "ajuste");
        var metrics = new RefinementMetrics(null, null, null, new Dictionary<string, double?>(), null, 0);
        RefinementCandidate candidate = new(
            delta.Kind, delta, metrics,
            RefinementMetricsReader.Compare(metrics, metrics with { ChangeCount = delta.ChangeCount }),
            Recommended: false, Preserved: false, Reason: "candidato");
        RefinementCandidate unchanged = candidate with
        {
            Kind = RefinementDeltaKind.Unchanged,
            Delta = RefinementDelta.Unchanged(baseRevision, delta.Channels, "delta-a")
        };
        state.AddRefinementSession(RefinementSessionLog.Create(
            "ref-1", "r1", "v0", baseRevision,
            new RefinementEvaluation(metrics, new[] { unchanged, candidate }, unchanged, PreservedBase: true, "justificativa"),
            Now));
        state.ApplyRefinementDelta("ref-1", delta, "rev-b1", null, Now);

        // The project loses the version the accepted revision describes.
        ProjectDocument withoutV1 = state.BuildProjectDocument("projeto-t25") with
        {
            ConfigVersions = Array.AsReadOnly(new[] { Version() })
        };
        var lost = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(lost.LoadDocument(withoutV1).IsLoaded);

        var result = Assert.IsType<ProblemHttpResult>(
            DspExportEndpoints.Export(
                new DspExportRequest(FormatId: "equalizer-apo", RefinementSessionId: "ref-1", Slot: "B"),
                lost).Result);

        Assert.Equal(StatusCodes.Status409Conflict, result.StatusCode);
        Assert.Equal(DspExportEndpoints.NoRevisionCode, (string)result.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
        Assert.Contains("v1", result.ProblemDetails.Detail!, StringComparison.Ordinal);
        Assert.Contains("rev-b1", result.ProblemDetails.Detail!, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRoundTripRouteConfersEachChannelAndDerivesTheAggregate()
    {
        WizardSessionState state = State();
        DspExportDto exported = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.Export(new DspExportRequest(FormatId: "equalizer-apo", ExportId: "exp-1"), state).Result)
            .Value!;
        Assert.Equal("Pending", exported.RoundTripVerdict);

        // Channel 1: equivalent, but the aggregate is still pending because channel 2 was not read back.
        DspExportDto first = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.VerifyRoundTrip(
                "exp-1", new DspRoundTripRequest("mb-left", exported.Contents["mb-left"]), state).Result).Value!;
        Assert.Equal("Pending", first.RoundTripVerdict);
        Assert.Equal("Equivalent", first.Files.Single(file => file.ChannelId == "mb-left").RoundTripVerdict);
        Assert.Equal("Pending", first.Files.Single(file => file.ChannelId == "tw-left").RoundTripVerdict);
        Assert.Contains("1 de 2", first.RoundTripNote!, StringComparison.Ordinal);

        // Channel 2: now every channel is equivalent, and the aggregate follows.
        DspExportDto second = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.VerifyRoundTrip(
                "exp-1", new DspRoundTripRequest("tw-left", exported.Contents["tw-left"]), state).Result).Value!;
        Assert.Equal("Equivalent", second.RoundTripVerdict);
        Assert.Empty(second.Divergences);
        Assert.Contains("medição de controle", second.RoundTripNote!, StringComparison.Ordinal);
        Assert.Equal(DspRoundTripVerdict.Equivalent, Assert.Single(state.GetSnapshot().Exports).RoundTripVerdict);

        // Re-conferring channel 1 is refused, and only channel 1: the record keeps the first reading.
        var again = Assert.IsType<ProblemHttpResult>(
            DspExportEndpoints.VerifyRoundTrip(
                "exp-1", new DspRoundTripRequest("mb-left", exported.Contents["mb-left"]), state).Result);
        Assert.Equal(StatusCodes.Status409Conflict, again.StatusCode);
        Assert.Equal(DspExportEndpoints.AlreadyVerifiedCode, (string)again.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
        Assert.Equal(DspRoundTripVerdict.Equivalent, Assert.Single(state.GetSnapshot().Exports).RoundTripVerdict);
    }

    [Fact]
    public void TheRoundTripRouteDetectsASwappedDestination()
    {
        WizardSessionState state = State();
        DspExportDto exported = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.Export(new DspExportRequest(FormatId: "equalizer-apo", ExportId: "exp-1"), state).Result)
            .Value!;

        // The operator loaded the midbass file into the tweeter's channel.
        DspExportDto swapped = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.VerifyRoundTrip(
                "exp-1",
                new DspRoundTripRequest("tw-left", exported.Contents["mb-left"]),
                state).Result).Value!;

        Assert.Equal("Divergent", swapped.RoundTripVerdict);
        Assert.Contains(swapped.Divergences, divergence => divergence.Code == DspDivergenceCodes.ChannelSwapped);
        Assert.All(swapped.Divergences, divergence => Assert.Equal("tw-left", divergence.ChannelId));
    }

    [Fact]
    public void TheRoundTripRouteDetectsAStatedDestinationThatDiffers()
    {
        WizardSessionState state = State();
        DspExportDto exported = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.Export(new DspExportRequest(FormatId: "equalizer-apo", ExportId: "exp-1"), state).Result)
            .Value!;

        DspExportDto swapped = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.VerifyRoundTrip(
                "exp-1",
                new DspRoundTripRequest("mb-left", exported.Contents["mb-left"], ReadDspOutput: 1),
                state).Result).Value!;

        Assert.Equal("Divergent", swapped.RoundTripVerdict);
        Assert.Contains(swapped.Divergences, divergence => divergence.Code == DspDivergenceCodes.ChannelSwapped);
    }

    [Fact]
    public void TheReadRoutesListAndReturnTheStoredRecords()
    {
        WizardSessionState state = State();
        DspExportEndpoints.Export(new DspExportRequest(FormatId: "equalizer-apo", ExportId: "exp-1"), state);

        DspExportDto listed = Assert.Single(
            Assert.IsType<JsonHttpResult<IReadOnlyList<DspExportDto>>>(DspExportEndpoints.List(state)).Value!);
        Assert.Equal("exp-1", listed.Id);
        Assert.Empty(listed.Contents);

        DspExportDto one = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.Get("exp-1", state).Result).Value!;
        Assert.Equal("exp-1", one.Id);

        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsType<ProblemHttpResult>(
            DspExportEndpoints.Get("nao-existe", state).Result).StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsType<ProblemHttpResult>(
            DspExportEndpoints.VerifyRoundTrip(
                "nao-existe", new DspRoundTripRequest("mb-left", "x"), state).Result).StatusCode);
    }

    [Fact]
    public void TheDtoJsonCarriesNoNaNOrInfinity()
    {
        WizardSessionState state = State();
        DspExportDto exported = Assert.IsType<JsonHttpResult<DspExportDto>>(
            DspExportEndpoints.Export(new DspExportRequest(FormatId: "equalizer-apo", ExportId: "exp-1"), state).Result)
            .Value!;

        string json = JsonSerializer.Serialize(exported, ProjectEndpoints.JsonOptions);

        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
        Assert.Contains("\"roundTripVerdict\":\"Pending\"", json, StringComparison.Ordinal);
        Assert.Contains("\"qConvention\":\"Rbj\"", json, StringComparison.Ordinal);
    }

    // The JSON with the export's creation timestamp blanked, so two runs made at different instants compare equal.
    private static string WithoutCreated(string json)
    {
        const string member = "\"createdUtc\":\"";
        int start = json.IndexOf(member, StringComparison.Ordinal);
        if (start < 0)
        {
            return json;
        }

        int valueStart = start + member.Length;
        int valueEnd = json.IndexOf('"', valueStart);
        return json[..valueStart] + json[(valueEnd + 1)..];
    }

    [Fact]
    public void TheExportAndItsRecordAreTheSameUnderBothCultures()
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            WizardSessionState english = State();
            DspExportDto englishDto = Assert.IsType<JsonHttpResult<DspExportDto>>(
                DspExportEndpoints.Export(new DspExportRequest(FormatId: "equalizer-apo", ExportId: "exp-1"), english)
                    .Result).Value!;
            string englishJson = JsonSerializer.Serialize(englishDto, ProjectEndpoints.JsonOptions);

            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
            WizardSessionState portuguese = State();
            DspExportDto portugueseDto = Assert.IsType<JsonHttpResult<DspExportDto>>(
                DspExportEndpoints.Export(new DspExportRequest(FormatId: "equalizer-apo", ExportId: "exp-1"), portuguese)
                    .Result).Value!;
            string portugueseJson = JsonSerializer.Serialize(portugueseDto, ProjectEndpoints.JsonOptions);

            // The export's own clock is the only member that differs between the two runs; everything the export
            // computes — the files, the hashes, the sheet, the manual fields — is identical.
            Assert.Equal(WithoutCreated(englishJson), WithoutCreated(portugueseJson));
            Assert.Equal(englishDto.Contents["mb-left"], portugueseDto.Contents["mb-left"]);
            Assert.Equal(
                englishDto.Files[0].OmittedOrManualFields.Select(field => field.Guidance),
                portugueseDto.Files[0].OmittedOrManualFields.Select(field => field.Guidance));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
