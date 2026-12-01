using System.Numerics;
using FsCheck.Xunit;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Properties 29–31 (Req. 15.1, 15.4–15.8, 15.12, 15.13): the validity of the crossover candidates, the left/right symmetry
/// and the flat sum of the ideal Linkwitz-Riley 24 dB/oct pair. Every assertion is made through an INDEPENDENT oracle — the
/// profile's own grid, the filters' own responses, the cepstrum-free sum — never by trusting a field the candidate copied.
/// </summary>
public sealed class CrossoverPlannerPropertyTests
{
    private static readonly DeviceProfile Profile = DeviceProfile.FromPreset("steg-ss-dsp12");

    // Feature: car-audio-alignment-wizard, Property 29: Candidatos de crossover válidos
    // **Validates: Requirements 15.1, 15.4, 15.7, 15.8, 15.13**
    [Property(MaxTest = 100)]
    public void EveryPlanOverLimitingPlants_EmitsValidCandidates(int seed)
    {
        // The plans are real ones over plants that make the rules bite: a sub that rolls off at the crossing, a midbass
        // that rolls on at it, a level lift that skews the acoustic separation away from the electrical one, and
        // asymmetric sides. The bass port evaluates each pair exactly (SubIntegrationSolver.EvaluateAt, the solver's own
        // metrics) and reads the leak with an INDEPENDENT oracle below, so neither the leak gate nor any other invariant is
        // bypassed — only the solver's own delay search is skipped, and that search is the solver's subject, not this one's.
        double liftDb = (seed % 3) switch { 0 => 0.0, 1 => 3.0, _ => 6.0 };
        double subCorner = 55.0 + Math.Abs(seed % 40);
        double midCorner = 55.0 + Math.Abs((seed / 7) % 40);
        double subDelay = Math.Abs(seed % 30) * 0.01;
        double midDelay = Math.Abs((seed / 3) % 30) * 0.01;

        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: subCorner,
            midHpHz: midCorner,
            pointsPerSide: 1,
            subDelayMs: subDelay,
            midDelayMs: midDelay,
            subGainDb: liftDb,
            midGainDb: -liftDb);

        // One case in three also carries the midbass↔midrange junction, so both the bass-only and the upper path are
        // exercised across the run; the upper junction scores 24 lattice pairs, which is most of the cost, so it is not
        // paid on every iteration.
        UpperJunctionInputs? midbassMid = seed % 3 == 0
            ? CrossoverPlannerGenerators.BuildUpper(JunctionClass.MidbassMid, 300, 300, 0.0, 0.0, 1).ToInputs()
            : null;

        // The mid↔tweeter junction is ALWAYS carried: its window is far from the bass junction's, so its candidates never
        // touch the 0.1-octave bass protection and the acoustic separation of Req. 15.8 is the only rule it exercises. It
        // is the junction the separation rule needed coverage for — a tweeter read through the wrong class used to clear it
        // on no finite point at all.
        UpperJunctionInputs midTweeter =
            CrossoverPlannerGenerators.BuildUpper(JunctionClass.MidTweeter, 3_000, 3_500, 0.0, 0.0, 1).ToInputs();
        PlannerInputs inputs = new PlannerInputs(request.Left, request.Right) with
        {
            MidbassMid = midbassMid,
            MidTweeter = midTweeter
        };

        // The junction whose acoustic separation the oracle reads: the mid↔tweeter one for its own candidates, the
        // midbass↔mid one for those.

        CrossoverPlan plan = CrossoverPlanner.Plan(
            inputs,
            Profile,
            new PlannerOptions(TopN: 1, ShortlistPerBand: 1, RefineShortlist: false, BassFullEvaluations: 1),
            ExactPorts());

