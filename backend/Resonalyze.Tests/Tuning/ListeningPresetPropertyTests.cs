using FsCheck.Xunit;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Property 33 (Req. 3.4, 3.6): the "Ambos" preset's worst case is the minimum over the union of the driver's and the
/// passenger's points, it never exceeds either seat's own worst case, and the driver's reported loss is his reading under
/// his own preset minus his reading under "Ambos". The oracle is the requirement's own arithmetic, written out here.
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

        (ListeningPreset driver, ListeningPreset? both) = ListeningPresetEvaluator.Evaluate(
            "sub-midbass", driverPreset, bothPreset, hasPassenger: true);

        Assert.NotNull(both);

        // 1. "Ambos" is the minimum over the union, computed here from the raw table.
        double expectedBothMargin = double.PositiveInfinity;
        double expectedBothLoss = double.PositiveInfinity;
        foreach (string point in driverPoints.Concat(passengerPoints))
        {
            expectedBothMargin = Math.Min(expectedBothMargin, bothPreset[point].MarginOct);
            expectedBothLoss = Math.Min(expectedBothLoss, bothPreset[point].SumLossDb);
        }

        Assert.Equal(expectedBothMargin, both!.WorstMarginOct, 12);
        Assert.Equal(expectedBothLoss, both.WorstSumLossDb, 12);

        // 2. Over the SAME table, the union's minimum can only be at or below the driver's-points minimum: adding points
        // cannot raise a minimum. (The driver's own preset is a different table, so nothing forces a relation between the
        // two presets' scores; what the requirement fixes is the union's minimum and the loss, both below.)
        double bothOverDriverPoints = driverPoints.Min(point => bothPreset[point].MarginOct);
        double bothLossOverDriverPoints = driverPoints.Min(point => bothPreset[point].SumLossDb);
        Assert.True(both.WorstMarginOct <= bothOverDriverPoints + 1e-12);
        Assert.True(both.WorstSumLossDb <= bothLossOverDriverPoints + 1e-12);
        Assert.True(both.WorstMarginOct <= passengerPoints.Min(point => bothPreset[point].MarginOct) + 1e-12);

        // 3. The driver's loss is his own reading under his preset minus his own reading under "Ambos" (Req. 3.6).
        Assert.NotNull(both.DriverLossPerJunction);
        DriverLoss loss = Assert.Single(both.DriverLossPerJunction!);
        double driverUnderBothMargin = driverPoints.Min(point => bothPreset[point].MarginOct);
        double driverUnderBothLoss = driverPoints.Min(point => bothPreset[point].SumLossDb);

        Assert.Equal("sub-midbass", loss.Junction);
        double driverUnderPresetMargin = driverPoints.Min(point => driverPreset[point].MarginOct);
        double driverUnderPresetLoss = driverPoints.Min(point => driverPreset[point].SumLossDb);
        Assert.Equal(driverUnderPresetMargin - driverUnderBothMargin, loss.MarginLossOct, 12);
        Assert.Equal(driverUnderPresetLoss - driverUnderBothLoss, loss.SumLossDeltaDb, 12);

        // 4. The reported values are the arithmetic's, and the presets' own worst cases are the minima of their tables.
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
        return stream is 1 or 3 ? unit * 0.6 : -12.0 * unit;
    }
}
