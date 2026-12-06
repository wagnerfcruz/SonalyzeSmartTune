using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>The level planner end to end (Req. 18.4–18.9, design C5): levels, gains, residual table, recheck and log.</summary>
public class LevelPlannerPlanTests
{
    private const double Width = 0.25;
    private const int Count = 80_001;
    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");
    private static readonly TargetCurve Flat = TargetCurve.CreateParametric(0.0, 0.0).Curve!;

    private static FilterSetting Lr24(double hz) => new(CrossoverFilterFamily.LinkwitzRiley, 24, hz);

    private static Complex Filters(FilterSetting? highPass, FilterSetting? lowPass, double hz)
    {
        CrossoverEdge? Edge(FilterSetting? f) => f is null ? null : new CrossoverEdge(f.Family, f.FrequencyHz, f.SlopeDbPerOctave);
        CrossoverKind kind = (highPass, lowPass) switch
        {
            (null, null) => CrossoverKind.Off,
            (null, _) => CrossoverKind.LowPass,
            (_, null) => CrossoverKind.HighPass,
            _ => CrossoverKind.BandPass,
        };
        return kind == CrossoverKind.Off
            ? Complex.One
            : CrossoverFilter.Response(new CrossoverSpec(kind, LowPassEdge: Edge(lowPass), HighPassEdge: Edge(highPass)), hz, 192_000);
    }

    /// <summary>One way of a synthetic car: its filters, its level over the flat target in its band, and its response.</summary>
    private sealed record Way(string Id, ChannelRole Role, ChannelSide Side, FilterSetting? HighPass, FilterSetting? LowPass, double LevelDb)
    {
        public LevelBand Band => LevelBands.For(Role, HighPass, LowPass, Flat).Band!.Value;

        private double? skirt;

        /// <summary>The energy mean of the filters' power over the band, by integration in ln f: what the filters take.</summary>
        public double SkirtDb => skirt ??= LevelAcoustics.EnergyMeanDb(
            hz => Math.Pow(Filters(HighPass, LowPass, hz).Magnitude, 2.0), Band.LowHz, Band.HighHz, 50_000);

        /// <summary>The amplitude that reads <see cref="LevelDb"/> over the band.</summary>
        public double AmplitudeDb => LevelDb - SkirtDb;

        public Complex At(double hz, double extraDb = 0.0) =>
            Math.Pow(10.0, (AmplitudeDb + extraDb) / 20.0) * Filters(HighPass, LowPass, hz);

        public LevelChannelInput Input(double currentGainDb = 0.0, params (string Point, double ExtraDb)[] points) => new(
            Id, Role, Side, HighPass, LowPass, currentGainDb,
            points.Select(p => new LevelPointResponse(p.Point, LevelAcoustics.ComplexSpectrum(Width, Count, hz => At(hz, p.ExtraDb))))
                .ToArray());
    }

    // A three-way car whose crossovers are complementary LR24s more than five octaves apart. Each way reads the given level.
    private static readonly Way[] Car =
    [
        new("sub", ChannelRole.Subwoofer, ChannelSide.Mono, null, Lr24(60.0), 4.0),
        new("mid-l", ChannelRole.Midrange, ChannelSide.Left, Lr24(60.0), Lr24(3_000.0), 0.0),
        new("tw-l", ChannelRole.Tweeter, ChannelSide.Left, Lr24(3_000.0), null, 2.5),
    ];

    // Three points: one 0.3 dB up and one 5 dB down, so the median over the points is the first.
    private static readonly (string, double)[] Points = [("p1", 0.0), ("p2", 0.3), ("p3", -5.0)];

    private static LevelPlanRequest Request(IEnumerable<LevelChannelInput> channels, LevelPlanOptions? options = null) =>
        new(channels.ToArray(), Flat, Steg, options ?? new LevelPlanOptions());

