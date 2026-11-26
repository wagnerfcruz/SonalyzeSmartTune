using System.Text.Json;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Xunit;
using MvcJsonOptions = Microsoft.AspNetCore.Mvc.JsonOptions;

namespace Resonalyze.Tests.Tuning;

/// <summary>Examples for the profile path of the alignment service: STEG delays on the device grid in ms and cm, the
/// ceiling, the figures of the other presets, the refusal of a spread wider than the device's range and the request's
/// text enums (Req. 1.9, 2.1, 2.4, 2.5, 2.9, 2.10, 3.1). Captures are synthetic; ids start with "t16-" so they never
/// collide with other tests' records.</summary>
public class ProfileAlignmentExampleTests
{
    private const string StegId = "steg-ss-dsp12";

    // What the controllers bind requests with (AddControllers defaults).
    private static readonly JsonSerializerOptions ControllerJson = new MvcJsonOptions().JsonSerializerOptions;

    [Fact]
    public void Simulate_WithTheSteg_PutsTheDelayOnTheDeviceGridInMsAndCm()
    {
        string id = SyntheticDriverIr.Save("t16-steg-grid", arrivalMs: 4.0, lowCutHz: 2000, highCutHz: 20000);

        AutoAlignStudioResponse response = AutoAlignmentService.SimulateCurrentState(new AutoAlignStudioRequest
        {
            ProfileId = StegId,
            // The profile's 192 kHz rate and 0.01 ms step win over the request's sample-clock settings.
            ProcessorSampleRate = 48_000,
            QuantizeToDspClock = true,
            Channels = { Tweeter(id, delayMs: 1.379) }
        });

        Assert.True(response.Success);
        Assert.True(response.Feasible);
        Assert.Empty(response.InfeasibleChannels);
        Assert.Equal(StegId, response.ProfileId);
        Assert.Equal(ListeningPosition.Driver, response.ListeningPosition);
        ChannelAlignmentResultDto channel = Assert.Single(response.Channels);
        Assert.Equal(1.38, channel.NewDelayMs);
        Assert.Equal(47.36, channel.NewDelayCm);
        // 264.96 samples at the STEG's 192 kHz: the 0.01 ms step, not the sample clock, sets the delay.
        Assert.Equal(264.96, channel.NewDelaySamples, 2);
    }

    [Theory]
    [InlineData(null, 96_000, 132.0)] // no profile: the request's rate, as before (see Case08)
    [InlineData("helix-dsp-ultra-s", 48_000, 132.0)] // 96 kHz preset without a delay step: its own rate
    [InlineData("jl-audio-twk-88", 96_000, 66.0)] // 48 kHz preset without a delay step: its own rate
    public void Simulate_WithoutADelayStep_KeepsTheSampleClockQuantization(
        string? profileId,
        int requestRateHz,
        double expectedSamples)
    {
        string id = SyntheticDriverIr.Save($"t16-clock-{profileId ?? "none"}", 4.0, 2000, 20000);

        AutoAlignStudioResponse response = AutoAlignmentService.SimulateCurrentState(new AutoAlignStudioRequest
        {
            ProfileId = profileId,
            ProcessorSampleRate = requestRateHz,
            QuantizeToDspClock = true,
            Channels = { Tweeter(id, delayMs: 1.379) }
        });

        Assert.True(response.Feasible);
        Assert.Equal(profileId, response.ProfileId);
        ChannelAlignmentResultDto channel = Assert.Single(response.Channels);
        // 132 samples at 96 kHz and 66 at 48 kHz are both 1.375 ms.
        Assert.Equal(expectedSamples, channel.NewDelaySamples, 2);
        Assert.Equal(1.375, channel.NewDelayMs, 4);
    }

    [Fact]
    public void Simulate_WithTheSteg_MarksADelayPastTheCeilingInfeasibleWithTheChannelAndTheExcess()
    {
        string id = SyntheticDriverIr.Save("t16-steg-ceiling", 4.0, 2000, 20000);

        AutoAlignStudioResponse response = AutoAlignmentService.SimulateCurrentState(new AutoAlignStudioRequest
        {
            ProfileId = StegId,
            Channels = { Tweeter(id, delayMs: 21.0) }
        });

        Assert.True(response.Success);
        Assert.False(response.Feasible);
        DelayInfeasibilityDto infeasible = Assert.Single(response.InfeasibleChannels);
        Assert.Equal(id, infeasible.ChannelId);
        Assert.Equal("Tweeter FL", infeasible.ChannelName);
        Assert.Equal(21.0, infeasible.DelayMs);
        Assert.Equal(20.0, infeasible.MaxDelayMs);
        Assert.Equal(1.0, infeasible.ExcessMs);
        Assert.Equal("DELAY_ABOVE_CEILING", infeasible.Code);
        Assert.Equal(
            "O delay de 21,00 ms do canal Tweeter FL passa do teto de 20,00 ms em 1,00 ms.", infeasible.Message);
        Assert.StartsWith("Solução inviável no perfil STEG SS-DSP12. ", response.Summary);
    }

    [Fact]
    public void Simulate_WithAPresetWithoutAStatedCeiling_KeepsTheEngineCeiling()
    {
        string id = SyntheticDriverIr.Save("t16-helix-ceiling", 4.0, 2000, 20000);

        AutoAlignStudioResponse response = AutoAlignmentService.SimulateCurrentState(new AutoAlignStudioRequest
        {
            ProfileId = "helix-dsp-ultra-s",
            Channels = { Tweeter(id, delayMs: 21.0) }
        });

        // 21 ms is past the STEG's 20 ms but within the 50 ms the Helix entry has always had (Req. 1.9).
        Assert.True(response.Feasible);
        Assert.Empty(response.InfeasibleChannels);
        Assert.Equal(21.0, Assert.Single(response.Channels).NewDelayMs, 4);
    }

