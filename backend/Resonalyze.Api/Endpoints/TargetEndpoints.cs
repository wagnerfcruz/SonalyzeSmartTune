using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Api.Endpoints;

/// <summary>Request body of <c>POST /api/target/import</c> (Req. 18.1): a REW frequency-response text file and, when the
/// user gives one, the target's name; without it the file's own measurement name is used.</summary>
public sealed record TargetImportRequest(string? Text, string? Name = null);

/// <summary>Request body of <c>POST /api/target/parametric</c> (Req. 18.3): the bass boost in dB, the tilt in dB per
/// decade, the boost's corner (100 Hz when omitted) and an optional name.</summary>
public sealed record TargetParametricRequest(
    double? LfBoostDb, double? TiltDbPerDecade, double? LfCornerHz = null, string? Name = null);

/// <summary>A target curve as the API shows it: what the project stores, the band it covers, and the curve on the
/// Grade_Log, null outside that band.</summary>
public sealed record TargetCurveDto(
    TargetSpec Spec, double CoverageLowHz, double CoverageHighHz, IReadOnlyList<CurveValue> Curve);

/// <summary>
/// The target-curve routes of the level stage (Req. 18.1–18.3, 18.10): import a REW file or compose the parametric target,
/// either of which becomes the session's target, and export the session's target as a REW file. Every curve goes through
/// <see cref="TargetCurve"/>, so it is validated, resampled and anchored at 0 dB at 1 kHz the same way everywhere. The
/// handlers are static so a test calls them without a server; a refusal is a 400 problem with the target's own code and
/// the reason in Portuguese, and it leaves the session's target as it was.
/// </summary>
public static class TargetEndpoints
{
    /// <summary>Problem code of a request without the fields the route needs.</summary>
    public const string InvalidRequestCode = "TARGET_INVALID_REQUEST";

    /// <summary>Problem code of an export when the session has no target.</summary>
    public const string NoTargetCode = "TARGET_NONE";

    /// <summary>Maps the target routes.</summary>
    public static IEndpointRouteBuilder MapTargetEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/target/import", (TargetImportRequest? request, WizardSessionState state) => Import(request, state));
        endpoints.MapPost(
            "/api/target/parametric", (TargetParametricRequest? request, WizardSessionState state) => Parametric(request, state));
        endpoints.MapGet("/api/target/export", (WizardSessionState state) => Export(state));
        return endpoints;
    }

    /// <summary>Reads a REW frequency-response file and makes it the session's target (Req. 18.1, 18.2).</summary>
    public static Results<JsonHttpResult<TargetCurveDto>, ProblemHttpResult> Import(
        TargetImportRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (request?.Text is not { } text)
        {
            return Invalid("Envie o texto do arquivo de resposta em frequência do REW (.txt) da curva-alvo.");
        }

        return Adopt(TargetCurve.FromRewText(text, request.Name), state);
    }

    /// <summary>Composes the parametric target and makes it the session's target (Req. 18.3).</summary>
    public static Results<JsonHttpResult<TargetCurveDto>, ProblemHttpResult> Parametric(
        TargetParametricRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (request?.LfBoostDb is not { } boost || request.TiltDbPerDecade is not { } tilt)
        {
            return Invalid("Informe o reforço de graves, em dB, e a inclinação, em dB por década, da curva-alvo paramétrica.");
        }

        return Adopt(
            TargetCurve.CreateParametric(boost, tilt, request.LfCornerHz ?? TargetCurve.DefaultLfCornerHz, request.Name), state);
    }

    /// <summary>The session's target as a REW frequency-response text file (Req. 18.10), named after the target.</summary>
    public static Results<FileContentHttpResult, ProblemHttpResult> Export(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.GetSnapshot().Target is not { } spec)
        {
            return ApiProblems.Create(
                StatusCodes.Status404NotFound, "Sem curva-alvo", NoTargetCode,
                "O projeto ainda não tem curva-alvo: importe um arquivo do REW ou crie a curva paramétrica.");
        }

        TargetCurveResult read = TargetCurve.FromSpec(spec);
        if (read.Curve is not { } curve)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Curva-alvo inválida", read.Code ?? TargetCurveCodes.Unreadable,
                read.Message ?? "A curva-alvo do projeto não pôde ser lida.");
        }

        return TypedResults.File(Encoding.UTF8.GetBytes(curve.ToRewText()), "text/plain; charset=utf-8", FileName(curve.Name));
    }

    /// <summary>The curve as the API shows it, with <paramref name="spec"/> as what the project stores (the curve's own
    /// spec when null).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="curve"/> is null.</exception>
    public static TargetCurveDto ToDto(TargetCurve curve, TargetSpec? spec = null)
    {
        ArgumentNullException.ThrowIfNull(curve);
        return new TargetCurveDto(spec ?? curve.ToSpec(), curve.CoverageLowHz, curve.CoverageHighHz, curve.OnLogGrid());
    }

    /// <summary>A file name any system accepts: the target's name without path separators, reserved or control
    /// characters, with ".txt" once at the end; "curva-alvo.txt" when nothing is left.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    public static string FileName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var builder = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            builder.Append(char.IsControl(c) || "\\/:*?\"<>|".Contains(c) ? '_' : c);
        }

        string clean = builder.ToString().Trim().TrimEnd('.');
        if (clean.Length == 0)
        {
            clean = "curva-alvo";
        }

        return clean.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? clean : clean + ".txt";
    }

    private static Results<JsonHttpResult<TargetCurveDto>, ProblemHttpResult> Adopt(
        TargetCurveResult result, WizardSessionState state)
    {
        if (result.Curve is not { } curve)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Curva-alvo recusada", result.Code ?? TargetCurveCodes.Unreadable,
                result.Message ?? "A curva-alvo não pôde ser lida.");
        }

        TargetSpec spec = curve.ToSpec();
        state.SetTarget(spec);
        return TypedResults.Json(ToDto(curve, spec), ProjectEndpoints.JsonOptions);
    }

    private static ProblemHttpResult Invalid(string message) =>
        ApiProblems.Create(StatusCodes.Status400BadRequest, "Pedido inválido", InvalidRequestCode, message);
}
