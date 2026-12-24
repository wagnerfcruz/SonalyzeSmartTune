using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The MMM endpoints and persistence (T21.3): an observation round-trips through the project file, the DTOs expose the
/// level/continuity series, the spatial dispersion band and the explicit statistical-magnitude flag, and the base SPL
/// change between rounds is reported.
/// </summary>
public sealed class MmmEndpointsTests
{
    private const int SampleRate = 48_000;

    private static float[] PeriodicNoise(int length)
    {
        const int period = 1024;
        var magnitudes = new double[period / 2 + 1];
        for (int k = 1; k < magnitudes.Length; k++)
        {
            magnitudes[k] = 1.0 / Math.Sqrt(k);
        }

        double[] one = PeriodicNoiseSynthesis.Synthesize(magnitudes, period, iterations: 20);
        var signal = new float[length];
        for (int i = 0; i < length; i++)
        {
            signal[i] = (float)one[i % period];
        }

        return signal;
    }

    private static WizardSessionState StateWithRound(out string roundId)
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        roundId = "r1";
        state.LoadDocument(CreateProject("mmm-projeto", roundId));
        return state;
    }

    private static ProjectDocument CreateProject(string projectId, string roundId) =>
        new(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: projectId,
            Name: "Projeto MMM",
            CreatedUtc: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            UpdatedUtc: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Car: new CarSetup(
                ListeningPosition.Driver,
                SteeringSide.Lhd,
                Array.AsReadOnly(new[]
                {
                    new ChannelSetup("sub", "Subwoofer", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null)
                })),
            Profile: new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[]
            {
                new ConfigVersion(
                    "v0", 0, ConfigKind.Raw, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), null, null,
                    Array.AsReadOnly(new[]
                    {
                        new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true)
                    }))
            }),
            Rounds: Array.AsReadOnly(new[]
            {
                new RoundDocument(roundId, "v0", SampleRate, CaptureSource.Native,
                    new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
            }),
            Captures: Array.Empty<CaptureDocument>(),
            Variants: Array.Empty<VariantDocument>());

    private static MmmObserveRequest Request(
        string roundId,
        float[] samples,
        string? id = "mmm-1",
        double? baseSplDb = 85.0,
        MmmBaseOrigin origin = MmmBaseOrigin.Measured,
        IReadOnlyList<MmmCalibrationPoint>? calibration = null,
        int? framesPerSubAverage = 2) =>
        new(
            Id: id,
            RoundId: roundId,
            ChannelId: "sub",
            Region: "banco dianteiro",
            SamplesFloat32Base64: Float32Base64.Encode(samples),
            SampleRateHz: SampleRate,
            WindowLengthSamples: 2048,
            OverlapFraction: 0.0,
            SilenceFloor: 0.0,
            SilenceDropoutSamples: 64,
            BaseSplDb: baseSplDb,
            BaseOrigin: origin,
            Unit: MmmRoundBuilder.SplUnit,
            CalibrationPoints: calibration,
            ControlsBefore: "gain 12h",
            ControlsAfter: "gain 12h",
            AcquisitionCondition: "tripé",
            FramesPerSubAverage: framesPerSubAverage);

    [Fact]
    public void Observe_StoresTheObservation_AndReturnsTheDto()
    {
        WizardSessionState state = StateWithRound(out string roundId);
        float[] samples = PeriodicNoise(4 * 2048);

        var result = MmmEndpoints.Observe(Request(roundId, samples), state);

        var dto = Assert.IsType<JsonHttpResult<MmmObservationDto>>(result.Result).Value!;
        Assert.Equal("mmm-1", dto.Id);
        Assert.Equal(roundId, dto.RoundId);
        Assert.True(dto.IsStatisticalMagnitudeOnly);
        Assert.Equal("MMM", dto.Quantity);
        Assert.Equal("dB SPL", dto.Unit);
        Assert.Equal(85.0, dto.BaseSplDb);
        Assert.Equal(MmmBaseOrigin.Measured, dto.BaseOrigin);
        Assert.Equal(MmmCalibrationState.None, dto.CalibrationState);
        Assert.Equal(4, dto.AcceptedFrames);
        Assert.Equal(0, dto.ExcludedFrames);
        Assert.Equal(LogGridCount, dto.MeanDb.Count);
        Assert.Equal(LogGridCount, dto.SpreadDb.Count);
        Assert.Equal(LogGridCount, dto.UncertaintyDb.Count);
        Assert.Equal(LogGridCount, dto.ConfidenceMask.Count);
        Assert.Equal(4, dto.LevelSeries.Count);
        Assert.All(dto.LevelSeries, sample => Assert.True(sample.Continuous));
        Assert.Equal(0.0, dto.LevelSeries[0].TimeSeconds, 12);
        Assert.Equal(2048.0 / SampleRate, dto.LevelSeries[1].TimeSeconds, 12);

        // The observation is in the session and in the project document.
        Assert.Single(state.GetSnapshot().Observations);
        Assert.Single(state.BuildProjectDocument("mmm-projeto").Observations);
    }

    private static int LogGridCount => SpatialAverage.GridBandCount;

    [Fact]
    public void Observe_WithCalibration_AppliesItOnce()
    {
        WizardSessionState state = StateWithRound(out string roundId);
        float[] samples = PeriodicNoise(2 * 2048);
        MmmCalibrationPoint[] calibration = [new(20.0, 0.0), new(20_000.0, 6.0)];

        var result = MmmEndpoints.Observe(Request(roundId, samples, calibration: calibration), state);
        var dto = Assert.IsType<JsonHttpResult<MmmObservationDto>>(result.Result).Value!;

        Assert.Equal(MmmCalibrationState.Applied, dto.CalibrationState);
        Assert.NotNull(dto.CalibrationPoints);
        Assert.Equal(2, dto.CalibrationPoints!.Count);

        // The stored observation refuses a second application.
        MmmObservation stored = Assert.Single(state.GetSnapshot().Observations);
        Assert.Throws<InvalidOperationException>(() => stored.Recalibrate(calibration));
    }

    // AUDITORIA T21 — bloqueante 2: a real digital-silence dropout (0.0f for >= SilenceDropoutSamples) used to put −∞
    // in the level series, which System.Text.Json cannot write: POST answered 500 and the project serializer threw.
    // The whole path must now produce valid JSON and a project that round-trips.
    [Fact]
    public void Observe_WithDigitalSilenceDropout_SerializesAndRoundTrips()
    {
        WizardSessionState state = StateWithRound(out string roundId);
        float[] samples = PeriodicNoise(4 * 2048);
        // Two whole windows of exact digital silence, well above the 64-sample dropout limit.
        for (int i = 2048; i < 4 * 2048; i++)
        {
            samples[i] = 0.0f;
        }

        var result = MmmEndpoints.Observe(Request(roundId, samples), state);
        var dto = Assert.IsType<JsonHttpResult<MmmObservationDto>>(result.Result).Value!;

        Assert.True(dto.ExcludedFrames >= 2);
        Assert.Contains(dto.LevelSeries, sample => !sample.Continuous);
        MmmLevelSampleDto silent = dto.LevelSeries.First(sample => !sample.Continuous);
        Assert.Null(silent.LevelDbfs);
        Assert.Null(silent.LevelDb);

        // The response JSON is valid and carries the null level, not a non-finite number.
        string dtoJson = JsonSerializer.Serialize(dto, MmmEndpoints.JsonOptions);
        using (JsonDocument document = JsonDocument.Parse(dtoJson))
        {
            Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
        }

        Assert.Contains("\"levelDbfs\":null", dtoJson);

        // The project round-trips: the serializer writes it and reads it back without throwing.
        ProjectDocument project = state.BuildProjectDocument("mmm-projeto");
        string projectJson = ProjectSerializer.Serialize(project);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(projectJson);

        Assert.True(loaded.IsLoaded, loaded.Message);
        MmmObservation restored = Assert.Single(loaded.Project.Observations);
        Assert.Contains(restored.LevelSeries!, sample => !sample.Continuous && sample.LevelDbfs is null);
        Assert.Equal(projectJson, ProjectSerializer.Serialize(loaded.Project));
    }

    [Fact]
    public void Observe_WithDropout_ExcludesTheAffectedWindows_AndReportsThem()
    {
        WizardSessionState state = StateWithRound(out string roundId);
        float[] samples = PeriodicNoise(4 * 2048);
        for (int i = 2048 + 100; i < 2048 + 300; i++)
        {
            samples[i] = 0.0f;
        }

        var result = MmmEndpoints.Observe(Request(roundId, samples), state);
        var dto = Assert.IsType<JsonHttpResult<MmmObservationDto>>(result.Result).Value!;

        Assert.Equal(3, dto.AcceptedFrames);
        Assert.Equal(1, dto.ExcludedFrames);
        MmmDropoutDto dropout = Assert.Single(dto.Dropouts);
        Assert.Equal(2048 + 100, dropout.StartSample);
        Assert.Equal(200, dropout.LengthSamples);
        Assert.Equal(MmmStreamingAccumulator.DropoutReasons.Silence, dropout.Reason);
        Assert.Contains(dto.LevelSeries, sample => !sample.Continuous);
    }

    [Fact]
    public void Observe_RejectsInvalidSamplesAndUnknownRound()
    {
        WizardSessionState state = StateWithRound(out string roundId);

        var badSamples = MmmEndpoints.Observe(Request(roundId, []) with { SamplesFloat32Base64 = "não é base64" }, state);
        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsType<ProblemHttpResult>(badSamples.Result).StatusCode);

        var unknownRound = MmmEndpoints.Observe(Request("r-inexistente", PeriodicNoise(2048)), state);
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsType<ProblemHttpResult>(unknownRound.Result).StatusCode);
    }

    [Fact]
    public void Observe_RejectsARepeatedId()
    {
        WizardSessionState state = StateWithRound(out string roundId);
        float[] samples = PeriodicNoise(2048);

        Assert.IsType<JsonHttpResult<MmmObservationDto>>(MmmEndpoints.Observe(Request(roundId, samples), state).Result);
        var repeated = MmmEndpoints.Observe(Request(roundId, samples), state);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsType<ProblemHttpResult>(repeated.Result).StatusCode);
    }

    [Fact]
    public void ListAndGet_ReturnTheStoredObservations()
    {
        WizardSessionState state = StateWithRound(out string roundId);
        float[] samples = PeriodicNoise(2048);
        MmmEndpoints.Observe(Request(roundId, samples, id: "mmm-a"), state);
        MmmEndpoints.Observe(Request(roundId, samples, id: "mmm-b"), state);

        IReadOnlyList<MmmObservationDto> list = MmmEndpoints.List(state).Value!;
        Assert.Equal(2, list.Count);
        Assert.Equal("mmm-a", list[0].Id);
        Assert.Equal("mmm-b", list[1].Id);

        var found = MmmEndpoints.Get("mmm-b", state);
        Assert.Equal("mmm-b", Assert.IsType<JsonHttpResult<MmmObservationDto>>(found.Result).Value!.Id);

        var missing = MmmEndpoints.Get("mmm-x", state);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsType<ProblemHttpResult>(missing.Result).StatusCode);
    }

    [Fact]
    public void BaseChange_ReportsAChangeBetweenRounds()
    {
        WizardSessionState state = StateWithRound(out string roundId);
        float[] samples = PeriodicNoise(2048);
        MmmEndpoints.Observe(Request(roundId, samples, id: "mmm-1", baseSplDb: 85.0), state);
        MmmEndpoints.Observe(Request(roundId, samples, id: "mmm-2", baseSplDb: 91.0), state);

        var result = MmmEndpoints.BaseChange("mmm-2", "mmm-1", toleranceDb: null, state);

        var dto = Assert.IsType<JsonHttpResult<MmmBaseChangeDto>>(result.Result).Value!;
        Assert.Equal("mmm-1", dto.EarlierId);
        Assert.Equal("mmm-2", dto.LaterId);
        Assert.Equal(6.0, dto.DeltaDb, 12);
        Assert.True(dto.ExceedsTolerance);
        Assert.Contains("mudou", dto.Message);
    }

    [Fact]
    public void BaseChange_WithUnknownBase_IsNotComparable()
    {
        WizardSessionState state = StateWithRound(out string roundId);
        float[] samples = PeriodicNoise(2048);
        MmmEndpoints.Observe(Request(roundId, samples, id: "mmm-1", baseSplDb: null, origin: MmmBaseOrigin.Unknown), state);
        MmmEndpoints.Observe(Request(roundId, samples, id: "mmm-2", baseSplDb: 90.0), state);

        var result = MmmEndpoints.BaseChange("mmm-2", "mmm-1", toleranceDb: null, state);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, Assert.IsType<ProblemHttpResult>(result.Result).StatusCode);
    }

    [Fact]
    public void ConfidenceMask_FallsFromOneToZero()
    {
        Assert.Equal(1.0, MmmEndpoints.Confidence(0.0));
        Assert.Equal(1.0, MmmEndpoints.Confidence(3.0));
        Assert.Equal(0.0, MmmEndpoints.Confidence(12.0));
        Assert.Equal(0.5, MmmEndpoints.Confidence(7.5)!.Value, 12);
        Assert.Null(MmmEndpoints.Confidence(null));
    }

    [Fact]
    public void Observation_RoundTripsThroughTheProjectSerializer()
    {
        WizardSessionState state = StateWithRound(out string roundId);
        float[] samples = PeriodicNoise(4 * 2048);
        MmmCalibrationPoint[] calibration = [new(20.0, 0.0), new(1_000.0, 2.0), new(20_000.0, 4.0)];
        MmmEndpoints.Observe(Request(roundId, samples, calibration: calibration), state);

        ProjectDocument document = state.BuildProjectDocument("mmm-projeto");
        string json = ProjectSerializer.Serialize(document);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);

        Assert.True(loaded.IsLoaded, loaded.Message);
        MmmObservation original = Assert.Single(document.Observations);
        MmmObservation restored = Assert.Single(loaded.Project.Observations);

        Assert.Equal(original.Id, restored.Id);
        Assert.Equal(original.RoundId, restored.RoundId);
        Assert.Equal(original.ChannelId, restored.ChannelId);
        Assert.Equal(original.Region, restored.Region);
        Assert.Equal(original.Unit, restored.Unit);
        Assert.Equal(original.BaseSplDb, restored.BaseSplDb);
        Assert.Equal(original.BaseOrigin, restored.BaseOrigin);
        Assert.Equal(original.CalibrationState, restored.CalibrationState);
        Assert.Equal(original.ControlsBefore, restored.ControlsBefore);
        Assert.Equal(original.ControlsAfter, restored.ControlsAfter);
        Assert.Equal(original.AcquisitionCondition, restored.AcquisitionCondition);
        Assert.Equal(original.AcceptedFrames, restored.AcceptedFrames);
        Assert.Equal(original.ExcludedFrames, restored.ExcludedFrames);
        Assert.Equal(original.FrequenciesHz.Count, restored.FrequenciesHz.Count);
        Assert.Equal(original.MeanDb.Count, restored.MeanDb.Count);
        Assert.Equal(original.SpreadDb.Count, restored.SpreadDb.Count);
        Assert.Equal(original.UncertaintyDb.Count, restored.UncertaintyDb.Count);
        Assert.Equal(original.CalibrationPoints!.Count, restored.CalibrationPoints!.Count);
        Assert.Equal(original.Dropouts.Count, restored.Dropouts.Count);
        for (int band = 0; band < original.FrequenciesHz.Count; band++)
        {
            Assert.Equal(original.FrequenciesHz[band], restored.FrequenciesHz[band]);
            Assert.Equal(original.MeanDb[band], restored.MeanDb[band]);
            Assert.Equal(original.SpreadDb[band], restored.SpreadDb[band]);
            Assert.Equal(original.UncertaintyDb[band], restored.UncertaintyDb[band]);
        }

        // The restored observation still declares itself a statistical magnitude, and its level series survived.
        Assert.True(restored.IsStatisticalMagnitudeOnly);
        Assert.NotNull(restored.LevelSeries);
        Assert.Equal(original.LevelSeries!.Count, restored.LevelSeries!.Count);
        for (int i = 0; i < original.LevelSeries.Count; i++)
        {
            Assert.Equal(original.LevelSeries[i].TimeSeconds, restored.LevelSeries[i].TimeSeconds);
            Assert.Equal(original.LevelSeries[i].LevelDbfs, restored.LevelSeries[i].LevelDbfs);
            Assert.Equal(original.LevelSeries[i].Continuous, restored.LevelSeries[i].Continuous);
        }

        // A second round-trip is identical.
        Assert.Equal(json, ProjectSerializer.Serialize(loaded.Project));
    }

    [Fact]
    public void Observation_IsRestoredIntoTheSessionOnLoad()
    {
        WizardSessionState state = StateWithRound(out string roundId);
        MmmEndpoints.Observe(Request(roundId, PeriodicNoise(2048)), state);
        ProjectDocument document = state.BuildProjectDocument("mmm-projeto");

        var other = new WizardSessionState(new InMemoryCaptureSession());
        ProjectLoadResult loaded = other.LoadDocument(document);

        Assert.True(loaded.IsLoaded, loaded.Message);
        Assert.Single(other.GetSnapshot().Observations);

        // The GET route returns the stored series after the reload, not an empty one.
        var found = MmmEndpoints.Get("mmm-1", other);
        MmmObservationDto dto = Assert.IsType<JsonHttpResult<MmmObservationDto>>(found.Result).Value!;
        Assert.Single(dto.LevelSeries);
        Assert.Equal(85.0 + dto.LevelSeries[0].LevelDbfs!.Value, dto.LevelSeries[0].LevelDb!.Value, 12);
    }

    [Fact]
    public void ProjectWithoutObservations_ReadsAsNone()
    {
        ProjectDocument document = CreateProject("mmm-projeto", "r1");
        string json = ProjectSerializer.Serialize(document);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);

        Assert.True(loaded.IsLoaded, loaded.Message);
        Assert.Empty(loaded.Project.Observations);
    }

    [Fact]
    public void ObservationWithMismatchedGrid_IsRefusedByTheSerializer()
    {
        WizardSessionState state = StateWithRound(out string roundId);
        MmmEndpoints.Observe(Request(roundId, PeriodicNoise(2048)), state);
        ProjectDocument document = state.BuildProjectDocument("mmm-projeto");
        MmmObservation observation = document.Observations[0];
        var broken = observation with { MeanDb = observation.MeanDb.Take(10).ToArray() };

        ProjectDocument invalid = document with { MmmObservations = new[] { broken } };

        Assert.Throws<ArgumentException>(() => ProjectSerializer.Serialize(invalid));
    }

    [Fact]
    public void Dto_SerializesWithTheStatisticalFlagAndCamelCase()
    {
        WizardSessionState state = StateWithRound(out string roundId);
        MmmEndpoints.Observe(Request(roundId, PeriodicNoise(2048)), state);
        MmmObservationDto dto = MmmEndpoints.List(state).Value![0];

        string json = JsonSerializer.Serialize(dto, MmmEndpoints.JsonOptions);

        Assert.Contains("\"isStatisticalMagnitudeOnly\":true", json);
        Assert.Contains("\"quantity\":\"MMM\"", json);
        Assert.Contains("\"levelSeries\":", json);
        Assert.Contains("\"spreadDb\":", json);
        Assert.Contains("\"confidenceMask\":", json);
    }

    // AUDITORIA T21: valid zero-power readings (not dropouts, below Nyquist) must stay in the linear-mean denominator
    // for both the accumulator and all-zero sub-averages, without ever serializing NaN or ±Infinity.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void T21_ZeroPowerAcceptedWindow_EntersLinearMeanDenominator_WithoutNonFiniteJson(int framesPerSubAverage)
    {
        var samples = new float[4096];
        samples[1024] = 1.0f;
        samples[2048] = 1.0f;

        var options = new MmmStreamingOptions(
            SampleRate,
            frameLengthSamples: 2048,
            overlapFraction: 0.0,
            window: WindowType.Hann,
            silenceFloor: 0.0,
            silenceDropoutSamples: 2048);

        var accumulator = new MmmStreamingAccumulator(options);
        accumulator.Push(samples);
        accumulator.Complete();

        Assert.Equal(2, accumulator.AcceptedFrames);
        Assert.Equal(0, accumulator.ExcludedFrames);
        Assert.Empty(accumulator.Dropouts);

        IReadOnlyList<double> grid = SpatialAverage.BuildGrid();
        Assert.Equal(20.0, grid[0], 6);

        double[] bandLevels = accumulator.BandLevelsDb();
        Assert.InRange(bandLevels[0], -61.9648 - 0.001, -61.9648 + 0.001);

        IReadOnlyList<int[]> counts = accumulator.SubAverageCounts(framesPerSubAverage);
        int totalBandCount = 0;
        foreach (int[] groupCounts in counts)
        {
            totalBandCount += groupCounts[0];
        }

        Assert.Equal(2, totalBandCount);

        WizardSessionState state = StateWithRound(out string roundId);
        var request = new MmmObserveRequest(
            Id: $"mmm-t21-{framesPerSubAverage}",
            RoundId: roundId,
            ChannelId: "sub",
            Region: "banco dianteiro",
            SamplesFloat32Base64: Float32Base64.Encode(samples),
            SampleRateHz: SampleRate,
            WindowLengthSamples: 2048,
            OverlapFraction: 0.0,
            SilenceFloor: 0.0,
            SilenceDropoutSamples: 2048,
            BaseSplDb: null,
            BaseOrigin: MmmBaseOrigin.Unknown,
            Unit: MmmRoundBuilder.SplUnit,
            FramesPerSubAverage: framesPerSubAverage);

        var result = MmmEndpoints.Observe(request, state);
        MmmObservationDto dto = Assert.IsType<JsonHttpResult<MmmObservationDto>>(result.Result).Value!;

        Assert.Equal(2, dto.AcceptedFrames);
        Assert.Equal(0, dto.ExcludedFrames);
        Assert.Equal(20.0, dto.MeanDb[0][0]!.Value, 6);
        Assert.NotNull(dto.MeanDb[0][1]);
        Assert.InRange(dto.MeanDb[0][1]!.Value, -61.9648 - 0.001, -61.9648 + 0.001);

        string json = JsonSerializer.Serialize(dto, MmmEndpoints.JsonOptions);
        Assert.DoesNotContain("NaN", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Infinity", json, StringComparison.OrdinalIgnoreCase);
        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
        }

        ProjectDocument project = state.BuildProjectDocument("mmm-projeto");
        string projectJson = ProjectSerializer.Serialize(project);
        Assert.DoesNotContain("NaN", projectJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Infinity", projectJson, StringComparison.OrdinalIgnoreCase);
        Assert.True(ProjectSerializer.Deserialize(projectJson).IsLoaded);
    }

    [Fact]
    public void T21_AllZeroAcceptedWindow_AndAboveNyquistBands_SerializeAsNullWithoutInfinity()
    {
        // A single accepted window with an impulse at sample 0 (where Hann[0] == 0) measures exact zero power in every
        // band below Nyquist; bands at or above Nyquist remain unmeasured. Neither may serialize NaN or ±Infinity.
        var samples = new float[2048];
        samples[0] = 1.0f;

        WizardSessionState state = StateWithRound(out string roundId);
        var request = new MmmObserveRequest(
            Id: "mmm-t21-all-zero",
            RoundId: roundId,
            ChannelId: "sub",
            Region: "banco dianteiro",
            SamplesFloat32Base64: Float32Base64.Encode(samples),
            SampleRateHz: 16_000,
            WindowLengthSamples: 2048,
            OverlapFraction: 0.0,
            SilenceFloor: 0.0,
            SilenceDropoutSamples: 2048,
            BaseSplDb: null,
            BaseOrigin: MmmBaseOrigin.Unknown,
            Unit: MmmRoundBuilder.SplUnit,
            FramesPerSubAverage: 1);

        var result = MmmEndpoints.Observe(request, state);
        MmmObservationDto dto = Assert.IsType<JsonHttpResult<MmmObservationDto>>(result.Result).Value!;

        Assert.Equal(1, dto.AcceptedFrames);
        Assert.All(dto.MeanDb, pair => Assert.Null(pair[1]));

        string json = JsonSerializer.Serialize(dto, MmmEndpoints.JsonOptions);
        Assert.DoesNotContain("NaN", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Infinity", json, StringComparison.OrdinalIgnoreCase);
    }
}
