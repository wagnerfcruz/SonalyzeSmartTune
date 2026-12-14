using System.Numerics;

namespace Resonalyze.Tuning.Junctions;

/// <summary>One ear group's response for the coherent power sum (Req. 13.11): every point of the group carries its own
/// complex response PER FREQUENCY — one array per point, one entry per frequency — because reusing a single pair of
/// complex values across the band would describe a flat way, not the junction's actual spectral variation.</summary>
/// <param name="Name">The group as the user reads it, e.g. "esquerdo".</param>
/// <param name="Lower">The lower way's response at each point, one array per point; null entries are unavailable bins.</param>
/// <param name="Upper">The upper way's response at each point, one array per point; null entries are unavailable bins.</param>
public sealed record PowerSumGroup(
    string Name,
    IReadOnlyList<Complex?[]> Lower,
    IReadOnlyList<Complex?[]> Upper)
{
    /// <summary>The number of points in the group.</summary>
    public int Count => Math.Min(Lower.Count, Upper.Count);
}

/// <summary>
/// The junction metrics (Req. 13.1–13.16): where two ways cross, how wide the band in which they stay in phase is, how
/// much the sum loses, how deep and how robust its dip is, and how well a group of points sums coherently. Every metric
/// works on a <see cref="PointSpectrum"/>, so the phase it reads is the junction's own and not the display smoothing's.
/// </summary>
public static class JunctionMetrics
{
    internal static bool TargetGridMatches(IReadOnlyList<double> declared, IReadOnlyList<double>? response)
    {
        if (response is null || declared.Count != response.Count)
        {
            return false;
        }

        for (int i = 0; i < declared.Count; i++)
        {
            double difference = Math.Abs(declared[i] - response[i]);
            if (!double.IsFinite(difference) || difference > 1e-6 * Math.Max(1.0, Math.Abs(response[i])))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The crossing column (Req. 13.1): the first place the difference (lower − upper), in dB, DESCENDS through zero
    /// inside [<paramref name="first"/>, <paramref name="last"/>]. A descent needs a non-negative reading before it, so a
    /// subwoofer that is quieter than the midbass across the whole window — whose difference is negative from the first
    /// bin — produces no crossing instead of a false one at the window's edge. A null or non-finite bin of either side is
    /// skipped and does not by itself count as a descent.
    /// </summary>
    /// <exception cref="ArgumentNullException">A span is null.</exception>
    public static int? CrossingIndex(
        ReadOnlySpan<double> lowerDb, ReadOnlySpan<double> upperDb, int first, int last)
    {
        int count = Math.Min(lowerDb.Length, upperDb.Length);
        int start = Math.Max(0, first);
        int end = Math.Min(count - 1, last);
        bool seenNonNegative = false;
        for (int i = start; i <= end; i++)
        {
            double lower = lowerDb[i];
            double upper = upperDb[i];
            if (!double.IsFinite(lower) || !double.IsFinite(upper))
            {
                continue;
            }

            double difference = lower - upper;
            if (difference >= 0.0)
            {
                seenNonNegative = true;
                continue;
            }

            // The upper way has just overtaken the lower one: the two are equal between this bin and the one before it.
            if (seenNonNegative)
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>
    /// The Largura_30 (Req. 13.1, 13.12): how many octaves around <paramref name="crossing"/> the two ways stay within
    /// ±30° of each other — Δφ = arg(b·conj(a)) in (−180°, 180°] — walking out from the crossing while |Δφ| holds. The walk
    /// STOPS at a bin where either way has no value (a zero or non-finite response has no phase), so a bin the capture has
    /// nothing at is never read as "in phase".
    /// </summary>
    /// <exception cref="ArgumentNullException">A span is null.</exception>
    public static double Width30Oct(
        ReadOnlySpan<Complex> a, ReadOnlySpan<Complex> b, int crossing, double windowDeg = JunctionConstants.PhaseWindowDeg)
    {
        int count = Math.Min(a.Length, b.Length);
        if (crossing < 0 || crossing >= count || windowDeg <= 0.0)
        {
            return 0.0;
        }

        double limit = windowDeg * Math.PI / 180.0;
        if (!InPhase(a[crossing], b[crossing], limit))
        {
            return 0.0;
        }

        int left = crossing;
        while (left > 0 && InPhase(a[left - 1], b[left - 1], limit))
        {
            left--;
        }

        int right = crossing;
        while (right < count - 1 && InPhase(a[right + 1], b[right + 1], limit))
        {
            right++;
        }

        // The width is the number of points the phase holds over, one less than the count, over the points per octave.
        return (right - left) / JunctionConstants.PointsPerOctave;
    }

    /// <summary>
    /// The Perda_de_Soma (Req. 13.7): the mean of 20·log10(|a+b| / (|a|+|b|)) over [fx/√2, fx·√2]. Never above 0 dB, and
    /// 0 dB where the two ways are identical. An exact cancellation (b = −a) is a loss, not a missing reading: it counts at
    /// <see cref="JunctionConstants.SumLossFloorDb"/>, so two ways that cancel read a catastrophic loss instead of the 0 dB
    /// the best candidate would get. A bin where either way carries nothing at all is skipped; a window with no usable bin
    /// reads NaN — "unavailable", never the best possible 0 dB.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="f"/> is null.</exception>
    public static double SumLossDb(
        ReadOnlySpan<Complex> a, ReadOnlySpan<Complex> b, IReadOnlyList<double> f, double fx)
    {
        ArgumentNullException.ThrowIfNull(f);

        if (!(fx > 0.0))
        {
            return double.NaN;
        }

        double low = fx / Math.Sqrt(2.0);
        double high = fx * Math.Sqrt(2.0);
        double sum = 0.0;
        int count = 0;
        int length = Math.Min(Math.Min(a.Length, b.Length), f.Count);
        for (int i = 0; i < length; i++)
        {
            double hz = f[i];
            if (hz < low || hz > high)
            {
                continue;
            }

            double denominator = a[i].Magnitude + b[i].Magnitude;
            if (!(denominator > 0.0))
            {
                // Neither way carries anything here: no reading, so the bin does not enter the average.
                continue;
            }

            double numerator = (a[i] + b[i]).Magnitude;
            double value = numerator > 0.0
                ? 20.0 * Math.Log10(numerator / denominator)
                : JunctionConstants.SumLossFloorDb;
            sum += Math.Max(JunctionConstants.SumLossFloorDb, value);
            count++;
        }

        return count > 0 ? sum / count : double.NaN;
    }

    /// <summary>
    /// The Perda_de_Soma over bins where EITHER way may be missing. A bin where either way is null — or carries a magnitude
    /// that is not positive — has no reading and is skipped instead of being counted as a zero, which would read as a total
    /// cancellation; a window with no usable bin is NaN, never 0 dB (Req. 13.7).
    /// </summary>
    /// <param name="a">The lower way, with nulls where the capture has nothing.</param>
    /// <param name="b">The upper way, with nulls where the capture has nothing.</param>
    /// <param name="f">The frequencies, ascending.</param>
    /// <param name="fx">The crossing frequency, in Hz.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static double SumLossDb(
        IReadOnlyList<Complex?> a, IReadOnlyList<Complex?> b, IReadOnlyList<double> f, double fx)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(f);

        if (!(fx > 0.0))
        {
            return double.NaN;
        }

        double low = fx / Math.Sqrt(2.0);
        double high = fx * Math.Sqrt(2.0);
        double sum = 0.0;
        int count = 0;
        int length = Math.Min(Math.Min(a.Count, b.Count), f.Count);
        for (int i = 0; i < length; i++)
        {
            double hz = f[i];
            if (hz < low || hz > high)
            {
                continue;
            }

            if (!TryPair(a[i], b[i], out Complex lower, out Complex upper))
            {
                continue;
            }

            double denominator = lower.Magnitude + upper.Magnitude;
            double numerator = (lower + upper).Magnitude;
            double value = numerator > 0.0
                ? 20.0 * Math.Log10(numerator / denominator)
                : JunctionConstants.SumLossFloorDb;
            sum += Math.Max(JunctionConstants.SumLossFloorDb, value);
            count++;
        }

        return count > 0 ? sum / count : double.NaN;
    }

    // A bin both ways carry: each value present, finite and with a magnitude above zero. Anything else is "no reading" and
    // must never be substituted by zero — a zero would read as a cancellation at best and as a missing value at worst.
    private static bool TryPair(Complex? lower, Complex? upper, out Complex a, out Complex b)
    {
        a = default;
        b = default;
        if (lower is not { } valueA || upper is not { } valueB)
        {
            return false;
        }

        double magnitudeA = valueA.Magnitude;
        double magnitudeB = valueB.Magnitude;
        if (!(magnitudeA > 0.0) || !(magnitudeB > 0.0) ||
            !double.IsFinite(magnitudeA) || !double.IsFinite(magnitudeB))
        {
            return false;
        }

        a = valueA;
        b = valueB;
        return true;
    }

    /// <summary>
    /// The Vale (Req. 13.8): the worst deviation, in dB, of the summed response from the target over the class's dip band,
    /// after the offset fitted over its fitting band is removed. Both bands are CLIPPED to where the sum still carries the
    /// response — the fitting band of the design sits above the subwoofer's own low-pass, and a level fitted on the
    /// midbass's skirt alone would read a slope as a dip. The offset is fitted over the bins the sum CARRIES, so a bin the
    /// sum cancels at never drags the fitted level down with the very reading being measured. A bin whose sum is EXACTLY zero — the
    /// physical cancellation b = −a — is a real reading at <see cref="JunctionConstants.SumLossFloorDb"/>, never a bin to
    /// skip: skipping it would let the worst possible sum read as a shallow, benign Vale. Only a bin with no reading at
    /// all (null) is skipped. NaN when no usable bin falls in either band.
    /// </summary>
    /// <param name="sum">The summed complex response.</param>
    /// <param name="f">Its frequencies.</param>
    /// <param name="targetDb">The target in dB per frequency; null entries mean "no target here".</param>
    /// <param name="junctionClass">The class whose dip and fitting bands the metric reads.</param>
    /// <exception cref="ArgumentNullException"><paramref name="f"/>, <paramref name="targetDb"/> or
    /// <paramref name="junctionClass"/> is null.</exception>
    public static double DipDb(
        IReadOnlyList<Complex?> sum,
        IReadOnlyList<double> f,
        IReadOnlyList<double?> targetDb,
        JunctionClass junctionClass)
    {
        ArgumentNullException.ThrowIfNull(sum);
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(targetDb);
        ArgumentNullException.ThrowIfNull(junctionClass);

        int length = Math.Min(Math.Min(sum.Count, f.Count), targetDb.Count);

        var deviations = new List<double>(length);
        double fitSum = 0.0;
        int fitCount = 0;
        // Bins of the fitting band the capture actually CARRIES, whether or not their sum is zero. The offset is fitted on
        // them; with none of them the fit has nothing to level against, and the dip is then unavailable instead of being
        // measured from a 0 dB offset that was never read (Req. 13.8). A sum that is exactly zero throughout the band is
        // still a MEASURED cancellation, and it keeps the floor below.
        int fitReadings = 0;
        for (int i = 0; i < length; i++)
        {
            double hz = f[i];
            if (hz < junctionClass.DipFitBand.Lo || hz > junctionClass.DipFitBand.Hi)
            {
                continue;
            }

            // The offset is fitted on the bins the sum actually CARRIES. A bin whose sum is exactly zero is a physical
            // cancellation at that bin and enters the deviation as the floor; letting it into the fit as well would drag
            // the fitted level down with the very dip being measured, and an entirely cancelled sum would then read 0 dB.
            if (sum[i] is { } value && targetDb[i] is { } target && double.IsFinite(target) &&
                double.IsFinite(value.Real) && double.IsFinite(value.Imaginary))
            {
                fitReadings++;
                if (value.Magnitude > 0.0)
                {
                    double db = 20.0 * Math.Log10(value.Magnitude);
                    fitSum += db - target;
                    fitCount++;
                }
            }
        }

        // No bin of the fitting band carries a reading: the dip cannot be levelled, so it is not measured at all. Returning
        // the worst deviation of the dip band against an unlevelled 0 dB would report a number for a band the capture has
        // nothing in (Req. 13.8).
        if (fitReadings == 0)
        {
            return double.NaN;
        }

        double offset = fitCount > 0 ? fitSum / fitCount : 0.0;
        for (int i = 0; i < length; i++)
        {
            double hz = f[i];
            if (hz < junctionClass.DipBand.Lo || hz > junctionClass.DipBand.Hi)
            {
                continue;
            }

            if (sum[i] is { } value && targetDb[i] is { } target && double.IsFinite(target) &&
                double.IsFinite(value.Real) && double.IsFinite(value.Imaginary))
            {
                double db = LevelDbOf(value);
                deviations.Add(db - offset - target);
            }
        }

        if (deviations.Count == 0)
        {
            return double.NaN;
        }

        double worst = double.PositiveInfinity;
        for (int i = 0; i < deviations.Count; i++)
        {
            if (deviations[i] < worst)
            {
                worst = deviations[i];
            }
        }

        return worst;
    }

    /// <summary>
    /// The Nulo_Robusto (Req. 13.10): the worst null, over the seven perturbations the method applies to the upper way
    /// (none, ±20 µs, ±0,5 dB, +15 µs/+0,35 dB and −15 µs/−0,35 dB), measured as 20·log10(|a+b′| / (|a|+g·|b′|)) on the
    /// bins within 20 dB of the band's maximum. The denominator carries the perturbation's own gain g applied to the
    /// perturbed way only — |a| + g·|b|, the incoherent sum of the perturbed pair — because the metric compares the coherent
    /// sum with the sum the two magnitudes would give at that same gain. An exact cancellation (b = −a) counts at
    /// <see cref="JunctionConstants.SumLossFloorDb"/> rather than being skipped. Never above the unperturbed null.
    /// </summary>
    /// <param name="a">The lower way.</param>
    /// <param name="b">The upper way.</param>
    /// <param name="f">The frequencies.</param>
    /// <param name="band">The band the search reads, in Hz.</param>
    /// <exception cref="ArgumentNullException"><paramref name="f"/> is null.</exception>
    public static double RobustWorstNullDb(
        ReadOnlySpan<Complex> a, ReadOnlySpan<Complex> b, IReadOnlyList<double> f, (double Lo, double Hi) band)
    {
        ArgumentNullException.ThrowIfNull(f);

        int length = Math.Min(Math.Min(a.Length, b.Length), f.Count);
        double maximum = double.NegativeInfinity;
        for (int i = 0; i < length; i++)
        {
            double hz = f[i];
            if (hz < band.Lo || hz > band.Hi)
            {
                continue;
            }

            double level = a[i].Magnitude + b[i].Magnitude;
            if (double.IsFinite(level) && level > maximum)
            {
                maximum = level;
            }
        }

        if (!double.IsFinite(maximum) || !(maximum > 0.0))
        {
            return double.NaN;
        }

        double floor = maximum * Math.Pow(10.0, -JunctionConstants.NullBandFloorDb / 20.0);
        double worst = 0.0;
        foreach ((double delaySeconds, double gainDb) in Perturbations)
        {
            double gain = Math.Pow(10.0, gainDb / 20.0);
            for (int i = 0; i < length; i++)
            {
                double hz = f[i];
                if (hz < band.Lo || hz > band.Hi)
                {
                    continue;
                }

                // The mask is read on the UNPERTURBED pair, as the design states: it decides which bins are loud enough to
                // matter, not which bins the perturbation happens to move.
                double level = a[i].Magnitude + b[i].Magnitude;
                if (!(level >= floor) || !(level > 0.0))
                {
                    continue;
                }

                Complex shifted = b[i] * gain * Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delaySeconds);
                double numerator = (a[i] + shifted).Magnitude;
                double denominator = a[i].Magnitude + gain * b[i].Magnitude;
                if (!(denominator > 0.0))
                {
                    continue;
                }

                double value = numerator > 0.0
                    ? 20.0 * Math.Log10(numerator / denominator)
                    : JunctionConstants.SumLossFloorDb;
                value = Math.Max(JunctionConstants.SumLossFloorDb, value);
                if (value < worst)
                {
                    worst = value;
                }
            }
        }

        return worst;
    }

    /// <summary>
    /// The Nulo_Robusto over bins where either way may be missing (Req. 13.10): a bin with a null on either side is
    /// skipped, never substituted by zero — which would read as a total cancellation. NaN when no bin of the band carries a
    /// reading on both ways.
    /// </summary>
    /// <param name="a">The lower way, with nulls where the capture has nothing.</param>
    /// <param name="b">The upper way, with nulls where the capture has nothing.</param>
    /// <param name="f">The frequencies.</param>
    /// <param name="band">The band the search reads, in Hz.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static double RobustWorstNullDb(
        IReadOnlyList<Complex?> a, IReadOnlyList<Complex?> b, IReadOnlyList<double> f, (double Lo, double Hi) band)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(f);

