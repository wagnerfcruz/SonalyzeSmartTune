using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Resonalyze.Api.Endpoints;

/// <summary>
/// A request for the display curves of one capture (Req. 5.9, 5.13). The smoothing is display-only: it changes what is
/// drawn and never what the engine decides (Req. 5.10).
/// </summary>
/// <param name="MeasurementId">A measurement of the session, as returned by <c>GET /api/measure/sessions</c>.</param>
/// <param name="Smoothing">A <see cref="SpectrumSmoothing"/> code; 6 (1/6 octave) when omitted.</param>
/// <param name="FdwCycles">Cycles of the frequency-dependent gate; 15 when omitted.</param>
/// <param name="DelayMs">A simulated delay added to the unwrapped phase, for the "what if" view.</param>
public sealed record CurvesRequest(
    string? MeasurementId,
    int? Smoothing = null,
    int? FdwCycles = null,
    double DelayMs = 0.0);

/// <summary>The display curves of one capture, on the Grade_Log, with nulls where nothing was measured.</summary>
/// <param name="PhaseDetrendMs">Arrival time removed from the phase slope (Req. 5.3).</param>
/// <param name="SmoothingCode">The display smoothing the curves were built with.</param>
/// <param name="PointAverage">RMS and vectorial averages of the capture's points; both display-only (Req. 5.11).</param>
public sealed record CurvesDto(
    string MeasurementId,
    int SmoothingCode,
    double FdwCycles,
    double PhaseDetrendMs,
    double PeakMs,
    double ImpulsePeakValue,
    double ImpulseRefMs,
    List<double?[]> Magnitude,
    List<double?[]> Phase,
    List<double?[]> PhaseWrapped,
    List<double?[]> MinimumPhase,
    List<double?[]> ExcessPhase,
    List<double?[]> GroupDelay,
    List<double?[]> MinimumGroupDelay,
    List<double?[]> ExcessGroupDelay,
    List<double?[]> Coherence,
    List<double?[]> Impulse,
    PointAveragesDto? PointAverage);

/// <summary>Both averages of the points of a capture, flagged as display-only (Req. 5.11).</summary>
public sealed record PointAveragesDto(
    bool DisplayOnly,
    List<double?[]> Rms,
    List<double?[]> Vectorial);

/// <summary>
/// <c>GET /api/measure/sessions?smoothing=</c> and <c>POST /api/analysis/curves</c>: the REW-style curves of the session
/// (Req. 5.1–5.9, 5.13). The handlers are static so tests call them without a server.
/// </summary>
public static class AnalysisEndpoints
{
    public const string MeasurementNotFoundCode = "MEASUREMENT_NOT_FOUND";

    public const string InvalidSmoothingCode = "INVALID_SMOOTHING";

    /// <summary>The smoothing codes the display accepts (Req. 5.9): 1, 3, 6, 12, 24, 48, the psychoacoustic code and 0.</summary>
    public static IReadOnlyList<int> AcceptedSmoothingCodes => DisplayCurveBuilder.AcceptedSmoothingCodes;

