using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Resonalyze.Tuning.Import;
using Resonalyze.Tuning.Import.Rew;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The REW bridge's conversation with a REW that is not there, one that answers, one that answers badly, and one that goes
/// away mid-operation — over a stub handler, so no test needs a REW installed.
/// </summary>
public sealed class RewApiBridgeTests
{
    private static readonly RewApiOptions Options = new(
        Endpoint: new RewApiEndpoint("127.0.0.1", 4735),
        ConnectTimeout: TimeSpan.FromSeconds(1),
        RequestTimeout: TimeSpan.FromSeconds(5));

    [Fact]
    public async Task AClosedRewIsReportedAsUnreachableAndNotAsAnError()
    {
        using var handler = new StubHandler(_ => throw new HttpRequestException("Connection refused"));
        using var client = new RewApiClient(handler, Options);
        using var bridge = new RewApiBridge(client);

        RewCapabilities capabilities = await bridge.DiscoverAsync();

        Assert.False(capabilities.Reachable);
        Assert.Empty(capabilities.Endpoints);
        RewApiResult<IReadOnlyList<RewMeasurementSummary>> listing = await bridge.ListMeasurementsAsync();
        Assert.Equal(RewApiCodes.Unreachable, listing.Failure!.Code);
        Assert.Contains("não está acessível", listing.Failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVersionAndThePathsComeFromTheRewItself()
    {
        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/application/commands" => Json("[]"),
            "/doc.json" => Json("""
                {"openapi":"3.0.1","info":{"version":"5.40"},"paths":{
                  "/measurements":{"get":{}},
                  "/measurements/{id}/impulse-response":{"get":{}},
                  "/measurements/{id}/ir-windows":{"get":{}}}}
                """),
            "/application" => Json("""{"version":"5.40 beta 3"}"""),
            _ => throw new HttpRequestException("unexpected")
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewCapabilities capabilities = await bridge.DiscoverAsync();

        Assert.True(capabilities.Reachable);
        Assert.Equal("5.40", capabilities.ApiVersion);
        Assert.Equal("5.40 beta 3", capabilities.ApplicationVersion);
        Assert.True(capabilities.HasMeasurements);
        Assert.True(capabilities.HasImpulseResponse);
        Assert.True(capabilities.HasIrWindows);
        Assert.Contains("/measurements/{id}/impulse-response", capabilities.Endpoints);
    }

    [Fact]
    public async Task ARewWithoutASpecificationIsProbedByUseInsteadOfRefused()
    {
        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/application/commands" => Json("[]"),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewCapabilities capabilities = await bridge.DiscoverAsync();

        Assert.True(capabilities.Reachable);
        Assert.Null(capabilities.ApiVersion);
        Assert.Empty(capabilities.Endpoints);
        // No published paths means no basis to deny a capability: each is probed by the call that needs it.
        Assert.True(capabilities.HasMeasurements);
        Assert.True(capabilities.HasImpulseResponse);
    }

    [Fact]
    public async Task MeasurementsAreListedByUuidAndClassifiedByWhatTheyAre()
    {
        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/measurements" => Json("""
                {"1":{"uuid":"aaaa-1","title":"Sub sweep","measurementType":"Sweep",
                      "timingReference":"Loopback","sampleRate":48000,"startFreq":10,"endFreq":24000,
                      "delay":0.0021,"signalToNoisedB":62.5,"date":"2026-12-18T10:00:00Z",
                      "groupUuid":"g-1","groupName":"Grave"},
                 "2":{"uuid":"bbbb-2","title":"RTA sala","measurementType":"RTA","sampleRate":48000}}
                """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<IReadOnlyList<RewMeasurementSummary>> listing = await bridge.ListMeasurementsAsync();

        Assert.True(listing.Succeeded);
        Assert.Equal(2, listing.Value!.Count);
        RewMeasurementSummary sweep = listing.Value[0];
        Assert.Equal("aaaa-1", sweep.Uuid);
        Assert.Equal(1, sweep.Index);
        Assert.Equal("Sub sweep", sweep.Name);
        Assert.Equal(RewMeasurementKind.ImpulseResponse, sweep.Kind);
        Assert.True(sweep.HasImpulseResponse);
        Assert.Equal(48_000, sweep.SampleRateHz);
        Assert.Equal(10.0, sweep.StartFrequencyHz);
        Assert.Equal(0.0021, sweep.LoopbackDelaySeconds);
        Assert.Equal(62.5, sweep.SignalToNoiseDb);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero), sweep.CreatedUtc);
        Assert.Equal("g-1", sweep.GroupId);
        Assert.Equal("Grave", sweep.GroupName);

        RewMeasurementSummary rta = listing.Value[1];
        Assert.Equal(RewMeasurementKind.StatisticalMagnitude, rta.Kind);
        Assert.True(rta.IsStatisticalMagnitudeOnly);
        Assert.False(rta.HasImpulseResponse);
    }

    [Fact]
    public async Task AnEntryWithoutAUuidIsNotAMeasurementTheBridgeCanUse()
    {
        using var handler = new StubHandler(_ => Json("""{"1":{"title":"sem identidade"}}"""));
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<IReadOnlyList<RewMeasurementSummary>> listing = await bridge.ListMeasurementsAsync();

        Assert.True(listing.Succeeded);
        Assert.Empty(listing.Value!);
    }

    [Fact]
    public async Task TheImpulseResponseIsReadWholeUnnormalisedAndOnItsOwnTimeBase()
    {
        double[] samples = GaussianImpulse(512, 96, 4, 0.25);
        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/measurements/aaaa-1" => Json("""
                {"uuid":"aaaa-1","title":"Sub sweep","measurementType":"Sweep",
                 "timingReference":"Loopback","sampleRate":48000,"startFreq":10,"endFreq":24000}
                """),
            "/measurements/aaaa-1/impulse-response" => Json($$"""
                {"startTime":{{(-48.0 / 48_000).ToString("R", CultureInfo.InvariantCulture)}},
                 "sampleRate":48000,"sampleInterval":{{(1.0 / 48_000).ToString("R", CultureInfo.InvariantCulture)}},
                 "timingReference":"Loopback","response":"{{EncodeBigEndian(samples)}}"}
                """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<Resonalyze.Dsp.RewImpulseResponseData> result = await bridge.GetImpulseResponseAsync("aaaa-1");

        Assert.True(result.Succeeded, result.Failure?.Message);
        Resonalyze.Dsp.RewImpulseResponseData data = result.Value!;
        Assert.Equal(48_000, data.SampleRateHz);
        Assert.Equal(samples.Length, data.Samples.Length);
        for (int i = 0; i < samples.Length; i++)
        {
            Assert.Equal((float)samples[i], (float)data.Samples[i]);
        }

        Assert.True(data.IsLoopbackReferenced);
        Assert.False(data.IsWindowed);
        Assert.False(data.IsMinimumPhase);
        Assert.Equal(96, data.PeakIndex);
        Assert.Equal(48.0, data.TimeZeroIndex, precision: 9);
        Assert.Equal(48.0, data.ImpliedArrivalSamples, precision: 9);
        Assert.Equal(10.0, data.LowFrequencyHz);
        Assert.Equal(24_000.0, data.HighFrequencyHz);
        Assert.Equal("Sub sweep", data.MeasurementName);
    }

    [Fact]
    public async Task TheUnwindowedUnnormalisedDataIsWhatTheBridgeAsksFor()
    {
        string? query = null;
        using var handler = new StubHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/impulse-response", StringComparison.Ordinal))
            {
                query = request.RequestUri.Query;
                return Json($$"""
                    {"startTime":-0.001,"sampleRate":48000,"timingReference":"Loopback",
                     "response":"{{EncodeBigEndian(GaussianImpulse(256, 48, 4, 0.5))}}"}
                    """);
            }

            return Json("""
                {"uuid":"u","measurementType":"Sweep","timingReference":"Loopback","sampleRate":48000}
                """);
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        await bridge.GetImpulseResponseAsync("u");

        Assert.NotNull(query);
        Assert.Contains("windowed=false", query, StringComparison.Ordinal);
        Assert.Contains("normalised=false", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARtaMeasurementIsRefusedAsAStatisticAndNeverAsAnImpulseResponse()
    {
        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/measurements/bbbb-2" => Json("""
                {"uuid":"bbbb-2","title":"RTA sala","measurementType":"RTA","sampleRate":48000}
                """),
            _ => throw new HttpRequestException("the impulse response must not be asked for")
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<Resonalyze.Dsp.RewImpulseResponseData> result = await bridge.GetImpulseResponseAsync("bbbb-2");

        Assert.False(result.Succeeded);
        Assert.Equal(RewApiCodes.StatisticalMagnitudeOnly, result.Failure!.Code);
        Assert.Contains("não tem resposta ao impulso, fase nem tempo de chegada", result.Failure.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMeasurementWithoutLoopbackIsRefusedBecauseItsT0HasNoMeaning()
    {
        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/measurements/u" => Json("""
                {"uuid":"u","measurementType":"Sweep","timingReference":"Acoustic","sampleRate":48000}
                """),
            _ => Json($$"""
                {"startTime":-0.001,"sampleRate":48000,"timingReference":"Acoustic",
                 "response":"{{EncodeBigEndian(GaussianImpulse(256, 48, 4, 0.5))}}"}
                """)
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<Resonalyze.Dsp.RewImpulseResponseData> result = await bridge.GetImpulseResponseAsync("u");

        Assert.Equal(RewApiCodes.NoLoopback, result.Failure!.Code);
        Assert.Contains("Acoustic", result.Failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMinimumPhaseMeasurementIsRefusedBecauseItsArrivalIsGone()
    {
        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/measurements/u" => Json("""
                {"uuid":"u","measurementType":"Sweep","timingReference":"Loopback","sampleRate":48000}
                """),
            _ => Json($$"""
                {"startTime":-0.001,"sampleRate":48000,"timingReference":"Loopback","isMinimumPhase":true,
                 "response":"{{EncodeBigEndian(GaussianImpulse(256, 48, 4, 0.5))}}"}
                """)
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<Resonalyze.Dsp.RewImpulseResponseData> result = await bridge.GetImpulseResponseAsync("u");

        Assert.Equal(RewApiCodes.MinimumPhase, result.Failure!.Code);
    }

    [Fact]
    public async Task AnIrPayloadWithoutTheTimeBaseIsRefusedInsteadOfPlacedAtZero()
    {
        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/measurements/u" => Json("""
                {"uuid":"u","measurementType":"Sweep","timingReference":"Loopback","sampleRate":48000}
                """),
            _ => Json($$"""
                {"sampleRate":48000,"timingReference":"Loopback",
                 "response":"{{EncodeBigEndian(GaussianImpulse(256, 48, 4, 0.5))}}"}
                """)
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<Resonalyze.Dsp.RewImpulseResponseData> result = await bridge.GetImpulseResponseAsync("u");

        Assert.Equal(RewApiCodes.BadPayload, result.Failure!.Code);
        Assert.Contains("base de tempo", result.Failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATimeZeroOutsideTheBufferIsRefused()
    {
        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/measurements/u" => Json("""
                {"uuid":"u","measurementType":"Sweep","timingReference":"Loopback","sampleRate":48000}
                """),
            _ => Json($$"""
                {"startTime":1.0,"sampleRate":48000,"timingReference":"Loopback",
                 "response":"{{EncodeBigEndian(GaussianImpulse(256, 48, 4, 0.5))}}"}
                """)
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<Resonalyze.Dsp.RewImpulseResponseData> result = await bridge.GetImpulseResponseAsync("u");

        Assert.Equal(RewApiCodes.BadPayload, result.Failure!.Code);
        Assert.Contains("fora do buffer", result.Failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABodyThatIsNotBase64OfFloat32SamplesIsRefused()
    {
        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/measurements/u" => Json("""
                {"uuid":"u","measurementType":"Sweep","timingReference":"Loopback","sampleRate":48000}
                """),
            _ => Json("""
                {"startTime":-0.001,"sampleRate":48000,"timingReference":"Loopback","response":"not base64 at all!"}
                """)
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<Resonalyze.Dsp.RewImpulseResponseData> result = await bridge.GetImpulseResponseAsync("u");

        Assert.Equal(RewApiCodes.BadPayload, result.Failure!.Code);
    }

    [Fact]
    public async Task TheRewDisappearingMidOperationIsARefusalNotAnException()
    {
        int calls = 0;
        using var handler = new StubHandler(request =>
        {
            calls++;
            if (calls == 1)
            {
                return Json("""
                    {"uuid":"u","measurementType":"Sweep","timingReference":"Loopback","sampleRate":48000}
                    """);
            }

            throw new HttpRequestException("the REW closed the connection");
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<Resonalyze.Dsp.RewImpulseResponseData> result = await bridge.GetImpulseResponseAsync("u");

        Assert.Equal(RewApiCodes.Unreachable, result.Failure!.Code);
    }

    [Fact]
    public async Task AnErrorStatusBecomesARefusalWithItsOwnCode()
    {
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<RewMeasurementSummary> result = await bridge.GetMeasurementAsync("gone");

        Assert.Equal(RewApiCodes.NotFound, result.Failure!.Code);
    }

    [Fact]
    public async Task AnUnreadableBodyIsRefusedAsSuch()
    {
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>not json</html>", Encoding.UTF8, "text/html")
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<IReadOnlyList<RewMeasurementSummary>> listing = await bridge.ListMeasurementsAsync();

        Assert.Equal(RewApiCodes.BadPayload, listing.Failure!.Code);
    }

    [Fact]
    public async Task TheCallerCancellingStaysACancellationAndIsNotReportedAsARewFailure()
    {
        using var handler = new StubHandler(_ => throw new OperationCanceledException());
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => bridge.ListMeasurementsAsync(cancellation.Token));
    }

    [Theory]
    [InlineData("Sweep", null, RewMeasurementKind.ImpulseResponse)]
    [InlineData("Log Swept Sine", null, RewMeasurementKind.ImpulseResponse)]
    [InlineData("Impulse response", null, RewMeasurementKind.ImpulseResponse)]
    [InlineData("RTA", null, RewMeasurementKind.StatisticalMagnitude)]
    [InlineData("RTA 1/12", null, RewMeasurementKind.StatisticalMagnitude)]
    [InlineData("rta", null, RewMeasurementKind.StatisticalMagnitude)]
    [InlineData("Spectrum", null, RewMeasurementKind.StatisticalMagnitude)]
    [InlineData("Stepped measurement", null, RewMeasurementKind.StatisticalMagnitude)]
    [InlineData("Statistical average", null, RewMeasurementKind.StatisticalMagnitude)]
    [InlineData(null, "Loopback", RewMeasurementKind.Unknown)]
    [InlineData(null, null, RewMeasurementKind.Unknown)]
    public void TheMeasurementTypeIsReadByMeaning(string? rawKind, string? timing, RewMeasurementKind expected)
    {
        Assert.Equal(expected, RewApiBridge.Classify(rawKind, timing));
    }

    [Theory]
    [InlineData("Midbass porta esquerda — cortada em 80 Hz")]
    [InlineData("porta aberta")]
    [InlineData("porta-malas")]
    [InlineData("sub cortada em 60 Hz, aberta")]
    public void APortugueseNoteIsNeverReadAsAMeasurementType(string notes)
    {
        // "porta", "aberta" and "cortada" carry "rta" as a substring. A sweep described in Portuguese must stay a sweep:
        // the notes are the user's free text and say nothing about the measurement's type.
        Assert.Equal(RewMeasurementKind.Unknown, RewApiBridge.Classify(null, "Loopback"));
        Assert.Equal(RewMeasurementKind.Unknown, RewApiBridge.Classify(null, null));
        Assert.Equal(RewMeasurementKind.ImpulseResponse, RewApiBridge.Classify("Sweep", "Loopback"));

        // The note itself never reaches the classifier; the summary keeps it verbatim for display.
        Assert.False(string.IsNullOrWhiteSpace(notes));
    }

    [Fact]
    public async Task ASweepWithAPortugueseNoteIsListedAsAnImpulseResponseAndImports()
    {
        double[] samples = GaussianImpulse(256, 48, 4, 0.5);
        using var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/measurements" => Json("""
                {"1":{"uuid":"porta-1","title":"Midbass L","measurementType":"Sweep",
                      "timingReference":"Loopback","sampleRate":48000,
                      "notes":"Midbass porta esquerda — cortada em 80 Hz"}}
                """),
            "/measurements/porta-1" => Json("""
                {"uuid":"porta-1","title":"Midbass L","measurementType":"Sweep",
                 "timingReference":"Loopback","sampleRate":48000,
                 "notes":"Midbass porta esquerda — cortada em 80 Hz"}
                """),
            _ => Json($$"""
                {"startTime":-0.001,"sampleRate":48000,"timingReference":"Loopback",
                 "response":"{{EncodeBigEndian(samples)}}"}
                """)
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<IReadOnlyList<RewMeasurementSummary>> listing = await bridge.ListMeasurementsAsync();
        RewMeasurementSummary summary = Assert.Single(listing.Value!);
        Assert.Equal(RewMeasurementKind.ImpulseResponse, summary.Kind);
        Assert.False(summary.IsStatisticalMagnitudeOnly);
        Assert.Equal("Midbass porta esquerda — cortada em 80 Hz", summary.Notes);

        RewApiResult<Resonalyze.Dsp.RewImpulseResponseData> imported = await bridge.GetImpulseResponseAsync("porta-1");
        Assert.True(imported.Succeeded, imported.Failure?.Message);
    }

    [Fact]
    public async Task AMeasurementTheRewDoesNotTypeIsProbedInsteadOfGuessed()
    {
        // No measurementType and no timing reference: the bridge must ask for the impulse response rather than refuse the
        // measurement for a word in its notes.
        double[] samples = GaussianImpulse(256, 48, 4, 0.5);
        int impulseRequests = 0;
        using var handler = new StubHandler(request =>
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/impulse-response", StringComparison.Ordinal))
            {
                impulseRequests++;
                return Json($$"""
                    {"startTime":-0.001,"sampleRate":48000,"timingReference":"Loopback",
                     "response":"{{EncodeBigEndian(samples)}}"}
                    """);
            }

            return Json("""
                {"uuid":"u","title":"porta aberta","notes":"porta aberta, cortada em 80 Hz","sampleRate":48000}
                """);
        });
        using var bridge = new RewApiBridge(new RewApiClient(handler, Options));

        RewApiResult<RewMeasurementSummary> summary = await bridge.GetMeasurementAsync("u");
        Assert.Equal(RewMeasurementKind.Unknown, summary.Value!.Kind);

        RewApiResult<Resonalyze.Dsp.RewImpulseResponseData> result = await bridge.GetImpulseResponseAsync("u");
        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.Equal(1, impulseRequests);
    }

    [Fact]
    public void ARateThatIsNotAWholeNumberOfSamplesIsNotSilentlyRoundedIntoOne()
    {
        Assert.Equal(48_000, RewJson.AsInteger(JsonValue("48000")));
        Assert.Null(RewJson.AsInteger(JsonValue("48000.5")));
        Assert.Null(RewJson.AsNumber(JsonValue("\"NaN\"")));
        Assert.Null(RewJson.AsNumber(JsonValue("\"Infinity\"")));
        Assert.Null(RewJson.AsNumber(JsonValue("\"\"")));
        Assert.Equal(0.0025, RewJson.AsNumber(JsonValue("\"0.0025\"")));
    }

    [Fact]
    public void TheRewArrayDecoderFollowsTheDocumentedBigEndianExample()
    {
        // The REW's own worked example: "PgAAAD6AAAA+wAAAPwAAAA==" is {0.125, 0.25, 0.375, 0.5}.
        double[]? decoded = RewJson.Array(JsonValue("\"PgAAAD6AAAA+wAAAPwAAAA==\""));

        Assert.NotNull(decoded);
        Assert.Equal(new[] { 0.125, 0.25, 0.375, 0.5 }, decoded);
    }

    [Fact]
    public void ACommandBodyCarriesItsParametersInTheShapeTheRewTakes()
    {
        string body = RewJson.WriteCommand("Offset t=0", new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["offset"] = "0.005",
            ["unit"] = "seconds"
        });

        Assert.Equal("""{"command":"Offset t=0","parameters":{"offset":"0.005","unit":"seconds"}}""", body);
        Assert.Equal("""{"command":"Invert"}""", RewJson.WriteCommand("Invert", null));
    }

    [Fact]
    public void APortNoSocketAcceptsFallsBackToTheRewsDefault()
    {
        Assert.Equal(4735, RewApiEndpoint.From(null, null).Port);
        Assert.Equal(4735, RewApiEndpoint.From("localhost", 0).Port);
        Assert.Equal(4735, RewApiEndpoint.From("localhost", 70_000).Port);
        Assert.Equal(4567, RewApiEndpoint.From("localhost", 4567).Port);
        Assert.Equal("http://localhost:4567", RewApiEndpoint.From("localhost", 4567).BaseAddress);
    }

    private static double[] GaussianImpulse(int length, int peakIndex, double width, double amplitude)
    {
        var samples = new double[length];
        for (int i = 0; i < samples.Length; i++)
        {
            double distance = (i - peakIndex) / width;
            samples[i] = amplitude * Math.Exp(-0.5 * distance * distance);
        }

        return samples;
    }

    private static string EncodeBigEndian(ReadOnlySpan<double> samples)
    {
        var bytes = new byte[samples.Length * sizeof(float)];
        for (int i = 0; i < samples.Length; i++)
        {
            uint bits = BitConverter.SingleToUInt32Bits((float)samples[i]);
            int offset = i * sizeof(float);
            bytes[offset] = (byte)(bits >> 24);
            bytes[offset + 1] = (byte)(bits >> 16);
            bytes[offset + 2] = (byte)(bits >> 8);
            bytes[offset + 3] = (byte)bits;
        }

        return Convert.ToBase64String(bytes);
    }

    private static JsonElement JsonValue(string raw)
    {
        using JsonDocument document = JsonDocument.Parse(raw);
        return document.RootElement.Clone();
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }
}
