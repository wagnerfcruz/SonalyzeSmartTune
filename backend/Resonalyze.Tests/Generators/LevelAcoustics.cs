using System.Globalization;
using System.Numerics;
using System.Text;
using Resonalyze.Dsp;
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
