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
        // leak, no substituted candidate — and the upper junctions run the real tuner over the admissible plants.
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

        // The project measures all three front drivers, so the UPPER junctions are present and their candidates are valid:
        // on the device's grid, genuinely separated acoustically and inside the bass protection (Req. 15.4, 15.8, 15.13).
        Assert.Contains(value.Junctions, entry => entry.Junction == CrossoverPlanner.MidbassMidrange);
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
                // The 0.1-octave protection belongs to the midbass↔midrange junction, the one whose midbass low-pass is
                // what can cost the bass junction; the mid↔tweeter candidates carry it as null (Req. 15.4).
                if (junction.Junction == CrossoverPlanner.MidbassMidrange)
                {
                    Assert.NotNull(candidate.BassMarginDropOct);
                    Assert.InRange(candidate.BassMarginDropOct!.Value, 0.0, 0.1 + 1e-9);
                }
            }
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
        Assert.Contains("0,1 oitava", System.Text.Json.JsonSerializer.Serialize(problem.ProblemDetails),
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
        double[] subIr = BandImpulse(3_000, lowPassHz: 80.0, highPassHz: 20.0);
        double[] midbassIr = BandImpulse(3_500, lowPassHz: 1_200.0, highPassHz: 80.0);
        double[] midrangeIr = BandImpulse(3_500, lowPassHz: 6_000.0, highPassHz: 300.0);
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
