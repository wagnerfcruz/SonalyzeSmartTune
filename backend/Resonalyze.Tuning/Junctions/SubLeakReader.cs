using Resonalyze.Tuning.Curves;

namespace Resonalyze.Tuning.Junctions;

/// <summary>The subwoofer's and the midbass's simulated spectra at ONE physical microphone point (Req. 15). The leak is a
/// per-point difference, so the two ways are kept paired by the point they were measured at — never reduced to a side's
/// median first.</summary>
/// <param name="Sub">The subwoofer's spectrum at this point.</param>
/// <param name="Mid">The midbass's spectrum at the SAME point.</param>
public readonly record struct LeakPoint(PointSpectrum Sub, PointSpectrum Mid);

/// <summary>
/// The subwoofer's leak into the midbass's own band (Req. 15), read the one way both the solver and the diagnosis read it:
/// the sub minus the midbass at 100·k Hz and at the worst bin of [125·k, 200·k] Hz, with k = max(1, fx/65).
/// <para>
/// The order of the aggregation is part of the rule, not an implementation detail. The difference is taken per PHYSICAL
/// POINT first; only then does each side collapse to the spatial median of its own points; only then does the worst side
/// decide. Reducing each way to a median before subtracting computes a different quantity, and the two disagree in both
/// directions: a sub that peaks at one point while the midbass peaks at another reads as a deep leak by the per-point rule
/// and as a clean car by the median-of-medians one. The worst side is the side with the LARGEST reading (a ratio in dB
/// nearer to 0 leaks more), never the smallest, so one side's clean reading can never hide the other's.
/// </para>
/// </summary>
public static class SubLeakReader
{
    /// <summary>
    /// Reads the leak from per-side, per-point spectra.
    /// </summary>
    /// <param name="sides">One list per side, each holding the pairs of the SAME point; sides with no points are skipped.
    /// A side's reading is the spatial median over its own points.</param>
    /// <param name="junction">The junction class, for the crossing window the anchor falls back to.</param>
    /// <param name="measuredCrossingHz">The measured acoustic crossing, in Hz; non-finite falls back to the window's
    /// centre.</param>
    /// <returns>The reading of the worst side; <see cref="LeakReading.Unavailable"/> when no side has a usable point.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sides"/> or <paramref name="junction"/> is null.</exception>
    public static LeakReading Read(
        IReadOnlyList<IReadOnlyList<LeakPoint>> sides, JunctionClass junction, double measuredCrossingHz)
    {
        ArgumentNullException.ThrowIfNull(sides);
        ArgumentNullException.ThrowIfNull(junction);

        // The anchor k is read at the MEASURED acoustic crossing, and only falls back to the window's centre when the two
        // ways do not cross at all (Req. 15).
        double fx = double.IsFinite(measuredCrossingHz)
            ? measuredCrossingHz
            : (junction.CrossingWindow.Lo + junction.CrossingWindow.Hi) / 2.0;
        double k = Math.Max(1.0, fx / JunctionConstants.LeakAnchorHz);
        double pointHz = JunctionConstants.LeakPointMultiple * k;
        double bandLow = JunctionConstants.LeakBandLowMultiple * k;
        double bandHigh = JunctionConstants.LeakBandHighMultiple * k;

        double worstPoint = double.NegativeInfinity;
        double worstBand = double.NegativeInfinity;
        double bandWorstHz = double.NaN;
        bool any = false;
        foreach (IReadOnlyList<LeakPoint> side in sides)
        {
            if (side is null || side.Count == 0)
            {
                continue;
            }

            var pointValues = new List<double>(side.Count);
            var bandValues = new List<double>(side.Count);
            var bandFrequencies = new List<double>(side.Count);
            foreach (LeakPoint point in side)
            {
                // The difference is taken AT THIS POINT, before any median: the two ways must describe the same
                // microphone, or the ratio compares two different seats.
                pointValues.Add(SubMinusMidDb(point.Sub, point.Mid, pointHz));

                // The worst bin of the band at this point: the leak is judged by the frequency the sub reaches furthest
                // into the midbass's band, which is the LARGEST ratio in dB (−10 dB leaks more than −40 dB).
                double bandWorst = double.NegativeInfinity;
                double bandWorstAt = double.NaN;
                for (int i = 0; i < point.Sub.Count; i++)
                {
                    double hz = point.Sub.FrequenciesHz[i];
                    if (hz < bandLow || hz > bandHigh)
                    {
                        continue;
                    }

                    double value = SubMinusMidDb(point.Sub, point.Mid, hz);
                    if (double.IsFinite(value) && value > bandWorst)
                    {
                        bandWorst = value;
                        bandWorstAt = hz;
                    }
                }

                bandValues.Add(bandWorst);
                bandFrequencies.Add(bandWorstAt);
            }

            // The spatial median of the side: one microphone that happens to sit in a null must not decide the side alone.
            double sidePoint = Median(pointValues);
            if (double.IsFinite(sidePoint))
            {
                worstPoint = any ? Math.Max(worstPoint, sidePoint) : sidePoint;
                any = true;
            }

            double sideBand = Median(bandValues);
            if (double.IsFinite(sideBand))
            {
                if (!double.IsFinite(worstBand) || sideBand > worstBand)
                {
                    worstBand = sideBand;
                    bandWorstHz = Median(bandFrequencies);
                }
            }
        }

        if (!any || !double.IsFinite(worstPoint))
        {
            return LeakReading.Unavailable("Não há resposta suficiente para medir o vazamento do sub.");
        }

        bool leaks = worstPoint > JunctionConstants.LeakDb || worstBand > JunctionConstants.UpperLeakDb;

        // The anchor the reading is stated at: the frequency of the worst bin actually evaluated, in Hz — the k factor is
        // an internal scale, never a frequency to show.
        double anchorHz = double.IsFinite(bandWorstHz) ? bandWorstHz : pointHz;
        return new LeakReading(worstPoint, worstBand, anchorHz, leaks, null);
    }

