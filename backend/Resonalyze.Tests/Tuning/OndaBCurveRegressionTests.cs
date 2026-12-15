using System.Text.Json;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests of the Onda B audit, block 3 (log grid, gaps and smoothing): each one reproduces a counterexample the
/// audit found, so the bug it pins cannot come back.
/// </summary>
public sealed class OndaBCurveRegressionTests
{
    private static readonly double[] CoarseGrid = [100.0, 1_000.0, 10_000.0];

    // ---------------------------------------------------------------------------------------------------------------
    // 1 — an invalid bin is a declared gap, not something to bridge
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ACellHoldingOnlyAnInvalidBin_StaysNull_AndTheExactBinsKeepTheirValues()
    {
        // Grid 100/1k/10k with a NaN at 1 kHz: the middle band was measured and rejected, so it is a null — bridging it
        // from 0 dB to 20 dB would publish a value the capture never measured.
        var builder = new DisplayCurveBuilder(CoarseGrid);
        IReadOnlyList<CurveValue> curve = builder.ResampleToGrid(
        [
            new SignalPoint(100.0, 0.0),
            new SignalPoint(1_000.0, double.NaN),
            new SignalPoint(10_000.0, 20.0)
        ]);

        Assert.Equal([0.0, null, 20.0], curve.Select(point => point.Y).ToArray());

        // And the gap survives the JSON the frontend reads: [x, null], never 0 and never NaN (Req. 5.16).
        string json = JsonSerializer.Serialize(CurveValue.ToPairs(curve));
        Assert.Equal("[[100,0],[1000,null],[10000,20]]", json);
    }

    [Fact]
    public void ACellWithNoBinBetweenTwoAdjacentValidOnes_IsInterpolated()
    {
        // The control of the case above: nothing was measured between 100 Hz and 10 kHz — no bin at all, not a rejected
        // one — so the middle point is bridged linearly in log f, halfway in decades: 10 dB.
        var builder = new DisplayCurveBuilder(CoarseGrid);
        IReadOnlyList<CurveValue> curve = builder.ResampleToGrid(
        [
            new SignalPoint(100.0, 0.0),
            new SignalPoint(10_000.0, 20.0)
        ]);

        Assert.Equal(0.0, curve[0].Y!.Value, 12);
        Assert.Equal(10.0, curve[1].Y!.Value, 12);
        Assert.Equal(20.0, curve[2].Y!.Value, 12);
    }

    [Fact]
    public void AnInvalidBinBetweenTwoValidOnes_IsNotBridgedAcross()
    {
        // The same spacing, but with a rejected bin in the middle: the gap is the capture's own, so nothing is invented.
        var builder = new DisplayCurveBuilder(CoarseGrid);
        IReadOnlyList<CurveValue> curve = builder.ResampleToGrid(
        [
            new SignalPoint(100.0, 0.0),
            new SignalPoint(2_000.0, double.NaN),
            new SignalPoint(10_000.0, 20.0)
        ]);

        Assert.Null(curve[1].Y);
    }

    [Fact]
    public void NothingIsExtrapolatedPastTheLastValidBin()
    {
        var builder = new DisplayCurveBuilder(CoarseGrid);
        IReadOnlyList<CurveValue> curve = builder.ResampleToGrid(
        [
            new SignalPoint(100.0, 0.0),
            new SignalPoint(1_000.0, 5.0)
        ]);

        Assert.Equal(0.0, curve[0].Y!.Value, 12);
        Assert.Equal(5.0, curve[1].Y!.Value, 12);
        Assert.Null(curve[2].Y);
    }

    [Fact]
    public void ACellWithAnExactBinAndValidNeighbours_AveragesAllOfThem()
    {
        // Grid 100/1k/10k, bins 800/1000/1200 Hz all inside the 1 kHz cell, and the middle one sits exactly on the grid
        // frequency. The design's rule is the mean of the valid bins of the cell (design.md, "Reamostragem para a
        // Grade_Log"), so the exact bin is one of them, not a reason to drop the other two.
        var builder = new DisplayCurveBuilder(CoarseGrid);
        IReadOnlyList<CurveValue> curve = builder.ResampleToGrid(
        [
            new SignalPoint(800.0, 0.0),
            new SignalPoint(1_000.0, 0.0),
            new SignalPoint(1_200.0, 30.0)
        ]);

        Assert.Equal(10.0, curve[1].Y!.Value, 12);
    }

    [Theory]
    [InlineData(20.02, 20.04, 0)]
    [InlineData(19_950.0, 19_980.0, 1023)]
    public void ACellMeanOutsideTheFiniteMeasurements_StaysNull(double low, double high, int edge)
    {
        IReadOnlyList<CurveValue> curve = DisplayCurveBuilder.Shared.ResampleToGrid(
        [
            new SignalPoint(10.0, double.NaN),
            new SignalPoint(low, 0.0),
            new SignalPoint(high, 20.0),
            new SignalPoint(24_000.0, double.NaN)
        ]);

        Assert.Null(curve[edge].Y);
    }

