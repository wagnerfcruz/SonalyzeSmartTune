using System.Diagnostics;
using System.Numerics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Finetune;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Sheets;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtasks 17.3 (Req. 22.2, 22.4, 22.7): the example tests of the fine-tune tool — the n·T marks of the Salto_de_Ciclo
/// at 70 Hz (T = 14,29 ms), the variant recorded in the project, and the latency budget of a live sum (20 evaluations of a
/// 9-point junction under 300 ms at p95).
/// </summary>
[Collection(FineTuneLatencyCollection.Name)]
public sealed class FineTuneExampleTests
{
    private const int Rate = SyntheticJunction.ProcessorRate;

    [Fact]
    public void TheCycleSkipMarks_LandOnWholeCyclesOfTheCrossing()
    {
        // A crossing at 70 Hz is a period of 14,29 ms: 1429 ticks of 0,01 ms. The marks are the n·T positions the design
        // names, counted from the dialled shift and kept inside the device's own delay ceiling (Req. 22.2).
        DeviceGrid grid = SyntheticJunction.Profile.Grid;
        int reference = grid.ToDelayTicks(15.0);

        IReadOnlyList<int> marks = FineTuneAligner.CycleSkipMarks(reference, crossingHz: 70.0, grid);

        Assert.NotEmpty(marks);
        int periodTicks = grid.ToDelayTicks(1000.0 / 70.0);
        Assert.Equal(1429, periodTicks);
        Assert.Equal(14.29, grid.DelayMs(periodTicks), 2);

        foreach (int mark in marks)
        {
            Assert.InRange(mark, 0, grid.MaxDelayTicks);
            int delta = mark - reference;
            Assert.Equal(0, delta % periodTicks);
            Assert.NotEqual(0, delta);
        }

        // Every mark the ceiling holds is present: above the reference up to 20 ms, below it down to 0.
        int above = (grid.MaxDelayTicks - reference) / periodTicks;
        int below = reference / periodTicks;
        Assert.Equal(above + below, marks.Count);

        // The 20 ms ceiling holds barely one period above a 15 ms reference, so the marks are exactly the ones in range:
        // the nearest period above when it fits, the nearest below when it does.
        if (reference + periodTicks <= grid.MaxDelayTicks)
        {
            Assert.Contains(reference + periodTicks, marks);
        }

        if (reference - periodTicks >= 0)
        {
            Assert.Contains(reference - periodTicks, marks);
        }
    }

    [Fact]
    public void ACycleSkipMark_CarriesTheCycleSkipLabelOfTheSolver()
    {
        // The mark is where the Salto_de_Ciclo lands: the solver's own label reads a whole number of cycles at the measured
        // crossing, so a mark one period away must be labelled as a skip of one cycle (Req. 14.5, 22.2).
        DeviceGrid grid = SyntheticJunction.Profile.Grid;
        double crossingHz = 70.0;
        int reference = grid.ToDelayTicks(5.0);
        int mark = FineTuneAligner.CycleSkipMarks(reference, crossingHz, grid)[0];
        double deltaMs = grid.DelayMs(mark) - grid.DelayMs(reference);

        CycleSkip label = SubIntegrationSolver.LabelCycleSkipAt(deltaMs, crossingHz);

        Assert.True(label.IsCycleSkip, $"the mark {deltaMs} ms is not a cycle skip at {crossingHz} Hz");
        Assert.Equal(1, Math.Abs(label.Cycles));
    }

    [Fact]
    public void ACrossingWithoutAFrequency_HasNoMarks()
    {
        DeviceGrid grid = SyntheticJunction.Profile.Grid;
        Assert.Empty(FineTuneAligner.CycleSkipMarks(100, double.NaN, grid));
        Assert.Empty(FineTuneAligner.CycleSkipMarks(100, 0.0, grid));
    }

