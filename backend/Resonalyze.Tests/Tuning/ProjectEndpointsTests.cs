using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Integration tests for <see cref="ProjectEndpoints"/> (<c>/api/project/*</c>), called directly with a temporary
/// projects directory and an isolated capture session (Req. 3.1, 4.2, 4.5–4.8).
/// </summary>
public sealed class ProjectEndpointsTests : IDisposable
{
    private readonly string tempDir = Path.Combine(
        Path.GetTempPath(), $"sonalyze-project-endpoints-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SaveListLoadAndCurrent_RoundTripThroughHandlersWithTempDirectory()
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        var repo = new ProjectRepository(tempDir);

        // Fresh state defaults to Driver listening position and empty capture counts.
        JsonHttpResult<CurrentProjectDto> initial = ProjectEndpoints.GetCurrentProject(state);
        Assert.Equal(StatusCodes.Status200OK, initial.StatusCode);
        Assert.Same(ProjectEndpoints.JsonOptions, initial.JsonSerializerOptions);
        CurrentProjectDto initialDto = Assert.IsType<CurrentProjectDto>(initial.Value);
        Assert.Null(initialDto.ProjectId);
        Assert.Equal(ListeningPosition.Driver, initialDto.ListeningPosition);
        Assert.Null(initialDto.CurrentConfigVersion);
        Assert.Equal(0, initialDto.TotalCaptures);
        Assert.Empty(initialDto.CapturesByChannel);

        // Configure car topology, listening position, profile override, target, config versions, round and captures.
        state.SetCarSetup(new CarSetup(
            ListeningPosition.Both,
            SteeringSide.Lhd,
            [
                new ChannelSetup("sub", "Subwoofer", 7, ChannelRole.Subwoofer, ChannelSide.Mono, 255.0),
                new ChannelSetup("mb-l", "Midbass Esq", 1, ChannelRole.Midbass, ChannelSide.Left, 112.0)
            ]));
        state.SetProfile(state.GetSnapshot().Profile.WithUserValue(DeviceFactKeys.MaxDelayMs, 18.0));
        state.SetTarget(new TargetSpec(TargetKind.Parametric, "Alvo Harman", new ParametricTarget(4.0, 100.0, -1.0), []));

        var v0Res = Assert.IsType<JsonHttpResult<ConfigVersion>>(
            ProjectEndpoints.AppendConfigVersion(
                new AppendConfigVersionRequest(
                    ConfigKind.Raw,
                    "bruta",
                    null,
                    [
                        new ChannelConfig("sub", 0, false, 0, new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 20), null, null, null, true),
                        new ChannelConfig("mb-l", 0, false, 0, null, null, null, null, true)
                    ]),
                state).Result);
        ConfigVersion v0 = Assert.IsType<ConfigVersion>(v0Res.Value);
        Assert.Equal("v0", v0.Id);
        Assert.Equal(0, v0.Sequence);

        var v1Res = Assert.IsType<JsonHttpResult<ConfigVersion>>(
            ProjectEndpoints.AppendConfigVersion(
                new AppendConfigVersionRequest(
                    ConfigKind.Solution,
                    "alinhado",
                    "cand-1",
                    [
                        new ChannelConfig("sub", 0, true, -2.0, new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 25), new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80), null, null, true),
                        new ChannelConfig("mb-l", 3.45, false, 0.0, new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80), new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 300), null, null, true)
                    ]),
                state).Result);
        ConfigVersion v1 = Assert.IsType<ConfigVersion>(v1Res.Value);
        Assert.Equal("v1", v1.Id);
        Assert.Equal(1, v1.Sequence);

        state.AddRound(new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, DateTimeOffset.UtcNow));

        double[] ir = new double[256];
        ir[40] = 0.6;
        session.AddOrUpdate(MeasurementSessionStore.Save(
            "Sub p1", 48_000, ir, 40, id: "c-sub-p1", channelId: "sub", pointId: "p1", roundId: "r1", source: CaptureSource.Native));
        session.AddOrUpdate(MeasurementSessionStore.Save(
            "Sub p5", 48_000, ir, 40, id: "c-sub-p5", channelId: "sub", pointId: "p5", roundId: "r1", source: CaptureSource.Rew));
        session.AddOrUpdate(MeasurementSessionStore.Save(
            "MB p5", 48_000, ir, 40, id: "c-mbl-p5", channelId: "mb-l", pointId: "p5", roundId: "r1", source: CaptureSource.Native));

        // Verify current endpoint reports open state, current version and capture counts per channel & point.
        var saveResult = Assert.IsType<JsonHttpResult<SaveProjectResponse>>(
            ProjectEndpoints.SaveProject(new SaveProjectRequest("civic-steg", "Civic STEG"), state, repo).Result);
        Assert.Equal(StatusCodes.Status200OK, saveResult.StatusCode);
        SaveProjectResponse saved = Assert.IsType<SaveProjectResponse>(saveResult.Value);
        Assert.Equal("civic-steg", saved.ProjectId);
        Assert.Equal("Civic STEG", saved.Name);
        Assert.Equal("v1", saved.CurrentConfigVersionId);
        Assert.Equal(3, saved.CaptureCount);

        CurrentProjectDto current = Assert.IsType<CurrentProjectDto>(ProjectEndpoints.GetCurrentProject(state).Value);
        Assert.Equal("civic-steg", current.ProjectId);
        Assert.Equal("v1", current.CurrentConfigVersion?.Id);
        Assert.Equal(2, current.ConfigVersions.Count);
        Assert.Equal("v0", current.ConfigVersions[0].Id);
        Assert.Equal(3, current.TotalCaptures);
        Assert.Collection(
            current.CapturesByChannel,
            mb =>
            {
                Assert.Equal("mb-l", mb.ChannelId);
                Assert.Equal(1, mb.Total);
                Assert.Equal(1, mb.ByPoint["p5"]);
            },
            sub =>
            {
                Assert.Equal("sub", sub.ChannelId);
                Assert.Equal(2, sub.Total);
                Assert.Equal(1, sub.ByPoint["p1"]);
                Assert.Equal(1, sub.ByPoint["p5"]);
            });

        // List endpoint returns saved project.
        var listResult = Assert.IsType<JsonHttpResult<IReadOnlyList<ProjectListing>>>(
            ProjectEndpoints.ListProjects(repo).Result);
        IReadOnlyList<ProjectListing> listings = Assert.IsAssignableFrom<IReadOnlyList<ProjectListing>>(listResult.Value);
        Assert.Equal("civic-steg", Assert.Single(listings).ProjectId);

        // Load into a brand-new session restores everything including REW null coherence.
        var freshSession = new InMemoryCaptureSession();
        var freshState = new WizardSessionState(freshSession);
        var loadResult = Assert.IsType<JsonHttpResult<CurrentProjectDto>>(
            ProjectEndpoints.LoadProject(new LoadProjectRequest("civic-steg"), freshState, repo).Result);
        CurrentProjectDto loaded = Assert.IsType<CurrentProjectDto>(loadResult.Value);

        Assert.Equal("civic-steg", loaded.ProjectId);
        Assert.Equal(ListeningPosition.Both, loaded.ListeningPosition);
        Assert.Equal("v1", loaded.CurrentConfigVersion?.Id);
        Assert.Equal(3, loaded.TotalCaptures);
        Assert.Equal(18.0, freshState.GetSnapshot().Profile.MaxDelayMs.Value);
        Assert.Null(freshSession.TryGet("c-sub-p5")!.Coherence);
        Assert.NotNull(freshSession.TryGet("c-sub-p1")!.Coherence);
        Assert.Equal("mb-l", freshSession.TryGet("c-mbl-p5")!.ChannelId);
    }

    [Fact]
    public async Task LoadProject_ErrorsReturnPortugueseProblems_AndKeepSessionIntact()
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        var repo = new ProjectRepository(tempDir);

        ProjectExampleTests.SetupSampleProjectState(state, session, captureId: "c-keep", roundId: "r1");
        Assert.IsType<JsonHttpResult<SaveProjectResponse>>(
            ProjectEndpoints.SaveProject(new SaveProjectRequest("ativo", "Ativo"), state, repo).Result);

        // 1. Corrupt/truncated file -> 422 PROJECT_CORRUPT
        File.WriteAllText(Path.Combine(tempDir, "truncado.sstproj.json"), "{ \"formatVersion\": 1");
        var corruptProblem = Assert.IsType<ProblemHttpResult>(
            ProjectEndpoints.LoadProject(new LoadProjectRequest("truncado"), state, repo).Result);
        (int corruptStatus, JsonElement corruptBody) = await ExecuteAsync(corruptProblem);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, corruptStatus);
        Assert.Equal(ProjectSerializer.CorruptCode, corruptBody.GetProperty("codigo").GetString());
        Assert.Contains("corrompido", corruptBody.GetProperty("mensagem").GetString());

        // 2. Unknown formatVersion 99 -> 422 PROJECT_FORMAT_UNKNOWN
        string validJson = File.ReadAllText(Path.Combine(tempDir, "ativo.sstproj.json"));
        File.WriteAllText(
            Path.Combine(tempDir, "v99.sstproj.json"),
            validJson.Replace("\"formatVersion\": 1", "\"formatVersion\": 99", StringComparison.Ordinal));
        var versionProblem = Assert.IsType<ProblemHttpResult>(
            ProjectEndpoints.LoadProject(new LoadProjectRequest("v99"), state, repo).Result);
        (int versionStatus, JsonElement versionBody) = await ExecuteAsync(versionProblem);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, versionStatus);
        Assert.Equal(ProjectSerializer.UnknownFormatVersionCode, versionBody.GetProperty("codigo").GetString());
        Assert.Contains("99", versionBody.GetProperty("mensagem").GetString());

        // 3. Invalid ID -> 400 INVALID_ID
        var idProblem = Assert.IsType<ProblemHttpResult>(
            ProjectEndpoints.LoadProject(new LoadProjectRequest("../fora"), state, repo).Result);
        (int idStatus, JsonElement idBody) = await ExecuteAsync(idProblem);
        Assert.Equal(StatusCodes.Status400BadRequest, idStatus);
        Assert.Equal(ProjectRepository.InvalidIdCode, idBody.GetProperty("codigo").GetString());
        Assert.Contains("inválido", idBody.GetProperty("mensagem").GetString());

        // 4. Not found -> 404 PROJECT_NOT_FOUND
        var missingProblem = Assert.IsType<ProblemHttpResult>(
            ProjectEndpoints.LoadProject(new LoadProjectRequest("nao-existe"), state, repo).Result);
        (int missingStatus, JsonElement missingBody) = await ExecuteAsync(missingProblem);
        Assert.Equal(StatusCodes.Status404NotFound, missingStatus);
        Assert.Equal(ProjectRepository.NotFoundCode, missingBody.GetProperty("codigo").GetString());

        // Session remained completely intact after all failures.
        Assert.Equal("ativo", state.GetSnapshot().ProjectId);
        Assert.NotNull(session.TryGet("c-keep"));
    }

    [Fact]
    public async Task SaveAndConfigVersion_InvalidInputsReturnPortugueseProblemDetails()
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        var repo = new ProjectRepository(tempDir);

        var badSave = Assert.IsType<ProblemHttpResult>(
            ProjectEndpoints.SaveProject(new SaveProjectRequest("ID_Invalido"), state, repo).Result);
        (int saveStatus, JsonElement saveBody) = await ExecuteAsync(badSave);
        Assert.Equal(StatusCodes.Status400BadRequest, saveStatus);
        Assert.Equal(ProjectRepository.InvalidIdCode, saveBody.GetProperty("codigo").GetString());

        var duplicateChannelVersion = Assert.IsType<ProblemHttpResult>(
            ProjectEndpoints.AppendConfigVersion(
                new AppendConfigVersionRequest(
                    ConfigKind.Raw,
                    null,
                    null,
                    [
                        new ChannelConfig("sub", 0, false, 0, null, null, null, null, true),
                        new ChannelConfig("sub", 1, false, 0, null, null, null, null, true)
                    ]),
                state).Result);
        (int verStatus, JsonElement verBody) = await ExecuteAsync(duplicateChannelVersion);
        Assert.Equal(StatusCodes.Status400BadRequest, verStatus);
        Assert.Equal(ProjectEndpoints.InvalidConfigVersionCode, verBody.GetProperty("codigo").GetString());
        Assert.Contains("mais de uma vez", verBody.GetProperty("mensagem").GetString());
        Assert.Empty(state.GetSnapshot().ConfigVersions);
    }

    private static async Task<(int Status, JsonElement Body)> ExecuteAsync(IResult result)
    {
        await using ServiceProvider services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        using var body = new MemoryStream();
        context.Response.Body = body;

        await result.ExecuteAsync(context);

        body.Position = 0;
        using JsonDocument document = await JsonDocument.ParseAsync(body);
        return (context.Response.StatusCode, document.RootElement.Clone());
    }
}
