using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The quality endpoints (Req. 10.1, 11.8): <c>POST /api/quality/evaluate</c> runs the gates on a session capture and
/// records the verdict on it; <c>GET /api/quality/protocol</c> reports the protocol for the open project. The handlers are
/// called directly, without a server.
/// </summary>
public sealed class QualityEndpointsTests
{
    private const int SampleRate = 48_000;

    [Fact]
    public void EvaluateRecordsTheVerdictOnTheCapture()
    {
        WizardSessionState state = PrepareProject(out StoredMeasurementRecord capture);

        var result = QualityEndpoints.Evaluate(
            new EvaluateQualityRequest(capture.Id, Role: "Midbass"), state);

        var response = Assert.IsType<JsonHttpResult<QualityVerdictDto>>(result.Result).Value!;
        Assert.Equal(capture.Id, response.CaptureId);
        Assert.Equal("mb-l", response.ChannelId);
        Assert.Equal(DriverBand.Midbass.LowHz, response.BandLowHz);
        Assert.Equal(DriverBand.Midbass.HighHz, response.BandHighHz);
        Assert.Equal(CheckStatus.Passed, response.Verdict.Overall);

        // The verdict is stored with the capture, so the protocol and the engine read it later.
        StoredMeasurementRecord stored = Assert.Single(state.GetSnapshot().Captures);
        Assert.Same(response.Verdict, stored.Quality);
        Assert.Null(stored.QualityWarnings);
    }

    [Fact]
    public void InformationalPolarityCannotApproveACaptureNobodyEvaluated_REGRESSION()
    {
        // Every threshold check of a REW import's capture comes back not evaluated, and the absolute polarity rides along
        // as information marked Passed (Req. 10.12). Recomputing the verdict over the whole list must not promote it: the
        // capture stays not evaluated, whether or not the subsonic check is appended.
        var informational = PolarityCheck.Absolute(PolarityEstimate.Positive);
        Assert.True(informational.Informational);
        Assert.Equal(CheckStatus.Passed, informational.Status);

        var notEvaluated = new QualityCheck(
            QualityGates.CoherenceCode, CheckStatus.NotEvaluated, "sem coerência", null, QualityGates.CoherenceMinimum);
        var checks = new List<QualityCheck> { notEvaluated, informational };

        Assert.Equal(CheckStatus.NotEvaluated, QualityGates.Overall(checks));

        var subsonicUnread = new QualityCheck(
            ForgottenSubsonicDetector.Code, CheckStatus.NotEvaluated, "banda não lida", null,
            ForgottenSubsonicDetector.WarningSlopeDbPerOctave);
        checks.Add(subsonicUnread);
        Assert.Equal(CheckStatus.NotEvaluated, QualityGates.Overall(checks));

        // A real failure still decides, with the informational check present.
        checks.Add(new QualityCheck(QualityGates.LoopbackCode, CheckStatus.Failed, "sem loopback", null, -45.0));
        Assert.Equal(CheckStatus.Failed, QualityGates.Overall(checks));
    }

    [Fact]
    public void OnlyInformationalChecksLeaveTheVerdictNotEvaluated()
    {
        var informational = PolarityCheck.Absolute(PolarityEstimate.Negative);
        Assert.Equal(CheckStatus.NotEvaluated, QualityGates.Overall(new[] { informational }));
        Assert.Equal(CheckStatus.NotEvaluated, QualityGates.Overall(Array.Empty<QualityCheck>()));
    }

