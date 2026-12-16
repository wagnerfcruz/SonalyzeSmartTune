using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests of the Onda B audit, block 4 (phase wrapping, impulse, decimation and point averages): each one
/// reproduces a counterexample the audit found, so the bug it pins cannot come back.
/// </summary>
public sealed class OndaBImpulseRegressionTests
{
    // ---------------------------------------------------------------------------------------------------------------
    // 1 — the wrap is a branch-cut crossing of the unwrapped phase
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AnUnwrappedCrossing_IsABreakEvenWhenBothWrappedValuesAgree()
    {
        // 10° → 370°: the wrapped values are 10° and 10°, so comparing them finds no jump, yet the unwrapped phase
        // crossed the branch cut at 180° between the two points (Req. 5.4).
        IReadOnlyList<CurveValue> upward = DisplayCurveBuilder.WrapWithBreaks(
        [
            new CurveValue(20.0, 10.0),
            new CurveValue(25.0, 370.0)
        ]);

        Assert.Equal(3, upward.Count);
        Assert.Equal(10.0, upward[0].Y!.Value, 12);
        Assert.False(upward[1].HasValue);
        Assert.Equal(10.0, upward[2].Y!.Value, 12);
        Assert.True(upward[1].X > upward[0].X && upward[1].X < upward[2].X);

        // And the way back: 370° → 10°.
        IReadOnlyList<CurveValue> downward = DisplayCurveBuilder.WrapWithBreaks(
        [
            new CurveValue(20.0, 370.0),
            new CurveValue(25.0, 10.0)
        ]);

        Assert.Equal(3, downward.Count);
        Assert.Equal(10.0, downward[0].Y!.Value, 12);
        Assert.False(downward[1].HasValue);
        Assert.Equal(10.0, downward[2].Y!.Value, 12);
    }

    [Fact]
    public void AWrapOfTheWrappedValues_IsStillABreak()
    {
        // 170° → 190° crosses the cut upwards; the wrapped values are 170° and −170°.
        IReadOnlyList<CurveValue> crossed = DisplayCurveBuilder.WrapWithBreaks(
        [
            new CurveValue(20.0, 170.0),
            new CurveValue(25.0, 190.0)
        ]);

        Assert.Equal(3, crossed.Count);
        Assert.Equal(170.0, crossed[0].Y!.Value, 12);
        Assert.False(crossed[1].HasValue);
        Assert.Equal(-170.0, crossed[2].Y!.Value, 12);
    }

    [Fact]
    public void ANeighbourJustPastTheCut_IsOnTheSameSideAsOneJustBeforeIt()
    {
        // 180.0000001° and 181° are both on the same side of the cut: the first already wrapped to −180° and the second
        // to −179°. A tolerance that pushed 180.0000001° into the previous turn invented a break between them.
        IReadOnlyList<CurveValue> justPast = DisplayCurveBuilder.WrapWithBreaks(
        [
            new CurveValue(20.0, 180.0000001),
            new CurveValue(25.0, 181.0)
        ]);

        Assert.Equal(2, justPast.Count);
        Assert.True(justPast[0].HasValue && justPast[1].HasValue);
        Assert.Equal(-180.0, justPast[0].Y!.Value, 6);
        Assert.Equal(-179.0, justPast[1].Y!.Value, 12);

        // 0° → 180° ends exactly on the cut, which belongs to the turn of arrival in (−180°, 180°]: no break either.
        IReadOnlyList<CurveValue> atTheCut = DisplayCurveBuilder.WrapWithBreaks(
        [
            new CurveValue(20.0, 0.0),
            new CurveValue(25.0, 180.0)
        ]);
        Assert.Equal(2, atTheCut.Count);
        Assert.Equal(180.0, atTheCut[1].Y!.Value, 12);

        // 180° → 181° does cross: exactly one null, strictly between the two frequencies.
        IReadOnlyList<CurveValue> crossing = DisplayCurveBuilder.WrapWithBreaks(
        [
            new CurveValue(20.0, 180.0),
            new CurveValue(25.0, 181.0)
        ]);
        Assert.Equal(3, crossing.Count);
        Assert.False(crossing[1].HasValue);
        Assert.True(crossing[1].X > crossing[0].X && crossing[1].X < crossing[2].X);
    }

