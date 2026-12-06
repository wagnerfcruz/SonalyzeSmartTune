namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The error reading of one comparison, over one band.
/// </summary>
/// <remarks>
/// The reading the decision uses is the RMS of the per-bin MAGNITUDE difference in dB —
/// <c>sqrt(mean((20·log10|previsto| − 20·log10|medido|)²))</c> — which is what a user reads as "off by N dB" and is always
/// ≥ 0: a gain of +6 dB on an otherwise identical sum reads 6 dB and is refused. It is taken with no display smoothing, on the
/// verification's own grid.<para>
/// A magnitude-only reading is blind to phase, and two of the mistakes Req. 23.3 exists to catch are invisible to it: a
/// polarity inversion and a common time shift leave every magnitude bit-identical. Those are read from the sums' own
/// displacement (<see cref="ArrivalDifferenceMs"/>) and from the complex search the cause hypotheses run, never smuggled into
/// the dB error — which is why the verdict needs both halves.
/// </remarks>
/// <param name="RmsErrorDb">
/// The RMS of the per-bin magnitude difference, in dB, always ≥ 0; 0 dB for an exact match; NaN when the band carried too few
/// bins.
/// </param>
/// <param name="MagnitudeErrorDb">The same reading; kept as a named alias so the API's own vocabulary stays readable.</param>
/// <param name="ArrivalDifferenceMs">
/// The common time shift that best lines the measurement up with the prediction, in ms, POSITIVE when the prediction arrives
/// after the measurement; null when it could not be read.
/// </param>
/// <param name="Bins">How many bins entered the reading.</param>
public sealed record ErrorReading(
    double RmsErrorDb,
    double MagnitudeErrorDb,
    double? ArrivalDifferenceMs,
    int Bins)
{
    /// <summary>A reading with no usable bin: nothing was compared.</summary>
    public static ErrorReading Unreadable { get; } = new(double.NaN, double.NaN, null, 0);

    /// <summary>True when the band carried too few bins to compare.</summary>
    public bool IsUnreadable => double.IsNaN(RmsErrorDb);

    /// <summary>
    /// True when the sums are displaced by more than the profile's delay tolerance: the physical evidence of the
    /// different-round hypothesis.
    /// </summary>
    public bool ArrivalDisplaced =>
        ArrivalDifferenceMs is { } shift && Math.Abs(shift) > VerificationTolerances.ArrivalToleranceMs;

    /// <summary>
    /// True when the comparison passes (Req. 23.2, 25.2): the sum difference stays at 1 dB or under AND the sums are not
    /// displaced by more than the profile's delay tolerance. Both halves are needed. A common time shift leaves every magnitude
    /// unchanged, so the difference reads near the floor while the sums are a whole millisecond apart — the very mismatch the
    /// verification exists to catch, and one that would pass a magnitude-only bar.
    /// </summary>
    public bool Approved => !IsUnreadable && RmsErrorDb <= VerificationTolerances.ApprovalDb && !ArrivalDisplaced;
}