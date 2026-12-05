using FsCheck;

namespace Resonalyze.Tests.Generators;

/// <summary>One generated target for Property 35: a parametric one (boost, tilt, two frequencies above 2 kHz) or an
/// imported one (its breakpoints, which always span 1 kHz and more than an octave, with a sharp kink near 1 kHz).</summary>
public sealed record TargetCase(
    bool Parametric,
    double BoostDb,
    double TiltDbPerDecade,
    double HighF1Hz,
    double HighF2Hz,
    double[] PointsHz,
    double[] PointsDb,
    string Name);

/// <summary>FsCheck generators of the level planner's properties.</summary>
public static class LevelGenerators
{
    private const int Resolution = 1_000_000;

    private static readonly string[] Names =
    [
        "Alvo João",
        "Curva\nquebrada",
        "  espaços nas pontas  ",
        "Harman (-3 dB)",
        "Impulse Response data saved by REW alvo",
        "",
    ];

    public static Arbitrary<TargetCase> TargetCases() =>
        (from parametric in Gen.Elements(true, false)
         from sample in parametric ? ParametricCase() : ImportedCase()
         select sample).ToArbitrary();

    private static Gen<TargetCase> ParametricCase() =>
        from boost in Uniform(0.0, 15.0)
        from tilt in Uniform(-6.0, 2.0)
        from f1 in LogUniform(2_000.0, 15_000.0)
        from ratio in LogUniform(1.05, 20_000.0 / 2_000.0)
        from name in Gen.Elements(Names)
        select new TargetCase(true, boost, tilt, f1, Math.Min(20_000.0, f1 * ratio), [], [], name);

    private static Gen<TargetCase> ImportedCase() =>
        from low in LogUniform(10.0, 450.0)
        from high in LogUniform(2_000.0, 24_000.0)
        from count in Gen.Choose(1, 58)
        from inner in Gen.ListOf(count, LogUniform(10.0, 24_000.0))
        from kinkHz in LogUniform(970.0, 1_030.0)
        from levels in Gen.ListOf(count + 3, Uniform(-40.0, 40.0))
        from name in Gen.Elements(Names)
        select Imported(low, high, inner.ToArray(), kinkHz, levels.ToArray(), name);

    // Ascending, strictly distinct breakpoints from low to high with the kink near 1 kHz among them.
    private static TargetCase Imported(double low, double high, double[] inner, double kinkHz, double[] levels, string name)
    {
        var hz = new List<double> { low, high, kinkHz };
        hz.AddRange(inner.Where(f => f > low && f < high));
        hz.Sort();
        var distinct = new List<double>();
        foreach (double f in hz)
        {
            if (distinct.Count == 0 || f > distinct[^1] * 1.0005)
            {
                distinct.Add(f);
            }
        }

        if (distinct[^1] < high)
        {
            distinct[^1] = high;
        }

        var db = new double[distinct.Count];
        for (int i = 0; i < db.Length; i++)
        {
            db[i] = levels[i % levels.Length];
        }

        return new TargetCase(false, 0.0, 0.0, 0.0, 0.0, distinct.ToArray(), db, name);
    }

    private static Gen<double> Uniform(double low, double high) =>
        Gen.Choose(0, Resolution).Select(step => low + ((high - low) * step / Resolution));

    private static Gen<double> LogUniform(double low, double high) =>
        Uniform(Math.Log(low), Math.Log(high)).Select(Math.Exp);
}
