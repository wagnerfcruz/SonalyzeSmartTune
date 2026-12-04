using FsCheck.Xunit;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Property 33 (Req. 3.4, 3.6): the "Ambos" preset's worst case is the minimum over the union of the driver's and the
/// passenger's points, it never exceeds either seat's own worst case, and the driver's reported loss is his reading under
/// his own preset minus his reading under "Ambos". The oracle is the requirement's own arithmetic, written out here from
/// the raw tables, never read back from the evaluator.
/// </summary>
public sealed class ListeningPresetPropertyTests
{
    // Feature: car-audio-alignment-wizard, Property 33: Pior caso do preset Ambos
    // **Validates: Requirements 3.4, 3.6**
    [Property(MaxTest = 100)]
    public void TheBothPresetIsTheWorstCaseOverTheUnion(int seed)
    {
        IReadOnlyList<string> driverPoints = ListeningPresetEvaluator.DriverPoints;
        IReadOnlyList<string> passengerPoints = ListeningPresetEvaluator.PassengerPoints;

        // A drawn table over the driver's nine points and the passenger's three, for BOTH presets: the driver's preset's
        // readings are irrelevant at the passenger's points and vice versa, which the oracle must not rely on.
        var driverPreset = new Dictionary<string, PointMetrics>(StringComparer.Ordinal);
        var bothPreset = new Dictionary<string, PointMetrics>(StringComparer.Ordinal);
        foreach (string point in driverPoints.Concat(passengerPoints))
        {
            driverPreset[point] = new PointMetrics(point, Draw(seed, point, 1), Draw(seed, point, 2));
            bothPreset[point] = new PointMetrics(point, Draw(seed, point, 3), Draw(seed, point, 4));
        }

        // The tables genuinely differ per point, so the minima are real and not one repeated value.
        Assert.True(bothPreset.Values.Select(m => m.MarginOct).Distinct().Count() > 1,
            "the drawn table has one repeated margin, so the minimum would be trivial");

        (ListeningPreset driver, ListeningPreset? both) = ListeningPresetEvaluator.Evaluate(
            "sub-midbass", driverPreset, bothPreset, hasPassenger: true);

        Assert.NotNull(both);

        // 1. "Ambos" is the minimum over the union, computed here from the raw table.
        double expectedBothMargin = Math.Min(
            driverPoints.Min(point => bothPreset[point].MarginOct),
            passengerPoints.Min(point => bothPreset[point].MarginOct));
        double expectedBothLoss = Math.Min(
            driverPoints.Min(point => bothPreset[point].SumLossDb),
            passengerPoints.Min(point => bothPreset[point].SumLossDb));

        Assert.Equal(expectedBothMargin, both!.WorstMarginOct, 12);
        Assert.Equal(expectedBothLoss, both.WorstSumLossDb, 12);

        // 2. The union's minimum can only be at or below EACH seat's own minimum over the SAME table: adding points cannot
        //    raise a minimum. This is the "nunca passam das de cada banco" clause, checked separately for the driver's
        //    points and the passenger's points — a bug that used only the driver's side would pass without the second.
        double bothOverDriverPoints = driverPoints.Min(point => bothPreset[point].MarginOct);
        double bothOverPassengerPoints = passengerPoints.Min(point => bothPreset[point].MarginOct);
        Assert.True(both.WorstMarginOct <= bothOverDriverPoints + 1e-12);
        Assert.True(both.WorstMarginOct <= bothOverPassengerPoints + 1e-12);
        Assert.True(both.WorstSumLossDb <= driverPoints.Min(point => bothPreset[point].SumLossDb) + 1e-12);
        Assert.True(both.WorstSumLossDb <= passengerPoints.Min(point => bothPreset[point].SumLossDb) + 1e-12);

        // 3. The driver's preset reads ONLY the driver's points: it ignores pa1–pa3 entirely, even though the table carries
        //    them. A reading that swept the union would be lower than the driver's own minimum.
        Assert.Equal(driverPoints.Min(point => driverPreset[point].MarginOct), driver.WorstMarginOct, 12);
        Assert.Equal(driverPoints.Min(point => driverPreset[point].SumLossDb), driver.WorstSumLossDb, 12);

        // 4. The driver's loss is his own reading under his preset minus his own reading under "Ambos" (Req. 3.6), both
        //    recomputed on the driver's points.
        Assert.NotNull(both.DriverLossPerJunction);
        DriverLoss loss = Assert.Single(both.DriverLossPerJunction!);
        Assert.Equal("sub-midbass", loss.Junction);

        double driverUnderPresetMargin = driverPoints.Min(point => driverPreset[point].MarginOct);
        double driverUnderPresetLoss = driverPoints.Min(point => driverPreset[point].SumLossDb);
        double driverUnderBothMargin = driverPoints.Min(point => bothPreset[point].MarginOct);
        double driverUnderBothLoss = driverPoints.Min(point => bothPreset[point].SumLossDb);

        Assert.Equal(driverUnderPresetMargin - driverUnderBothMargin, loss.MarginLossOct, 12);
        Assert.Equal(driverUnderPresetLoss - driverUnderBothLoss, loss.SumLossDeltaDb, 12);
    }

