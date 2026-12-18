namespace Resonalyze.Tuning.Import.Rew;

/// <summary>A refusal of the REW bridge: a stable code and the reason in Portuguese.</summary>
/// <param name="Code">Stable English code, e.g. <c>REW_UNREACHABLE</c>.</param>
/// <param name="Message">The reason in Portuguese, with the action to take when there is one.</param>
public sealed record RewApiFailure(string Code, string Message);

/// <summary>The outcome of one call to the REW's local API: a value, or the reason there is none.</summary>
/// <typeparam name="T">What the call returns.</typeparam>
/// <param name="Value">The result; null when <paramref name="Failure"/> is not.</param>
/// <param name="Failure">The refusal; null when the call succeeded.</param>
public sealed record RewApiResult<T>(T? Value, RewApiFailure? Failure)
{
    /// <summary>True when the call succeeded.</summary>
    public bool Succeeded => Failure is null;

    /// <summary>The result, or the refusal.</summary>
    /// <exception cref="InvalidOperationException">The call did not succeed.</exception>
    public T ValueOrThrow() =>
        Value ?? throw new InvalidOperationException(Failure?.Message ?? "A chamada ao REW não devolveu valor.");

    public static RewApiResult<T> Ok(T value) => new(value, null);

    public static RewApiResult<T> Fail(string code, string message) => new(default, new RewApiFailure(code, message));

    public static RewApiResult<T> Fail(RewApiFailure failure) => new(default, failure);
}

/// <summary>The codes the REW bridge answers with.</summary>
public static class RewApiCodes
{
    /// <summary>Nothing is listening on the REW's API port: the REW is closed, or its API server is off.</summary>
    public const string Unreachable = "REW_UNREACHABLE";

    /// <summary>The REW accepted the connection and did not answer in time.</summary>
    public const string Timeout = "REW_TIMEOUT";

    /// <summary>The REW answered with an error status.</summary>
    public const string HttpError = "REW_HTTP_ERROR";

    /// <summary>The REW answered with something this adapter cannot read.</summary>
    public const string BadPayload = "REW_BAD_PAYLOAD";

    /// <summary>The measurement's UUID is not open in the REW.</summary>
    public const string NotFound = "REW_MEASUREMENT_NOT_FOUND";

    /// <summary>The measurement is a statistical magnitude (RTA, spectrum, average) and has no impulse response.</summary>
    public const string StatisticalMagnitudeOnly = "REW_STATISTICAL_MAGNITUDE_ONLY";

    /// <summary>The measurement has no impulse response, and the REW did not say why.</summary>
    public const string NoImpulseResponse = "REW_NO_IMPULSE_RESPONSE";

    /// <summary>The measurement's impulse response is a windowed view of it, not the response.</summary>
    public const string WindowApplied = "REW_WINDOW_APPLIED";

    /// <summary>The measurement carries the minimum-phase version, whose excess phase is gone.</summary>
    public const string MinimumPhase = "REW_MINIMUM_PHASE";

    /// <summary>The measurement was not taken against a loopback, so its t = 0 has no absolute meaning.</summary>
    public const string NoLoopback = "REW_NO_LOOPBACK";

    /// <summary>The measurement's sample rate is not a whole number of samples per second.</summary>
    public const string FractionalRate = "REW_FRACTIONAL_RATE";

    /// <summary>The impulse response the REW returned holds no samples.</summary>
    public const string Empty = "REW_EMPTY";

    /// <summary>The REW's API is answering but the endpoint the call needs is not there.</summary>
    public const string Unsupported = "REW_UNSUPPORTED";
}
