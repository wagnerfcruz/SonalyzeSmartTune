using FsCheck;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Projects;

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

/// <summary>One generated gain problem for Property 34: a gain range, channel levels over the target, the user's subwoofer
/// adjustment and the dead-channel threshold. A fifth of the cases force a cut beyond the range, a fifth put one channel far
/// below the others, and a fifth give one side of a pair a cut within half a step of the range's floor.</summary>
public sealed record GainCase(
    double MinDb,
    double MaxDb,
    double StepDb,
    ChannelLevel[] Levels,
    double SubAdjustDb,
    double DeadThresholdDb,
    bool ForcedClamp,
    string? DeadId);

/// <summary>One generated residual problem for Property 36: a target (parametric, or imported over the whole Grade_Log), a
/// channel's filters, a linear-bin layout, one offset per point, a delay for the phase, the band to move and by how much,
/// and the bands to blank out entirely or in part. Choices are resolved against the channel's own bands by the test.</summary>
public sealed record ResidualCase(
    bool ImportedTarget,
    double BoostDb,
    double TiltDbPerDecade,
    double[] TargetHz,
    double[] TargetDb,
    double? HighPassHz,
    double? LowPassHz,
    int SampleRateHz,
    int FftSize,
    double[] OffsetsDb,
    double DelayMs,
    int MovedChoice,
    double MoveDb,
    int[] BlankChoices,
    int[] PartialChoices);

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

    public static Arbitrary<GainCase> GainCases() =>
        (from step in Gen.Elements(0.1, 0.25, 0.5, 1.0)
         from min in Gen.Elements(-40.0, -30.0, -20.0, -12.0, -6.0)
         from max in Gen.Elements(0.0, 6.0)
         from pairs in Gen.Choose(1, 3)
         from withSub in Gen.Elements(true, false)
         from withMono in Gen.Elements(true, false)
         from levels in Gen.ListOf(8, Uniform(-8.0, 8.0))
         from adjust in Uniform(-9.0, 9.0)
         from scenario in Gen.Choose(0, 4)
         from victim in Gen.Choose(0, 7)
         from extra in Uniform(3.0, 10.0)
         from depth in Gen.OneOf(Gen.Constant(30.0), Uniform(30.0, 45.0))
         select Gains(step, min, max, pairs, withSub, withMono, levels.ToArray(), adjust, scenario, victim, extra, depth))
        .ToArbitrary();

    private static GainCase Gains(
        double step, double min, double max, int pairs, bool withSub, bool withMono, double[] levels, double adjust,
        int scenario, int victim, double extra, double depth)
    {
        (string Id, ChannelRole Role, ChannelSide Side)[] all =
        [
            ("tw-l", ChannelRole.Tweeter, ChannelSide.Left), ("tw-r", ChannelRole.Tweeter, ChannelSide.Right),
            ("mid-l", ChannelRole.Midrange, ChannelSide.Left), ("mid-r", ChannelRole.Midrange, ChannelSide.Right),
            ("mb-l", ChannelRole.Midbass, ChannelSide.Left), ("mb-r", ChannelRole.Midbass, ChannelSide.Right),
        ];
        var channels = all.Take(2 * pairs).ToList();
        if (withSub)
        {
            channels.Add(("sub", ChannelRole.Subwoofer, ChannelSide.Mono));
        }

        if (withMono)
        {
            channels.Add(("mid-c", ChannelRole.Midrange, ChannelSide.Mono));
        }

        var result = channels.Select((c, i) => new ChannelLevel(c.Id, c.Role, c.Side, levels[i])).ToArray();
        int target = victim % result.Length;
        double loudestOfOthers = result.Where((_, i) => i != target).Select(l => l.LevelOverTargetDb).DefaultIfEmpty(0.0).Max();
        bool forced = scenario == 0;
        string? deadId = null;
        double threshold = 30.0;
        if (forced)
        {
            result[target] = result[target] with { LevelOverTargetDb = result.Max(l => l.LevelOverTargetDb) - min + extra };
            threshold = 1_000.0;
        }
        else if (scenario == 1 && result.Length > 1)
        {
            result[target] = result[target] with { LevelOverTargetDb = loudestOfOthers - depth };
            deadId = result[target].ChannelId;
        }
        else if (scenario == 4)
        {
            // One side of a pair needs a cut within half a step of the floor: R + |floor| + v, |v| ≤ half a step. It is above
            // R, so R stays; nobody is left out, so the channel that sets R stays live however deep the floor is.
            double applied = Math.Clamp(adjust, -6.0, 6.0);
            double reference = result.Min(l => l.LevelOverTargetDb - (l.Role == ChannelRole.Subwoofer ? applied : 0.0));
            int side = (2 * (victim % pairs)) + (victim / pairs % 2);
            double v = (((extra - 3.0) / 7.0) - 0.5) * step;
            result[side] = result[side] with { LevelOverTargetDb = reference - min + v };
            threshold = 1_000.0;
        }

        return new GainCase(min, max, step, result, adjust, threshold, forced, deadId);
    }

    public static Arbitrary<ResidualCase> ResidualCases() =>
        (from imported in Gen.Elements(true, false)
         from boost in Uniform(0.0, 15.0)
         from tilt in Uniform(-6.0, 2.0)
         from targetCount in Gen.Choose(2, 30)
         from targetInner in Gen.ListOf(targetCount, LogUniform(16.0, 23_000.0))
         from targetLevels in Gen.ListOf(targetCount + 2, Uniform(-15.0, 15.0))
         from hpKind in Gen.Choose(0, 2)
         from hp in LogUniform(40.0, 400.0)
         from lpKind in Gen.Choose(0, 2)
         from lp in LogUniform(2_000.0, 16_000.0)
         from rate in Gen.Elements(48_000, 96_000)
         from size in Gen.Elements(16_384, 32_768)
         from pointCount in Gen.Choose(1, 5)
         from offsets in Gen.ListOf(pointCount, Uniform(-20.0, 20.0))
         from delay in Uniform(0.0, 20.0)
         from moved in Gen.Choose(0, 1_000)
         from magnitude in Uniform(0.5, 12.0)
         from negative in Gen.Elements(true, false)
         from blankCount in Gen.Choose(0, 2)
         from blanks in Gen.ListOf(blankCount, Gen.Choose(0, 1_000))
         from partialCount in Gen.Choose(0, 3)
         from partials in Gen.ListOf(partialCount, Gen.Choose(0, 1_000))
         select Residual(imported, boost, tilt, targetInner.ToArray(), targetLevels.ToArray(),
             hpKind == 0 ? null : hp, lpKind == 0 ? null : lp, rate, size, offsets.ToArray(), delay, moved,
             negative ? -magnitude : magnitude, blanks.ToArray(), partials.ToArray()))
        .ToArbitrary();

    private static ResidualCase Residual(
        bool imported, double boost, double tilt, double[] inner, double[] levels, double? hp, double? lp, int rate, int size,
        double[] offsets, double delay, int moved, double move, int[] blanks, int[] partials)
    {
        var hz = new List<double> { 15.0, 1_000.0, 24_000.0 };
        hz.AddRange(inner);
        hz.Sort();
        var distinct = new List<double>();
        foreach (double f in hz)
        {
            if (distinct.Count == 0 || f > distinct[^1] * 1.0005)
            {
                distinct.Add(f);
            }
        }

        distinct[^1] = 24_000.0;
        double[] db = distinct.Select((_, i) => levels[i % levels.Length]).ToArray();
        return new ResidualCase(imported, boost, tilt, distinct.ToArray(), db, hp, lp, rate, size, offsets, delay, moved,
            move, blanks, partials);
    }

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
