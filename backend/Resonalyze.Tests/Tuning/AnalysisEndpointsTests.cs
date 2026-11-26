using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>Integration tests of <see cref="AnalysisEndpoints"/> (Req. 5.9, 5.10, 5.13): the session listing with a chosen
/// smoothing, the curve request of one capture and its refusals.</summary>
public sealed class AnalysisEndpointsTests
{
    [Fact]
    public void PostCurves_ReturnsTheCurvesOfOneCaptureWithItsDisplayMetadata()
    {
        const string id = "curves-example-capture";
        SaveCapture(id);

        CurvesRequest request = new(id, Smoothing: 12, FdwCycles: 15, DelayMs: 0.0);
        Results<JsonHttpResult<CurvesDto>, ProblemHttpResult> result = AnalysisEndpoints.PostCurves(request);
        JsonHttpResult<CurvesDto> ok = Assert.IsType<JsonHttpResult<CurvesDto>>(result.Result);
        Assert.Equal(StatusCodes.Status200OK, ok.StatusCode);

        CurvesDto dto = Assert.IsType<CurvesDto>(ok.Value);
        Assert.Equal(id, dto.MeasurementId);
        Assert.Equal(12, dto.SmoothingCode);
        Assert.Equal(15, dto.FdwCycles);

        // Every frequency curve is the Grade_Log itself (Req. 5.1, 5.8), nulls included.
        foreach (List<double?[]> curve in new[]
        {
            dto.Magnitude, dto.Phase, dto.MinimumPhase, dto.ExcessPhase, dto.GroupDelay, dto.Coherence
        })
        {
            Assert.Equal(LogGrid.Count, curve.Count);
            for (int i = 0; i < LogGrid.Count; i++)
            {
                Assert.Equal(LogGrid.Default[i], curve[i][0]!.Value, 12);
            }
        }

        // The wrapped phase is the grid plus break nulls, so it is never shorter.
        Assert.True(dto.PhaseWrapped.Count >= LogGrid.Count);

        // The JSON is the [f, y | null] contract.
        string json = JsonSerializer.Serialize(dto, AnalysisEndpoints.JsonOptions);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement magnitude = document.RootElement.GetProperty("magnitude");
        Assert.Equal(JsonValueKind.Array, magnitude.ValueKind);
        Assert.Equal(2, magnitude[0].GetArrayLength());
        Assert.Contains("null", json, StringComparison.Ordinal);
    }

    [Fact]
    public void PostCurves_AppliesTheSimulatedDelayToThePhaseOnly()
    {
        const string id = "curves-example-delay";
        SaveCapture(id);

        CurvesDto flat = Assert.IsType<CurvesDto>(
            Assert.IsType<JsonHttpResult<CurvesDto>>(
                AnalysisEndpoints.PostCurves(new CurvesRequest(id, Smoothing: 0)).Result).Value);
        CurvesDto shifted = Assert.IsType<CurvesDto>(
            Assert.IsType<JsonHttpResult<CurvesDto>>(
                AnalysisEndpoints.PostCurves(new CurvesRequest(id, Smoothing: 0, DelayMs: 1.0)).Result).Value);

        Assert.Equal(flat.Magnitude.Count, shifted.Magnitude.Count);
        Assert.Equal(flat.Magnitude[500][1], shifted.Magnitude[500][1]);

        // y − 360·f·τ, at 1 kHz a full turn for τ = 1 ms.
        int at1k = IndexOfFrequency(1000.0);
        if (flat.Phase[at1k][1] is double before && shifted.Phase[at1k][1] is double after)
        {
            double expected = before - 360.0 * LogGrid.Default[at1k] / 1000.0;
            Assert.Equal(expected, after, 9);
        }
    }

