using System.Numerics;
using FsCheck;
using FsCheck.Xunit;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Properties 5–10 of the display curves: the Grade_Log grid and its nulls, the continuity of the unwrapped phase, the
/// wrap breaks, the group delay of a pure delay, the minimum/maximum decimation of the impulse and the point averages.
/// </summary>
public sealed class DisplayCurvePropertyTests
{
    private const int Properties = 100;

    // Feature: car-audio-alignment-wizard, Property 5: Curvas na Grade_Log com nulos preservados
    // **Validates: Requirements 5.1, 5.7, 5.8, 5.13, 5.14, 5.16**
    [Property(MaxTest = Properties)]
    public void Curves_LandOnTheGradeLogAndKeepTheirNulls(PositiveInt delayCenti, PositiveInt lowCutHz, bool withCoherence)
    {
        double delayMs = Math.Clamp(delayCenti.Get % 1_200, 20, 1_200) / 100.0;
        double lowCut = Math.Clamp(lowCutHz.Get % 300, 40, 300);

        AssertGrid();

        // A capture measured between 200 Hz and 12 kHz: every band outside is a null with its point kept.
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.DelayedBandImpulse(
            delayMs, 48_000, lowCut, 16_000.0, length: 32_768);
        var view = new MeasurementView(impulse, peakIndex, 48_000, 200.0, 12_000.0);
        double[]? coherence = withCoherence
            ? DisplayCurveGenerators.ConstantCoherence(0.9)
            : null;

        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(view, coherence, new DisplayOptions());

        foreach (IReadOnlyList<CurveValue> curve in new[]
        {
            curves.Magnitude, curves.Phase, curves.MinimumPhase, curves.ExcessPhase,
            curves.GroupDelay, curves.Coherence
        })
        {
            AssertOnGrid(curve);
        }

        // Every unmeasured band is a null: no point was removed and no value invented below 200 Hz or above 12 kHz.
        foreach (CurveValue point in curves.Magnitude)
        {
            if (point.X < 200.0 || point.X > 12_000.0)
            {
                Assert.Null(point.Y);
            }
        }

        // The wrapped phase is the grid plus null break points, congruent to the unwrapped value at the same frequency.
        AssertWrapped(curves.Phase, curves.PhaseWrapped);
    }

    // Feature: car-audio-alignment-wizard, Property 6: Fase desembrulhada contínua
    // **Validates: Requirements 5.2, 5.15**
    [Property(MaxTest = 60)]
    public void UnwrappedPhase_IsContinuousBetweenMeasuredNeighbours(PositiveInt delayCenti, PositiveInt lowCutHz)
    {
        double delayMs = Math.Clamp(delayCenti.Get % 1_500, 10, 1_500) / 100.0;
        double lowCut = Math.Clamp(lowCutHz.Get % 200, 40, 200);

        (double[] impulse, int peakIndex) = DisplayCurveGenerators.DelayedBandImpulse(
            delayMs, 48_000, lowCut, 16_000.0, length: 32_768);
        var view = new MeasurementView(impulse, peakIndex, 48_000, lowCut, 16_000.0);

        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(view, null, new DisplayOptions());

        int measured = 0;
        for (int i = 1; i < curves.Phase.Count; i++)
        {
            CurveValue before = curves.Phase[i - 1];
            CurveValue current = curves.Phase[i];
            if (!before.HasValue || !current.HasValue)
            {
                continue;
            }

            measured++;
            double difference = Math.Abs(current.Y!.Value - before.Y!.Value);
            Assert.True(
                difference < DisplayCurveBuilder.WrapBreakDegrees,
                $"A fase saltou {difference:0.0}° entre {before.X:0.0} e {current.X:0.0} Hz em {view.SampleRate} Hz.");
        }

        // The band has to carry phase, or the assertion above would be vacuous.
        Assert.True(measured > LogGrid.Count / 4, $"Só {measured} pontos de fase na banda medida.");
    }

