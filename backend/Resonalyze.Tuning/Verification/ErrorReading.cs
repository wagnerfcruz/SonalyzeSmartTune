namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The error reading of one comparison, over one band.
/// </summary>
/// <remarks>
/// The decision reads the two sums as COMPLEX responses, never their magnitudes alone. Per bin it forms the relative complex
/// ratio <c>r = |previsto − medido| / √(|previsto|·|medido|)</c> and takes <c>20·log10</c> of its RMS over the band. Two
/// properties are why this is the reading and not a magnitude-only one:<para>
/// • <b>It is symmetric.</b> Normalising by the geometric mean makes a measurement 20 dB below the prediction read a large
/// error, where a difference taken relative to the prediction alone would read about 0 dB. The denominator can never be
/// dominated by the louder side, so neither a missing level nor a doubled one reads as agreement.</para>
///<para>
/// • <b>It sees phase.</b> A polarity inversion multiplies one channel by −1 and leaves every magnitude bit-identical; a common
/// time shift moves the sum in time and leaves |Σ H·e^(−jωΔ)| = |Σ H| bit-identical. Both are invisible to a magnitude-only
/// comparison and both are exactly the mistakes Req. 23.3 exists to catch, together with the level ones.</para>
/// <see cref="MagnitudeErrorDb"/> is reported beside it because that is the number a user reads as "off by N dB", and it never
/// decides.
/// </remarks>
/// <param name="RmsErrorDb">
/// 20·log10 of the RMS relative complex ratio, in dB; <see cref="FloorDb"/> for an exact match, NaN when the band carried too
/// few bins.
/// </param>
/// <param name="MagnitudeErrorDb">The RMS of the per-bin magnitude ratio in dB; NaN when unreadable.</param>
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
    /// <summary>The floor a perfect match reads at, in dB: an exact difference has no energy, and −∞ is not a number to
    /// compare.</summary>
    public const double FloorDb = -120.0;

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