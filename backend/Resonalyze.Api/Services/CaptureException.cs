using Microsoft.AspNetCore.Http;

namespace Resonalyze.Api.Services;

/// <summary>
/// A capture the service refuses before it touches the hardware: the reason is already in Portuguese and already carries a
/// stable code, so the endpoint maps it onto problem details instead of guessing from an <see cref="Exception.Message"/>.
/// </summary>
/// <remarks>
/// The old route caught <c>Exception</c> and answered whatever message the audio layer had thrown, which meant a device
/// with no microphone reported itself as a bare English string with HTTP 500 and no code to branch on. Refusing the request
/// here, before the sweep, is also what keeps a bad channel number from opening a stream at all.
/// </remarks>
public sealed class CaptureException(
    string code,
    string title,
    string message,
    int statusCode = StatusCodes.Status400BadRequest) : Exception(message)
{
    /// <summary>A device or channel the request named does not exist, or a wizard destination that does not match.</summary>
    public const string InvalidInputCode = "CAPTURE_INVALID_INPUT";

    /// <summary>The busy refusal of Req. 8.1: one capture runs at a time.</summary>
    public const string BusyCode = "CAPTURE_BUSY";

    /// <summary>The hardware failed, timed out or was cancelled partway through the sweep.</summary>
    public const string HardwareCode = "CAPTURE_HARDWARE_FAILURE";

    /// <summary>The stable English code, e.g. <see cref="InvalidInputCode"/>.</summary>
    public string Code { get; } = code;

    /// <summary>Short summary in Portuguese, shown as the problem's title.</summary>
    public string Title { get; } = title;

    /// <summary>The HTTP status this refusal answers with.</summary>
    public int StatusCode { get; } = statusCode;

    /// <summary>A refusal about the request itself: a device, a channel or a destination that cannot be served.</summary>
    public static CaptureException Invalid(string message, string title = "Requisição inválida") =>
        new(InvalidInputCode, title, message);

    /// <summary>A refusal because another capture holds the device (Req. 8.1).</summary>
    public static CaptureException Busy() => new(
        BusyCode,
        "Captura em andamento",
        "Já existe uma captura em andamento. Aguarde o sweep terminar antes de medir outro canal.",
        StatusCodes.Status409Conflict);

    /// <summary>A refusal the hardware caused, with the reason in Portuguese.</summary>
    public static CaptureException Hardware(string message, string title = "Falha na captura de áudio") =>
        new(HardwareCode, title, message, StatusCodes.Status502BadGateway);
}