    [Fact]
    public void GetSessions_ListsTheSessionWithTheRequestedSmoothing()
    {
        // The session is shared with the rest of the suite (another test may load a project and replace it), so this
        // checks the contract on whatever the listing returns rather than on this test's own capture.
        Results<JsonHttpResult<IReadOnlyList<MeasurementDisplayDto>>, ProblemHttpResult> listed =
            AnalysisEndpoints.GetSessions(smoothing: 24);
        JsonHttpResult<IReadOnlyList<MeasurementDisplayDto>> ok =
            Assert.IsType<JsonHttpResult<IReadOnlyList<MeasurementDisplayDto>>>(listed.Result);
        Assert.Equal(StatusCodes.Status200OK, ok.StatusCode);
        Assert.All(ok.Value!, dto => Assert.Equal(24, dto.SmoothingCode));
        Assert.All(ok.Value!, dto => Assert.Equal(LogGrid.Count, dto.Magnitude.Count));

        // The default is 1/6 octave (Req. 5.9).
        Results<JsonHttpResult<IReadOnlyList<MeasurementDisplayDto>>, ProblemHttpResult> defaults =
            AnalysisEndpoints.GetSessions();
        JsonHttpResult<IReadOnlyList<MeasurementDisplayDto>> defaultOk =
            Assert.IsType<JsonHttpResult<IReadOnlyList<MeasurementDisplayDto>>>(defaults.Result);
        Assert.All(defaultOk.Value!, dto => Assert.Equal(DisplayOptions.DefaultSmoothingCode, dto.SmoothingCode));
    }

    [Fact]
    public async Task Refusals_NameTheReasonInPortuguese()
    {
        // A smoothing outside the accepted list.
        var badSmoothing = Assert.IsType<ProblemHttpResult>(
            AnalysisEndpoints.PostCurves(new CurvesRequest("any", Smoothing: 7)).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badSmoothing.StatusCode);
        (_, _, JsonElement badBody) = await ExecuteAsync(badSmoothing);
        Assert.Equal("INVALID_SMOOTHING", badBody.GetProperty("codigo").GetString());
        Assert.Contains("1/N de oitava", badBody.GetProperty("mensagem").GetString()!, StringComparison.Ordinal);

        var badListSmoothing = Assert.IsType<ProblemHttpResult>(
            AnalysisEndpoints.GetSessions(smoothing: -7).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badListSmoothing.StatusCode);

        // A measurement the session does not have.
        var missing = Assert.IsType<ProblemHttpResult>(
            AnalysisEndpoints.PostCurves(new CurvesRequest("nao-existe-esta-captura")).Result);
        Assert.Equal(StatusCodes.Status404NotFound, missing.StatusCode);
        (_, _, JsonElement missingBody) = await ExecuteAsync(missing);
        Assert.Equal(AnalysisEndpoints.MeasurementNotFoundCode, missingBody.GetProperty("codigo").GetString());

        // No measurement at all.
        var blank = Assert.IsType<ProblemHttpResult>(AnalysisEndpoints.PostCurves(null).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, blank.StatusCode);
    }

    private static async Task<(int Status, string? ContentType, JsonElement Body)> ExecuteAsync(IResult result)
    {
        await using ServiceProvider services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        using var body = new MemoryStream();
        context.Response.Body = body;

        await result.ExecuteAsync(context);

        body.Position = 0;
        using JsonDocument document = await JsonDocument.ParseAsync(body);
        return (context.Response.StatusCode, context.Response.ContentType, document.RootElement.Clone());
    }

    [Fact]
    public void EngineDecisions_DoNotReadTheDisplaySmoothing()
    {
        // The decision path of the studio takes the display smoothing only for the curves it returns: the channel
        // metrics of a run are identical whatever smoothing the request carries (Req. 5.10). The captures carry this
        // test's own ids, so a suite regeneration elsewhere in the process cannot swap their data mid-run.
        string[] ids = ["smooth-mb-l", "smooth-mb-r", "smooth-tw-l", "smooth-tw-r"];
        double[] arrivals = [1.62, 2.05, 0.86, 1.28];
        var channels = new List<VirtualChannelDto>();
        for (int i = 0; i < ids.Length; i++)
        {
            SaveCapture(ids[i], arrivals[i]);
            bool midbass = i < 2;
            channels.Add(new VirtualChannelDto
            {
                Id = ids[i],
                Name = ids[i],
                MeasurementId = ids[i],
                SampleRate = 48_000,
                ProcessorSampleRate = 48_000,
                Role = midbass ? "Midbass" : "Tweeter",
                Side = i % 2 == 0 ? "Left" : "Right",
                Zone = "Front",
                Enabled = true,

                // A declared crossover pair, which the stereo engine needs to place each junction.
                HighPassHz = midbass ? 80.0 : 3_000.0,
                HighPassFamily = "LinkwitzRiley",
                HighPassSlopeDbOct = 24,
                LowPassHz = midbass ? 2_500.0 : null,
                LowPassFamily = "LinkwitzRiley",
                LowPassSlopeDbOct = 24
            });
        }

        AutoAlignStudioResponse coarse = AutoAlignmentService.RunAutoAlign(StudioRequest(channels, 6));
        AutoAlignStudioResponse none = AutoAlignmentService.RunAutoAlign(StudioRequest(channels, 0));

        Assert.True(coarse.Success);
        Assert.True(none.Success);
        Assert.Equal(coarse.Channels.Count, none.Channels.Count);
        for (int i = 0; i < coarse.Channels.Count; i++)
        {
            Assert.Equal(coarse.Channels[i].NewDelayMs, none.Channels[i].NewDelayMs);
            Assert.Equal(coarse.Channels[i].NewInvertPolarity, none.Channels[i].NewInvertPolarity);
            Assert.Equal(coarse.Channels[i].NewGainDb, none.Channels[i].NewGainDb);
        }

        Assert.Equal(coarse.AverageSumLossAfterDb, none.AverageSumLossAfterDb);
        Assert.Equal(coarse.DeepestDipAfterDb, none.DeepestDipAfterDb);

        // The curve metadata differs, so the smoothing did reach the display.
        Assert.NotEqual(coarse.ChannelCurvesAfter[0].Magnitude, none.ChannelCurvesAfter[0].Magnitude);
    }