    [Fact]
    public void SavingAVariant_RecordsItInTheProjectWithItsBaseVersion()
    {
        // Req. 22.7: the current junction configuration is recorded as a Variante, and the base configuration version it
        // derives from is preserved so the A/B and the verification know what is being compared (Req. 23.5).
        WizardSessionState state = BaselineProject();

        var result = FineTuneEndpoints.SaveVariant(
            new SaveVariantRequest(
                Name: "Sub adiantado",
                BaseConfigVersionId: "v0",
                Channels: new[]
                {
                    new ChannelConfig("sub", 1.38, true, -3.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                    new ChannelConfig("mb-l", 0.00, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
                },
                Origin: "ajuste fino"),
            state);

        JsonHttpResult<VariantDto> success = Assert.IsType<JsonHttpResult<VariantDto>>(result.Result);
        VariantDto dto = success.Value!;
        Assert.Equal("Sub adiantado", dto.Name);
        Assert.Equal("v0", dto.BaseConfigVersionId);
        Assert.Equal("ajuste fino", dto.Origin);
        Assert.Equal(2, dto.Channels.Count);

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        VariantDocument stored = Assert.Single(snapshot.Variants);
        Assert.Equal(dto.Id, stored.Id);
        Assert.Equal("v0", stored.BaseConfigVersionId);
        Assert.Equal(1.38, stored.Channels[0].DelayMs, 6);
        Assert.True(stored.Channels[0].Invert);
    }

    [Fact]
    public void SavingAVariantWithoutItsBaseVersion_IsRefused()
    {
        WizardSessionState state = BaselineProject();

        var result = FineTuneEndpoints.SaveVariant(
            new SaveVariantRequest(
                Name: "Sem base",
                BaseConfigVersionId: "v9",
                Channels: new[]
                {
                    new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
                }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Empty(state.GetSnapshot().Variants);
    }

    [Fact]
    public void SavingAVariantWithADelayOffTheGrid_IsRefused()
    {
        WizardSessionState state = BaselineProject();

        var result = FineTuneEndpoints.SaveVariant(
            new SaveVariantRequest(
                Name: "Fora da grade",
                BaseConfigVersionId: "v0",
                Channels: new[]
                {
                    new ChannelConfig("sub", 25.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
                }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Empty(state.GetSnapshot().Variants);
    }

    [Fact]
    public void TwentyEvaluationsOfANinePointJunction_StayUnderTheLatencyBudget()
    {
        // Req. 22.4: the live sum must update in at most 300 ms. The budget is checked at p95 over 20 evaluations of a
        // junction with nine points per side — the largest set the protocol produces — so one slow run cannot hide a
        // regression, and the measure is the evaluator's own cost, with no HTTP or serialization in the way.
        SubSolveRequest request = NinePointRequest();
        FineTuneInputs inputs = Inputs(request, frontShiftTicks: 20, cursorHz: 70.0);

        // One warm-up run so the JIT and the static caches are not part of the measurement.
        _ = FineTuneEvaluator.Evaluate(inputs);

        var elapsed = new List<double>(20);
        for (int i = 0; i < 20; i++)
        {
            var stopwatch = Stopwatch.StartNew();
            FineTuneEvaluation evaluation = FineTuneEvaluator.Evaluate(
                inputs with { Config = new FineTuneConfig(FrontShiftTicks: 20 + i, SubLevelDb: i % 3 * 2.0) });
            stopwatch.Stop();
            Assert.True(double.IsFinite(evaluation.MarginOct));
            elapsed.Add(stopwatch.Elapsed.TotalMilliseconds);
        }

        elapsed.Sort();
        double p95 = elapsed[(int)Math.Ceiling(0.95 * elapsed.Count) - 1];
        Assert.True(
            p95 <= 300.0,
            $"o p95 de 20 avaliações com 9 pontos foi {p95:0.0} ms, acima dos 300 ms de Req. 22.4 " +
            $"(mediana {elapsed[elapsed.Count / 2]:0.0} ms, máximo {elapsed[^1]:0.0} ms).");
    }

    [Fact]
    public void TheEvaluationReportsTheMetricsInTheSheetContract()
    {
        // Req. 22.4, 22.5, 21.10: the same structured contract the sheet uses — each metric with its unit and its value or
        // the reason it is unavailable — plus the filtered IR of both ways at the cursor.
        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0);
        FineTuneEvaluation evaluation = FineTuneEvaluator.Evaluate(Inputs(request, frontShiftTicks: 15, cursorHz: 80.0));

        SheetMetric crossing = Assert.IsType<SheetMetric>(evaluation.Context.Metric(FineTuneEvaluator.CrossingHzKey));
        Assert.True(crossing.IsAvailable);
        Assert.Equal("Hz", crossing.Unit);
        Assert.InRange(crossing.Value!.Value, 40.0, 200.0);

        foreach (string key in new[]
                 {
                     FineTuneEvaluator.MarginOctKey, FineTuneEvaluator.Width30OctKey, FineTuneEvaluator.LossDbKey,
                     FineTuneEvaluator.DipDbKey
                 })
        {
            SheetMetric metric = Assert.IsType<SheetMetric>(evaluation.Context.Metric(key));
            Assert.True(metric.IsAvailable, $"a métrica '{key}' não tem leitura");
        }

        // The rotation is not offered on the catalog profile, and the metric says why instead of inventing a value
        // (Req. 22.6).
        Assert.False(evaluation.RotationOffered);
        SheetMetric rotation = Assert.IsType<SheetMetric>(evaluation.Context.Metric(FineTuneEvaluator.RotationKey));
        Assert.False(rotation.IsAvailable);
        Assert.Equal(SheetMetric.LawNotVerifiedCode, rotation.ReasonCode);
    }

    [Fact]
    public void TheFilteredIrIsDrawnForBothWays_WithThePeaksWhereTheDelaysPutThem()
    {
        // Req. 22.5: the IR_Filtrada of the two ways at the cursor. The upper way carries the dialled shift, so its peak
        // arrives later by that shift — which is the reading the view exists for.
        double[] subImpulse = BandImpulse(peakIndex: 2_000, lowPassHz: 200.0, highPassHz: 20.0);
        double[] midImpulse = BandImpulse(peakIndex: 2_000, lowPassHz: 2_000.0, highPassHz: 60.0);
        var impulses = new FineTuneImpulses(
            new WayImpulse(Array.AsReadOnly(subImpulse), Rate, 2_000),
            new WayImpulse(Array.AsReadOnly(midImpulse), Rate, 2_000));

        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0);
        FineTuneEvaluation atZero = FineTuneEvaluator.Evaluate(
            Inputs(request, frontShiftTicks: 0, cursorHz: 80.0, impulses: impulses));
        FineTuneEvaluation shifted = FineTuneEvaluator.Evaluate(
            Inputs(request, frontShiftTicks: 150, cursorHz: 80.0, impulses: impulses));

        Assert.NotEmpty(atZero.LowerFilteredIr);
        Assert.NotEmpty(atZero.UpperFilteredIr);
        Assert.NotEmpty(shifted.UpperFilteredIr);

        double peakAtZero = PeakMs(atZero.UpperFilteredIr);
        double peakShifted = PeakMs(shifted.UpperFilteredIr);

        // 150 ticks of 0,01 ms is 1,5 ms of extra delay on the front.
        Assert.Equal(1.5, peakShifted - peakAtZero, 1);
    }

    [Fact]
    public void TheFilteredIr_DividesOutTheChainTheCaptureWasTakenThrough()
    {
        // Req. 11.12, 22.5: a capture already carries the round's own delay, gain and filters. The view must show the
        // arrival the CONFIGURATION dials, so the declared chain is divided out before the configuration's chain is
        // applied — once each. A declared 2,0 ms delay with nothing else, at the configuration's own 0 ms, must put the
        // upper way's peak where the de-embedded record's arrival is, not 2 ms after it.
        double[] midImpulse = BandImpulse(peakIndex: 2_000, lowPassHz: 2_000.0, highPassHz: 60.0);
        double[] subImpulse = BandImpulse(peakIndex: 2_000, lowPassHz: 200.0, highPassHz: 20.0);

        var undeclared = new FineTuneImpulses(
            new WayImpulse(Array.AsReadOnly(subImpulse), Rate, 2_000),
            new WayImpulse(Array.AsReadOnly(midImpulse), Rate, 2_000));
        var declared = new FineTuneImpulses(
            new WayImpulse(Array.AsReadOnly(subImpulse), Rate, 2_000),
            new WayImpulse(
                Array.AsReadOnly(midImpulse), Rate, 2_000,
                DeclaredChain.Transparent with { DelayMs = 2.0 }));

        SubSolveRequest request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0);
        double withoutDivision = PeakMs(FineTuneEvaluator.Evaluate(
            Inputs(request, frontShiftTicks: 0, cursorHz: 80.0, impulses: undeclared)).UpperFilteredIr);
        double withDivision = PeakMs(FineTuneEvaluator.Evaluate(
            Inputs(request, frontShiftTicks: 0, cursorHz: 80.0, impulses: declared)).UpperFilteredIr);

        // The undeclared way keeps the record as it is; the declared one has its 2 ms removed, so its peak comes EARLIER
        // by exactly that delay. Applying the chain a second time would move it the other way.
        Assert.Equal(2.0, withoutDivision - withDivision, 1);
    }

    private static double PeakMs(IReadOnlyList<Resonalyze.Tuning.Curves.CurveValue> curve)
    {
        double best = double.NaN;
        double largest = -1.0;
        foreach (Resonalyze.Tuning.Curves.CurveValue point in curve)
        {
            double value = point.Y is { } y ? Math.Abs(y) : 0.0;
            if (value > largest)
            {
                largest = value;
                best = point.X;
            }
        }

        return best;
    }

    private static FineTuneInputs Inputs(
        SubSolveRequest request, int frontShiftTicks, double cursorHz, FineTuneImpulses? impulses = null) =>
        new(
            request,
            new FineTuneConfig(frontShiftTicks),
            cursorHz,
            RoundId: "r1",
            PointId: "p1",
            BaseConfigVersionId: "v0",
            Impulses: impulses);

    // A junction with nine points per side — the largest the protocol produces — from the synthetic plants.
    private static SubSolveRequest NinePointRequest()
    {
        JunctionClass junction = JunctionClass.Bass;
        var left = new List<JunctionPoint>(9);
        var right = new List<JunctionPoint>(9);
        for (int i = 1; i <= 9; i++)
        {
            JunctionPoint point = SyntheticJunction.Point(
                "p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                junction, subLpHz: 80.0, subDelayMs: 0.0, midHpHz: 80.0, midDelayMs: 0.0);
            (i <= 4 ? left : right).Add(point);
        }

        return new SubSolveRequest(
            Left: new JunctionSide(Array.AsReadOnly(left.ToArray())),
            Right: new JunctionSide(Array.AsReadOnly(right.ToArray())),
            Filters: new SubFilters(
                SubHighPass: null, SubLowPass: null, MidbassHighPass: null, MidbassLowPass: null, SubLevelHighDb: 12.0),
            Profile: SyntheticJunction.Profile,
            Front: new FrontBlock(LargestInternalDelayMs: 0.0),
            JunctionClass: junction);
    }

    private static WizardSessionState BaselineProject()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        var channels = new[]
        {
            new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
            new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0),
            new ChannelSetup("mb-r", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, 95.0)
        };
        var configs = new[]
        {
            new ChannelConfig("sub", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-l", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-r", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };
        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null, Array.AsReadOnly(configs));
        var round = new RoundDocument("r1", "v0", Rate, CaptureSource.Native, DateTimeOffset.UtcNow);

        state.LoadDocument(new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "finetune",
            Name: "Ajuste fino",
            CreatedUtc: DateTimeOffset.UtcNow,
            UpdatedUtc: DateTimeOffset.UtcNow,
            Car: new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(channels)),
            Profile: ProjectMapper.ToProfileState(SyntheticJunction.Profile),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[] { version }),
            Rounds: Array.AsReadOnly(new[] { round }),
            Captures: Array.Empty<CaptureDocument>(),
            Variants: Array.Empty<VariantDocument>()));
        return state;
    }

    // A band-limited impulse at the profile's own rate: the response is the two Butterworth edges and the arrival is a
    // linear phase, so the capture is a real, causal-looking IR at the given peak sample.
    private static double[] BandImpulse(int peakIndex, double lowPassHz, double highPassHz)
    {
        int length = 65_536;
        var spec = new CrossoverSpec(
            CrossoverKind.BandPass,
            LowPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, lowPassHz, 12),
            HighPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, highPassHz, 12));
        var spectrum = new Complex[length];
        for (int bin = 1; bin <= length / 2; bin++)
        {
            double hz = (double)bin * Rate / length;
            Complex value = CrossoverFilter.Response(spec, hz, Rate) *
                            Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * peakIndex / Rate);
            if (bin == length / 2)
            {
                spectrum[bin] = new Complex(value.Real, 0.0);
            }
            else
            {
                spectrum[bin] = value;
                spectrum[length - bin] = Complex.Conjugate(value);
            }
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);
        return spectrum.Select(sample => sample.Real).ToArray();
    }
}