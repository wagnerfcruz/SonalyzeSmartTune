using System.Numerics;
using Resonalyze.Tuning.Junctions;

namespace Resonalyze.Tuning.Wizard;

internal sealed record RefinementPoint(string Id, PointSpectrum Low, PointSpectrum High, int Column)
{
    public double CrossingHz => Low.FrequenciesHz[Column];

    public static RefinementPoint? Read(string id, PointSpectrum low, PointSpectrum high, JunctionClass junction)
    {
        var f = low.FrequenciesHz;
        int first = 0, last = f.Count - 1;
        while (first <= last && f[first] < junction.CrossingWindow.Lo) first++;
        while (last >= first && f[last] > junction.CrossingWindow.Hi) last--;
        if (first >= last) return null;
        int? column = JunctionMetrics.CrossingIndex(low.MagnitudeDb(), high.MagnitudeDb(), first, last);
        return column is { } i && double.IsFinite(f[i]) ? new(id, low, high, i) : null;
    }

    public double Width(double shift)
    {
        var a = new Complex[Low.Count];
        var b = new Complex[a.Length];
        for (int i = 0; i < a.Length; i++)
        {
            a[i] = Low.Values[i] ?? Complex.Zero;
            b[i] = (High.Values[i] ?? Complex.Zero) *
                Complex.FromPolarCoordinates(1, -Math.Tau * Low.FrequenciesHz[i] * shift / 1000);
        }
        return JunctionMetrics.Width30Oct(a, b, Column);
    }

    public static Func<double, double> GroupPower(IReadOnlyList<RefinementPoint> readings)
    {
        var groups = readings.GroupBy(p => WizardPoints.EarGroupOf(p.Id) ?? "passageiro")
            .Select(group => (Data: new PowerSumGroup(group.Key,
                group.Select(p => p.Low.Values.ToArray()).ToArray(), group.Select(p => p.High.Values.ToArray()).ToArray()),
                Crossing: group.Select(p => p.CrossingHz).Order().ElementAt(group.Count() / 2))).ToArray();

        return shift => groups.Min(g => JunctionMetrics.PowerSumDb(g.Data, readings[0].Low.FrequenciesHz, shift, g.Crossing));
    }
}
