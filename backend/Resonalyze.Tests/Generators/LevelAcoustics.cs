using System.Globalization;
using System.Numerics;
using System.Text;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tests.Generators;

/// <summary>
/// Independent oracles for the level planner's tests. Each one is computed another way than production does it — the shelf
/// through its complex transfer function instead of the closed-form magnitude, interpolation by a linear scan, band edges
/// from the ISO formula, energy means by integrating over ln f — so a test compares the code with physics, not with itself.
/// </summary>
public static class LevelAcoustics
{
    /// <summary>The analog RBJ low shelf evaluated through H(s) = A(s² + (√A/Q)s + A) / (As² + (√A/Q)s + 1), s = j f/fc.</summary>
    public static double ShelfDb(double frequencyHz, double boostDb, double cornerHz, double q = 0.70710678118654752)
    {
        double a = Math.Pow(10.0, boostDb / 40.0);
        var s = new Complex(0.0, frequencyHz / cornerHz);
        double damping = Math.Sqrt(a) / q;
        Complex h = a * ((s * s) + (damping * s) + a) / ((a * s * s) + (damping * s) + 1.0);
        return 20.0 * Math.Log10(h.Magnitude);
    }

    /// <summary>The parametric target as the requirement states it: shelf plus tilt, minus its value at 1 kHz.</summary>
    public static double ParametricDb(double frequencyHz, double boostDb, double tiltDbPerDecade, double cornerHz = 100.0) =>
        ShelfDb(frequencyHz, boostDb, cornerHz) + (tiltDbPerDecade * Math.Log10(frequencyHz / 1000.0)) -
        ShelfDb(1000.0, boostDb, cornerHz);

    /// <summary>Linear interpolation in ln f by a plain scan; null outside the points' span.</summary>
    public static double? InterpolateLogF(IReadOnlyList<double> hz, IReadOnlyList<double> db, double at)
    {
        if (at < hz[0] || at > hz[^1])
        {
            return null;
        }

        for (int i = 0; i < hz.Count; i++)
        {
            if (hz[i] == at)
            {
                return db[i];
            }

            if (i > 0 && hz[i] > at)
            {
                double t = Math.Log(at / hz[i - 1]) / Math.Log(hz[i] / hz[i - 1]);
                return db[i - 1] + ((db[i] - db[i - 1]) * t);
            }
        }

        return db[^1];
    }

    /// <summary>The ISO 266 base-10 third-octave band <paramref name="index"/> (0 = 20 Hz) as 10^((index + 13)/10), with
    /// edges at 10^((index + 12.5)/10) and 10^((index + 13.5)/10).</summary>
    public static (double Center, double Low, double High) IsoBand(int index) =>
        (Math.Pow(10.0, (index + 13) / 10.0), Math.Pow(10.0, (index + 12.5) / 10.0), Math.Pow(10.0, (index + 13.5) / 10.0));

