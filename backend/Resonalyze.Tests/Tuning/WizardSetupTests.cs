using System.Text;
using Microsoft.AspNetCore.Http;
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
            "highPass":null,"lowPass":{"family":"Butterworth","frequencyHz":80,"slopeDbPerOctave":12}}]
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

    private static async Task<IResult> Send(string json, WizardSessionState state)
    {
        var context = new DefaultHttpContext();
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        context.Request.Body = stream;
        context.Request.ContentType = "application/json";
        return await WizardSetupEndpoints.Declare(context.Request, state, CancellationToken.None);
    }
}