    private static int[] OwnBands(Way way)
    {
        (double low, double high) = LevelAcoustics.LevelBandOf(
            way.Role == ChannelRole.Subwoofer, way.HighPass?.FrequencyHz, way.LowPass?.FrequencyHz).Band!.Value;
        return LevelAcoustics.OwnBandsOf(low, high);
    }

    /// <summary>A way with an ideal crossover at 70 Hz: <paramref name="value"/> on its side of it, nothing on the other. Its
    /// level band reads exactly |value|, and a sum reads exactly what its members add up to.</summary>
    private static LevelChannelInput Brick(string id, ChannelRole role, ChannelSide side, Complex value)
    {
        bool sub = role == ChannelRole.Subwoofer;
        return new LevelChannelInput(
            id, role, side, sub ? null : Lr24(70.0), sub ? Lr24(70.0) : null, 0.0,
            [new LevelPointResponse("p1", LevelAcoustics.ComplexSpectrum(Width, Count, hz => (hz < 70.0) == sub ? value : Complex.Zero))]);
    }

    private static LevelChannelInput BrickSub => Brick("sub", ChannelRole.Subwoofer, ChannelSide.Mono, Complex.One);

    [Fact]
    public void StereoFrontSumsThreeDbOverAMonoSub_SoTheSuggestionIsPlusThree_AndThePlanKeepsItsAdjustment()
    {
        // Left and right a quarter of a turn apart add as powers, +3.01 dB, at every frequency above 70 Hz.
        LevelChannelInput[] car =
        [
            BrickSub,
            Brick("mid-l", ChannelRole.Midrange, ChannelSide.Left, Complex.One),
            Brick("mid-r", ChannelRole.Midrange, ChannelSide.Right, Complex.ImaginaryOne),
        ];

        LevelPlanResult result = LevelPlanner.Plan(Request(car));

        LevelReport report = result.Report!;
        Assert.All(report.Gains, gain => Assert.Equal(0.0, gain.GainDb));
        Assert.InRange(report.SubLevelOverTargetDb!.Value, -1e-9, 1e-9);
        Assert.Equal(3.0, report.SuggestedSubAdjustDb);

        // The sub's own bands, 31.5 and 40 Hz, sit 3.01 dB under the front's in the system table.
        Assert.InRange(report.Residual.SystemDeviationDb[2]!.Value + 3.0103, -0.001, 0.001);
        Assert.InRange(report.Residual.SystemDeviationDb[3]!.Value + 3.0103, -0.001, 0.001);
        WizardMessage advice = result.Messages.Single(m => m.Code == LevelCodes.SubAdjustSuggested);
        Assert.Equal(WizardMessageSeverity.Info, advice.Severity);
        Assert.Contains("as bandas do sub ficam 3,01 dB abaixo das bandas da frente", advice.Message);
        Assert.Contains("Sugestão: ajuste do sub em +3 dB (o plano usou 0 dB).", advice.Message);
        Assert.DoesNotContain("limite", advice.Message);
        Assert.Contains("Sugestão de ajuste do sub: +3 dB", result.Log);
    }

    [Fact]
    public void Suggestion_DoesNotDependOnTheAdjustmentApplied_AndIsSilentOnceItIsApplied()
    {
        LevelChannelInput[] car =
        [
            BrickSub,
            Brick("mid-l", ChannelRole.Midrange, ChannelSide.Left, Complex.One),
            Brick("mid-r", ChannelRole.Midrange, ChannelSide.Right, Complex.ImaginaryOne),
        ];

        LevelPlanResult raised = LevelPlanner.Plan(Request(car, new LevelPlanOptions(SubAdjustDb: 2.0)));
        LevelPlanResult applied = LevelPlanner.Plan(Request(car, new LevelPlanOptions(SubAdjustDb: 3.0)));

        // +2 dB applied leaves 1.01 dB to go: the suggestion is still +3 dB.
        Assert.Equal(3.0, raised.Report!.SuggestedSubAdjustDb);
        Assert.Contains("(o plano usou +2 dB)", raised.Messages.Single(m => m.Code == LevelCodes.SubAdjustSuggested).Message);
        Assert.Equal(3.0, applied.Report!.SuggestedSubAdjustDb);
        Assert.DoesNotContain(applied.Messages, m => m.Code == LevelCodes.SubAdjustSuggested);
        Assert.Equal(-3.0, applied.Report.Gains.Single(g => g.ChannelId == "mid-l").GainDb);
    }