    [Fact]
    public void TwoPointDisplayGrid_UsesTheOctaveWindow()
    {
        var builder = new DisplayCurveBuilder([100.0, 1_000.0]);
        CurveValue[] phase = [new(100.0, 0.0), new(1_000.0, 90.0)];

        IReadOnlyList<CurveValue> smoothed = builder.Smooth(phase, 1.0);

        Assert.Equal(0.0, smoothed[0].Y!.Value, 9);
        Assert.Equal(90.0, smoothed[1].Y!.Value, 9);
    }

    [Fact]
    public void AnExactFiniteBinAlone_StillReadsAsItself()
    {
        // The control of the rule above: one bin in the cell, on the grid frequency, is that reading.
        var builder = new DisplayCurveBuilder(CoarseGrid);
        IReadOnlyList<CurveValue> curve = builder.ResampleToGrid(
        [
            new SignalPoint(1_000.0, 7.5)
        ]);

        Assert.Equal(7.5, curve[1].Y!.Value, 12);
        Assert.Null(curve[0].Y);
        Assert.Null(curve[2].Y);
    }

    [Fact]
    public void ASingleBinOffTheCentre_IsInterpolatedBetweenItsValidNeighbours_AndNothingIsExtrapolated()
    {
        // Grid 100/1k/10k with bins at 500 Hz (0 dB) and 8 kHz (16 dB). The 1 kHz cell holds the 500 Hz bin alone, off
        // its centre, so the point is bridged in log f between the two bins that bracket it:
        // log2(1000/500) / log2(8000/500) = 1/4 of 16 dB = 4 dB. The 10 kHz cell has no valid bin to its right, so it
        // stays null — and the 100 Hz cell has none to its left either.
        var builder = new DisplayCurveBuilder(CoarseGrid);
        IReadOnlyList<CurveValue> curve = builder.ResampleToGrid(
        [
            new SignalPoint(500.0, 0.0),
            new SignalPoint(8_000.0, 16.0)
        ]);

        Assert.Equal([null, 4.0, null], curve.Select(point => point.Y).ToArray());
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 2 — the smoothing runs once per curve, in a fractional-octave window
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Smoothing_KeepsAConstantCurveConstantAndItsNullsInPlace()
    {
        List<SignalPoint> constant = LogGrid.Default
            .Select(frequency => new SignalPoint(frequency, 3.5))
            .ToList();
        constant[400] = new SignalPoint(constant[400].X, double.NaN);

        List<SignalPoint> smoothed = DataHelper.SmoothLinear(constant, 1.0 / 12.0);

        for (int i = 0; i < smoothed.Count; i++)
        {
            if (i == 400)
            {
                Assert.False(double.IsFinite(smoothed[i].Y));
                continue;
            }

            Assert.Equal(3.5, smoothed[i].Y, 9);
        }
    }

    [Fact]
    public void Smoothing_WithATwelfthOctave_LeavesTheTenKilohertzPlateauAlone()
    {
        // A step at 19 kHz, well above 10 kHz. A 1/12-octave window around 10 kHz spans about 0,3 kHz, so the plateau
        // must not move. The old window was a fixed number of bins taken from the first grid step (0,135 Hz), which
        // made it cover the whole band and average the step into 10 kHz.
        List<SignalPoint> step = LogGrid.Default
            .Select(frequency => new SignalPoint(frequency, frequency < 19_000.0 ? 0.0 : -30.0))
            .ToList();

        List<SignalPoint> smoothed = DataHelper.SmoothLinear(step, 1.0 / 12.0);

        int atTenKilohertz = LogGrid.Default
            .Select((frequency, index) => (frequency, index))
            .OrderBy(candidate => Math.Abs(candidate.frequency - 10_000.0))
            .First().index;
        // The grid steps by about 68 Hz at 10 kHz.
        Assert.True(Math.Abs(LogGrid.Default[atTenKilohertz] - 10_000.0) < 100.0);
        Assert.Equal(0.0, smoothed[atTenKilohertz].Y, 9);
    }

    [Fact]
    public void AOneOctaveWindow_DoesNotReachPastItsHalfWidthOnTheGradeLog()
    {
        // The builder's own phase path: the unwrapped phase is resampled onto the Grade_Log and smoothed there. With a
        // 1-octave width the support is half an octave either side of each centre, so the sample at index 600 (centre
        // ≈1149.64 Hz) must not see index 655 (≈1666.68 Hz): that is 0.536 octaves above the centre, past the 0.5 limit.
        int center = 600;
        int outside = 655;
        Assert.True(Math.Log2(LogGrid.Default[outside] / LogGrid.Default[center]) > 0.5);

        List<SignalPoint> phase = LogGrid.Default
            .Select(frequency => new SignalPoint(frequency, 0.0))
            .ToList();
        phase[outside] = new SignalPoint(phase[outside].X, 90.0);

        List<SignalPoint> smoothed = DataHelper.SmoothLinear(phase, 1.0);

        Assert.Equal(0.0, smoothed[center].Y, 9);

        // The positive control: the same 90° moved inside the half width does reach the centre, so the assertion above
        // cannot pass by the smoothing having been switched off.
        int inside = 610;
        Assert.True(Math.Log2(LogGrid.Default[inside] / LogGrid.Default[center]) < 0.5);
        List<SignalPoint> insidePhase = LogGrid.Default
            .Select(frequency => new SignalPoint(frequency, 0.0))
            .ToList();
        insidePhase[inside] = new SignalPoint(insidePhase[inside].X, 90.0);

        List<SignalPoint> insideSmoothed = DataHelper.SmoothLinear(insidePhase, 1.0);

        Assert.True(
            insideSmoothed[center].Y > 0.0,
            $"O controle positivo não chegou ao centro: {insideSmoothed[center].Y:0.######}°.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(SpectrumSmoothing.PsychoacousticCode)]
    public void TheMagnitudeCurve_CarriesTheSmoothingOnce(int code)
    {
        // The one-pass reference: the spectrum reader's own smoothed curve, landed on the grid by the same resampler and
        // never smoothed again. A builder that smooths the magnitude a second time cannot reproduce it.
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.DelayedBandImpulse(2.5);
        var view = new MeasurementView(impulse, peakIndex, 48_000, 20.0, 20_000.0);
        var builder = DisplayCurveBuilder.Shared;

        var magnitudeOptions = new FrequencyResponseOptions { SmoothingInverseOctaves = code };
        AnalysisCurve primary = DataHelper.GetPrimarySpectrum(view, magnitudeOptions, null);
        IReadOnlyList<CurveValue> expected = builder.ResampleToGrid(primary.Points);

        DisplayCurves curves = builder.Build(view, null, new DisplayOptions(SmoothingCode: code));

        Assert.Equal(expected.Count, curves.Magnitude.Count);
        int compared = 0;
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].X, curves.Magnitude[i].X);
            if (!expected[i].HasValue)
            {
                Assert.False(curves.Magnitude[i].HasValue);
                continue;
            }

            compared++;
            Assert.Equal(expected[i].Y!.Value, curves.Magnitude[i].Y!.Value, 9);
        }

        Assert.True(compared > 900, $"Só {compared} pontos de magnitude comparados.");
    }

