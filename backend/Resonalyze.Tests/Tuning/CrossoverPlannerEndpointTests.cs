using System.Numerics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The <c>POST /api/wizard/crossovers</c> endpoint through the production path (Req. 15.11, 15.2): a project with the
/// subwoofer and both midbasses yields the bass junction first and a top-3, and a project without the mandatory captures is
/// refused with a reason that names what is missing.
/// </summary>
public sealed class CrossoverPlannerEndpointTests
{
    private const int Rate = SyntheticJunction.ProcessorRate;
    private const string RoundId = "r1";

    [Fact]
    public void TheEndpoint_RefusesAProjectWithoutASubwoofer_EvenWhenEveryOtherChannelIsMeasured()
    {
        // The round is otherwise complete and valid — both midbasses at every mandatory point, a real crossing — so the
        // 400 can only come from the missing subwoofer, not from a round that failed some other gate first.
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project(includeSubwoofer: false));

        var result = WizardEndpoints.Crossovers(new CrossoversRequest(), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Contains("subwoofer", System.Text.Json.JsonSerializer.Serialize(problem.ProblemDetails),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheEndpoint_ReportsAMissingRound()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetCarSetup(new CarSetup(
            Resonalyze.Tuning.ListeningPosition.Driver,
            SteeringSide.Lhd,
            Array.AsReadOnly(new[]
            {
                new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, null),
                new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, null),
                new ChannelSetup("mb-r", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, null)
            })));

