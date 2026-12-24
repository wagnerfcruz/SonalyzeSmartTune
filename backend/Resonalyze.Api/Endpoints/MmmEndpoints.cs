using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Resonalyze.Api.Endpoints;

/// <summary>Request body for <c>POST /api/mmm/observe</c> (T21): one moving-microphone round, raw samples included.</summary>
/// <param name="Id">The observation's id; generated when null.</param>
/// <param name="RoundId">The round the observation belongs to; it must exist in the open project.</param>
/// <param name="ChannelId">The channel or group that played, e.g. "sub" or "all".</param>
/// <param name="Region">Where the microphone moved.</param>
/// <param name="SamplesFloat32Base64">The stream as little-endian float32 samples in base64.</param>
/// <param name="SampleRateHz">The rate of the stream, in Hz.</param>
/// <param name="WindowLengthSamples">The analysis window length; 8192 when null.</param>
/// <param name="OverlapFraction">How much of each window the next one repeats; 0.5 when null.</param>
/// <param name="SilenceFloor">Samples at or below this magnitude count as digital silence; 0 when null.</param>
/// <param name="SilenceDropoutSamples">How many consecutive silent samples make a dropout; half a window when null.</param>
/// <param name="BaseSplDb">The SPL base the levels are anchored to; null when unknown.</param>
/// <param name="BaseOrigin">How the base was established.</param>
/// <param name="Unit">What the levels are in: "dB SPL" or "LUFS"; "dB SPL" when null.</param>
/// <param name="CalibrationPoints">The microphone calibration to apply, as (Hz, dB) pairs; null when none.</param>
/// <param name="ControlsBefore">The shared physical controls before the round.</param>
/// <param name="ControlsAfter">The shared physical controls after the round.</param>
/// <param name="AcquisitionCondition">How the acquisition went.</param>
/// <param name="FramesPerSubAverage">How many accepted windows make one sub-average for the spatial dispersion; 8 when
/// null.</param>
public sealed record MmmObserveRequest(
    string? Id,
    string RoundId,
    string ChannelId,
    string Region,
    string SamplesFloat32Base64,
    int SampleRateHz,
    int? WindowLengthSamples = null,
    double? OverlapFraction = null,
    double? SilenceFloor = null,
    int? SilenceDropoutSamples = null,
    double? BaseSplDb = null,
    MmmBaseOrigin BaseOrigin = MmmBaseOrigin.Unknown,
    string? Unit = null,
    IReadOnlyList<MmmCalibrationPoint>? CalibrationPoints = null,
    string? ControlsBefore = null,
    string? ControlsAfter = null,
    string? AcquisitionCondition = null,
    int? FramesPerSubAverage = null);

/// <summary>One sample of the level/continuity series of an MMM round (T21.3).</summary>
/// <param name="TimeSeconds">When the window starts, in seconds from the start of the stream.</param>
/// <param name="LevelDbfs">The window's RMS level, in dBFS; null for digital silence.</param>
/// <param name="LevelDb">The same level in the observation's unit when the base is known; null otherwise.</param>
/// <param name="Continuous">True when the window was accumulated; false when a dropout excluded it whole.</param>
public sealed record MmmLevelSampleDto(
    double TimeSeconds,
    double? LevelDbfs,
    double? LevelDb,
    bool Continuous);

