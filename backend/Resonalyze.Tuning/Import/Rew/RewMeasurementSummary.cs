namespace Resonalyze.Tuning.Import.Rew;

/// <summary>What a measurement in the REW can answer, read from what it is rather than from a version number.</summary>
/// <remarks>
/// REW reports a measurement's kind in its summary (<c>measurementType</c> and <c>timingReference</c> in the versions
/// known today), but the field names have moved between releases. The adapter therefore reads the summary by meaning:
/// whatever field says the measurement is a sweep or an impulse response means it has an impulse response, and whatever
/// says it is an RTA, a spectrum or a statistical average means it does not. A summary that says neither is
/// <see cref="Unknown"/> and the caller must probe the measurement's impulse response before using it as one — never
/// assume.
/// </remarks>
public enum RewMeasurementKind
{
    /// <summary>The summary did not say, or said something this adapter does not know.</summary>
    Unknown = 0,

    /// <summary>A sweep or an impulse response: it has an impulse response, a phase and an arrival time.</summary>
    ImpulseResponse = 1,

    /// <summary>An RTA, spectrum or statistical average: a magnitude, no impulse response, no phase, no arrival.</summary>
    StatisticalMagnitude = 2
}

/// <summary>One measurement open in the REW, as its summary reports it.</summary>
/// <param name="Uuid">The measurement's UUID: the identity that survives reordering and reloading. Never the index.</param>
/// <param name="Index">The measurement's index in the REW's list, 1-based; only for display, since it changes.</param>
/// <param name="Name">The measurement's title, as the user named it.</param>
/// <param name="Notes">The measurement's notes; null when it has none.</param>
/// <param name="Kind">What the measurement can answer.</param>
/// <param name="SampleRateHz">The rate the measurement was captured at, in Hz; null when the summary omits it.</param>
/// <param name="StartFrequencyHz">The bottom of the measured band, in Hz; null when the summary omits it.</param>
/// <param name="EndFrequencyHz">The top of the measured band, in Hz; null when the summary omits it.</param>
/// <param name="TimingReference">The timing reference the measurement used, verbatim; null when it used none or the
/// summary omits it.</param>
/// <param name="LoopbackDelaySeconds">The loopback delay / t=0 offset the summary reports, in seconds; null when the
/// summary omits it.</param>
/// <param name="SignalToNoiseDb">The measurement's signal-to-noise ratio, in dB; null when the summary omits it.</param>
/// <param name="CreatedUtc">When the measurement was taken, in UTC; null when the summary omits or misstates it.</param>
/// <param name="GroupId">The group the measurement belongs to, by UUID; null when it is in none.</param>
/// <param name="GroupName">The group's name; null when it is in none.</param>
/// <param name="RawKind">The summary's own word for the measurement's type, verbatim; null when it states none. Kept so a
/// refusal can quote the REW instead of paraphrasing it.</param>
public sealed record RewMeasurementSummary(
    string Uuid,
    int? Index,
    string? Name,
    string? Notes,
    RewMeasurementKind Kind,
    int? SampleRateHz,
    double? StartFrequencyHz,
    double? EndFrequencyHz,
    string? TimingReference,
    double? LoopbackDelaySeconds,
    double? SignalToNoiseDb,
    DateTimeOffset? CreatedUtc,
    string? GroupId,
    string? GroupName,
    string? RawKind)
{
    /// <summary>True when this measurement can feed anything that needs a complex response.</summary>
    public bool HasImpulseResponse => Kind == RewMeasurementKind.ImpulseResponse;

    /// <summary>True when the measurement is a statistical magnitude and nothing else (the T21 rule).</summary>
    public bool IsStatisticalMagnitudeOnly => Kind == RewMeasurementKind.StatisticalMagnitude;
}