    [Fact]
    public void ThePointJustAboveMinusHalfATurn_IsInTheTurnOfArrival()
    {
        // Math.BitIncrement(−180°) is the smallest double above the cut. Subtracting 180 from it rounds to −360 in
        // floating point, so a turn computed from (phase − 180) / 360 put it in the previous turn and invented a break
        // between it and −179°.
        double justAboveTheCut = Math.BitIncrement(-180.0);
        IReadOnlyList<CurveValue> adjacent = DisplayCurveBuilder.WrapWithBreaks(
        [
            new CurveValue(20.0, justAboveTheCut),
            new CurveValue(25.0, -179.0)
        ]);

        Assert.Equal(2, adjacent.Count);
        Assert.True(adjacent[0].HasValue && adjacent[1].HasValue);
        Assert.Equal(-180.0, adjacent[0].Y!.Value, 12);
        Assert.Equal(-179.0, adjacent[1].Y!.Value, 12);

        // The boundary itself: −180° wraps to +180° and the next representable double is already in the turn after, so
        // that pair does carry one break.
        IReadOnlyList<CurveValue> atTheCut = DisplayCurveBuilder.WrapWithBreaks(
        [
            new CurveValue(20.0, -180.0),
            new CurveValue(25.0, justAboveTheCut)
        ]);

        Assert.Equal(3, atTheCut.Count);
        Assert.Equal(180.0, atTheCut[0].Y!.Value, 12);
        Assert.False(atTheCut[1].HasValue);
        Assert.Equal(-180.0, atTheCut[2].Y!.Value, 12);
    }

    [Fact]
    public void AStretchWithoutACrossing_HasNoBreak_AndAnExistingNullStaysAlone()
    {
        // 10° → 20° never crosses anything: two points, no break.
        IReadOnlyList<CurveValue> inside = DisplayCurveBuilder.WrapWithBreaks(
        [
            new CurveValue(20.0, 10.0),
            new CurveValue(25.0, 20.0)
        ]);
        Assert.Equal(2, inside.Count);

        // A null already between the points is kept as it is, and no second one is invented across it.
        IReadOnlyList<CurveValue> acrossNull = DisplayCurveBuilder.WrapWithBreaks(
        [
            new CurveValue(20.0, 10.0),
            new CurveValue(22.5, null),
            new CurveValue(25.0, 370.0)
        ]);
        Assert.Equal(3, acrossNull.Count);
        Assert.Equal(10.0, acrossNull[0].Y!.Value, 12);
        Assert.False(acrossNull[1].HasValue);
        Assert.Equal(10.0, acrossNull[2].Y!.Value, 12);
    }