    [Fact]
    public void CoherentFronts_AskForMore_AndTheSuggestionStopsAtSixDb()
    {
        LevelChannelInput left = Brick("mid-l", ChannelRole.Midrange, ChannelSide.Left, Complex.One);
        LevelChannelInput right = Brick("mid-r", ChannelRole.Midrange, ChannelSide.Right, Complex.One);
        LevelChannelInput centre = Brick("mid-c", ChannelRole.Midrange, ChannelSide.Mono, Complex.One);

        LevelPlanResult pair = LevelPlanner.Plan(Request([BrickSub, left, right]));
        LevelPlanResult three = LevelPlanner.Plan(Request([BrickSub, left, right, centre]));

        // Two in phase add +6.02 dB, which rounds to the limit; three add +9.54 dB, which the limit cuts and says so.
        Assert.Equal(6.0, pair.Report!.SuggestedSubAdjustDb);
        WizardMessage two = pair.Messages.Single(m => m.Code == LevelCodes.SubAdjustSuggested);
        Assert.Contains("ficam 6,02 dB abaixo", two.Message);
        Assert.DoesNotContain("limite", two.Message);
        Assert.Equal(6.0, three.Report!.SuggestedSubAdjustDb);
        WizardMessage many = three.Messages.Single(m => m.Code == LevelCodes.SubAdjustSuggested);
        Assert.Contains("ficam 9,54 dB abaixo", many.Message);
        Assert.Contains("A diferença pediria +9,54 dB; a sugestão fica no limite de ±6 dB.", many.Message);
    }

    [Fact]
    public void MonoFrontOrNoSub_SuggestsNothingNew()
    {
        LevelPlanResult mono = LevelPlanner.Plan(Request([BrickSub, Brick("mid-l", ChannelRole.Midrange, ChannelSide.Left, Complex.One)]));
        LevelPlanResult noSub = LevelPlanner.Plan(Request([
            Brick("mid-l", ChannelRole.Midrange, ChannelSide.Left, Complex.One),
            Brick("mid-r", ChannelRole.Midrange, ChannelSide.Right, Complex.ImaginaryOne),
        ]));

        Assert.Equal(0.0, mono.Report!.SuggestedSubAdjustDb);
        Assert.DoesNotContain(mono.Messages, m => m.Code == LevelCodes.SubAdjustSuggested);
        Assert.Null(noSub.Report!.SuggestedSubAdjustDb);
        Assert.DoesNotContain(noSub.Messages, m => m.Code == LevelCodes.SubAdjustSuggested);
        Assert.Contains("Sugestão de ajuste do sub: sem dado", noSub.Log);
    }