        int length = Math.Min(Math.Min(a.Count, b.Count), f.Count);
        var bins = new List<int>(length);
        double maximum = double.NegativeInfinity;
        for (int i = 0; i < length; i++)
        {
            double hz = f[i];
            if (hz < band.Lo || hz > band.Hi)
            {
                continue;
            }

            if (!TryPair(a[i], b[i], out Complex lower, out Complex upper))
            {
                continue;
            }

            bins.Add(i);
            double level = lower.Magnitude + upper.Magnitude;
            if (level > maximum)
            {
                maximum = level;
            }
        }

        if (bins.Count == 0 || !double.IsFinite(maximum) || !(maximum > 0.0))
        {
            return double.NaN;
        }

        double floor = maximum * Math.Pow(10.0, -JunctionConstants.NullBandFloorDb / 20.0);
        double worst = 0.0;
        foreach ((double delaySeconds, double gainDb) in Perturbations)
        {
            double gain = Math.Pow(10.0, gainDb / 20.0);
            foreach (int i in bins)
            {
                TryPair(a[i], b[i], out Complex lower, out Complex upper);
                double level = lower.Magnitude + upper.Magnitude;
                if (!(level >= floor))
                {
                    continue;
                }

                Complex shifted = upper * gain * Complex.FromPolarCoordinates(1.0, -Math.Tau * f[i] * delaySeconds);
                double numerator = (lower + shifted).Magnitude;
                double denominator = lower.Magnitude + gain * upper.Magnitude;
                if (!(denominator > 0.0))
                {
                    continue;
                }

                double value = numerator > 0.0
                    ? 20.0 * Math.Log10(numerator / denominator)
                    : JunctionConstants.SumLossFloorDb;
                worst = Math.Min(worst, Math.Max(JunctionConstants.SumLossFloorDb, value));
            }
        }

