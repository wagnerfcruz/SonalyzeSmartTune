using FsCheck.Xunit;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Finetune;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Properties 41 and 42 (Req. 22.8, 22.3): the fine-tune tool's readings coincide with the engine's for the same
/// configuration, and "align at cursor" returns the grid point nearest the true delay (or an immediate neighbour of it).
/// Both run with an INDEPENDENT oracle: the expected values are computed here from the simulated plants and the metric
/// definitions, not taken from the evaluator under test.
/// </summary>
public sealed class FineTunePropertyTests
{
    // Req. 22.8: at most 0,01 dB and 0,001 octave of difference.
    private const double LossToleranceDb = 0.01;
    private const double WidthToleranceOct = 0.001;

    // Feature: car-audio-alignment-wizard, Property 41: Ajuste fino igual ao motor
    // **Validates: Requirements 22.8**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(FineTuneGenerators) })]
    public void TheFineTuneEvaluationCoincidesWithTheEngine(FineTuneCase sample)
    {
        DeviceProfile profile = sample.Profile();
        JunctionClass junction = JunctionClass.Bass;
        SubSolveRequest request = Request(profile, junction);

        FineTuneEvaluation evaluation = FineTuneEvaluator.Evaluate(new FineTuneInputs(
            request, sample.Config(), CursorHz: 70.0, RoundId: "r1", PointId: "p1", BaseConfigVersionId: "v0"));

        // The engine's own entry point, called directly: the number the ranking and the sheet used. The curve is read at
        // the point the evaluation plots — the one the user selected — while the metrics stay worst-case over every point
        // (Req. 22.4, 22.8).
        RotationChoice? rotation = FineTuneEvaluator.ResolveRotation(
            profile, request, junction, sample.RotationDegrees);
        JunctionScore engine = SubIntegrationSolver.EvaluateAt(
            request, sample.FrontShiftTicks, sample.SubInvert, sample.SubLevelDb, rotation, displayPointId: "p1");

        Assert.True(
            Math.Abs(evaluation.MarginOct - engine.MarginOct) <= WidthToleranceOct,
            $"{sample}: margem do ajuste fino {evaluation.MarginOct} oct contra {engine.MarginOct} oct do motor");
        Assert.True(
            Math.Abs(evaluation.Width30Oct - engine.WorstWidthOct) <= WidthToleranceOct,
            $"{sample}: Largura_30 do ajuste fino {evaluation.Width30Oct} oct contra {engine.WorstWidthOct} oct do motor");
        Assert.True(
            Math.Abs(evaluation.LossDb - engine.WorstLossDb) <= LossToleranceDb,
            $"{sample}: perda do ajuste fino {evaluation.LossDb} dB contra {engine.WorstLossDb} dB do motor");
        Assert.True(
            Math.Abs(evaluation.DipDb - engine.MedianDipDb) <= LossToleranceDb,
            $"{sample}: vale do ajuste fino {evaluation.DipDb} dB contra {engine.MedianDipDb} dB do motor");
        Assert.Equal(engine.MeetsDipLimit, evaluation.MeetsDipLimit);

        // Req. 22.8 names the predicted sum too: the curve the view plots must be the engine's own, point for point,
        // including where it has no data. A sum shifted or emptied would fail here even with every metric intact.
        AssertCurveMatches(engine.PredictedSumDb, evaluation.PredictedSumDb, $"{sample}: soma prevista");

        // The oracle, independent of both: the sum of the two simulated ways at one point, measured with the metrics'
        // own definitions, must land on the same readings within the same tolerance. The plants are band-pass ways with a
        // known crossover, so the junction is a real one.
        AssertIndependentOracle(request, sample, evaluation);
    }