/// <summary>
/// One MMM observation as the UI reads it (T21.3): the tonal mean, the spatial dispersion band and the statistical
/// uncertainty per frequency, the level/continuity series, the dropouts and the acquisition metadata. The flag
/// <see cref="IsStatisticalMagnitudeOnly"/> is always true: the observation is a statistical magnitude, never a complex
/// response, and no consumer may read it as an impulse or phase.
/// </summary>
/// <param name="IsStatisticalMagnitudeOnly">Always true.</param>
/// <param name="Quantity">Always "MMM".</param>
/// <param name="MeanDb">The tonal mean per frequency, as [Hz, dB] pairs, null where nothing was measured.</param>
/// <param name="SpreadDb">The spatial dispersion band per frequency, as [Hz, dB] pairs.</param>
/// <param name="UncertaintyDb">The statistical uncertainty per frequency, as [Hz, dB] pairs.</param>
/// <param name="ConfidenceMask">The display-only confidence mask per frequency, as [Hz, 0..1] pairs: 1 when the spread
/// is at most <see cref="MmmEndpoints.ConfidenceFullSpreadDb"/>, falling linearly to 0 at
/// <see cref="MmmEndpoints.ConfidenceZeroSpreadDb"/>.</param>
/// <param name="LevelSeries">The level/continuity series of the round, one sample per decided window.</param>
/// <param name="ValidFrameCountsByBand">How many valid windows each frequency had: with a null mean, above zero is a band
/// heard as silence and zero is a band never measured. Null in an observation saved before this was recorded.</param>
public sealed record MmmObservationDto(
    string Id,
    string RoundId,
    string ChannelId,
    string Region,
    bool IsStatisticalMagnitudeOnly,
    string Quantity,
    string Unit,
    double? BaseSplDb,
    MmmBaseOrigin BaseOrigin,
    MmmCalibrationState CalibrationState,
    IReadOnlyList<MmmCalibrationPoint>? CalibrationPoints,
    string? ControlsBefore,
    string? ControlsAfter,
    string? AcquisitionCondition,
    int SampleRateHz,
    int WindowLengthSamples,
    double OverlapFraction,
    int AcceptedFrames,
    int ExcludedFrames,
    IReadOnlyList<MmmDropoutDto> Dropouts,
    List<double?[]> MeanDb,
    List<double?[]> SpreadDb,
    List<double?[]> UncertaintyDb,
    List<double?[]> ConfidenceMask,
    IReadOnlyList<MmmLevelSampleDto> LevelSeries,
    DateTimeOffset CreatedUtc,
    IReadOnlyList<int>? ValidFrameCountsByBand = null);

/// <summary>The base SPL change between two rounds of the same channel (T21.2).</summary>
/// <param name="EarlierId">The earlier observation.</param>
/// <param name="LaterId">The later observation.</param>
/// <param name="FromDb">The earlier round's base, in dB SPL.</param>
/// <param name="ToDb">The later round's base, in dB SPL.</param>
/// <param name="DeltaDb">The change, in dB.</param>
/// <param name="ExceedsTolerance">The change is larger than the tolerance asked for.</param>
/// <param name="Message">The change as a sentence, in Portuguese.</param>
public sealed record MmmBaseChangeDto(
    string EarlierId,
    string LaterId,
    double FromDb,
    double ToDb,
    double DeltaDb,
    bool ExceedsTolerance,
    string Message);

/// <summary>
/// The MMM endpoints (T21.3): <c>POST /api/mmm/observe</c> accumulates a moving-microphone round and stores its
/// observation, <c>GET /api/mmm/observations</c> lists them, <c>GET /api/mmm/observations/{id}</c> returns one and
/// <c>GET /api/mmm/observations/{id}/base-change</c> compares its SPL base with another round's. The handlers are static
/// so tests call them without a running server.
/// </summary>
public static class MmmEndpoints
{
    public const string InvalidRequestCode = "INVALID_REQUEST";
    public const string UnknownObservationCode = "UNKNOWN_OBSERVATION";
    public const string InvalidSamplesCode = "INVALID_SAMPLES";
    public const string InvalidOptionsCode = "INVALID_OPTIONS";

    /// <summary>Spread at or below which the display-only confidence mask reads 1.</summary>
    public const double ConfidenceFullSpreadDb = 3.0;

    /// <summary>Spread at or above which the display-only confidence mask reads 0.</summary>
    public const double ConfidenceZeroSpreadDb = 12.0;