    [Fact]
    public void EveryWrappedValueStaysInTheHalfTurn_AndTheOrderInFrequencyIsKept()
    {
        IReadOnlyList<CurveValue> wrapped = DisplayCurveBuilder.WrapWithBreaks(
        [
            new CurveValue(20.0, 10.0),
            new CurveValue(25.0, 370.0),
            new CurveValue(30.0, 730.0),
            new CurveValue(35.0, -10.0)
        ]);

        double previousX = double.NegativeInfinity;
        foreach (CurveValue point in wrapped)
        {
            Assert.True(point.X > previousX, $"A ordem em frequência quebrou em {point.X}.");
            previousX = point.X;
            if (point.HasValue)
            {
                Assert.True(point.Y!.Value > -180.0 && point.Y.Value <= 180.0, $"{point.Y} fora de (−180, 180].");
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 2 — the impulse window comes from the circular record
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheWindowReachesBackIntoTheCircularTail_AndKeepsIncreasingTimes()
    {
        // 48 kHz, peak declared at sample 24, 20 ms of pre-roll: 960 samples before the peak, which only exist in the
        // tail of the circular record. A distinctive sample at index 4096 − 500 is the lag −500, i.e. −10.4167 ms.
        const int sampleRate = 48_000;
        const int length = 4_096;
        const int peakIndex = 24;
        var impulse = new double[length];
        impulse[peakIndex] = 0.5;
        impulse[length - 500] = 1.0;

        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, peakIndex, sampleRate, 20.0, 20_000.0),
            null,
            new DisplayOptions(SmoothingCode: 0));

        double markerMs = -500.0 * 1000.0 / sampleRate;
        CurveValue marker = Assert.Single(curves.Impulse, point => point.X == markerMs);
        Assert.Equal(100.0, marker.Y!.Value, 9);

        // Times increase along the curve, and every point stays inside ±100 % of the absolute peak.
        double previousX = double.NegativeInfinity;
        foreach (CurveValue point in curves.Impulse)
        {
            Assert.True(point.X > previousX, $"O tempo {point.X} ms não é maior que {previousX} ms.");
            previousX = point.X;
            if (point.HasValue)
            {
                Assert.InRange(point.Y!.Value, -100.0, 100.0);
            }
        }

        // The metadata still reports the declared peak, not the largest sample of the window.
        Assert.Equal(0.5, curves.ImpulsePeakValue, 12);
        Assert.Equal(peakIndex * 1000.0 / sampleRate, curves.PeakMs, 12);
    }

    [Fact]
    public void AWindowLongerThanTheRecord_IsClippedWithoutRepeatingASample()
    {
        // 200 ms of window at 48 kHz is 9600 samples, far more than this 1000-sample record.
        const int sampleRate = 48_000;
        const int length = 1_000;
        const int peakIndex = 500;
        var impulse = new double[length];
        impulse[peakIndex] = 1.0;

        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, peakIndex, sampleRate, 20.0, 20_000.0),
            null,
            new DisplayOptions(SmoothingCode: 0));

