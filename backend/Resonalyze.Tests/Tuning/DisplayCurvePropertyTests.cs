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

        IReadOnlyList<CurveValue>[] frequencyCurves =
        [
            curves.Magnitude, curves.Phase, curves.MinimumPhase, curves.ExcessPhase,
            curves.GroupDelay, curves.MinimumGroupDelay, curves.ExcessGroupDelay, curves.Coherence
        ];

        foreach (IReadOnlyList<CurveValue> curve in frequencyCurves)
        {
            AssertOnGrid(curve);
        }

        // Every unmeasured band is a null on every frequency curve: no point was removed and no value invented below
        // 200 Hz or above 12 kHz (Req. 5.7).
        foreach (IReadOnlyList<CurveValue> curve in frequencyCurves)
        {
            foreach (CurveValue point in curve)
            {
                if (point.X < 200.0 || point.X > 12_000.0)
                {
                    Assert.Null(point.Y);
                }
            }
        }

        // And the measured band is not empty, so the assertion above is not vacuous.
        Assert.Contains(curves.Phase, point => point.HasValue && point.X > 500.0 && point.X < 8_000.0);
        Assert.Contains(curves.Magnitude, point => point.HasValue && point.X > 500.0 && point.X < 8_000.0);

        // The wrapped phase is the grid plus null break points, congruent to the unwrapped value at the same frequency.
        AssertWrapped(curves.Phase, curves.PhaseWrapped);

        // The nulls survive the serialized form the frontend reads: same count, same positions, JSON null not 0 or NaN.
        // Positions are checked against the coverage, not against whatever the builder already returned, so a value
        // that leaked out of the band would be caught here even if it also came back from the JSON.
        foreach (IReadOnlyList<CurveValue> curve in frequencyCurves)
        {
            AssertSerializedNulls(curve);
            AssertNullPositionsMatchCoverage(curve, 200.0, 12_000.0);
        }
    }

    // Feature: car-audio-alignment-wizard, Property 6: Fase desembrulhada contínua
    // **Validates: Requirements 5.2, 5.15**
    [Property(MaxTest = Properties, Arbitrary = new[] { typeof(DisplayCurveArbitraries) })]
    public void UnwrappedPhase_IsContinuousBetweenNonNullNeighbours(BandPassCase bandPass)
    {
        // The design's domain: a synthetic minimum-phase response (band-pass of random family, order and corners) with
        // a delay τ in [0, 20] ms. The occupied band sits inside the declared coverage, so nothing here depends on the
        // masking of unmeasured bands; the continuity is the unwrap's own.
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.BandPassDelay(
            bandPass.Family,
            bandPass.SlopeDbPerOctave,
            bandPass.LowCutHz,
            bandPass.HighCutHz,
            bandPass.DelayMs,
            48_000,
            32_768);
        var view = new MeasurementView(impulse, peakIndex, 48_000, bandPass.LowCutHz, bandPass.HighCutHz);

        // The default display smoothing and no smoothing both have to hold: the property is about the unwrapped phase
        // the backend delivers, not about how far the display smoothing spreads it.
        foreach (int smoothingCode in new[] { DisplayOptions.DefaultSmoothingCode, 0 })
        {
            DisplayCurves curves = DisplayCurveBuilder.Shared.Build(
                view,
                null,
                new DisplayOptions(SmoothingCode: smoothingCode));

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
                    $"A fase saltou {difference:0.000}° entre {before.X:0.###} e {current.X:0.###} Hz " +
                    $"({bandPass}, suavização {smoothingCode}).");
            }

            // The band has to carry phase, or the assertion above would be vacuous (Req. 5.2). The expectation follows the
            // band's own width: the Grade_Log carries about 102 points per octave, so a narrow band legitimately holds
            // far fewer than a fixed quarter of the grid.
            int expectedPoints = (int)(Math.Log2(bandPass.HighCutHz / bandPass.LowCutHz) * 100.0);
            Assert.True(
                measured >= expectedPoints,
                $"Só {measured} pontos de fase numa banda que comporta ~{expectedPoints} " +
                $"({bandPass}, suavização {smoothingCode}).");
        }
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

    // Feature: car-audio-alignment-wizard, Property 7: Quebras de embrulho no backend
    // **Validates: Requirements 5.4**
    // The guaranteed crossings in both directions, plus a null between two neighbours, so the property cannot pass by
    // drawing only gentle sequences where no wrap ever happens.
    [Fact]
    public void WrapWithBreaks_InsertsABreakOnBothCrossingsAndKeepsANullBetween()
    {
        // 179° → 181° crosses upwards past the branch cut; the wrapped values are 179° and −179°, a 358° jump.
        CurveValue[] upward =
        [
            new(20.0, 179.0),
            new(25.0, 181.0)
        ];
        IReadOnlyList<CurveValue> wrappedUp = DisplayCurveBuilder.WrapWithBreaks(upward);
        Assert.Equal(3, wrappedUp.Count);
        Assert.Equal(179.0, wrappedUp[0].Y!.Value, 12);
        Assert.False(wrappedUp[1].HasValue);
        Assert.Equal(-179.0, wrappedUp[2].Y!.Value, 12);
        Assert.True(wrappedUp[1].X > wrappedUp[0].X && wrappedUp[1].X < wrappedUp[2].X);

        // And the way back: −179° → −181° becomes −179° and 179°, again a 358° jump.
        CurveValue[] downward =
        [
            new(20.0, -179.0),
            new(25.0, -181.0)
        ];
        IReadOnlyList<CurveValue> wrappedDown = DisplayCurveBuilder.WrapWithBreaks(downward);
        Assert.Equal(3, wrappedDown.Count);
        Assert.Equal(-179.0, wrappedDown[0].Y!.Value, 12);
        Assert.False(wrappedDown[1].HasValue);
        Assert.Equal(179.0, wrappedDown[2].Y!.Value, 12);

        // A null between two neighbours resets the comparison: no break is invented across it, and the null stays.
        CurveValue[] acrossNull =
        [
            new(20.0, 170.0),
            new(25.0, null),
            new(30.0, -170.0)
        ];
        IReadOnlyList<CurveValue> wrappedAcrossNull = DisplayCurveBuilder.WrapWithBreaks(acrossNull);
        Assert.Equal(3, wrappedAcrossNull.Count);
        Assert.Equal(170.0, wrappedAcrossNull[0].Y!.Value, 12);
        Assert.False(wrappedAcrossNull[1].HasValue);
        Assert.Equal(-170.0, wrappedAcrossNull[2].Y!.Value, 12);

        // Exactly 180° apart is not a wrap: the values are ≤ 180° apart and stay adjacent.
        CurveValue[] atTheLimit =
        [
            new(20.0, 0.0),
            new(25.0, 180.0)
        ];
        Assert.Equal(2, DisplayCurveBuilder.WrapWithBreaks(atTheLimit).Count);

        // The deterministic case the old oracle missed: 10° and 370° wrap to the same 10°, so comparing the wrapped
        // values finds nothing, yet the unwrapped phase crossed the cut. The independent oracle must agree with the
        // builder here — it used to predict zero breaks and now predicts one.
        CurveValue[] sameWrappedValue =
        [
            new(20.0, 10.0),
            new(25.0, 370.0)
        ];
        Assert.Equal(1, CountWraps(sameWrappedValue));
        Assert.Equal(3, DisplayCurveBuilder.WrapWithBreaks(sameWrappedValue).Count);
    }

    // Feature: car-audio-alignment-wizard, Property 7: Quebras de embrulho no backend
    // **Validates: Requirements 5.4**
    // The oracle and the production code read the same five pairs, so a divergence in either direction shows up here
    // rather than only inside a random draw.
    [Fact]
    public void TheOracleAndTheBuilderAgreeOnTheBoundaryPairs()
    {
        double justAboveMinusHalfATurn = Math.BitIncrement(-180.0);
        (string Name, CurveValue[] Pair, int Expected)[] cases =
        [
            ("0° → 180°", [new(20.0, 0.0), new(25.0, 180.0)], 0),
            ("180° → 181°", [new(20.0, 180.0), new(25.0, 181.0)], 1),
            ("10° → 370°", [new(20.0, 10.0), new(25.0, 370.0)], 1),
            ("370° → 10°", [new(20.0, 370.0), new(25.0, 10.0)], 1),
            ("−180⁺° → −179°", [new(20.0, justAboveMinusHalfATurn), new(25.0, -179.0)], 0)
        ];

        foreach ((string name, CurveValue[] pair, int expected) in cases)
        {
            Assert.Equal(expected, CountWraps(pair));

            IReadOnlyList<CurveValue> wrapped = DisplayCurveBuilder.WrapWithBreaks(pair);
            Assert.Equal(pair.Length + expected, wrapped.Count);
        }
    }

    // Feature: car-audio-alignment-wizard, Property 8: Group delay de atraso puro
    // **Validates: Requirements 5.5, 5.17**
    // The delay is drawn from a generator that spans the design's whole domain, 0,10 to 15,00 ms, so the ends are
    // exercised and not only whatever a modulo happened to produce.
    [Property(MaxTest = Properties, Arbitrary = new[] { typeof(DisplayCurveArbitraries) })]
    public void GroupDelayOfAPureDelay_EqualsTheDelay(PureDelayGenerator delays, bool at96k)
    {
        double delayMs = delays.DelayMs;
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
    // The design's ceiling, stated here rather than read from the constant under test, so a wrong constant cannot make
    // the assertion agree with itself.
    private const int DecimationCeiling = 4_000;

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

        // At most 4000 points, the ceiling the design states (Req. 5.12).
        Assert.True(
            decimated.Count <= DecimationCeiling,
            $"{decimated.Count} pontos passaram do teto de {DecimationCeiling}.");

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
        int shortPointCount = Math.Min(pointCount, DecimationCeiling);
        IReadOnlyList<CurveValue> shortCurve = samples.Take(shortPointCount).ToArray();
        Assert.Equal(shortCurve, DisplayCurveBuilder.DecimateMinMax(shortCurve));
    }

    // Feature: car-audio-alignment-wizard, Property 9: Decimação mín/máx do impulso
    // **Validates: Requirements 5.12**
    // The boundary sizes of the design: 4000 points come back untouched, 4001 is decimated and 200 000 is the largest
    // input the property allows. Each is checked on its own so no random draw has to land on it.
    [Theory]
    [InlineData(4_000, false)]
    [InlineData(4_001, true)]
    [InlineData(200_000, true)]
    public void Decimation_HandlesTheBoundarySizes(int pointCount, bool mustShrink)
    {
        var samples = new CurveValue[pointCount];
        for (int i = 0; i < pointCount; i++)
        {
            // A spike at each end, so the extremes sit at known, distant times.
            double value = i == 0 ? -1_000.0 : i == pointCount - 1 ? 1_000.0 : Math.Sin(i * 0.01);
            samples[i] = new CurveValue(i * 0.1, value);
        }

        IReadOnlyList<CurveValue> decimated = DisplayCurveBuilder.DecimateMinMax(samples);

        Assert.True(
            decimated.Count <= DecimationCeiling,
            $"{decimated.Count} pontos passaram do teto de {DecimationCeiling}.");

        if (mustShrink)
        {
            Assert.True(decimated.Count < pointCount, $"{pointCount} pontos não foram decimados.");
        }
        else
        {
            // Exactly at the ceiling: nothing to do, the curve comes back as it went in.
            Assert.Equal(samples, decimated);
        }

        // Both extremes survive at their original times, whatever the size.
        Assert.Contains(decimated, point => point.X == 0.0 && point.Y!.Value == -1_000.0);
        Assert.Contains(
            decimated,
            point => point.X == (pointCount - 1) * 0.1 && point.Y!.Value == 1_000.0);

        // And the times never go backwards.
        for (int i = 1; i < decimated.Count; i++)
        {
            Assert.True(decimated[i].X >= decimated[i - 1].X, "Os tempos decresceram.");
        }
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

        // Identical points: both averages equal that point's own level, known independently of the builder.
        // |0,5 − 0,25j| = √(0,25 + 0,0625) = √0,3125, so the level is 20·log10(√0,3125).
        var identical = new List<Complex[]>(3);
        var single = new Complex[SpectrumLength];
        for (int bin = 1; bin < Half; bin++)
        {
            single[bin] = new Complex(0.5, -0.25);
        }

        identical.Add(single);
        identical.Add(single);
        identical.Add(single);
        double knownLevelDb = 20.0 * Math.Log10(Math.Sqrt(0.5 * 0.5 + 0.25 * 0.25));
        PointAverage same = builder.Average(identical, BinWidthHz, new DisplayOptions(SmoothingCode: 0));

        int identicalCompared = 0;
        for (int i = 0; i < same.Rms.Count; i++)
        {
            if (!same.Rms[i].HasValue)
            {
                continue;
            }

            identicalCompared++;
            // Both averages equal the known level of the input, not merely each other.
            Assert.Equal(knownLevelDb, same.Rms[i].Y!.Value, 6);
            Assert.Equal(knownLevelDb, same.Vectorial[i].Y!.Value, 6);
            Assert.Equal(same.Rms[i].Y!.Value, same.Vectorial[i].Y!.Value, 9);
        }

        Assert.True(identicalCompared > 100, $"Só {identicalCompared} pontos idênticos comparados.");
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

    // Independent of what the builder returned: every point outside the declared coverage must be null in the serialized
    // form, and the count of nulls there must equal the number of grid points outside it (Req. 5.7, 5.16).
    private static void AssertNullPositionsMatchCoverage(
        IReadOnlyList<CurveValue> curve,
        double lowHz,
        double highHz)
    {
        int expectedOutside = 0;
        foreach (double frequency in LogGrid.Default)
        {
            if (frequency < lowHz || frequency > highHz)
            {
                expectedOutside++;
            }
        }

        List<double?[]> pairs = JsonSerializer.Deserialize<List<double?[]>>(
            JsonSerializer.Serialize(CurveValue.ToPairs(curve)))!;

        int nullsOutside = 0;
        for (int i = 0; i < pairs.Count; i++)
        {
            double frequency = pairs[i][0]!.Value;
            if (frequency < lowHz || frequency > highHz)
            {
                Assert.Null(pairs[i][1]);
                nullsOutside++;
            }
        }

        Assert.Equal(expectedOutside, nullsOutside);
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

            double rmsPowerSum = 0.0;
            double vectorPowerSum = 0.0;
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

                // The cell aggregates the bins in power and only then reads decibels (Req. 5.11).
                rmsPowerSum += meanPower;
                Complex meanResponse = sum / spectra.Count;
                vectorPowerSum += meanResponse.Magnitude * meanResponse.Magnitude;
                valid++;
            }

            // Only cells the builder reads as a plain mean: two or more bins inside the cell.
            if (valid < 2)
            {
                continue;
            }

            double expectedRms = 10.0 * Math.Log10(rmsPowerSum / valid);
            double expectedVector = 10.0 * Math.Log10(vectorPowerSum / valid);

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

    // Independent oracle for the wrap count, written here without calling any production helper. A break is drawn
    // between two neighbouring non-null points when either of two things holds, and each pair counts at most once:
    //   1. a branch cut c = 180 + 360k lies in [min(a, b), max(a, b)) — the unwrapped phase changed turns between them,
    //      including the case where both wrapped values coincide, as 10° and 370° do;
    //   2. the segment as drawn would jump more than 180°, the protection that keeps a steep stretch from being drawn as
    //      a straight line across the chart.
    // The cut is compared with the original phases, so 0° → 180° (which ends exactly on the cut) counts nothing while
    // 180° → 181° counts one. A null in the input interrupts the comparison.
    private static int CountWraps(IReadOnlyList<CurveValue> curve)
    {
        int wraps = 0;
        double? previousUnwrapped = null;
        double? previousWrapped = null;
        foreach (CurveValue point in curve)
        {
            if (!point.HasValue)
            {
                previousUnwrapped = null;
                previousWrapped = null;
                continue;
            }

            double unwrapped = point.Y!.Value;
            double wrapped = WrapIntoHalfTurn(unwrapped);
            if (previousUnwrapped is { } beforeUnwrapped && previousWrapped is { } beforeWrapped)
            {
                bool crossedTheCut = CrossesACut(beforeUnwrapped, unwrapped);
                bool segmentWouldJump = Math.Abs(wrapped - beforeWrapped) > 180.0;
                if (crossedTheCut || segmentWouldJump)
                {
                    wraps++;
                }
            }

            previousUnwrapped = unwrapped;
            previousWrapped = wrapped;
        }

        return wraps;
    }

    // True when some cut 180 + 360k lies in [min(a, b), max(a, b)): a cut exactly at the lower end is crossed, one
    // exactly at the upper end is not, which is the (−180°, 180°] convention of the wrapped curve.
    private static bool CrossesACut(double first, double second)
    {
        double low = Math.Min(first, second);
        double high = Math.Max(first, second);
        if (!(high > low))
        {
            return false;
        }

        // The first cut at or above the lower end, then compared with the exclusive upper one.
        double cut = 360.0 * Math.Floor(low / 360.0) + 180.0;
        if (cut < low)
        {
            cut += 360.0;
        }

        return cut < high;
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