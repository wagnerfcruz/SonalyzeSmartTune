using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Diagnosis;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Synthetic;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtask 14.3 (Req. 19): the <c>POST /api/wizard/diagnose-trunk-bass</c> route — its boundaries, the ProblemDetails it
/// returns in Portuguese, and the shape of the answer over the synthetic car. The handler is static, so most tests call it
/// without a server; the two <c>…OverRealHttp</c> cases stand a real Kestrel host on an ephemeral loopback port and go
/// through the route, its JSON binding and its ProblemDetails.
/// </summary>
public sealed class TrunkBassDiagnosisEndpointTests
{
    // ---------------------------------------------------------------------------------------------------------------
    // Boundaries — each is a 400 ProblemDetails with its own code, before any diagnosis runs
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void WithNoRoundTheRouteRefuses()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        var result = WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Equal(WizardEndpoints.DiagnoseNoRoundCode, problem.ProblemDetails.Extensions["codigo"]);
        Assert.False(string.IsNullOrWhiteSpace(problem.ProblemDetails.Extensions["mensagem"]?.ToString()));
    }

    [Fact]
    public void ARoundThatDoesNotExistIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.DiagnoseTrunkBass(
            new DiagnoseTrunkBassRequest(RoundId: "no-such-round"), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.DiagnoseNoRoundCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void ANonFiniteSubAdjustmentIsRefused()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.DiagnoseTrunkBass(
            new DiagnoseTrunkBassRequest(SubAdjustDb: double.NaN), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.DiagnoseInvalidSubAdjustCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AProjectWithoutASubwooferIsRefused()
    {
        WizardSessionState state = Baseline(mutate: documents =>
            documents.Where(document => document.ChannelId != "sub").ToArray());

        var result = WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.UnknownChannelCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AProjectWithoutBothMidbassesIsRefused()
    {
        WizardSessionState state = Baseline(mutate: documents =>
            documents.Where(document => document.ChannelId != "mb-r").ToArray());

        var result = WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.UnknownChannelCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AnIncompleteRoundIsRefusedWithTheMissingPoints()
    {
        // The subwoofer needs at least three usable points; one is not enough for the junction.
        WizardSessionState state = Baseline(mutate: documents =>
            documents.Where(document => document.ChannelId != "sub" || document.PointId == "p5").ToArray());

        var result = WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(WizardEndpoints.InvalidRequestCode, problem.ProblemDetails.Extensions["codigo"]);
        Assert.Contains("incompleta", problem.ProblemDetails.Detail);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The answer over the synthetic car
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheRouteAnswersWithOrderedFindingsAndTheResidualDelay()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state);

        JsonHttpResult<TrunkBassDiagnosisDto> success = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(result.Result);
        Assert.Equal(200, success.StatusCode);
        TrunkBassDiagnosisDto dto = success.Value!;

        Assert.NotEmpty(dto.Findings);
        Assert.All(dto.Findings, finding =>
        {
            Assert.False(string.IsNullOrWhiteSpace(finding.Cause));
            Assert.False(string.IsNullOrWhiteSpace(finding.Title));
            Assert.False(string.IsNullOrWhiteSpace(finding.Detail));
            Assert.False(string.IsNullOrWhiteSpace(finding.Action));
            Assert.NotNull(finding.Harmonics);
        });

        // Req. 19.12: priority ascending, and the severity descending inside one priority.
        for (int i = 1; i < dto.Findings.Count; i++)
        {
            DiagnosisFindingDto previous = dto.Findings[i - 1];
            DiagnosisFindingDto current = dto.Findings[i];
            Assert.True(
                previous.Priority < current.Priority ||
                (previous.Priority == current.Priority && previous.Severity >= current.Severity),
                $"finding {i} ('{current.Cause}') is out of order after '{previous.Cause}'");
        }

        // Req. 19.14: the residual delay travels with the answer, and the localization is stated in Portuguese.
        Assert.False(string.IsNullOrWhiteSpace(dto.LocationStatement));
        Assert.Contains(dto.Location, new[]
        {
            nameof(DiagnosisLocation.RobustJunctionPredicted),
            nameof(DiagnosisLocation.FrontalConfirmedByListening),
            nameof(DiagnosisLocation.Undetermined)
        });
    }

    [Fact]
    public void TheListeningReportIsTheOnlyWayToAConfirmedFrontalLocalization()
    {
        WizardSessionState state = Baseline();

        var predicted = WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state);
        var confirmed = WizardEndpoints.DiagnoseTrunkBass(
            new DiagnoseTrunkBassRequest(FrontalConfirmedByListening: true), state);

        TrunkBassDiagnosisDto withoutEar =
            Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(predicted.Result).Value!;
        TrunkBassDiagnosisDto withEar =
            Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(confirmed.Result).Value!;

        Assert.NotEqual(nameof(DiagnosisLocation.FrontalConfirmedByListening), withoutEar.Location);
        Assert.DoesNotContain("confirmada por escuta", withoutEar.LocationStatement);
        Assert.Equal(nameof(DiagnosisLocation.FrontalConfirmedByListening), withEar.Location);
        Assert.Contains("confirmada por escuta", withEar.LocationStatement);
    }

    [Fact]
    public void TheDiagnosisReadsTheCurrentConfigurationVersionNotTheRoundsRawOne()
    {
        // v0 is the round's raw version; v1 is the project's CURRENT one and dials the subwoofer 6 dB louder. The diagnosis
        // must describe the car as it is dialled now, so the level it reads comes from v1, not from the round's raw v0
        // (Req. 19.4).
        WizardSessionState raw = Baseline();
        WizardSessionState current = Baseline(currentSubGainDb: 6.0);

        TrunkBassDiagnosisDto fromRaw = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), raw).Result).Value!;
        TrunkBassDiagnosisDto fromCurrent = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), current).Result).Value!;

        // The leak and the level are read through the chain the version DIALS, so a 6 dB louder current version must move
        // them. The two answers cannot be the same — and reading v0, which shares the round's own gains, would make them
        // identical.
        string rawLeak = LeakDetail(fromRaw);
        string currentLeak = LeakDetail(fromCurrent);
        Assert.False(string.IsNullOrWhiteSpace(rawLeak));
        Assert.False(string.IsNullOrWhiteSpace(currentLeak));
        Assert.NotEqual(rawLeak, currentLeak);
    }

    // The Detail of the leak finding, which states the reading of the configuration being evaluated (Req. 19.5).
    private static string LeakDetail(TrunkBassDiagnosisDto dto) =>
        dto.Findings.FirstOrDefault(finding => finding.Cause == DiagnosisCause.SubLeak)?.Detail ?? string.Empty;

    [Fact]
    public void TheSubAdjustmentEntersTheSubLevelReading()
    {
        // The synthetic car's sub sits below the 3 dB limit, so the adjustment has to be the difference between the two
        // answers: the SAME current configuration is diagnosed with and without +6 dB. If SubAdjustDb were ignored, the
        // two readings would be identical — which is exactly the defect this case guards (Req. 18.6, 19.4).
        WizardSessionState state = Baseline(currentSubGainDb: 6.0);

        TrunkBassDiagnosisDto plain = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state).Result).Value!;
        TrunkBassDiagnosisDto boosted = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(SubAdjustDb: 6.0), state).Result).Value!;

        double? plainExcess = SubLevelExcessDb(plain);
        double? boostedExcess = SubLevelExcessDb(boosted);

        // The boosted run must fire the finding (6 dB of current gain plus 6 dB of adjustment is past the 3 dB limit) and
        // state the excess that includes the adjustment.
        Assert.NotNull(boostedExcess);
        Assert.True(
            boostedExcess > TrunkBassDiagnosis.SubLevelLimitDb,
            $"o ajuste de +6 dB não levou o sub acima do limite: {boostedExcess} dB");

        // The plain run of the same configuration reads 6 dB lower, whether it fires the finding or not.
        double plainValue = plainExcess ?? double.NegativeInfinity;
        Assert.True(
            boostedExcess > plainValue + 4.0,
            $"o ajuste de +6 dB não entrou no nível (antes {plainValue}, depois {boostedExcess})");
    }

    [Fact]
    public void ASubAdjustmentOutsideTheAcceptedRangeIsRefusedWithAProblem()
    {
        WizardSessionState state = Baseline();

        var result = WizardEndpoints.DiagnoseTrunkBass(
            new DiagnoseTrunkBassRequest(SubAdjustDb: 9.0), state);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Equal(WizardEndpoints.DiagnoseSubAdjustOutOfRangeCode, problem.ProblemDetails.Extensions["codigo"]);
        Assert.Contains("6", problem.ProblemDetails.Detail);
    }

    [Fact]
    public void AnInjectedCauseComesOutOnTop()
    {
        // A subwoofer whose declared high-pass is gone trips the forgotten-subsonic detector, which outranks every other
        // cause (Req. 19.10, 19.12). The cause is injected through the project's own captures, not through the engine.
        WizardSessionState state = Baseline(mutate: documents => documents
            .Select(document => document.ChannelId == "sub"
                ? document with
                {
                    Quality = new QualityVerdict(
                        CheckStatus.Warning,
                        Array.AsReadOnly(new[]
                        {
                            new QualityCheck(
                                ForgottenSubsonicDetector.Code, CheckStatus.Warning,
                                "Subsônico não declarado: o sub cai 24 dB/oct entre 12 e 20 Hz.", 24.0, 18.0)
                        }))
                }
                : document)
            .ToArray());

        TrunkBassDiagnosisDto dto = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state).Result).Value!;

        Assert.Equal(DiagnosisCause.SubsonicUndeclared, dto.Findings[0].Cause);
        Assert.Equal(1, dto.Findings[0].Priority);
    }

    [Theory]
    [InlineData(70, 250, false)]
    [InlineData(150, 400, true)]
    public void DiagnosisReadsMidbassBeforeTheLowPass(int hpHz, int lpHz, bool expectedCut)
    {
        double[] impulse = new double[8192];
        impulse[96] = 1.0;
        string flat = Float32Base64.Encode(impulse);
        WizardSessionState state = Baseline(
            profile: DiagnosisTestProfile(),
            mutate: captures => captures.Select(capture => capture.ChannelId is "mb-l" or "mb-r"
                ? capture with { ImpulseFloat32Base64 = flat, PeakIndex = 96, LowFrequencyHz = 20, HighFrequencyHz = 3000 }
                : capture).ToArray(),
            configureCurrent: config => config.ChannelId is "mb-l" or "mb-r"
                ? config with { HighPass = Lr24(hpHz), LowPass = Lr24(lpHz) }
                : config);

        var result = WizardEndpoints.DiagnoseTrunkBass(new(), state);
        var dto = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(result.Result).Value!;
        Assert.Equal(expectedCut, dto.Findings.Any(f => f.Cause == DiagnosisCause.MidbassCut));
    }

    [Fact]
    public void DiagnosisPublishesFrontHeadroomIndependentlyOfRearFillAndResidualGroupDelay()
    {
        WizardSessionState state = Baseline(profile: DiagnosisTestProfile(), configureCurrent: config => config.ChannelId switch
        {
            "tw-l" => config with { DelayMs = 12.0 },
            "rear-l" => config with { DelayMs = 18.0 },
            _ => config
        });
        Assert.Contains(state.GetSnapshot().CurrentConfigVersion!.Channels,
            channel => channel.ChannelId == "rear-l" && channel.DelayMs == 18.0);

        SubSolveRequest? seen = null;
        var result = WizardEndpoints.DiagnoseTrunkBass(new(), state, request => seen = request);
        var dto = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(result.Result).Value!;
        Assert.Equal(12.0, seen!.Front.LargestInternalDelayMs);
        Assert.Equal(8.0, dto.FrontDelayHeadroomMs);
        var best = SubIntegrationSolver.Solve(seen).Top[0];
        Assert.Equal(double.IsFinite(best.ResidualGroupDelayMs) ? (double?)best.ResidualGroupDelayMs : null,
            dto.ResidualGroupDelayMs);
        Assert.Equal(best.ResidualGroupDelayReason, dto.ResidualGroupDelayReason);
    }

    [Theory]
    [InlineData("sub", false)]
    [InlineData("mb-r", true)]
    public void DiagnosisRefusesRotationWithoutVerifiedLawOnTheCurrentVersion(string channelId, bool userProvided)
    {
        var profile = DiagnosisTestProfile();
        if (userProvided)
        {
            profile = profile.WithUserValue(DeviceFactKeys.RotationLaw, TestRotationLaw);
        }

        var state = Baseline(profile: profile, configureCurrent: config => config.ChannelId == channelId
            ? config with { HighPass = Lr24(25), LowPass = Lr24(80), RotationDegrees = 90 }
            : config);
        var problem = Assert.IsType<ProblemHttpResult>(WizardEndpoints.DiagnoseTrunkBass(new(), state).Result).ProblemDetails;
        Assert.Equal(400, problem.Status);
        Assert.Contains(channelId, problem.Detail);
        Assert.Contains("rotação", problem.Detail);
    }

    [Fact]
    public void DiagnosisSimulatesVerifiedSubRotationAtItsLowPassCorner()
    {
        var fit = new FitError(0.1, 0.2, 1, 2);
        DeviceProfile profile = DiagnosisTestProfile().WithFingerprint(DeviceFactKeys.RotationLaw, TestRotationLaw, fit);
        double[] impulse = new double[8192];
        impulse[96] = 1.0;
        string flat = Float32Base64.Encode(impulse);
        var state = Baseline(profile: profile, mutate: captures => captures.Select(c =>
            c.ChannelId is "sub" or "mb-l" or "mb-r"
                ? c with { ImpulseFloat32Base64 = flat, PeakIndex = 96, LowFrequencyHz = 20, HighFrequencyHz = 3000 }
                : c).ToArray(), configureCurrent: config => config.ChannelId switch
            {
                "sub" => config with { HighPass = Lr24(25), LowPass = Lr24(80), RotationDegrees = 90 },
                "mb-l" or "mb-r" => config with { HighPass = Lr24(80), DelayMs = 1.5 },
                _ => config
            });

        SubSolveRequest? seen = null;
        var result = WizardEndpoints.DiagnoseTrunkBass(new(), state, request => seen = request);
        var dto = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(result.Result).Value!;
        Assert.NotNull(seen);
        Assert.Equal(80.0, seen.Filters.SubLowPass!.FrequencyHz);
        Assert.Equal(25.0, seen.Filters.SubHighPass!.FrequencyHz);

        // A fixed-reference law pins each independent prediction, bypassing the selection of the channel corner.
        double WidthAt(double hz)
        {
            var law = new RotationLawFact(RotationLawKind.FixedReference, 2, 1, RotationReference.FixedFrequency, hz);
            var fixedRequest = seen with { Profile = profile.WithFingerprint(DeviceFactKeys.RotationLaw, law, fit) };
            return SubIntegrationSolver.EvaluateAt(fixedRequest, 0, false, 0, RotationChoice.Of(90)).WorstWidthOct;
        }

        double at80 = WidthAt(80);
        double at25 = WidthAt(25);
        double atZero = SubIntegrationSolver.EvaluateAt(seen, 0, false, 0, rotation: null).WorstWidthOct;
        Assert.InRange(at80, 0.1, TrunkBassDiagnosis.NarrowWidthOct - 0.001);
        Assert.True(Math.Abs(at80 - at25) > 0.05 && Math.Abs(at80 - atZero) > 0.05,
            $"widths at 80 Hz, 25 Hz and without rotation: {at80}, {at25}, {atZero}");
        var finding = Assert.Single(dto.Findings, item => item.Cause == DiagnosisCause.NarrowWidth);
        Assert.Contains($"configuração atual é de {PtBr.Number(at80, 3)} oitava", finding.Detail);
    }

    [Fact]
    public void DiagnosisAcceptsASheetWithoutRotationOnAUserProvidedLaw()
    {
        // The control for the refusal above: a profile whose rotation law is only UserProvided (not Verified) still answers
        // 200 OK when the current version dials NO rotation. The refusal is the rotation's, not the law's status.
        DeviceProfile profile = DiagnosisTestProfile()
            .WithUserValue(DeviceFactKeys.RotationLaw, TestRotationLaw);
        Assert.False(profile.CanProposeRotation);

        var state = Baseline(profile: profile, configureCurrent: config => config.ChannelId == "sub"
            ? config with { HighPass = Lr24(25), LowPass = Lr24(80), RotationDegrees = null }
            : config);

        var result = WizardEndpoints.DiagnoseTrunkBass(new(), state);
        Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(result.Result);
    }

    [Fact]
    public void DiagnosisSimulatesTheCurrentSubAllPass()
    {
        // The audit's finding: the route read the current configuration's rotation but NOT its all-pass, so the width it
        // published described a sub without the all-pass the user dialled. With the all-pass law verified and the setting
        // active on the sub, the route's NarrowWidth must be the width of the chain WITH the all-pass — the exact value
        // `EvaluateAt(..., rotation: null, allPass: currentAllPass)` reads, and clearly apart from the all-pass-free one.
        //
        // The geometry is the one the rotation test pins (a flat impulse), with a FIRST-order all-pass at 70 Hz and the
        // midbasses at 1,00 ms: that combination is where the synthetic car holds the 30° window open, so the all-pass's own
        // phase is what moves the width — measured at 0,885 octave with it against 0,000 without. The all-pass's width is
        // BELOW the 1,0-octave limit, so the route's NarrowWidth finding fires and carries the number it read; a route that
        // ignored the all-pass would have read the all-pass-free 0,000 and published that instead.
        var fit = new FitError(0.1, 0.2, 1, 2);
        var allPassSetting = new AllPassSetting(1, 70, 0.707);
        DeviceProfile profile = DiagnosisTestProfile()
            .WithFingerprint(DeviceFactKeys.AllPassLaw, new AllPassLawFact(2, 0.707, 1.0), fit);
        Assert.True(profile.CanProposeAllPass, "the test needs the all-pass lane verified or it asserts nothing");

        double[] impulse = new double[8192];
        impulse[96] = 1.0;
        string flat = Float32Base64.Encode(impulse);
        var state = Baseline(profile: profile, mutate: captures => captures.Select(c =>
            c.ChannelId is "sub" or "mb-l" or "mb-r"
                ? c with { ImpulseFloat32Base64 = flat, PeakIndex = 96, LowFrequencyHz = 20, HighFrequencyHz = 3000 }
                : c).ToArray(), configureCurrent: config => config.ChannelId switch
            {
                "sub" => config with { HighPass = Lr24(25), LowPass = Lr24(80), AllPass = allPassSetting },
                "mb-l" or "mb-r" => config with { HighPass = Lr24(80), DelayMs = 1.0 },
                _ => config
            });

        SubSolveRequest? seen = null;
        var result = WizardEndpoints.DiagnoseTrunkBass(new(), state, request => seen = request);
        var dto = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(result.Result).Value!;
        Assert.NotNull(seen);

        // The same request the route built, scored by the solver's own exact evaluation: with the all-pass, and without it.
        var currentAllPass = new AllPassChoice(allPassSetting, Filter: null, CostMs: 0.0);
        double withAllPass = SubIntegrationSolver.EvaluateAt(
            seen, 0, false, 0, rotation: null, allPass: currentAllPass).WorstWidthOct;
        double withoutAllPass = SubIntegrationSolver.EvaluateAt(
            seen, 0, false, 0, rotation: null, allPass: null).WorstWidthOct;
        Assert.True(Math.Abs(withAllPass - withoutAllPass) > 0.05,
            $"the all-pass must change the width or the test asserts nothing: {withAllPass} vs {withoutAllPass}");

        // The route's own answer reads the width WITH the all-pass: the finding's detail carries that number, which a route
        // that ignored the all-pass would have published as the all-pass-free 0,000.
        var finding = Assert.Single(dto.Findings, item => item.Cause == DiagnosisCause.NarrowWidth);
        Assert.Contains($"configuração atual é de {PtBr.Number(withAllPass, 3)} oitava", finding.Detail);
    }

    [Fact]
    public void DiagnosisRefusesAnAllPassWithoutVerifiedLaw()
    {
        // The symmetric refusal to the rotation's: an all-pass dialled on a profile whose all-pass law is not verified cannot
        // be simulated, so the route answers 400 with the refusal code instead of predicting an assumed model (Req. 12.7).
        DeviceProfile profile = DiagnosisTestProfile();
        Assert.False(profile.CanProposeAllPass);

        var state = Baseline(profile: profile, configureCurrent: config => config.ChannelId == "sub"
            ? config with { HighPass = Lr24(25), LowPass = Lr24(80), AllPass = new AllPassSetting(2, 70, 0.707) }
            : config);

        var problem = Assert.IsType<ProblemHttpResult>(
            WizardEndpoints.DiagnoseTrunkBass(new(), state).Result).ProblemDetails;
        Assert.Equal(400, problem.Status);
        Assert.Equal(WizardEndpoints.RefusedSumCode, problem.Extensions["codigo"]);
        Assert.Contains("all-pass", problem.Detail);
    }

    private static DeviceProfile DiagnosisTestProfile() => DeviceProfile.FromPreset("steg-ss-dsp12")
        .WithUserValue(DeviceFactKeys.DelayStepMs, 0.5)
        .WithUserValue(DeviceFactKeys.RotationStepDegrees, 90.0);

    private static RotationLawFact TestRotationLaw => new(RotationLawKind.AllPassAtReference, 2, 1.0,
        RotationReference.ChannelCrossover, null);

    private static FilterSetting Lr24(int hz) => new(CrossoverFilterFamily.LinkwitzRiley, 24, hz);

    [Fact]
    public void TheDelayBudgetComesFromTheCurrentConfigurationVersion()
    {
        // A 15 ms ceiling, the round captured on v0 with every delay at 0, and the CURRENT v1 dialling 12 ms on a front
        // tweeter. The front may then shift by 15 − 12 = 3 ms, no more — and reading v0 here would report the whole 15 ms
        // (Req. 14.1, 14.6). The assertion reads the request the route really hands the solver.
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12")
            .WithUserValue(DeviceFactKeys.MaxDelayMs, 15.0);
        WizardSessionState state = Baseline(profile: profile, currentVersionTweeterDelayMs: 12.0);

        SubSolveRequest? seen = null;
        var result = WizardEndpoints.DiagnoseTrunkBass(
            new DiagnoseTrunkBassRequest(), state, request => seen = request);

        Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(result.Result);
        Assert.NotNull(seen);
        Assert.Equal(15.0, seen!.Profile.Grid.MaxDelayMs, 6);
        Assert.Equal(12.0, seen.Front.LargestInternalDelayMs, 6);
        Assert.Equal(3.0, seen.Profile.Grid.MaxDelayMs - seen.Front.LargestInternalDelayMs, 6);
    }

    [Fact]
    public void TheDelayBudgetIgnoresTheRoundsRawDelaysWhenTheCurrentVersionHasThem()
    {
        // The same car read the other way round: v0 (the round's) carries the 12 ms tweeter delay and the current v1 has
        // none. The budget must be the full 15 ms, because the front has nothing dialled in the configuration being
        // evaluated — proving the version really is the current one and not the round's (Req. 14.1, 14.6).
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12")
            .WithUserValue(DeviceFactKeys.MaxDelayMs, 15.0);
        // The current version must EXIST and dial nothing, so the diagnosis reads it and finds no delay. Passing a sub gain
        // of 0 creates v1 without changing any delay.
        WizardSessionState state = Baseline(profile: profile, rawTweeterDelayMs: 12.0, currentSubGainDb: 0.0);

        SubSolveRequest? seen = null;
        WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state, request => seen = request);

        Assert.NotNull(seen);
        Assert.Equal(0.0, seen!.Front.LargestInternalDelayMs, 6);
        Assert.Equal(15.0, seen.Profile.Grid.MaxDelayMs - seen.Front.LargestInternalDelayMs, 6);
    }

    [Fact]
    public void TheSimulatedChainsCarryTheDeclaredPeqBank()
    {
        // A cut the user dialled on the sub must reach the curves the diagnosis reads. Without the bank the sub-level
        // reading would describe a car with no PEQ at all (Req. 11.11).
        DeclaredPeqBank cut = DeclaredPeqBank.Known(new[]
        {
            new DeclaredPeqSlot(1, PeqBandType.Peaking, 50.0, -6.0, 1.0, PeqQConvention.Rbj, false, "usuário")
        });

        TrunkBassDiagnosisDto plain = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), Baseline()).Result).Value!;
        TrunkBassDiagnosisDto cutted = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), Baseline(subPeq: cut)).Result).Value!;

        Assert.NotEqual(SubLevelDetail(plain), SubLevelDetail(cutted));
    }

    [Fact]
    public void APeqBandOnTheRightMidbassChangesThatSidesLeak()
    {
        // The leak reads each side's FILTERED midbass, so a band on the right side moves that side's reading — the "worst
        // side decides" rule only means something if each side really is read on its own (Req. 19.5). The RAW support
        // path must not move with it (Req. 19.8).
        DeclaredPeqBank cut = DeclaredPeqBank.Known(new[]
        {
            new DeclaredPeqSlot(1, PeqBandType.Peaking, 160.0, -8.0, 1.0, PeqQConvention.Rbj, false, "usuário")
        });

        TrunkBassDiagnosisDto plain = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), Baseline()).Result).Value!;
        TrunkBassDiagnosisDto cutted = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), Baseline(rightMidbassPeq: cut)).Result).Value!;

        Assert.NotEqual(LeakDetail(plain), LeakDetail(cutted));
    }

    // The leak's k factor, its point and its search band all follow the acoustic crossing, and that crossing has to be
    // measured on the SAME simulated pairs the magnitudes are — the ones carrying the declared PEQ. The regression this
    // guards is subtle: the endpoint used to take the crossing from the solver's candidate, which is evaluated with the
    // cut filters alone, so a PEQ that moves the magnitudes left the frequency (and with it k) describing a car without
    // it. Publishing the correct crossing in the DTO is not enough to prove the MEASUREMENT used it: the two cars have to
    // answer differently.
    //
    // The fixture plants the difference physically. The sub carries a −18 dB notch at 100 Hz and a +12 dB bump at 150 Hz
    // on top of a +18 dB lift at 45 Hz, and the sub sits 20 dB down. Those bands pull the acoustic crossing DOWN to the
    // bass, so k = max(1, fx/65) collapses to 1: the point is read at 100 Hz and the band is [125, 200] Hz. The notch
    // holds the point at −29.4 dB, below the −24 dB limit, while the bump puts the band's worst bin at −9.5 dB around
    // 150 Hz — well past the −30 dB limit. So the only way this car reports a leak is by searching the band the crossing
    // it measured actually implies.
    //
    // The PEQ-free crossing the endpoint used to read has no descent through zero and falls back to the window centre,
    // 117.5 Hz, which makes k = 1.81: the point would move to ~181 Hz and the band to ~[226, 361] Hz, where this car has
    // neither the notch nor the bump. The same fixture then reports no leak at all. The assertions below are therefore
    // about the finding and its numbers, not about the published frequency.
    [Fact]
    public void TheLeakCrossingIsMeasuredOnThePeqAppliedPairs()
    {
        DeclaredPeqBank planted = DeclaredPeqBank.Known(new[]
        {
            new DeclaredPeqSlot(1, PeqBandType.Peaking, 45.0, 18.0, 0.7, PeqQConvention.Rbj, false, "usuário"),
            new DeclaredPeqSlot(2, PeqBandType.Peaking, 100.0, -18.0, 8.0, PeqQConvention.Rbj, false, "usuário"),
            new DeclaredPeqSlot(3, PeqBandType.Peaking, 150.0, 12.0, 8.0, PeqQConvention.Rbj, false, "usuário")
        });

        // The same car and the same 20 dB of attenuation, differing ONLY by the sub's PEQ bank.
        TrunkBassDiagnosisDto plain = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(
                new DiagnoseTrunkBassRequest(), Baseline(currentSubGainDb: -20.0)).Result).Value!;
        TrunkBassDiagnosisDto plantedCar = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(
                new DiagnoseTrunkBassRequest(), Baseline(currentSubGainDb: -20.0, subPeq: planted)).Result).Value!;

        // CONTROL: the PEQ-free car must NOT report a leak. This is stated, never inferred from a missing finding.
        Assert.DoesNotContain(plain.Findings, finding => finding.Cause == DiagnosisCause.SubLeak);

        // The planted car crosses below 65 Hz, so k is exactly 1 and the anchor arithmetic is fixed by the fixture alone:
        // the point at 100 Hz and the band at [125, 200] Hz. The upper bound is the requirement's own threshold, so the
        // assertion cannot drift with a later retune of the fixture.
        Assert.NotNull(plantedCar.LeakCrossingHz);
        Assert.InRange(plantedCar.LeakCrossingHz!.Value, 20.0, 65.0);

        DiagnosisFindingDto leak = Assert.Single(
            plantedCar.Findings.Where(finding => finding.Cause == DiagnosisCause.SubLeak));
        Assert.Equal(DiagnosisCause.SubLeak, leak.Cause);

        // The band FIRST, because it is the number that only the correct crossing can produce: its worst bin must be the
        // planted bump, inside [125, 200] Hz. The diagnosis grid is a 1/12-octave ladder, so a bin near 150 Hz lands
        // within ~2 Hz of it; the tolerance covers that quantisation and the pt-BR rounding of the printed value. Reading
        // the PEQ-free crossing instead moves the band to ~[226, 361] Hz, where this car has no bump, so this assertion is
        // the one that fails when the measurement goes back to the old band.
        System.Text.RegularExpressions.Match worst = System.Text.RegularExpressions.Regex.Match(
            leak.Detail,
            @"de (-?[\d,]+) dB no pior bin em ([\d,]+) Hz",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        Assert.True(worst.Success, $"o achado de vazamento não informa o pior bin: {leak.Detail}");
        double bandDb = ParsePtBr(worst.Groups[1].Value);
        double worstHz = ParsePtBr(worst.Groups[2].Value);

        Assert.InRange(worstHz, 148.0, 152.0);
        Assert.True(
            bandDb > JunctionConstants.UpperLeakDb,
            $"o pior bin da banda fica em {bandDb} dB, abaixo do limite de {JunctionConstants.UpperLeakDb} dB");

        // Then the point reading: the notch holds it below the −24 dB limit, so the leak cannot be firing through the
        // point. It is stated after the band so a wrong band is what the test reports, not this consequence of it.
        System.Text.RegularExpressions.Match point = System.Text.RegularExpressions.Regex.Match(
            leak.Detail, @"fica a (-?[\d,]+) dB", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        Assert.True(point.Success, $"o achado de vazamento não informa a leitura pontual: {leak.Detail}");
        double pointDb = ParsePtBr(point.Groups[1].Value);
        Assert.True(
            pointDb <= JunctionConstants.LeakDb,
            $"a leitura pontual de {pointDb} dB já passaria do limite de {JunctionConstants.LeakDb} dB, " +
            "e o caso deixaria de isolar a banda");
    }

    // pt-BR numbers: "." groups thousands and "," is the decimal separator.
    private static double ParsePtBr(string text) => double.Parse(
        text.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.'),
        System.Globalization.CultureInfo.InvariantCulture);

    // Req. 15, 19.5: the route's own leak reading keeps the sub and the midbass PAIRED BY PHYSICAL POINT. The
    // counterexample is arithmetic: at 100 Hz the sub reads [-38, -25, -12] dB and the midbass [0, -6, 0] dB across three
    // points, so the per-point differences are -38, -19 and -12 dB and their median is -19 dB — past the -24 dB limit.
    // Reducing each way to its median first gives -25 - 0 = -25 dB, which passes: the same car, the opposite verdict.
    [Fact]
    public void TheLeakIsReadPerPhysicalPoint_NotFromTheSidesMedians()
    {
        double[] grid = { 100.0 };
        var subByPoint = new Dictionary<string, PointSpectrum>(StringComparer.Ordinal)
        {
            ["p5"] = Flat(grid, -38.0),
            ["p6"] = Flat(grid, -25.0),
            ["p7"] = Flat(grid, -12.0)
        };
        var midbass = new Dictionary<string, PointSpectrum>(StringComparer.Ordinal)
        {
            ["p5"] = Flat(grid, 0.0),
            ["p6"] = Flat(grid, -6.0),
            ["p7"] = Flat(grid, 0.0)
        };

        // A crossing below 65 Hz pins k to 1, so the point is read at exactly 100 Hz.
        LeakReading reading = WizardEndpoints.LeakAtCurrent(
            subByPoint, new[] { (IReadOnlyDictionary<string, PointSpectrum>)midbass }, 60.0, JunctionClass.Bass);

        Assert.Equal(-19.0, reading.PointDb, 6);
        Assert.True(
            reading.Leaks,
            $"a leitura por ponto é {reading.PointDb} dB; a mediana do sub menos a do midbass daria -25 dB e " +
            "deixaria passar o vazamento");
    }

    // The pairing is by the canonical point id, so a midbass point the sub never measured contributes nothing — it is not
    // paired with a different seat's sub reading.
    [Fact]
    public void AMidbassPointWithoutASubReadingIsNotPairedWithAnotherPoint()
    {
        double[] grid = { 100.0 };
        var subByPoint = new Dictionary<string, PointSpectrum>(StringComparer.Ordinal)
        {
            ["p5"] = Flat(grid, -40.0)
        };
        var midbass = new Dictionary<string, PointSpectrum>(StringComparer.Ordinal)
        {
            ["p5"] = Flat(grid, 0.0),
            ["p6"] = Flat(grid, -30.0)
        };

        LeakReading reading = WizardEndpoints.LeakAtCurrent(
            subByPoint, new[] { (IReadOnlyDictionary<string, PointSpectrum>)midbass }, 60.0, JunctionClass.Bass);

        // Only p5 pairs: -40 dB. Pairing p6 with p5's sub would have invented a -10 dB leak at a seat nobody measured.
        Assert.Equal(-40.0, reading.PointDb, 6);
        Assert.False(reading.Leaks);
    }

    // One way's spectrum on the given grid, flat at the given magnitude in dB.
    private static PointSpectrum Flat(IReadOnlyList<double> grid, double magnitudeDb)
    {
        var values = new System.Numerics.Complex?[grid.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = System.Numerics.Complex.FromPolarCoordinates(Math.Pow(10.0, magnitudeDb / 20.0), 0.0);
        }

        return new PointSpectrum(Array.AsReadOnly(grid.ToArray()), Array.AsReadOnly(values), 48_000);
    }

    // The Detail of the sub-level finding, which states the level over the levelled target (Req. 19.4).
    private static string SubLevelDetail(TrunkBassDiagnosisDto dto) =>
        dto.Findings.FirstOrDefault(finding => finding.Cause == DiagnosisCause.SubLevel)?.Detail ?? string.Empty;

    [Fact]
    public async Task TheRouteAnswersOverRealHttp()
    {
        // The handler is static, but the route itself must be wired: a real host, a real HttpClient, the same JSON.
        await using DiagnosisHost factory = await DiagnosisHost.StartAsync();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/wizard/diagnose-trunk-bass",
            new DiagnoseTrunkBassRequest(FrontalConfirmedByListening: true));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        TrunkBassDiagnosisDto? dto = await response.Content.ReadFromJsonAsync<TrunkBassDiagnosisDto>();
        Assert.NotNull(dto);
        Assert.NotEmpty(dto!.Findings);
        Assert.Equal(nameof(DiagnosisLocation.FrontalConfirmedByListening), dto.Location);
    }

    [Fact]
    public async Task TheRouteRefusesAnOutOfRangeAdjustmentOverRealHttp()
    {
        await using DiagnosisHost factory = await DiagnosisHost.StartAsync();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/wizard/diagnose-trunk-bass",
            new DiagnoseTrunkBassRequest(SubAdjustDb: 9.0));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains(WizardEndpoints.DiagnoseSubAdjustOutOfRangeCode, body, StringComparison.Ordinal);
    }

    // The excess in dB the SUB_LEVEL finding states in its Detail ("O nível do sub fica X dB acima da curva-alvo...").
    private static double? SubLevelExcessDb(TrunkBassDiagnosisDto dto)
    {
        string? detail = dto.Findings
            .FirstOrDefault(finding => finding.Cause == DiagnosisCause.SubLevel)?.Detail;
        if (detail is null)
        {
            return null;
        }

        System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(
            detail, @"fica (-?\d+,\d+) dB", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        return match.Success
            ? double.Parse(match.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture)
            : null;
    }

    [Fact]
    public void TheSameProjectAnswersTheSameDiagnosisTwice()
    {
        WizardSessionState state = Baseline();

        TrunkBassDiagnosisDto first = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state).Result).Value!;
        TrunkBassDiagnosisDto second = Assert.IsType<JsonHttpResult<TrunkBassDiagnosisDto>>(
            WizardEndpoints.DiagnoseTrunkBass(new DiagnoseTrunkBassRequest(), state).Result).Value!;

        Assert.Equal(
            first.Findings.Select(finding => (finding.Cause, finding.Priority, finding.Severity, finding.Action)),
            second.Findings.Select(finding => (finding.Cause, finding.Priority, finding.Severity, finding.Action)));
        Assert.Equal(first.Location, second.Location);
        Assert.Equal(first.ResidualGroupDelayMs, second.ResidualGroupDelayMs);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Fixtures
    // ---------------------------------------------------------------------------------------------------------------

    private static WizardSessionState Baseline(
        Func<IReadOnlyList<CaptureDocument>, IReadOnlyList<CaptureDocument>>? mutate = null,
        double? currentSubGainDb = null,
        DeviceProfile? profile = null,
        double? currentVersionTweeterDelayMs = null,
        double? rawTweeterDelayMs = null,
        DeclaredPeqBank? subPeq = null,
        DeclaredPeqBank? rightMidbassPeq = null,
        Func<ChannelConfig, ChannelConfig>? configureCurrent = null)
    {
        IReadOnlyList<CaptureDocument> documents = WizardSolveProject.Captures(
            StegTrunkCarFactory.DefaultSeed, includePassenger: false);
        if (mutate is not null)
        {
            documents = mutate(documents);
        }

        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Document(
            documents, currentSubGainDb, profile, currentVersionTweeterDelayMs, rawTweeterDelayMs, subPeq, rightMidbassPeq, configureCurrent));
        return state;
    }

    private static ProjectDocument Document(
        IReadOnlyList<CaptureDocument> captures,
        double? currentSubGainDb,
        DeviceProfile? profile = null,
        double? currentVersionTweeterDelayMs = null,
        double? rawTweeterDelayMs = null,
        DeclaredPeqBank? subPeq = null,
        DeclaredPeqBank? rightMidbassPeq = null,
        Func<ChannelConfig, ChannelConfig>? configureCurrent = null)
    {
        var channels = captures
            .Select(capture => capture.ChannelId)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .Select((id, index) => new ChannelSetup(id, id, index + 1, ResolveRole(id), ResolveSide(id), 95.0))
            .ToArray();

        // The round's raw version (v0): the configuration its captures were taken under. A case may put a delay here to
        // prove the diagnosis does NOT read it when a current version exists.
        var rawConfigs = channels
            .Select(channel => new ChannelConfig(
                channel.ChannelId,
                channel.ChannelId == "tw-l" ? rawTweeterDelayMs ?? 0.0 : 0.0,
                false,
                0,
                null,
                null,
                null,
                null,
                true,
                DeclaredPeqBank.ConfirmedEmpty))
            .ToArray();

        var car = new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(channels));
        var raw = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null, Array.AsReadOnly(rawConfigs));
        var round = new RoundDocument(
            WizardSolveFixture.RoundId, "v0", 48_000, CaptureSource.Synthetic, DateTimeOffset.UtcNow);

        // The round stays on v0 — that is the configuration its captures were taken under. When the case asks for a
        // current configuration, v1 is appended and becomes the project's CURRENT version, which is what the diagnosis
        // must read.
        var versions = new List<ConfigVersion> { raw };
        bool hasCurrent = currentSubGainDb is not null || currentVersionTweeterDelayMs is not null ||
                          subPeq is not null || rightMidbassPeq is not null || configureCurrent is not null;
        if (hasCurrent)
        {
            var tunedConfigs = channels
                .Select(channel => new ChannelConfig(
                    channel.ChannelId,
                    channel.ChannelId == "tw-l" ? currentVersionTweeterDelayMs ?? 0.0 : 0.0,
                    false,
                    channel.ChannelId == "sub" ? currentSubGainDb ?? 0.0 : 0.0,
                    null,
                    null,
                    null,
                    null,
                    true,
                    channel.ChannelId == "sub"
                        ? subPeq ?? DeclaredPeqBank.ConfirmedEmpty
                        : channel.ChannelId == "mb-r"
                            ? rightMidbassPeq ?? DeclaredPeqBank.ConfirmedEmpty
                            : DeclaredPeqBank.ConfirmedEmpty))
                .Select(config => configureCurrent?.Invoke(config) ?? config)
                .ToArray();
            versions.Add(new ConfigVersion(
                "v1", 1, ConfigKind.Manual, DateTimeOffset.UtcNow, "v1", null, Array.AsReadOnly(tunedConfigs)));
        }

        return new ProjectDocument(
            ProjectDocument.CurrentFormatVersion,
            "diagnosis-endpoint",
            "Diagnóstico do porta-malas",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            car,
            ProjectMapper.ToProfileState(profile ?? DeviceProfile.FromPreset("steg-ss-dsp12")),
            Target: null,
            ConfigVersions: Array.AsReadOnly(versions.ToArray()),
            Rounds: Array.AsReadOnly(new[] { round }),
            Captures: Array.AsReadOnly(captures.ToArray()),
            Variants: Array.Empty<VariantDocument>());
    }

    /// <summary>
    /// A real Kestrel host over the API's own pipeline, bound to an ephemeral loopback port, with the diagnosis route
    /// mapped and the synthetic project loaded — so the tests exercise the HTTP contract (routing, JSON, ProblemDetails)
    /// and not only the static handler. It starts and stops inside the test; nothing is left listening.
    /// </summary>
    private sealed class DiagnosisHost : IAsyncDisposable
    {
        private readonly WebApplication app;
        private readonly Uri baseAddress;

        private DiagnosisHost(WebApplication app, Uri baseAddress)
        {
            this.app = app;
            this.baseAddress = baseAddress;
        }

        public static async Task<DiagnosisHost> StartAsync()
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(Baseline());
            WebApplication app = builder.Build();
            app.MapDiagnosisEndpoints();
            await app.StartAsync();

            var addresses = app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>();
            string address = addresses?.Addresses.FirstOrDefault()
                             ?? throw new InvalidOperationException("O servidor de teste não publicou nenhum endereço.");
            return new DiagnosisHost(app, new Uri(address.Replace("[::]", "127.0.0.1", StringComparison.Ordinal)));
        }

        public HttpClient CreateClient() => new() { BaseAddress = baseAddress, Timeout = TimeSpan.FromMinutes(5) };

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private static ChannelRole ResolveRole(string channelId) => channelId switch
    {
        "sub" => ChannelRole.Subwoofer,
        "mb-l" or "mb-r" => ChannelRole.Midbass,
        "mid-l" or "mid-r" => ChannelRole.Midrange,
        "tw-l" or "tw-r" => ChannelRole.Tweeter,
        _ => ChannelRole.Rear
    };

    private static ChannelSide ResolveSide(string channelId) => channelId switch
    {
        "sub" => ChannelSide.Mono,
        _ when channelId.EndsWith("-l", StringComparison.Ordinal) => ChannelSide.Left,
        _ => ChannelSide.Right
    };
}
