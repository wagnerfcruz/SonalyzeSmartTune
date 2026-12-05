using System.Numerics;
using Resonalyze.Tuning.Junctions;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// Reads one band's error between a predicted and a measured sum, and the common displacement between them.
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
    /// <paramref name="highHz"/>]: the relative complex error, its magnitude-only counterpart and the best common displacement,
    /// all from one walk over the same bins.
    /// </summary>
    /// <param name="predicted">The sum the applied configuration implies.</param>
    /// <param name="measured">The sum the microphone recorded.</param>
    /// <param name="lowHz">The band's lower edge, in Hz.</param>
    /// <param name="highHz">The band's upper edge, in Hz.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ErrorReading Read(
        PointSpectrum predicted,
        PointSpectrum measured,
        double lowHz,
        double highHz)
    {
        ArgumentNullException.ThrowIfNull(predicted);
        ArgumentNullException.ThrowIfNull(measured);

        int count = Math.Min(predicted.Count, measured.Count);
        double ratioSquared = 0.0;
        double magnitudeSquared = 0.0;
        int bins = 0;
        for (int i = 0; i < count; i++)
        {
            double hz = predicted.FrequenciesHz[i];
            if (hz < lowHz || hz > highHz)
            {
                continue;
            }

            if (!TryPair(predicted, measured, i, out Complex a, out Complex b))
            {
                continue;
            }

            ratioSquared += RelativeRatioSquared(a, b);
            double magnitudeDb = 20.0 * Math.Log10(a.Magnitude / b.Magnitude);
            magnitudeSquared += magnitudeDb * magnitudeDb;
            bins++;
        }

        if (bins < VerificationTolerances.MinimumBins)
        {
            return ErrorReading.Unreadable;
        }

        // The relative ratio is dimensionless; its RMS in decibels is the reading, floored so a perfect match is a number.
        double rms = Math.Sqrt(ratioSquared / bins);
        double error = 20.0 * Math.Log10(Math.Max(rms, Math.Pow(10.0, ErrorReading.FloorDb / 20.0)));
        double magnitudeError = Math.Sqrt(magnitudeSquared / bins);

        double? shift = BestDisplacement(predicted, measured, lowHz, highHz);
        return new ErrorReading(error, magnitudeError, shift, bins);
    }

    /// <summary>
    /// The squared relative complex ratio of one bin: <c>|a − b|² / (|a|·|b|)</c>. Dividing by the geometric mean rather than by
    /// <c>|a|²</c> is what makes the reading symmetric — a measurement twice as loud and one half as loud read the same error,
    /// and neither reads as agreement.
    /// </summary>
    private static double RelativeRatioSquared(Complex a, Complex b)
    {
        Complex difference = a - b;
        double product = a.Magnitude * b.Magnitude;
        return difference.Magnitude * difference.Magnitude / product;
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
        double highHz)
    {
        int count = Math.Min(predicted.Count, measured.Count);
        var indices = new List<int>();
        for (int i = 0; i < count; i++)
        {
            double hz = predicted.FrequenciesHz[i];
            if (hz < lowHz || hz > highHz)
            {
                continue;
            }

            if (TryPair(predicted, measured, i, out _, out _))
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
    /// The squared relative complex ratios one band contributes to an aggregate reading, and how many bins entered them. The
    /// caller sums the squares over the bands and sums of a comparison and takes one root at the end, so a search over many sums
    /// reports one error rather than the average of unrelated ones — and with the same reading the approval uses.
    /// </summary>
    /// <param name="predicted">The predicted sum.</param>
    /// <param name="measured">The measured sum.</param>
    /// <param name="lowHz">The band's lower edge, in Hz.</param>
    /// <param name="highHz">The band's upper edge, in Hz.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static (double SquaredRatio, int Bins) Ratios(
        PointSpectrum predicted,
        PointSpectrum measured,
        double lowHz,
        double highHz)
    {
        ArgumentNullException.ThrowIfNull(predicted);
        ArgumentNullException.ThrowIfNull(measured);

        int count = Math.Min(predicted.Count, measured.Count);
        double squared = 0.0;
        int bins = 0;
        for (int i = 0; i < count; i++)
        {
            double hz = predicted.FrequenciesHz[i];
            if (hz < lowHz || hz > highHz)
            {
                continue;
            }

            if (!TryPair(predicted, measured, i, out Complex a, out Complex b))
            {
                continue;
            }

            squared += RelativeRatioSquared(a, b);
            bins++;
        }

        return (squared, bins);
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
        double highHz)
    {
        ArgumentNullException.ThrowIfNull(predicted);
        ArgumentNullException.ThrowIfNull(measured);

        int count = Math.Min(predicted.Count, measured.Count);
        double squared = 0.0;
        int bins = 0;
        for (int i = 0; i < count; i++)
        {
            double hz = predicted.FrequenciesHz[i];
            if (hz < lowHz || hz > highHz)
            {
                continue;
            }

            if (!TryPair(predicted, measured, i, out Complex a, out Complex b))
            {
                continue;
            }

            double magnitudeDb = 20.0 * Math.Log10(a.Magnitude / b.Magnitude);
            squared += magnitudeDb * magnitudeDb;
            bins++;
        }

        return (squared, bins);
    }

    /// <summary>The error an aggregate of <see cref="Ratios"/> reads, in dB, floored at <see cref="ErrorReading.FloorDb"/>.</summary>
    /// <param name="squaredRatio">The summed squares.</param>
    /// <param name="bins">How many bins they came from.</param>
    public static double ToDb(double squaredRatio, int bins) =>
        bins > 0
            ? 20.0 * Math.Log10(Math.Max(
                Math.Sqrt(squaredRatio / bins), Math.Pow(10.0, ErrorReading.FloorDb / 20.0)))
            : double.NaN;

    private static bool TryPair(
        PointSpectrum predicted, PointSpectrum measured, int index, out Complex a, out Complex b)
    {
        a = Complex.Zero;
        b = Complex.Zero;
        if (predicted.Values[index] is not { } predictedValue || measured.Values[index] is not { } measuredValue)
        {
            return false;
        }

        double magnitudeA = predictedValue.Magnitude;
        double magnitudeB = measuredValue.Magnitude;
        if (!(magnitudeA > 0.0) || !(magnitudeB > 0.0) ||
            !double.IsFinite(magnitudeA) || !double.IsFinite(magnitudeB))
        {
            return false;
        }

        a = predictedValue;
        b = measuredValue;
        return true;
    }
}