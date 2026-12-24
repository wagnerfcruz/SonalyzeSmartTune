using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtask 16.2/16.4 (Req. 21.3, 21.7, 25.3): the <c>POST /api/wizard/export</c> and
/// <c>POST /api/wizard/apply-candidate</c> routes — the two files, the new configuration version, the refusal with HTTP
/// 409 for a Salto_de_Ciclo without the explicit confirmation, and the request validation. The solve is replaced by a
/// canned solution so the tests exercise the routes' own wiring and never pay the solver's search.
/// </summary>
public sealed class SheetEndpointTests
{
    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");

    [Fact]
    public void ExportWritesBothFilesAndRecordsTheNextConfigurationVersion()
    {
        WizardSessionState state = Session();

        var result = WizardEndpoints.ExportSheet(new ExportSheetRequest(), state, ports: null, solve: Canned);

        JsonHttpResult<ExportSheetDto> success = Assert.IsType<JsonHttpResult<ExportSheetDto>>(result.Result);
        ExportSheetDto dto = success.Value!;

        // v0 is the round's raw version; the export appends v1 and never rewrites v0 (Req. 4.6, 21.7).
        Assert.Equal("v1", dto.ConfigVersionId);
        Assert.Equal(1, dto.ConfigVersionSequence);
        Assert.Equal("Driver", dto.PresetKind);
        Assert.Equal("sol-0123456789abcdef", dto.SolutionId);

        Assert.False(string.IsNullOrWhiteSpace(dto.Json));
        Assert.False(string.IsNullOrWhiteSpace(dto.Csv));
        Assert.Equal("folha-steg-motorista.json", dto.JsonFileName);
        Assert.Equal("folha-steg-motorista.csv", dto.CsvFileName);

        // The two files read back to the same sheet the response carries, row for row.
        DspSheet fromJson = DspSheetJson.Read(dto.Json);
        DspSheet fromCsv = DspSheetCsv.Read(dto.Csv);
        Assert.Equal(dto.Sheet.Rows.Count, fromJson.Rows.Count);
        Assert.Equal(fromJson.Rows.Select(row => row.ChannelId), fromCsv.Rows.Select(row => row.ChannelId));

        // The version the session now holds is the sheet's, with its filters declared and the solution's id.
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        Assert.Equal(2, snapshot.ConfigVersions.Count);
        ConfigVersion recorded = snapshot.ConfigVersions[^1];
        Assert.Equal("v1", recorded.Id);
        Assert.Equal(ConfigKind.Solution, recorded.Kind);
        Assert.Equal("sol-0123456789abcdef", recorded.SourceSolutionId);
        Assert.All(recorded.Channels, channel => Assert.True(channel.FiltersDeclared));
        var rows = dto.Sheet.Rows.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        Assert.All(recorded.Channels, channel =>
        {
            Assert.Equal(rows[channel.ChannelId].DelayMs, channel.DelayMs);
            Assert.Equal(rows[channel.ChannelId].GainDb, channel.GainDb);
        });
    }

    [Fact]
    public void ExportingTwiceAppendsV1ThenV2AndKeepsTheEarlierVersions()
    {
        WizardSessionState state = Session();

        ExportSheetDto first = Export(new ExportSheetRequest(), state);
        ExportSheetDto second = Export(new ExportSheetRequest(), state);

        Assert.Equal("v1", first.ConfigVersionId);
        Assert.Equal("v2", second.ConfigVersionId);

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        Assert.Equal(new[] { "v0", "v1", "v2" }, snapshot.ConfigVersions.Select(version => version.Id));
        Assert.Equal(ConfigKind.Raw, snapshot.ConfigVersions[0].Kind);
    }

