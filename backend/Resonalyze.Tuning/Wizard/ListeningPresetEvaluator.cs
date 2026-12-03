using Resonalyze.Tuning.Junctions;

namespace Resonalyze.Tuning.Wizard;

/// <summary>One junction's metrics at ONE microphone point, as the "Ambos" evaluator reads them.</summary>
/// <param name="PointId">The point the metrics were read at.</param>
/// <param name="MarginOct">The Margin at that point, in octaves.</param>
/// <param name="SumLossDb">The Perda_de_Soma at that point, in dB.</param>
public sealed record PointMetrics(string PointId, double MarginOct, double SumLossDb);

/// <summary>The worst-case metrics of one listening position, plus what the driver loses when both seats are served.</summary>
/// <param name="WorstMarginOct">The minimum Margin over the position's points (Req. 3.4).</param>
/// <param name="WorstSumLossDb">The minimum Perda_de_Soma over the position's points; the worst loss is the smallest
/// value, which is the deepest loss.</param>
/// <param name="DriverLossPerJunction">For the "Ambos" evaluation, the driver's own loss per junction; null otherwise.</param>
public sealed record ListeningPreset(
    double WorstMarginOct,
    double WorstSumLossDb,
    IReadOnlyList<DriverLoss>? DriverLossPerJunction);

/// <summary>
/// The "Ambos" preset's worst case (Property 33, Req. 3.4, 3.6): the driver's preset reads only p1–p9, the "Ambos" preset
/// reads the worst case over the union of p1–p9 and pa1–pa3, and the driver's loss per junction is his own metrics under
/// his preset minus his own metrics under "Ambos". Pure arithmetic over the per-point readings, so the property is checked
/// without running the solver.
/// </summary>
public static class ListeningPresetEvaluator
{
    /// <summary>The driver's own points, p1–p9.</summary>
    public static IReadOnlyList<string> DriverPoints { get; } = Array.AsReadOnly(new[]
    {
        "p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9"
    });

    /// <summary>The passenger's points, pa1–pa3.</summary>
    public static IReadOnlyList<string> PassengerPoints { get; } = Array.AsReadOnly(new[] { "pa1", "pa2", "pa3" });

    /// <summary>
    /// The worst case over <paramref name="points"/>: the minimum Margin and the minimum Perda_de_Soma among the points
    /// whose readings are finite. NaN when no point carries a reading, so a position nobody measured never reads as perfect.
    /// </summary>
    /// <param name="points">The per-point readings of one junction.</param>
    public static (double WorstMarginOct, double WorstSumLossDb) Worst(
        IReadOnlyDictionary<string, PointMetrics> points, IReadOnlyList<string> allowed)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(allowed);

        double worstMargin = double.PositiveInfinity;
        double worstLoss = double.PositiveInfinity;
        bool any = false;
        foreach (string point in allowed)
        {
            if (!points.TryGetValue(point, out PointMetrics? metrics))
            {
                continue;
            }

            if (double.IsFinite(metrics.MarginOct))
            {
                any = true;
                worstMargin = Math.Min(worstMargin, metrics.MarginOct);
            }

            if (double.IsFinite(metrics.SumLossDb))
            {
                any = true;
                worstLoss = Math.Min(worstLoss, metrics.SumLossDb);
            }
        }

        return any ? (worstMargin, worstLoss) : (double.NaN, double.NaN);
    }

    /// <summary>
    /// Evaluates one junction at the driver's preset and at "Ambos": the driver's preset over <see cref="DriverPoints"/>,
    /// "Ambos" over the union of the driver's points and the passenger's, and the driver's loss as his own reading under
    /// the two (Req. 3.4, 3.6).
    /// </summary>
    /// <param name="junction">The junction's id.</param>
    /// <param name="driverPresetPoints">The per-point readings under the DRIVER's preset, over the union's points.</param>
    /// <param name="bothPresetPoints">The per-point readings under the "AMBOS" preset, over the union's points.</param>
    /// <param name="hasPassenger">Whether the passenger's pa1–pa3 were measured. Without them "Ambos" cannot be computed.</param>
    public static (ListeningPreset Driver, ListeningPreset? Both) Evaluate(
        string junction,
        IReadOnlyDictionary<string, PointMetrics> driverPresetPoints,
        IReadOnlyDictionary<string, PointMetrics> bothPresetPoints,
        bool hasPassenger)
    {
        ArgumentNullException.ThrowIfNull(driverPresetPoints);
        ArgumentNullException.ThrowIfNull(bothPresetPoints);

        (double driverMargin, double driverLoss) = Worst(driverPresetPoints, DriverPoints);
        var driver = new ListeningPreset(driverMargin, driverLoss, DriverLossPerJunction: null);
        if (!hasPassenger)
        {
            return (driver, null);
        }

        var union = new List<string>(DriverPoints.Count + PassengerPoints.Count);
        union.AddRange(DriverPoints);
        union.AddRange(PassengerPoints);

        // The driver's own readings are the same points in both presets; his loss is what the "Ambos" optimisation took
        // away from him at HIS OWN points.
        (double bothMargin, double bothLoss) = Worst(bothPresetPoints, union);
        (double driverUnderBothMargin, double driverUnderBothLoss) = Worst(bothPresetPoints, DriverPoints);
        (double driverUnderPresetMargin, double driverUnderPresetLoss) = Worst(driverPresetPoints, DriverPoints);

        var loss = new DriverLoss(
            junction,
            driverUnderPresetMargin - driverUnderBothMargin,
            driverUnderPresetLoss - driverUnderBothLoss);

        return (driver, new ListeningPreset(bothMargin, bothLoss, new[] { loss }));
    }
}
