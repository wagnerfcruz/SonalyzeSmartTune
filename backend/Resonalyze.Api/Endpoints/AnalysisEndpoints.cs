using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Quality;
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
/// <param name="CalibrationText">A microphone calibration in the two-column text format; when present the displayed
/// magnitude is corrected by it (Req. 10.11).</param>
public sealed record CurvesRequest(
    string? MeasurementId,
    int? Smoothing = null,
    int? FdwCycles = null,
    double DelayMs = 0.0,
    string? CalibrationText = null);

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

/// <summary>One harmonic curve in both units the view offers (Req. 8.3): percent and dB, each on the analysis grid.</summary>
/// <param name="Percent">The ratio as a percentage, with a null where the analysis could not read the point.</param>
/// <param name="Db">The same ratio in dB, with the same nulls.</param>
public sealed record DistortionCurveDto(List<double?[]> Percent, List<double?[]> Db);

/// <summary>
/// The distortion of one capture (Req. 8.1–8.3): the fundamental in dB, HD2…HD5, THD and the noise floor, plus the orders
/// the analysis could not isolate and its warnings.
/// </summary>
/// <param name="FundamentalDb">The level of the fundamental, in dB.</param>
/// <param name="Harmonics">The harmonic curves, keyed by order (2 = HD2).</param>
/// <param name="UnreliableOrders">The orders the analysis could not isolate, drawn nowhere.</param>
/// <param name="Warnings">The analysis warnings, in Portuguese.</param>
public sealed record DistortionDto(
    string MeasurementId,
    double[] FrequenciesHz,
    List<double?[]> FundamentalDb,
    Dictionary<int, DistortionCurveDto> Harmonics,
    DistortionCurveDto Thd,
    DistortionCurveDto NoiseFloor,
    List<int> UnreliableOrders,
    List<string> Warnings);

/// <summary>A <c>POST /api/analysis/filtered-ir</c> request (Req. 8.5).</summary>
/// <param name="MeasurementId">A capture of the session.</param>
/// <param name="CenterHz">Centre of the band.</param>
/// <param name="WidthOctaves">1/1, 1/2 or 1/3 octave; 1/3 when null.</param>
public sealed record FilteredIrRequest(
    string? MeasurementId,
    double CenterHz,
    double? WidthOctaves = null);

/// <summary>The filtered impulse of one capture, on the loopback-referenced time axis.</summary>
/// <param name="PeakMs">Where the filtered impulse peaks, in ms.</param>
/// <param name="Impulse">The curve, as (ms, amplitude %) pairs.</param>
public sealed record FilteredIrDto(
    string MeasurementId,
    double CenterHz,
    double WidthOctaves,
    int SampleRate,
    double PeakMs,
    List<double?[]> Impulse);

/// <summary>
/// <c>GET /api/measure/sessions?smoothing=</c> and <c>POST /api/analysis/curves</c>: the REW-style curves of the session
/// (Req. 5.1–5.9, 5.13). The handlers are static so tests call them without a server.
/// </summary>
public static class AnalysisEndpoints
{
    public const string MeasurementNotFoundCode = "MEASUREMENT_NOT_FOUND";

    public const string InvalidSmoothingCode = "INVALID_SMOOTHING";

    /// <summary>A REW import carries no distortion (Req. 8.4, 9.8).</summary>
    public const string RewNoDistortionCode = "REW_NO_DISTORTION";

    /// <summary>The capture has neither a stored analysis nor a source that could carry one.</summary>
    public const string DistortionMissingCode = "DISTORTION_MISSING";

    public const string InvalidCenterCode = "INVALID_CENTER_FREQUENCY";

    public const string InvalidWidthCode = "INVALID_WIDTH";

    /// <summary>What the interface says when a REW capture is asked for distortion (Req. 8.4).</summary>
    public const string RewNoDistortionMessage = "A exportação de IR do REW não carrega distorção.";

    /// <summary>The smoothing codes the display accepts (Req. 5.9): 1, 3, 6, 12, 24, 48, the psychoacoustic code and 0.</summary>
    public static IReadOnlyList<int> AcceptedSmoothingCodes => DisplayCurveBuilder.AcceptedSmoothingCodes;