    // Feature: car-audio-alignment-wizard, Property 7: Quebras de embrulho no backend
    // **Validates: Requirements 5.4**
    [Property(MaxTest = Properties)]
    public void WrapWithBreaks_KeepsEveryValueWrappedAndCongruent(int[] degrees)
    {
        IReadOnlyList<CurveValue> unwrapped = BuildUnwrapped(degrees);
        IReadOnlyList<CurveValue> wrapped = DisplayCurveBuilder.WrapWithBreaks(unwrapped);

        // Snapshot of the input by frequency, to check congruence and nulls.
        var inputByFrequency = new Dictionary<double, double?>();
        foreach (CurveValue point in unwrapped)
        {
            inputByFrequency[point.X] = point.Y;
        }

        foreach (CurveValue point in wrapped)
        {
            if (!point.HasValue)
            {
                // A null is either an input null kept in place, or a break point inserted strictly between two grid
                // points (never at one).
                if (inputByFrequency.TryGetValue(point.X, out double? atSameFrequency))
                {
                    Assert.Null(atSameFrequency);
                }

                continue;
            }

            Assert.True(point.Y!.Value > -180.0 && point.Y.Value <= 180.0, $"{point.Y} fora de (−180, 180].");

            if (inputByFrequency.TryGetValue(point.X, out double? original) && original is { } raw)
            {
                double remainder = raw - point.Y.Value;
                double cycles = remainder / 360.0;
                Assert.True(
                    Math.Abs(cycles - Math.Round(cycles)) < 1e-9,
                    $"{point.Y} não é congruente a {raw} módulo 360°.");
            }
        }

        // No two neighbours more than 180° apart survive, and every such jump carries a null between.
        for (int i = 1; i < wrapped.Count; i++)
        {
            CurveValue before = wrapped[i - 1];
            CurveValue current = wrapped[i];
            if (before.HasValue && current.HasValue)
            {
                Assert.True(
                    Math.Abs(current.Y!.Value - before.Y!.Value) <= DisplayCurveBuilder.WrapBreakDegrees,
                    $"Salto de {Math.Abs(current.Y!.Value - before.Y!.Value):0.0}° em {current.X}.");
            }
        }

        // Every wrap of the input has a null between its two points.
        int nulls = wrapped.Count(point => !point.HasValue);
        Assert.Equal(nulls, wrapped.Count - unwrapped.Count + CountNulls(unwrapped));
    }

    // Feature: car-audio-alignment-wizard, Property 8: Group delay de atraso puro
    // **Validates: Requirements 5.5, 5.17**
    [Property(MaxTest = 40)]
    public void GroupDelayOfAPureDelay_EqualsTheDelay(PositiveInt delayCenti, bool at96k)
    {
        // 0,1 to 15 ms, as the property states.
        double delayMs = Math.Clamp(delayCenti.Get % 1_490, 10, 1_490) / 100.0;
        int sampleRate = at96k ? 96_000 : 48_000;

        (double[] impulse, int peakIndex) = DisplayCurveGenerators.FlatPureDelay(delayMs, sampleRate);
        var view = new MeasurementView(impulse, peakIndex, sampleRate, 20.0, 20_000.0);

        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            view,
            null,
            new DisplayOptions(SmoothingCode: 0));

        // The 15-cycle window is 15/f long; below 300 Hz it spans more than 50 ms and the circular record's own tail
        // leaks in, so the measured band starts there rather than at 20 Hz.
        const double MeasuredFromHz = 300.0;
        int checkedPoints = 0;
        foreach (CurveValue point in curves.GroupDelay)
        {
            if (!point.HasValue || point.X < MeasuredFromHz || point.X > 16_000.0)
            {
                continue;
            }

            checkedPoints++;
            Assert.True(
                Math.Abs(point.Y!.Value - delayMs) <= 0.01,
                $"Group delay {point.Y:0.####} ms em {point.X:0} Hz para um atraso de {delayMs} ms.");
        }

