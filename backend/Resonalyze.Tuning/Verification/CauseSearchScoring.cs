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
    /// The summed squared relative ratio and bin count over every failing sum, with one channel's chain replaced by
    /// <paramref name="override1"/>. A null channel id replaces the chain of EVERY channel — the round's common shift. The
    /// caller turns it into dB or into a fraction; the raw squares are what a fraction is a fraction of.
    /// </summary>
    private static (double Energy, int Bins) Energy(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        (string? ChannelId, Func<ChannelChain, ChannelChain> Change)? override1)
    {
        double squared = 0.0;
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
                (double bandSquared, int bandBins) = VerificationErrorReader.Ratios(
                    sum.Spectrum, target.Measured, low, high);
                if (bandBins >= VerificationTolerances.MinimumBins)
                {
                    squared += bandSquared;
                    bins += bandBins;
                }
            }
        }

        return (squared, bins);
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

    /// <summary>The median of the readings; NaN when there are none.</summary>
    /// <summary>
    /// The RMS magnitude error of the failing sums, in dB, relative to the geometric mean of the two sides — the reading that
    /// says whether anything was dialled wrong, as opposed to merely moved in time.
    /// </summary>
    private static double MagnitudeError(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets)
    {
        double squared = 0.0;
        int bins = 0;
        foreach (CauseTarget target in targets)
        {
            PredictedSum? sum = SumPredictor.Sum(profile, plants, target.Chains, target.MemberChannelIds, target.PointId);
            if (sum is null)
            {
                continue;
            }

            foreach (JunctionClass junction in target.Bands)
            {
                (double low, double high) = VerificationTolerances.BandOf(junction);
                (double bandSquared, int bandBins) = VerificationErrorReader.MagnitudeRatios(
                    sum.Spectrum, target.Measured, low, high);
                if (bandBins >= VerificationTolerances.MinimumBins)
                {
                    squared += bandSquared;
                    bins += bandBins;
                }
            }
        }

        return bins > 0 ? Math.Sqrt(squared / bins) : double.NaN;
    }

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