    /// <summary>Response defaults shared with the profile endpoints: camelCase and enums as text.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    public static IEndpointRouteBuilder MapAnalysisEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/measure/sessions", GetSessions);
        endpoints.MapPost("/api/analysis/curves", PostCurves);
        endpoints.MapGet("/api/analysis/distortion/{id}", GetDistortion);
        endpoints.MapPost("/api/analysis/filtered-ir", PostFilteredIr);
        return endpoints;
    }

    /// <summary>
    /// <c>GET /api/analysis/distortion/{id}</c>: the harmonic distortion recorded with a capture (Req. 8.1, 8.2). A REW
    /// import carries none, and says so in Portuguese rather than returning an empty curve (Req. 8.4, 9.8).
    /// </summary>
    public static Results<JsonHttpResult<DistortionDto>, ProblemHttpResult> GetDistortion(string? id)
    {
        if (MeasurementSessionStore.TryGet(id) is not { } record)
        {
            return ApiProblems.Create(
                StatusCodes.Status404NotFound,
                "Medição não encontrada",
                MeasurementNotFoundCode,
                NotFoundMessage(id));
        }

        if (record.Distortion is not { } distortion)
        {
            // REW exports carry the impulse only; the exponential-sweep method needs the sweep that was played.
            if (record.Source == Resonalyze.Tuning.Projects.CaptureSource.Rew)
            {
                return ApiProblems.Create(
                    StatusCodes.Status422UnprocessableEntity,
                    "Distorção indisponível",
                    RewNoDistortionCode,
                    RewNoDistortionMessage);
            }

            return ApiProblems.Create(
                StatusCodes.Status404NotFound,
                "Sem distorção",
                DistortionMissingCode,
                "Esta captura não tem análise de distorção gravada; meça o canal de novo para obtê-la.");
        }

        return TypedResults.Json(ToDistortionDto(record.Id, distortion), JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>
    /// <c>POST /api/analysis/filtered-ir</c>: the impulse band-passed around a chosen frequency (Req. 8.5), on the
    /// loopback-referenced time axis.
    /// </summary>
    public static Results<JsonHttpResult<FilteredIrDto>, ProblemHttpResult> PostFilteredIr(FilteredIrRequest? request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.MeasurementId))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Requisição inválida",
                "MISSING_MEASUREMENT",
                "Informe o identificador da medição (measurementId).");
        }

        if (!double.IsFinite(request.CenterHz) || request.CenterHz <= 0.0)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Frequência inválida",
                InvalidCenterCode,
                "A frequência central precisa ser um número positivo em Hz.");
        }

        double? width = request.WidthOctaves;
        if (width is { } requested && !FilteredImpulseWidths.IsAccepted(requested))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Largura inválida",
                InvalidWidthCode,
                "A largura da IR filtrada precisa ser 1/1, 1/2 ou 1/3 de oitava (padrão 1/3).");
        }

        if (MeasurementSessionStore.TryGet(request.MeasurementId) is not { } record)
        {
            return ApiProblems.Create(
                StatusCodes.Status404NotFound,
                "Medição não encontrada",
                MeasurementNotFoundCode,
                NotFoundMessage(request.MeasurementId));
        }

        // Above Nyquist the band would be empty; refuse instead of returning a flat zero curve.
        if (request.CenterHz > record.SampleRate / 2.0)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Frequência fora da banda",
                InvalidCenterCode,
                $"A frequência central precisa ficar abaixo de {record.SampleRate / 2.0:0} Hz, o limite da captura.");
        }

        double resolvedWidth = width ?? FilteredImpulseWidths.Default;
        IReadOnlyList<CurveValue> curve = FilteredImpulse.Compute(
            record.ImpulseResponse,
            record.SampleRate,
            request.CenterHz,
            resolvedWidth,
            record.PeakIndex);

        CurveValue peak = curve.Count > 0 ? curve[0] : new CurveValue(0.0, null);
        foreach (CurveValue point in curve)
        {
            if (!peak.HasValue || (point.HasValue && Math.Abs(point.Y!.Value) > Math.Abs(peak.Y!.Value)))
            {
                peak = point;
            }
        }

        var dto = new FilteredIrDto(
            MeasurementId: record.Id,
            CenterHz: request.CenterHz,
            WidthOctaves: resolvedWidth,
            SampleRate: record.SampleRate,
            PeakMs: peak.HasValue ? peak.X : 0.0,
            Impulse: CurveValue.ToPairs(curve));

        return TypedResults.Json(dto, JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>A <see cref="DistortionRecord"/> as the chart reads it: every curve on the record's own frequencies, in
    /// % and dB, with the nulls the analysis kept.</summary>
    public static DistortionDto ToDistortionDto(string measurementId, DistortionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        static List<double?[]> OnGrid(double[] frequencies, double?[] curve)
        {
            int count = Math.Min(curve.Length, frequencies.Length);
            var pairs = new List<double?[]>(count);
            for (int i = 0; i < count; i++)
            {
                pairs.Add([frequencies[i], curve[i] is { } value && double.IsFinite(value) ? value : null]);
            }

            return pairs;
        }

        static DistortionCurveDto ToRatioCurve(double[] frequencies, double?[] ratio)
        {
            int count = Math.Min(ratio.Length, frequencies.Length);
            var percent = new List<double?[]>(count);
            var db = new List<double?[]>(count);
            for (int i = 0; i < count; i++)
            {
                double frequency = frequencies[i];
                if (ratio[i] is { } value && double.IsFinite(value))
                {
                    percent.Add([frequency, value * 100.0]);
                    db.Add([frequency, value > 0.0 ? 20.0 * Math.Log10(value) : null]);
                }
                else
                {
                    percent.Add([frequency, null]);
                    db.Add([frequency, null]);
                }
            }

            return new DistortionCurveDto(percent, db);
        }

        Dictionary<int, DistortionCurveDto> harmonics = [];
        foreach ((int order, double?[] ratio) in record.HarmonicRatio)
        {
            harmonics[order] = ToRatioCurve(record.FrequenciesHz, ratio);
        }

        return new DistortionDto(
            measurementId,
            record.FrequenciesHz,
            OnGrid(record.FrequenciesHz, record.FundamentalDb),
            harmonics,
            ToRatioCurve(record.FrequenciesHz, record.ThdRatio),
            ToRatioCurve(record.FrequenciesHz, record.NoiseFloorRatio),
            [.. record.UnreliableOrders],
            [.. record.Warnings]);
    }


    /// <summary>Every measurement of the session, its curves built with <paramref name="smoothing"/> (1/6 octave by
    /// default).</summary>
    public static Results<JsonHttpResult<IReadOnlyList<MeasurementDisplayDto>>, ProblemHttpResult> GetSessions(
        int? smoothing = null, string? measurementId = null)
    {
        if (!IsAcceptedSmoothing(smoothing))
        {
            return InvalidSmoothing(smoothing);
        }

        int code = smoothing ?? DisplayOptions.DefaultSmoothingCode;
        IReadOnlyList<MeasurementDisplayDto> list = MeasurementSessionStore.GetAll()
            .Where(record => measurementId is null || record.Id == measurementId)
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
            CurveValue.ToPairs(CalibrationApplication.Load(request.CalibrationText).ApplyToMagnitude(curves.Magnitude)),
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
