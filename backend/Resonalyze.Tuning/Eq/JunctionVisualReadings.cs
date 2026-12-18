using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;

namespace Resonalyze.Tuning.Eq;

/// <summary>
/// The junction's visual readings (T22.3, UX innovations #1, #2, #4 and #6): the ideal coherent sum <c>|A| + |B|</c> the
/// "lost energy shadow" is drawn against, the share of the reading window where the two ways hold within ±30°, the
/// electrical corner against the acoustic crossing the two really make, and how firmly the subwoofer is anchored at the
/// front. Every number is read from the same simulated spectra the metrics use, so a view can never disagree with them.
/// </summary>
/// <param name="IdealCoherentSumDb">The coherent ceiling <c>20·log10(|A| + |B|)</c> per frequency, as (Hz, dB) points.
/// It is the most the two ways could sum to with no phase loss at all, so the gap between it and the predicted sum is the
/// energy the alignment gives up.</param>
/// <param name="PhaseMatchPercent">The share of the reading window, in percent, where the two ways sit within
/// <see cref="PhaseWindowDeg"/> of each other.</param>
/// <param name="ElectricalCrossingHz">Where the two ways' ELECTRICAL corners meet, in Hz; NaN when the configuration states
/// no corners of both ways.</param>
/// <param name="AcousticCrossingHz">Where the two ways' measured responses actually cross, in Hz; NaN when they do not.</param>
/// <param name="FrontAnchor">How firmly the subwoofer is anchored at the front, in [0, 1].</param>
/// <param name="FrontAnchorReason">Why the anchor is what it is, in Portuguese; null when it is firm.</param>
public sealed record JunctionVisualReadings(
    IReadOnlyList<SignalPoint> IdealCoherentSumDb,
    double PhaseMatchPercent,
    double ElectricalCrossingHz,
    double AcousticCrossingHz,
    double FrontAnchor,
    string? FrontAnchorReason)
{
    /// <summary>The phase window the match is counted in, in degrees: the design's own ±30°.</summary>
    public const double PhaseWindowDeg = JunctionConstants.PhaseWindowDeg;

    /// <summary>The two ways' plants, as the visual readings are computed from them.</summary>
    /// <param name="Lower">The lower way's simulated spectrum.</param>
    /// <param name="Upper">The upper way's simulated spectrum.</param>
    public static JunctionVisualReadings Read(
        PointSpectrum lower,
        PointSpectrum upper,
        JunctionClass junction,
        double electricalCrossingHz = double.NaN)
    {
        ArgumentNullException.ThrowIfNull(lower);
        ArgumentNullException.ThrowIfNull(upper);
        ArgumentNullException.ThrowIfNull(junction);

        if (lower.Count != upper.Count)
        {
            throw new ArgumentException("As duas vias precisam estar na mesma grade.", nameof(upper));
        }

        var ideal = new SignalPoint[lower.Count];
        for (int i = 0; i < lower.Count; i++)
        {
            double a = Magnitude(lower.Values[i]);
            double b = Magnitude(upper.Values[i]);
            ideal[i] = new SignalPoint(
                lower.FrequenciesHz[i],
                a + b > 0.0 ? 20.0 * Math.Log10(a + b) : double.NaN);
        }

        int inPhase = 0;
        int counted = 0;
        double limit = PhaseWindowDeg * Math.PI / 180.0;
        for (int i = 0; i < lower.Count; i++)
        {
            double hz = lower.FrequenciesHz[i];
            if (hz < junction.CrossingWindow.Lo || hz > junction.CrossingWindow.Hi)
            {
                continue;
            }

            if (lower.Values[i] is not { } a || upper.Values[i] is not { } b)
            {
                continue;
            }

            if (a.Magnitude <= 0.0 || b.Magnitude <= 0.0)
            {
                continue;
            }

            counted++;
            double difference = Math.Abs(Wrap(Arg(a) - Arg(b)));
            if (difference <= limit)
            {
                inPhase++;
            }
        }

        double percent = counted > 0 ? 100.0 * inPhase / counted : 0.0;
        double acoustic = AcousticCrossing(lower, upper, junction);
        (double anchor, string? reason) = Anchor(lower, upper, acoustic, junction);

        return new JunctionVisualReadings(
            Array.AsReadOnly(ideal),
            percent,
            electricalCrossingHz,
            acoustic,
            anchor,
            reason);
    }

    /// <summary>
    /// Where the two ways' magnitudes cross, in Hz, on the class's own window: the first bin where the ordering of the two
    /// flips, refined by linear interpolation in log frequency. NaN when they never cross.
    /// </summary>
    public static double AcousticCrossing(
        PointSpectrum lower,
        PointSpectrum upper,
        JunctionClass junction)
    {
        ArgumentNullException.ThrowIfNull(lower);
        ArgumentNullException.ThrowIfNull(upper);
        ArgumentNullException.ThrowIfNull(junction);

        int previous = -1;
        double prior = 0.0;
        for (int i = 0; i < lower.Count; i++)
        {
            double hz = lower.FrequenciesHz[i];
            if (hz < junction.CrossingWindow.Lo || hz > junction.CrossingWindow.Hi)
            {
                continue;
            }

            double a = Magnitude(lower.Values[i]);
            double b = Magnitude(upper.Values[i]);
            if (!(a > 0.0) || !(b > 0.0))
            {
                // A bin where either way carries nothing is no reading: it breaks the walk rather than counting as a sign.
                previous = -1;
                continue;
            }

            double difference = 20.0 * Math.Log10(a) - 20.0 * Math.Log10(b);
            if (previous >= 0)
            {
                if (prior == 0.0)
                {
                    return lower.FrequenciesHz[previous];
                }

                if ((prior < 0.0) != (difference < 0.0))
                {
                    double lowHz = lower.FrequenciesHz[previous];
                    double fraction = Math.Abs(prior) / (Math.Abs(prior) + Math.Abs(difference));
                    return Math.Pow(10.0, Math.Log10(lowHz) + fraction * (Math.Log10(hz) - Math.Log10(lowHz)));
                }
            }

            previous = i;
            prior = difference;
        }

        return double.NaN;
    }

    /// <summary>
    /// How firmly the subwoofer is anchored at the front (UX innovation #6), in [0, 1]: the coherent sum has to hold near
    /// the crossing, the phase has to be locked across the window, and the acoustic crossing has to sit where the class
    /// expects it. A junction with a cycle skip or a crossing outside its own window cannot be anchored at all.
    /// </summary>
    public static (double Anchor, string? Reason) Anchor(
        PointSpectrum lower,
        PointSpectrum upper,
        double acousticCrossingHz,
        JunctionClass junction)
    {
        ArgumentNullException.ThrowIfNull(lower);
        ArgumentNullException.ThrowIfNull(upper);
        ArgumentNullException.ThrowIfNull(junction);

        if (!double.IsFinite(acousticCrossingHz))
        {
            return (0.0, "As duas vias não se cruzam, então o grave não tem como ser ancorado no painel.");
        }

        if (acousticCrossingHz < junction.CrossingWindow.Lo || acousticCrossingHz > junction.CrossingWindow.Hi)
        {
            return (0.0,
                $"O cruzamento acústico em {PtBr.Number(acousticCrossingHz, 0)} Hz está fora da janela da junção " +
                $"({PtBr.Number(junction.CrossingWindow.Lo, 0)}–{PtBr.Number(junction.CrossingWindow.Hi, 0)} Hz).");
        }

        int inPhase = 0;
        int counted = 0;
        double limit = PhaseWindowDeg * Math.PI / 180.0;
        for (int i = 0; i < lower.Count; i++)
        {
            double hz = lower.FrequenciesHz[i];
            if (hz < junction.CrossingWindow.Lo || hz > junction.CrossingWindow.Hi)
            {
                continue;
            }

            if (lower.Values[i] is not { } a || upper.Values[i] is not { } b ||
                a.Magnitude <= 0.0 || b.Magnitude <= 0.0)
            {
                continue;
            }

            counted++;
            if (Math.Abs(Wrap(Arg(a) - Arg(b))) <= limit)
            {
                inPhase++;
            }
        }

        double share = counted > 0 ? (double)inPhase / counted : 0.0;
        if (share >= 0.5)
        {
            return (Math.Min(1.0, share), null);
        }

        return (share,
            "A fase não está travada na janela da junção: o grave não pode ser dado como ancorado no painel.");
    }

    private static double Magnitude(Complex? value) =>
        value is { } complex && double.IsFinite(complex.Real) && double.IsFinite(complex.Imaginary)
            ? complex.Magnitude
            : 0.0;

    private static double Arg(Complex value) => Math.Atan2(value.Imaginary, value.Real);

    // Wrapped to (−π, π]: a difference of 350° is a difference of 10°.
    private static double Wrap(double radians)
    {
        double wrapped = radians % Math.Tau;
        if (wrapped > Math.PI)
        {
            wrapped -= Math.Tau;
        }
        else if (wrapped <= -Math.PI)
        {
            wrapped += Math.Tau;
        }

        return wrapped;
    }
}