    [Fact]
    public void AnUnknownPresetKindIsRefused()
    {
        var result = WizardEndpoints.ExportSheet(
            new ExportSheetRequest(PresetKind: "Passenger"), Session(), ports: null, solve: Canned);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Equal(WizardEndpoints.ExportUnknownPresetKindCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void ASolutionWithoutTheRequestedPresetIsRefusedWithoutASheet()
    {
        var result = WizardEndpoints.ExportSheet(
            new ExportSheetRequest(PresetKind: nameof(PresetKind.Both)), Session(), ports: null, solve: Canned);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(422, problem.StatusCode);
        Assert.Equal(WizardEndpoints.ExportNoSheetCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void AProjectWithoutARoundIsRefused()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        var result = WizardEndpoints.ExportSheet(new ExportSheetRequest(), state, ports: null, solve: Canned);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Equal(WizardEndpoints.SolveNoRoundCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The applied candidate's phase controls, through the real flow: the route applies the candidate, the export writes
    // both files, and the DTO, the JSON and the CSV must all agree with the line the user dials (Req. 21.5, 21.10).
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ApplyingACandidateWithPhaseControlsReportsThemAsReadings()
    {
        WizardSessionState state = VerifiedPhaseSession();

        JsonHttpResult<ApplyCandidateDto> success = Assert.IsType<JsonHttpResult<ApplyCandidateDto>>(
            WizardEndpoints.ApplyCandidate(
                new ApplyCandidateRequest(CandidateId: "2", ConfirmCycleSkip: true), state, ports: null, solve: CannedWithPhase)
                .Result);
        DspSheetDto sheet = success.Value!.Sheet!;

        // The sheet is the applied candidate's, so the identity and the controls travel together (Req. 21.3, 21.10).
        Assert.Equal("sol-0123456789abcdef/sub-2/shift276", sheet.Context.CandidateId);

        DspSheetRowDto sub = sheet.Rows.Single(row => row.ChannelId == "sub");
        Assert.Equal(15.0, sub.RotationDegrees);
        Assert.Equal(ExpectedAllPass.Order, sub.AllPass!.Order);
        Assert.Equal(ExpectedAllPass.FrequencyHz, sub.AllPass.FrequencyHz, 9);
        Assert.Equal(ExpectedAllPass.Q, sub.AllPass.Q, 9);

        SheetMetricDto rotation = sheet.Context.Metrics.Single(metric => metric.Key == DspSheetBuilder.RotationKey);
        Assert.Equal(15.0, rotation.Value);
        Assert.Null(rotation.ReasonCode);
        Assert.NotEqual(SheetMetric.NotProposedCode, rotation.ReasonCode);

        SheetMetricDto allPass = sheet.Context.Metrics.Single(metric => metric.Key == DspSheetBuilder.AllPassKey);
        Assert.Equal(2.0, allPass.Value);
        Assert.Null(allPass.ReasonCode);
        Assert.NotEqual(SheetMetric.NotProposedCode, allPass.ReasonCode);
    }

    [Fact]
    public void ExportingTheAppliedCandidateWritesItsPhaseControlsIntoBothFiles()
    {
        WizardSessionState state = VerifiedPhaseSession();

        ExportSheetDto exported = Export(
            new ExportSheetRequest(CandidateId: "2", ConfirmCycleSkip: true), state, solve: CannedWithPhase);

        // The export is the applied candidate's, not the best one's: the identity travels with the controls, so a version
        // that carried the right rotation under the wrong candidate's name would still be wrong (Req. 21.3, 21.10).
        Assert.Equal("sol-0123456789abcdef/sub-2/shift276", exported.Sheet.Context.CandidateId);

        // The JSON and the CSV read back to the same readings the DTO carries, so no file tells the user that nothing was
        // proposed while the line asks for a rotation or an all-pass.
        AssertPhaseReading(DspSheetJson.Read(exported.Json));
        AssertPhaseReading(DspSheetCsv.Read(exported.Csv));
        AssertPhaseReadingDto(exported.Sheet);

        // The recorded version carries the same controls, so a round measured under it reads back against the sheet.
        ConfigVersion recorded = state.GetSnapshot().ConfigVersions[^1];
        Assert.Equal("sol-0123456789abcdef", recorded.SourceSolutionId);
        AssertPhaseReadingConfig(recorded);
    }

    [Fact]
    public void ExportingTheDriverAndTheAmbosPresetsCarryTheSamePhaseReadings()
    {
        WizardSessionState state = VerifiedPhaseSession();

        ExportSheetDto driver = Export(
            new ExportSheetRequest(CandidateId: "2", ConfirmCycleSkip: true, PresetKind: nameof(PresetKind.Driver)),
            state, solve: CannedWithPhase);
        ExportSheetDto both = Export(
            new ExportSheetRequest(CandidateId: "2", ConfirmCycleSkip: true, PresetKind: nameof(PresetKind.Both)),
            state, solve: CannedWithPhase);

        AssertPhaseReadingDto(driver.Sheet);
        AssertPhaseReadingDto(both.Sheet);
        AssertPhaseReading(DspSheetJson.Read(both.Json));
        AssertPhaseReading(DspSheetCsv.Read(both.Csv));

        // Both presets name the same applied candidate, so the two files never disagree about which one they are.
        Assert.Equal(driver.Sheet.Context.CandidateId, both.Sheet.Context.CandidateId);
        Assert.Equal("sol-0123456789abcdef/sub-2/shift276", both.Sheet.Context.CandidateId);
    }

    /// <summary>The all-pass the applied candidate carries, compared field by field: an error that kept the control but
    /// changed its frequency or Q would still be a wrong sheet (Req. 21.5).</summary>
    private static AllPassSetting ExpectedAllPass { get; } = new(2, 80, 0.707);

    /// <summary>The phase readings the applied candidate's sheet must carry, read back from a file.</summary>
    private static void AssertPhaseReading(DspSheet sheet)
    {
        DspSheetRow sub = sheet.Rows.Single(row => row.ChannelId == "sub");
        Assert.Equal(15.0, sub.RotationDegrees);
        Assert.Equal(ExpectedAllPass, sub.AllPass);

        SheetMetric rotation = sheet.Context.Metric(DspSheetBuilder.RotationKey)!;
        Assert.True(rotation.IsAvailable);
        Assert.Equal(15.0, rotation.Value);
        Assert.NotEqual(SheetMetric.NotProposedCode, rotation.ReasonCode);

        SheetMetric allPass = sheet.Context.Metric(DspSheetBuilder.AllPassKey)!;
        Assert.True(allPass.IsAvailable);
        Assert.Equal(2.0, allPass.Value);
        Assert.NotEqual(SheetMetric.NotProposedCode, allPass.ReasonCode);
    }

    /// <summary>The same readings as the API's own DTO carries.</summary>
    private static void AssertPhaseReadingDto(DspSheetDto sheet)
    {
        DspSheetRowDto sub = sheet.Rows.Single(row => row.ChannelId == "sub");
        Assert.Equal(15.0, sub.RotationDegrees);
        Assert.Equal(ExpectedAllPass.Order, sub.AllPass!.Order);
        Assert.Equal(ExpectedAllPass.FrequencyHz, sub.AllPass.FrequencyHz, 9);
        Assert.Equal(ExpectedAllPass.Q, sub.AllPass.Q, 9);

        SheetMetricDto rotation = sheet.Context.Metrics.Single(metric => metric.Key == DspSheetBuilder.RotationKey);
        Assert.Equal(15.0, rotation.Value);
        Assert.NotEqual(SheetMetric.NotProposedCode, rotation.ReasonCode);

        SheetMetricDto allPass = sheet.Context.Metrics.Single(metric => metric.Key == DspSheetBuilder.AllPassKey);
        Assert.Equal(2.0, allPass.Value);
        Assert.NotEqual(SheetMetric.NotProposedCode, allPass.ReasonCode);
    }

    /// <summary>The same readings as the configuration version the export recorded.</summary>
    private static void AssertPhaseReadingConfig(ConfigVersion recorded)
    {
        ChannelConfig sub = recorded.Channels.Single(channel => channel.ChannelId == "sub");
        Assert.Equal(15.0, sub.RotationDegrees);
        Assert.Equal(ExpectedAllPass, sub.AllPass);
    }

    [Fact]
    public void ExportWritesTheAppliedCandidateAndNotTheBestOne()
    {
        // Req. 21.3, 21.7: the sheet screen shows the candidate the user applied, so the export must write that one. The
        // second candidate's front shift is a whole cycle past the first's, so an export that silently fell back to the
        // best candidate would record the wrong delays under the chosen candidate's name.
        WizardSessionState state = Session();

        ExportSheetDto best = Export(new ExportSheetRequest(), state);
        ExportSheetDto chosen = Export(
            new ExportSheetRequest(CandidateId: "2", ConfirmCycleSkip: true), state);

        var bestRows = best.Sheet.Rows.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        var chosenRows = chosen.Sheet.Rows.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);

        Assert.Equal(bestRows["mb-l"].DelayMs + 2.76, chosenRows["mb-l"].DelayMs, precision: 6);
        Assert.NotEqual(bestRows["mb-l"].DelayMs, chosenRows["mb-l"].DelayMs);

        // The candidate's own id is what the sheet and the recorded version name, so the two files never disagree with the
        // screen about which candidate they are.
        Assert.Equal("sol-0123456789abcdef/sub-2/shift276", chosen.Sheet.Context.CandidateId);
        Assert.NotEqual(best.Sheet.Context.CandidateId, chosen.Sheet.Context.CandidateId);

        // The recorded version carries the chosen delays, not the best candidate's.
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ConfigVersion recorded = snapshot.ConfigVersions[^1];
        Assert.Equal(
            chosenRows["mb-l"].DelayMs,
            recorded.Channels.Single(channel => channel.ChannelId == "mb-l").DelayMs,
            precision: 6);
    }

    [Fact]
    public void ExportingALabelledCandidateWithoutTheConfirmationIsRefusedWith409()
    {
        var result = WizardEndpoints.ExportSheet(
            new ExportSheetRequest(CandidateId: "2"), Session(), ports: null, solve: Canned);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(409, problem.StatusCode);
        Assert.Equal(WizardEndpoints.CycleSkipConfirmationCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void ExportingAnUnknownCandidateIsRefused()
    {
        var result = WizardEndpoints.ExportSheet(
            new ExportSheetRequest(CandidateId: "no-such-candidate"), Session(), ports: null, solve: Canned);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Equal(WizardEndpoints.ApplyUnknownCandidateCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    [Fact]
    public void ApplyingACandidateWithoutTheLabelAppliesIt()
    {
        var result = WizardEndpoints.ApplyCandidate(
            new ApplyCandidateRequest(CandidateId: "1"), Session(), ports: null, solve: Canned);

        JsonHttpResult<ApplyCandidateDto> success = Assert.IsType<JsonHttpResult<ApplyCandidateDto>>(result.Result);
        ApplyCandidateDto dto = success.Value!;

        Assert.Equal(nameof(CandidateApplicationStatus.Applied), dto.Status);
        Assert.Equal(0, dto.Cycles);
        Assert.NotNull(dto.Sheet);
    }

    [Fact]
    public void ApplyingALabelledCandidateWithoutTheConfirmationIsRefusedWith409()
    {
        var result = WizardEndpoints.ApplyCandidate(
            new ApplyCandidateRequest(CandidateId: "2", ConfirmCycleSkip: false), Session(), ports: null, solve: Canned);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(409, problem.StatusCode);
        Assert.Equal(WizardEndpoints.CycleSkipConfirmationCode, problem.ProblemDetails.Extensions["codigo"]);
        string message = (string)problem.ProblemDetails.Extensions[ApiProblems.MessageKey]!;
        Assert.Contains("Salto de ciclo", message, StringComparison.Ordinal);
        Assert.Contains("ciclo", message, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyingALabelledCandidateWithTheConfirmationAppliesIt()
    {
        var result = WizardEndpoints.ApplyCandidate(
            new ApplyCandidateRequest(CandidateId: "2", ConfirmCycleSkip: true), Session(), ports: null, solve: Canned);

        JsonHttpResult<ApplyCandidateDto> success = Assert.IsType<JsonHttpResult<ApplyCandidateDto>>(result.Result);
        ApplyCandidateDto dto = success.Value!;

        Assert.Equal(nameof(CandidateApplicationStatus.AppliedWithConfirmation), dto.Status);
        Assert.Equal(2, dto.Cycles);
        Assert.True(dto.SubLate);
        Assert.NotNull(dto.Sheet);
    }

    [Fact]
    public void TheAppliedSheetCarriesTheChosenCandidatesShiftAndId()
    {
        // The second candidate shifts the front by 276 ticks (2.76 ms) past the best one; the sheet the user dials must
        // carry that shift, not the best candidate's, and must say which candidate it came from (Req. 21.3).
        var result = WizardEndpoints.ApplyCandidate(
            new ApplyCandidateRequest(CandidateId: "2", ConfirmCycleSkip: true), Session(), ports: null, solve: Canned);

        DspSheetDto sheet = Assert.IsType<JsonHttpResult<ApplyCandidateDto>>(result.Result).Value!.Sheet!;
        Assert.Equal("sol-0123456789abcdef/sub-2/shift276", sheet.Context.CandidateId);

        var rows = sheet.Rows.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        Assert.Equal(1.38 + 2.76, rows["mb-l"].DelayMs, precision: 6);
        Assert.Equal(2.05 + 2.76, rows["tw-l"].DelayMs, precision: 6);
        Assert.Equal("4,14", rows["mb-l"].DelayMsText);
        // The subwoofer stays at 0 ms and takes the candidate's polarity.
        Assert.Equal(0.0, rows["sub"].DelayMs);
        Assert.True(rows["sub"].PolarityDegrees is 0 or 180);

        // The first candidate has no shift, so its sheet is the preset's own.
        DspSheetDto best = Assert.IsType<JsonHttpResult<ApplyCandidateDto>>(
            WizardEndpoints.ApplyCandidate(
                new ApplyCandidateRequest(CandidateId: "1"), Session(), ports: null, solve: Canned).Result).Value!.Sheet!;
        Assert.Equal("sol-0123456789abcdef/sub-1/shift0", best.Context.CandidateId);
        Assert.Equal(1.38, best.Rows.Single(row => row.ChannelId == "mb-l").DelayMs, precision: 6);
    }

    [Fact]
    public void TheRearFillKeepsItsOwnDelayWhenACandidateShiftsTheFront()
    {
        // The candidate's shift belongs to the front block: the rear fill keeps the delay the rear planner gave it
        // (Req. 17), so a rear channel's row is not moved by the candidate the user applied.
        var car = Session().GetSnapshot().Car;
        var rear = new CarSetup(car.ListeningPosition, car.Steering, Array.AsReadOnly(car.Channels.Append(
            new ChannelSetup("rear-l", "Rear L", 8, ChannelRole.Rear, ChannelSide.Left, null)).ToArray()));
        var state = SessionWith(rear);

        DspSheetDto sheet = Assert.IsType<JsonHttpResult<ApplyCandidateDto>>(
            WizardEndpoints.ApplyCandidate(
                new ApplyCandidateRequest(CandidateId: "2", ConfirmCycleSkip: true), state, ports: null, solve: Canned)
            .Result).Value!.Sheet!;

        var rows = sheet.Rows.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        Assert.Equal(1.38 + 2.76, rows["mb-l"].DelayMs, precision: 6);
        Assert.Equal(3.0, rows["rear-l"].DelayMs, precision: 6);
    }

    [Fact]
    public void ApplyingAndExportingTheSameSolutionSearchesOnce()
    {
        int solves = 0;
        WizardEndpoints.Solver counted = (inputs, documents, intent, preset, ports) =>
        {
            solves++;
            return Canned(inputs, documents, intent, preset, ports);
        };
        WizardSessionState state = Session();

        WizardEndpoints.ApplyCandidate(new ApplyCandidateRequest(CandidateId: "1"), state, ports: null, solve: counted);
        Export(new ExportSheetRequest(), state, counted);
        Export(new ExportSheetRequest(), state, counted);

        Assert.Equal(1, solves);
    }

    [Fact]
    public void AnUnknownCandidateIsRefused()
    {
        var result = WizardEndpoints.ApplyCandidate(
            new ApplyCandidateRequest(CandidateId: "no-such-candidate"), Session(), ports: null, solve: Canned);

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(400, problem.StatusCode);
        Assert.Equal(WizardEndpoints.ApplyUnknownCandidateCode, problem.ProblemDetails.Extensions["codigo"]);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The fixture: a project with one round, and a canned solution the routes never search for.
    // ---------------------------------------------------------------------------------------------------------------

    private static ExportSheetDto Export(ExportSheetRequest request, WizardSessionState state) =>
        Export(request, state, Canned);

    private static ExportSheetDto Export(
        ExportSheetRequest request, WizardSessionState state, WizardEndpoints.Solver solve)
    {
        var result = WizardEndpoints.ExportSheet(request, state, ports: null, solve: solve);
        return Assert.IsType<JsonHttpResult<ExportSheetDto>>(result.Result).Value!;
    }

    private static WizardSessionState Session() => SessionWith(car: null);

    /// <summary>A session whose profile verifies both phase laws, so the sheet may carry the controls (Req. 21.5).</summary>
    private static WizardSessionState VerifiedPhaseSession() => SessionWith(car: null, profile: VerifiedPhaseProfile());

    /// <summary>The STEG with both phase laws verified.</summary>
    private static DeviceProfile VerifiedPhaseProfile() => Steg
        .WithFingerprint(
            DeviceFactKeys.RotationLaw,
            new RotationLawFact(RotationLawKind.AllPassAtReference, 2, 1.0, RotationReference.ChannelCrossover, null),
            new FitError(MagnitudeRmsDb: 0.4, MagnitudeMaxDb: 1.2, PhaseRmsDeg: 4.0, PhaseMaxDeg: 9.0))
        .WithFingerprint(
            DeviceFactKeys.AllPassLaw,
            new AllPassLawFact(2, 0.707, 1.0),
            new FitError(MagnitudeRmsDb: 0.4, MagnitudeMaxDb: 1.2, PhaseRmsDeg: 4.0, PhaseMaxDeg: 9.0));

    private static WizardSessionState SessionWith(CarSetup? car, DeviceProfile? profile = null)
    {
        var carSetup = car ?? new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            Array.AsReadOnly(new[]
            {
                new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
                new ChannelSetup("mb-l", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0),
                new ChannelSetup("tw-l", "TW L", 7, ChannelRole.Tweeter, ChannelSide.Left, 95.0)
            }));

        var configs = carSetup.Channels
            .Select(channel => new ChannelConfig(
                channel.ChannelId, 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty))
            .ToArray();

        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null, Array.AsReadOnly(configs));
        var round = new RoundDocument("r1", "v0", 48_000, CaptureSource.Synthetic, DateTimeOffset.UtcNow);
        var document = new ProjectDocument(
            ProjectDocument.CurrentFormatVersion,
            "sheet-endpoint",
            "Folha do endpoint",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            carSetup,
            ProjectMapper.ToProfileState(profile ?? Steg),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[] { version }),
            Rounds: Array.AsReadOnly(new[] { round }),
            Captures: Array.Empty<CaptureDocument>(),
            Variants: Array.Empty<VariantDocument>());

        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(document);
        return state;
    }

    // The canned solve: one preset with three channels and two subwoofer candidates, the second labelled with a
    // two-cycle Salto_de_Ciclo. It never touches the session's captures, which is what lets the route tests stay fast.
    private static WizardSolution Canned(
        WizardInputs inputs, IReadOnlyList<CaptureDocument> documents, PresetIntent intent,
        string? presetConfigVersionId, PlannerPorts? ports)
    {
        var score = new JunctionScore(0.25, 0.8, 0.9, -2.5, -1.5, -1.0, true, -20.0, 80.0, []);
        var preset = new Preset(
            PresetKind.Driver,
            Array.AsReadOnly(new[]
            {
                new SheetRow("sub", "Sub", 0.0, 0.0, true, null, null, null, null, -3.0),
                new SheetRow("mb-l", "MB L", 1.38, 47.36, false, null,
                    null, new FilterSetting(Resonalyze.Dsp.CrossoverFilterFamily.Butterworth, 24, 80), null, -1.5),
                new SheetRow("tw-l", "TW L", 2.05, 70.36, false, null, null,
                    new FilterSetting(Resonalyze.Dsp.CrossoverFilterFamily.LinkwitzRiley, 24, 3_150), null, -2.0),
                new SheetRow("rear-l", "Rear L", 3.0, 102.96, false, null, null, null, null, -6.0)
            }),
            [new JunctionReport("sub-midbass", "Sub ↔ midbass", score, 80.0, 3, PowerSumDb: null)],
            null);

        return new WizardSolution(
            "sol-0123456789abcdef",
            SolveStatus.Solved,
            [preset],
            [Candidate(0, CycleSkip.None), Candidate(276, new CycleSkip(true, 2, true,
                "Salto de ciclo: 2 ciclo(s), sub atrasado em relação ao candidato melhor. Confirme antes de aplicar."))],
            [],
            null,
            [],
            [],
            "Registro de decisões.",
            PresetIntent.NewTuning,
            null,
            inputs.RoundConfigVersionId);
    }

    /// <summary>The same canned solve, with the second candidate carrying a rotation and an all-pass. The session that runs
    /// it verifies both laws, so the applied sheet may carry the controls (Req. 21.5). Both presets are present so the
    /// "Ambos" export test can run without a full solver.</summary>
    private static WizardSolution CannedWithPhase(
        WizardInputs inputs, IReadOnlyList<CaptureDocument> documents, PresetIntent intent,
        string? presetConfigVersionId, PlannerPorts? ports)
    {
        WizardSolution plain = Canned(inputs, documents, intent, presetConfigVersionId, ports);
        var bothPreset = new Preset(
            PresetKind.Both,
            Array.AsReadOnly(new[]
            {
                new SheetRow("sub", "Sub", 0.0, 0.0, true, null, null, null, null, -3.0),
                new SheetRow("mb-l", "MB L", 1.38, 47.36, false, null,
                    null, new FilterSetting(Resonalyze.Dsp.CrossoverFilterFamily.Butterworth, 24, 80), null, -1.5),
                new SheetRow("tw-l", "TW L", 2.05, 70.36, false, null, null,
                    new FilterSetting(Resonalyze.Dsp.CrossoverFilterFamily.LinkwitzRiley, 24, 3_150), null, -2.0),
                new SheetRow("rear-l", "Rear L", 3.0, 102.96, false, null, null, null, null, -6.0)
            }),
            [new JunctionReport("sub-midbass", "Sub ↔ midbass",
                new JunctionScore(0.25, 0.8, 0.9, -2.5, -1.5, -1.0, true, -20.0, 80.0, []), 80.0, 3, PowerSumDb: null)],
            null);

        return plain with
        {
            Presets = [plain.Presets[0], bothPreset],
            SubCandidates =
            [
                Candidate(0, CycleSkip.None),
                Candidate(276, new CycleSkip(true, 2, true,
                    "Salto de ciclo: 2 ciclo(s), sub atrasado em relação ao candidato melhor. Confirme antes de aplicar."),
                    rotation: 15.0, allPass: new AllPassSetting(2, 80, 0.707))
            ]
        };
    }

    private static SubCandidate Candidate(int shiftTicks, CycleSkip skip, double? rotation = null,
        AllPassSetting? allPass = null) => new(
        shiftTicks,
        shiftTicks * 0.01,
        shiftTicks * 0.01 * 34.32,
        false,
        0.0,
        -3.0,
        -1.5,
        0.25,
        0.8,
        0.9,
        -2.5,
        -1.5,
        -1.0,
        true,
        -20.0,
        80.0,
        0.05,
        0.01,
        0.08,
        null,
        [],
        0.0,
        null,
        skip.IsCycleSkip ? [skip] : [],
        0.0,
        0.0,
        rotation,
        0.0,
        allPass,
        0.0,
        []);
}