        Assert.True(checkedPoints > 200, $"Só {checkedPoints} pontos de group delay na banda medida.");
    }

    // Feature: car-audio-alignment-wizard, Property 9: Decimação mín/máx do impulso
    // **Validates: Requirements 5.12**
    [Property(MaxTest = Properties)]
    public void Decimation_KeepsBothExtremesAndStaysWithinTheInput(int[] values)
    {
        IReadOnlyList<CurveValue> samples = values
            .Select((value, index) => new CurveValue(index * 0.1, value))
            .ToArray();

        IReadOnlyList<CurveValue> decimated = DisplayCurveBuilder.DecimateMinMax(samples);

        Assert.True(decimated.Count <= DisplayCurveBuilder.MaxImpulsePoints);

        // Every output point comes from the input, at its own time.
        var inputByTime = new Dictionary<double, double?>();
        foreach (CurveValue sample in samples)
        {
            inputByTime[sample.X] = sample.Y;
        }

        for (int i = 0; i < decimated.Count; i++)
        {
            Assert.True(inputByTime.ContainsKey(decimated[i].X), $"O tempo {decimated[i].X} não veio da entrada.");
            Assert.Equal(inputByTime[decimated[i].X], decimated[i].Y);
            if (i > 0)
            {
                Assert.True(decimated[i].X >= decimated[i - 1].X, "Os tempos decresceram.");
            }
        }

        if (samples.Count == 0)
        {
            Assert.Empty(decimated);
            return;
        }

        // The global maximum and minimum survive.
        double max = samples.Max(sample => sample.Y!.Value);
        double min = samples.Min(sample => sample.Y!.Value);
        Assert.Contains(decimated, point => point.Y!.Value == max);
        Assert.Contains(decimated, point => point.Y!.Value == min);

        // A curve short enough to fit comes back untouched.
        int shortPointCount = Math.Min(samples.Count, DisplayCurveBuilder.MaxImpulsePoints);
        IReadOnlyList<CurveValue> shortCurve = samples.Take(shortPointCount).ToArray();
        Assert.Equal(shortCurve, DisplayCurveBuilder.DecimateMinMax(shortCurve));
    }

    // Feature: car-audio-alignment-wizard, Property 10: Médias de pontos
    // **Validates: Requirements 5.11**
    [Property(MaxTest = Properties)]
    public void PointAverages_KeepTheVectorialBelowTheRmsAndStayDisplayOnly(int[] reals)
    {
        // 3 to 9 point spectra of the same length, taken as complex pairs from the generated integers.
        int points = Math.Clamp(reals.Length, 1, 9);
        var spectra = new List<Complex[]>(points);
        var random = new System.Random(reals.Length * 31 + 7);
        for (int point = 0; point < points; point++)
        {
            var spectrum = new Complex[128];
            for (int bin = 1; bin < 64; bin++)
            {
                spectrum[bin] = new Complex(
                    random.NextDouble() * 2.0 - 1.0,
                    random.NextDouble() * 2.0 - 1.0);
            }

            spectra.Add(spectrum);
        }

        var builder = DisplayCurveBuilder.Shared;
        PointAverage average = builder.Average(spectra, 48_000.0 / 128.0, new DisplayOptions(SmoothingCode: 0));

        Assert.True(average.DisplayOnly);

        int compared = 0;
        for (int i = 0; i < average.Rms.Count; i++)
        {
            CurveValue rms = average.Rms[i];
            CurveValue vector = average.Vectorial[i];
            if (!rms.HasValue || !vector.HasValue)
            {
                continue;
            }

            compared++;
            Assert.True(
                vector.Y!.Value <= rms.Y!.Value + 1e-9,
                $"A média vetorial ({vector.Y:0.####} dB) passou da RMS ({rms.Y:0.####} dB) em {rms.X:0} Hz.");
        }

        Assert.True(compared > 100, $"Só {compared} pontos comparados.");

        // Identical points: both averages equal that point exactly.
        var identical = new List<Complex[]>(3);
        var single = new Complex[128];
        for (int bin = 1; bin < 64; bin++)
        {
            single[bin] = new Complex(0.5, -0.25);
        }

        identical.Add(single);
        identical.Add(single);
        identical.Add(single);
        PointAverage same = builder.Average(identical, 48_000.0 / 128.0, new DisplayOptions(SmoothingCode: 0));
        for (int i = 0; i < same.Rms.Count; i++)
        {
            if (!same.Rms[i].HasValue)
            {
                continue;
            }

            Assert.Equal(same.Rms[i].Y!.Value, same.Vectorial[i].Y!.Value, 9);
        }
    }

    private static void AssertGrid()
    {
        IReadOnlyList<double> grid = LogGrid.Default;
        Assert.Equal(LogGrid.Count, grid.Count);

        double pointsPerOctave = (grid.Count - 1) / Math.Log2(LogGrid.StopHz / LogGrid.StartHz);
        Assert.True(pointsPerOctave >= 48.0, $"A Grade_Log tem só {pointsPerOctave:0.0} pontos por oitava.");

        for (int i = 1; i < grid.Count; i++)
        {
            Assert.True(grid[i] > grid[i - 1], "A Grade_Log não é estritamente crescente.");
        }

        // No rounding: the grid keeps the computed double, not the value shown.
        Assert.Equal(Math.Pow(10.0, Math.Log10(20.0) + Math.Log10(1000.0) / (grid.Count - 1)), grid[1]);
    }

    private static void AssertOnGrid(IReadOnlyList<CurveValue> curve)
    {
        Assert.Equal(LogGrid.Count, curve.Count);
        for (int i = 0; i < curve.Count; i++)
        {
            Assert.Equal(LogGrid.Default[i], curve[i].X);
        }
    }

    private static void AssertWrapped(IReadOnlyList<CurveValue> phase, IReadOnlyList<CurveValue> wrapped)
    {
        var unwrappedByFrequency = new Dictionary<double, double?>();
        foreach (CurveValue point in phase)
        {
            unwrappedByFrequency[point.X] = point.Y;
        }

        int breakPoints = 0;
        foreach (CurveValue point in wrapped)
        {
            Assert.True(point.Y is null || point.Y.Value > -180.0 && point.Y.Value <= 180.0);

            if (unwrappedByFrequency.TryGetValue(point.X, out double? original))
            {
                Assert.Equal(original is null, point.Y is null);
                if (original is { } raw && point.Y is { } wrappedValue)
                {
                    double remainder = (raw - wrappedValue) / 360.0;
                    Assert.True(Math.Abs(remainder - Math.Round(remainder)) < 1e-9);
                }
            }
            else
            {
                Assert.Null(point.Y);
                breakPoints++;
            }
        }

        // Only the break points are extra, and they are nulls.
        Assert.Equal(phase.Count + breakPoints, wrapped.Count);
    }

    private static CurveValue[] BuildUnwrapped(int[] degrees)
    {
        if (degrees.Length == 0)
        {
            return [];
        }

        var points = new CurveValue[degrees.Length];
        for (int i = 0; i < degrees.Length; i++)
        {
            // Every third point is a null, to prove the nulls survive the wrapping.
            points[i] = i % 3 == 0
                ? new CurveValue(20.0 + i, null)
                : new CurveValue(20.0 + i, degrees[i] % 5_000);
        }

        return points;
    }

    private static int CountNulls(IReadOnlyList<CurveValue> curve) => curve.Count(point => !point.HasValue);
}