        return worst;
    }

    /// <summary>
    /// The coherent power sum over incoherent, in dB, for ONE group (Req. 13.11): 10·log10(Σ|m+w·e^(−jωs)|² /
    /// Σ(|m|²+|w|²)) averaged over [fx/√2, fx·√2], with <paramref name="shiftMs"/> the delay between the two ways. Each
    /// frequency uses that frequency's own complex response of each point; a frequency where a point has none is skipped.
    /// A coherent sum that lands exactly on zero counts at <see cref="JunctionConstants.SumLossFloorDb"/>. Never above
    /// 3.02 dB, and 0 dB where both ways carry the same magnitude. NaN when no bin of the window carries a reading — a
    /// missing reading is never reported as the best possible 0 dB.
    /// </summary>
    /// <param name="group">The group: every point's lower and upper response, per frequency.</param>
    /// <param name="f">The frequencies of the readings.</param>
    /// <param name="shiftMs">The delay of the upper way relative to the lower one, in ms.</param>
    /// <param name="fx">The crossing frequency, in Hz.</param>
    /// <exception cref="ArgumentNullException"><paramref name="group"/> or <paramref name="f"/> is null.</exception>
    public static double PowerSumDb(PowerSumGroup group, IReadOnlyList<double> f, double shiftMs, double fx)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(f);
        if (group.Count == 0 || !(fx > 0.0))
        {
            return double.NaN;
        }

        double low = fx / Math.Sqrt(2.0);
        double high = fx * Math.Sqrt(2.0);
        double ratioSum = 0.0;
        int bins = 0;
        int length = f.Count;
        for (int i = 0; i < length; i++)
        {
            double hz = f[i];
            if (hz < low || hz > high)
            {
                continue;
            }

            // Every point contributes ITS OWN complex value at this frequency; a point with no reading here is skipped,
            // never substituted by another bin's pair.
            Complex shift = Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * shiftMs / 1000.0);
            double coherent = 0.0;
            double incoherent = 0.0;
            for (int p = 0; p < group.Count; p++)
            {
                Complex? lower = Indexed(group.Lower[p], i);
                Complex? upper = Indexed(group.Upper[p], i);
                if (lower is not { } m || upper is not { } w)
                {
                    continue;
                }

                Complex shifted = w * shift;
                Complex sum = m + shifted;
                coherent += sum.Magnitude * sum.Magnitude;
                incoherent += m.Magnitude * m.Magnitude + shifted.Magnitude * shifted.Magnitude;
            }

            if (!(incoherent > 0.0))
            {
                continue;
            }

            double value = coherent > 0.0
                ? 10.0 * Math.Log10(coherent / incoherent)
                : JunctionConstants.SumLossFloorDb;
            ratioSum += Math.Max(JunctionConstants.SumLossFloorDb, value);
            bins++;
        }

        return bins > 0 ? ratioSum / bins : double.NaN;
    }

    private static Complex? Indexed(Complex?[] values, int index) =>
        index >= 0 && index < values.Length ? values[index] : null;

    // A bin's level in dB. A bin that carries NOTHING (an exact cancellation) reads the catastrophic floor, not NaN:
    // the Vale must see the cancellation as the worst possible dip, and only a bin with no sample at all is unavailable.
    private static double LevelDbOf(Complex value)
    {
        double magnitude = value.Magnitude;
        if (!double.IsFinite(magnitude))
        {
            return double.NaN;
        }

        return magnitude > 0.0 ? 20.0 * Math.Log10(magnitude) : JunctionConstants.SumLossFloorDb;
    }

    /// <summary>
    /// The robust power sum of a junction (Req. 13.11): the WORST group among the left (p2–p4), right (p6–p8) and central
    /// (p1, p5, p9) groups, so one ear that sums badly decides the junction. An empty group is ignored; a group that has
    /// points but no readable bin in the window makes the whole reading NaN — an ear nobody could measure is not an ear that
    /// summed perfectly. NaN also when no group carries a reading.
    /// </summary>
    /// <param name="groups">The groups, one per ear; empty groups are ignored.</param>
    /// <param name="f">The frequencies of the readings.</param>
    /// <param name="shiftMs">The delay of the upper way relative to the lower one, in ms.</param>
    /// <param name="fx">The crossing frequency, in Hz.</param>
    /// <exception cref="ArgumentNullException"><paramref name="groups"/> or <paramref name="f"/> is null.</exception>
    public static double WorstGroupPowerSumDb(
        IReadOnlyList<PowerSumGroup> groups, IReadOnlyList<double> f, double shiftMs, double fx)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(f);

        double worst = double.PositiveInfinity;
        bool any = false;
        for (int i = 0; i < groups.Count; i++)
        {
            PowerSumGroup group = groups[i];
            if (group.Count == 0)
            {
                continue;
            }

            double value = PowerSumDb(group, f, shiftMs, fx);
            if (!double.IsFinite(value))
            {
                // A group with points but no readable bin is an unmeasured ear, and the worst case cannot be taken over an
                // ear nobody measured: propagating NaN keeps the junction "unavailable" instead of silently dropping it.
                return double.NaN;
            }

            any = true;
            if (value < worst)
            {
                worst = value;
            }
        }

        return any ? worst : double.NaN;
    }

    /// <summary>
    /// The Margin of each delay (Req. 13.3, 13.11): the smallest worst-case width within the reach — max(0.10 ms, the
    /// profile's step) below 1 kHz and 0.02 ms above — never above the delay's own width, and equal to it for a flat
    /// sequence. The caller must have EVALUATED the neighbourhood it wants counted; <see cref="PlateauCentreTicks"/> names
    /// the centre of the winning plateau.
    /// </summary>
    /// <param name="delayTicks">Each candidate's delay, in ticks.</param>
    /// <param name="worstWidth">Each candidate's worst-case width, in octaves.</param>
    /// <param name="reachTicks">The reach, in ticks.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The lists differ in length.</exception>
    public static double[] Margins(
        IReadOnlyList<int> delayTicks, IReadOnlyList<double> worstWidth, int reachTicks)
    {
        ArgumentNullException.ThrowIfNull(delayTicks);
        ArgumentNullException.ThrowIfNull(worstWidth);
        if (delayTicks.Count != worstWidth.Count)
        {
            throw new ArgumentException("Each delay needs one worst width.", nameof(worstWidth));
        }

        int count = delayTicks.Count;
        var minima = new double[count];
        for (int i = 0; i < count; i++)
        {
            double minimum = worstWidth[i];
            for (int j = 0; j < count; j++)
            {
                if (Math.Abs(delayTicks[j] - delayTicks[i]) <= reachTicks && worstWidth[j] < minimum)
                {
                    minimum = worstWidth[j];
                }
            }

            minima[i] = minimum;
        }

        return minima;
    }

    /// <summary>
    /// The delay at the CENTRE of the contiguous winning plateau of Margins (Req. 13.3): among the candidates that share the
    /// largest Margin, the one whose delay sits in the middle of the longest run of neighbouring delays — stable under
    /// jitter, where an edge of the plateau would move with one tick. Null when there is no finite Margin.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The lists differ in length.</exception>
    public static int? PlateauCentreTicks(IReadOnlyList<int> delayTicks, IReadOnlyList<double> margins)
    {
        ArgumentNullException.ThrowIfNull(delayTicks);
        ArgumentNullException.ThrowIfNull(margins);
        if (delayTicks.Count != margins.Count)
        {
            throw new ArgumentException("Each delay needs one margin.", nameof(margins));
        }

        double best = double.NegativeInfinity;
        for (int i = 0; i < margins.Count; i++)
        {
            if (double.IsFinite(margins[i]) && margins[i] > best)
            {
                best = margins[i];
            }
        }

        if (!double.IsFinite(best))
        {
            return null;
        }

        var plateau = new List<int>();
        for (int i = 0; i < margins.Count; i++)
        {
            if (double.IsFinite(margins[i]) && Math.Abs(margins[i] - best) <= 1e-12)
            {
                plateau.Add(delayTicks[i]);
            }
        }

        if (plateau.Count == 0)
        {
            return null;
        }

        plateau.Sort();
        return plateau[(plateau.Count - 1) / 2];
    }

    /// <summary>
    /// The residual group delay between the two ways over the useful overlap (Req. 13.16): −1000/(2π) times the local
    /// slope of the unwrapped relative phase arg(H_lower/H_upper), in ms, which is τ_a − τ_b — positive when the lower way
    /// is later than the upper one. A bin enters only when BOTH ways carry a trustworthy level of their own (each above the
    /// phase floor relative to its own peak), so a null of one way is never masked by the other's strength, and the slope is
    /// taken only between neighbouring bins of the same contiguous segment, never across a gap. With too little support the
    /// reading is unavailable, with the reason.
    /// </summary>
    /// <param name="a">The lower way.</param>
    /// <param name="b">The upper way.</param>
    /// <param name="f">The frequencies, ascending.</param>
    /// <param name="band">The useful overlap the reading is taken over, in Hz.</param>
    /// <exception cref="ArgumentNullException"><paramref name="f"/> is null.</exception>
    public static ResidualGroupDelay ResidualGroupDelayMs(
        ReadOnlySpan<Complex> a, ReadOnlySpan<Complex> b, IReadOnlyList<double> f, (double Lo, double Hi) band)
    {
        ArgumentNullException.ThrowIfNull(f);

        var samples = new List<double>();
        AppendSlopes(a, b, f, band, samples);
        return samples.Count == 0
            ? ResidualGroupDelay.Unavailable(
                "A fase não sustenta a estimativa do atraso de grupo residual.")
            : Summarize(samples);
    }

    // The local slope samples of one pair of ways over the useful overlap, appended to `samples`. A bin enters only when
    // both ways carry their own trustworthy level; the slope is taken inside each contiguous segment, never across a gap.
    private static void AppendSlopes(
        ReadOnlySpan<Complex> a, ReadOnlySpan<Complex> b, IReadOnlyList<double> f, (double Lo, double Hi) band,
        List<double> samples)
    {
        int length = Math.Min(Math.Min(a.Length, b.Length), f.Count);
        double peakLower = 0.0;
        double peakUpper = 0.0;
        for (int i = 0; i < length; i++)
        {
            if (f[i] < band.Lo || f[i] > band.Hi)
            {
                continue;
            }

            double lower = a[i].Magnitude;
            double upper = b[i].Magnitude;
            if (double.IsFinite(lower) && lower > peakLower)
            {
                peakLower = lower;
            }

            if (double.IsFinite(upper) && upper > peakUpper)
            {
                peakUpper = upper;
            }
        }

        if (!(peakLower > 0.0) || !(peakUpper > 0.0))
        {
            return;
        }

        double floorLower = peakLower * Math.Pow(10.0, JunctionConstants.PhaseFloorDb / 20.0);
        double floorUpper = peakUpper * Math.Pow(10.0, JunctionConstants.PhaseFloorDb / 20.0);

        // One segment's accumulated samples: the slope is taken inside it, never between two segments.
        var segmentHz = new List<double>(length);
        var segmentPhase = new List<double>(length);
        for (int i = 0; i <= length; i++)
        {
            bool usable = i < length && f[i] >= band.Lo && f[i] <= band.Hi &&
                          a[i].Magnitude >= floorLower && b[i].Magnitude >= floorUpper &&
                          a[i].Magnitude > 0.0 && b[i].Magnitude > 0.0;
            if (usable)
            {
                // The relative phase of the LOWER way over the UPPER one, as the design states it: arg(a/b) = arg(H_lower/H_upper).
                // With a pure delay per way the slope of this phase over ω is +(τ_b − τ_a), so the group delay the caller
                // reports is −dφ/dω = τ_a − τ_b: a POSITIVE reading means the lower way is LATER than the upper one, and a
                // negative one means it is earlier.
                double phase = RelativePhase(b[i], a[i]);
                double unwrapped = segmentPhase.Count == 0
                    ? phase
                    : segmentPhase[^1] + WrapToPi(phase - WrapToPi(segmentPhase[^1]));
                segmentHz.Add(f[i]);
                segmentPhase.Add(unwrapped);
                continue;
            }

            AccumulateSlopes(segmentHz, segmentPhase, samples);
            segmentHz.Clear();
            segmentPhase.Clear();
        }
    }

    /// <summary>
    /// The residual group delay of ONE SIDE (Req. 13.16), aggregated over every point of that side: each point's slope
    /// samples are pooled and summarised once, by median, median absolute deviation and largest magnitude. Unavailable,
    /// with the reason, when no point of the side supports an estimate.
    /// </summary>
    /// <param name="points">Each point's lower and upper way, on the same grid.</param>
    /// <param name="f">The frequencies, ascending.</param>
    /// <param name="band">The useful overlap, in Hz.</param>
    /// <exception cref="ArgumentNullException"><paramref name="points"/> or <paramref name="f"/> is null.</exception>
    public static ResidualGroupDelay ResidualGroupDelayMs(
        IReadOnlyList<(Complex[] Lower, Complex[] Upper)> points, IReadOnlyList<double> f, (double Lo, double Hi) band)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(f);

        var samples = new List<double>();
        for (int p = 0; p < points.Count; p++)
        {
            AppendSlopes(points[p].Lower, points[p].Upper, f, band, samples);
        }

        return samples.Count == 0
            ? ResidualGroupDelay.Unavailable(
                "A fase não sustenta a estimativa do atraso de grupo residual em nenhum ponto do lado.")
            : Summarize(samples);
    }

    /// <summary>The seven perturbations the robust null is measured under (Req. 13.10): delay in seconds, gain in dB.</summary>
    public static IReadOnlyList<(double DelaySeconds, double GainDb)> Perturbations { get; } = Array.AsReadOnly(new[]
    {
        (0.0, 0.0),
        (20e-6, 0.0),
        (-20e-6, 0.0),
        (0.0, 0.5),
        (0.0, -0.5),
        (15e-6, 0.35),
        (-15e-6, -0.35)
    });

    /// <summary>Δφ = arg(b·conj(a)) in (−180°, 180°], in radians.</summary>
    internal static double RelativePhase(Complex a, Complex b)
    {
        Complex ratio = b * Complex.Conjugate(a);
        if (!(ratio.Magnitude > 0.0))
        {
            return 0.0;
        }

        return Math.Atan2(ratio.Imaginary, ratio.Real);
    }

    internal static double WrapToPi(double radians)
    {
        while (radians > Math.PI)
        {
            radians -= Math.Tau;
        }
        while (radians <= -Math.PI)
        {
            radians += Math.Tau;
        }

        return radians;
    }

    // True when both ways carry a response and their relative phase is inside the window: a bin where either way has
    // nothing has no phase, so it is not "in phase".
    private static bool InPhase(Complex a, Complex b, double limit)
    {
        if (!(a.Magnitude > 0.0) || !(b.Magnitude > 0.0))
        {
            return false;
        }

        if (!double.IsFinite(a.Real) || !double.IsFinite(a.Imaginary) ||
            !double.IsFinite(b.Real) || !double.IsFinite(b.Imaginary))
        {
            return false;
        }

        return Math.Abs(RelativePhase(a, b)) <= limit;
    }

    // The local slope between neighbouring samples of ONE contiguous segment, −1000/(2π)·Δφ/Δf, appended per point.
    private static void AccumulateSlopes(List<double> hz, List<double> phase, List<double> samples)
    {
        for (int i = 1; i < hz.Count; i++)
        {
            double deltaF = hz[i] - hz[i - 1];
            if (!(deltaF > 0.0))
            {
                continue;
            }

            double slope = (phase[i] - phase[i - 1]) / deltaF;
            samples.Add(-1000.0 / Math.Tau * slope);
        }
    }

    // The audit's regression hook: the production aggregation, reachable with a hand-built sample list so a test can pin
    // the median of an EVEN count on the real arithmetic instead of recomputing it in the test. Internal: it is the
    // metric's own summary and has no meaning outside it.
    internal static ResidualGroupDelay SummarizeForTest(IReadOnlyList<double> samples) =>
        Summarize(new List<double>(samples));

    private static ResidualGroupDelay Summarize(List<double> samples)
    {
        if (samples.Count < 4)
        {
            return ResidualGroupDelay.Unavailable(
                "A fase não sustenta a estimativa do atraso de grupo residual.");
        }

        var sorted = new List<double>(samples);
        sorted.Sort();

        // The median and the median absolute deviation are TRUE medians: with an EVEN count the two central readings are
        // averaged. Taking only the upper central element (sorted[n/2]) biases both readings upward on every even sample —
        // the estimate drifts toward the later half of the slopes, which is a systematic error, not a rounding one.
        double median = MedianOfSorted(sorted);
        var deviations = new List<double>(sorted.Count);
        for (int i = 0; i < sorted.Count; i++)
        {
            deviations.Add(Math.Abs(sorted[i] - median));
        }

        deviations.Sort();
        double dispersion = MedianOfSorted(deviations);
        double worst = 0.0;
        for (int i = 0; i < sorted.Count; i++)
        {
            worst = Math.Max(worst, Math.Abs(sorted[i]));
        }

        return ResidualGroupDelay.Of(median, dispersion, worst);
    }

    // The median of an ascending list: the single central element for an odd count, the average of the two central ones for
    // an even count. Never the upper central element alone, which biases every even sample.
    private static double MedianOfSorted(List<double> sorted)
    {
        int middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : 0.5 * (sorted[middle - 1] + sorted[middle]);
    }
}

/// <summary>
/// The residual group delay between two ways in their useful overlap (Req. 13.16), in ms: the median, the median absolute
/// deviation and the largest magnitude of the local slope readings, or the reason the phase did not support an estimate.
/// </summary>
/// <param name="MedianMs">The median group delay, in ms.</param>
/// <param name="DispersionMs">The median absolute deviation of the readings, in ms.</param>
/// <param name="WorstMs">The largest magnitude of the readings, in ms.</param>
/// <param name="Reason">Why the estimate is unavailable, in Portuguese; null when it is available.</param>
public sealed record ResidualGroupDelay(double MedianMs, double DispersionMs, double WorstMs, string? Reason)
{
    /// <summary>True when the phase supported an estimate.</summary>
    public bool IsAvailable => Reason is null;

    /// <summary>An estimate of the median, dispersion and worst case, in ms.</summary>
    public static ResidualGroupDelay Of(double medianMs, double dispersionMs, double worstMs) =>
        new(medianMs, dispersionMs, worstMs, null);

    /// <summary>No estimate, with the reason in Portuguese.</summary>
    public static ResidualGroupDelay Unavailable(string reason) => new(double.NaN, double.NaN, double.NaN, reason);
}
