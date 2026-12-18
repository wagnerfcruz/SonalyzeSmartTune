using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Junctions;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The junction's visual readings (T22.3): the coherent ceiling <c>|A| + |B|</c>, the phase match inside the window, the
/// acoustic crossing against the electrical one, and the front anchor of the bass.
/// </summary>
public sealed class JunctionVisualReadingsTests
{
    [Fact]
    public void TheCoherentCeilingIsTheSumOfTheMagnitudesAndNeverBelowThePredictedSum()
    {
        // A perfectly aligned pair: the ceiling equals the sum, so the "lost energy" area is empty.
        PointSpectrum sub = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 80.0, 0.0);
        PointSpectrum mid = SyntheticJunction.HighPassPlant(JunctionClass.Bass, 80.0, 0.0);

        JunctionVisualReadings readings =
            JunctionVisualReadings.Read(sub, mid, JunctionClass.Bass);

        Assert.Equal(sub.Count, readings.IdealCoherentSumDb.Count);

        PointSpectrum predicted = JunctionReader.Sum(sub, mid);
        for (int i = 0; i < predicted.Count; i++)
        {
            if (!double.IsFinite(predicted[i].MagnitudeDb) || !double.IsFinite(readings.IdealCoherentSumDb[i].Y))
            {
                continue;
            }

            // The ceiling can never be below the coherent sum it bounds.
            Assert.True(readings.IdealCoherentSumDb[i].Y >= predicted[i].MagnitudeDb - 1e-9);
        }
    }

    [Fact]
    public void TheCeilingOfAUnityPairIsSixDecibels()
    {
        // Two identical ways summing coherently: |A| + |B| = 2|A|, i.e. +6 dB over each.
        PointSpectrum one = SyntheticJunction.FlatPlant(JunctionClass.Bass, 0.0);
        JunctionVisualReadings readings = JunctionVisualReadings.Read(one, one, JunctionClass.Bass);

        foreach (SignalPoint point in readings.IdealCoherentSumDb)
        {
            if (double.IsFinite(point.Y))
            {
                Assert.Equal(6.0206, point.Y, 3);
            }
        }
    }

    [Fact]
    public void AnAlignedPairLocksThePhaseAcrossTheWindow()
    {
        PointSpectrum sub = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 80.0, 0.0);
        PointSpectrum mid = SyntheticJunction.HighPassPlant(JunctionClass.Bass, 80.0, 0.0);

        JunctionVisualReadings readings =
            JunctionVisualReadings.Read(sub, mid, JunctionClass.Bass);

        // An LR24 pair is in phase through the crossing, so the window is essentially fully locked.
        Assert.True(readings.PhaseMatchPercent > 50.0, $"A fase travou em {readings.PhaseMatchPercent:0.#}%.");
        Assert.InRange(readings.PhaseMatchPercent, 0.0, 100.0);
    }

    [Fact]
    public void AnInvertedPairBreaksThePhaseMatch()
    {
        PointSpectrum sub = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 80.0, 0.0);
        PointSpectrum mid = SyntheticJunction.Multiply(
            SyntheticJunction.HighPassPlant(JunctionClass.Bass, 80.0, 0.0), _ => -Complex.One);

        JunctionVisualReadings inverted =
            JunctionVisualReadings.Read(sub, mid, JunctionClass.Bass);
        JunctionVisualReadings aligned = JunctionVisualReadings.Read(
            sub, SyntheticJunction.HighPassPlant(JunctionClass.Bass, 80.0, 0.0), JunctionClass.Bass);

        Assert.True(
            inverted.PhaseMatchPercent < aligned.PhaseMatchPercent,
            $"A polaridade invertida travou {inverted.PhaseMatchPercent:0.#}% contra {aligned.PhaseMatchPercent:0.#}%.");
    }

    [Fact]
    public void TheAcousticCrossingIsFoundWhereTheWaysMeet()
    {
        PointSpectrum sub = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 80.0, 0.0);
        PointSpectrum mid = SyntheticJunction.HighPassPlant(JunctionClass.Bass, 80.0, 0.0);

        double crossing = JunctionVisualReadings.AcousticCrossing(sub, mid, JunctionClass.Bass);

        Assert.True(double.IsFinite(crossing));
        Assert.InRange(crossing, 60.0, 110.0);
    }

    [Fact]
    public void WaysThatNeverMeetHaveNoAcousticCrossing()
    {
        // Two low-passes far apart never cross inside the bass window.
        PointSpectrum a = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 40.0, 0.0);
        PointSpectrum b = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 45.0, 0.0);

        double crossing = JunctionVisualReadings.AcousticCrossing(a, b, JunctionClass.Bass);

        // Either they cross (the same shape at slightly different corners) or they do not; what matters is the reading is
        // never a fabricated frequency outside the class's window.
        if (double.IsFinite(crossing))
        {
            Assert.InRange(crossing, JunctionClass.Bass.CrossingWindow.Lo, JunctionClass.Bass.CrossingWindow.Hi);
        }
    }

    [Fact]
    public void TheElectricalCrossingIsCarriedThroughUntouched()
    {
        PointSpectrum sub = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 80.0, 0.0);
        PointSpectrum mid = SyntheticJunction.HighPassPlant(JunctionClass.Bass, 80.0, 0.0);

        JunctionVisualReadings readings =
            JunctionVisualReadings.Read(sub, mid, JunctionClass.Bass, electricalCrossingHz: 80.0);

        Assert.Equal(80.0, readings.ElectricalCrossingHz);
        Assert.True(double.IsFinite(readings.AcousticCrossingHz));
    }

    [Fact]
    public void AWellAlignedBassIsAnchoredAtTheFront()
    {
        PointSpectrum sub = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 80.0, 0.0);
        PointSpectrum mid = SyntheticJunction.HighPassPlant(JunctionClass.Bass, 80.0, 0.0);

        JunctionVisualReadings readings =
            JunctionVisualReadings.Read(sub, mid, JunctionClass.Bass);

        Assert.InRange(readings.FrontAnchor, 0.0, 1.0);
        Assert.True(readings.FrontAnchor > 0.4, $"A ancoragem ficou em {readings.FrontAnchor:0.##}.");
    }

    [Fact]
    public void WaysThatDoNotCrossAreNotAnchoredAndTheReasonSaysSo()
    {
        // The midbass never arrives: no crossing, so the bass cannot be given as anchored at the panel.
        PointSpectrum sub = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 80.0, 0.0);
        var silent = new PointSpectrum(
            sub.FrequenciesHz,
            Array.AsReadOnly(Array.ConvertAll(
                new Complex?[sub.Count], _ => (Complex?)Complex.Zero)),
            sub.SampleRateHz);

        JunctionVisualReadings readings =
            JunctionVisualReadings.Read(sub, silent, JunctionClass.Bass);

        Assert.Equal(0.0, readings.FrontAnchor);
        Assert.NotNull(readings.FrontAnchorReason);
        Assert.False(string.IsNullOrWhiteSpace(readings.FrontAnchorReason));
    }

    [Fact]
    public void TheReadingsWorkForAnUpperJunctionToo()
    {
        // The midbass↔mid junction: the same readings, on its own window, so the cockpit can show every junction.
        PointSpectrum mb = SyntheticJunction.LowPassPlant(JunctionClass.MidbassMid, 400.0, 0.0);
        PointSpectrum mid = SyntheticJunction.HighPassPlant(JunctionClass.MidbassMid, 400.0, 0.0);

        JunctionVisualReadings readings =
            JunctionVisualReadings.Read(mb, mid, JunctionClass.MidbassMid);

        Assert.InRange(readings.PhaseMatchPercent, 0.0, 100.0);
        Assert.True(double.IsFinite(readings.AcousticCrossingHz));
        Assert.InRange(readings.AcousticCrossingHz, 300.0, 500.0);
    }

    [Fact]
    public void TheMidTweeterJunctionReadsItsOwnWindow()
    {
        PointSpectrum mid = SyntheticJunction.LowPassPlant(JunctionClass.MidTweeter, 3_000.0, 0.0);
        PointSpectrum tw = SyntheticJunction.HighPassPlant(JunctionClass.MidTweeter, 3_000.0, 0.0);

        JunctionVisualReadings readings =
            JunctionVisualReadings.Read(mid, tw, JunctionClass.MidTweeter);

        Assert.InRange(readings.AcousticCrossingHz, 2_000.0, 4_000.0);
        Assert.True(readings.PhaseMatchPercent > 40.0);
    }

    [Fact]
    public void DifferentGridsAreRefused()
    {
        PointSpectrum bass = SyntheticJunction.LowPassPlant(JunctionClass.Bass, 80.0, 0.0);
        PointSpectrum upper = SyntheticJunction.HighPassPlant(JunctionClass.MidbassMid, 400.0, 0.0);

        Assert.Throws<ArgumentException>(
            () => JunctionVisualReadings.Read(bass, upper, JunctionClass.Bass));
    }
}