    /// <summary>Response JSON options matching the other endpoint modules (camelCase, text enums).</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    public static IEndpointRouteBuilder MapMmmEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/mmm/observe", Observe);
        endpoints.MapGet("/api/mmm/observations", List);
        endpoints.MapGet("/api/mmm/observations/{id}", Get);
        endpoints.MapGet("/api/mmm/observations/{id}/base-change", BaseChange);
        return endpoints;
    }

    /// <summary>
    /// <c>POST /api/mmm/observe</c>: accumulates the round's stream, builds its observation with the calibration applied
    /// once, stores it in the session and returns it.
    /// </summary>
    public static Results<JsonHttpResult<MmmObservationDto>, ProblemHttpResult> Observe(
        MmmObserveRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (request is null || string.IsNullOrWhiteSpace(request.RoundId) ||
            string.IsNullOrWhiteSpace(request.ChannelId) || string.IsNullOrWhiteSpace(request.Region))
        {
            return Invalid("Informe a rodada, o canal e a região da observação MMM.");
        }

        if (!Float32Base64.TryDecode(request.SamplesFloat32Base64, out float[]? samples) || samples.Length == 0)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Amostras inválidas", InvalidSamplesCode,
                "As amostras precisam ser uma sequência não vazia de float32 em base64.");
        }

        MmmStreamingOptions options;
        try
        {
            options = new MmmStreamingOptions(
                request.SampleRateHz,
                request.WindowLengthSamples,
                request.OverlapFraction ?? MmmStreamingOptions.DefaultOverlapFraction,
                WindowType.Hann,
                request.SilenceFloor ?? 0.0,
                request.SilenceDropoutSamples);
        }
        catch (ArgumentException exception)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Opções inválidas", InvalidOptionsCode, exception.Message);
        }

        int framesPerSubAverage = request.FramesPerSubAverage ?? 8;
        if (framesPerSubAverage < 1)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Opções inválidas", InvalidOptionsCode,
                "Cada sub-média precisa de pelo menos uma janela.");
        }

        string unit = string.IsNullOrWhiteSpace(request.Unit) ? MmmRoundBuilder.SplUnit : request.Unit;
        try
        {
            if (!string.Equals(unit, MmmRoundBuilder.SplUnit, StringComparison.Ordinal) &&
                !string.Equals(unit, MmmRoundBuilder.LufsUnit, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"A unidade dos níveis precisa ser \"{MmmRoundBuilder.SplUnit}\" ou \"{MmmRoundBuilder.LufsUnit}\".",
                    nameof(request.Unit));
            }

            if (request.BaseOrigin != MmmBaseOrigin.Unknown &&
                (request.BaseSplDb is not { } baseValue || !double.IsFinite(baseValue)))
            {
                throw new ArgumentException(
                    "Uma base SPL com origem conhecida precisa de um valor finito em dB SPL.", nameof(request.BaseSplDb));
            }

            if (request.CalibrationPoints is not null)
            {
                MmmRoundBuilder.ValidateCalibration(request.CalibrationPoints);
            }
        }
        catch (ArgumentException exception)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Requisição inválida", InvalidRequestCode, exception.Message);
        }

        var accumulator = new MmmStreamingAccumulator(options);
        accumulator.Push(samples);
        accumulator.Complete();

        if (accumulator.IsEmpty)
        {
            return ApiProblems.Create(
                StatusCodes.Status422UnprocessableEntity, "Sem janelas contínuas", InvalidSamplesCode,
                "Nenhuma janela da rodada foi acumulada: o trecho inteiro foi excluído por falhas de continuidade ou é curto demais.");
        }

        IReadOnlyList<double> frequencies = SpatialAverage.BuildGrid();
        IReadOnlyList<double[]> subAverages = accumulator.SubAveragesDb(framesPerSubAverage);
        IReadOnlyList<int[]> subAverageBandCounts = accumulator.SubAverageCounts(framesPerSubAverage);
        var subAveragesNullable = new List<IReadOnlyList<double?>>(subAverages.Count);
        foreach (double[] subAverage in subAverages)
        {
            var row = new double?[subAverage.Length];
            for (int band = 0; band < subAverage.Length; band++)
            {
                // Preserve −∞ (valid zero-power sub-average) for MmmRoundBuilder's linear-power denominator,
                // while mapping NaN (unmeasured / above Nyquist) and +∞ to null.
                row[band] = double.IsFinite(subAverage[band]) || double.IsNegativeInfinity(subAverage[band])
                    ? subAverage[band]
                    : null;
            }

            subAveragesNullable.Add(row);
        }

        string id = string.IsNullOrWhiteSpace(request.Id) ? $"mmm-{Guid.NewGuid():N}" : request.Id;
        var levelSeries = new List<MmmLevelSample>(accumulator.FrameLevels.Count);
        foreach (MmmFrameLevel frame in accumulator.FrameLevels)
        {
            levelSeries.Add(new MmmLevelSample(frame.TimeSeconds, Finite(frame.LevelDbfs), frame.Continuous));
        }

        MmmObservation observation;
        try
        {
            observation = MmmRoundBuilder.Build(
                id,
                request.RoundId,
                request.ChannelId,
                request.Region,
                options,
                accumulator.AcceptedFrames,
                accumulator.ExcludedFrames,
                accumulator.Dropouts,
                frequencies,
                subAveragesNullable,
                request.BaseSplDb,
                request.BaseOrigin,
                unit,
                request.CalibrationPoints,
                request.ControlsBefore,
                request.ControlsAfter,
                request.AcquisitionCondition,
                DateTimeOffset.UtcNow,
                levelSeries,
                subAverageBandCounts);
        }
        catch (ArgumentException exception)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Requisição inválida", InvalidRequestCode, exception.Message);
        }

        try
        {
            state.AddMmmObservation(observation);
        }
        catch (ArgumentException exception)
        {
            return ApiProblems.Create(
                StatusCodes.Status409Conflict, "Observação recusada", InvalidRequestCode, exception.Message);
        }

        return TypedResults.Json(ToDto(observation, levelSeries: null), JsonOptions);
    }

    /// <summary><c>GET /api/mmm/observations</c>: every observation of the open project, in the order they were added.</summary>
    public static JsonHttpResult<IReadOnlyList<MmmObservationDto>> List(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        var dtos = new List<MmmObservationDto>(snapshot.Observations.Count);
        foreach (MmmObservation observation in snapshot.Observations)
        {
            dtos.Add(ToDto(observation, levelSeries: null));
        }

        return TypedResults.Json<IReadOnlyList<MmmObservationDto>>(dtos, JsonOptions);
    }

    /// <summary><c>GET /api/mmm/observations/{id}</c>: one observation of the open project.</summary>
    public static Results<JsonHttpResult<MmmObservationDto>, ProblemHttpResult> Get(string? id, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        MmmObservation? observation = Find(state, id);
        if (observation is null)
        {
            return Unknown(id);
        }

        return TypedResults.Json(ToDto(observation, levelSeries: null), JsonOptions);
    }

    /// <summary>
    /// <c>GET /api/mmm/observations/{id}/base-change?against={otherId}&amp;toleranceDb=</c>: the SPL base change between
    /// the observation and another round of the same channel. A pair whose base is Unknown has nothing to compare and
    /// answers 422.
    /// </summary>
    public static Results<JsonHttpResult<MmmBaseChangeDto>, ProblemHttpResult> BaseChange(
        string? id, string? against, double? toleranceDb, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        MmmObservation? later = Find(state, id);
        if (later is null)
        {
            return Unknown(id);
        }

        MmmObservation? earlier = Find(state, against);
        if (earlier is null)
        {
            return Unknown(against);
        }

        double tolerance = toleranceDb ?? 1.0;
        if (!double.IsFinite(tolerance) || tolerance < 0.0)
        {
            return Invalid("A tolerância precisa ser um número finito maior ou igual a zero.");
        }

        MmmBaseChange? change;
        try
        {
            change = MmmRoundBuilder.BaseChange(earlier, later, tolerance);
        }
        catch (ArgumentException exception)
        {
            return Invalid(exception.Message);
        }

        if (change is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status422UnprocessableEntity, "Base SPL não comparável", InvalidRequestCode,
                "Uma das rodadas não tem base SPL conhecida: não há mudança a comparar.");
        }

        return TypedResults.Json(
            new MmmBaseChangeDto(
                earlier.Id, later.Id, change.FromDb, change.ToDb, change.DeltaDb, change.ExceedsTolerance, change.Message),
            JsonOptions);
    }

    /// <summary>An observation as the UI reads it; <paramref name="levelSeries"/> overrides the stored series when
    /// given.</summary>
    public static MmmObservationDto ToDto(MmmObservation observation, IReadOnlyList<MmmFrameLevel>? levelSeries)
    {
        ArgumentNullException.ThrowIfNull(observation);
        int count = observation.FrequenciesHz.Count;
        var mean = new List<double?[]>(count);
        var spread = new List<double?[]>(count);
        var uncertainty = new List<double?[]>(count);
        var confidence = new List<double?[]>(count);
        for (int band = 0; band < count; band++)
        {
            double frequency = observation.FrequenciesHz[band];
            double? finiteSpread = Finite(observation.SpreadDb[band]);
            mean.Add([frequency, Finite(observation.MeanDb[band])]);
            spread.Add([frequency, finiteSpread]);
            uncertainty.Add([frequency, Finite(observation.UncertaintyDb[band])]);
            confidence.Add([frequency, Confidence(finiteSpread)]);
        }

        var series = new List<MmmLevelSampleDto>(levelSeries?.Count ?? observation.LevelSeries?.Count ?? 0);
        if (levelSeries is not null)
        {
            foreach (MmmFrameLevel frame in levelSeries)
            {
                series.Add(ToLevelSample(observation, frame.TimeSeconds, frame.LevelDbfs, frame.Continuous));
            }
        }
        else if (observation.LevelSeries is { } stored)
        {
            foreach (MmmLevelSample sample in stored)
            {
                series.Add(ToLevelSample(observation, sample.TimeSeconds, sample.LevelDbfs, sample.Continuous));
            }
        }

        return new MmmObservationDto(
            observation.Id,
            observation.RoundId,
            observation.ChannelId,
            observation.Region,
            observation.IsStatisticalMagnitudeOnly,
            MmmObservation.Quantity,
            observation.Unit,
            Finite(observation.BaseSplDb),
            observation.BaseOrigin,
            observation.CalibrationState,
            observation.CalibrationPoints,
            observation.ControlsBefore,
            observation.ControlsAfter,
            observation.AcquisitionCondition,
            observation.SampleRateHz,
            observation.WindowLengthSamples,
            observation.OverlapFraction,
            observation.AcceptedFrames,
            observation.ExcludedFrames,
            observation.Dropouts,
            mean,
            spread,
            uncertainty,
            confidence,
            series,
            observation.CreatedUtc,
            observation.ValidFrameCountsByBand);
    }

    private static MmmLevelSampleDto ToLevelSample(
        MmmObservation observation, double timeSeconds, double? levelDbfs, bool continuous)
    {
        double? finiteDbfs = Finite(levelDbfs);
        double? levelDb = observation.BaseSplDb is { } baseSpl && double.IsFinite(baseSpl) && finiteDbfs is { } level
            ? Finite(level + baseSpl)
            : null;
        return new MmmLevelSampleDto(timeSeconds, finiteDbfs, levelDb, continuous);
    }

    private static double? Finite(double? value) => value is { } number && double.IsFinite(number) ? number : null;

    /// <summary>The display-only confidence mask of one band: 1 up to <see cref="ConfidenceFullSpreadDb"/>, falling
    /// linearly to 0 at <see cref="ConfidenceZeroSpreadDb"/>; null where the spread is unknown.</summary>
    public static double? Confidence(double? spreadDb)
    {
        if (spreadDb is not { } spread || !double.IsFinite(spread))
        {
            return null;
        }

        if (spread <= ConfidenceFullSpreadDb)
        {
            return 1.0;
        }

        if (spread >= ConfidenceZeroSpreadDb)
        {
            return 0.0;
        }

        return (ConfidenceZeroSpreadDb - spread) / (ConfidenceZeroSpreadDb - ConfidenceFullSpreadDb);
    }

    private static MmmObservation? Find(WizardSessionState state, string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        foreach (MmmObservation observation in state.GetSnapshot().Observations)
        {
            if (string.Equals(observation.Id, id, StringComparison.Ordinal))
            {
                return observation;
            }
        }

        return null;
    }

    private static ProblemHttpResult Unknown(string? id) =>
        ApiProblems.Create(
            StatusCodes.Status404NotFound, "Observação não encontrada", UnknownObservationCode,
            $"A observação MMM '{id}' não está no projeto aberto.");

    private static ProblemHttpResult Invalid(string message) =>
        ApiProblems.Create(StatusCodes.Status400BadRequest, "Requisição inválida", InvalidRequestCode, message);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }
}