    [Fact]
    public void ThePsychoacousticCode_ShapesTheMagnitudeButKeepsTheOtherCurvesAtTheBaseWidth()
    {
        // PSY varies with frequency on the magnitude and falls back to its 1/6-octave base width on the other curves, so
        // the phase of a PSY view is exactly the phase of a 1/6-octave one while the magnitudes differ.
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.DelayedBandImpulse(2.5);
        var view = new MeasurementView(impulse, peakIndex, 48_000, 20.0, 20_000.0);

        DisplayCurves psychoacoustic = DisplayCurveBuilder.Shared.Build(
            view, null, new DisplayOptions(SmoothingCode: SpectrumSmoothing.PsychoacousticCode));
        DisplayCurves sixth = DisplayCurveBuilder.Shared.Build(
            view, null, new DisplayOptions(SmoothingCode: 6));

        Assert.Equal(1.0 / 6.0, psychoacoustic.SmoothingOctaves, 12);
        Assert.Equal(sixth.Phase, psychoacoustic.Phase);
        Assert.NotEqual(sixth.Magnitude, psychoacoustic.Magnitude);
    }

    [Fact]
    public void TheAcceptedCodesAndTheGradeLogAreUnchanged()
    {
        Assert.Equal(
            new[] { 0, 1, 3, 6, 12, 24, 48, SpectrumSmoothing.PsychoacousticCode },
            DisplayCurveBuilder.AcceptedSmoothingCodes.ToArray());
        Assert.Equal(-6, SpectrumSmoothing.PsychoacousticCode);
        Assert.Equal(1.0 / 3.0, SpectrumSmoothing.PsychoacousticOctaves(80.0), 12);
        Assert.Equal(1.0 / 6.0, SpectrumSmoothing.PsychoacousticOctaves(2_000.0), 12);

        Assert.Equal(1024, LogGrid.Count);
        Assert.Equal(20.0, LogGrid.StartHz);
        Assert.Equal(20_000.0, LogGrid.StopHz);
    }
}