    [Fact]
    public void FlatCarWithComplementaryCrossovers_LandsEveryWayOnTheTarget_AndTheTableReadsWhatTheSumIs()
    {
        LevelChannelInput[] inputs = Car.Select(way => way.Input(0.0, Points)).ToArray();

        LevelPlanResult result = LevelPlanner.Plan(Request(inputs));

        Assert.Equal(LevelPlanStatus.Planned, result.Status);
        LevelReport report = result.Report!;
        var gains = report.Gains.ToDictionary(g => g.ChannelId);

        // R is the midrange's 0 dB: the sub (4 dB) and the tweeter (2.5 dB) are cut onto it, on the STEG's 0.5 dB steps.
        Assert.InRange(result.ReferenceLevelDb!.Value, -0.02, 0.02);
        Assert.Equal(["mid-l", "sub", "tw-l"], report.Gains.Select(g => g.ChannelId));
        Assert.Equal(-4.0, gains["sub"].GainDb);
        Assert.Equal(0.0, gains["mid-l"].GainDb);
        Assert.Equal(-2.5, gains["tw-l"].GainDb);
        foreach (Way way in Car)
        {
            ChannelGain gain = gains[way.Id];
            Assert.InRange(gain.LevelOverTargetDb!.Value - way.LevelDb, -0.02, 0.02);
            Assert.InRange(gain.PostGainOffsetDb!.Value, -0.03, 0.03);
            Assert.Equal(way.Band, gain.Band);
            Assert.Equal(3, gain.PointsUsed);
            Assert.False(gain.Clamped || gain.Excluded);
            Assert.Null(gain.ExclusionCode);
        }

        Assert.InRange(report.SubLevelOverTargetDb!.Value, -0.03, 0.03);
        Assert.Empty(report.Rechecks);

        // The table: each channel's row is its own bands' shape; the system's is the sum with the new gains, against the
        // same sum integrated over ln f and levelled by the median of its 300 Hz–3 kHz bands.
        Assert.Equal(ThirdOctaveBands.NominalCentersHz, report.Residual.BandCentersHz);
        Assert.Equal(["mid-l", "sub", "tw-l"], report.Residual.DeviationDbByChannel.Keys);
        foreach (Way way in Car)
        {
            LevelChannelInput input = inputs.Single(i => i.ChannelId == way.Id);
            Assert.Equal(ResidualDeviation.ChannelBands(input, way.Band, Flat), report.Residual.DeviationDbByChannel[way.Id]);
        }

        double[] oracle = Enumerable.Range(0, ThirdOctaveBands.Count).Select(n =>
        {
            (double low, double high) = ThirdOctaveBands.Support(ThirdOctaveBands.All[n]);
            return LevelAcoustics.EnergyMeanDb(
                hz => Math.Pow(Car.Aggregate(Complex.Zero, (sum, way) => sum + way.At(hz, gains[way.Id].GainDb)).Magnitude, 2.0),
                low, high, 20_000);
        }).ToArray();
        double leveling = LevelAcoustics.Median(
            Enumerable.Range(0, ThirdOctaveBands.Count).Where(n => ThirdOctaveBands.All[n].CenterHz is >= 300.0 and <= 3_000.0).Select(n => oracle[n]));
        for (int n = 0; n < ThirdOctaveBands.Count; n++)
        {
            Assert.InRange(report.Residual.SystemDeviationDb[n]!.Value - (oracle[n] - leveling), -0.05, 0.05);
        }

        // The suggested sub adjustment, from the oracle's table: the front's bands less the sub's, by their medians.
        int[] subBands = OwnBands(Car[0]);
        int[] frontBands = OwnBands(Car[1]).Union(OwnBands(Car[2])).Except(subBands).ToArray();
        double below = LevelAcoustics.Median(frontBands.Select(n => oracle[n] - leveling)) -
                       LevelAcoustics.Median(subBands.Select(n => oracle[n] - leveling));
        double suggested = Math.Clamp(Math.Round(below / 0.5, MidpointRounding.AwayFromZero) * 0.5, -6.0, 6.0);
        Assert.Equal(suggested, report.SuggestedSubAdjustDb);
        string[] codes = suggested == 0.0
            ? [LevelCodes.RecheckUnavailable]
            : [LevelCodes.SubAdjustSuggested, LevelCodes.RecheckUnavailable];
        Assert.Equal(codes, result.Messages.Select(m => m.Code));
        WizardMessage only = result.Messages[^1];
        Assert.Equal(WizardMessageSeverity.Warning, only.Severity);
        Assert.Contains("pelo canal mid-l", result.Log);
        Assert.Contains("ganho -4 dB", result.Log);
        Assert.Contains("ganho -2,5 dB", result.Log);
        Assert.Contains("Junções não reavaliadas", result.Log);
    }

