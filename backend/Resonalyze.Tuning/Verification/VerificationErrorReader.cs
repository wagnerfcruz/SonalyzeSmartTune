using System.Numerics;
using Resonalyze.Tuning.Junctions;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// Reads one band's error between a predicted and a measured sum — the RMS magnitude difference —
/// and the common displacement between them.
/// </summary>
/// <remarks>
/// The grid is the verification's shared grid, so both spectra arrive on the same frequencies and the walk never interpolates
/// beyond what <see cref="TransferReader"/> already did. A bin either side cannot read is skipped; a band left with fewer than
/// <see cref="VerificationTolerances.MinimumBins"/> such bins is unreadable rather than 0 dB. The reading is a function of the
/// two spectra alone — no session state, no clock — so two identical inputs always read the same error (Req. 25.4).
/// </remarks>
public static class VerificationErrorReader
{
    /// <summary>The step the displacement search walks, in ms: a fifth of the arrival tolerance, so a shift of the
    /// tolerance's own size is caught within a few steps of it.</summary>
    public const double ShiftStepMs = 0.02;

    /// <summary>
    /// How far the search looks on each side of zero, in ms. A round's loopback latency differs by a few milliseconds at most,
    /// so the search covers that whole range; the step keeps the walk small enough to stay cheap while still landing on a
    /// shift the property can check exactly.
    /// </summary>
    public const double ShiftRangeMs = 2.0;

