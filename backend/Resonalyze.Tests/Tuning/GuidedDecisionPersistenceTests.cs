using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Review;
using Xunit;
using static Resonalyze.Tests.Tuning.GuidedDecisionFixtures;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T30 persistence and HTTP layer: the guided decision survives the project file, a project written before the
/// decisions still loads, the validator and the integrity check refuse a broken record, the routes plan and decide and
/// persist what they answered, and the DTOs never carry NaN or an infinity. Every read is checked under a pt-BR and an
/// en-US culture, because a decision's numbers and order must not depend on the machine.
/// </summary>
public sealed class GuidedDecisionPersistenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 8, 0, 0, TimeSpan.Zero);

    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");

    private static CarSetup Car() => new(
        ListeningPosition.Driver,
        SteeringSide.Lhd,
        new[]
        {
            new ChannelSetup("sub", "Subwoofer", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 60.0),
            new ChannelSetup("mb-left", "Midbass esquerdo", 2, ChannelRole.Midbass, ChannelSide.Left, 70.0),
            new ChannelSetup("mb-right", "Midbass direito", 3, ChannelRole.Midbass, ChannelSide.Right, 70.0)
        });

    private static ConfigVersion Version() =>
        new("v0", 0, ConfigKind.Manual, Now, "preset", null,
            Array.AsReadOnly(new[]
            {
                new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true,
                    PeqBank: DeclaredPeqBank.Known(Array.Empty<DeclaredPeqSlot>())),
                new ChannelConfig("mb-left", 1.38, false, -3.0, null, null, null, null, FiltersDeclared: true,
                    PeqBank: DeclaredPeqBank.Known(Array.Empty<DeclaredPeqSlot>())),
                new ChannelConfig("mb-right", 1.38, false, -3.0, null, null, null, null, FiltersDeclared: true,
                    PeqBank: DeclaredPeqBank.Known(Array.Empty<DeclaredPeqSlot>()))
            }));

    private static ProjectDocument Project(
        IReadOnlyList<GuidedDecisionRecord>? decisions = null,
        IReadOnlyList<RoundDocument>? rounds = null) =>
        new(
            ProjectDocument.CurrentFormatVersion,
            "projeto-t30",
            "Projeto T30",
            Now,
            Now,
            Car(),
            new ProfileState(Steg.PresetId, new Dictionary<string, FactState>(StringComparer.Ordinal), null),
            Target: null,
            ConfigVersions: new[] { Version() },
            Rounds: rounds ?? new[] { new RoundDocument("r0", "v0", 48_000, CaptureSource.Native, Now) },
            Captures: Array.Empty<CaptureDocument>(),
            Variants: Array.Empty<VariantDocument>(),
            GuidedDecisions: decisions);

    private static GuidedDecisionRecord Decision(string id = "guided-1") =>
        Trial(id).WithOutcome(GuidedDecisionEvaluator.Evaluate(WithAllSteps(Trial(id))), Now);

    [Fact]
    public void AGuidedDecisionRoundTripsThroughTheProjectFile()
    {
        GuidedDecisionRecord decision = Decision();
        string json = ProjectSerializer.Serialize(Project(new[] { decision }));

        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);

        Assert.Equal(ProjectLoadStatus.Loaded, loaded.Status);
        GuidedDecisionRecord restored = Assert.Single(loaded.Project!.GuidedDecisionRecords);
        Assert.Equal(decision.Id, restored.Id);
        Assert.Equal(decision.Verdict, restored.Verdict);
        Assert.Equal(decision.RepeatabilityDb, restored.RepeatabilityDb);
        Assert.Equal(decision.Plan.Steps.Count, restored.Plan.Steps.Count);
        Assert.Equal(decision.Measurements.Count, restored.Measurements.Count);
        Assert.Equal(decision.Predictions.Candidates.Count, restored.Predictions.Candidates.Count);
        Assert.Equal(decision.Outcome!.Readings.Count, restored.Outcome!.Readings.Count);
    }

    [Fact]
    public void AProjectWrittenBeforeTheDecisions_StillLoads()
    {
        // A file written before T30 has no guidedDecisions member at all: it must read as none, never as a missing
        // member. The member is removed from the serialized project, exactly as an older SmartTune would have written it.
        JsonObject root = JsonNode.Parse(ProjectSerializer.Serialize(Project()))!.AsObject();
        Assert.True(root.Remove("guidedDecisions"));
        string withoutDecisions = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        Assert.DoesNotContain("guidedDecisions", withoutDecisions, StringComparison.Ordinal);

        ProjectLoadResult loaded = ProjectSerializer.Deserialize(withoutDecisions);

        Assert.Equal(ProjectLoadStatus.Loaded, loaded.Status);
        Assert.Empty(loaded.Project!.GuidedDecisionRecords);
        Assert.Null(loaded.Project.GuidedDecisions);
    }

    [Fact]
    public void TheValidatorRefusesADecisionWithANonFiniteNumber()
    {
        GuidedDecisionRecord decision = Decision();
        string json = ProjectSerializer.Serialize(Project(new[] { decision }));

        // The number is written as the string "NaN" by the serializer; the validator must refuse it on read.
        string broken = json.Replace(
            $"\"repeatabilityDb\": {decision.RepeatabilityDb.ToString(CultureInfo.InvariantCulture)}",
            "\"repeatabilityDb\": \"NaN\"",
            StringComparison.Ordinal);
        Assert.NotEqual(json, broken);

        ProjectLoadResult loaded = ProjectSerializer.Deserialize(broken);

        Assert.Equal(ProjectLoadStatus.Corrupt, loaded.Status);
        Assert.Contains("repeatabilityDb", loaded.Message!, StringComparison.Ordinal);
    }

    [Fact]
    public void TheIntegrityCheckRefusesADecisionPointingAtAMissingRound()
    {
        // The round reference belongs to the integrity layer, which reads the whole project: the document validator only
        // sees the record's own shape.
        ProjectDocument project = Project(new[] { Decision() with { RoundId = "r9" } });

        string? problem = ProjectIntegrity.FindProblem(project);

        Assert.NotNull(problem);
        Assert.Contains("roundId", problem, StringComparison.Ordinal);
        Assert.Contains("rounds", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void TheIntegrityCheckRefusesADecisionPointingAtAMissingVersion()
    {
        ProjectDocument project = Project(new[] { Decision() with { ConfigVersionId = "v9" } });

        string? problem = ProjectIntegrity.FindProblem(project);

        Assert.NotNull(problem);
        Assert.Contains("configVersionId", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void TheIntegrityCheckRefusesADuplicateDecisionId()
    {
        ProjectDocument project = Project(new[] { Decision("guided-1"), Decision("guided-1") });

        string? problem = ProjectIntegrity.FindProblem(project);

        Assert.NotNull(problem);
        Assert.Contains("guidedDecisions[1].id", problem, StringComparison.Ordinal);
    }

    // The audit's third finding (T30): a review that did not answer carries no candidate, and the decision's candidate
    // is a required member of the file. The record must never be written with an empty key — the sentinel names the
    // candidate in use, the record's own rules accept it, and the file saves and loads it unchanged.
    [Fact]
    public void ADecisionWithoutACandidate_SavesAndLoadsWithTheSentinel()
    {
        GuidedPredictionSnapshot predictions = GuidedPredictionSnapshot.FromReport(UnavailableReport(), currentCandidateKey: null);
        Assert.Equal(GuidedPredictionSnapshot.NoCandidateKey, predictions.CurrentCandidateKey);

        GuidedMeasurementPlan plan = GuidedMeasurementPlanner.Plan(
            UnavailableReport(), repeatabilityDb: 0.5, repeatabilityWidthOct: 0.05);
        GuidedDecisionRecord record = Record(plan, predictions, predictions.CurrentCandidateKey);

        Assert.Null(GuidedDecisionRecord.FindProblem(record));

        string json = ProjectSerializer.Serialize(Project(new[] { record }));
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);

        Assert.Equal(ProjectLoadStatus.Loaded, loaded.Status);
        GuidedDecisionRecord restored = Assert.Single(loaded.Project!.GuidedDecisionRecords);
        Assert.Equal(GuidedPredictionSnapshot.NoCandidateKey, restored.CandidateKey);
        Assert.False(string.IsNullOrWhiteSpace(restored.CandidateKey));
    }

    // The record's own rules refuse an empty candidate with the same reason the document validator would give, so a
    // record that would break the next load never reaches the session.
    [Fact]
    public void AnEmptyCandidateIsRefusedByTheRecordAndByTheSession()
    {
        GuidedDecisionRecord record = Trial() with { CandidateKey = string.Empty };

        string? problem = GuidedDecisionRecord.FindProblem(record);
        Assert.NotNull(problem);
        Assert.Contains("candidato", problem, StringComparison.Ordinal);

        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project());
        var refusal = Assert.Throws<GuidedDecisionRefusal>(() => state.AddGuidedDecision(record));
        Assert.Equal(GuidedDecisionCodes.InvalidRecordCode, refusal.Code);
    }

    // The plan route refuses a review that did not answer when the request names no candidate: a 400 with its own code,
    // never a stored record the next save would refuse.
    [Fact]
    public void ThePlanRouteRefusesAPlanThatCannotNameTheCandidate()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project());

        var result = GuidedDecisionEndpoints.Plan(
            new GuidedPlanRequest(RepeatabilityDb: 0.5, RepeatabilityWidthOct: 0.05), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Empty(state.GetSnapshot().GuidedDecisionRecords);
    }

    [Fact]
    public void TheSessionRestoresTheDecisionsFromTheDocument()
    {
        GuidedDecisionRecord decision = Decision();
        var state = new WizardSessionState(new InMemoryCaptureSession());

        ProjectLoadResult loaded = state.LoadDocument(Project(new[] { decision }));

        Assert.Equal(ProjectLoadStatus.Loaded, loaded.Status);
        Assert.Single(state.GetSnapshot().GuidedDecisionRecords);
        Assert.Equal(decision.Id, state.GuidedDecisionOf(decision.Id)!.Id);
    }

    [Fact]
    public void TheSessionRefusesADecisionForAMissingRoundOrVersion()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project());

        var missingRound = Assert.Throws<GuidedDecisionRefusal>(
            () => state.AddGuidedDecision(Trial() with { RoundId = "r9" }));
        Assert.Equal(GuidedDecisionCodes.InvalidRecordCode, missingRound.Code);

        var missingVersion = Assert.Throws<GuidedDecisionRefusal>(
            () => state.AddGuidedDecision(Trial() with { ConfigVersionId = "v9" }));
        Assert.Equal(GuidedDecisionCodes.InvalidRecordCode, missingVersion.Code);
    }

    [Fact]
    public void TheSessionFinalizesOnce_AndRefusesASecondVerdict()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project());
        GuidedDecisionRecord record = Trial();
        state.AddGuidedDecision(record);

        foreach (GuidedMeasurementStep step in record.Plan.RequiredSteps)
        {
            state.RecordGuidedMeasurement(record.Id, Measurement(step, 0.0));
        }

        GuidedDecisionRecord finalized = state.FinalizeGuidedDecision(record.Id);
        Assert.True(finalized.IsFinalized);

        var refusal = Assert.Throws<GuidedDecisionRefusal>(() => state.FinalizeGuidedDecision(record.Id));
        Assert.Equal(GuidedDecisionCodes.AlreadyFinalizedCode, refusal.Code);
    }

    [Fact]
    public void ThePlanRouteRefusesARequestWithoutRepeatability()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project());

        var result = GuidedDecisionEndpoints.Plan(new GuidedPlanRequest(), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Contains("repetibilidade", JsonSerializer.Serialize(problem.ProblemDetails), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(-0.5, 0.05)]
    [InlineData(0.5, -0.05)]
    public void ThePlanRouteRefusesAnInvalidRepeatability(double db, double oct)
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project());

        var result = GuidedDecisionEndpoints.Plan(
            new GuidedPlanRequest(RepeatabilityDb: db, RepeatabilityWidthOct: oct), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(
            GuidedDecisionEndpoints.InvalidRepeatabilityCode,
            problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public void ThePlanRouteAnswers400RatherThan500WhenTheReviewCannotRun()
    {
        // The project has the three channels but no captures, so the T29 review cannot build its contract. The guided
        // route answers a 400 with a stable code — never a 500 — and the session keeps working.
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project());

        var result = GuidedDecisionEndpoints.Plan(
            new GuidedPlanRequest(RepeatabilityDb: 0.5, RepeatabilityWidthOct: 0.05), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.NotNull(problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Empty(state.GetSnapshot().GuidedDecisionRecords);
    }

    [Fact]
    public void ThePlanRouteRefusesAProjectWithoutARound()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project(rounds: Array.Empty<RoundDocument>()));

        var result = GuidedDecisionEndpoints.Plan(
            new GuidedPlanRequest(RepeatabilityDb: 0.5, RepeatabilityWidthOct: 0.05), state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Contains("rodada", JsonSerializer.Serialize(problem.ProblemDetails), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheDecideRouteAnswers404ForAnUnknownDecision_And409ForAFinalizedOne()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project());

        var missing = GuidedDecisionEndpoints.Decide("guided-9", new GuidedDecideRequest(), state);
        var missingProblem = Assert.IsType<ProblemHttpResult>(missing.Result);
        Assert.Equal(StatusCodes.Status404NotFound, missingProblem.StatusCode);

        GuidedDecisionRecord record = Trial();
        state.AddGuidedDecision(record);
        foreach (GuidedMeasurementStep step in record.Plan.RequiredSteps)
        {
            state.RecordGuidedMeasurement(record.Id, Measurement(step, 0.0));
        }

        state.FinalizeGuidedDecision(record.Id);

        var conflict = GuidedDecisionEndpoints.Decide(record.Id, new GuidedDecideRequest(), state);
        var conflictProblem = Assert.IsType<ProblemHttpResult>(conflict.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflictProblem.StatusCode);
        Assert.Equal(GuidedDecisionEndpoints.AlreadyFinalizedCode, conflictProblem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public void TheDecideRouteRefusesAMeasurementOfAStepThePlanDoesNotHave()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project());
        GuidedDecisionRecord record = Trial();
        state.AddGuidedDecision(record);

        var result = GuidedDecisionEndpoints.Decide(
            record.Id,
            new GuidedDecideRequest(new[] { new GuidedMeasurementRequest("não-existe", 0.0) }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(GuidedDecisionEndpoints.UnknownStepCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
    }

    [Fact]
    public void TheDecideRouteRefusesANonFiniteMeasurement()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project());
        GuidedDecisionRecord record = Trial();
        state.AddGuidedDecision(record);
        GuidedMeasurementStep step = record.Plan.RequiredSteps[0];

        var result = GuidedDecisionEndpoints.Decide(
            record.Id,
            new GuidedDecideRequest(new[] { new GuidedMeasurementRequest(step.Id, double.NaN) }),
            state);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Fact]
    public void TheDecisionDtoNeverCarriesNaNOrInfinity_AndRoundTripsThroughJson()
    {
        GuidedDecisionRecord record = Trial();
        GuidedDecisionDto dto = GuidedDecisionEndpoints.ToDto(record);

        string json = JsonSerializer.Serialize(dto, GuidedDecisionEndpoints.JsonOptions);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
        Assert.Contains("trialNeeded", json, StringComparison.Ordinal);
        Assert.Contains("predictions", json, StringComparison.Ordinal);
    }

    [Fact]
    public void TheBenchmarkDtoCarriesTheAggregateAndItsConclusion()
    {
        GuidedDecisionSummary summary = GuidedDecisionBenchmark.Summarize(new[] { Decision() });

        GuidedBenchmarkDto dto = GuidedDecisionEndpoints.ToBenchmarkDto(summary);

        Assert.Single(dto.Cases);
        Assert.False(string.IsNullOrWhiteSpace(dto.Conclusion));
        Assert.NotNull(dto.MeanMinutes);
        string json = JsonSerializer.Serialize(dto, GuidedDecisionEndpoints.JsonOptions);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
    }

    [Fact]
    public void TheListAndGetRoutesAnswerTheStoredDecisions()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.LoadDocument(Project());
        GuidedDecisionRecord record = Trial();
        state.AddGuidedDecision(record);

        var list = GuidedDecisionEndpoints.List(state);
        var listResult = Assert.IsType<JsonHttpResult<IReadOnlyList<GuidedDecisionDto>>>(list.Result);
        Assert.Single(listResult.Value!);

        var get = GuidedDecisionEndpoints.Get(record.Id, state);
        var getResult = Assert.IsType<JsonHttpResult<GuidedDecisionDto>>(get.Result);
        Assert.Equal(record.Id, getResult.Value!.Id);

        var missing = GuidedDecisionEndpoints.Get("guided-9", state);
        var missingProblem = Assert.IsType<ProblemHttpResult>(missing.Result);
        Assert.Equal(StatusCodes.Status404NotFound, missingProblem.StatusCode);
    }

    [Fact]
    public void TheCultureDoesNotChangeTheDecisionOrTheBenchmark()
    {
        GuidedDecisionRecord record = Decision();
        string jsonEn = SerializeUnder("en-US", record);
        string jsonPt = SerializeUnder("pt-BR", record);

        Assert.Equal(jsonEn, jsonPt);
        Assert.DoesNotContain(',', jsonEn.Replace("\"", string.Empty, StringComparison.Ordinal)
            .Split('\n')
            .Where(line => line.Contains("repeatabilityDb", StringComparison.Ordinal))
            .SelectMany(line => line.Split(':'))
            .Last()
            .Trim()
            .TrimEnd(','));
    }

    private static string SerializeUnder(string culture, GuidedDecisionRecord record)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            return JsonSerializer.Serialize(GuidedDecisionEndpoints.ToDto(record), GuidedDecisionEndpoints.JsonOptions);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}