    private static AutoAlignStudioRequest StudioRequest(List<VirtualChannelDto> channels, int smoothing) => new()
    {
        Channels = channels,
        TuneBothSides = true,
        BalanceGains = true,
        ProcessorSampleRate = 48_000,
        SmoothingInverseOctaves = smoothing
    };

    private static int IndexOfFrequency(double hz)
    {
        int best = 0;
        for (int i = 1; i < LogGrid.Count; i++)
        {
            if (Math.Abs(LogGrid.Default[i] - hz) < Math.Abs(LogGrid.Default[best] - hz))
            {
                best = i;
            }
        }

        return best;
    }

    [Fact]
    public void GetDistortion_ReturnsTheRecordOfANativeCaptureInPercentAndDb()
    {
        const string id = "distortion-example-native";
        double[] frequencies = [100.0, 200.0, 400.0];
        var record = new DistortionRecord(
            frequencies,
            new double?[] { -10.0, -12.0, -14.0 },
            new Dictionary<int, double?[]>
            {
                [2] = new double?[] { 0.01, null, 0.02 },
                [3] = new double?[] { 0.005, 0.004, null }
            },
            new double?[] { 0.011, 0.004, 0.02 },
            new double?[] { 1e-4, 2e-4, null },
            new[] { 3 },
            new[] { "HD3 não isolada perto de 400 Hz." });

        MeasurementSessionStore.Save(
            name: id,
            sampleRate: 48_000,
            impulseResponse: new double[1_024],
            peakIndex: 64,
            id: id,
            distortion: record);

        DistortionDto dto = Assert.IsType<DistortionDto>(
            Assert.IsType<JsonHttpResult<DistortionDto>>(
                AnalysisEndpoints.GetDistortion(id).Result).Value);

        Assert.Equal(id, dto.MeasurementId);
        Assert.Equal(frequencies, dto.FrequenciesHz);
        Assert.Equal(3, dto.FundamentalDb.Count);

        // Percent and dB are the same ratio, and the null the analysis kept is a null on both.
        DistortionCurveDto hd2 = dto.Harmonics[2];
        Assert.Equal(1.0, hd2.Percent[0][1]!.Value, 9);
        Assert.Equal(-40.0, hd2.Db[0][1]!.Value, 6);
        Assert.Null(hd2.Percent[1][1]);
        Assert.Null(hd2.Db[1][1]);

        Assert.Equal(new[] { 3 }, dto.UnreliableOrders);
        Assert.Single(dto.Warnings);

        // The JSON is the [f, y | null] contract the chart reads.
        string json = JsonSerializer.Serialize(dto, AnalysisEndpoints.JsonOptions);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement percent = document.RootElement.GetProperty("harmonics").GetProperty("2").GetProperty("percent");
        Assert.Equal(2, percent[0].GetArrayLength());
    }

    [Fact]
    public async Task GetDistortion_TellsARewImportItCarriesNoDistortion()
    {
        const string id = "distortion-example-rew";
        MeasurementSessionStore.Save(
            name: id,
            sampleRate: 48_000,
            impulseResponse: new double[1_024],
            peakIndex: 64,
            coherence: null,
            id: id,
            source: CaptureSource.Rew);

        var problem = Assert.IsType<ProblemHttpResult>(AnalysisEndpoints.GetDistortion(id).Result);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, problem.StatusCode);

