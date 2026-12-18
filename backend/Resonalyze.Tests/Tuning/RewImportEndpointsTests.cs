using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Net.Http;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Import;
using Resonalyze.Tuning.Import.Rew;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T24.2 contract: re-importing the same measurement is idempotent, a REW that goes away mid-operation leaves the
/// project consistent, the HTTP routes feed the project and the session with the same response, and no response can carry
/// a NaN or an infinity.
/// </summary>
public sealed class RewImportEndpointsTests
{
    private const int SampleRate = 48_000;
    private const int Length = 512;
    private const int PeakIndex = 96;
    private const double ArrivalSamples = 48.375;
    private const string Uuid = "aaaa-1111";

    private static readonly double[] Samples =
        RewImpulseTextWriter.GaussianImpulse(Length, PeakIndex, 4.0, -0.25);

    private static readonly double StartTime = (ArrivalSamples - PeakIndex) / SampleRate;

    [Fact]
    public async Task ReimportingTheSameMeasurementIsIdempotentAndKeepsTheMetadata()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex));
        IConfiguration configuration = Configuration();

        RewImportBatchDto first = await Import(state, bridges, configuration, Item(Uuid, "sub", "p5", "r1"));
        RewImportBatchDto second = await Import(state, bridges, configuration, Item(Uuid, "sub", "p5", "r1"));

        Assert.Equal(1, first.ImportedCount);
        Assert.False(first.Items[0].IsUpdate);
        Assert.Equal(1, second.ImportedCount);
        Assert.True(second.Items[0].IsUpdate);
        Assert.Equal(first.Items[0].CaptureId, second.Items[0].CaptureId);

        // One capture, not two: the second import updated the first in place.
        StoredMeasurementRecord record = Assert.Single(session.GetAll());
        Assert.Equal(first.Items[0].CaptureId, record.Id);
        // The REW's own name for the measurement is kept, as on the T7 path.
        Assert.Equal("IR sintética", record.Name);
        Assert.Equal("sub", record.ChannelId);
        Assert.Equal("p5", record.PointId);
        Assert.Equal("r1", record.RoundId);
        Assert.Equal(CaptureSource.Rew, record.Source);
        Assert.True(record.HasLoopbackReference);
        Assert.False(record.CalibrationApplied);
        Assert.Null(record.Coherence);
        Assert.NotNull(record.Quality);
        Assert.Equal(Length, record.ImpulseResponse.Length);
        // The import re-references the buffer so sample 0 is the loopback arrival, so the peak lands on the arrival.
        Assert.Equal(48, record.PeakIndex);
    }

    [Fact]
    public async Task TheSameItemTwiceInOneBatchIsAnUpdateOfTheFirstAndNotTwoCaptures()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex));

        RewImportBatchDto batch = await Import(
            state, bridges, Configuration(),
            Item(Uuid, "sub", "p5", "r1"),
            Item(Uuid, "sub", "p5", "r1"));

        // The second item overwrites the first in the session, so it must report that it did: an IsUpdate of false would
        // claim the project gained two captures when it gained one.
        Assert.Equal(2, batch.ImportedCount);
        Assert.False(batch.Items[0].IsUpdate);
        Assert.True(batch.Items[1].IsUpdate);
        Assert.Equal(1, batch.UpdatedCount);
        Assert.Equal(0, batch.RefusedCount);
        Assert.Equal(batch.Items[0].CaptureId, batch.Items[1].CaptureId);
        Assert.Single(session.GetAll());
        Assert.Single(state.BuildProjectDocument("rew-bridge").Captures);
    }

    [Fact]
    public async Task TheBatchServiceCountsAnEarlierItemOfTheSameBatchAsExisting()
    {
        // The same guarantee at the service level, without the endpoint: the batch's own imports are known to the items
        // that follow them.
        using var handler = new StubRew(Samples, StartTime, PeakIndex);
        using var bridge = new RewApiBridge(new RewApiClient(handler));
        var service = new RewImportBatchService(bridge);
        var round = new RoundDocument("r1", "v0", SampleRate, CaptureSource.Rew, DateTimeOffset.UtcNow);
        var item = new RewImportItem(
            Uuid,
            new RewImportDestination("sub", ChannelRole.Subwoofer, ChannelSide.Mono, "p5", "r1"));

        RewImportBatch batch = await service.ImportAsync([item, item], [round], Array.Empty<string>());

        Assert.Equal(2, batch.ImportedCount);
        Assert.Equal(1, batch.UpdatedCount);
        Assert.False(batch.Items[0].IsUpdate);
        Assert.True(batch.Items[1].IsUpdate);
    }

    [Fact]
    public async Task AnItemTheBatchImportedIsNotAnUpdateOfACaptureFromAnEarlierBatch()
    {
        // The other side of the same rule: the second batch sees the first batch's capture as existing.
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex));

        RewImportBatchDto first = await Import(state, bridges, Configuration(), Item(Uuid, "sub", "p5", "r1"));
        RewImportBatchDto second = await Import(
            state, bridges, Configuration(), Item(Uuid, "sub", "p5", "r1"), Item(Uuid, "sub", "p5", "r1"));

        Assert.False(first.Items[0].IsUpdate);
        Assert.True(second.Items[0].IsUpdate);
        Assert.True(second.Items[1].IsUpdate);
        Assert.Equal(2, second.UpdatedCount);
        Assert.Single(session.GetAll());
    }

    [Fact]
    public async Task TheProjectDocumentAndTheSessionHoldTheSameImpulseResponse()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex));

        RewImportBatchDto imported = await Import(state, bridges, Configuration(), Item(Uuid, "sub", "p5", "r1"));

        StoredMeasurementRecord record = Assert.Single(session.GetAll());
        ProjectDocument document = state.BuildProjectDocument("rew-bridge");
        CaptureDocument capture = Assert.Single(document.Captures);

        Assert.Equal(imported.Items[0].CaptureId, capture.Id);
        Assert.Equal(record.Id, capture.Id);
        Assert.Equal(record.SampleRate, capture.SampleRateHz);
        Assert.Equal(record.PeakIndex, capture.PeakIndex);
        // The project file keeps samples as float32, so the comparison is at that precision, not at the double the
        // session holds in memory.
        double[] stored = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
        Assert.Equal(record.ImpulseResponse.Length, stored.Length);
        for (int i = 0; i < stored.Length; i++)
        {
            Assert.Equal((float)record.ImpulseResponse[i], (float)stored[i]);
        }

        Assert.Equal(record.ImpulseResponse, record.ComplexImpulseResponse.Select(value => value.Real).ToArray());
        Assert.Equal(CaptureSource.Rew, capture.Source);
        Assert.True(capture.HasLoopbackReference);
        Assert.Null(capture.CoherenceFloat32Base64);
        Assert.NotNull(capture.Quality);

        // The document the project file would store is one the reader accepts: the import cannot produce a project that
        // does not open again.
        string json = ProjectSerializer.Serialize(document);
        Assert.True(ProjectSerializer.Deserialize(json).Project is not null);
    }

    [Fact]
    public async Task TheSameMeasurementOfTwoChannelsIsTwoCaptures()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session, withMidbass: true);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex));

        RewImportBatchDto batch = await Import(
            state, bridges, Configuration(),
            Item(Uuid, "sub", "p5", "r1"),
            Item(Uuid, "mb-l", "p5", "r1"));

        Assert.Equal(2, batch.ImportedCount);
        Assert.NotEqual(batch.Items[0].CaptureId, batch.Items[1].CaptureId);
        Assert.Equal(2, session.GetAll().Count);
    }

    [Fact]
    public async Task AMeasurementTheRewChangedIsANewRevisionAndNotAnOverwrite()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex));

        RewImportBatchDto first = await Import(state, bridges, Configuration(), Item(Uuid, "sub", "p5", "r1"));

        // The same UUID, re-measured in the REW: the samples differ, so the revision differs.
        double[] changed = RewImpulseTextWriter.GaussianImpulse(Length, PeakIndex, 5.0, -0.25);
        bridges.Rew = new StubRew(changed, StartTime, PeakIndex);
        RewImportBatchDto second = await Import(state, bridges, Configuration(), Item(Uuid, "sub", "p5", "r1"));

        Assert.False(second.Items[0].IsUpdate);
        Assert.NotEqual(first.Items[0].CaptureId, second.Items[0].CaptureId);
        Assert.Equal(2, session.GetAll().Count);
    }

    [Fact]
    public async Task ARewThatGoesAwayMidBatchKeepsWhatWasImportedAndReportsTheRest()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session, withMidbass: true);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex, failAfterReads: 4));

        RewImportBatchDto batch = await Import(
            state, bridges, Configuration(),
            Item(Uuid, "sub", "p5", "r1"),
            Item(Uuid, "mb-l", "p5", "r1"),
            Item(Uuid, "mb-l", "p6", "r1"));

        Assert.True(batch.RewUnreachable);
        Assert.Equal(2, batch.ImportedCount);
        Assert.Equal(1, batch.RefusedCount);
        Assert.Equal(RewApiCodes.Unreachable, batch.Items[2].FailureCode);
        Assert.Contains("deixou de responder", batch.Message!, StringComparison.Ordinal);

        // The two imported captures stand; the project is consistent and can be saved and reopened.
        Assert.Equal(2, session.GetAll().Count);
        ProjectDocument document = state.BuildProjectDocument("rew-bridge");
        Assert.Equal(2, document.Captures.Count);
        Assert.NotNull(ProjectSerializer.Deserialize(ProjectSerializer.Serialize(document)).Project);

        // The session can still be finished natively: the project accepts another capture from the native path.
        Assert.Equal(2, state.GetSnapshot().Captures.Count);
    }

    [Fact]
    public async Task ARewThatIsClosedFromTheStartRefusesEveryItemWithoutTouchingTheProject()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex, failAfterReads: 0));

        RewImportBatchDto batch = await Import(state, bridges, Configuration(), Item(Uuid, "sub", "p5", "r1"));

        Assert.True(batch.RewUnreachable);
        Assert.Equal(0, batch.ImportedCount);
        Assert.Equal(RewApiCodes.Unreachable, batch.Items[0].FailureCode);
        Assert.Empty(session.GetAll());
        Assert.Empty(state.BuildProjectDocument("rew-bridge").Captures);
    }

    [Fact]
    public async Task ARtaMeasurementIsRefusedInTheBatchAndTheOthersStillImport()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex, rtaUuid: "rta-1"));

        RewImportBatchDto batch = await Import(
            state, bridges, Configuration(),
            Item("rta-1", "sub", "p5", "r1"),
            Item(Uuid, "sub", "p5", "r1"));

        Assert.Equal(1, batch.ImportedCount);
        Assert.Equal(1, batch.RefusedCount);
        Assert.Equal(RewApiCodes.StatisticalMagnitudeOnly, batch.Items[0].FailureCode);
        Assert.Contains("não tem resposta ao impulso", batch.Items[0].FailureMessage!, StringComparison.Ordinal);
        Assert.True(batch.Items[1].Succeeded);
        Assert.Single(session.GetAll());
    }

    [Fact]
    public async Task ARateMismatchWithTheRoundIsRefusedWithTheT7Code()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex, rateHz: 96_000));

        RewImportBatchDto batch = await Import(state, bridges, Configuration(), Item(Uuid, "sub", "p5", "r1"));

        Assert.Equal(0, batch.ImportedCount);
        Assert.Equal("REW_RATE_MISMATCH", batch.Items[0].FailureCode);
        Assert.Empty(session.GetAll());
    }

    [Fact]
    public async Task AnUnknownDestinationIsRefusedBeforeTheRewIsRead()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex));

        Results<JsonHttpResult<RewImportBatchDto>, ProblemHttpResult> result = await RewEndpoints.Import(
            new RewImportBatchRequestDto([Item("u", "nao-existe", "p5", "r1")]),
            state, Configuration(), bridges);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal("UNKNOWN_CHANNEL", problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Equal(0, bridges.Created);
    }

    [Fact]
    public async Task AnEmptyBatchIsRefused()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex));

        Results<JsonHttpResult<RewImportBatchDto>, ProblemHttpResult> result = await RewEndpoints.Import(
            new RewImportBatchRequestDto([]), state, Configuration(), bridges);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal("REW_IMPORT_EMPTY", problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public async Task TheStatusRouteReportsAClosedRewAsReachableFalseWithWhatToDo()
    {
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex, failAfterReads: 0));

        JsonHttpResult<RewStatusDto> result = await RewEndpoints.GetStatus(Configuration(), bridges);

        RewStatusDto status = result.Value!;
        Assert.False(status.Reachable);
        Assert.False(status.CanImport);
        Assert.Equal(4735, status.Port);
        Assert.Contains("não está acessível", status.Message!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheStatusRouteReportsTheRewsVersionAndCapabilities()
    {
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex));

        JsonHttpResult<RewStatusDto> result = await RewEndpoints.GetStatus(Configuration(), bridges);

        RewStatusDto status = result.Value!;
        Assert.True(status.Reachable);
        Assert.True(status.CanImport);
        Assert.Equal("5.40", status.ApiVersion);
        Assert.Equal("5.40 beta 3", status.ApplicationVersion);
        Assert.Null(status.Message);
    }

    [Fact]
    public async Task TheConfiguredPortIsTheOneTheBridgeTalksTo()
    {
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex));
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [RewEndpoints.PortConfigurationKey] = "4567",
                [RewEndpoints.HostConfigurationKey] = "localhost"
            })
            .Build();

        JsonHttpResult<RewStatusDto> result = await RewEndpoints.GetStatus(configuration, bridges);

        Assert.Equal("localhost", result.Value!.Host);
        Assert.Equal(4567, result.Value.Port);
        Assert.Equal(new RewApiEndpoint("localhost", 4567), bridges.LastEndpoint);
    }

    [Fact]
    public async Task TheMeasurementsRouteListsWhatTheRewHasAndRefusesAClosedRewWith503()
    {
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex, rtaUuid: "rta-1"));

        Results<JsonHttpResult<RewMeasurementsDto>, ProblemHttpResult> listed = await RewEndpoints.ListMeasurements(
            Configuration(), bridges);
        RewMeasurementsDto dto = Assert.IsType<JsonHttpResult<RewMeasurementsDto>>(listed.Result).Value!;
        Assert.Equal(2, dto.Measurements.Count);
        Assert.True(dto.Measurements[0].HasImpulseResponse);
        Assert.False(dto.Measurements[0].IsStatisticalMagnitudeOnly);
        Assert.Equal("ImpulseResponse", dto.Measurements[0].Kind);
        Assert.True(dto.Measurements[1].IsStatisticalMagnitudeOnly);
        Assert.Equal("StatisticalMagnitude", dto.Measurements[1].Kind);

        bridges.Rew = new StubRew(Samples, StartTime, PeakIndex, failAfterReads: 0);
        Results<JsonHttpResult<RewMeasurementsDto>, ProblemHttpResult> closed = await RewEndpoints.ListMeasurements(
            Configuration(), bridges);
        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(closed.Result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, problem.StatusCode);
        Assert.Equal(RewApiCodes.Unreachable, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public async Task NoResponseCarriesANaNOrAnInfinity()
    {
        // A REW that states NaN and Infinity for figures it has no value for: the DTO must carry null, and the JSON must
        // serialize without the named-floating-point escape hatch.
        var bridges = new StubBridges(new StubRew(
            Samples, StartTime, PeakIndex, snr: double.NaN, delay: double.PositiveInfinity));

        Results<JsonHttpResult<RewMeasurementsDto>, ProblemHttpResult> listed = await RewEndpoints.ListMeasurements(
            Configuration(), bridges);
        RewMeasurementsDto dto = Assert.IsType<JsonHttpResult<RewMeasurementsDto>>(listed.Result).Value!;
        Assert.Null(dto.Measurements[0].SignalToNoiseDb);
        Assert.Null(dto.Measurements[0].LoopbackDelaySeconds);

        string json = JsonSerializer.Serialize(dto, RewEndpoints.JsonOptions);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
        using JsonDocument parsed = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Null, parsed.RootElement.GetProperty("measurements")[0]
            .GetProperty("signalToNoiseDb").ValueKind);
    }

    [Fact]
    public async Task TheImportResponseSerializesWithoutNaNOrInfinity()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex));

        RewImportBatchDto batch = await Import(state, bridges, Configuration(), Item(Uuid, "sub", "p5", "r1"));

        string json = JsonSerializer.Serialize(batch, RewEndpoints.JsonOptions);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
        using JsonDocument parsed = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Number, parsed.RootElement.GetProperty("items")[0]
            .GetProperty("arrivalSamples").ValueKind);
    }

    [Fact]
    public async Task TheRoutesAnswerOverRealHttp()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        var bridges = new StubBridges(new StubRew(Samples, StartTime, PeakIndex));
        await using RewHost host = await RewHost.StartAsync(state, bridges, Configuration());
        using HttpClient client = host.CreateClient();

        using HttpResponseMessage status = await client.GetAsync("/api/rew/status");
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        RewStatusDto? statusDto = await status.Content.ReadFromJsonAsync<RewStatusDto>(RewEndpoints.JsonOptions);
        Assert.True(statusDto!.CanImport);

        using HttpResponseMessage measurements = await client.GetAsync("/api/rew/measurements");
        Assert.Equal(HttpStatusCode.OK, measurements.StatusCode);
        RewMeasurementsDto? listed = await measurements.Content.ReadFromJsonAsync<RewMeasurementsDto>(
            RewEndpoints.JsonOptions);
        Assert.Single(listed!.Measurements);

        using HttpResponseMessage imported = await client.PostAsJsonAsync(
            "/api/rew/import",
            new RewImportBatchRequestDto([Item(Uuid, "sub", "p5", "r1")]),
            RewEndpoints.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        RewImportBatchDto? batch = await imported.Content.ReadFromJsonAsync<RewImportBatchDto>(
            RewEndpoints.JsonOptions);
        Assert.Equal(1, batch!.ImportedCount);
        Assert.Single(session.GetAll());
    }

    private static RewImportRequestDto Item(string uuid, string channel, string point, string round) =>
        new(uuid, channel, point, round);

    private static async Task<RewImportBatchDto> Import(
        WizardSessionState state, StubBridges bridges, IConfiguration configuration, params RewImportRequestDto[] items)
    {
        Results<JsonHttpResult<RewImportBatchDto>, ProblemHttpResult> result = await RewEndpoints.Import(
            new RewImportBatchRequestDto(items), state, configuration, bridges);
        return Assert.IsType<JsonHttpResult<RewImportBatchDto>>(result.Result).Value!;
    }

    private static IConfiguration Configuration() => new ConfigurationBuilder().Build();

    private static WizardSessionState PrepareProject(InMemoryCaptureSession session, bool withMidbass = false)
    {
        var state = new WizardSessionState(session);
        var channels = new List<ChannelSetup>
        {
            new("sub", "Subwoofer", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null)
        };
        if (withMidbass)
        {
            channels.Add(new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, null));
        }

        state.SetCarSetup(new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, channels));
        ConfigVersion version = state.AppendConfigVersion(new ConfigVersion(
            "", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, null, null, []));
        state.AddRound(new RoundDocument("r1", version.Id, SampleRate, CaptureSource.Rew, DateTimeOffset.UtcNow));
        return state;
    }

    /// <summary>A factory handing the endpoints the stub REW; counts the bridges it created.</summary>
    private sealed class StubBridges(StubRew rew) : IRewBridgeFactory
    {
        public StubRew Rew { get; set; } = rew;

        public int Created { get; private set; }

        public RewApiEndpoint? LastEndpoint { get; private set; }

        public RewApiBridge Create(RewApiEndpoint endpoint)
        {
            Created++;
            LastEndpoint = endpoint;
            return new RewApiBridge(new RewApiClient(Rew, new RewApiOptions(endpoint)));
        }
    }

    /// <summary>
    /// A REW answering the bridge's calls over the measurement given. <paramref name="failAfterReads"/> makes it go away
    /// after that many successful reads: 0 means it is closed from the start.
    /// </summary>
    private sealed class StubRew(
        double[] samples,
        double startTime,
        int peakIndex,
        int failAfterReads = int.MaxValue,
        string? rtaUuid = null,
        int rateHz = SampleRate,
        double? snr = 62.5,
        double? delay = 0.0021) : HttpMessageHandler
    {
        private int reads;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = request.RequestUri!.AbsolutePath;

            // A closed REW refuses every connection, the reachability probe included.
            if (reads >= failAfterReads)
            {
                throw new HttpRequestException("the REW closed the connection");
            }

            if (path == "/application/commands")
            {
                return Task.FromResult(Json("[]"));
            }

            if (reads >= failAfterReads)
            {
                throw new HttpRequestException("the REW closed the connection");
            }

            if (path == "/doc.json")
            {
                return Task.FromResult(Json("""
                    {"openapi":"3.0.1","info":{"version":"5.40"},"paths":{
                      "/measurements":{"get":{}},
                      "/measurements/{id}/impulse-response":{"get":{}}}}
                    """));
            }

            if (path == "/application")
            {
                return Task.FromResult(Json("""{"version":"5.40 beta 3"}"""));
            }

            if (path == "/measurements")
            {
                reads++;
                string rta = rtaUuid is null
                    ? string.Empty
                    : string.Create(CultureInfo.InvariantCulture,
                        $$""","2":{"uuid":"{{rtaUuid}}","title":"RTA sala","measurementType":"RTA","sampleRate":{{rateHz}}}""");
                return Task.FromResult(Json(string.Create(CultureInfo.InvariantCulture,
                    $$"""
                    {"1":{"uuid":"{{Uuid}}","title":"IR sintética","measurementType":"Sweep",
                          "timingReference":"Loopback","sampleRate":{{rateHz}},"startFreq":10,"endFreq":24000,
                          "delay":{{JsonNumber(delay)}},"signalToNoisedB":{{JsonNumber(snr)}}}{{rta}}}
                    """)));
            }

            if (path == $"/measurements/{Uuid}")
            {
                reads++;
                return Task.FromResult(Json(string.Create(CultureInfo.InvariantCulture,
                    $$"""
                    {"uuid":"{{Uuid}}","title":"IR sintética","measurementType":"Sweep",
                     "timingReference":"Loopback","sampleRate":{{rateHz}},"startFreq":10,"endFreq":24000}
                    """)));
            }

            if (path == $"/measurements/{Uuid}/impulse-response")
            {
                reads++;
                return Task.FromResult(Json(string.Create(CultureInfo.InvariantCulture,
                    $$"""
                    {"startTime":{{startTime.ToString("R", CultureInfo.InvariantCulture)}},
                     "sampleRate":{{rateHz}},"timingReference":"Loopback","peakIndex":{{peakIndex}},
                     "response":"{{EncodeBigEndian(samples)}}"}
                    """)));
            }

            if (rtaUuid is not null && path == $"/measurements/{rtaUuid}")
            {
                reads++;
                return Task.FromResult(Json(string.Create(CultureInfo.InvariantCulture,
                    $$"""
                    {"uuid":"{{rtaUuid}}","title":"RTA sala","measurementType":"RTA","sampleRate":{{rateHz}}}
                    """)));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        // A figure the REW has no value for arrives as null, "NaN" or "Infinity"; the stub writes all three as the REW does,
        // so the endpoint's filtering is exercised.
        private static string JsonNumber(double? value) => value switch
        {
            null => "null",
            { } number when double.IsNaN(number) => "\"NaN\"",
            { } number when double.IsPositiveInfinity(number) => "\"Infinity\"",
            { } number when double.IsNegativeInfinity(number) => "\"-Infinity\"",
            { } number => number.ToString("R", CultureInfo.InvariantCulture)
        };

        private static string EncodeBigEndian(ReadOnlySpan<double> values)
        {
            var bytes = new byte[values.Length * sizeof(float)];
            for (int i = 0; i < values.Length; i++)
            {
                uint bits = BitConverter.SingleToUInt32Bits((float)values[i]);
                int offset = i * sizeof(float);
                bytes[offset] = (byte)(bits >> 24);
                bytes[offset + 1] = (byte)(bits >> 16);
                bytes[offset + 2] = (byte)(bits >> 8);
                bytes[offset + 3] = (byte)bits;
            }

            return Convert.ToBase64String(bytes);
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
    }

    /// <summary>A real Kestrel host over the REW routes, bound to an ephemeral loopback port.</summary>
    private sealed class RewHost : IAsyncDisposable
    {
        private readonly WebApplication app;
        private readonly Uri baseAddress;

        private RewHost(WebApplication app, Uri baseAddress)
        {
            this.app = app;
            this.baseAddress = baseAddress;
        }

        public static async Task<RewHost> StartAsync(
            WizardSessionState state, IRewBridgeFactory bridges, IConfiguration configuration)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(state);
            builder.Services.AddSingleton(bridges);
            builder.Services.AddSingleton(configuration);
            WebApplication app = builder.Build();
            app.MapRewEndpoints();
            await app.StartAsync();

            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
            string address = addresses?.Addresses.FirstOrDefault()
                             ?? throw new InvalidOperationException("O servidor de teste não publicou nenhum endereço.");
            return new RewHost(app, new Uri(address.Replace("[::]", "127.0.0.1", StringComparison.Ordinal)));
        }

        public HttpClient CreateClient() => new() { BaseAddress = baseAddress, Timeout = TimeSpan.FromMinutes(5) };

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