    /// <summary>A REW-style "frequency level" text with round-trip numbers, optionally after header lines.</summary>
    public static string RewText(IReadOnlyList<double> hz, IReadOnlyList<double> db, params string[] headerLines)
    {
        var builder = new StringBuilder();
        foreach (string header in headerLines)
        {
            builder.Append(header).Append('\n');
        }

        for (int i = 0; i < hz.Count; i++)
        {
            builder.Append(hz[i].ToString("R", CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(db[i].ToString("R", CultureInfo.InvariantCulture))
                .Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>The analog RBJ peaking filter's level: |H|² = ((1 − Ω²)² + (AΩ/Q)²) / ((1 − Ω²)² + (Ω/(AQ))²).</summary>
    public static double PeakingDb(double frequencyHz, double centerHz, double gainDb, double q)
    {
        double a = Math.Pow(10.0, gainDb / 40.0);
        var s = new Complex(0.0, frequencyHz / centerHz);
        Complex h = ((s * s) + (s * (a / q)) + 1.0) / ((s * s) + (s / (a * q)) + 1.0);
        return 20.0 * Math.Log10(h.Magnitude);
    }

    /// <summary>A notch, |H|² = (1 − Ω²)² / ((1 − Ω²)² + (Ω/Q)²): a cancellation that reaches zero at its centre.</summary>
    public static double NotchPower(double frequencyHz, double centerHz, double q)
    {
        double w = frequencyHz / centerHz;
        double d = (1.0 - (w * w)) * (1.0 - (w * w));
        return d / (d + ((w / q) * (w / q)));
    }

    /// <summary>
    /// The level band from its definition (design C5), apart from the production code: the passband half an octave inside
    /// each electrical corner, cut to 20 Hz–20 kHz and to the target's coverage, and to 30–80 Hz for the subwoofer. When that
    /// is narrower than a third of an octave, the corners themselves with the same cuts, flagged as a fallback. A null band
    /// when nothing is left.
    /// </summary>
    public static ((double LowHz, double HighHz)? Band, bool Fallback) LevelBandOf(
        bool subwoofer, double? highPassHz, double? lowPassHz, double coverageLowHz = 20.0, double coverageHighHz = 20_000.0)
    {
        (double LowHz, double HighHz)? Within(double from, double to)
        {
            double low = Math.Max(Math.Max(20.0, coverageLowHz), from);
            double high = Math.Min(Math.Min(20_000.0, coverageHighHz), to);
            if (subwoofer)
            {
                low = Math.Max(30.0, low);
                high = Math.Min(80.0, high);
            }

            return low < high ? (low, high) : null;
        }

        double halfOctave = Math.Pow(2.0, 0.5);
        double from = highPassHz is { } hp ? hp * halfOctave : 0.0;
        double to = lowPassHz is { } lp ? lp / halfOctave : double.PositiveInfinity;
        if (Within(from, to) is { } guarded && Math.Log(guarded.HighHz / guarded.LowHz, 2.0) >= (1.0 / 3.0) - 1e-12)
        {
            return (guarded, false);
        }

        return (Within(highPassHz ?? 0.0, lowPassHz ?? double.PositiveInfinity), true);
    }

    /// <summary>The ISO bands, by index, that a level band owns: at least half of their 1/f weight, inside 20 Hz–20 kHz, lies
    /// in [<paramref name="lowHz"/>, <paramref name="highHz"/>].</summary>
    public static int[] OwnBandsOf(double lowHz, double highHz) => Enumerable.Range(0, 31).Where(n =>
    {
        (_, double low, double high) = IsoBand(n);
        low = Math.Max(low, 20.0);
        high = Math.Min(high, 20_000.0);
        double from = Math.Max(low, lowHz);
        double to = Math.Min(high, highHz);
        return to > from && Math.Log(to / from) >= (0.5 * Math.Log(high / low)) - 1e-12;
    }).ToArray();

    /// <summary>The energy mean of 10^(deviation/10) over [low, high] in ln f, by the midpoint rule on a fine grid.</summary>
    public static double EnergyMeanDb(Func<double, double> powerRatio, double lowHz, double highHz, int steps = 400_000)
    {
        double a = Math.Log(lowHz);
        double b = Math.Log(highHz);
        double sum = 0.0;
        for (int i = 0; i < steps; i++)
        {
            sum += powerRatio(Math.Exp(a + ((b - a) * (i + 0.5) / steps)));
        }

        return 10.0 * Math.Log10(sum / steps);
    }

    /// <summary>A linear-bin spectrum whose bin k at k·width has the magnitude 10^(level/20) and the given phase; a null
    /// level is a null bin, and bin 0 is always null.</summary>
    public static LevelSpectrum Spectrum(
        double binWidthHz, int count, Func<double, double?> levelDb, Func<double, double>? phaseRad = null)
    {
        var bins = new Complex?[count];
        for (int k = 1; k < count; k++)
        {
            double hz = k * binWidthHz;
            bins[k] = levelDb(hz) is { } db
                ? Complex.FromPolarCoordinates(Math.Pow(10.0, db / 20.0), phaseRad?.Invoke(hz) ?? 0.0)
                : null;
        }

        return new LevelSpectrum(binWidthHz, Array.AsReadOnly(bins));
    }

    /// <summary>A linear-bin spectrum with the given complex value per frequency; a null value is a null bin.</summary>
    public static LevelSpectrum ComplexSpectrum(double binWidthHz, int count, Func<double, Complex?> value)
    {
        var bins = new Complex?[count];
        for (int k = 1; k < count; k++)
        {
            bins[k] = value(k * binWidthHz);
        }

        return new LevelSpectrum(binWidthHz, Array.AsReadOnly(bins));
    }

    /// <summary>The median, by sorting.</summary>
    public static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.OrderBy(v => v).ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2.0;
    }

    /// <summary>A linear-bin spectrum with the given power ratio per frequency (0 allowed).</summary>
    public static LevelSpectrum PowerSpectrum(double binWidthHz, int count, Func<double, double> power)
    {
        var bins = new Complex?[count];
        for (int k = 1; k < count; k++)
        {
            bins[k] = new Complex(Math.Sqrt(power(k * binWidthHz)), 0.0);
        }

        return new LevelSpectrum(binWidthHz, Array.AsReadOnly(bins));
    }

    /// <summary>A device grid with the given output-gain range; the other facts are the STEG's.</summary>
    public static DeviceGrid Grid(double minDb, double maxDb, double stepDb) =>
        new(0.01, 20.0, new GainRange(minDb, maxDb, stepDb), 1.0,
            [new FilterFamilySlopes(CrossoverFilterFamily.LinkwitzRiley, [12, 24, 36, 48])], 192_000);

    /// <summary>Runs with <paramref name="name"/> as the thread's culture and restores the previous one.</summary>
    public static IDisposable Culture(string name) => new CultureScope(CultureInfo.GetCultureInfo(name));

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo previous;
        private readonly CultureInfo previousUi;

        public CultureScope(CultureInfo culture)
        {
            previous = CultureInfo.CurrentCulture;
            previousUi = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }

        public void Dispose()
        {
            CultureInfo.CurrentCulture = previous;
            CultureInfo.CurrentUICulture = previousUi;
        }
    }
}
