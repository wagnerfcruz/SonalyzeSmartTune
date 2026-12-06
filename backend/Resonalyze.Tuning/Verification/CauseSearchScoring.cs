using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The scoring half of <see cref="CauseSearch"/>: one number per candidate change, over every failing sum, in the linear
/// energy domain — the only domain in which "how much of the error this removes" means anything — and the total order the
/// report is published in.
/// </summary>
public static partial class CauseSearch
{
    // ---------------------------------------------------------------------------------------------------------------
    // Aggregation: one number per candidate change, over every failing sum.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// One candidate change's readings over every failing sum: the summed squares of the per-bin MAGNITUDE differences (dB²,
    /// the verdict's own scale) and of the per-bin complex differences, with the bins that entered both. Two squares, because
    /// the two answer different questions: the magnitude one is the number the verdict reads, while the complex one tells apart
    /// hypotheses the magnitudes cannot — inverting the sub and inverting the midbass leave |sum| bit-identical (the two sums are
    /// each other's negation), and only the complex sum knows which channel moved.
    /// </summary>
    private readonly record struct Score(double SquaredDb, double SquaredRatio, int Bins)
    {
        /// <summary>What an unreadable candidate reads: no bin in common, so it can neither win nor explain.</summary>
        public static Score Empty { get; } = new(double.NaN, double.NaN, 0);

        /// <summary>The RMS magnitude error in dB, on the same scale as <see cref="SumBand.RmsErrorDb"/>.</summary>
        public double Db => VerificationErrorReader.ToDb(SquaredDb, Bins);

        /// <summary>The mean squared magnitude difference PER BIN; NaN when none is readable.</summary>
        public double MeanSquare => Mean(SquaredDb);

        /// <summary>The mean squared complex ratio PER BIN; NaN when none is readable.</summary>
        public double ComplexMeanSquare => Mean(SquaredRatio);

        /// <summary>
        /// The fraction of <paramref name="before"/>'s error this reading removes: <c>1 − média²(depois)/média²(antes)</c>, the
        /// mean taken PER BIN so candidates with different coverage compare the same way. A hypothesis must explain BOTH halves
        /// — the level the verdict reads and the complex difference that is the only witness of which channel moved — so the
        /// credit is the smaller of the two. False when neither half has anything to compare: an unreadable candidate never wins
        /// by default.
        /// </summary>
        public static bool TryExplained(Score before, Score after, out double explained)
        {
            bool hasMagnitude = TryFraction(before.MeanSquare, after.MeanSquare, out double magnitude);
            bool hasComplex = TryFraction(before.ComplexMeanSquare, after.ComplexMeanSquare, out double complex);
            explained = hasMagnitude && hasComplex
                ? Math.Min(magnitude, complex)
                : hasMagnitude ? magnitude : complex;
            return hasMagnitude || hasComplex;
        }

        private static bool TryFraction(double beforeSquare, double afterSquare, out double explained)
        {
            explained = 0.0;
            if (!(beforeSquare > 0.0) || !double.IsFinite(afterSquare))
            {
                return false;
            }

            explained = 1.0 - (afterSquare / beforeSquare);
            return double.IsFinite(explained);
        }

        private double Mean(double squared) =>
            Bins > 0 && double.IsFinite(squared) ? squared / Bins : double.NaN;
    }

    /// <summary>
    /// The summed squared per-bin magnitude differences and bin count over every failing sum, with one channel's chain
    /// replaced by <paramref name="override1"/>. A null channel id replaces the chain of EVERY channel — the round's common
    /// shift. A sum any of whose members the round did not capture at its point is left out entirely: a partial sum is not the
    /// sum that was measured.
    /// </summary>
    private static Score Energy(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        (string? ChannelId, Func<ChannelChain, ChannelChain> Change)? override1)
    {
        double squared = 0.0;
        double ratio = 0.0;
        int bins = 0;
        foreach (CauseTarget target in targets)
        {
            var chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal);
            foreach ((string channelId, ChannelChain chain) in target.Chains)
            {
                ChannelChain updated = chain;
                if (override1 is { } change &&
                    (change.ChannelId is null || string.Equals(change.ChannelId, channelId, StringComparison.Ordinal)))
                {
                    updated = change.Change(chain);
                }

                chains[channelId] = updated;
            }

            PredictedSum? sum = SumPredictor.Sum(profile, plants, chains, target.MemberChannelIds, target.PointId);
            if (sum is null)
            {
                continue;
            }

            foreach (JunctionClass junction in target.Bands)
            {
                (double low, double high) = VerificationTolerances.BandOf(junction);
                if (!TryBand(sum.Spectrum, target.Measured, junction, out double bandSquared, out double bandRatio, out int bandBins))
                {
                    continue;
                }

                squared += bandSquared;
                ratio += bandRatio;
                bins += bandBins;
            }
        }

        return bins >= VerificationTolerances.MinimumBins ? new Score(squared, ratio, bins) : Score.Empty;
    }

    /// <summary>
    /// One band's two readings against a target: the summed squared magnitude differences and the summed squared complex
    /// ratios, with their bins. False when the band could not be read at all (fewer than
    /// <see cref="VerificationTolerances.MinimumBins"/> comparable bins).
    /// </summary>
    private static bool TryBand(
        PointSpectrum predicted,
        PointSpectrum measured,
        JunctionClass junction,
        out double squaredDb,
        out double squaredRatio,
        out int bins)
    {
        (double low, double high) = VerificationTolerances.BandOf(junction);
        (squaredDb, bins) = VerificationErrorReader.MagnitudeRatios(predicted, measured, low, high);
        (squaredRatio, _) = VerificationErrorReader.ComplexRatios(predicted, measured, low, high);
        return bins >= VerificationTolerances.MinimumBins;
    }
    // ---------------------------------------------------------------------------------------------------------------
    // Ordering and small helpers.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The hypotheses best first: the fraction explained descending, the error after ascending, then the kind and the channel
    /// id — a total order, so the list never depends on the order the search happened to produce (Req. 25.4).
    /// </summary>
    public static IReadOnlyList<CauseHypothesis> Order(IEnumerable<CauseHypothesis> hypotheses) =>
        Array.AsReadOnly(hypotheses
            .OrderByDescending(hypothesis => hypothesis.ExplainedFraction)
            .ThenBy(hypothesis => hypothesis.ErrorAfterDb)
            .ThenBy(hypothesis => hypothesis.Kind)
            .ThenBy(hypothesis => hypothesis.ChannelId, StringComparer.Ordinal)
            .ToArray());

    private static double Median(IEnumerable<double> values)
    {
        var ordered = values.Where(double.IsFinite).Order().ToArray();
        if (ordered.Length == 0)
        {
            return double.NaN;
        }

        int middle = ordered.Length / 2;
        return ordered.Length % 2 == 1 ? ordered[middle] : (ordered[middle - 1] + ordered[middle]) / 2.0;
    }

    /// <summary>
    /// The value with its last two digits swapped, when that yields a different number: 1.38 → 1.83, 250 → 205. Null when the
    /// value has fewer than two digits to swap.
    /// </summary>
    /// <param name="value">The value to swap.</param>
    internal static double? DigitSwap(double value)
    {
        if (!double.IsFinite(value))
        {
            return null;
        }

        int hundredths = (int)Math.Round(Math.Abs(value) * 100.0);
        if (hundredths < 10)
        {
            return null;
        }

        int last = hundredths % 10;
        int previous = hundredths / 10 % 10;
        if (last == previous)
        {
            return null;
        }

        int swapped = hundredths - (previous * 10 + last) + (last * 10 + previous);
        return swapped / 100.0;
    }
}