        var result = WizardEndpoints.Crossovers(new CrossoversRequest(), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Contains("rodada", System.Text.Json.JsonSerializer.Serialize(problem.ProblemDetails),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheEndpoint_DeliversTheBassJunctionFirst_WithUpToThreeCandidates()
    {
        // A project with the subwoofer and both midbasses at the mandatory points: the endpoint resolves the bass junction
        // first (Req. 15.2) and delivers the top candidates with the predicted sum on the display grid (Req. 15.11).
        WizardSessionState state = BaselineProject();

        // The endpoint's subject is its wiring: the bass junction is ONE full solver run on the real engines — no fabricated
        // leak, no substituted candidate.
        var result = WizardEndpoints.Crossovers(new CrossoversRequest(TopN: 3, BassPairs: 1), state);

        var success = Assert.IsType<JsonHttpResult<CrossoversDto>>(result.Result);
        CrossoversDto value = success.Value!;
        Assert.NotEmpty(value.Junctions);
        Assert.Equal(CrossoverPlanner.SubMidbass, value.Junctions[0].Junction);
        Assert.InRange(value.Junctions[0].Top.Count, 1, 3);

        CrossoverCandidateDto best = value.Junctions[0].Top[0];
        Assert.Equal(CrossoverPlanner.SubMidbass, best.Junction);
        Assert.Equal(1, best.Rank);
        Assert.NotEmpty(best.PredictedSum);
        Assert.True(best.LowerLowPass.FrequencyHz > 0.0);
        Assert.True(best.UpperHighPass.FrequencyHz > 0.0);

        // Every delivered candidate, wherever it comes from, sits on the device's grid (Req. 15.13).
        foreach (JunctionCandidatesDto junction in value.Junctions)
        {
            foreach (CrossoverCandidateDto candidate in junction.Top)
            {
                Assert.True(SyntheticJunction.Profile.Grid.CheckFilter(
                    new FilterSetting(
                        Enum.Parse<CrossoverFilterFamily>(candidate.LowerLowPass.Family),
                        candidate.LowerLowPass.SlopeDbPerOctave,
                        candidate.LowerLowPass.FrequencyHz)).IsAccepted);
                Assert.True(SyntheticJunction.Profile.Grid.CheckFilter(
                    new FilterSetting(
                        Enum.Parse<CrossoverFilterFamily>(candidate.UpperHighPass.Family),
                        candidate.UpperHighPass.SlopeDbPerOctave,
                        candidate.UpperHighPass.FrequencyHz)).IsAccepted);
            }
        }
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(null, null, 1400)]
    [InlineData(60, 90, null)]
    public void EndpointPublishesTheEvaluatedHighPassAndChangesOnlyTheLowPass(
        int? leftHz, int? rightHz, int? leftLowPassHz)
    {
        static FilterSetting? Edge(int? hz) =>
            hz.HasValue ? new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, hz.Value) : null;

        ProjectDocument project = Project(includeSubwoofer: true);
        ConfigVersion baseline = project.ConfigVersions.Single();
        var version = baseline with
        {
            Channels = baseline.Channels.Select(channel => channel.ChannelId switch
            {
                "mb-l" => channel with { HighPass = Edge(leftHz), LowPass = Edge(leftLowPassHz) },
                "mb-r" => channel with { HighPass = Edge(rightHz) },
                _ => channel
            }).ToArray()
        };
        SubSolveRequest? reference = null;
        var rereads = new List<SubSolveRequest>();
        var ports = PlannerPorts.Default with
        {
            BassSolve = request =>
            {
                reference = request;
                return SubIntegrationSolver.Solve(request);
            },
            BassEvaluate = (request, ticks, invert, level, rotation) =>
            {
                rereads.Add(request);
                return SubIntegrationSolver.EvaluateAt(request, ticks, invert, level, rotation);
            }
        };
        var state = State(project with { ConfigVersions = [version] });
        var response = WizardEndpoints.Crossovers(new CrossoversRequest(TopN: 1, BassPairs: 1), state, ports);
        var dto = Assert.IsType<JsonHttpResult<CrossoversDto>>(response.Result).Value!;
        var published = Assert.Single(dto.Junctions[0].Top).UpperHighPass;
        var hp = new FilterSetting(Enum.Parse<CrossoverFilterFamily>(published.Family),
            published.SlopeDbPerOctave, published.FrequencyHz);
        Assert.NotNull(reference);
        Assert.Equal(hp, reference.Filters.MidbassHighPass);
        Assert.Equal(new MidbassFilters(hp, Edge(leftLowPassHz)), reference.Left.Filters);
        Assert.Equal(new MidbassFilters(hp, null), reference.Right.Filters);
        Assert.NotEmpty(rereads);
        foreach (var request in rereads)
        {
            var lp = Assert.IsType<FilterSetting>(request.Filters.MidbassLowPass);
            Assert.Equal(reference.Filters with { MidbassLowPass = lp }, request.Filters);
            Assert.Equal(reference.Left with { Filters = reference.Left.Filters! with { LowPass = lp } }, request.Left);
            Assert.Equal(reference.Right with { Filters = reference.Right.Filters! with { LowPass = lp } }, request.Right);
        }
    }

    [Fact]
    public void TheCrossoverRouteEnforcesTheFsTheCarDeclares()
    {
        ProjectDocument project = Project(includeSubwoofer: true);
        var state = State(project with
        {
            Car = project.Car with
            {
                Channels = project.Car.Channels
                    .Select(c => c.Role == ChannelRole.Midbass ? c with { FsHz = 50.0 } : c).ToArray()
            }
        });
        var highPasses = new List<FilterSetting>();
        var ports = PlannerPorts.Default with
        {
            BassSolve = request =>
            {
                highPasses.Add(request.Filters.MidbassHighPass!);
                return new SubSolveResult([], [], null!, string.Empty);
            }
        };

        WizardEndpoints.Crossovers(new CrossoversRequest(TopN: 1, BassPairs: 10_000), state, ports);

        // 24 dB/oct may not start below twice the resonance: 100 Hz for this driver.
        Assert.NotEmpty(highPasses);
        Assert.DoesNotContain(highPasses, hp => hp.SlopeDbPerOctave == 24 && hp.FrequencyHz < 100.0);
    }

    [Theory]
    [InlineData(20.04, 2000)]
    [InlineData(21.00, null)]
    public void OffsetFeasibilityIsSharedByThePlanAndHttpResponse(double rightArrival, int? expectedTicks)
    {
        var role = new RoleArrivals(ChannelRole.Midbass,
            new Dictionary<string, double> { ["p5"] = 0 },
            new Dictionary<string, double> { ["p5"] = rightArrival });
        var basis = SyntheticJunction.Request(subLpHz: 80, midHpHz: 80, pointsPerSide: 1);
        var plan = CrossoverPlanner.Plan(new PlannerInputs(basis.Left, basis.Right, Arrivals: [role]),
            SyntheticJunction.Profile, new PlannerOptions(TopN: 1, BassFullEvaluations: 1));
        var response = WizardEndpoints.ToCrossoversDto(plan);
        var candidate = Assert.Single(plan.Junctions[0].Top);
        var dto = Assert.Single(response.Junctions[0].Top);
        double? expectedMs = expectedTicks.HasValue ? 20.0 : null;
        Assert.Equal(expectedTicks, candidate.LeftMinusRightDelayTicks);
        Assert.Equal(expectedMs, candidate.LeftMinusRightDelayMs);
        Assert.Equal(expectedTicks, dto.LeftMinusRightDelayTicks);
        Assert.Equal(expectedMs, dto.LeftMinusRightDelayMs);
        Assert.Equal(expectedTicks, plan.OffsetOf(ChannelRole.Midbass)?.LeftMinusRightDelayTicks);
        Assert.Equal(expectedTicks, response.Offsets.SingleOrDefault()?.LeftMinusRightDelayTicks);
        Assert.Equal(!expectedTicks.HasValue, response.Warnings.Any(w => w.Code == CrossoverPlanner.OffsetInfeasibleCode));
    }

    [Fact]
    public void TheEndpoint_NamesTheRefusedMidbassMidJunction_InsteadOfOmittingItInSilence()
    {
        // Req. 15.2, 15.8: a refused junction is a 200 with a typed warning, never a silent omission. The refusal here is
        // plain arithmetic: a device with only 12 dB/oct filters cannot put the ways 24 dB apart one octave out. Even the
        // widest pair the junction allows (150/600 Hz) leaves about 19 dB at 600 Hz.
        WizardSessionState state = State(Project(includeSubwoofer: true) with
        {
            Profile = ProjectMapper.ToProfileState(DeviceProfile.FromPreset(
                "steg-ss-dsp12",
                ProfileOverrides.Empty
                    .With(DeviceFactKeys.FilterGrid,
                        new[] { new FilterFamilySlopes(CrossoverFilterFamily.LinkwitzRiley, [12]) },
                        FactStatus.UserProvided)
                    .With(DeviceFactKeys.MaxDelayMs, 0.1, FactStatus.UserProvided)))
        });

        var result = WizardEndpoints.Crossovers(new CrossoversRequest(TopN: 3, BassPairs: 1), state);

        var success = Assert.IsType<JsonHttpResult<CrossoversDto>>(result.Result);
        CrossoversDto value = success.Value!;

        // The bass junction itself still resolves: only the UPPER junction is refused.
        Assert.Contains(value.Junctions, entry => entry.Junction == CrossoverPlanner.SubMidbass);

        // The midbass↔midrange junction contributes no candidates, and the caller is TOLD so: the plan omits the junction
        // from its list and raises NO_CANDIDATES for it in the warnings, which is the contract's way of refusing a junction
        // whose every candidate failed a rule (Req. 15.4, 15.2). A silent 200 would be the one unacceptable answer.
        Assert.DoesNotContain(value.Junctions, entry =>
            entry.Junction == CrossoverPlanner.MidbassMidrange && entry.Top.Count > 0);
        Assert.Contains(value.Warnings, warning =>
            warning.Code == CrossoverPlanner.NoCandidatesCode && warning.Junction == CrossoverPlanner.MidbassMidrange);
    }

    [Fact]
    public void TheLeakGate_RefusesACandidateThatWouldLeak_AndAcceptsTheCleanOne()
    {
        // Req. 15.7, the NEGATIVE side of the leak rule: a sub low-pass that reaches above 100·s Hz and an octave-wide band
        // of energy over the midbass, the candidate must be excluded from the plan's bass junction. The oracle reads the
        // squares independently (interpolated at exactly 100·s, worst bin over [125·s, 200·s]), so the plan's gate is
        // checked against a number it did not produce. A plan that emitted the leaking pair fails this test; one that
        // emits the clean pair passes.
        var request = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 1);
        var cleanLowPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0);
        var leakingLowPass = new FilterSetting(CrossoverFilterFamily.Butterworth, 6, 200.0);
        var midbassHighPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0);

        (double cleanPoint, double cleanBand) =
            LeakOfRequest(request, cleanLowPass, midbassHighPass);
        (double leakingPoint, double leakingBand) =
            LeakOfRequest(request, leakingLowPass, midbassHighPass);

        Assert.True(cleanPoint <= JunctionConstants.LeakDb, $"the clean pair reads {cleanPoint:F1} dB at 100·s Hz");
        Assert.True(cleanBand <= JunctionConstants.UpperLeakDb, $"the clean pair reads {cleanBand:F1} dB over the band");
        Assert.True(
            leakingPoint > JunctionConstants.LeakDb || leakingBand > JunctionConstants.UpperLeakDb,
            $"a 6 dB/oct low-pass at 200 Hz must not read clean: {leakingPoint:F1} dB at 100·s Hz, {leakingBand:F1} dB over the band");

        // And the route's own plan must not deliver that leaking edge: every bass candidate it emits is clean by the same
        // independent reading (Req. 15.7).
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project(includeSubwoofer: true));
        var result = WizardEndpoints.Crossovers(new CrossoversRequest(TopN: 3, BassPairs: 1), state);
        var success = Assert.IsType<JsonHttpResult<CrossoversDto>>(result.Result);
        JunctionCandidatesDto bass = success.Value!.Junctions[0];
        foreach (CrossoverCandidateDto candidate in bass.Top)
        {
            var lowPass = new FilterSetting(
                Enum.Parse<CrossoverFilterFamily>(candidate.LowerLowPass.Family),
                candidate.LowerLowPass.SlopeDbPerOctave,
                candidate.LowerLowPass.FrequencyHz);
            var highPass = new FilterSetting(
                Enum.Parse<CrossoverFilterFamily>(candidate.UpperHighPass.Family),
                candidate.UpperHighPass.SlopeDbPerOctave,
                candidate.UpperHighPass.FrequencyHz);
            (double pointDb, double bandDb) = LeakOfRequest(request, lowPass, highPass, candidate.CrossingHz);
            Assert.True(
                pointDb <= JunctionConstants.LeakDb + 1e-6,
                $"the delivered pair leaks {pointDb:F1} dB at 100·s Hz");
            Assert.True(
                bandDb <= JunctionConstants.UpperLeakDb + 1e-6,
                $"the delivered pair reaches {bandDb:F1} dB into [125·s, 200·s] Hz");
        }
    }

    // The independent leak reading of one pair: the sub's level over the midbass's at exactly 100·s Hz (linear in dB over
    // log f) and the worst bin over [125·s, 200·s], with s = max(1, fx/65) and the worst side deciding (Req. 15.7).
    private static (double PointDb, double BandDb) LeakOfRequest(
        SubSolveRequest request, FilterSetting subLowPass, FilterSetting midbassHighPass, double crossingHz = 80.0)
    {
        double scale = Math.Max(1.0, crossingHz / JunctionConstants.LeakAnchorHz);
        double pointHz = JunctionConstants.LeakPointMultiple * scale;
        double bandLow = JunctionConstants.LeakBandLowMultiple * scale;
        double bandHigh = JunctionConstants.LeakBandHighMultiple * scale;

        var subChain = new ChannelChain(LowPass: subLowPass);
        var midChain = new ChannelChain(HighPass: midbassHighPass);
        double worstPoint = double.NegativeInfinity;
        double worstBand = double.NegativeInfinity;
        foreach (JunctionSide side in new[] { request.Left, request.Right })
        {
            var pointValues = new List<double>();
            var bandValues = new List<double>();
            foreach (JunctionPoint point in side.Points)
            {
                PointSpectrum sub = ChainSimulator.Simulate(point.Sub.Spectrum, subChain, Rate);
                PointSpectrum mid = ChainSimulator.Simulate(point.Midbass.Spectrum, midChain, Rate);
                var differences = new double[sub.Count];
                for (int i = 0; i < sub.Count && i < mid.Count; i++)
                {
                    differences[i] = sub[i].MagnitudeDb - mid[i].MagnitudeDb;
                }

                pointValues.Add(InterpolateLog(sub.FrequenciesHz, differences, pointHz));
                double atBand = double.NegativeInfinity;
                for (int i = 0; i < sub.Count; i++)
                {
                    if (sub.FrequenciesHz[i] >= bandLow && sub.FrequenciesHz[i] <= bandHigh &&
                        double.IsFinite(differences[i]))
                    {
                        atBand = Math.Max(atBand, differences[i]);
                    }
                }

                if (double.IsFinite(atBand))
                {
                    bandValues.Add(atBand);
                }
            }

            if (pointValues.Exists(double.IsFinite))
            {
                worstPoint = Math.Max(worstPoint, Median(pointValues.Where(double.IsFinite).ToList()));
            }

            if (bandValues.Count > 0)
            {
                worstBand = Math.Max(worstBand, Median(bandValues));
            }
        }

        return (worstPoint, worstBand);

        static double InterpolateLog(IReadOnlyList<double> frequencies, double[] values, double hz)
        {
            int upper = 0;
            while (upper < frequencies.Count - 1 && frequencies[upper] < hz)
            {
                upper++;
            }

            if (upper == 0 || !double.IsFinite(values[upper - 1]) || !double.IsFinite(values[upper]))
            {
                return double.NaN;
            }

            double lowHz = frequencies[upper - 1];
            double highHz = frequencies[upper];
            double position = (Math.Log(hz) - Math.Log(lowHz)) / (Math.Log(highHz) - Math.Log(lowHz));
            return values[upper - 1] + (values[upper] - values[upper - 1]) * position;
        }

        static double Median(List<double> values)
        {
            values.Sort();
            int middle = values.Count / 2;
            return values.Count % 2 == 1 ? values[middle] : 0.5 * (values[middle - 1] + values[middle]);
        }
    }

    [Fact]
    public void TheEndpoint_RefusesAZeroBassBudget_InsteadOfCertifyingNothing()
    {
        // Req. 15.4: a plan that never evaluated the bass junction cannot certify the 0.1-octave protection, so the route
        // refuses the request instead of returning a 200 whose BassMarginDropOct means nothing.
        var result = WizardEndpoints.Crossovers(new CrossoversRequest(BassPairs: 0), BaselineProject());

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Contains("margem do grave", System.Text.Json.JsonSerializer.Serialize(problem.ProblemDetails),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheEndpoint_ListsAtMostTheRequestedTopN_AndReportsEveryRoleOffset()
    {
        // One real run covers both: no junction may exceed the requested TopN, and every front role the round measured
        // carries an offset — the tweeter's included — on the device's delay grid (Req. 15.6, 15.11).
        WizardSessionState state = BaselineProject();

        var result = WizardEndpoints.Crossovers(new CrossoversRequest(TopN: 2, BassPairs: 1), state);

        var success = Assert.IsType<JsonHttpResult<CrossoversDto>>(result.Result);
        CrossoversDto value = success.Value!;
        Assert.All(value.Junctions, junction => Assert.True(junction.Top.Count <= 2));

        Assert.Equal(
            new[] { "Midbass", "Midrange", "Tweeter" },
            value.Offsets.Select(offset => offset.Role).ToArray());
        foreach (RoleOffsetDto offset in value.Offsets)
        {
            Assert.InRange(
                offset.LeftMinusRightDelayTicks,
                -SyntheticJunction.Profile.Grid.MaxDelayTicks,
                SyntheticJunction.Profile.Grid.MaxDelayTicks);
        }
    }

    [Fact]
    public void TheTweeterJunctionWindow_IsNotCutAtSixHundredThirtyHertz_AndIsNotEmpty()
    {
        // Req. 15.1: the auto-setup's window for the mid↔tweeter junction reads BOTH ways' magnitudes on the JUNCTION's own
        // grid. Reading the tweeter through the bass class cut it at 630 Hz, which left the window resolution nothing above
        // 1 kHz and produced an empty or inverted window — and the junction then fell back to the class's own bounds by
        // accident, not by decision. The spatial magnitudes of a real mid↔tweeter junction must therefore reach 20 kHz, and
        // the resolution must return a window that still contains a usable handover.
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project(includeSubwoofer: true));

        var result = WizardEndpoints.Crossovers(new CrossoversRequest(TopN: 1, BassPairs: 1), state);
        var success = Assert.IsType<JsonHttpResult<CrossoversDto>>(result.Result);
        CrossoversDto value = success.Value!;

        // With the front re-timed for the midbass low-pass (Req. 15.4) the midbass↔midrange junction resolves on this fixture,
        // so the chain below the tweeter is known and the mid↔tweeter junction must be published, inside its own class.
        JunctionCandidatesDto tweeter = Assert.Single(
            value.Junctions, entry => entry.Junction == CrossoverPlanner.MidrangeTweeter);
        Assert.True(Assert.Single(tweeter.Top).CrossingHz > 640.0);
        Assert.DoesNotContain(value.Warnings, warning =>
            warning.Code == CrossoverPlanner.ChainDependencyCode);

        // The mechanism, read directly: a tweeter's spectrum on the mid↔tweeter grid still carries 20 kHz, while the same
        // impulse read through the bass class stops at 630 Hz — which is why the auto-setup's window found nothing to work
        // with. Both windows are then resolved from those two curves, and only the junction's own class yields one.
        double[] tweeterIr = BandImpulse(3_500, lowPassHz: 20_000.0, highPassHz: 2_500.0);
        var impulse = new Complex[tweeterIr.Length];
        for (int i = 0; i < tweeterIr.Length; i++)
        {
            impulse[i] = new Complex(tweeterIr[i], 0.0);
        }

        PointSpectrum throughBass = JunctionReader.ReadRaw(impulse, Rate, JunctionClass.Bass);
        PointSpectrum throughJunction = JunctionReader.ReadRaw(impulse, Rate, JunctionClass.MidTweeter);
        // The bass class's grid stops at 630 Hz (its last bin lands on the next 1/96-octave step, ~631 Hz).
        Assert.True(throughBass.FrequenciesHz[^1] <= 640.0);
        Assert.True(throughJunction.FrequenciesHz[^1] >= 19_000.0);

        // The auto-setup reads each way's own band from the curve it is handed: the tweeter through the bass class ends at
        // 630 Hz, i.e. below the handover the junction is looking for, while the same tweeter on the junction's grid keeps
        // its band up to 20 kHz.
        DriverBandEstimate trumpedByBass = CrossoverAutoSetup.EstimateBand(CurveOf(throughBass));
        DriverBandEstimate onJunctionGrid = CrossoverAutoSetup.EstimateBand(CurveOf(throughJunction));
        Assert.True(
            trumpedByBass.HighHz <= 640.0,
            $"a tweeter read through the bass class keeps a band up to {trumpedByBass.HighHz:F0} Hz");
        Assert.True(
            onJunctionGrid.HighHz >= 10_000.0,
            $"on the junction's own grid the tweeter's band reaches {onJunctionGrid.HighHz:F0} Hz");

        var setup = CrossoverCandidateSpace.AutoSetupOptions(SyntheticJunction.Profile, Rate);
        JunctionWindowResolution junctionWindow = CrossoverAutoSetup.ResolveJunctionWindow(
            [
                new AutoSetupSource(CurveOf(throughJunction), DriverType.Midrange),
                new AutoSetupSource(CurveOf(throughJunction), DriverType.Tweeter)
            ],
            0,
            setup);
        Assert.True(junctionWindow.HighHz > junctionWindow.LowHz, "the junction's own class must give a non-empty window");
    }

    // One spectrum as the auto-setup's own curve: its frequencies and magnitudes.
    private static IReadOnlyList<SignalPoint> CurveOf(PointSpectrum spectrum)
    {
        var points = new SignalPoint[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            points[i] = new SignalPoint(spectrum.FrequenciesHz[i], spectrum[i].MagnitudeDb);
        }

        return Array.AsReadOnly(points);
    }

    // A fully measured project: the sub (unless suppressed), both midbasses at every mandatory point, and — so the upper
    // junctions are built too — both midranges and both tweeters. Each way is a real band-limited impulse, so the pairs
    // have real crossings and the sub does not leak into the midbass's band.
    private static WizardSessionState BaselineProject() => State(Project(includeSubwoofer: true));

    private static WizardSessionState State(ProjectDocument document)
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(document);
        return state;
    }

    private static ProjectDocument Project(bool includeSubwoofer, bool everyPoint = true)
    {
        return ProjectWithBands(
            includeSubwoofer,
            everyPoint,
            subLowHz: 20.0,
            subHighHz: 80.0,
            midbassLowHz: 80.0,
            midbassHighHz: 1_200.0,
            midrangeLowHz: 300.0,
            midrangeHighHz: 6_000.0);
    }

    private static ProjectDocument ProjectWithBands(
        bool includeSubwoofer,
        bool everyPoint,
        double subLowHz,
        double subHighHz,
        double midbassLowHz,
        double midbassHighHz,
        double midrangeLowHz,
        double midrangeHighHz)
    {
        double[] subIr = BandImpulse(3_000, lowPassHz: subHighHz, highPassHz: subLowHz);
        double[] midbassIr = BandImpulse(3_500, lowPassHz: midbassHighHz, highPassHz: midbassLowHz);
        double[] midrangeIr = BandImpulse(3_500, lowPassHz: midrangeHighHz, highPassHz: midrangeLowHz);
        double[] tweeterIr = BandImpulse(3_500, lowPassHz: 20_000.0, highPassHz: 2_500.0);

        var channels = new List<ChannelSetup>
        {
            new("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0),
            new("mb-r", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, 95.0),
            new("mid-l", "Midrange L", 5, ChannelRole.Midrange, ChannelSide.Left, 95.0),
            new("mid-r", "Midrange R", 6, ChannelRole.Midrange, ChannelSide.Right, 95.0),
            new("tw-l", "Tweeter L", 7, ChannelRole.Tweeter, ChannelSide.Left, 95.0),
            new("tw-r", "Tweeter R", 8, ChannelRole.Tweeter, ChannelSide.Right, 95.0)
        };

        var configs = new List<ChannelConfig>
        {
            new("mb-l", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mb-r", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mid-l", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("mid-r", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("tw-l", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new("tw-r", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };

        if (includeSubwoofer)
        {
            channels.Insert(0, new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0));
            configs.Insert(0, new ChannelConfig("sub", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty));
        }

        var car = new CarSetup(
            Resonalyze.Tuning.ListeningPosition.Driver,
            SteeringSide.Lhd,
            Array.AsReadOnly(channels.ToArray()));

        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null,
            Array.AsReadOnly(configs.ToArray()));

        var round = new RoundDocument(RoundId, "v0", Rate, CaptureSource.Native, DateTimeOffset.UtcNow);
        var captures = new List<CaptureDocument>();

        foreach (string point in CaptureProtocol.DriverPoints)
        {
            // The subwoofer keeps its protocol minimum of three points and the midbasses keep all nine, because the
            // junction's mandatory gate requires them. The upper drivers, whose points the protocol never requires, read
            // p1/p5/p9 in a full round and p5 alone in the small one — the three shared points a junction needs, and the
            // smallest set that keeps the real solver's search from dominating the test.
            if (includeSubwoofer && point is "p1" or "p5" or "p9")
            {
                captures.Add(Capture($"sub-{point}", "sub", point, subIr, 3_000));
            }

            captures.Add(Capture($"ml-{point}", "mb-l", point, midbassIr, 3_500));
            captures.Add(Capture($"mr-{point}", "mb-r", point, midbassIr, 3_500));

            if (everyPoint ? point is "p1" or "p5" or "p9" : point is "p5")
            {
                captures.Add(Capture($"il-{point}", "mid-l", point, midrangeIr, 3_500));
                captures.Add(Capture($"ir-{point}", "mid-r", point, midrangeIr, 3_500));
                captures.Add(Capture($"tl-{point}", "tw-l", point, tweeterIr, 3_500));
                captures.Add(Capture($"tr-{point}", "tw-r", point, tweeterIr, 3_500));
            }
        }

        return new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "crossovers-endpoint",
            Name: "Crossovers do endpoint",
            CreatedUtc: DateTimeOffset.UtcNow,
            UpdatedUtc: DateTimeOffset.UtcNow,
            Car: car,
            Profile: ProjectMapper.ToProfileState(SyntheticJunction.Profile),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[] { version }),
            Rounds: Array.AsReadOnly(new[] { round }),
            Captures: Array.AsReadOnly(captures.ToArray()),
            Variants: Array.Empty<VariantDocument>());
    }

    private static CaptureDocument Capture(string id, string channelId, string pointId, double[] impulse, int peakIndex) =>
        new(
            Id: id,
            ChannelId: channelId,
            PointId: pointId,
            RoundId: RoundId,
            Kind: CaptureKind.Acoustic,
            Sum: null,
            SampleRateHz: Rate,
            PeakIndex: peakIndex,
            ImpulseFloat32Base64: Float32Base64.Encode(impulse),
            CoherenceFloat32Base64: null,
            HasLoopbackReference: true,
            IsMinimumPhase: false,
            CalibrationApplied: false,
            LowFrequencyHz: 20.0,
            HighFrequencyHz: 20_000.0,
            Source: CaptureSource.Native,
            MicPeakDbfs: null,
            LoopbackPeakDbfs: null,
            Clipping: null,
            Quality: null,
            Distortion: null,
            CreatedUtc: DateTimeOffset.UtcNow);

    // A band-limited impulse at the profile's own processor rate: the response is the two Butterworth edges and the
    // arrival is a linear phase, so the capture is a real, causal-looking IR at the given peak sample.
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