        Assert.True(curves.Impulse.Count <= length, $"{curves.Impulse.Count} pontos para um registro de {length}.");
        var seen = new HashSet<double>();
        double previousX = double.NegativeInfinity;
        foreach (CurveValue point in curves.Impulse)
        {
            Assert.True(seen.Add(point.X), $"A amostra {point.X} ms apareceu duas vezes.");
            Assert.True(point.X > previousX, $"O tempo {point.X} ms não é maior que {previousX} ms.");
            previousX = point.X;
        }
    }

    [Fact]
    public void AnOddRecord_KeepsItsLastSampleAtTheHalfTurnLag()
    {
        // 1001 samples at 48 kHz, the peak at index 0 and the whole ±half-record window: the lags run from −500 to +500
        // inclusive, 1001 distinct samples. A half computed as length / 2 and an exclusive end lost the lag +500, the
        // −1 marker at index 500.
        const int sampleRate = 48_000;
        const int length = 1_001;
        var impulse = new double[length];
        impulse[0] = 1.0;
        impulse[500] = -1.0;

        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, 0, sampleRate, 20.0, 20_000.0),
            null,
            new DisplayOptions(SmoothingCode: 0, MaxImpulsePoints: 4_000));

        Assert.Equal(length, curves.Impulse.Count);

        var seen = new HashSet<double>();
        double previousX = double.NegativeInfinity;
        foreach (CurveValue point in curves.Impulse)
        {
            Assert.True(seen.Add(point.X), $"A amostra {point.X} ms apareceu duas vezes.");
            Assert.True(point.X > previousX, $"O tempo {point.X} ms não é maior que {previousX} ms.");
            previousX = point.X;
        }

        // The record's first sample is lag −500, in its tail; the peak at index 0 is the lag 0 point.
        Assert.Equal(-500.0 * 1000.0 / sampleRate, curves.Impulse[0].X, 9);
        CurveValue atZero = Assert.Single(curves.Impulse, point => point.X == 0.0);
        Assert.Equal(100.0, atZero.Y!.Value, 9);

        double lastMs = 500.0 * 1000.0 / sampleRate;
        CurveValue last = curves.Impulse[^1];
        Assert.Equal(lastMs, last.X, 9);
        Assert.Equal(-100.0, last.Y!.Value, 9);
    }

    [Fact]
    public void AShortWindowAroundAnOffCentrePeak_KeepsItsFullDuration()
    {
        // A 1 ms tail at 48 kHz is 48 samples, all of which exist in a 4096-sample record. Clamping the end to the signed
        // range centred on zero cut the window at lag +8 and lost 39 of them.
        (int start, int end) = DisplayCurveBuilder.CircularWindow(4_096, 2_040, 48_000, 0.0, 1.0);
        Assert.Equal(2_040, start);
        Assert.Equal(2_088, end);
        Assert.Equal(48, end - start);

        // The same on the negative side, with a millisecond either way: 96 samples, none of the pre-roll lost.
        (int negativeStart, int negativeEnd) = DisplayCurveBuilder.CircularWindow(4_096, -2_040, 48_000, 1.0, 1.0);
        Assert.Equal(-2_088, negativeStart);
        Assert.Equal(-1_992, negativeEnd);
        Assert.Equal(96, negativeEnd - negativeStart);
    }

    [Theory]
    [InlineData(2_390, 0.0, 100.0, 2_390, 7_190)]
    [InlineData(2_390, 0.0, 101.0, 2_390, 7_190)]
    [InlineData(-2_390, 101.0, 0.01, -7_189, -2_389)]
    public void AFullRecordWindow_KeepsEverySampleOnce(
        int peakLag, double preMs, double postMs, int expectedStart, int expectedEnd)
    {
        const int length = 4_800;
        (int start, int end) = DisplayCurveBuilder.CircularWindow(length, peakLag, 48_000, preMs, postMs);

        Assert.Equal((expectedStart, expectedEnd), (start, end));
        Assert.Equal(length, end - start);
        Assert.InRange(peakLag, start, end - 1);
        Assert.Equal(length, Enumerable.Range(start, end - start)
            .Select(lag => DspMath.WrapIndex(lag, length)).Distinct().Count());
    }

    [Fact]
    public void APositiveSubsampleTail_KeepsThePeakAfterThePreroll()
    {
        var impulse = new double[4_096];
        impulse[0] = 1.0;
        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, 0, 48_000, 20.0, 20_000.0),
            null,
            new DisplayOptions(SmoothingCode: 0, ImpulsePreMs: 1.0, ImpulsePostMs: 0.01));

        Assert.Equal(49, curves.Impulse.Count);
        Assert.Equal(-1.0, curves.Impulse[0].X);
        Assert.Equal(0.0, curves.Impulse[^1].X);
        Assert.Equal(100.0, curves.Impulse[^1].Y!.Value, 9);
    }

    [Fact]
    public void AShortWindowAroundAnOffCentrePeak_ReachesTheCurve()
    {
        // The same window through the public entry point: the marker at index 2087 is the lag +2087, the last sample of
        // the 1 ms tail, and it must appear at its own absolute time.
        const int sampleRate = 48_000;
        const int length = 4_096;
        const int peakIndex = 2_040;
        var impulse = new double[length];
        impulse[peakIndex] = 1.0;
        impulse[2_087] = 0.5;

        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, peakIndex, sampleRate, 20.0, 20_000.0),
            null,
            new DisplayOptions(SmoothingCode: 0, ImpulsePreMs: 0.0, ImpulsePostMs: 1.0));

        Assert.Equal(48, curves.Impulse.Count);
        double markerMs = 2_087.0 * 1000.0 / sampleRate;
        CurveValue marker = Assert.Single(curves.Impulse, point => point.X == markerMs);
        Assert.Equal(50.0, marker.Y!.Value, 9);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4_096)]
    [InlineData(1_000_000)]
    public void AnOutOfRangePeakIndex_IsRefusedInsteadOfIndexing(int peakIndex)
    {
        var impulse = new double[4_096];
        impulse[0] = 1.0;

        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            new MeasurementView(impulse, peakIndex, 48_000, 20.0, 20_000.0),
            null,
            new DisplayOptions(SmoothingCode: 0));

        Assert.Empty(curves.Impulse);
        Assert.Equal(0.0, curves.ImpulsePeakValue);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 3 — decimation reads the finite validity of a point
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Decimation_SkipsARejectedSampleAndKeepsBothExtremes()
    {
        IReadOnlyList<CurveValue> decimated = DisplayCurveBuilder.DecimateMinMax(
        [
            new CurveValue(0.0, double.NaN),
            new CurveValue(1.0, -1.0),
            new CurveValue(2.0, 2.0),
            new CurveValue(3.0, 0.0)
        ],
        maxPoints: 2);

        Assert.Equal(new[] { -1.0, 2.0 }, decimated.Select(point => point.Y!.Value).ToArray());
        Assert.Equal(new[] { 1.0, 2.0 }, decimated.Select(point => point.X).ToArray());
    }

    [Fact]
    public void Decimation_KeepsAWholeColumnWithoutReadings()
    {
        // Eight points, two columns of four: the first has no reading at all and keeps its first sample.
        var samples = new CurveValue[8];
        for (int i = 0; i < 4; i++)
        {
            samples[i] = new CurveValue(i, double.NaN);
        }

        samples[4] = new CurveValue(4.0, -3.0);
        samples[5] = new CurveValue(5.0, 0.0);
        samples[6] = new CurveValue(6.0, 7.0);
        samples[7] = new CurveValue(7.0, 1.0);

        IReadOnlyList<CurveValue> decimated = DisplayCurveBuilder.DecimateMinMax(samples, maxPoints: 4);

        Assert.Equal(0.0, decimated[0].X);
        Assert.False(decimated[0].HasValue);
        Assert.Contains(decimated, point => point.X == 4.0 && point.Y!.Value == -3.0);
        Assert.Contains(decimated, point => point.X == 6.0 && point.Y!.Value == 7.0);
    }

    [Fact]
    public void ACurveWithinTheCeiling_ComesBackUntouched()
    {
        var samples = new CurveValue[4_000];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = new CurveValue(i, Math.Sin(i * 0.01));
        }

        Assert.Equal(samples, DisplayCurveBuilder.DecimateMinMax(samples));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 4 — the point averages aggregate power inside the cell
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheRmsAverage_AddsPowerInsideTheCellBeforeConvertingToDecibels()
    {
        // A grid whose 1210 Hz cell holds exactly two FFT bins, at 1150 Hz and 1265 Hz, with amplitudes 1 and 10. The
        // RMS average is 10·log10((1² + 10²)/2) ≈ 17.03 dB, not the 10 dB a mean of the two decibel readings would give.
        // With one microphone the vectorial average equals the RMS one, bin for bin.
        var builder = new DisplayCurveBuilder([1_000.0, 1_210.0, 1_464.1]);
        const double binWidthHz = 115.0;
        var spectrum = new Complex[2_048];
        spectrum[10] = new Complex(1.0, 0.0);
        spectrum[11] = new Complex(10.0, 0.0);

        PointAverage average = builder.Average([spectrum], binWidthHz, new DisplayOptions(SmoothingCode: 0));

        CurveValue rms = average.Rms[1];
        CurveValue vector = average.Vectorial[1];
        Assert.True(rms.HasValue && vector.HasValue);
        Assert.Equal(10.0 * Math.Log10((1.0 + 100.0) / 2.0), rms.Y!.Value, 9);
        Assert.Equal(rms.Y!.Value, vector.Y!.Value, 9);
        Assert.True(vector.Y!.Value <= rms.Y!.Value + 1e-9);
        Assert.True(average.DisplayOnly);
    }

    [Fact]
    public void TheComplexAverageBetweenMicrophones_StillCancels()
    {
        // Two microphones: in phase at 1150 Hz, opposite at 1265 Hz. The RMS cell keeps both bins' power
        // (10·log10((4² + 4²)/2) = 12.04 dB) while the vectorial one cancels the second bin (10·log10((4² + 0)/2) ≈ 9.03 dB).
        var builder = new DisplayCurveBuilder([1_000.0, 1_210.0, 1_464.1]);
        const double binWidthHz = 115.0;
        var first = new Complex[2_048];
        var second = new Complex[2_048];
        first[10] = new Complex(4.0, 0.0);
        second[10] = new Complex(4.0, 0.0);
        first[11] = new Complex(4.0, 0.0);
        second[11] = new Complex(-4.0, 0.0);

        PointAverage average = builder.Average([first, second], binWidthHz, new DisplayOptions(SmoothingCode: 0));

        CurveValue rms = average.Rms[1];
        CurveValue vector = average.Vectorial[1];
        Assert.True(rms.HasValue && vector.HasValue);
        Assert.Equal(10.0 * Math.Log10((16.0 + 16.0) / 2.0), rms.Y!.Value, 9);
        Assert.Equal(10.0 * Math.Log10((16.0 + 0.0) / 2.0), vector.Y!.Value, 9);
        Assert.True(vector.Y!.Value < rms.Y!.Value);
    }

    [Fact]
    public void IdenticalMicrophones_GiveBothAveragesTheSameReading()
    {
        var builder = new DisplayCurveBuilder([1_000.0, 1_210.0, 1_464.1]);
        const double binWidthHz = 115.0;
        var spectrum = new Complex[2_048];
        spectrum[10] = new Complex(3.0, 4.0);
        spectrum[11] = new Complex(3.0, 4.0);

        PointAverage average = builder.Average(
            [spectrum, spectrum, spectrum],
            binWidthHz,
            new DisplayOptions(SmoothingCode: 0));

        Assert.Equal(20.0 * Math.Log10(5.0), average.Rms[1].Y!.Value, 9);
        Assert.Equal(20.0 * Math.Log10(5.0), average.Vectorial[1].Y!.Value, 9);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 5 — the filtered impulse is decimated over its display window, not over the whole record
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheFilteredImpulseIsDecimatedOverItsDisplayWindow()
    {
        // 262144 samples at 48 kHz: the whole record spans −2730.7 to +2730.7 ms, so decimating it gives one column every
        // 2.73 ms and points far outside the view. The display window is −20 to +180 ms around the arrival at +10 ms.
        const int sampleRate = 48_000;
        const int length = 262_144;
        const int arrival = 480;
        var impulse = new double[length];
        impulse[arrival] = 1.0;

        IReadOnlyList<CurveValue> filtered = FilteredImpulse.Compute(
            impulse,
            sampleRate,
            centerHz: 1_000.0,
            widthOctaves: 1.0 / 3.0,
            maxPoints: 4_000);

        Assert.InRange(filtered.Count, 1, 4_000);

        // Every point belongs to the absolute window of the display, [−10 ms, +190 ms): the arrival at +10 ms is the
        // peak, 20 ms of pre-roll and 180 ms of tail either side.
        foreach (CurveValue point in filtered)
        {
            Assert.InRange(point.X, -10.0, 190.0);
            Assert.True(point.HasValue);
        }

        double previousX = double.NegativeInfinity;
        foreach (CurveValue point in filtered)
        {
            Assert.True(point.X > previousX, $"O tempo {point.X} ms não é maior que {previousX} ms.");
            previousX = point.X;
        }

        // The arrival survives: the absolute peak of the filtered curve sits within one sample of +10 ms.
        CurveValue peak = filtered[0];
        foreach (CurveValue point in filtered)
        {
            if (Math.Abs(point.Y!.Value) > Math.Abs(peak.Y!.Value))
            {
                peak = point;
            }
        }

        Assert.InRange(peak.X, 10.0 - 1000.0 / sampleRate, 10.0 + 1000.0 / sampleRate);

        // The curve holds points on both sides of the arrival, so the window is not just the tail.
        Assert.Contains(filtered, point => point.X < 10.0);
        Assert.Contains(filtered, point => point.X > 10.0);
    }
}
