namespace Resonalyze.Tuning;

/// <summary>
/// Shared frequency-grid equivalence and validation policy for complex transfer-function operations
/// (division, coherent summation and spectral de-embedding).
/// </summary>
/// <remarks>
/// A loose relative tolerance such as 1e-4 allows a 2 Hz mismatch at 20 kHz, which introduces more than
/// 14° of phase error on a 20 ms arrival. Complex operations therefore allow only floating-point
/// double-precision representation drift and never interpolate implicitly.
/// </remarks>
public static class ComplexGridEquivalence
{
    /// <summary>Relative tolerance for double-precision grids (covers algebraic drift without admitting physical shift).</summary>
    public const double DoubleRelativeTolerance = 1e-9;

    /// <summary>Absolute tolerance floor for double-precision grids, in Hz.</summary>
    public const double DoubleAbsoluteToleranceHz = 1e-9;

    /// <summary>
    /// Validates that every frequency in <paramref name="frequenciesHz"/> is finite and strictly positive,
    /// and (when <paramref name="requireStrictlyAscending"/> is true) strictly increasing.
    /// </summary>
    public static void ValidateGrid(
        IReadOnlyList<double> frequenciesHz,
        string paramName,
        bool requireStrictlyAscending = true)
    {
        ArgumentNullException.ThrowIfNull(frequenciesHz);

        for (int i = 0; i < frequenciesHz.Count; i++)
        {
            double hz = frequenciesHz[i];
            if (!double.IsFinite(hz) || !(hz > 0.0))
            {
                throw new ArgumentException(
                    "A grade de frequências precisa conter apenas números finitos maiores que zero.",
                    paramName);
            }

            if (requireStrictlyAscending && i > 0 && !(hz > frequenciesHz[i - 1]))
            {
                throw new ArgumentException(
                    "A grade de frequências precisa estar em ordem estritamente crescente.",
                    paramName);
            }
        }
    }

    /// <summary>
    /// Returns true when <paramref name="first"/> and <paramref name="second"/> have identical length,
    /// finite positive frequencies at every index, and agree within floating-point representation precision.
    /// </summary>
    public static bool AreEquivalent(
        IReadOnlyList<double> first,
        IReadOnlyList<double> second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        if (first.Count != second.Count)
        {
            return false;
        }

        for (int i = 0; i < first.Count; i++)
        {
            double a = first[i];
            double b = second[i];
            if (!double.IsFinite(a) || !double.IsFinite(b) || !(a > 0.0) || !(b > 0.0))
            {
                return false;
            }

            double tolerance = Math.Max(DoubleAbsoluteToleranceHz, DoubleRelativeTolerance * Math.Max(Math.Abs(a), Math.Abs(b)));
            if (Math.Abs(a - b) > tolerance)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Ensures <paramref name="first"/> and <paramref name="second"/> are equivalent under
    /// <see cref="AreEquivalent"/>, throwing <see cref="ArgumentException"/> with <paramref name="message"/> otherwise.
    /// </summary>
    public static void EnsureEquivalent(
        IReadOnlyList<double> first,
        IReadOnlyList<double> second,
        string paramName,
        string message)
    {
        if (!AreEquivalent(first, second))
        {
            throw new ArgumentException(message, paramName);
        }
    }
}
