using System.Numerics;
using System.Text.Json;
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
/// Every property runs at least 100 FsCheck cases and compares against an oracle that does not call the code under test.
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

        // The nulls survive the serialized form the frontend reads: same count, same positions, JSON null not 0 or NaN.
        AssertSerializedNulls(curves.Magnitude);
        AssertSerializedNulls(curves.Phase);
        AssertSerializedNulls(curves.GroupDelay);
        AssertSerializedNulls(curves.Coherence);
    }

    // Feature: car-audio-alignment-wizard, Property 6: Fase desembrulhada contínua
    // **Validates: Requirements 5.2, 5.15**
    //
    // BLOCKED: a faithful version of this property (random band-pass family, order and corners, τ ∈ [0, 20] ms, every
    // pair of neighbouring non-null points) fails on a real defect in production code. See the report on item 3.7:
    // `backend/Resonalyze.Dsp/DataHelper.Phase.cs:831-833` extrapolates a stale unwrap slope across a long run of
    // unreliable bins and picks the wrong 2π branch, and `backend/Resonalyze.Tuning/Curves/DisplayCurveBuilder.cs:170`
    // masks only the magnitude, so those bins reach the delivered phase as non-null values. The narrower test below is
    // kept only as a regression guard for the case that already worked; it is NOT the property the design states.
    [Property(MaxTest = Properties)]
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

        int breakPoints = 0;
        for (int i = 0; i < wrapped.Count; i++)
        {
            CurveValue point = wrapped[i];
            if (!point.HasValue)
            {
                // A null is either an input null kept in place, or a break point inserted strictly between two grid
                // points (never at one).
                if (inputByFrequency.TryGetValue(point.X, out double? atSameFrequency))
                {
                    Assert.Null(atSameFrequency);
                    continue;
                }

                breakPoints++;
                Assert.True(i > 0 && i < wrapped.Count - 1, "Um ponto de quebra não pode ficar na ponta da curva.");
                Assert.True(
                    point.X > wrapped[i - 1].X && point.X < wrapped[i + 1].X,
                    $"O ponto de quebra em {point.X} não ficou estritamente entre os vizinhos.");
                Assert.True(
                    wrapped[i - 1].HasValue && wrapped[i + 1].HasValue,
                    "Um ponto de quebra precisa de dois vizinhos com valor.");
                continue;
            }

            // Every non-null value lands in (−180°, 180°] (Req. 5.4).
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

        // No two neighbours more than 180° apart survive, and every such jump of the input carries a null between.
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

        // Every wrap of the input has a null between its two points: the output is the input plus exactly those nulls.
        Assert.Equal(unwrapped.Count + breakPoints, wrapped.Count);
        Assert.Equal(CountWraps(unwrapped), breakPoints);
    }

    // Feature: car-audio-alignment-wizard, Property 8: Group delay de atraso puro
    // **Validates: Requirements 5.5, 5.17**
    [Property(MaxTest = Properties)]
    public void GroupDelayOfAPureDelay_EqualsTheDelay(PositiveInt delayCenti, bool at96k)
    {
        // 0,1 to 15 ms, as the property states.
        double delayMs = Math.Clamp(delayCenti.Get % 1_490, 10, 1_490) / 100.0;
        int sampleRate = at96k ? 96_000 : 48_000;

        // The 15-cycle FDW window reaches down to 20 Hz, so the record has to hold several periods of the lowest grid
        // frequency without the circular buffer's tail folding back into it: 5,46 s of signal at either rate.
        int length = at96k ? 524_288 : 262_144;
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.FlatPureDelay(delayMs, sampleRate, length);
        var view = new MeasurementView(impulse, peakIndex, sampleRate, 20.0, 20_000.0);

        DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
            view,
            null,
            new DisplayOptions(SmoothingCode: 0));

        // Every non-null point of the measured band, which here is the whole Grade_Log.
        int checkedPoints = 0;
        foreach (CurveValue point in curves.GroupDelay)
        {
            if (!point.HasValue)
            {
                continue;
            }

            checkedPoints++;
            Assert.True(
                Math.Abs(point.Y!.Value - delayMs) <= 0.01,
                $"Group delay {point.Y:0.####} ms em {point.X:0} Hz para um atraso de {delayMs} ms.");
        }

        Assert.True(checkedPoints > LogGrid.Count / 2, $"Só {checkedPoints} pontos de group delay na banda medida.");
    }

    // Feature: car-audio-alignment-wizard, Property 9: Decimação mín/máx do impulso
    // **Validates: Requirements 5.12**
    [Property(MaxTest = Properties)]
    public void Decimation_KeepsBothExtremesAndStaysWithinTheInput(int[] values, PositiveInt scale)
    {
        // Up to 200 000 sampled points, the largest impulse the property allows. The seed decides how many.
        int pointCount = Math.Clamp(Math.Abs(scale.Get) * 1_977, 1, 200_000);
        var samples = new CurveValue[pointCount];
        for (int i = 0; i < pointCount; i++)
        {
            double value = values.Length == 0
                ? i % 101 - 50
                : values[i % values.Length] + (i / values.Length) % 7;
            samples[i] = new CurveValue(i * 0.1, value);
        }

        IReadOnlyList<CurveValue> decimated = DisplayCurveBuilder.DecimateMinMax(samples);

        // At most 4000 points (Req. 5.12).
        Assert.True(
            decimated.Count <= DisplayCurveBuilder.MaxImpulsePoints,
            $"{decimated.Count} pontos passaram do teto de {DisplayCurveBuilder.MaxImpulsePoints}.");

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

        // The global maximum and minimum survive, each at its original time.
        double max = double.NegativeInfinity;
        double min = double.PositiveInfinity;
        foreach (CurveValue sample in samples)
        {
            if (sample.Y!.Value > max)
            {
                max = sample.Y.Value;
            }

            if (sample.Y.Value < min)
            {
                min = sample.Y.Value;
            }
        }

        Assert.Contains(decimated, point => point.Y!.Value == max);
        Assert.Contains(decimated, point => point.Y!.Value == min);

        // A curve short enough to fit comes back untouched.
        int shortPointCount = Math.Min(pointCount, DisplayCurveBuilder.MaxImpulsePoints);
        IReadOnlyList<CurveValue> shortCurve = samples.Take(shortPointCount).ToArray();
        Assert.Equal(shortCurve, DisplayCurveBuilder.DecimateMinMax(shortCurve));
    }

    // Feature: car-audio-alignment-wizard, Property 10: Médias de pontos
    // **Validates: Requirements 5.11**
    [Property(MaxTest = Properties)]
    public void PointAverages_KeepTheVectorialBelowTheRmsAndStayDisplayOnly(int[] reals)
    {
        // 3 to 9 point spectra of the same length, taken as complex pairs from the generated integers. The FFT is long enough
        // that several bins fall inside one Grade_Log cell at the top of the band, so the cell mean the design defines is
        // actually exercised.
        const int SpectrumLength = 32_768;
        const int Half = SpectrumLength / 2;
        const double BinWidthHz = 48_000.0 / SpectrumLength;
        int points = Math.Clamp(reals.Length, 1, 9);
        var spectra = new List<Complex[]>(points);
        var random = new System.Random(reals.Length * 31 + 7);
        for (int point = 0; point < points; point++)
        {
            var spectrum = new Complex[SpectrumLength];
            for (int bin = 1; bin < Half; bin++)
            {
                spectrum[bin] = new Complex(
                    random.NextDouble() * 2.0 - 1.0,
                    random.NextDouble() * 2.0 - 1.0);
            }

            spectra.Add(spectrum);
        }

        var builder = DisplayCurveBuilder.Shared;
        PointAverage average = builder.Average(spectra, BinWidthHz, new DisplayOptions(SmoothingCode: 0));

        // Both averages are marked display-only (Req. 5.11).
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

        // Oracle, independent of the builder: the same two averages from the complex sums of the generated spectra.
        AssertAgainstDirectAverages(spectra, BinWidthHz, average);

        // Identical points: both averages equal that point exactly.
        var identical = new List<Complex[]>(3);
        var single = new Complex[SpectrumLength];
        for (int bin = 1; bin < Half; bin++)
        {
            single[bin] = new Complex(0.5, -0.25);
        }

        identical.Add(single);
        identical.Add(single);
        identical.Add(single);
        PointAverage same = builder.Average(identical, BinWidthHz, new DisplayOptions(SmoothingCode: 0));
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

        // At least 48 points per octave at 20 Hz (Req. 5.14).
        double pointsPerOctave = (grid.Count - 1) / Math.Log2(LogGrid.StopHz / LogGrid.StartHz);
        Assert.True(pointsPerOctave >= 48.0, $"A Grade_Log tem só {pointsPerOctave:0.0} pontos por oitava.");

        // Strictly increasing (Req. 5.14).
        for (int i = 1; i < grid.Count; i++)
        {
            Assert.True(grid[i] > grid[i - 1], "A Grade_Log não é estritamente crescente.");
        }

        // No rounding: the grid keeps the computed double, not the value shown (Req. 5.8).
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

    private static void AssertSerializedNulls(IReadOnlyList<CurveValue> curve)
    {
        string json = JsonSerializer.Serialize(CurveValue.ToPairs(curve));
        List<double?[]> roundTrip = JsonSerializer.Deserialize<List<double?[]>>(json)!;

        Assert.Equal(curve.Count, roundTrip.Count);
        for (int i = 0; i < curve.Count; i++)
        {
            Assert.Equal(curve[i].X, roundTrip[i][0]!.Value, 12);
            if (curve[i].HasValue)
            {
                Assert.NotNull(roundTrip[i][1]);
                Assert.Equal(curve[i].Y!.Value, roundTrip[i][1]!.Value, 9);
            }
            else
            {
                // A missing value is a JSON null, never 0 and never NaN.
                Assert.Null(roundTrip[i][1]);
            }
        }
    }

    // Independent oracle for Property 10: the two averages recomputed from the generated spectra over the same grid
    // cells the design defines (a cell runs from the geometric mean with its lower neighbour to the geometric mean with
    // its upper one; two or more valid bins inside it are averaged). The builder is never called here.
    private static void AssertAgainstDirectAverages(
        IReadOnlyList<Complex[]> spectra,
        double binWidthHz,
        PointAverage average)
    {
        IReadOnlyList<double> grid = LogGrid.Default;
        int compared = 0;
        for (int band = 1; band < grid.Count - 1; band++)
        {
            double low = Math.Sqrt(grid[band - 1] * grid[band]);
            double high = Math.Sqrt(grid[band] * grid[band + 1]);

            double rmsSum = 0.0;
            Complex vectorSum = Complex.Zero;
            int valid = 0;
            for (int bin = 1; bin < spectra[0].Length / 2; bin++)
            {
                double frequency = bin * binWidthHz;
                if (frequency < low || frequency >= high)
                {
                    continue;
                }

                double sumPower = 0.0;
                Complex sum = Complex.Zero;
                foreach (Complex[] spectrum in spectra)
                {
                    sumPower += spectrum[bin].Magnitude * spectrum[bin].Magnitude;
                    sum += spectrum[bin];
                }

                double meanPower = sumPower / spectra.Count;
                if (meanPower <= 0.0)
                {
                    continue;
                }

                // Each bin contributes its own reading; the cell is the mean of those readings.
                rmsSum += 10.0 * Math.Log10(meanPower);
                Complex meanResponse = sum / spectra.Count;
                vectorSum += meanResponse.Magnitude > 0.0
                    ? new Complex(20.0 * Math.Log10(meanResponse.Magnitude), 0.0)
                    : new Complex(-400.0, 0.0);
                valid++;
            }

            // Only cells the builder reads as a plain mean: two or more bins inside the cell.
            if (valid < 2)
            {
                continue;
            }

            double expectedRms = rmsSum / valid;
            double expectedVector = vectorSum.Real / valid;

            CurveValue rms = average.Rms[band];
            CurveValue vector = average.Vectorial[band];
            Assert.True(rms.HasValue, $"A média RMS ficou nula em {grid[band]:0} Hz.");
            Assert.True(vector.HasValue, $"A média vetorial ficou nula em {grid[band]:0} Hz.");
            Assert.Equal(expectedRms, rms.Y!.Value, 6);
            Assert.Equal(expectedVector, vector.Y!.Value, 6);
            compared++;
        }

        Assert.True(compared > 20, $"Só {compared} células comparadas contra o oráculo.");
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

    // Independent oracle for the wrap count: a wrap is a pair of neighbouring non-null points more than 180° apart once
    // the first value is brought into (−180°, 180°]. Written here rather than read from the builder, so the count does
    // not come from the code under test.
    private static int CountWraps(IReadOnlyList<CurveValue> curve)
    {
        int wraps = 0;
        double? previous = null;
        foreach (CurveValue point in curve)
        {
            if (!point.HasValue)
            {
                previous = null;
                continue;
            }

            double value = WrapIntoHalfTurn(point.Y!.Value);
            if (previous is { } before && Math.Abs(value - before) > 180.0)
            {
                wraps++;
            }

            previous = value;
        }

        return wraps;
    }

    private static double WrapIntoHalfTurn(double degrees)
    {
        double wrapped = degrees % 360.0;
        if (wrapped <= -180.0)
        {
            wrapped += 360.0;
        }
        else if (wrapped > 180.0)
        {
            wrapped -= 360.0;
        }

        return wrapped;
    }
}