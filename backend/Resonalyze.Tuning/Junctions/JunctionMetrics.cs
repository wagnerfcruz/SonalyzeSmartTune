using System.Numerics;

namespace Resonalyze.Tuning.Junctions;

/// <summary>
/// The junction metrics (Req. 13.1–13.14): where two ways cross, how wide the band in which they stay in phase is, how
/// much the sum loses, how deep and how robust its dip is, and how well a group of points sums coherently. Every metric
/// works on a <see cref="PointSpectrum"/>, so the phase it reads is the junction's own and not the display smoothing's.
/// </summary>
public static class JunctionMetrics
{
    /// <summary>
    /// The crossing column (Req. 13.1): the first place the upper way's magnitude, in dB, drops below the lower way's
    /// inside [<paramref name="first"/>, <paramref name="last"/>]. A null or non-finite bin of either side is skipped. Null
    /// when the two never cross in the window.
    /// </summary>
    /// <exception cref="ArgumentNullException">A span is null.</exception>
    public static int? CrossingIndex(
        ReadOnlySpan<double> lowerDb, ReadOnlySpan<double> upperDb, int first, int last)
    {
        int count = Math.Min(lowerDb.Length, upperDb.Length);
        int start = Math.Max(0, first);
        int end = Math.Min(count - 1, last);
        for (int i = start; i <= end; i++)
        {
            double lower = lowerDb[i];
            double upper = upperDb[i];
            if (!double.IsFinite(lower) || !double.IsFinite(upper))
            {
                continue;
            }

            // The upper way is below the lower one from here on: that is where the two are equal, on this grid.
            if (upper < lower)
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>
    /// The Largura_30 (Req. 13.1, 13.12): how many octaves around <paramref name="crossing"/> the two ways stay within
    /// ±30° of each other — Δφ = arg(b·conj(a)) in (−180°, 180°] — walking out from the crossing while |Δφ| holds.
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
        if (Math.Abs(RelativePhase(a[crossing], b[crossing])) > limit)
        {
            return 0.0;
        }

        int left = crossing;
        while (left > 0 && Math.Abs(RelativePhase(a[left - 1], b[left - 1])) <= limit)
        {
            left--;
        }

        int right = crossing;
        while (right < count - 1 && Math.Abs(RelativePhase(a[right + 1], b[right + 1])) <= limit)
        {
            right++;
        }

        // The width is the number of points the phase holds over, one less than the count, over the points per octave.
        return (right - left) / JunctionConstants.PointsPerOctave;
    }

    /// <summary>
    /// The Perda_de_Soma (Req. 13.7): the mean of 20·log10(|a+b| / (|a|+|b|)) over [fx/√2, fx·√2]. Never above 0 dB,
    /// and 0 dB where the two ways are identical.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="f"/> is null.</exception>
    public static double SumLossDb(
        ReadOnlySpan<Complex> a, ReadOnlySpan<Complex> b, IReadOnlyList<double> f, double fx)
    {
        ArgumentNullException.ThrowIfNull(f);

        if (!(fx > 0.0))
        {
            return 0.0;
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

            double numerator = (a[i] + b[i]).Magnitude;
            double denominator = a[i].Magnitude + b[i].Magnitude;
            if (!(denominator > 0.0) || !(numerator > 0.0))
            {
                continue;
            }

            sum += 20.0 * Math.Log10(numerator / denominator);
            count++;
        }

        return count > 0 ? sum / count : 0.0;
    }

    /// <summary>
    /// The Vale (Req. 13.8): the worst deviation, in dB, of the summed response from the target over the class's dip band,
    /// after the offset fitted over its fitting band is removed. The fit band is the dip's fitting band CLIPPED to where
    /// both ways still carry the response — the fitting band of the design sits above the subwoofer's own low-pass, and a
    /// level fitted on the midbass's skirt alone would read a slope as a dip. NaN when no usable bin falls in either band.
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

        // The fitting band, clipped to where the sum is within 10 dB of its own peak: above the crossing the sum is the
        // midbass alone, rolling off at its high-pass skirt, and levelling on that skirt turns the skirt into a fake dip.
        double peak = 0.0;
        for (int i = 0; i < length; i++)
        {
            if (sum[i] is { } value && value.Magnitude > peak)
            {
                peak = value.Magnitude;
            }
        }

        double usableFloor = peak * Math.Pow(10.0, -10.0 / 20.0);
        double fitLow = junctionClass.DipFitBand.Lo;
        double fitHigh = junctionClass.DipFitBand.Hi;
        var deviations = new List<double>(length);
        double fitSum = 0.0;
        int fitCount = 0;
        for (int i = 0; i < length; i++)
        {
            double hz = f[i];
            if (hz < fitLow || hz > fitHigh)
            {
                continue;
            }

            if (sum[i] is { } value && targetDb[i] is { } target &&
                double.IsFinite(target) && value.Magnitude >= usableFloor && value.Magnitude > 0.0)
            {
                double db = 20.0 * Math.Log10(value.Magnitude);
                fitSum += db - target;
                fitCount++;
            }
        }


        double offset = fitCount > 0 ? fitSum / fitCount : 0.0;
        for (int i = 0; i < length; i++)
        {
            double hz = f[i];
            if (hz < junctionClass.DipBand.Lo || hz > junctionClass.DipBand.Hi)
            {
                continue;
            }

            if (sum[i] is { } value && targetDb[i] is { } target &&
                double.IsFinite(target) && value.Magnitude > 0.0)
            {
                double db = 20.0 * Math.Log10(value.Magnitude);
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
    /// (none, ±20 µs, ±0,5 dB, +15 µs/+0,35 dB and −15 µs/−0,35 dB), measured as 20·log10(|a+b′| / (|a|+|b′|)) on the bins
    /// within 20 dB of the band's maximum. Never above the unperturbed null.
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
            for (int i = 0; i < length; i++)
            {
                double hz = f[i];
                if (hz < band.Lo || hz > band.Hi)
                {
                    continue;
                }

                double level = a[i].Magnitude + b[i].Magnitude;
                if (!(level >= floor) || !(level > 0.0))
                {
                    continue;
                }

                Complex shifted = b[i] * Math.Pow(10.0, gainDb / 20.0) *
                    Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delaySeconds);
                double numerator = (a[i] + shifted).Magnitude;
                if (!(numerator > 0.0))
                {
                    continue;
                }

                double value = 20.0 * Math.Log10(numerator / (level * Math.Pow(10.0, gainDb / 20.0)));
                if (value < worst)
                {
                    worst = value;
                }
            }
        }

        return worst;
    }

