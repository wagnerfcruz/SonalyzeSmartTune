using System.Numerics;
using Resonalyze.Tuning.Junctions;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Req. 15 / 19.5: the order of the leak's aggregation. The rule is the sub minus the midbass at the SAME physical point,
/// each side collapsing to the spatial median of those differences, and only then the worst side deciding. Computing the
/// median of the sub and the median of the midbass separately and subtracting them afterwards is a DIFFERENT quantity, and
/// the two disagree in both directions — the cases below are the counterexamples that prove it, stated as arithmetic on
/// spectra a car could really produce.
/// </summary>
public sealed class SubLeakReaderTests
{
    private const int Rate = 48_000;

    // A crossing below 65 Hz pins k = max(1, fx/65) to exactly 1, so the point is read at 100 Hz and the band is
    // [125, 200] Hz. Without it the anchor would fall back to the window's centre, 117.5 Hz, and k would be 1.81.
    private const double CrossingHz = 60.0;

    // The counterexample for the POINT reading. At the reference point the sub is [-38, -25, -12] dB and the midbass is
    // [0, -6, 0] dB across the three points. The per-point differences are -38, -19 and -12 dB, whose median is -19 dB —
    // past the -24 dB limit, so the sub leaks. Reducing each way first would take median(sub) - median(mid) =
    // -25 - 0 = -25 dB, which passes the limit: the same car, the opposite verdict.
    [Fact]
    public void ThePointReadingIsTheMedianOfThePerPointDifferences()
    {
        double[] grid = { 100.0 };
        LeakPoint[] points =
        {
            new(Point(grid, -38.0), Point(grid, 0.0)),
            new(Point(grid, -25.0), Point(grid, -6.0)),
            new(Point(grid, -12.0), Point(grid, 0.0))
        };

        LeakReading reading = Read(points);

        Assert.Equal(-19.0, reading.PointDb, 6);
        Assert.True(
            reading.Leaks,
            $"a leitura por ponto é {reading.PointDb} dB; mediana do sub menos mediana do midbass daria -25 dB e " +
            "deixaria passar o vazamento");
    }

    // The counterexample that separates the two rules on the BAND. Each point peaks at -20 dB at a DIFFERENT frequency and
    // sits at -40 dB at the other two. The per-point rule takes each point's own worst bin (-20 dB at every point) and
    // medians them to -20 dB — a leak past the -30 dB band limit. Reducing each way to its median first gives a flat
    // -40 dB curve, whose worst bin is -40 dB — a clean pass. The same car, two opposite verdicts.
    [Fact]
    public void TheBandReadingIsTheMedianOfThePerPointWorstBins_NotTheWorstBinOfTheMedians()
    {
        double[] grid = { 125.0, 150.0, 180.0 };
        PointSpectrum mid = Point(grid, 0.0, 0.0, 0.0);
        LeakPoint[] points =
        {
            new(Point(grid, -20.0, -40.0, -40.0), mid),
            new(Point(grid, -40.0, -20.0, -40.0), mid),
            new(Point(grid, -40.0, -40.0, -20.0), mid)
        };

        LeakReading reading = Read(points);

        Assert.Equal(-20.0, reading.WorstBandDb, 6);
        Assert.True(
            reading.Leaks,
            $"o pior bin por ponto fica em {reading.WorstBandDb} dB; reduzir cada via à mediana antes de subtrair " +
            "acharia -40 dB e deixaria passar o vazamento");
    }

    // The worst SIDE decides, and the worst side is the LARGER reading: -10 dB leaks far more than -40 dB. A clean left
    // side must never hide a leaking right side.
    [Fact]
    public void TheWorstSideIsTheLargestReading_NotTheSmallest()
    {
        double[] grid = { 100.0 };
        PointSpectrum sub = Point(grid, -30.0);
        var sides = new[]
        {
            new[] { new LeakPoint(sub, Point(grid, 0.0)) },
            new[] { new LeakPoint(sub, Point(grid, -10.0)) }
        };

        LeakReading reading = SubLeakReader.Read(sides, JunctionClass.Bass, CrossingHz);

        // The right side reads -20 dB (the sub 30 dB down against a midbass already 10 dB down), the left -30 dB.
        Assert.Equal(-20.0, reading.PointDb, 6);
        Assert.True(reading.Leaks, "o lado que vaza decide, mesmo com o outro lado limpo");
    }

    // A side with no point at all is skipped, and a run with no usable point at all is Unavailable — never a clean pass.
    [Fact]
    public void NoUsablePointIsUnavailable_NotACleanPass()
    {
        LeakReading reading = SubLeakReader.Read(
            Array.Empty<IReadOnlyList<LeakPoint>>(), JunctionClass.Bass, CrossingHz);

        Assert.False(double.IsFinite(reading.PointDb));
        Assert.False(reading.Leaks);
        Assert.False(string.IsNullOrWhiteSpace(reading.Reason));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------------

    private static LeakReading Read(params LeakPoint[] points) => SubLeakReader.Read(
        new[] { (IReadOnlyList<LeakPoint>)Array.AsReadOnly(points) }, JunctionClass.Bass, CrossingHz);

    // One way's spectrum on the given grid, from magnitudes in dB (0 dB = unity amplitude).
    private static PointSpectrum Point(IReadOnlyList<double> grid, params double[] magnitudesDb)
    {
        Assert.Equal(grid.Count, magnitudesDb.Length);
        var values = new Complex?[grid.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = Complex.FromPolarCoordinates(Math.Pow(10.0, magnitudesDb[i] / 20.0), 0.0);
        }

        return new PointSpectrum(Array.AsReadOnly(grid.ToArray()), Array.AsReadOnly(values), Rate);
    }
}