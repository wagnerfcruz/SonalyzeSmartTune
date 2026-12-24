using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The fourth audit's T21 counterexamples: a band heard as exact silence and a band never measured both have a null mean
/// in dB, so the observation has to say how many valid windows each band had.
/// </summary>
public sealed class ClinicalAudit4MmmTests
{
    private const int Window = 2048;

    private static WizardSessionState State()
    {
        DateTimeOffset now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(new ProjectDocument(
            ProjectDocument.CurrentFormatVersion, "p", "T21", now, now,
            new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd,
                [new ChannelSetup("sub", "Subwoofer", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null)]),
            new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null), null,
            [new ConfigVersion("v0", 0, ConfigKind.Raw, now, null, null,
                [new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true)])],
            [new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, now)], [], []));
        return state;
    }

    private static MmmObservationDto Observe(
        WizardSessionState state, float[] samples, int rate = 48_000, int framesPerSubAverage = 1) =>
        Assert.IsType<JsonHttpResult<MmmObservationDto>>(MmmEndpoints.Observe(new MmmObserveRequest(
            Id: "mmm-1", RoundId: "r1", ChannelId: "sub", Region: "banco dianteiro",
            SamplesFloat32Base64: Float32Base64.Encode(samples), SampleRateHz: rate, WindowLengthSamples: Window,
            OverlapFraction: 0.0, SilenceFloor: 0.0, SilenceDropoutSamples: Window, BaseSplDb: null,
            BaseOrigin: MmmBaseOrigin.Unknown, Unit: MmmRoundBuilder.SplUnit,
            FramesPerSubAverage: framesPerSubAverage), state).Result).Value!;

    // A window whose only sample sits where the Hann window is exactly zero: accepted, and heard as zero power.
    private static float[] Silent(int windows = 1)
    {
        var samples = new float[Window * windows];
        for (int i = 0; i < windows; i++)
        {
            samples[i * Window] = 1.0f;
        }

        return samples;
    }

    private static float[] Loud()
    {
        // No sample is digital zero, so the only dropouts are the ones a test writes.
        var samples = new float[Window];
        Array.Fill(samples, 1e-3f);
        samples[Window / 2] = 1.0f;
        return samples;
    }

    [Fact]
    public void T21_ValidZeroPowerContributesToDenominator()
    {
        MmmObservationDto loud = Observe(State(), Loud());
        MmmObservationDto both = Observe(State(), [.. Loud(), .. Silent()]);
        Assert.Equal(1, loud.ValidFrameCountsByBand![0]);
        Assert.Equal(2, both.ValidFrameCountsByBand![0]);
        Assert.Equal(loud.MeanDb[0][1]!.Value - 10.0 * Math.Log10(2.0), both.MeanDb[0][1]!.Value, 6);
    }

    [Fact]
    public void T21_InvalidWindowDoesNotContributeToDenominator()
    {
        // The middle window is a dropout: digital silence for a whole window.
        MmmObservationDto dto = Observe(State(), [.. Loud(), .. new float[Window], .. Loud()]);
        Assert.Equal(1, dto.ExcludedFrames);
        Assert.Equal(dto.AcceptedFrames, dto.ValidFrameCountsByBand![0]);
        Assert.Equal(Observe(State(), Loud()).MeanDb[0][1]!.Value, dto.MeanDb[0][1]!.Value, 6);
    }

    [Fact]
    public void T21_AllZeroPowerRemainsDistinguishableFromMissingBand()
    {
        MmmObservationDto dto = Observe(State(), Silent(), rate: 16_000);
        int above = dto.MeanDb.FindIndex(pair => pair[0] > 8_000.0);
        Assert.Null(dto.MeanDb[0][1]);
        Assert.Null(dto.MeanDb[above][1]);
        Assert.Equal(1, dto.ValidFrameCountsByBand![0]);
        Assert.Equal(0, dto.ValidFrameCountsByBand[above]);
    }

    [Fact]
    public void T21_AboveNyquistBandHasNoValidMeasurements()
    {
        MmmObservationDto dto = Observe(State(), Loud(), rate: 16_000);
        Assert.Equal(dto.MeanDb.Count, dto.ValidFrameCountsByBand!.Count);
        for (int band = 0; band < dto.MeanDb.Count; band++)
        {
            if (dto.MeanDb[band][0] >= 8_000.0)
            {
                Assert.Equal(0, dto.ValidFrameCountsByBand[band]);
            }
        }
    }

    [Fact]
    public void T21_ZeroPowerBandSurvivesDtoSerialization()
    {
        MmmObservationDto dto = Observe(State(), Silent());
        JsonNode json = JsonNode.Parse(JsonSerializer.Serialize(dto, MmmEndpoints.JsonOptions))!;
        Assert.Null(json["meanDb"]![0]![1]);
        Assert.Equal(1, json["validFrameCountsByBand"]![0]!.GetValue<int>());
    }

    [Fact]
    public void T21_ZeroPowerBandSurvivesProjectSaveAndReload()
    {
        WizardSessionState state = State();
        Observe(state, Silent(), rate: 16_000);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(state.BuildProjectDocument("p")));
        Assert.True(loaded.IsLoaded, loaded.Message);
        MmmObservation observation = Assert.Single(loaded.Project!.Observations);
        Assert.Null(observation.MeanDb[0]);
        Assert.Equal(1, observation.ValidFrameCountsByBand![0]);
        Assert.Equal(0, observation.ValidFrameCountsByBand[^1]);
    }

    [Fact]
    public void T21_LegacyProjectWithoutBandCountsStillLoads()
    {
        JsonNode json = SavedProject();
        json["mmmObservations"]![0]!.AsObject().Remove("validFrameCountsByBand");
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json.ToJsonString());
        Assert.True(loaded.IsLoaded, loaded.Message);
        // Unknown, not zero: an old file never said how many windows each band had.
        Assert.Null(Assert.Single(loaded.Project!.Observations).ValidFrameCountsByBand);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void T21_MalformedBandCountsAreRefused(bool wrongLength)
    {
        JsonNode json = SavedProject();
        JsonArray counts = json["mmmObservations"]![0]!["validFrameCountsByBand"]!.AsArray();
        if (wrongLength)
        {
            counts.RemoveAt(0);
        }
        else
        {
            counts[0] = -1;
        }

        Assert.False(ProjectSerializer.Deserialize(json.ToJsonString()).IsLoaded);
    }

    [Fact]
    public void T21_NoNonFiniteValueIsSerialized()
    {
        WizardSessionState state = State();
        MmmObservationDto dto = Observe(state, [.. Silent(), .. Loud()], rate: 16_000);
        foreach (string json in new[]
            { JsonSerializer.Serialize(dto, MmmEndpoints.JsonOptions), ProjectSerializer.Serialize(state.BuildProjectDocument("p")) })
        {
            Assert.DoesNotContain("NaN", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Infinity", json, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void T21_MeanRemainsInvariantToFramesPerSubAverage()
    {
        float[] samples = [.. Loud(), .. Silent(3), .. Loud()];
        MmmObservationDto one = Observe(State(), samples, framesPerSubAverage: 1);
        foreach (int frames in new[] { 2, 3, 5 })
        {
            MmmObservationDto other = Observe(State(), samples, framesPerSubAverage: frames);
            Assert.Equal(one.ValidFrameCountsByBand!, other.ValidFrameCountsByBand!);
            for (int band = 0; band < one.MeanDb.Count; band++)
            {
                Assert.Equal(one.MeanDb[band][1].HasValue, other.MeanDb[band][1].HasValue);
                if (one.MeanDb[band][1] is { } mean)
                {
                    Assert.Equal(mean, other.MeanDb[band][1]!.Value, 6);
                }
            }
        }
    }

    private static JsonNode SavedProject()
    {
        WizardSessionState state = State();
        Observe(state, Silent());
        return JsonNode.Parse(ProjectSerializer.Serialize(state.BuildProjectDocument("p")))!;
    }
}