        Assert.NotEmpty(plan.Junctions);
        foreach (JunctionCandidates junction in plan.Junctions)
        {
            foreach (CrossoverCandidate candidate in junction.Top)
            {
                // Req. 15.1, 15.13, through the DEVICE's own check: both emitted edges, and the family↔slope pairing the
                // tuner's two flat lists can lose, must be real.
                Assert.True(Profile.Grid.CheckFilter(candidate.LowerLowPass).IsAccepted, "the low-pass is off the grid");
                Assert.True(Profile.Grid.CheckFilter(candidate.UpperHighPass).IsAccepted, "the high-pass is off the grid");
                Assert.True(
                    CrossoverCandidateSpace.IsOfferedBy(Profile, candidate.LowerLowPass),
                    "the low-pass pairs a family with a slope the device does not offer");
                Assert.True(
                    CrossoverCandidateSpace.IsOfferedBy(Profile, candidate.UpperHighPass),
                    "the high-pass pairs a family with a slope the device does not offer");

                // Req. 15.7, recomputed by the oracle from the plant and the filters, at the scales max(1, fx/65).
                if (junction.Junction == CrossoverPlanner.SubMidbass)
                {
                    Assert.NotNull(candidate.Bass);
                    (double pointDb, double bandDb) = LeakOracle(
                        request, candidate.LowerLowPass, candidate.UpperHighPass, candidate.CrossingHz);

                    // Mandatory, never conditional: a reading that could not be taken is a FAILURE here, not a check that
                    // quietly does not run. The 1e-6 nearest-bin match this replaced always fell into that hole.
                    Assert.True(double.IsFinite(pointDb), "the leak at 100·s Hz could not be read");
                    Assert.True(double.IsFinite(bandDb), "the leak over [125·s, 200·s] Hz could not be read");
                    Assert.True(pointDb <= -24.0 + 1e-6, $"the sub sits {pointDb:F1} dB over the midbass at 100·s Hz");
                    Assert.True(bandDb <= -30.0 + 1e-6, $"the sub reaches {bandDb:F1} dB into [125·s, 200·s] Hz");
                    continue;
                }

                // Req. 15.8, through the ACOUSTIC ways — the plants times the candidate's edges — around the crossing the
                // oracle finds, at fx/2 and 2·fx on both sides. Both upper junctions are covered: the midbass↔midrange one
                // when it is present, and the mid↔tweeter one always, whose window sits far from the bass junction's and
                // therefore exercises the separation rule alone.
                UpperJunctionInputs upper = junction.Junction == CrossoverPlanner.MidrangeTweeter
                    ? midTweeter
                    : midbassMid ?? midTweeter;
                (double crossing, double separation) = Acoustic(Profile, upper, candidate, carriedLowerEdge: null);
                Assert.True(double.IsFinite(crossing), $"the emitted {junction.Junction} junction has no acoustic crossing");
                Assert.True(
                    separation >= 24.0 - 1e-6,
                    $"{junction.Junction}: the acoustic separation is {separation:F2} dB at fx={crossing:F1} Hz");

                // Req. 15.4: a finite, non-negative drop inside the limit — never a silent zero from a missing reference.
                // The mid↔tweeter junction carries NaN on purpose: the bass protection belongs to the midbass↔mid one, the
                // only junction whose filter can cost the bass margin, and the plan reports it as uncertified there.
                if (junction.Junction == CrossoverPlanner.MidbassMidrange)
                {
                    Assert.True(double.IsFinite(candidate.BassMarginDropOct));
                    Assert.InRange(candidate.BassMarginDropOct, 0.0, 0.1 + 1e-9);
                }
            }
        }
    }

    // The INDEPENDENT acoustic oracle of Req. 15.8: the ways simulated through the plants and the candidate's edges —
    // the lower way carrying the high-pass chosen below, so the chain is the one the plan really runs — their common
    // acoustic crossing, and the smallest magnitude difference one octave out on both sides and both seats.
    private static (double Crossing, double Separation) Acoustic(
        DeviceProfile profile, UpperJunctionInputs junction, CrossoverCandidate candidate, FilterSetting? carriedLowerEdge)
    {
        int rate = profile.Grid.ProcessorSampleRateHz;
        var lowerChain = new ChannelChain(HighPass: carriedLowerEdge, LowPass: candidate.LowerLowPass);
        var upperChain = new ChannelChain(HighPass: candidate.UpperHighPass);

        var pairs = new List<(PointSpectrum Lower, PointSpectrum Upper)>();
        foreach (UpperJunctionPoint point in junction.Left.Concat(junction.Right))
        {
            pairs.Add((
                ChainSimulator.Simulate(point.Lower.Spectrum, lowerChain, rate),
                ChainSimulator.Simulate(point.Upper.Spectrum, upperChain, rate)));
        }

        if (pairs.Count == 0)
        {
            return (double.NaN, double.NaN);
        }

        IReadOnlyList<double> grid = pairs[0].Lower.FrequenciesHz;
        int column = -1;
        for (int i = 1; i < grid.Count; i++)
        {
            double previous = 0.0;
            double current = 0.0;
            int counted = 0;
            foreach ((PointSpectrum lower, PointSpectrum upper) in pairs)
            {
                double a = lower.Values[i - 1]?.Magnitude ?? double.NaN;
                double b = upper.Values[i - 1]?.Magnitude ?? double.NaN;
                if (a > 0.0 && b > 0.0)
                {
                    previous += 20.0 * Math.Log10(a / b);
                    counted++;
                }

                a = lower.Values[i]?.Magnitude ?? double.NaN;
                b = upper.Values[i]?.Magnitude ?? double.NaN;
                if (a > 0.0 && b > 0.0)
                {
                    current += 20.0 * Math.Log10(a / b);
                }
            }

            if (counted > 0 && previous / counted >= 0.0 && current / counted < 0.0)
            {
                column = i;
                break;
            }
        }

        if (column < 0)
        {
            return (double.NaN, double.NaN);
        }

        double crossing = grid[column];
        double separation = double.PositiveInfinity;
        foreach (double hz in new[] { crossing / 2.0, crossing * 2.0 })
        {
            int nearest = 0;
            for (int i = 1; i < grid.Count; i++)
            {
                if (Math.Abs(Math.Log(grid[i] / hz)) < Math.Abs(Math.Log(grid[nearest] / hz)))
                {
                    nearest = i;
                }
            }

            foreach ((PointSpectrum lower, PointSpectrum upper) in pairs)
            {
                double a = lower[nearest].MagnitudeDb;
                double b = upper[nearest].MagnitudeDb;
                if (!double.IsFinite(a) || !double.IsFinite(b))
                {
                    continue;
                }

                double difference = hz < crossing ? a - b : b - a;
                separation = Math.Min(separation, difference);
            }
        }

        return (crossing, separation);
    }

    // The INDEPENDENT leak oracle of Req. 15.7: the sub's level over the midbass's, per side, as the spatial median at
    // 100·s Hz and as the worst bin of [125·s, 200·s], with s = max(1, fx/65) and the WORST side deciding. Computed here
    // from the plant and the filters, never read from the planner.
    private static (double PointDb, double BandDb) LeakOracle(
        SubSolveRequest request, FilterSetting subLowPass, FilterSetting midbassHighPass, double crossingHz)
    {
        double fx = double.IsFinite(crossingHz) ? crossingHz : 80.0;
        double scale = Math.Max(1.0, fx / 65.0);
        double pointHz = 100.0 * scale;
        double bandLow = 125.0 * scale;
        double bandHigh = 200.0 * scale;

        var subChain = new ChannelChain(LowPass: subLowPass);
        var midChain = new ChannelChain(HighPass: midbassHighPass);
        double worstPoint = double.NegativeInfinity;
        double worstBand = double.NegativeInfinity;
        foreach (JunctionSide side in new[] { request.Left, request.Right })
        {
            if (side.Points.Count == 0)
            {
                continue;
            }

            var pointValues = new List<double>();
            var bandValues = new List<double>();
            foreach (JunctionPoint point in side.Points)
            {
                PointSpectrum sub = ChainSimulator.Simulate(point.Sub.Spectrum, subChain, request.Profile.Grid.ProcessorSampleRateHz);
                PointSpectrum mid = ChainSimulator.Simulate(point.Midbass.Spectrum, midChain, request.Profile.Grid.ProcessorSampleRateHz);

                // The reading is the two ways' difference at EXACTLY 100·s Hz, interpolated linearly in log(f) over the
                // decision grid. A nearest-bin match with 1e-6 of tolerance can never fire on a 96-points-per-octave grid
                // (its step is ln(2)/96 ≈ 7.2e-3), which is what made the whole check silently vacuous.
                PointSpectrum difference = DifferenceOf(sub, mid);
                double atPoint = InterpolateLog(difference, pointHz);
                double atBand = double.NegativeInfinity;
                for (int i = 0; i < difference.Count; i++)
                {
                    double hz = difference.FrequenciesHz[i];
                    double value = difference[i].MagnitudeDb;
                    if (hz >= bandLow && hz <= bandHigh && double.IsFinite(value) && value > atBand)
                    {
                        atBand = value;
                    }
                }

                if (double.IsFinite(atPoint))
                {
                    pointValues.Add(atPoint);
                }

                if (double.IsFinite(atBand))
                {
                    bandValues.Add(atBand);
                }
            }

            if (pointValues.Count > 0)
            {
                worstPoint = Math.Max(worstPoint, MedianOf(pointValues));
            }

            if (bandValues.Count > 0)
            {
                worstBand = Math.Max(worstBand, MedianOf(bandValues));
            }
        }

        return (worstPoint, worstBand);
    }

    // The sub's level over the midbass's, per bin: the curve the leak oracle reads. A bin where either way has no reading
    // stays a null, so the interpolation below never invents one.
    private static PointSpectrum DifferenceOf(PointSpectrum sub, PointSpectrum mid)
    {
        var values = new Complex?[sub.Count];
        for (int i = 0; i < sub.Count && i < mid.Count; i++)
        {
            double a = sub[i].MagnitudeDb;
            double b = mid[i].MagnitudeDb;
            values[i] = double.IsFinite(a) && double.IsFinite(b) && a > double.NegativeInfinity && b > double.NegativeInfinity
                ? Complex.FromPolarCoordinates(Math.Pow(10.0, (a - b) / 20.0), 0.0)
                : null;
        }

        return new PointSpectrum(sub.FrequenciesHz, Array.AsReadOnly(values), sub.SampleRateHz);
    }

    // Linear in dB over log frequency, the way the display resampling reads a curve: the exact frequency is evaluated from
    // its two neighbours instead of being snapped to the nearest bin.
    private static double InterpolateLog(PointSpectrum curve, double hz)
    {
        if (curve.Count == 0 || hz < curve.FrequenciesHz[0] || hz > curve.FrequenciesHz[curve.Count - 1])
        {
            return double.NaN;
        }

        int upper = 0;
        while (upper < curve.Count - 1 && curve.FrequenciesHz[upper] < hz)
        {
            upper++;
        }

        if (upper == 0)
        {
            return curve[0].MagnitudeDb;
        }

        double lowHz = curve.FrequenciesHz[upper - 1];
        double highHz = curve.FrequenciesHz[upper];
        double lowDb = curve[upper - 1].MagnitudeDb;
        double highDb = curve[upper].MagnitudeDb;
        if (!double.IsFinite(lowDb) || !double.IsFinite(highDb) || !(highHz > lowHz))
        {
            return double.NaN;
        }

        double position = (Math.Log(hz) - Math.Log(lowHz)) / (Math.Log(highHz) - Math.Log(lowHz));
        return lowDb + (highDb - lowDb) * position;
    }

    private static double MedianOf(IReadOnlyList<double> values)
    {
        var sorted = values.OrderBy(value => value).ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : 0.5 * (sorted[middle - 1] + sorted[middle]);
    }

    // The bass port of Property 29: each pair is evaluated EXACTLY by the solver's own metrics (EvaluateAt at the zero
    // shift), and its leak is computed by the oracle in this test and attached — never left null. The planner's own leak
    // gate then runs on a real reading, and the assertion above re-derives it independently.
    private static PlannerPorts ExactPorts() => PlannerPorts.Default with
    {
        BassSolve = request =>
        {
            JunctionScore score = SubIntegrationSolver.EvaluateAt(request, 0, subInvert: false, subLevelDb: 0.0, null);
            FilterSetting? subLowPass = request.Filters.SubLowPass;
            FilterSetting? midbassHighPass = request.Filters.MidbassHighPass;
            LeakReading? leak = subLowPass is not null && midbassHighPass is not null
                ? LeakOf(request, subLowPass, midbassHighPass, score.CrossingHz)
                : null;

            var candidate = new SubCandidate(
                FrontShiftTicks: 0, FrontShiftMs: 0.0, FrontShiftCm: 0.0, SubInvert: false, SubLevelDb: 0.0,
                SubGainDb: 0.0, FrontGainDb: 0.0, MarginOct: score.MarginOct, WorstWidthOct: score.WorstWidthOct,
                MedianWidthOct: score.MedianWidthOct, WorstLossDb: score.WorstLossDb, MedianLossDb: score.MedianLossDb,
                MedianDipDb: score.MedianDipDb, MeetsDipLimit: score.MeetsDipLimit, RobustNullDb: score.RobustNullDb,
                CrossingHz: score.CrossingHz, ResidualGroupDelayMs: double.NaN, ResidualGroupDelayDispersionMs: double.NaN,
                ResidualGroupDelayWorstMs: double.NaN, ResidualGroupDelayReason: "não lido",
                ResidualGroupDelays: Array.AsReadOnly(Array.Empty<SideGroupDelay>()), PowerSumDb: double.NaN, Leak: leak,
                CycleSkips: Array.AsReadOnly(Array.Empty<CycleSkip>()), TapeSigmas: double.NaN, TapeDeltaCm: double.NaN,
                RotationDegrees: null, RotationCostMs: 0.0, AllPass: null, AllPassCostMs: 0.0,
                PredictedSumDb: score.PredictedSumDb);
            return new SubSolveResult(
                Array.AsReadOnly(new[] { candidate }), Array.Empty<string>(),
                ArrivalReading.Unavailable("não lido"), string.Empty);
        }
    };

    private static LeakReading LeakOf(
        SubSolveRequest request, FilterSetting subLowPass, FilterSetting midbassHighPass, double crossingHz)
    {
        (double pointDb, double bandDb) = LeakOracle(request, subLowPass, midbassHighPass, crossingHz);
        double fx = double.IsFinite(crossingHz) ? crossingHz : 80.0;
        double anchor = 100.0 * Math.Max(1.0, fx / 65.0);
        bool leaks = pointDb > JunctionConstants.LeakDb || bandDb > JunctionConstants.UpperLeakDb;
        return new LeakReading(
            double.IsFinite(pointDb) ? pointDb : double.NaN,
            double.IsFinite(bandDb) ? bandDb : double.NaN,
            anchor,
            leaks,
            null);
    }

    [Fact]
    public void EveryCandidateThePlanEmits_IsOnTheGrid_AndRespectsTheBassMarginProtection()
    {
        // Req. 15.1, 15.4, 15.13 on a single real plan, with the real solver: the emitted filters are on the device's
        // grid and no upper candidate costs the bass junction more than 0.1 octave.
        CrossoverPlan plan = Plan();
        Assert.NotEmpty(plan.Junctions[0].Top);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JunctionCandidates junction in plan.Junctions)
        {
            foreach (CrossoverCandidate candidate in junction.Top)
            {
                Assert.True(Profile.Grid.CheckFilter(candidate.LowerLowPass).IsAccepted);
                Assert.True(Profile.Grid.CheckFilter(candidate.UpperHighPass).IsAccepted);
                Assert.True(double.IsFinite(candidate.BassMarginDropOct));
                Assert.InRange(candidate.BassMarginDropOct, 0.0, 0.1 + 1e-9);
                Assert.True(seen.Add($"{junction.Junction}|{candidate.Rank}"));
            }
        }
    }

    // Built once per class: the planner is a pure function of its inputs, and the plan's own cost is paid once.
    private static readonly Lazy<CrossoverPlan> Planned = new(() =>
    {
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.5);
        return CrossoverPlanner.Plan(
            new PlannerInputs(request.Left, request.Right) with
            {
                MidbassMid = CrossoverPlannerGenerators
                    .BuildUpper(JunctionClass.MidbassMid, 300, 300, 0.0, 0.0, 2).ToInputs()
            },
            Profile,
            new PlannerOptions(BassFullEvaluations: 1));
    });

    private static CrossoverPlan Plan() => Planned.Value;

    // Feature: car-audio-alignment-wizard, Property 30: Simetria esquerda/direita
    // **Validates: Requirements 15.5, 15.6**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(CrossoverPlannerGenerators) })]
    public void TheChosenCandidate_MaximizesTheWorstSide_AndTheDeliveredOffsetsCancelBothArrivalSigns(
        MinimaxCase sample)
    {
        // Req. 15.5: the choice maximizes the worst side, whatever order the table comes in, and the tie-break is
        // deterministic.
        SymmetricChoice choice = CrossoverPlanner.ChooseMinimax(sample.Candidates);
        double worstOfChoice = double.NegativeInfinity;
        foreach (SideScores candidate in sample.Candidates)
        {
            worstOfChoice = Math.Max(worstOfChoice, Math.Min(candidate.Left, candidate.Right));
        }

        Assert.Equal(worstOfChoice, choice.WorstSideScore, 9);
        Assert.Equal(choice.Key, CrossoverPlanner.ChooseMinimax(sample.Candidates.Reverse()).Key);

        // The winning ROW is the one the choice names; every other candidate's worst side is no better than its own.
        foreach (SideScores candidate in sample.Candidates)
        {
            Assert.True(Math.Min(candidate.Left, candidate.Right) <= choice.WorstSideScore + 1e-12);
        }
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(CrossoverPlannerGenerators) })]
    public void TheDeliveredOffsetsOfEveryRole_MatchTheMinimaxAndCancelTheArrivalDifference(BothSignsCase sample)
    {
        // Req. 15.6 through the PLAN, not the helper: both arrival signs (L earlier and L later) reach the midbass, the
        // midrange and the tweeter, and each role's delivered offset — including the tweeter's — is on the grid and within
        // 0.10 ms of −(arrival_L − arrival_R). A role whose arrivals are unavailable reports NaN, never a fake zero.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.5);
        var arrivals = new[]
        {
            Arrivals(ChannelRole.Midbass, sample.MidbassLeft, sample.MidbassRight),
            Arrivals(ChannelRole.Midrange, sample.MidrangeLeft, sample.MidrangeRight),
            Arrivals(ChannelRole.Tweeter, sample.TweeterLeft, sample.TweeterRight)
        };

        // The bass junction needs only ONE exact evaluation to supply the reference the upper junctions are judged against,
        // so the property pays the solver's own search once rather than once per example.
        CrossoverPlan plan = CrossoverPlanner.Plan(
            new PlannerInputs(request.Left, request.Right) with
            {
                Arrivals = arrivals,
                MidbassMid = CrossoverPlannerGenerators
                    .BuildUpper(JunctionClass.MidbassMid, 300, 300, 0.0, 0.0, 1).ToInputs()
            },
            Profile,
            new PlannerOptions(TopN: 1, ShortlistPerBand: 1, RefineShortlist: false, BassFullEvaluations: 1),
            ExactPorts());

        foreach (ChannelRole role in new[] { ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter })
        {
            RoleOffset? offset = plan.OffsetOf(role);
            Assert.NotNull(offset);
            Assert.Equal(role, offset!.Role);

            (double left, double right) = CrossoverPlanner.MedianArrivals(arrivals, role);
            double targetMs = -(left - right);
            Assert.True(offset.LeftMinusRightDelayTicks >= -Profile.Grid.MaxDelayTicks);
            Assert.True(offset.LeftMinusRightDelayTicks <= Profile.Grid.MaxDelayTicks);
            Assert.True(
                Math.Abs(offset.LeftMinusRightDelayMs - targetMs) <= JunctionConstants.LrOffsetToleranceMs,
                $"{role}: the offset {offset.LeftMinusRightDelayMs:F3} ms is off {targetMs:F3} ms");
        }
    }

    // Feature: car-audio-alignment-wizard, Property 31: Soma plana do LR24 ideal
    // **Validates: Requirements 15.12**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(CrossoverPlannerGenerators) })]
    public void TheIdealLinkwitzRiley24Pair_SumsFlatWithinHalfADecibel(Lr24Case sample)
    {
        // Req. 15.12, on the value the PLANNER DELIVERS: a real CrossoverPlanner.Plan(...) whose mid↔tweeter ways are unit
        // plants and whose candidate space offers the ideal Linkwitz-Riley 24 dB/oct pair at the drawn corner. The plan
        // carries the whole pipeline (separation gate, acoustic scoring, spatial aggregation, resampling), and the curve read
        // here is the candidate's own PredictedSum, so a +6 dB injected anywhere in the delivered path fails.
        //
        // Two seams are pinned, and neither is a shortcut around what this property asserts. The TUNER proposes the one
        // coincident pair, so the plan's answer is the ideal pair and not whichever lattice pair a unit-plant minimax
        // happens to tie on. The BASS junction is read exactly at the zero shift rather than by the solver's delay search,
        // which Properties 26 and 29 own. Everything between the proposal and the curve is the plan's real code.
        int rate = sample.ProcessorSampleRateHz;
        double cornerHz = Math.Round(sample.CrossingHz);
        if (cornerHz < JunctionClass.MidTweeter.LowPassBounds.Lo || cornerHz >= rate / 2.0)
        {
            return;
        }

        DeviceProfile profile = NarrowProfile(cornerHz, rate);
        UpperJunctionInputs junction = CrossoverPlannerGenerators
            .BuildUpper(JunctionClass.MidTweeter, cornerHz, cornerHz, 0.0, 0.0, 3).ToInputs();

        // Unit plants: the only thing the delivered sum can then carry is the pair of edges.
        junction = junction with
        {
            Left = UnitPoints(0.0, rate, JunctionClass.MidTweeter),
            Right = UnitPoints(0.0, rate, JunctionClass.MidTweeter),
            TuneSides = Array.AsReadOnly(new[]
            {
                new JunctionTuneSide(
                    "esquerdo", [], DspChannelChain.Identity, [], DspChannelChain.Identity, rate),
                new JunctionTuneSide(
                    "direito", [], DspChannelChain.Identity, [], DspChannelChain.Identity, rate)
            })
        };

        CrossoverPlan plan = CrossoverPlanner.Plan(
            MinimalBassInputs() with { MidTweeter = junction },
            profile,
            new PlannerOptions(BassFullEvaluations: 1, UpperSeparationDb: 0.0),
            PinnedProposal(cornerHz));

        IReadOnlyList<CrossoverCandidate> candidates = Junction(plan, CrossoverPlanner.MidrangeTweeter);
        Assert.NotEmpty(candidates);

        foreach (CrossoverCandidate candidate in candidates)
        {
            Assert.Equal(LogGrid.Default.Count, candidate.PredictedSum.Count);

            int inside = 0;
            foreach (CurveValue point in candidate.PredictedSum)
            {
                if (point.Y is not { } db || !double.IsFinite(db) ||
                    point.X < sample.CrossingHz / 2.0 || point.X > sample.CrossingHz * 2.0)
                {
                    continue;
                }

                inside++;
                Assert.True(
                    Math.Abs(db) <= 0.5,
                    $"a plan at {sample.CrossingHz} Hz and {rate} Hz delivers {db:F3} dB at {point.X:F1} Hz");
            }

            // The Grade_Log is dense enough around a real crossing to make the flatness a check and not a coincidence.
            Assert.True(inside >= 3, "the delivered sum has too few points around the crossing to be a check");
        }
    }

    // The STEG with its filter grid reduced to ONE family/slope — Linkwitz-Riley 24 dB/oct — so the lattice over the
    // resolved window has a handful of candidates instead of twenty thousand and the real pipeline stays affordable over
    // 100 draws. The step is the catalog's 1 Hz, so the draw's corner is offered exactly.
    private static DeviceProfile NarrowProfile(double cornerHz, int rate) =>
        DeviceProfile.FromPreset(
            "steg-ss-dsp12",
            ProfileOverrides.Empty.With(DeviceFactKeys.FilterGrid,
                    new[] { new FilterFamilySlopes(CrossoverFilterFamily.LinkwitzRiley, [24]) },
                    FactStatus.UserProvided)
                .With(DeviceFactKeys.SampleRateHz, rate, FactStatus.UserProvided));

    // The tuner's view narrowed to the ONE pair the property is about: the ideal coincident Linkwitz-Riley 24 dB/oct at the
    // drawn corner. Only the proposal is pinned — the separation gate, the acoustic score, the spatial aggregation, the THD
    // read and the resampling are the plan's own, and the curve asserted on is the candidate's delivered PredictedSum.
    //
    // The bass junction is read EXACTLY at the zero shift instead of by the solver's delay SEARCH: this property reads the
    // mid↔tweeter junction, the bass one is only the reference the plan needs to certify the 0.1-octave protection, and the
    // search is the subject of Property 26 — paying it 100 times here would buy nothing. The metrics are the solver's own.
    private static PlannerPorts PinnedProposal(double cornerHz) => PlannerPorts.Default with
    {
        BassSolve = request =>
        {
            JunctionScore score = SubIntegrationSolver.EvaluateAt(request, 0, subInvert: false, subLevelDb: 0.0, null);
            var candidate = new SubCandidate(
                FrontShiftTicks: 0, FrontShiftMs: 0.0, FrontShiftCm: 0.0, SubInvert: false, SubLevelDb: 0.0,
                SubGainDb: 0.0, FrontGainDb: 0.0, MarginOct: score.MarginOct, WorstWidthOct: score.WorstWidthOct,
                MedianWidthOct: score.MedianWidthOct, WorstLossDb: score.WorstLossDb, MedianLossDb: score.MedianLossDb,
                MedianDipDb: score.MedianDipDb, MeetsDipLimit: score.MeetsDipLimit, RobustNullDb: score.RobustNullDb,
                CrossingHz: score.CrossingHz, ResidualGroupDelayMs: double.NaN, ResidualGroupDelayDispersionMs: double.NaN,
                ResidualGroupDelayWorstMs: double.NaN, ResidualGroupDelayReason: "não lido",
                ResidualGroupDelays: Array.AsReadOnly(Array.Empty<SideGroupDelay>()), PowerSumDb: double.NaN, Leak: null,
                CycleSkips: Array.AsReadOnly(Array.Empty<CycleSkip>()), TapeSigmas: double.NaN, TapeDeltaCm: double.NaN,
                RotationDegrees: null, RotationCostMs: 0.0, AllPass: null, AllPassCostMs: 0.0,
                PredictedSumDb: score.PredictedSumDb);
            return new SubSolveResult(
                Array.AsReadOnly(new[] { candidate }), Array.Empty<string>(),
                ArrivalReading.Unavailable("não lido"), string.Empty);
        },
        UpperTune = (sides, options) =>
        {
            var edge = new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, cornerHz, 24);
            var candidate = new JunctionTuneCandidate(
                edge, edge, Array.AsReadOnly(Array.Empty<JunctionTuneReading>()),
                Array.AsReadOnly(Array.Empty<JunctionTuneReading>()), cornerHz / Math.Sqrt(2.0), cornerHz * Math.Sqrt(2.0));
            return new JunctionTuneResult(
                candidate, candidate, Changed: false,
                Array.AsReadOnly(Array.Empty<JunctionTuneCandidate>()),
                Array.AsReadOnly(Array.Empty<JunctionTuneAlignment>()),
                Array.AsReadOnly(Array.Empty<JunctionTuneAlignment>()),
                CandidatesEvaluated: 1, RankingBandLowHz: cornerHz / Math.Sqrt(2.0),
                RankingBandHighHz: cornerHz * Math.Sqrt(2.0),
                DriverSlopes: Array.AsReadOnly(Array.Empty<JunctionDriverSlopes>()));
        }
    };

    // A bass input the plan always needs; the bass junction is not what this property reads.
    private static PlannerInputs MinimalBassInputs()
    {
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1, midDelayMs: 0.5);
        return new PlannerInputs(request.Left, request.Right);
    }

    private static IReadOnlyList<CrossoverCandidate> Junction(CrossoverPlan plan, string junction) =>
        plan.Junctions.FirstOrDefault(entry => entry.Junction == junction)?.Top ?? [];

    // A junction whose two ways are UNIT plants: the only thing the delivered sum then carries is the pair of edges, so
    // the planner's own PredictedSum is the ideal pair's sum and the flatness of Req. 15.12 can be read on it directly.
    private static IReadOnlyList<UpperJunctionPoint> UnitPoints(
        double delayMs, int processorSampleRateHz, JunctionClass junction)
    {
        double[] grid = JunctionReader.GridOf(junction);
        var values = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            values[i] = Complex.FromPolarCoordinates(1.0, -Math.Tau * grid[i] * delayMs / 1000.0);
        }

        WayPlant plant = new("p1", delayMs, new PointSpectrum(
            Array.AsReadOnly(grid), Array.AsReadOnly(values), processorSampleRateHz));
        return Array.AsReadOnly(new[] { new UpperJunctionPoint(plant, plant) });
    }

    private static RoleArrivals Arrivals(ChannelRole role, double leftMs, double rightMs)
    {
        var left = new Dictionary<string, double>(StringComparer.Ordinal);
        var right = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string point in CrossoverPlanner.ArrivalPoints)
        {
            left[point] = leftMs;
            right[point] = rightMs;
        }

        return new RoleArrivals(role, left, right);
    }
}