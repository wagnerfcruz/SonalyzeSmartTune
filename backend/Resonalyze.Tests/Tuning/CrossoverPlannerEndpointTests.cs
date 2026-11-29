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
    public void TheEndpoint_RefusesAProjectWithoutASubwoofer()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        var result = WizardEndpoints.Crossovers(new CrossoversRequest(), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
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

        // The endpoint's subject is its wiring, not the solver's own search: the planner runs with a bass port that
        // evaluates ONE candidate exactly (SubIntegrationSolver.EvaluateAt, the same metrics the solver reads) instead of
        // searching every delay of the short-listed pairs.
        var result = WizardEndpoints.Crossovers(new CrossoversRequest(TopN: 3), state, CheapBassPorts());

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
    }

    [Fact]
    public void TheEndpoint_ListsAtMostTheRequestedTopN()
    {
        WizardSessionState state = BaselineProject();

        var result = WizardEndpoints.Crossovers(new CrossoversRequest(TopN: 2), state, CheapBassPorts());

        var success = Assert.IsType<JsonHttpResult<CrossoversDto>>(result.Result);
        Assert.All(success.Value!.Junctions, junction => Assert.True(junction.Top.Count <= 2));
    }

    // The real planner with a bass port that returns ONE candidate per pair, evaluated exactly by the solver's own
    // EvaluateAt at the zero shift. Everything else — the lattice, the seeds, the leak filter, the ranking, the display
    // sum — is the production code.
    private static PlannerPorts CheapBassPorts()
    {
        return PlannerPorts.Default with
        {
            BassSolve = request =>
            {
                JunctionScore score = SubIntegrationSolver.EvaluateAt(request, 0, subInvert: false, subLevelDb: 0.0, null);
                var candidate = new SubCandidate(
                    FrontShiftTicks: 0,
                    FrontShiftMs: 0.0,
                    FrontShiftCm: 0.0,
                    SubInvert: false,
                    SubLevelDb: 0.0,
                    SubGainDb: 0.0,
                    FrontGainDb: 0.0,
                    MarginOct: score.MarginOct,
                    WorstWidthOct: score.WorstWidthOct,
                    MedianWidthOct: score.MedianWidthOct,
                    WorstLossDb: score.WorstLossDb,
                    MedianLossDb: score.MedianLossDb,
                    MedianDipDb: score.MedianDipDb,
                    MeetsDipLimit: score.MeetsDipLimit,
                    RobustNullDb: score.RobustNullDb,
                    CrossingHz: score.CrossingHz,
                    ResidualGroupDelayMs: double.NaN,
                    ResidualGroupDelayDispersionMs: double.NaN,
                    ResidualGroupDelayWorstMs: double.NaN,
                    ResidualGroupDelayReason: "não lido neste teste",
                    ResidualGroupDelays: Array.AsReadOnly(Array.Empty<SideGroupDelay>()),
                    PowerSumDb: double.NaN,
                    Leak: null,
                    CycleSkips: Array.AsReadOnly(Array.Empty<CycleSkip>()),
                    TapeSigmas: double.NaN,
                    TapeDeltaCm: double.NaN,
                    RotationDegrees: null,
                    RotationCostMs: 0.0,
                    AllPass: null,
                    AllPassCostMs: 0.0,
                    PredictedSumDb: score.PredictedSumDb);
                return new SubSolveResult(
                    Array.AsReadOnly(new[] { candidate }),
                    Array.Empty<string>(),
                    ArrivalReading.Unavailable("não lido neste teste"),
                    string.Empty);
            }
        };
    }

    private static WizardSessionState BaselineProject()
    {
        // The sub rolls off above 80 Hz and the midbass below 80 Hz, so the pair has a real crossing and the sub does not
        // leak into the midbass's band — a pair of flat impulses would read 0 dB of leak and rightly be refused.
        double[] subIr = BandImpulse(3_000, lowPassHz: 80.0, highPassHz: 20.0);
        double[] midIr = BandImpulse(3_500, lowPassHz: 1_200.0, highPassHz: 80.0);

        var subwoofer = new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0);
        var midbass = new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0);
        var midbassRight = new ChannelSetup("mb-r", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, 95.0);
        var car = new CarSetup(
            Resonalyze.Tuning.ListeningPosition.Driver,
            SteeringSide.Lhd,
            Array.AsReadOnly(new[] { subwoofer, midbass, midbassRight }));

        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-l", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
                new ChannelConfig("mb-r", 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
            }));

        var round = new RoundDocument(RoundId, "v0", Rate, CaptureSource.Native, DateTimeOffset.UtcNow);
        var captures = new List<CaptureDocument>();
        foreach (string point in CaptureProtocol.DriverPoints)
        {
            if (point is "p1" or "p5" or "p9")
            {
                captures.Add(Capture($"sub-{point}", "sub", point, subIr, 3_000));
            }

            captures.Add(Capture($"ml-{point}", "mb-l", point, midIr, 3_500));
            captures.Add(Capture($"mr-{point}", "mb-r", point, midIr, 3_500));
        }

        var document = new ProjectDocument(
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

        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(document);
        return state;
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
