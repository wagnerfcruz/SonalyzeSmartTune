using System.Numerics;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Verification;

namespace Resonalyze.Tuning.Refinement;

/// <summary>
/// The four readings a candidate is compared with A by (T23.2): how much its timbre moves, how symmetric the two sides
/// are, how the junction sums read, and how many members of the DSP configuration it touches. Every number is read from
/// the PREDICTED sums on the verification's own grid, so a candidate is compared with A by the same arithmetic the
/// verification compares a prediction with a microphone — never by a display curve.
/// </summary>
/// <param name="TimbreDifferenceDb">The RMS difference between the candidate's predicted system magnitude and A's, over
/// the tonal band, in dB. Zero for A itself; a change of timbre, not a verdict on it.</param>
/// <param name="TimbreDeviationDb">The RMS deviation of the candidate's predicted system magnitude from the target, over
/// the tonal band, in dB; null when the project has no target to aim at.</param>
/// <param name="SymmetryDb">The RMS difference between the predicted left and right sums, over the tonal band, in dB.
/// Smaller is better: the two sides should reach the seat alike.</param>
/// <param name="JunctionDipsDb">The Vale of the predicted sum in each junction band, in dB, keyed by the junction's
/// name; a band the prediction could not be read in carries null.</param>
/// <param name="WorstJunctionDipDb">The worst Vale among the junctions, in dB (nearer zero is better); null when no
/// junction could be read.</param>
/// <param name="ChangeCount">How many members of the DSP configuration the candidate moves relative to A.</param>
public sealed record RefinementMetrics(
    double? TimbreDifferenceDb,
    double? TimbreDeviationDb,
    double? SymmetryDb,
    IReadOnlyDictionary<string, double?> JunctionDipsDb,
    double? WorstJunctionDipDb,
    int ChangeCount)
{
    /// <summary>
    /// The candidate's total audible error, in dB: the depth of the worst junction dip, the left/right asymmetry and the
    /// deviation from the target, summed. Each term is a magnitude of audible error in the same unit, so the sum is the
    /// plan's objective — the number a candidate reduces to be worth applying. Null when nothing could be read, which is
    /// never treated as a perfect 0 dB.
    /// </summary>
    public double? ErrorDb
    {
        get
        {
            if (WorstJunctionDipDb is not { } dip || SymmetryDb is not { } symmetry)
            {
                return null;
            }

            // The dip is negative (a loss); its magnitude is the error. The target term enters only when the project has
            // a target: without one, "deviation from the target" would be a number nobody stated.
            return Math.Abs(dip) + symmetry + (TimbreDeviationDb ?? 0.0);
        }
    }
}

/// <summary>
/// The repeatability a candidate's gain is judged against (T23.2), taken from the design's own near-tie tolerances so
/// the refinement cannot be more sensitive than the junction method that feeds it.
/// </summary>
public static class RefinementRepeatability
{
    /// <summary>
    /// The gain, in dB, a candidate must beat to be worth applying: below it the difference is the same measurement twice,
    /// which is what <see cref="JunctionConstants.NearTieLossDb"/> already says about two junction candidates.
    /// </summary>
    public const double GainDb = JunctionConstants.NearTieLossDb;

    /// <summary>The tonal band every reading of <see cref="RefinementMetrics"/> is taken over, in Hz — the same band the
    /// A/B levelling reads a variant's own level on.</summary>
    public const double TonalLowHz = 100.0;

    /// <summary>The upper edge of the tonal band, in Hz.</summary>
    public const double TonalHighHz = 10_000.0;

    /// <summary>True when <paramref name="gainDb"/> sits inside the repeatability: A is preserved.</summary>
    /// <param name="gainDb">The candidate's gain over A, in dB; null when it could not be computed.</param>
    public static bool Ties(double? gainDb) => gainDb is not { } gain || gain <= GainDb;
}

/// <summary>One candidate's metrics next to A's, and the gain the decision reads (T23.2).</summary>
/// <param name="Base">A's own readings.</param>
/// <param name="Candidate">The candidate's readings.</param>
/// <param name="GainDb">A's error minus the candidate's, in dB; positive is an improvement. Null when either side could
/// not be read.</param>
/// <param name="JunctionGainDb">The improvement of the worst junction dip alone, in dB; null when unreadable.</param>
/// <param name="SymmetryGainDb">The improvement of the left/right symmetry alone, in dB; null when unreadable.</param>
/// <param name="TimbreGainDb">The improvement of the deviation from the target alone, in dB; null without a target or
/// when either side is unreadable.</param>
public sealed record RefinementComparison(
    RefinementMetrics Base,
    RefinementMetrics Candidate,
    double? GainDb,
    double? JunctionGainDb,
    double? SymmetryGainDb,
    double? TimbreGainDb)
{
    /// <summary>True when the gain sits inside the repeatability, so A is preserved (T23.2).</summary>
    public bool WithinRepeatability => RefinementRepeatability.Ties(GainDb);
}