    [Fact]
    public void AutoAlign_WithTheSteg_RefusesASpreadWiderThanTheCeilingWithTheChannelAndTheExcess()
    {
        AutoAlignStudioRequest request = WideSpreadRequest("t16-refusal-steg");
        request.ProfileId = StegId;

        AutoAlignStudioResponse response = AutoAlignmentService.RunAutoAlign(request);

        Assert.False(response.Success);
        Assert.False(response.Feasible);
        Assert.Empty(response.Channels);
        Assert.Equal(StegId, response.ProfileId);
        DelayInfeasibilityDto infeasible = Assert.Single(response.InfeasibleChannels);
        // The midrange arrives 28 ms before the tweeter, so it is the channel that would need the delay.
        Assert.Equal("t16-refusal-steg-mid", infeasible.ChannelId);
        Assert.Equal("Midrange FL", infeasible.ChannelName);
        Assert.Equal("DELAY_ABOVE_CEILING", infeasible.Code);
        Assert.Equal(20.0, infeasible.MaxDelayMs);
        Assert.InRange(infeasible.DelayMs, 27.5, 28.5);
        Assert.Equal(Math.Round(infeasible.DelayMs - 20.0, 2), infeasible.ExcessMs);
        Assert.Contains("do canal Midrange FL passa do teto de 20,00 ms", infeasible.Message);
        Assert.StartsWith("Solução inviável no perfil STEG SS-DSP12. ", response.Summary);
        Assert.Contains("Solução inviável", response.EngineLog);
    }

    [Fact]
    public void AutoAlign_WithoutAProfile_StillThrowsOnASpreadWiderThanTheRequestedCeiling()
    {
        AutoAlignStudioRequest request = WideSpreadRequest("t16-refusal-none");
        request.MaxDelayMs = 20.0;

        DelayRangeExceededException refusal = Assert.Throws<DelayRangeExceededException>(
            () => AutoAlignmentService.RunAutoAlign(request));

        Assert.Equal("Midrange FL", refusal.Channel.Name);
        Assert.Equal(20.0, refusal.MaxDelayMs);
        Assert.InRange(refusal.RequiredDelayMs, 27.5, 28.5);
    }

    [Fact]
    public void Request_BindsTextEnumsAndJsonFactsAndWritesTheSeatsBackAsText()
    {
        string id = SyntheticDriverIr.Save("t16-json", 4.0, 2000, 20000);
        string json = $$"""
            {
              "profileId": "steg-ss-dsp12",
              "listeningPosition": "Both",
              "profileOverrides": {
                "delayStepMs": { "value": 0.05, "status": "UserProvided" }
              },
              "channels": [
                { "id": "{{id}}", "name": "Tweeter FL", "measurementId": "{{id}}", "sampleRate": 48000,
                  "zone": "Front", "side": "Left", "role": "Tweeter", "delayMs": 1.379 }
              ]
            }
            """;

        AutoAlignStudioRequest? request = JsonSerializer.Deserialize<AutoAlignStudioRequest>(json, ControllerJson);

        Assert.NotNull(request);
        Assert.Equal(ListeningPosition.Both, request.ListeningPosition);
        Assert.NotNull(request.ProfileOverrides);
        Assert.Equal(FactStatus.UserProvided, request.ProfileOverrides["delayStepMs"].Status);

        AutoAlignStudioResponse response = AutoAlignmentService.SimulateCurrentState(request);

        Assert.Equal(ListeningPosition.Both, response.ListeningPosition);
        ChannelAlignmentResultDto channel = Assert.Single(response.Channels);
        // The stated 0.05 ms step replaces the catalog's 0.01 ms: 1.379 ms is 28 steps.
        Assert.Equal(1.4, channel.NewDelayMs);
        Assert.Equal(48.05, channel.NewDelayCm);
        using JsonDocument written = JsonDocument.Parse(JsonSerializer.Serialize(response, ControllerJson));
        Assert.Equal("Both", written.RootElement.GetProperty("listeningPosition").GetString());
    }

    [Fact]
    public void Request_RefusesASeatOutsideTheEnum()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AutoAlignStudioRequest>(
            """{ "listeningPosition": "Passageiro" }""", ControllerJson));
    }

    private static VirtualChannelDto Tweeter(string measurementId, double delayMs) => new()
    {
        Id = measurementId,
        Name = "Tweeter FL",
        MeasurementId = measurementId,
        SampleRate = SyntheticDriverIr.SampleRate,
        Zone = "Front",
        Side = "Left",
        Role = "Tweeter",
        DelayMs = delayMs
    };

    // A midrange arriving at 3 ms and a tweeter at 31 ms: aligning them needs about 28 ms on the midrange, past the
    // STEG's 20 ms output delay.
    private static AutoAlignStudioRequest WideSpreadRequest(string prefix)
    {
        string midrange = SyntheticDriverIr.Save($"{prefix}-mid", arrivalMs: 3.0, lowCutHz: 300, highCutHz: 5000);
        string tweeter = SyntheticDriverIr.Save($"{prefix}-tw", arrivalMs: 31.0, lowCutHz: 2000, highCutHz: 20000);
        return new AutoAlignStudioRequest
        {
            BalanceGains = false,
            Channels =
            {
                new VirtualChannelDto
                {
                    Id = midrange,
                    Name = "Midrange FL",
                    MeasurementId = midrange,
                    SampleRate = SyntheticDriverIr.SampleRate,
                    Zone = "Front",
                    Side = "Left",
                    Role = "Midrange"
                },
                Tweeter(tweeter, delayMs: 0.0)
            }
        };
    }
}