    /// <summary>Response defaults shared with the profile endpoints: camelCase and enums as text.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    public static IEndpointRouteBuilder MapAnalysisEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/measure/sessions", GetSessions);
        endpoints.MapPost("/api/analysis/curves", PostCurves);
        return endpoints;
    }

    /// <summary>Every measurement of the session, its curves built with <paramref name="smoothing"/> (1/6 octave by
    /// default).</summary>
    public static Results<JsonHttpResult<IReadOnlyList<MeasurementDisplayDto>>, ProblemHttpResult> GetSessions(
        int? smoothing = null)
    {
        if (!IsAcceptedSmoothing(smoothing))
        {
            return InvalidSmoothing(smoothing);
        }

        int code = smoothing ?? DisplayOptions.DefaultSmoothingCode;
        IReadOnlyList<MeasurementDisplayDto> list = MeasurementSessionStore.GetAll()
            .Select(record => MeasurementSessionStore.BuildDisplayDto(record, code))
            .ToArray();
        return TypedResults.Json(list, JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>The curves of one capture, or 404 when the session has no such measurement.</summary>
    public static Results<JsonHttpResult<CurvesDto>, ProblemHttpResult> PostCurves(CurvesRequest? request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.MeasurementId))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Requisição inválida",
                "MISSING_MEASUREMENT",
                "Informe o identificador da medição (measurementId).");
        }

        if (!IsAcceptedSmoothing(request.Smoothing))
        {
            return InvalidSmoothing(request.Smoothing);
        }

        if (request.FdwCycles is <= 0)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Requisição inválida",
                InvalidSmoothingCode,
                "A janela FDW precisa de ciclos positivos.");
        }

        if (!double.IsFinite(request.DelayMs))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Requisição inválida",
                "INVALID_DELAY",
                "O atraso simulado precisa ser um número de milissegundos.");
        }

        if (MeasurementSessionStore.TryGet(request.MeasurementId) is not { } record)
        {
            return ApiProblems.Create(
                StatusCodes.Status404NotFound,
                "Medição não encontrada",
                MeasurementNotFoundCode,
                NotFoundMessage(request.MeasurementId));
        }

        var options = new DisplayOptions(
            SmoothingCode: request.Smoothing ?? DisplayOptions.DefaultSmoothingCode,
            FdwCycles: request.FdwCycles ?? DisplayOptions.DefaultFdwCycles);
        var measurement = new MeasurementAdapter(
            record.ImpulseResponse,
            record.PeakIndex,
            record.SampleRate,
            record.LowFrequencyHz,
            record.HighFrequencyHz);
        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(measurement, record.Coherence, options);

        // A simulated delay moves the unwrapped phase only; the wrapped view is derived after it, as the chart does.
        IReadOnlyList<CurveValue> phase = request.DelayMs == 0.0
            ? curves.Phase
            : ApplyDelay(curves.Phase, request.DelayMs);

        var dto = new CurvesDto(
            record.Id,
            curves.SmoothingCode,
            options.ResolvedFdwCycles,
            curves.PhaseDetrendMs,
            curves.PeakMs,
            curves.ImpulsePeakValue,
            curves.ImpulseRefMs,
            CurveValue.ToPairs(curves.Magnitude),
            CurveValue.ToPairs(phase),
            CurveValue.ToPairs(DisplayCurveBuilder.WrapWithBreaks(phase)),
            CurveValue.ToPairs(curves.MinimumPhase),
            CurveValue.ToPairs(curves.ExcessPhase),
            CurveValue.ToPairs(curves.GroupDelay),
            CurveValue.ToPairs(curves.MinimumGroupDelay),
            CurveValue.ToPairs(curves.ExcessGroupDelay),
            CurveValue.ToPairs(curves.Coherence),
            CurveValue.ToPairs(curves.Impulse),
            curves.PointAverage is { } average
                ? new PointAveragesDto(
                    average.DisplayOnly,
                    CurveValue.ToPairs(average.Rms),
                    CurveValue.ToPairs(average.Vectorial))
                : null);

        return TypedResults.Json(dto, JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>The unwrapped phase with a delay added: y − 360·f·τ (Req. 6.9's server-side twin).</summary>
    public static IReadOnlyList<CurveValue> ApplyDelay(IReadOnlyList<CurveValue> phase, double delayMs)
    {
        ArgumentNullException.ThrowIfNull(phase);
        var shifted = new List<CurveValue>(phase.Count);
        foreach (CurveValue point in phase)
        {
            shifted.Add(point.Y is { } y
                ? new CurveValue(point.X, y - 360.0 * point.X * delayMs / 1000.0)
                : point);
        }

        return shifted;
    }

    private static bool IsAcceptedSmoothing(int? smoothing) =>
        smoothing is not { } code || AcceptedSmoothingCodes.Contains(code);

    private static ProblemHttpResult InvalidSmoothing(int? smoothing) =>
        ApiProblems.Create(
            StatusCodes.Status400BadRequest,
            "Suavização inválida",
            InvalidSmoothingCode,
            $"A suavização de exibição {smoothing} não existe; use 1, 3, 6, 12, 24 ou 48 (1/N de oitava), " +
            $"{SpectrumSmoothing.PsychoacousticCode} (psicoacústica) ou 0 (sem suavização).");

    private static JsonSerializerOptions CreateJsonOptions()
    {
        JsonSerializerOptions options = new HttpJsonOptions().SerializerOptions;
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private static string NotFoundMessage(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 64 &&
        id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
            ? $"A medição '{id}' não está na sessão."
            : "A medição informada não está na sessão.";
}