    [Fact]
    public void OrderOfChannelsAndPoints_ChangesNothing()
    {
        LevelChannelInput[] inputs = Car.Select(way => way.Input(0.0, Points)).ToArray();
        LevelChannelInput[] shuffled = inputs.Reverse()
            .Select(input => input with { Points = input.Points.Reverse().ToArray() })
            .ToArray();

        LevelPlanResult one = LevelPlanner.Plan(Request(inputs));
        LevelPlanResult other = LevelPlanner.Plan(Request(shuffled));

        Assert.Equal(one.Report!.Gains, other.Report!.Gains);
        Assert.Equal(one.Report.SubLevelOverTargetDb, other.Report.SubLevelOverTargetDb);
        Assert.Equal(one.Report.Residual.DeviationDbByChannel.Keys, other.Report.Residual.DeviationDbByChannel.Keys);
        foreach (string id in one.Report.Residual.DeviationDbByChannel.Keys)
        {
            Assert.Equal(one.Report.Residual.DeviationDbByChannel[id], other.Report.Residual.DeviationDbByChannel[id]);
        }

        Assert.Equal(one.Report.Residual.SystemDeviationDb, other.Report.Residual.SystemDeviationDb);
        Assert.Equal(one.Messages, other.Messages);
        Assert.Equal(one.Log, other.Log);
        Assert.Equal(one.ReferenceLevelDb, other.ReferenceLevelDb);
    }

    [Fact]
    public void RearFill_IsLeftOut_AndChangesNothingInTheFrontOrTheSub()
    {
        LevelChannelInput[] front = Car.Select(way => way.Input(0.0, Points)).ToArray();
        LevelChannelInput rear = new Way("rear-l", ChannelRole.Rear, ChannelSide.Left, Lr24(120.0), null, -3.0).Input(-12.0, Points);

        LevelPlanResult without = LevelPlanner.Plan(Request(front));
        LevelPlanResult with = LevelPlanner.Plan(Request([.. front, rear]));

        Assert.Equal(without.Report!.Gains, with.Report!.Gains);
        Assert.Equal(without.Report.Residual.SystemDeviationDb, with.Report.Residual.SystemDeviationDb);
        Assert.DoesNotContain("rear-l", with.Report.Residual.DeviationDbByChannel.Keys);
        WizardMessage note = with.Messages[0];
        Assert.Equal(LevelCodes.RearExcluded, note.Code);
        Assert.Equal(WizardMessageSeverity.Info, note.Severity);
        Assert.Contains("rear-l", note.Message);
        Assert.Equal(without.Messages, with.Messages.Skip(1));
    }

    [Fact]
    public void NothingToLevel_IsNoData_AndSaysSo()
    {
        LevelPlanResult empty = LevelPlanner.Plan(Request([]));
        LevelPlanResult pointless = LevelPlanner.Plan(Request(Car.Select(way => way.Input(0.0))));

        foreach (LevelPlanResult result in new[] { empty, pointless })
        {
            Assert.Equal(LevelPlanStatus.NoData, result.Status);
            Assert.Null(result.Report);
            Assert.Null(result.ReferenceLevelDb);
            Assert.Equal(LevelCodes.NoData, result.Messages[^1].Code);
            Assert.Contains("os ganhos não foram calculados", result.Messages[^1].Message);
        }

        // Without points every way has no data, and each one says so before the plan gives up.
        Assert.Equal(4, pointless.Messages.Count);
        Assert.All(pointless.Messages.Take(3), m => Assert.Equal(LevelCodes.NoData, m.Code));
    }