    /// <summary>
    /// The coherent power sum over incoherent, in dB (Req. 13.11): for each group of points, 10·log10(Σ|m+w·e^(−jωs)|² /
    /// Σ(|m|²+|w|²)) averaged over [fx/√2, fx·√2], with <paramref name="shiftMs"/> the delay between the two ways. Never
    /// above 3.02 dB, and 0 dB where both ways carry the same magnitude.
    /// </summary>
    /// <param name="group">The points of one ear group: the left and the right way at each point.</param>
    /// <param name="f">The frequencies of the points.</param>
    /// <param name="shiftMs">The delay of the upper way relative to the lower one, in ms.</param>
    /// <param name="fx">The crossing frequency, in Hz.</param>
    /// <exception cref="ArgumentNullException"><paramref name="group"/> or <paramref name="f"/> is null.</exception>
    public static double PowerSumDb(
        IReadOnlyList<(Complex Lower, Complex Upper)> group, IReadOnlyList<double> f, double shiftMs, double fx)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(f);
        if (group.Count == 0 || !(fx > 0.0))
        {
            return 0.0;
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

            double coherent = 0.0;
            double incoherent = 0.0;
            for (int p = 0; p < group.Count; p++)
            {
                Complex upper = group[p].Upper *
                    Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * shiftMs / 1000.0);
                Complex sum = group[p].Lower + upper;
                coherent += sum.Magnitude * sum.Magnitude;
                incoherent += group[p].Lower.Magnitude * group[p].Lower.Magnitude +
                              upper.Magnitude * upper.Magnitude;
            }