    /// <summary>The sub over the midbass at <paramref name="hz"/>, in dB; NaN where either has no reading.</summary>
    private static double SubMinusMidDb(PointSpectrum sub, PointSpectrum mid, double hz)
    {
        double subDb = ValueAt(sub, hz);
        double midDb = ValueAt(mid, hz);
        return double.IsFinite(subDb) && double.IsFinite(midDb) ? subDb - midDb : double.NaN;
    }

    // The grid value at `hz`, interpolated linearly in log frequency; NaN where a neighbour has none.
    private static double ValueAt(PointSpectrum spectrum, double hz)
    {
        if (spectrum.Count == 0)
        {
            return double.NaN;
        }

        int above = -1;
        for (int i = 0; i < spectrum.Count; i++)
        {
            if (spectrum.FrequenciesHz[i] >= hz)
            {
                above = i;
                break;
            }
        }

        if (above < 0)
        {
            above = spectrum.Count - 1;
        }

        if (above == 0 || spectrum.FrequenciesHz[above] == hz)
        {
            return spectrum[above].MagnitudeDb;
        }

        double high = spectrum.FrequenciesHz[above];
        double low = spectrum.FrequenciesHz[above - 1];
        double lowDb = spectrum[above - 1].MagnitudeDb;
        double highDb = spectrum[above].MagnitudeDb;
        if (!(low > 0.0) || !(high > low) || !double.IsFinite(lowDb) || !double.IsFinite(highDb))
        {
            return double.NaN;
        }

        double fraction = (Math.Log(hz) - Math.Log(low)) / (Math.Log(high) - Math.Log(low));
        return lowDb + fraction * (highDb - lowDb);
    }

    private static double Median(List<double> values)
    {
        var sorted = new List<double>(values.Count);
        foreach (double value in values)
        {
            if (double.IsFinite(value))
            {
                sorted.Add(value);
            }
        }

        if (sorted.Count == 0)
        {
            return double.NaN;
        }

        sorted.Sort();
        int middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : 0.5 * (sorted[middle - 1] + sorted[middle]);
    }
}