/// <summary>
/// Reads a set of predicted sums and derives the four readings of T23.2 from them. The sums are built by
/// <see cref="SumPredictor"/> — the verification's own predictor — from the round's plants and the candidate's chains, so
/// two candidates are compared with each other and with A on one grid, one reader and one arithmetic.
/// </summary>
public static class RefinementMetricsReader
{
    /// <summary>
    /// The predicted sums of <paramref name="channels"/> at every point the plants cover, as a dictionary keyed by
    /// <see cref="SumKind"/>. A sum the plants cannot build is absent, never zero.
    /// </summary>
    /// <param name="profile">The active profile.</param>
    /// <param name="plants">The round's plants.</param>
    /// <param name="channels">The channel settings to simulate.</param>
    /// <param name="car">The car, whose roles and sides give the sums their members.</param>
    /// <param name="pointId">The microphone point to read at.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyDictionary<SumKind, PointSpectrum> PredictedSums(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<ChannelConfig> channels,
        CarSetup car,
        string pointId)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(plants);
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(car);

        var chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal);
        foreach (ChannelConfig channel in channels)
        {
            ChannelRole? role = car.Channels
                .FirstOrDefault(setup => string.Equals(setup.ChannelId, channel.ChannelId, StringComparison.Ordinal))
                ?.Role;
            chains[channel.ChannelId] = SumPredictor.ChainOf(channel, profile, role);
        }

        var sums = new Dictionary<SumKind, PointSpectrum>(4);
        foreach (SumKind kind in Enum.GetValues<SumKind>())
        {
            IReadOnlyList<string> members = SumTarget.FromSum(kind, car).MemberChannelIds;
            PredictedSum? predicted = SumPredictor.Sum(profile, plants, chains, members, pointId);
            if (predicted is not null)
            {
                sums[kind] = predicted.Spectrum;
            }
        }

        return sums;
    }

    /// <summary>
    /// The four readings of <paramref name="channels"/> at <paramref name="pointId"/> (T23.2), with the candidate's own
    /// change count. A reading the prediction cannot produce is null, never zero.
    /// </summary>
    /// <param name="profile">The active profile.</param>
    /// <param name="plants">The round's plants.</param>
    /// <param name="baseChannels">A's settings, the reference for the timbre difference.</param>
    /// <param name="channels">The settings to read.</param>
    /// <param name="car">The car.</param>
    /// <param name="pointId">The microphone point to read at.</param>
    /// <param name="changeCount">How many members <paramref name="channels"/> moves relative to
    /// <paramref name="baseChannels"/>.</param>
    /// <param name="targetDb">The target per grid frequency, in dB; null entries mean "no target here". Null when the
    /// project has no target at all.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static RefinementMetrics Read(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<ChannelConfig> baseChannels,
        IReadOnlyList<ChannelConfig> channels,
        CarSetup car,
        string pointId,
        int changeCount,
        IReadOnlyList<double?>? targetDb)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(plants);
        ArgumentNullException.ThrowIfNull(baseChannels);
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(car);

        IReadOnlyDictionary<SumKind, PointSpectrum> candidate = PredictedSums(profile, plants, channels, car, pointId);
        IReadOnlyDictionary<SumKind, PointSpectrum> reference = ReferenceEquals(channels, baseChannels)
            ? candidate
            : PredictedSums(profile, plants, baseChannels, car, pointId);

        double? timbre = SumMagnitudeDifferenceDb(candidate, reference, SumKind.System);
        double? symmetry = SideDifferenceDb(candidate);
        double? deviation = targetDb is null
            ? null
            : SumDeviationFromTargetDb(candidate.GetValueOrDefault(SumKind.System), targetDb);

        var dips = new Dictionary<string, double?>(StringComparer.Ordinal);
        double? worst = null;
        foreach (JunctionClass junction in JunctionClass.All)
        {
            double? dip = candidate.TryGetValue(SumKind.System, out PointSpectrum? system)
                ? DipOf(system, junction)
                : null;
            dips[junction.Name] = dip;
            if (dip is { } value)
            {
                worst = worst is { } previous ? Math.Min(previous, value) : value;
            }
        }

        return new RefinementMetrics(
            timbre,
            deviation,
            symmetry,
            dips,
            worst,
            changeCount);
    }

    /// <summary>Compares a candidate's readings with A's and computes the gain the decision reads (T23.2).</summary>
    /// <param name="baseMetrics">A's readings.</param>
    /// <param name="candidateMetrics">The candidate's readings.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static RefinementComparison Compare(
        RefinementMetrics baseMetrics, RefinementMetrics candidateMetrics)
    {
        ArgumentNullException.ThrowIfNull(baseMetrics);
        ArgumentNullException.ThrowIfNull(candidateMetrics);

        double? junctionGain =
            baseMetrics.WorstJunctionDipDb is { } baseDip && candidateMetrics.WorstJunctionDipDb is { } dip
                ? Math.Abs(baseDip) - Math.Abs(dip)
                : null;
        double? symmetryGain =
            baseMetrics.SymmetryDb is { } baseSymmetry && candidateMetrics.SymmetryDb is { } symmetry
                ? baseSymmetry - symmetry
                : null;
        double? timbreGain =
            baseMetrics.TimbreDeviationDb is { } baseDeviation &&
            candidateMetrics.TimbreDeviationDb is { } deviation
                ? baseDeviation - deviation
                : null;

        double? gain = baseMetrics.ErrorDb is { } baseError && candidateMetrics.ErrorDb is { } error
            ? baseError - error
            : null;

        return new RefinementComparison(
            baseMetrics, candidateMetrics, gain, junctionGain, symmetryGain, timbreGain);
    }

    // The RMS, in dB, of the difference between the two sums' magnitudes over the tonal band. Both are read on the same
    // grid, so the difference is the configuration's and never the reader's.
    private static double? SumMagnitudeDifferenceDb(
        IReadOnlyDictionary<SumKind, PointSpectrum> candidate,
        IReadOnlyDictionary<SumKind, PointSpectrum> reference,
        SumKind kind)
    {
        if (!candidate.TryGetValue(kind, out PointSpectrum? left) ||
            !reference.TryGetValue(kind, out PointSpectrum? right))
        {
            return null;
        }

        double sum = 0.0;
        int count = 0;
        int length = Math.Min(left.Count, right.Count);
        for (int i = 0; i < length; i++)
        {
            double hz = left.FrequenciesHz[i];
            if (hz < RefinementRepeatability.TonalLowHz || hz > RefinementRepeatability.TonalHighHz)
            {
                continue;
            }

            if (MagnitudeDb(left.Values[i]) is not { } a || MagnitudeDb(right.Values[i]) is not { } b)
            {
                continue;
            }

            double difference = a - b;
            sum += difference * difference;
            count++;
        }

        return count > 0 ? Math.Sqrt(sum / count) : null;
    }

    // The RMS difference between the left and the right sums, in dB, over the tonal band.
    private static double? SideDifferenceDb(IReadOnlyDictionary<SumKind, PointSpectrum> sums)
    {
        // The two sides are read from the predefined pair sums, whose members the target resolves; a project without a
        // side pair has no symmetry reading at all rather than a 0 dB one.
        if (!sums.TryGetValue(SumKind.SubMidbassLeft, out PointSpectrum? left) ||
            !sums.TryGetValue(SumKind.SubMidbassRight, out PointSpectrum? right))
        {
            return null;
        }

        return RmsDifferenceDb(left, right);
    }

    private static double? SumDeviationFromTargetDb(PointSpectrum? sum, IReadOnlyList<double?> targetDb)
    {
        if (sum is null)
        {
            return null;
        }

        double total = 0.0;
        int count = 0;
        int length = Math.Min(sum.Count, targetDb.Count);
        for (int i = 0; i < length; i++)
        {
            double hz = sum.FrequenciesHz[i];
            if (hz < RefinementRepeatability.TonalLowHz || hz > RefinementRepeatability.TonalHighHz)
            {
                continue;
            }

            if (MagnitudeDb(sum.Values[i]) is not { } value || targetDb[i] is not { } target ||
                !double.IsFinite(target))
            {
                continue;
            }

            double difference = value - target;
            total += difference * difference;
            count++;
        }

        return count > 0 ? Math.Sqrt(total / count) : null;
    }

    private static double? RmsDifferenceDb(PointSpectrum left, PointSpectrum right)
    {
        double total = 0.0;
        int count = 0;
        int length = Math.Min(left.Count, right.Count);
        for (int i = 0; i < length; i++)
        {
            double hz = left.FrequenciesHz[i];
            if (hz < RefinementRepeatability.TonalLowHz || hz > RefinementRepeatability.TonalHighHz)
            {
                continue;
            }

            if (MagnitudeDb(left.Values[i]) is not { } a || MagnitudeDb(right.Values[i]) is not { } b)
            {
                continue;
            }

            double difference = a - b;
            total += difference * difference;
            count++;
        }

        return count > 0 ? Math.Sqrt(total / count) : null;
    }

    // The Vale of a predicted sum in one junction band, against a flat 0 dB target — the reading the user makes of the
    // graph, and the same construction the verification's own dip uses.
    private static double? DipOf(PointSpectrum sum, JunctionClass junction)
    {
        double[] magnitudes = sum.MagnitudeDb();
        IReadOnlyList<double?> target = Array.ConvertAll(magnitudes, value =>
            double.IsNaN(value) ? (double?)null : 0.0);
        double dip = JunctionMetrics.DipDb(sum.Values, sum.FrequenciesHz, target, junction);
        return double.IsNaN(dip) || double.IsInfinity(dip) ? null : dip;
    }

    private static double? MagnitudeDb(Complex? value) =>
        value is { } complex && complex.Magnitude > 0.0 && double.IsFinite(complex.Magnitude)
            ? 20.0 * Math.Log10(complex.Magnitude)
            : null;
}