    /// <summary>
    /// Reads <paramref name="predicted"/> against <paramref name="measured"/> over [<paramref name="lowHz"/>,
    /// <paramref name="highHz"/>]: the RMS of the per-bin magnitude difference in dB and the best common displacement, both
    /// from one walk over the same bins.
    /// </summary>
    /// <param name="predicted">The sum the applied configuration implies.</param>
    /// <param name="measured">The sum the microphone recorded.</param>
    /// <param name="lowHz">The band's lower edge, in Hz.</param>
    /// <param name="highHz">The band's upper edge, in Hz.</param>
    /// <param name="frameworkDb">The bar of <see cref="VerificationInputs.FrameworkDb"/>: a bin whose measured level sits
    /// this far below the PREDICTION'S PEAK in the band has no level to compare, and the band is reported as unavailable
    /// rather than as a 0 dB error. The default keeps the reader exercisable without building the whole inputs.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ErrorReading Read(
        PointSpectrum predicted,
        PointSpectrum measured,
        double lowHz,
        double highHz,
        double frameworkDb = FrameworkFloorDb)
    {
        ArgumentNullException.ThrowIfNull(predicted);
        ArgumentNullException.ThrowIfNull(measured);

        (double squaredDb, int bins) = MagnitudeRatios(predicted, measured, lowHz, highHz, frameworkDb);
        if (bins < VerificationTolerances.MinimumBins)
        {
            return ErrorReading.Unreadable;
        }

        // The reading is the RMS of the per-bin magnitude difference in dB — the number the user reads as "off by N dB", and
        // the one the approval compares with its bar (Req. 23.1, 23.2). It is never negative: it is a root of squares.
        double error = ToDb(squaredDb, bins);

        double? shift = BestDisplacement(predicted, measured, lowHz, highHz, frameworkDb);
        return new ErrorReading(error, error, shift, bins);
    }

    /// <summary>
    /// The level, in dB, below which a bin carries no level to compare: the PREDICTION'S PEAK in the band less
    /// <paramref name="frameworkDb"/>. Every reading of the band — the magnitude RMS, the displacement search and the
    /// complex ratios — must use this same floor, or the three disagree about which bins the band is made of: an absolute
    /// floor lets a −200 dB noise bin enter the complex readings, and a floor above a legitimately quiet band's peak throws
    /// away every bin of it.
    /// </summary>
    /// <param name="predicted">The predicted sum, whose peak in the band sets the reference.</param>
    /// <param name="lowHz">The band's lower edge, in Hz.</param>
    /// <param name="highHz">The band's upper edge, in Hz.</param>
    /// <param name="frameworkDb">How far below the predicted peak a bin stops carrying a level.</param>
    /// <exception cref="ArgumentNullException"><paramref name="predicted"/> is null.</exception>
    public static double FloorDb(PointSpectrum predicted, double lowHz, double highHz, double frameworkDb)
    {
        ArgumentNullException.ThrowIfNull(predicted);

        double peakDb = double.NegativeInfinity;
        for (int i = 0; i < predicted.Count; i++)
        {
            double hz = predicted.FrequenciesHz[i];
            if (hz < lowHz || hz > highHz || predicted.Values[i] is not { } value)
            {
                continue;
            }

            double db = 20.0 * Math.Log10(value.Magnitude);
            if (db > peakDb)
            {
                peakDb = db;
            }
        }

        return double.IsFinite(peakDb) ? peakDb + frameworkDb : frameworkDb;
    }

    /// <summary>
    /// The common displacement, in ms, that best lines the measurement up with the prediction — the one that minimises the RMS
    /// of the relative complex difference after the measurement is delayed by it. Positive when the prediction arrives after the
    /// measurement. A difference that is not a shift (a gain typed wrong) cannot be improved by one, so the search stays at
    /// zero; a shift found here is the only evidence a different round leaves, because the magnitudes cannot carry it.
    /// </summary>
    private static double? BestDisplacement(
        PointSpectrum predicted,
        PointSpectrum measured,
        double lowHz,
        double highHz,
        double frameworkDb)
    {
        int count = Math.Min(predicted.Count, measured.Count);
        double floorDb = FloorDb(predicted, lowHz, highHz, frameworkDb);
        var indices = new List<int>();
        for (int i = 0; i < count; i++)
        {
            double hz = predicted.FrequenciesHz[i];
            if (hz < lowHz || hz > highHz)
            {
                continue;
            }

            if (TryPair(predicted, measured, i, floorDb, out _, out _))
            {
                indices.Add(i);
            }
        }

        if (indices.Count < VerificationTolerances.MinimumBins)
        {
            return null;
        }

        double before = ErrorEnergy(predicted, measured, indices, shiftMs: 0.0);
        if (!(before > 0.0))
        {
            return 0.0;
        }

        int steps = (int)Math.Floor(ShiftRangeMs / ShiftStepMs);
        double bestShift = 0.0;
        double bestError = before;
        for (int step = -steps; step <= steps; step++)
        {
            double shiftMs = step * ShiftStepMs;
            double error = ErrorEnergy(predicted, measured, indices, shiftMs);
            if (error < bestError - 1e-15)
            {
                bestError = error;
                bestShift = shiftMs;
            }
        }

        // A shift the search did not move away from zero is reported as zero: the hypothesis it feeds is "another round", not "a
        // fraction of a step".
        return Math.Abs(bestShift) < ShiftStepMs / 2.0 ? 0.0 : bestShift;
    }

    /// <summary>The energy of the relative complex difference over the read bins, with the measurement delayed by
    /// <paramref name="shiftMs"/>.</summary>
    private static double ErrorEnergy(
        PointSpectrum predicted,
        PointSpectrum measured,
        IReadOnlyList<int> indices,
        double shiftMs)
    {
        double energy = 0.0;
        foreach (int i in indices)
        {
            if (predicted.Values[i] is not { } a || measured.Values[i] is not { } b)
            {
                continue;
            }

            double hz = predicted.FrequenciesHz[i];
            Complex shifted = b * Complex.FromPolarCoordinates(1.0, Math.Tau * hz * shiftMs / 1000.0);
            energy += RelativeRatioSquared(a, shifted);
        }

        return energy;
    }

    /// <summary>
    /// The squared relative complex ratios one band contributes, and how many bins entered them. Used ONLY to identify which
    /// channel a cause belongs to: two polarity inversions — one of the sub, one of the midbass — leave the SAME magnitudes,
    /// so |a|·|b| cannot tell them apart, while the complex sums differ exactly by the channel that was inverted. It never
    /// decides the verdict; the magnitude reading does (Req. 23.2).
    /// </summary>
    /// <param name="predicted">The predicted sum.</param>
    /// <param name="measured">The measured sum.</param>
    /// <param name="lowHz">The band's lower edge, in Hz.</param>
    /// <param name="highHz">The band's upper edge, in Hz.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static (double SquaredRatio, int Bins) ComplexRatios(
        PointSpectrum predicted,
        PointSpectrum measured,
        double lowHz,
        double highHz,
        double frameworkDb = FrameworkFloorDb)
    {
        ArgumentNullException.ThrowIfNull(predicted);
        ArgumentNullException.ThrowIfNull(measured);

        int count = Math.Min(predicted.Count, measured.Count);
        double floorDb = FloorDb(predicted, lowHz, highHz, frameworkDb);
        double squared = 0.0;
        int bins = 0;
        for (int i = 0; i < count; i++)
        {
            double hz = predicted.FrequenciesHz[i];
            if (hz < lowHz || hz > highHz)
            {
                continue;
            }

            if (!TryPair(predicted, measured, i, floorDb, out Complex a, out Complex b))
            {
                continue;
            }

            squared += RelativeRatioSquared(a, b);
            bins++;
        }

        return (squared, bins);
    }

    /// <summary>
    /// The squared relative complex ratio of one bin: <c>|a − b|² / (|a|·|b|)</c>. Used ONLY by the displacement search, which
    /// is inherently complex — a shift leaves every magnitude identical — and never by the dB reading the verdict decides on.
    /// </summary>
    private static double RelativeRatioSquared(Complex a, Complex b)
    {
        Complex difference = a - b;
        double product = a.Magnitude * b.Magnitude;
        return difference.Magnitude * difference.Magnitude / product;
    }

    /// <summary>
    /// The squared per-bin MAGNITUDE ratios one band contributes, and how many bins entered them — the reading that says
    /// whether the sums carry the same levels, as opposed to the same phase.
    /// </summary>
    /// <param name="predicted">The predicted sum.</param>
    /// <param name="measured">The measured sum.</param>
    /// <param name="lowHz">The band's lower edge, in Hz.</param>
    /// <param name="highHz">The band's upper edge, in Hz.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static (double SquaredDb, int Bins) MagnitudeRatios(
        PointSpectrum predicted,
        PointSpectrum measured,
        double lowHz,
        double highHz,
        double frameworkDb = FrameworkFloorDb)
    {
        ArgumentNullException.ThrowIfNull(predicted);
        ArgumentNullException.ThrowIfNull(measured);

        // The bar is RELATIVE TO THE PREDICTED PEAK in the band: the prediction is the reference the measured sum is compared
        // with, so "this far below the prediction's peak" is the level the band was predicted to carry. A fixed absolute floor
        // would let a quiet-but-honest band read against a prediction that never promised that level, and a band the prediction
        // itself has nothing in is not a band the comparison can lose.
        double floorDb = FloorDb(predicted, lowHz, highHz, frameworkDb);
        double squared = 0.0;
        int bins = 0;
        int count = Math.Min(predicted.Count, measured.Count);
        for (int i = 0; i < count; i++)
        {
            double hz = predicted.FrequenciesHz[i];
            if (hz < lowHz || hz > highHz)
            {
                continue;
            }

            if (!TryPair(predicted, measured, i, floorDb, out Complex a, out Complex b))
            {
                continue;
            }

            double magnitudeDb = 20.0 * Math.Log10(a.Magnitude / b.Magnitude);
            squared += magnitudeDb * magnitudeDb;
            bins++;
        }

        return (squared, bins);
    }

    /// <summary>
    /// The RMS, in dB, of a summed set of per-bin magnitude differences: the mean square per bin, rooted — never the raw sum,
    /// whose size would depend on how many bins entered it. NaN when no bin did.
    /// </summary>
    /// <param name="squaredDb">The summed squares of the per-bin magnitude differences, in dB².</param>
    /// <param name="bins">How many bins they came from.</param>
    public static double ToDb(double squaredDb, int bins) =>
        bins > 0 && double.IsFinite(squaredDb) ? Math.Sqrt(squaredDb / bins) : double.NaN;

    private static bool TryPair(
        PointSpectrum predicted, PointSpectrum measured, int index, double floorDb, out Complex a, out Complex b)
    {
        a = Complex.Zero;
        b = Complex.Zero;
        if (predicted.Values[index] is not { } predictedValue || measured.Values[index] is not { } measuredValue)
        {
            return false;
        }

        double magnitudeA = predictedValue.Magnitude;
        double magnitudeB = measuredValue.Magnitude;
        if (!IsReadable(magnitudeA, floorDb) || !IsReadable(magnitudeB, floorDb))
        {
            return false;
        }

        a = predictedValue;
        b = measuredValue;
        return true;
    }

    /// <summary>The framework's own floor, in dB: a bin this far down carries no level to compare (Req. 23.1). It is the default
    /// of <see cref="VerificationInputs.FrameworkDb"/> (−120 dB), kept here so the reader can be exercised without building
    /// the whole inputs.</summary>
    public const double FrameworkFloorDb = -120.0;

    // A magnitude the reading may use: positive, finite, and at or above the band's own floor. A bin below the floor is
    // noise, not signal, and comparing it with its partner divides two numbers that are both noise — the earlier "any
    // magnitude above zero" test let a −200 dB bin enter and report a 0 dB "match" of two absences.
    private static bool IsReadable(double magnitude, double floorDb) =>
        magnitude > 0.0 && double.IsFinite(magnitude) &&
        20.0 * Math.Log10(magnitude) >= floorDb;
}