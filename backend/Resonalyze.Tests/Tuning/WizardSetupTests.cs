using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

public sealed class WizardSetupTests
{
    private const string Body = """
        {
          "car":{"listeningPosition":"Both","steering":"Lhd","channels":[
            {"channelId":"sub","displayName":"Sub","role":"Subwoofer","side":"Mono","dspOutput":1,"tapeDistanceCm":245}]},
          "profile":{"presetId":"steg-ss-dsp12","edits":{"maxDelayMs":15}},
          "target":{"kind":"Parametric","name":"Alvo","points":[],"parametric":{"lfCornerHz":100,"lfBoostDb":2,"tiltDbPerDecade":-1}},
          "sampleRateHz":48000,"noSubsonicConfirmed":true,
          "channels":[{"channelId":"sub","delayMs":0,"gainDb":-1,"invert":false,"filtersDeclared":true,
            "highPass":null,"lowPass":{"family":"Butterworth","frequencyHz":80,"slopeDbPerOctave":12},
            "peqBank":{"state":"ConfirmedEmpty","slots":[]}}]
        }
        """;

    [Fact]
    public async Task BaselineCreatesUsableDestinationsAndPreservesProfileEdits()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        var result = await Send(Body, state);
        Assert.False(result is IStatusCodeHttpResult { StatusCode: >= 400 });
        var view = state.GetSnapshot();
        var version = Assert.Single(view.ConfigVersions);
        Assert.Equal("v0", version.Id);
        Assert.Equal("v0", Assert.Single(view.Rounds).ConfigVersionId);
        Assert.Equal(48000, view.Rounds[0].SampleRateHz);
        Assert.Equal(245, Assert.Single(view.Car.Channels).TapeDistanceCm);
        Assert.Equal(80, Assert.Single(version.Channels).LowPass!.FrequencyHz);
        Assert.Equal(FactStatus.UserProvided, view.Profile.MaxDelayMs.Status);
        Assert.Equal(15, view.Profile.MaxDelayMs.Value);
        Assert.Equal(2, view.Target!.Parametric!.LfBoostDb);
        var retry = await Send(Body, state);
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(retry).StatusCode);
        Assert.Single(state.GetSnapshot().Rounds);
        Assert.Single(state.GetSnapshot().ConfigVersions);
    }

    [Theory]
    [InlineData("noSubsonicConfirmed")]
    [InlineData("filtersDeclared")]
    public async Task MissingDeclarationLeavesSessionIntact(string flag)
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        var result = await Send(Body.Replace($"\"{flag}\":true", $"\"{flag}\":false"), state);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        var view = state.GetSnapshot();
        Assert.Empty(view.Rounds);
        Assert.Empty(view.Car.Channels);
        Assert.Empty(view.ConfigVersions);
        Assert.Null(view.Target);
        Assert.Equal(FactStatus.Unverified, view.Profile.MaxDelayMs.Status);
    }

    [Fact]
    public async Task AProjectDeclaredEntirelyByTheUi_ReachesTheSolveWithoutAnUnknownPeqBank()
    {
        // The acceptance case: a project created through the UI, with the PEQ bank confirmed empty on every channel, must
        // not be blocked by PEQ_UNKNOWN after the user has already measured every channel.
        var state = new WizardSessionState(new InMemoryCaptureSession());
        IResult declared = await Send(Body, state);
        Assert.False(declared is IStatusCodeHttpResult { StatusCode: >= 400 });

        ConfigVersion version = Assert.Single(state.GetSnapshot().ConfigVersions);
        Assert.Equal(PeqDeclarationState.ConfirmedEmpty, Assert.Single(version.Channels).PeqBank!.State);
    }

    [Fact]
    public async Task AnUndeclaredPeqBank_IsRefusedBeforeTheUserMeasures()
    {
        // The same body without the bank: the absence of information is not a confirmed-empty bank, and the refusal comes
        // here — before the sweeps — instead of as PEQ_UNKNOWN after them.
        var state = new WizardSessionState(new InMemoryCaptureSession());
        string body = Body.Replace("\"peqBank\":{\"state\":\"ConfirmedEmpty\",\"slots\":[]}", "\"peqBank\":null",
            StringComparison.Ordinal);

        IResult result = await Send(body, state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Equal("PEQ_UNKNOWN", problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Empty(state.GetSnapshot().ConfigVersions);
        Assert.Empty(state.GetSnapshot().Rounds);
    }

    [Fact]
    public async Task APeqBankWithTheSameSlotTwice_IsRefusedBeforeAnyVersionOrRoundExists()
    {
        // The repository refuses a known bank listing two slots with the same number, but the declaration accepted it — so
        // the project the user had just declared could not be saved, and the failure surfaced far from its cause. The same
        // rule now runs here, before v0 or the round exist (Req. 11.11).
        var state = new WizardSessionState(new InMemoryCaptureSession());
        string body = Body.Replace(
            "\"peqBank\":{\"state\":\"ConfirmedEmpty\",\"slots\":[]}",
            "\"peqBank\":{\"state\":\"Known\",\"slots\":[" +
            "{\"slot\":1,\"type\":\"Peaking\",\"frequencyHz\":45,\"gainDb\":-3,\"q\":1.2," +
            "\"convention\":\"Rbj\",\"bypassed\":false,\"declarationSource\":\"usuário\"}," +
            "{\"slot\":1,\"type\":\"Peaking\",\"frequencyHz\":120,\"gainDb\":1.5,\"q\":0.9," +
            "\"convention\":\"Rbj\",\"bypassed\":false,\"declarationSource\":\"usuário\"}]}",
            StringComparison.Ordinal);

        IResult result = await Send(body, state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Contains("peqBank", problem.ProblemDetails.Detail!, StringComparison.Ordinal);
        Assert.Contains("repete", problem.ProblemDetails.Detail!, StringComparison.Ordinal);

        // Nothing was created: no v0, no round, and the car is untouched.
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        Assert.Empty(snapshot.ConfigVersions);
        Assert.Empty(snapshot.Rounds);
        Assert.Empty(snapshot.Car.Channels);
    }

    [Fact]
    public async Task AKnownPeqBankWithDistinctSlots_IsAcceptedAndTheProjectSaves()
    {
        // The control: the same bank with its slots numbered once is accepted, and the project it creates can be saved —
        // which is what the duplicated-slot case used to break.
        var state = new WizardSessionState(new InMemoryCaptureSession());
        string body = Body.Replace(
            "\"peqBank\":{\"state\":\"ConfirmedEmpty\",\"slots\":[]}",
            "\"peqBank\":{\"state\":\"Known\",\"slots\":[" +
            "{\"slot\":1,\"type\":\"Peaking\",\"frequencyHz\":45,\"gainDb\":-3,\"q\":1.2," +
            "\"convention\":\"Rbj\",\"bypassed\":false,\"declarationSource\":\"usuário\"}," +
            "{\"slot\":2,\"type\":\"Peaking\",\"frequencyHz\":120,\"gainDb\":1.5,\"q\":0.9," +
            "\"convention\":\"Rbj\",\"bypassed\":false,\"declarationSource\":\"usuário\"}]}",
            StringComparison.Ordinal);

        IResult result = await Send(body, state);

        Assert.False(result is IStatusCodeHttpResult { StatusCode: >= 400 });
        ConfigVersion version = Assert.Single(state.GetSnapshot().ConfigVersions);
        Assert.Equal(PeqDeclarationState.Known, Assert.Single(version.Channels).PeqBank!.State);
        Assert.Equal(2, Assert.Single(version.Channels).PeqBank!.Slots.Count);

        // The project saves: the bank the declaration accepted is one the repository reads back.
        string? problem = ProjectDocumentValidator.FindProblem(state.GetSnapshot() is var _ ? BuildDocument(state) : null!);
        Assert.Null(problem);
    }

    /// <summary>The project the session holds, as the repository would write it.</summary>
    private static ProjectDocument BuildDocument(WizardSessionState state)
    {
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        return new ProjectDocument(
            ProjectDocument.CurrentFormatVersion,
            "wizard-setup",
            "Declaração",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            snapshot.Car,
            ProjectMapper.ToProfileState(snapshot.Profile),
            snapshot.Target,
            snapshot.ConfigVersions,
            snapshot.Rounds,
            Array.Empty<CaptureDocument>(),
            snapshot.Variants);
    }

    private static async Task<IResult> Send(string json, WizardSessionState state)
    {
        var context = new DefaultHttpContext();
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        context.Request.Body = stream;
        context.Request.ContentType = "application/json";
        return await WizardSetupEndpoints.Declare(context.Request, state, CancellationToken.None);
    }
}