    [Fact]
    public void WayWithoutData_StaysAt0Db_OutOfTheLevellingAndOfTheSum()
    {
        LevelChannelInput[] inputs =
        [
            Car[0].Input(0.0, Points),
            Car[1].Input(0.0, Points),
            Car[2].Input(-6.0),
        ];

        LevelPlanResult result = LevelPlanner.Plan(Request(inputs));

        ChannelGain tweeter = result.Report!.Gains.Single(g => g.ChannelId == "tw-l");
        Assert.True(tweeter.Excluded);
        Assert.Equal(LevelCodes.NoData, tweeter.ExclusionCode);
        Assert.Equal(0.0, tweeter.GainDb);
        Assert.Null(tweeter.LevelOverTargetDb);
        Assert.Null(tweeter.PostGainOffsetDb);
        Assert.Equal(0, tweeter.PointsUsed);
        Assert.All(result.Report.Residual.DeviationDbByChannel["tw-l"], value => Assert.Null(value));

        // The system is the sub and the midrange alone: it still reads every band below the tweeter's crossover.
        Assert.NotNull(result.Report.Residual.SystemDeviationDb[10]);
        WizardMessage warning = result.Messages.Single(m => m.Code == LevelCodes.NoData);
        Assert.Equal(WizardMessageSeverity.Warning, warning.Severity);
        Assert.Contains("tw-l", warning.Message);
        Assert.Contains("fora do nivelamento e da soma do sistema", warning.Message);
        Assert.Contains("tw-l: sem dado", result.Log);
    }

    private sealed class FixedEvaluator : IJunctionGainEvaluator
    {
        public List<IReadOnlyDictionary<string, double>> Asked { get; } = [];

        public IReadOnlyList<JunctionGainReading> Evaluate(IReadOnlyDictionary<string, double> gainsDbByChannel)
        {
            Asked.Add(gainsDbByChannel);
            double margin = Asked.Count == 1 ? 1.0 : 0.5;
            return [new JunctionGainReading("sub-mid", "sub ↔ médio",
                new JunctionScore(margin, margin, margin, 0.0, 0.0, -1.0, true, -30.0, 60.0, Array.Empty<CurveValue>()))];
        }
    }

    [Fact]
    public void WithAnEvaluator_TheJunctionsAreRecheckedBetweenTheCurrentGainsAndTheNewOnes()
    {
        LevelChannelInput[] inputs = Car.Select((way, i) => way.Input(-1.5 * i, Points)).ToArray();
        var evaluator = new FixedEvaluator();

        LevelPlanResult result = LevelPlanner.Plan(Request(inputs), evaluator);

        Assert.Equal(2, evaluator.Asked.Count);
        Assert.Equal(new Dictionary<string, double> { ["mid-l"] = -1.5, ["sub"] = 0.0, ["tw-l"] = -3.0 }, evaluator.Asked[0]);
        Assert.Equal(new Dictionary<string, double> { ["mid-l"] = 0.0, ["sub"] = -4.0, ["tw-l"] = -2.5 }, evaluator.Asked[1]);
        JunctionRecheck recheck = Assert.Single(result.Report!.Rechecks);
        Assert.True(recheck.MarginDropExceeded);
        Assert.Equal(LevelCodes.RecheckMargin, Assert.Single(result.Messages, m => m.Severity == WizardMessageSeverity.Warning).Code);
        Assert.DoesNotContain(result.Messages, m => m.Code == LevelCodes.RecheckUnavailable);
        Assert.Contains("Junções reavaliadas: 1; 1 com aviso.", result.Log);
    }