        (_, _, JsonElement body) = await ExecuteAsync(problem);
        Assert.Equal(AnalysisEndpoints.RewNoDistortionCode, body.GetProperty("codigo").GetString());
        Assert.Equal("A exportação de IR do REW não carrega distorção.", body.GetProperty("mensagem").GetString());
    }

    [Fact]
    public void GetDistortion_RefusesACaptureWithoutAnAnalysis()
    {
        const string id = "distortion-example-none";
        SaveCapture(id);

        var problem = Assert.IsType<ProblemHttpResult>(AnalysisEndpoints.GetDistortion(id).Result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);

        var missing = Assert.IsType<ProblemHttpResult>(AnalysisEndpoints.GetDistortion("nao-existe").Result);
        Assert.Equal(StatusCodes.Status404NotFound, missing.StatusCode);
    }

    [Fact]
    public void PostFilteredIr_BandPassesTheCaptureAndKeepsTheArrival()
    {
        const string id = "filtered-ir-example";
        SaveCapture(id, arrivalMs: 2.4);

        FilteredIrDto dto = Assert.IsType<FilteredIrDto>(
            Assert.IsType<JsonHttpResult<FilteredIrDto>>(
                AnalysisEndpoints.PostFilteredIr(new FilteredIrRequest(id, CenterHz: 1_000.0)).Result).Value);

        Assert.Equal(FilteredImpulseWidths.Default, dto.WidthOctaves, 12);
        Assert.Equal(1_000.0, dto.CenterHz);
        Assert.NotEmpty(dto.Impulse);

        // The band-pass moves no arrival: the peak sits at the capture's, within one sample.
        Assert.InRange(dto.PeakMs, 2.4 - 1_000.0 / 48_000, 2.4 + 1_000.0 / 48_000);

        // Every point is a [ms, amplitude] pair, ascending in time.
        for (int i = 1; i < dto.Impulse.Count; i++)
        {
            Assert.True(dto.Impulse[i][0]!.Value >= dto.Impulse[i - 1][0]!.Value);
        }
    }

    [Fact]
    public async Task PostFilteredIr_Refusals_NameTheReason()
    {
        var missing = Assert.IsType<ProblemHttpResult>(AnalysisEndpoints.PostFilteredIr(null).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, missing.StatusCode);

        var badCenter = Assert.IsType<ProblemHttpResult>(
            AnalysisEndpoints.PostFilteredIr(new FilteredIrRequest("qualquer", CenterHz: -1.0)).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badCenter.StatusCode);

        const string id = "filtered-ir-refusals";
        SaveCapture(id);

        var badWidth = Assert.IsType<ProblemHttpResult>(
            AnalysisEndpoints.PostFilteredIr(new FilteredIrRequest(id, CenterHz: 1_000.0, WidthOctaves: 0.7)).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badWidth.StatusCode);
        (_, _, JsonElement widthBody) = await ExecuteAsync(badWidth);
        Assert.Equal(AnalysisEndpoints.InvalidWidthCode, widthBody.GetProperty("codigo").GetString());

        var beyondNyquist = Assert.IsType<ProblemHttpResult>(
            AnalysisEndpoints.PostFilteredIr(new FilteredIrRequest(id, CenterHz: 30_000.0)).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, beyondNyquist.StatusCode);

        var unknown = Assert.IsType<ProblemHttpResult>(
            AnalysisEndpoints.PostFilteredIr(new FilteredIrRequest("nao-existe-esta-captura", CenterHz: 1_000.0)).Result);
        Assert.Equal(StatusCodes.Status404NotFound, unknown.StatusCode);
    }

    private static void SaveCapture(string id) => SaveCapture(id, 2.4);

    private static void SaveCapture(string id, double arrivalMs)
    {
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.DelayedBandImpulse(
            arrivalMs, 48_000, 40.0, 16_000.0, length: 32_768);
        MeasurementSessionStore.Save(
            name: id,
            sampleRate: 48_000,
            impulseResponse: impulse,
            peakIndex: peakIndex,
            coherence: DisplayCurveGenerators.ConstantCoherence(0.94, 32_768),
            hasLoopbackReference: true,
            lowFrequencyHz: 200.0,
            highFrequencyHz: 12_000.0,
            id: id,
            isSyntheticDemo: true);
    }
}
