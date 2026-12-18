namespace Resonalyze.Dsp;

/// <summary>
/// A REW impulse response already read out of whatever carried it — the "Impulse response as text" export of the T7 or the
/// live local API of the T24 — in the terms the import needs: samples, the time base that places them, the peak and the band
/// the sweep covered.
/// <para>The time base is the whole point. REW anchors a loopback-referenced buffer on the microphone peak, so
/// <see cref="StartTimeSeconds"/> is negative and <see cref="TimeZeroIndex"/> recovers the arrival; without a loopback
/// reference that instant carries no absolute meaning and the import must refuse it.</para>
/// </summary>
/// <param name="Samples">The impulse response, as fractions of full scale, in REW's own order (sample 0 first).</param>
/// <param name="SampleRateHz">The rate the response was captured at, in Hz.</param>
/// <param name="StartTimeSeconds">The time of sample 0, in seconds; negative for a loopback measurement.</param>
/// <param name="PeakIndex">The sample the response peaks at, as the carrier states it or as the samples show it.</param>
/// <param name="LowFrequencyHz">The bottom of the swept band, in Hz; null when the carrier does not state it.</param>
/// <param name="HighFrequencyHz">The top of the swept band, in Hz; null when the carrier does not state it.</param>
/// <param name="MeasurementName">The measurement's name, as the carrier states it; null when it states none.</param>
/// <param name="IsLoopbackReferenced">Whether the measurement used a loopback as its timing reference.</param>
/// <param name="IsWindowed">Whether the carrier applied an IR window, which makes this a view of the response, not the
/// response.</param>
/// <param name="IsMinimumPhase">Whether the carrier holds the minimum-phase version, whose excess phase — the arrival time
/// and everything derived from it — is gone.</param>
/// <param name="TimingReference">The timing reference as the carrier describes it, verbatim; null when it describes
/// none.</param>
public sealed class RewImpulseResponseData(
    double[] samples,
    int sampleRateHz,
    double startTimeSeconds,
    int peakIndex,
    double? lowFrequencyHz,
    double? highFrequencyHz,
    string? measurementName,
    bool isLoopbackReferenced,
    bool isWindowed,
    bool isMinimumPhase,
    string? timingReference)
{
    /// <summary>The impulse response, as fractions of full scale.</summary>
    public double[] Samples { get; } = samples ?? throw new ArgumentNullException(nameof(samples));

    /// <summary>The rate the response was captured at, in Hz.</summary>
    public int SampleRateHz { get; } = sampleRateHz;

    /// <summary>The time of sample 0, in seconds.</summary>
    public double StartTimeSeconds { get; } = startTimeSeconds;

    /// <summary>The sample the response peaks at.</summary>
    public int PeakIndex { get; } = peakIndex;

    /// <summary>The bottom of the swept band, in Hz; null when the carrier does not state it.</summary>
    public double? LowFrequencyHz { get; } = lowFrequencyHz;

    /// <summary>The top of the swept band, in Hz; null when the carrier does not state it.</summary>
    public double? HighFrequencyHz { get; } = highFrequencyHz;

    /// <summary>The measurement's name; null when the carrier states none.</summary>
    public string? MeasurementName { get; } = measurementName;

    /// <summary>Whether the measurement used a loopback as its timing reference.</summary>
    public bool IsLoopbackReferenced { get; } = isLoopbackReferenced;

    /// <summary>Whether an IR window was applied, which makes this a view of the response rather than the response.</summary>
    public bool IsWindowed { get; } = isWindowed;

    /// <summary>Whether this is the minimum-phase version, whose excess phase is gone.</summary>
    public bool IsMinimumPhase { get; } = isMinimumPhase;

    /// <summary>The timing reference as the carrier describes it, verbatim; null when it describes none.</summary>
    public string? TimingReference { get; } = timingReference;

    /// <summary>Loopback arrival (t = 0) in samples; fractional in general.</summary>
    public double TimeZeroIndex => -StartTimeSeconds * SampleRateHz;

    /// <summary>Peak minus reference before any timing offset; a negative value implies a REW timing offset larger than the
    /// arrival.</summary>
    public double ImpliedArrivalSamples => PeakIndex - TimeZeroIndex;

    /// <summary>The index the buffer is advanced by for a REW timing offset (seconds, REW's sign).</summary>
    public double ReferenceIndexWithOffset(double timingOffsetSeconds) =>
        TimeZeroIndex - (timingOffsetSeconds * SampleRateHz);

    /// <summary>The arrival in samples once the timing offset is taken back out.</summary>
    public double ArrivalSamplesWithOffset(double timingOffsetSeconds) =>
        PeakIndex - ReferenceIndexWithOffset(timingOffsetSeconds);

    /// <summary>Re-referenced so sample 0 is the loopback arrival; REW's pre-roll wraps to the tail.</summary>
    public double[] ToLoopbackReferencedImpulseResponse() => ToLoopbackReferencedImpulseResponse(0);

    /// <summary>Same, with a REW timing offset (seconds, REW's sign) taken back out: subtracted from the reference index, so
    /// the arrival moves later; samples untouched.</summary>
    public double[] ToLoopbackReferencedImpulseResponse(double timingOffsetSeconds) =>
        FractionalSampleShift.AdvanceCircular(Samples, ReferenceIndexWithOffset(timingOffsetSeconds));
}