    [Fact]
    public void NarrowBandAndPeakyLevel_AreAnInfo()
    {
        // A 15 dB, Q 2 peak at 1 kHz over 20 Hz–20 kHz: the energy mean sits about 3.6 dB above the median.
        Func<double, double> peaky = hz => Math.Pow(10.0, (-10.0 + LevelAcoustics.PeakingDb(hz, 1_000.0, 15.0, 2.0)) / 10.0);
        LevelChannelInput narrow = new Way("mid-l", ChannelRole.Midrange, ChannelSide.Left, Lr24(300.0), Lr24(400.0), 0.0).Input(0.0, Points);
        var peak = new LevelChannelInput("tw-l", ChannelRole.Tweeter, ChannelSide.Left, null, null, 0.0,
            [new LevelPointResponse("p1", LevelAcoustics.PowerSpectrum(Width, Count, peaky))]);

        LevelPlanResult result = LevelPlanner.Plan(Request([narrow, peak]));

        WizardMessage band = result.Messages.Single(m => m.Code == LevelCodes.BandNarrow);
        Assert.Equal(WizardMessageSeverity.Info, band.Severity);
        Assert.Contains("de 300 a 400 Hz", band.Message);
        WizardMessage bias = result.Messages.Single(m => m.Code == LevelCodes.PeakDominated);
        Assert.Equal(WizardMessageSeverity.Info, bias.Severity);
        Assert.Contains("tw-l", bias.Message);
        Assert.InRange(result.Report!.Gains.Single(g => g.ChannelId == "tw-l").PeakBiasDb!.Value, 3.3, 3.9);
    }

    [Fact]
    public void FromCaptures_TheReadersRefusalsComeFirst_AndTheGainsFollowTheDeltas()
    {
        static double[] Delta(double db)
        {
            var impulse = new double[48_000];
            impulse[144] = Math.Pow(10.0, db / 20.0);
            return impulse;
        }

        var clean = new DeclaredChain(PeqBank: DeclaredPeqBank.ConfirmedEmpty);
        var open = new ChannelChain(PeqBank: DeclaredPeqBank.ConfirmedEmpty);
        double[] broken = Delta(0.0);
        broken[3] = double.NaN;
        ChannelSetup[] channels =
        [
            new("mid-l", "Médio E", 1, ChannelRole.Midrange, ChannelSide.Left, null),
            new("mid-r", "Médio D", 2, ChannelRole.Midrange, ChannelSide.Right, null),
            new("tw-l", "Tweeter E", 3, ChannelRole.Tweeter, ChannelSide.Left, null),
        ];
        LevelCapture[] captures =
        [
            new("mid-l", "p1", Delta(-3.0), 48_000, clean),
            new("mid-r", "p1", Delta(-1.0), 48_000, clean),
            new("tw-l", "p1", Delta(0.0), 48_000, clean),
            new("tw-l", "p2", broken, 48_000, clean),
        ];
        var chains = new Dictionary<string, ChannelChain> { ["mid-l"] = open, ["mid-r"] = open, ["tw-l"] = open };

        LevelPlanResult result = LevelPlanner.Plan(channels, captures, chains, Flat, Steg, new LevelPlanOptions());

        var gains = result.Report!.Gains.ToDictionary(g => g.ChannelId, g => g.GainDb);
        Assert.Equal(0.0, gains["mid-l"]);
        Assert.Equal(-2.0, gains["mid-r"]);
        Assert.Equal(-3.0, gains["tw-l"]);
        Assert.InRange(result.ReferenceLevelDb!.Value + 3.0, -1e-6, 1e-6);
        Assert.Equal(LevelCodes.InvalidImpulse, result.Messages[0].Code);
        Assert.Equal(LevelCodes.RecheckUnavailable, result.Messages[^1].Code);
    }

    [Fact]
    public void ProgrammingErrors_AreRefusedLoudly()
    {
        LevelChannelInput mid = Car[1].Input(0.0, Points);

        Assert.Throws<ArgumentNullException>(() => LevelPlanner.Plan(null!));
        Assert.Throws<ArgumentException>(() => LevelPlanner.Plan(Request([mid, mid])));
        Assert.Throws<ArgumentException>(() => LevelPlanner.Plan(Request([mid with { CurrentGainDb = double.NaN }])));
        Assert.Throws<ArgumentException>(() => LevelPlanner.Plan(Request([mid with { ChannelId = "" }])));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            LevelPlanner.Plan(Request([mid], new LevelPlanOptions(MinWeightCoverage: 0.0))));
    }
}