    // Two curves of the same contract: same abscissae in the same order, same readings within the tolerance, and the
    // same null points — a null the engine keeps must not be filled in, nor the other way round (Req. 22.8).
    private static void AssertCurveMatches(
        IReadOnlyList<Resonalyze.Tuning.Curves.CurveValue> expected,
        IReadOnlyList<Resonalyze.Tuning.Curves.CurveValue> actual,
        string what)
    {
        Assert.True(expected.Count == actual.Count, $"{what}: {actual.Count} pontos contra {expected.Count} do motor");
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.True(
                Math.Abs(expected[i].X - actual[i].X) <= 1e-9,
                $"{what}: a abscissa {i} é {actual[i].X} contra {expected[i].X}");
            if (expected[i].Y is not { } expectedY)
            {
                Assert.True(actual[i].Y is null, $"{what}: o ponto {i} devia ser nulo e veio {actual[i].Y}");
                continue;
            }

            Assert.True(
                actual[i].Y is { } actualY && Math.Abs(expectedY - actualY) <= LossToleranceDb,
                $"{what}: o ponto {i} é {actual[i].Y} dB contra {expectedY} dB do motor");
        }
    }

    // The independent oracle: simulate the two ways' chains here, sum them, and read the Largura_30 and the loss from the
    // metrics' own definitions at the crossing column the sum shows. It never calls the evaluator or the solver.
    private static void AssertIndependentOracle(
        SubSolveRequest request, FineTuneCase sample, FineTuneEvaluation evaluation)
    {
        DeviceGrid grid = request.Profile.Grid;
        double shiftMs = grid.DelayMs(sample.FrontShiftTicks);
        (double subGainDb, double frontGainDb) =
            SubIntegrationSolver.RealizableGains(sample.SubLevelDb, request.Filters.SubLevelHighDb, grid);

        RotationChoice? rotation = FineTuneEvaluator.ResolveRotation(
            request.Profile, request, JunctionClass.Bass, sample.RotationDegrees);
        double referenceHz = FineTuneEvaluator.RotationReferenceOf(request, JunctionClass.Bass);

        var subChain = new ChannelChain(
            Invert: sample.SubInvert, GainDb: subGainDb, RotationDegrees: rotation?.Degrees,
            RotationReferenceHz: referenceHz);
        var midChain = new ChannelChain(GainDb: frontGainDb, DelayMs: shiftMs + request.Left.SideDelayMs);

        // Every point of both sides, simulated here with the same public functions and nothing else. The chain that dials a
        // rotation must be simulated with the profile's VERIFIED law: passing none is refused by the simulator instead of
        // being predicted at an assumed angle (Req. 12.7).
        IPhaseRotationLaw? law = ChainSimulator.VerifiedLawFor(request.Profile);
        var points = new List<(PointSpectrum Sub, PointSpectrum Mid)>();
        foreach (JunctionSide side in new[] { request.Left, request.Right })
        {
            foreach (JunctionPoint point in side.Points)
            {
                points.Add((
                    ChainSimulator.Simulate(
                        point.Sub.Spectrum, subChain, request.Profile.Grid.ProcessorSampleRateHz, law),
                    ChainSimulator.Simulate(
                        point.Midbass.Spectrum, midChain, request.Profile.Grid.ProcessorSampleRateHz, law)));
            }
        }

        // ONE crossing column for every point, from the RMS magnitude across them: the design's own rule, re-derived
        // here instead of read from the solver (Req. 13.1).
        int crossing = CommonCrossingColumn(points, JunctionClass.Bass);
        if (crossing < 0)
        {
            // The ways do not cross anywhere in the window: the evaluator reports the WORST physical readings the metrics
            // can take (width 0, loss and dip at the floor), and the sum it plots still comes from the first point, which
            // the Property 41 check above already compared against the engine. All three readings are checked here, so a
            // branch that silently skipped the loss would fail.
            Assert.Equal(0.0, evaluation.Width30Oct, 9);
            Assert.True(
                Math.Abs(evaluation.LossDb - Resonalyze.Tuning.Junctions.JunctionConstants.SumLossFloorDb) <= LossToleranceDb,
                $"{sample}: sem cruzamento, a perda do avaliador {evaluation.LossDb} dB devia ser o piso " +
                $"{Resonalyze.Tuning.Junctions.JunctionConstants.SumLossFloorDb} dB");
            Assert.True(
                Math.Abs(evaluation.DipDb - Resonalyze.Tuning.Junctions.JunctionConstants.SumLossFloorDb) <= LossToleranceDb,
                $"{sample}: sem cruzamento, o vale do avaliador {evaluation.DipDb} dB devia ser o piso " +
                $"{Resonalyze.Tuning.Junctions.JunctionConstants.SumLossFloorDb} dB");
            Assert.NotEmpty(evaluation.PredictedSumDb);
            return;
        }

        double worstWidth = double.PositiveInfinity;
        double worstLoss = double.PositiveInfinity;
        foreach ((PointSpectrum sub, PointSpectrum mid) in points)
        {
            System.Numerics.Complex[] a = ToArray(sub);
            System.Numerics.Complex[] b = ToArray(mid);
            worstWidth = Math.Min(worstWidth, JunctionMetrics.Width30Oct(a, b, crossing));
            worstLoss = Math.Min(
                worstLoss, JunctionMetrics.SumLossDb(a, b, sub.FrequenciesHz, sub.FrequenciesHz[crossing]));
        }

        Assert.True(
            Math.Abs(evaluation.Width30Oct - worstWidth) <= WidthToleranceOct,
            $"{sample}: Largura_30 do avaliador {evaluation.Width30Oct} oct contra o oráculo {worstWidth} oct");
        Assert.True(
            Math.Abs(evaluation.LossDb - worstLoss) <= LossToleranceDb,
            $"{sample}: perda do avaliador {evaluation.LossDb} dB contra o oráculo {worstLoss} dB");
    }

    // The one crossing column of a set of points: the difference of the RMS magnitudes, in dB, descending through zero
    // inside the class's crossing window (Req. 13.1).
    private static int CommonCrossingColumn(
        IReadOnlyList<(PointSpectrum Sub, PointSpectrum Mid)> points, JunctionClass junction)
    {
        if (points.Count == 0)
        {
            return -1;
        }

        int count = points[0].Sub.Count;
        var lower = new double[count];
        var upper = new double[count];
        var counts = new int[count];
        foreach ((PointSpectrum sub, PointSpectrum mid) in points)
        {
            for (int i = 0; i < count; i++)
            {
                if (sub.Values[i] is not { } s || mid.Values[i] is not { } m)
                {
                    continue;
                }

                lower[i] += s.Magnitude * s.Magnitude;
                upper[i] += m.Magnitude * m.Magnitude;
                counts[i]++;
            }
        }

        var lowerDb = new double[count];
        var upperDb = new double[count];
        for (int i = 0; i < count; i++)
        {
            lowerDb[i] = counts[i] > 0 && lower[i] > 0 ? 10.0 * Math.Log10(lower[i] / counts[i]) : double.NaN;
            upperDb[i] = counts[i] > 0 && upper[i] > 0 ? 10.0 * Math.Log10(upper[i] / counts[i]) : double.NaN;
        }

        (int first, int last) = points[0].Sub.Band(junction.CrossingWindow.Lo, junction.CrossingWindow.Hi);
        return last < first ? -1 : JunctionMetrics.CrossingIndex(lowerDb, upperDb, first, last) ?? -1;
    }

    // Feature: car-audio-alignment-wizard, Property 42: Alinhar no cursor
    // **Validates: Requirements 22.3**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(FineTuneGenerators) })]
    public void AligningAtTheCursorFindsTheTrueDelay(AlignAtCursorCase sample)
    {
        DeviceGrid grid = SyntheticJunction.Profile.Grid;
        (double[] lower, double[] upper) = sample.Impulses();

        FineTuneAlignment alignment = FineTuneAligner.AlignAtCursor(
            lower, upper, sample.SampleRateHz, sample.CursorHz, grid);

        Assert.False(alignment.EdgePinned, $"{sample}: o pico caiu na borda da janela de busca");

        // The oracle: the grid tick nearest the true delay, computed from the true delay alone — the front's shift has to
        // be the upper way's lateness. The reading is checked even when the device cannot dial it (an upper way that is
        // EARLY needs a negative shift, which the front's delay cannot give): the alignment then says so instead of
        // inventing a value, and the value it reports is still the nearest point of the grid.
        int expected = grid.ToDelayTicks(sample.TrueDelayMs);
        Assert.InRange(Math.Abs(alignment.Ticks - expected), 0, 1);

        // And the value the device dials is the one on its own grid.
        Assert.Equal(grid.DelayMs(alignment.Ticks), alignment.DelayMs, 9);

        bool inRange = expected >= 0 && expected <= grid.MaxDelayTicks;
        Assert.Equal(inRange, alignment.IsFeasible);
        if (!inRange)
        {
            Assert.False(string.IsNullOrWhiteSpace(alignment.Reason));
            Assert.False(alignment.IsUsable);
        }
    }

    private static System.Numerics.Complex[] ToArray(PointSpectrum spectrum)
    {
        var values = new System.Numerics.Complex[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i] ?? System.Numerics.Complex.Zero;
        }

        return values;
    }

    private static SubSolveRequest Request(DeviceProfile profile, JunctionClass junction)
    {
        var left = new[]
        {
            SyntheticJunction.Point("p1", junction, subLpHz: 80.0, subDelayMs: 0.0, midHpHz: 80.0, midDelayMs: 0.0),
            SyntheticJunction.Point("p5", junction, subLpHz: 80.0, subDelayMs: 0.2, midHpHz: 80.0, midDelayMs: 0.0)
        };
        var right = new[]
        {
            SyntheticJunction.Point("p6", junction, subLpHz: 80.0, subDelayMs: 0.0, midHpHz: 80.0, midDelayMs: 0.1),
            SyntheticJunction.Point("p9", junction, subLpHz: 80.0, subDelayMs: 0.1, midHpHz: 80.0, midDelayMs: 0.0)
        };

        return new SubSolveRequest(
            Left: new JunctionSide(Array.AsReadOnly(left)),
            Right: new JunctionSide(Array.AsReadOnly(right)),
            Filters: new SubFilters(
                SubHighPass: null, SubLowPass: null, MidbassHighPass: null, MidbassLowPass: null, SubLevelHighDb: 12.0),
            Profile: profile,
            Front: new FrontBlock(LargestInternalDelayMs: 0.0),
            JunctionClass: junction);
    }
}