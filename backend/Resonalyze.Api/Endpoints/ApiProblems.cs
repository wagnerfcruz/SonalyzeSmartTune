using Microsoft.AspNetCore.Http.HttpResults;

namespace Resonalyze.Api.Endpoints;

/// <summary>Error responses of the endpoint modules: problem details with a stable English code under
/// <see cref="CodeKey"/> and the reason in Portuguese under <see cref="MessageKey"/>, repeated as the detail.</summary>
public static class ApiProblems
{
    /// <summary>Extension member with the stable code, e.g. <c>PROFILE_NOT_FOUND</c>.</summary>
    public const string CodeKey = "codigo";

    /// <summary>Extension member with the reason in Portuguese.</summary>
    public const string MessageKey = "mensagem";

    /// <param name="statusCode">HTTP status, e.g. <see cref="StatusCodes.Status404NotFound"/>.</param>
    /// <param name="title">Short summary in Portuguese.</param>
    /// <param name="code">Stable English code for tests and the CLI.</param>
    /// <param name="message">The reason in Portuguese, with the action to take when there is one.</param>
    public static ProblemHttpResult Create(int statusCode, string title, string code, string message) =>
        TypedResults.Problem(
            detail: message,
            statusCode: statusCode,
            title: title,
            extensions: new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [CodeKey] = code,
                [MessageKey] = message
            });

    /// <summary>
    /// The problem a refused capture answers with: the status, the stable code and the reason the service already carries.
    /// Every endpoint that runs a capture maps it through here, so the busy refusal, an invalid channel and a hardware
    /// failure read the same on <c>/api/measure</c> and on <c>/api/fingerprint/measure</c> instead of one of them guessing
    /// from an exception message the audio layer no longer throws.
    /// </summary>
    /// <param name="refusal">The refusal the capture service raised.</param>
    /// <exception cref="ArgumentNullException"><paramref name="refusal"/> is null.</exception>
    public static ProblemHttpResult FromCapture(Services.CaptureException refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        return Create(refusal.StatusCode, refusal.Title, refusal.Code, refusal.Message);
    }
}