            if (coherent > 0.0 && incoherent > 0.0)
            {
                ratioSum += 10.0 * Math.Log10(coherent / incoherent);
                bins++;
            }
        }

        return bins > 0 ? ratioSum / bins : 0.0;
    }

    /// <summary>
    /// The Margin of each delay (Req. 13.3, 13.11): the smallest worst-case width within the reach — max(0.10 ms, the
    /// profile's step) below 1 kHz and 0.02 ms above — never above the delay's own width, and equal to it for a flat
    /// sequence. On a plateau of equal Margins the plateau's centre is reported, which is stable under jitter.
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

        // On a plateau of the maximum, report the centre: the middle of the run of candidates that share the plateau's
        // value, so a one-tick jitter cannot move the recommendation to an edge.
        double best = double.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            best = Math.Max(best, minima[i]);
        }

        if (!double.IsFinite(best))
        {
            return minima;
        }

        for (int i = 0; i < count; i++)
        {
            if (Math.Abs(minima[i] - best) <= 1e-12)
            {
                int runStart = i;
                int runEnd = i;
                while (runEnd + 1 < count && Math.Abs(minima[runEnd + 1] - best) <= 1e-12)
                {
                    runEnd++;
                }

                int centre = (runStart + runEnd) / 2;
                minima[centre] = best;
                break;
            }
        }

        return minima;
    }

    /// <summary>
    /// The residual group delay between the two ways over the useful overlap (Req. 13.16): −1000/(2π) times the local
    /// slope of the unwrapped relative phase (rad/Hz), in ms. Bins with no value or no trustworthy phase are excluded
    /// before differentiation; with too little support the reading is unavailable, with the reason.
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

        int length = Math.Min(Math.Min(a.Length, b.Length), f.Count);
        var hz = new List<double>(length);
        var phase = new List<double>(length);
        double peak = 0.0;
        for (int i = 0; i < length; i++)
        {
            if (f[i] < band.Lo || f[i] > band.Hi)
            {
                continue;
            }

            double level = a[i].Magnitude + b[i].Magnitude;
            if (double.IsFinite(level) && level > peak)
            {
                peak = level;
            }
        }

        if (!(peak > 0.0))
        {
            return ResidualGroupDelay.Unavailable("Nenhuma das vias tem resposta na sobreposição útil.");
        }

        double floor = peak * Math.Pow(10.0, JunctionConstants.PhaseFloorDb / 20.0);
        double previous = double.NaN;
        double accumulator = 0.0;
        for (int i = 0; i < length; i++)
        {
            if (f[i] < band.Lo || f[i] > band.Hi)
            {
                continue;
            }

            double level = a[i].Magnitude + b[i].Magnitude;
            if (!(level >= floor) || !(a[i].Magnitude > 0.0) || !(b[i].Magnitude > 0.0))
            {
                previous = double.NaN;
                continue;
            }

            double raw = RelativePhase(a[i], b[i]);
            double unwrapped = double.IsNaN(previous) ? raw : accumulator + WrapToPi(raw - previous);
            accumulator = unwrapped;
            previous = raw;
            hz.Add(f[i]);
            phase.Add(unwrapped);
        }

        if (hz.Count < 8)
        {
            return ResidualGroupDelay.Unavailable(
                "A fase não é confiável em pontos suficientes da sobreposição útil.");
        }

        // The local slope between neighbouring samples, −1000/(2π)·Δφ/Δf, per point.
        var samples = new List<double>(hz.Count - 1);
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

        if (samples.Count < 4)
        {
            return ResidualGroupDelay.Unavailable(
                "A fase não sustenta a estimativa do atraso de grupo residual.");
        }

        samples.Sort();
        double median = samples[samples.Count / 2];
        var deviations = new List<double>(samples.Count);
        for (int i = 0; i < samples.Count; i++)
        {
            deviations.Add(Math.Abs(samples[i] - median));
        }

        deviations.Sort();
        double dispersion = deviations[deviations.Count / 2];
        double worst = 0.0;
        for (int i = 0; i < samples.Count; i++)
        {
            worst = Math.Max(worst, Math.Abs(samples[i]));
        }

        return ResidualGroupDelay.Of(median, dispersion, worst);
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
