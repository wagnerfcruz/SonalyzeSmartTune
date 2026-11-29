using FsCheck;
using Resonalyze.Tuning.Junctions;

namespace Resonalyze.Tests.Generators;

/// <summary>A pair of complex responses on a shared grid, with a crossing column, as Property 23 reads them.</summary>
/// <param name="Lower">The lower way's response.</param>
/// <param name="Upper">The upper way's response.</param>
/// <param name="Frequencies">The grid, ascending, the same length.</param>
/// <param name="Crossing">The column the width and the metrics read around.</param>
public sealed record MetricPairCase(
    System.Numerics.Complex[] Lower,
    System.Numerics.Complex[] Upper,
    double[] Frequencies,
    int Crossing);

/// <summary>One delay sequence with its worst widths and the reach, as Property 24 reads them.</summary>
public sealed record MarginCase(int[] DelayTicks, double[] WorstWidth, int ReachTicks);

/// <summary>One list of candidates, as Property 25 orders them.</summary>
public sealed record RankingCase(IReadOnlyList<RankedCandidate> Candidates);

/// <summary>A sub solve request, its search grid and the profile, as Property 26 and 27 read them.</summary>
public sealed record SubSolveCase(
    double SubLpHz,
    double MidHpHz,
    int PointsPerSide,
    double MidDelayMs,
    double SubGainDb,
    double MidGainDb);

/// <summary>
/// Generators of Properties 23–27 (Req. 13.1–13.14, 14.5–14.7, 14.11, 14.13): pairs of responses on a decision grid,
/// delay sequences with widths, candidate lists, and sub-junction geometries whose crossovers and levels cover the design's
/// ranges.
/// </summary>
public static class JunctionGenerators
{
    private static readonly double GridLow = 20.0;
    private static readonly double GridHigh = 400.0;

    public static Arbitrary<MetricPairCase> MetricPairs() =>
        Arb.From(
            from firstMagnitude in Gen.Choose(-40, 0)
            from secondMagnitude in Gen.Choose(-40, 0)
            from firstPhase in Gen.Choose(-180, 180)
            from secondPhase in Gen.Choose(-180, 180)
            from crossingFraction in Gen.Choose(20, 80)
            select MakeMetricPair(
                firstMagnitude, secondMagnitude, firstPhase, secondPhase, crossingFraction));

    public static Arbitrary<MarginCase> Margins() =>
        Arb.From(
            from count in Gen.Choose(3, 9)
            from reach in Gen.Choose(1, 12)
            from delays in Gen.ArrayOf(count, Gen.Choose(0, 200))
            from widths in Gen.ArrayOf(count, Gen.Choose(0, 400))
            select new MarginCase(delays, widths.Select(value => value / 100.0).ToArray(), reach));

    public static Arbitrary<RankingCase> Rankings() =>
        Arb.From(
            from count in Gen.Choose(1, 7)
            from candidates in Gen.ArrayOf(count, Candidate())
            select new RankingCase(candidates
                .Select((candidate, index) => candidate with { Key = $"c{index}" })
                .ToArray()));

    public static Arbitrary<SubSolveCase> SubSolves() =>
        Arb.From(
            from subLp in Gen.Choose(50, 100)
            from midHp in Gen.Choose(50, 100)
            from points in Gen.Choose(1, 3)
            from delay in Gen.Choose(-40, 40)
            from subGain in Gen.Choose(-3, 3)
            from midGain in Gen.Choose(-3, 3)
            select new SubSolveCase(subLp, midHp, points, delay / 100.0 * 10.0, subGain, midGain));

    private static Gen<RankedCandidate> Candidate() =>
        from delay in Gen.Choose(-200, 200)
        from invert in Arb.Generate<bool>()
        from margin in Gen.Choose(0, 400)
        from worst in Gen.Choose(0, 60)
        from median in Gen.Choose(0, 60)
        from loss in Gen.Choose(-300, 0)
        from dip in Gen.Choose(-700, 0)
        from meets in Arb.Generate<bool>()
        select new RankedCandidate(
            "c", delay, invert, margin / 100.0, worst / 10.0, median / 10.0, loss / 100.0, dip / 100.0, meets);

    private static MetricPairCase MakeMetricPair(
        int firstMagnitudeDb, int secondMagnitudeDb, int firstPhaseDeg, int secondPhaseDeg, int crossingFraction)
    {
        // The grid is 96 points per octave from 20 to 400 Hz; the crossing is a fraction of the way along.
        double ratio = Math.Pow(2.0, 1.0 / JunctionConstants.PointsPerOctave);
        int count = 1;
        for (double cursor = GridLow; cursor <= GridHigh; cursor *= ratio)
        {
            count++;
        }

        var frequencies = new double[count];
        var lower = new System.Numerics.Complex[count];
        var upper = new System.Numerics.Complex[count];
        double value = GridLow;
        int crossing = Math.Clamp(count * crossingFraction / 100, 1, count - 2);
        for (int i = 0; i < count; i++)
        {
            frequencies[i] = value;
            // Below the crossing the upper way is stronger; above it, weaker. Both carry the generated magnitudes and
            // phases, so the width and the null read a genuine pair rather than a ramp.
            double slope = i < crossing ? 1.0 : -1.0;
            double firstDb = firstMagnitudeDb + slope * 6.0;
            double secondDb = secondMagnitudeDb - slope * 6.0;
            lower[i] = System.Numerics.Complex.FromPolarCoordinates(
                Math.Pow(10.0, firstDb / 20.0), firstPhaseDeg * Math.PI / 180.0);
            upper[i] = System.Numerics.Complex.FromPolarCoordinates(
                Math.Pow(10.0, secondDb / 20.0), secondPhaseDeg * Math.PI / 180.0);
            value *= ratio;
        }

        return new MetricPairCase(lower, upper, frequencies, crossing);
    }
}