    /// <summary>
    /// A point with no reading never counts as perfect: when the passenger's points are absent from the table, "Ambos"
    /// reads only the driver's points — a position nobody measured is skipped, not taken as 0 dB of loss (Req. 3.4). And
    /// with no passenger points at all, "Ambos" cannot be computed and the driver's preset is all there is (Req. 3.7).
    /// </summary>
    // Feature: car-audio-alignment-wizard, Property 33: Pior caso do preset Ambos
    // **Validates: Requirements 3.4, 3.7**
    [Property(MaxTest = 100)]
    public void AnUnmeasuredPassengerPointIsSkippedAndNeverScoresAsPerfect(int seed)
    {
        var driverPreset = new Dictionary<string, PointMetrics>(StringComparer.Ordinal);
        var bothPreset = new Dictionary<string, PointMetrics>(StringComparer.Ordinal);

        // Only the driver's points carry readings in BOTH tables; the passenger's points are simply absent.
        foreach (string point in ListeningPresetEvaluator.DriverPoints)
        {
            driverPreset[point] = new PointMetrics(point, Draw(seed, point, 5), Draw(seed, point, 6));
            bothPreset[point] = new PointMetrics(point, Draw(seed, point, 7), Draw(seed, point, 8));
        }

        (_, ListeningPreset? both) = ListeningPresetEvaluator.Evaluate(
            "midbass-mid", driverPreset, bothPreset, hasPassenger: true);

        Assert.NotNull(both);

        // The unmeasured pa1–pa3 do not enter the minimum; the worst case is over the points that DO have a reading.
        Assert.Equal(
            ListeningPresetEvaluator.DriverPoints.Min(p => bothPreset[p].MarginOct), both!.WorstMarginOct, 12);
        Assert.True(both.WorstMarginOct < 0.6 - 1e-9,
            "a min over measured points must reflect the draws, not a 0 dB pass an unmeasured point would fake");
    }

    // Without the passenger's points "Ambos" cannot be computed, and the driver's preset is all there is (Req. 3.7).
    [Fact]
    public void WithoutPassengerPointsThereIsNoBothPreset()
    {
        var driverPreset = new Dictionary<string, PointMetrics>(StringComparer.Ordinal);
        foreach (string point in ListeningPresetEvaluator.DriverPoints)
        {
            driverPreset[point] = new PointMetrics(point, 0.2, -1.0);
        }

        (ListeningPreset driver, ListeningPreset? both) = ListeningPresetEvaluator.Evaluate(
            "sub-midbass", driverPreset, driverPreset, hasPassenger: false);

        Assert.Null(both);
        Assert.Equal(0.2, driver.WorstMarginOct, 12);
        Assert.Null(driver.DriverLossPerJunction);
    }

    // A deterministic draw in a realistic range: margins in [0, 0.6] octaves, losses in [−12, 0] dB, distinct per point and
    // per stream, so the minima are real ones and not one repeated value.
    private static double Draw(int seed, string point, int stream)
    {
        ulong hash = 1469598103934665603UL;
        foreach (char c in point)
        {
            hash = (hash ^ c) * 1099511628211UL;
        }

        hash = (hash ^ (ulong)(uint)seed) * 1099511628211UL;
        hash = (hash ^ (ulong)stream) * 1099511628211UL;
        double unit = (hash % 1_000_003UL) / 1_000_003.0;
        return stream is 1 or 3 or 5 or 7 ? unit * 0.6 : -12.0 * unit;
    }
}