using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

public sealed class ImportEndpointsTests
{
    private const string Destination = "?channelId=sub&role=Subwoofer&side=Mono&pointId=p5&roundId=r1";

    [Fact]
    public async Task HandlerImportsTextBodyAndStoresTheCaptureInTheProject()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        string export = Fixture().Replace("\n", "\r\n", StringComparison.Ordinal);
        export = "\uFEFF" + export.TrimEnd('\r', '\n');
        await using var body = new MemoryStream(Encoding.UTF8.GetBytes(export));
        HttpRequest request = MakeRequest(body, body.Length);
        request.QueryString = new QueryString(Destination + "&timingOffsetSeconds=0.00025");

        var result = await ImportEndpoints.ImportRew(request, state);
        var response = Assert.IsType<JsonHttpResult<ImportRewResponse>>(result.Result).Value!;
        Assert.Equal(CaptureSource.Rew, response.Source);
        Assert.Equal("sub", response.ChannelId);
        Assert.Equal("p5", response.PointId);
        Assert.Equal("r1", response.RoundId);
        Assert.Equal(ChannelRole.Subwoofer, response.Role);
        Assert.Equal(ChannelSide.Mono, response.Side);
        Assert.Equal(48_000, response.SampleRateHz);
        Assert.Equal(60.375, response.ArrivalSamples, precision: 9);

        StoredMeasurementRecord record = Assert.Single(state.GetSnapshot().Captures);
        Assert.Equal(response.Id, record.Id);
        Assert.Same(record, session.TryGet(response.Id));
        Assert.Equal("Subwoofer", record.SuggestedRole);
        Assert.Equal("Mono", record.SuggestedSide);
        Assert.True(record.HasLoopbackReference);
        Assert.False(record.IsMinimumPhase);
        Assert.False(record.CalibrationApplied);
        Assert.Null(record.Coherence);
        Assert.Null(record.Distortion);
        Assert.Null(Assert.Single(state.BuildProjectDocument("importado").Captures).CoherenceFloat32Base64);
    }

    [Fact]
    public async Task HandlerReturns422ProblemWithoutAddingACapture()
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        string export = RewImpulseTextWriter.Mutate(Fixture(), RewExportMutation.WindowApplied, 96_000);
        await using var body = new MemoryStream(Encoding.UTF8.GetBytes(export));

        var result = await ImportEndpoints.ImportRew(MakeRequest(body, body.Length), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, problem.StatusCode);
        Assert.Equal("REW_WINDOW_APPLIED", problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Equal("A janela de IR foi aplicada: exporte novamente com a janela desligada.",
            problem.ProblemDetails.Extensions[ApiProblems.MessageKey]);
        Assert.Empty(session.GetAll());
    }

    [Theory]
    [InlineData(64L * 1024 * 1024, true)]
    [InlineData(64L * 1024 * 1024 + 1, false)]
    public async Task HandlerEnforces64MiBRequestLimit(long size, bool accepted)
    {
        var session = new InMemoryCaptureSession();
        WizardSessionState state = PrepareProject(session);
        // Build the large body on disk so the test also uses a streaming source.
        string path = Path.Combine(Path.GetTempPath(), $"rew-{Guid.NewGuid():N}.txt");
        await using var body = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        if (accepted)
        {
            await body.WriteAsync(Encoding.UTF8.GetBytes(Fixture(sampleCount: 32_768)));
            var blankLines = new byte[64 * 1024];
            Array.Fill(blankLines, (byte)' ');
            for (int i = 1023; i < blankLines.Length; i += 1024)
            {
                blankLines[i] = (byte)'\n';
            }

            while (body.Position < size)
            {
                int remaining = (int)Math.Min(blankLines.Length, size - body.Position);
                await body.WriteAsync(blankLines.AsMemory(0, remaining));
            }

            body.Position = 0;
        }

        HttpRequest request = MakeRequest(body, size);
        var serverLimit = new RequestBodyLimit();
        request.HttpContext.Features.Set<IHttpMaxRequestBodySizeFeature>(serverLimit);
        var result = await ImportEndpoints.ImportRew(request, state);
        if (accepted)
        {
            Assert.IsType<JsonHttpResult<ImportRewResponse>>(result.Result);
            Assert.Equal(size, body.Position);
            Assert.Equal(size, serverLimit.MaxRequestBodySize);
            Assert.Equal(32_768, Assert.Single(session.GetAll()).ImpulseResponse.Length);
        }
        else
        {
            ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
            Assert.Equal(StatusCodes.Status413PayloadTooLarge, problem.StatusCode);
            Assert.Equal("REW_FILE_TOO_LARGE", problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
            Assert.Equal(0, body.Position);
            Assert.Empty(session.GetAll());
        }
    }

    private static HttpRequest MakeRequest(Stream body, long size)
    {
        HttpRequest request = new DefaultHttpContext().Request;
        request.Method = HttpMethods.Post;
        request.ContentType = "text/plain";
        request.ContentLength = size;
        request.QueryString = new QueryString(Destination);
        request.Body = body;
        return request;
    }

    private static string Fixture(int sampleCount = 512) => RewImpulseTextWriter.Write(
        RewImpulseTextWriter.GaussianImpulse(sampleCount, 96, 3, 0.25),
        48_000, (48.375 - 96) / 48_000, 96, normaliseBy: 0.25);

    private static WizardSessionState PrepareProject(InMemoryCaptureSession session)
    {
        var state = new WizardSessionState(session);
        state.SetCarSetup(new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd,
            [new ChannelSetup("sub", "Subwoofer", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null)]));
        ConfigVersion version = state.AppendConfigVersion(new ConfigVersion(
            "", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, null, null, []));
        state.AddRound(new RoundDocument("r1", version.Id, 48_000, CaptureSource.Rew, DateTimeOffset.UtcNow));
        return state;
    }

    private sealed class RequestBodyLimit : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;
        public long? MaxRequestBodySize { get; set; } = 30_000_000;
    }
}