    [Fact]
    public void AppendSubsonicUpdatesNotEvaluatedOverallVerdictWhenSubsonicWarns()
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        state.SetCarSetup(new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[]
        {
            new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null)
        })));
        var subsonic = new Resonalyze.Tuning.Profiles.FilterSetting(
            Resonalyze.Dsp.CrossoverFilterFamily.Butterworth, 24, 20.0);
        double[] capture = SubsonicMagnitudeTests.Capture(subsonic);
        var baseVerdict = new QualityVerdict(CheckStatus.NotEvaluated, Array.Empty<QualityCheck>());

        QualityVerdict updated = QualityGateRunner.AppendSubsonic(
            state.GetSnapshot(), baseVerdict, capture, SampleRate, "sub", roundId: null, lowFrequencyHz: 10.0);

        Assert.Equal(CheckStatus.Warning, updated.Overall);
        Assert.Contains(updated.Checks, check =>
            check.Code == ForgottenSubsonicDetector.Code && check.Status == CheckStatus.Warning);
    }

    [Fact]
    public void EvaluateReadsTheDriversBandFromTheRole()
    {
        WizardSessionState state = PrepareProject(out StoredMeasurementRecord capture);

        var result = QualityEndpoints.Evaluate(
            new EvaluateQualityRequest(capture.Id, Role: "Subwoofer"), state);

        var response = Assert.IsType<JsonHttpResult<QualityVerdictDto>>(result.Result).Value!;
        Assert.Equal(DriverBand.Subwoofer.LowHz, response.BandLowHz);
        Assert.Equal(DriverBand.Subwoofer.HighHz, response.BandHighHz);
    }

    [Fact]
    public void EvaluateRefusesAnUnknownCapture()
    {
        WizardSessionState state = PrepareProject(out _);

        var result = QualityEndpoints.Evaluate(new EvaluateQualityRequest("nao-existe"), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);
        Assert.Equal(QualityEndpoints.UnknownCaptureCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public void EvaluateOnAFailingCaptureStoresTheReasonsAsWarnings()
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        session.AddOrUpdate(new StoredMeasurementRecord(
            Id: "no-loop",
            Name: "sem-loopback",
            SampleRate: SampleRate,
            PeakIndex: (int)Math.Round(4.0 * SampleRate / 1000.0),
            ImpulseResponse: Impulse(arrivalMs: 4.0),
            ComplexImpulseResponse: ToComplex(Impulse(arrivalMs: 4.0)),
            Coherence: null,
            HasLoopbackReference: false,
            LowFrequencyHz: 200.0,
            HighFrequencyHz: 800.0,
            CreatedAtUtc: DateTime.UtcNow,
            MicPeakDbfs: -18.0,
            ChannelId: "mb-l",
            PointId: "p5",
            RoundId: "r1"));

        var result = QualityEndpoints.Evaluate(new EvaluateQualityRequest("no-loop", Role: "Midbass"), state);

        var response = Assert.IsType<JsonHttpResult<QualityVerdictDto>>(result.Result).Value!;
        Assert.Equal(CheckStatus.Failed, response.Verdict.Overall);
        Assert.Contains(response.Verdict.Checks, check =>
            check.Code == QualityGates.LoopbackCode && check.Status == CheckStatus.Failed);
    }

    [Fact]
    public void ProtocolReportsTheMissingPointsAndBlocksTheSolution()
    {
        WizardSessionState state = PrepareProject(out _);

        JsonHttpResult<ProtocolDto> result = QualityEndpoints.GetProtocol(state);
        ProtocolDto protocol = result.Value!;

        Assert.True(protocol.Blocked);
        Assert.Single(protocol.Channels);
        Assert.Equal("mb-l", protocol.Channels[0].ChannelId);
        Assert.Equal(CaptureProtocol.DriverPoints, protocol.Channels[0].RequiredPoints);
        Assert.Contains("mb-l/p1", protocol.MissingPoints);
        Assert.False(protocol.PassengerPointsOffered);
        Assert.Equal(CaptureProtocol.SubwooferSweepStartHz, protocol.SubwooferSweepStartHz);
        Assert.Equal(9, protocol.RequiredCount);
    }

    [Fact]
    public void ProtocolOffersPassengerPointsWithBoth()
    {
        WizardSessionState state = PrepareProject(out _);
        state.SetListeningPosition(ListeningPosition.Both);

        ProtocolDto protocol = QualityEndpoints.GetProtocol(state).Value!;

        Assert.True(protocol.PassengerPointsOffered);
        Assert.Contains("pa1", CaptureProtocol.OfferedPassengerPoints(ListeningPosition.Both));
        Assert.DoesNotContain("pa1", protocol.MissingPoints);
    }

    [Fact]
    public void ProtocolRequiresTheSubwooferConfirmationWithoutADeclaredHighPass()
    {
        WizardSessionState state = PrepareProject(out _);

        // The project's only channel is a midbass, so there is nothing to confirm.
        Assert.False(QualityEndpoints.GetProtocol(state).Value!.SubwooferConfirmationRequired);

        var sub = new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[]
        {
            new ChannelSetup("sub", "Subwoofer", 7, ChannelRole.Subwoofer, ChannelSide.Mono, null)
        }));
        state.SetCarSetup(sub);
        Assert.True(QualityEndpoints.GetProtocol(state).Value!.SubwooferConfirmationRequired);

        state.AppendConfigVersion(new ConfigVersion("v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, null, null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0.0, false, 0.0,
                    new Resonalyze.Tuning.Profiles.FilterSetting(Resonalyze.Dsp.CrossoverFilterFamily.Butterworth, 24, 20.0),
                    null, null, null, FiltersDeclared: true)
            })));
        Assert.False(QualityEndpoints.GetProtocol(state).Value!.SubwooferConfirmationRequired);
    }

    private static WizardSessionState PrepareProject(out StoredMeasurementRecord capture)
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        state.SetCarSetup(new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[]
        {
            new ChannelSetup("mb-l", "Midbass L", 3, ChannelRole.Midbass, ChannelSide.Left, null)
        })));
        state.AppendConfigVersion(new ConfigVersion("v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, null, null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("mb-l", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true)
            })));
        state.AddRound(new RoundDocument("r1", "v0", SampleRate, CaptureSource.Native, DateTimeOffset.UtcNow));

        double[] impulse = Impulse(arrivalMs: 4.0);
        capture = new StoredMeasurementRecord(
            Id: "cap-1",
            Name: "Midbass L (p5)",
            SampleRate: SampleRate,
            PeakIndex: (int)Math.Round(4.0 * SampleRate / 1000.0),
            ImpulseResponse: impulse,
            ComplexImpulseResponse: ToComplex(impulse),
            Coherence: null,
            HasLoopbackReference: true,
            LowFrequencyHz: 200.0,
            HighFrequencyHz: 800.0,
            CreatedAtUtc: DateTime.UtcNow,
            SuggestedRole: "Midbass",
            SuggestedSide: "Left",
            MicPeakDbfs: -18.0,
            LoopbackPeakDbfs: -12.0,
            ClippingDetected: false,
            ChannelId: "mb-l",
            PointId: "p5",
            RoundId: "r1");
        session.AddOrUpdate(capture);
        return state;
    }

    private static System.Numerics.Complex[] ToComplex(double[] impulse) =>
        impulse.Select(sample => new System.Numerics.Complex(sample, 0.0)).ToArray();

    /// <summary>A short impulse at the given arrival: enough for the ratio and the coherence-free gate to read.</summary>
    internal static double[] Impulse(double arrivalMs)
    {
        const int length = 4_096;
        var impulse = new double[length];
        int index = (int)Math.Round(arrivalMs * SampleRate / 1000.0) % length;
        impulse[index] = 1.0;
        return impulse;
    }
}
