using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Synthetic;
using Resonalyze.Tests.Generators;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Req. 15.6 (design ArrivalRead): a role's arrival is the crest of the direct sound read in the role's own band, through
/// the role's own gate — never the subwoofer's four-estimator verdict, whose spread over a role's narrow band measures the
/// band's own lobe width rather than the capture. The sub's verdict keeps its own contract (Req. 14.4).
/// </summary>
public sealed class ArrivalReadTests
{
    [Fact]
    public void EveryRole_ReadsItsOwnBandCrest_WithTheGateItsDesignFixes()
    {
        // A clean onset at a whole sample: the zero-phase mask makes the band-limited lobe symmetric about it, so the crest
        // IS the flight time and the reading must land on it for every role, in each role's own band.
        int rate = SyntheticJunction.ProcessorRate;
        const double arrivalMs = 12.0;
        IReadOnlyList<double> impulse = ImpulseAt(rate, arrivalMs);

        foreach (ChannelRole role in new[]
                 {
                     ChannelRole.Subwoofer, ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter, ChannelRole.Rear
                 })
        {
            double read = CrossoverPlanner.ReadArrivalMs(impulse, rate, role);
            Assert.True(double.IsFinite(read), $"{role} read no arrival from a clean onset");
            Assert.Equal(arrivalMs, read, 6);
        }
    }

    [Fact]
    public void TheSubsBandStillReadsThroughItsOwnThirtyMillisecondGate()
    {
        // The sub band must stay the design's 30–100 Hz through the 30 ms gate, the same window the triangulation reads.
        int rate = SyntheticJunction.ProcessorRate;
        var (lo, hi) = CrossoverPlanner.ArrivalBandOf(ChannelRole.Midbass);
        Assert.Equal((200.0, 800.0), (lo, hi));
        Assert.Equal(5.0, CrossoverPlanner.ArrivalGateMs, 9);
        Assert.Equal((30.0, 100.0), ArrivalTriangulation.Band);
        Assert.Equal(30.0, ArrivalTriangulation.GateMs, 9);
    }

    [Fact]
    public void ASilentOrEmptyCaptureCarriesNoArrival()
    {
        int rate = SyntheticJunction.ProcessorRate;

        Assert.Equal(double.NaN, CrossoverPlanner.ReadArrivalMs(Array.Empty<double>(), rate, ChannelRole.Midbass));
        Assert.Equal(double.NaN, CrossoverPlanner.ReadArrivalMs(new double[4], rate, ChannelRole.Midbass));
        Assert.Equal(double.NaN,
            CrossoverPlanner.ReadArrivalMs(new double[65_536], rate, ChannelRole.Midrange));
    }

    [Fact]
    public void TheSubsOwnTriangulationStillJudgesByItsFourEstimators()
    {
        // A clean onset read in the sub's 30–100 Hz band is a lobe several milliseconds wide, so its two leading edges sit
        // well before its crest: the spread of the four estimators passes 0.15 ms and the verdict stays "mal-posto" (Req. 14.4).
        int rate = SyntheticJunction.ProcessorRate;
        ArrivalReading sub = ArrivalTriangulation.Read(ImpulseAt(rate, 12.0), rate);

        Assert.Equal(ArrivalVerdict.PoorlyPlaced, sub.Verdict);
        Assert.True(sub.SpreadMs > JunctionConstants.TriangulationSpreadMs, $"spread {sub.SpreadMs:F3} ms");
        Assert.True(double.IsNaN(sub.PeakMs), "a poorly placed sub carries no arrival value");

        // The same capture in a band that resolves its onset agrees across the four estimators and stays "confiável".
        ArrivalReading wide = ArrivalTriangulation.Read(ImpulseAt(rate, 12.0), rate, band: (200.0, 16_000.0));
        Assert.Equal(ArrivalVerdict.Reliable, wide.Verdict);
        Assert.InRange(wide.SpreadMs, 0.0, JunctionConstants.TriangulationSpreadMs);
        Assert.InRange(wide.PeakMs, 12.0 - 0.5, 12.0 + 0.5);
    }

    [Fact]
    public void ARoleArrivalSurvivesTheSpreadItsOwnBandProduces()
    {
        // The regression: over 200–800 Hz the four-estimator spread of a clean onset is about 1/Δf — roughly 1.7 ms, far
        // above the sub's 0.15 ms limit — which used to make every front way read "mal-posto". The role arrival reads the
        // crest regardless, and the same capture still reports the spread the sub's own verdict is judged by.
        int rate = SyntheticJunction.ProcessorRate;
        IReadOnlyList<double> impulse = ImpulseAt(rate, 12.0);

        double spread = ArrivalTriangulation.Read(impulse, rate, CrossoverPlanner.ArrivalBandOf(ChannelRole.Midbass),
            CrossoverPlanner.ArrivalGateMs).SpreadMs;
        Assert.True(spread > JunctionConstants.TriangulationSpreadMs, $"the band's own spread is {spread:F3} ms");

        double midbass = CrossoverPlanner.ReadArrivalMs(impulse, rate, ChannelRole.Midbass);
        Assert.Equal(12.0, midbass, 6);
    }

    private static IReadOnlyList<double> ImpulseAt(int sampleRateHz, double arrivalMs)
    {
        int onset = (int)Math.Round(sampleRateHz * arrivalMs / 1000.0);
        var impulse = new double[65_536];
        impulse[onset] = 1.0;
        return impulse;
    }
}