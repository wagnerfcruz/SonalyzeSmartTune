using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Copilot;
using Resonalyze.Tuning.Audit;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T27.1 domain: the deterministic context is built from the real reports, every reading carries its unit and every
/// piece of evidence a stable id, and the validator refuses a stale revision, an unknown evidence and an opinion without a
/// hypothesis or a discriminating test — each with its own stable code and the reason in Portuguese.
/// </summary>
public sealed class CopilotContractTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheRevisionIsStableAndChangesWithTheSession()
    {
        ProjectDocument project = CopilotFixtures.Project();

        string first = CopilotSessionRevision.Of(project);
        string second = CopilotSessionRevision.Of(project);
        string other = CopilotSessionRevision.Of(project with { Name = "Outro nome" });

        Assert.Equal(first, second);
        Assert.NotEqual(first, other);
        Assert.Equal(32, first.Length);
        Assert.All(first, character => Assert.True(char.IsAsciiHexDigitLower(character)));
    }

    [Fact]
    public void TheContextCarriesEvidenceWithUnitsAndStableIds()
    {
        ProjectDocument project = CopilotFixtures.Project();
        CopilotContext context = CopilotContextBuilder.Build(project, CopilotMode.Offline);

        Assert.Equal(CopilotSessionRevision.Of(project), context.SessionRevisionId);
        Assert.Equal(CopilotMode.Offline, context.Mode);
        Assert.Equal("copiloto", context.ProjectId);
        Assert.NotEmpty(context.Values);
        Assert.All(context.Values, value => Assert.False(string.IsNullOrWhiteSpace(value.Unit)));

        // The two builds of the same session list the evidence in the same order and with the same ids.
        CopilotContext again = CopilotContextBuilder.Build(project, CopilotMode.Offline);
        Assert.Equal(
            context.Evidence.Select(evidence => evidence.EvidenceId),
            again.Evidence.Select(evidence => evidence.EvidenceId));
        Assert.All(context.Evidence, evidence =>
        {
            Assert.False(string.IsNullOrWhiteSpace(evidence.EvidenceId));
            Assert.False(string.IsNullOrWhiteSpace(evidence.Summary));
            Assert.All(evidence.Readings, reading => Assert.False(string.IsNullOrWhiteSpace(reading.Unit)));
        });
    }

    [Fact]
    public void AQuantityRefusesNonFiniteReadings()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => CopilotQuantity.Read("erro", "erro", double.NaN, "dB"));

        CopilotQuantity unavailable = CopilotQuantity.Unavailable("erro", "erro", "dB", "não medido");
        Assert.False(unavailable.IsAvailable);
        Assert.Equal("não medido", unavailable.Reason);
    }

    [Fact]
    public void AnOpinionOfAnotherRevisionIsRefusedAsStale()
    {
        CopilotContext context = CopilotContextBuilder.Build(CopilotFixtures.Project(), CopilotMode.Copilot);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context) with { SessionRevisionId = "outra-revisao" };

        CopilotRefusal refusal = Assert.IsType<CopilotRefusal>(CopilotOpinionValidator.FindProblem(opinion, context));

        Assert.Equal(CopilotRefusal.StaleRevisionCode, refusal.Code);
        Assert.Contains("revisão", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(409, refusal.StatusCode);
    }

    [Fact]
    public void AnOpinionCitingAnUnknownEvidenceIsRefused()
    {
        CopilotContext context = CopilotContextBuilder.Build(CopilotFixtures.Project(), CopilotMode.Copilot);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context) with { EvidenceIds = new[] { "verification.sum.inexistente" } };

        CopilotRefusal refusal = Assert.IsType<CopilotRefusal>(CopilotOpinionValidator.FindProblem(opinion, context));

        Assert.Equal(CopilotRefusal.UnknownEvidenceCode, refusal.Code);
        Assert.Contains("verification.sum.inexistente", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnObservationOverAnUnknownEvidenceIsAlsoRefused()
    {
        // The citation travels through the observation too, not only through the explicit list: an opinion that reads a
        // number from evidence it did not name is exactly what the contract forbids.
        CopilotContext context = CopilotContextBuilder.Build(CopilotFixtures.Project(), CopilotMode.Copilot);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context) with
        {
            Observations = new[]
            {
                new CopilotObservation("perceptual.s1.fantasma", CopilotQuantity.Read("vitórias", "vitórias", 3, "ficha"))
            }
        };

        CopilotRefusal refusal = Assert.IsType<CopilotRefusal>(CopilotOpinionValidator.FindProblem(opinion, context));

        Assert.Equal(CopilotRefusal.UnknownEvidenceCode, refusal.Code);
    }

    [Fact]
    public void AnOpinionOfAnUnknownCandidateOrBaseIsRefused()
    {
        CopilotContext context = CopilotContextBuilder.Build(CopilotFixtures.Project(), CopilotMode.Copilot);

        CopilotRefusal baseRefusal = Assert.IsType<CopilotRefusal>(
            CopilotOpinionValidator.FindProblem(CopilotFixtures.Opinion(context) with { BaseId = "v9" }, context));
        Assert.Equal(CopilotRefusal.UnknownCandidateCode, baseRefusal.Code);

        CopilotRefusal candidateRefusal = Assert.IsType<CopilotRefusal>(
            CopilotOpinionValidator.FindProblem(
                CopilotFixtures.Opinion(context) with { CandidateIds = new[] { "variante-fantasma" } }, context));
        Assert.Equal(CopilotRefusal.UnknownCandidateCode, candidateRefusal.Code);
        Assert.Contains("variante-fantasma", candidateRefusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOpinionWithoutAHypothesisOrATestIsRefused()
    {
        CopilotContext context = CopilotContextBuilder.Build(CopilotFixtures.Project(), CopilotMode.Copilot);

        CopilotRefusal noHypothesis = Assert.IsType<CopilotRefusal>(
            CopilotOpinionValidator.FindProblem(CopilotFixtures.Opinion(context) with { Hypothesis = "  " }, context));
        Assert.Equal(CopilotRefusal.NoHypothesisCode, noHypothesis.Code);

        CopilotRefusal noTest = Assert.IsType<CopilotRefusal>(
            CopilotOpinionValidator.FindProblem(CopilotFixtures.Opinion(context) with { DiscriminatingTest = "" }, context));
        Assert.Equal(CopilotRefusal.NoDiscriminatingTestCode, noTest.Code);
    }

    [Fact]
    public void AReviewMustComeFromADifferentSeatAndDisputeCitedEvidence()
    {
        CopilotContext context = CopilotContextBuilder.Build(CopilotFixtures.Project(), CopilotMode.CopilotWithReviewer);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context);
        string cited = opinion.CitedEvidenceIds()[0];

        CopilotReview sameSeat = CopilotFixtures.Review(opinion, CopilotReviewVerdict.Agrees) with
        {
            Provenance = CopilotFixtures.Provenance(CopilotRole.Reviewer) with
            {
                Provider = opinion.Provenance.Provider,
                Model = opinion.Provenance.Model,
                SessionRevisionId = context.SessionRevisionId
            }
        };
        Assert.Equal(
            CopilotRefusal.InvalidCode,
            Assert.IsType<CopilotRefusal>(CopilotOpinionValidator.FindProblem(sameSeat, opinion, context)).Code);

        CopilotReview foreignEvidence = CopilotFixtures.Review(opinion, CopilotReviewVerdict.Disagrees) with
        {
            DisputedEvidenceIds = new[] { "audit.inexistente.linha" }
        };
        Assert.Equal(
            CopilotRefusal.UnknownEvidenceCode,
            Assert.IsType<CopilotRefusal>(CopilotOpinionValidator.FindProblem(foreignEvidence, opinion, context)).Code);

        CopilotReview valid = CopilotFixtures.Review(opinion, CopilotReviewVerdict.Disagrees) with
        {
            DisputedEvidenceIds = new[] { cited }
        };
        Assert.Null(CopilotOpinionValidator.FindProblem(valid, opinion, context));
    }

    [Fact]
    public void TheAcceptedOpinionRoundTripsThroughTheProjectFile()
    {
        ProjectDocument project = CopilotFixtures.Project();
        CopilotContext context = CopilotContextBuilder.Build(project, CopilotMode.CopilotWithReviewer);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context);
        CopilotReview review = CopilotFixtures.Review(opinion, CopilotReviewVerdict.Agrees);

        var state = new CopilotProjectState(
            CopilotFixtures.Configuration(CopilotMode.CopilotWithReviewer),
            new[] { new CopilotAcceptedOpinion(opinion, review, Now, context.Evidence.Select(e => e.EvidenceId).ToArray()) });

        ProjectDocument withCopilot = project with { Copilot = state };
        string json = ProjectSerializer.Serialize(withCopilot);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);

        Assert.True(loaded.IsLoaded, loaded.Message);
        CopilotAcceptedOpinion restored = Assert.Single(loaded.Project!.CopilotState.Accepted);
        Assert.Equal(context.SessionRevisionId, restored.Opinion.SessionRevisionId);
        Assert.Equal(opinion.Hypothesis, restored.Opinion.Hypothesis);
        Assert.Equal(opinion.DiscriminatingTest, restored.Opinion.DiscriminatingTest);
        Assert.Equal(CopilotRole.Reviewer, restored.Review!.Provenance.Role);
        Assert.Equal(CopilotProviders.OpenAiCompatibleId, restored.Opinion.Provenance.Provider);
        Assert.Equal("revisor-gpt", restored.Review.Provenance.Model);
    }

    [Fact]
    public void AProjectWrittenBeforeTheCopilotStillLoads()
    {
        ProjectDocument project = CopilotFixtures.Project();
        JsonObject root = JsonNode.Parse(ProjectSerializer.Serialize(project))!.AsObject();
        Assert.True(root.Remove("copilot"));

        ProjectLoadResult loaded = ProjectSerializer.Deserialize(root.ToJsonString());

        Assert.True(loaded.IsLoaded, loaded.Message);
        Assert.Null(loaded.Project!.Copilot);
        Assert.Equal(CopilotMode.Offline, loaded.Project.CopilotState.Configuration.Mode);
        Assert.Empty(loaded.Project.CopilotState.Accepted);
    }

    [Fact]
    public void AnOpinionCitingEvidenceOutsideItsRecordedContextIsRefusedOnWrite()
    {
        ProjectDocument project = CopilotFixtures.Project();
        CopilotContext context = CopilotContextBuilder.Build(project, CopilotMode.Copilot);
        CopilotOpinion opinion = CopilotFixtures.Opinion(context);

        // The recorded context claims a single evidence id the opinion does not cite; the file's own integrity rule refuses
        // an opinion whose citation is not among what its context recorded.
        var state = new CopilotProjectState(
            CopilotFixtures.Configuration(CopilotMode.Copilot),
            new[] { new CopilotAcceptedOpinion(opinion, null, Now, new[] { "outra.evidencia" }) });

        ProjectDocument withCopilot = project with { Copilot = state };

        string? problem = ProjectIntegrity.FindProblem(withCopilot);
        Assert.NotNull(problem);
        Assert.Contains("evidência", problem, StringComparison.Ordinal);

        // The content rule is the one a save and a load both run through the repository, so the project is refused there
        // instead of being written with a citation nothing recorded.
        var repository = new ProjectRepository("/projetos", new RefusingFileSystem());
        ProjectSaveResult saved = repository.Save(withCopilot);
        Assert.False(saved.IsSaved);
        Assert.Equal(ProjectRepository.InvalidContentCode, saved.Code);
        Assert.Contains("evidência", saved.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDtoNeverCarriesNonFiniteNumbersOrACredential()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(CopilotFixtures.Project()).IsLoaded);

        var secrets = new InMemoryCopilotSecretStore();
        Assert.True(secrets.TryStore(CopilotProviders.OpenAiCompatibleId, "sk-segredo-que-nao-pode-vazar", out _));

        CopilotConfigDto config = Assert.IsType<JsonHttpResult<CopilotConfigDto>>(
            CopilotEndpoints.GetConfig(state)).Value!;

        string json = JsonSerializer.Serialize(config, CopilotEndpoints.JsonOptions);
        Assert.DoesNotContain("sk-segredo", json, StringComparison.Ordinal);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
        Assert.False(config.Primary.RequiresCredential);
    }

    [Fact]
    public void TheContextAndItsDtoAreIdenticalUnderBothCultures()
    {
        ProjectDocument project = CopilotFixtures.Project();
        CultureInfo original = CultureInfo.CurrentCulture;
        string english;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            english = JsonSerializer.Serialize(
                CopilotEndpoints.BuildContext(CopilotFixtures.Snapshot(project), CopilotMode.Offline), CopilotEndpoints.JsonOptions);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }

        string portuguese;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
            portuguese = JsonSerializer.Serialize(
                CopilotEndpoints.BuildContext(CopilotFixtures.Snapshot(project), CopilotMode.Offline), CopilotEndpoints.JsonOptions);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }

        Assert.Equal(english, portuguese);
    }

    [Fact]
    public void TheContextConsumesTheVerificationAndAuditReports()
    {
        var verification = new VerificationReport(
            Passed: false,
            Context: new VerificationContext(
                "NewTuning", null, "r1", "v0", "v1", null),
            Sums: new[]
            {
                new SumComparison(
                    SumKind.System,
                    ChannelOrGroupId: null,
                    MemberChannelIds: new[] { "sub", "mb-l" },
                    PointId: "p5",
                    Bands: new[]
                    {
                        new SumBand("grave", RmsErrorDb: 2.5, PredictedDipDb: -3.0, MeasuredDipDb: -1.0, ArrivalDifferenceMs: 0.3, Bins: 24),
                        new SumBand("mid-tweeter", RmsErrorDb: null, PredictedDipDb: null, MeasuredDipDb: null, ArrivalDifferenceMs: null, Bins: 0)
                    },
                    WorstRmsErrorDb: 2.5,
                    MeasuredArrivalMs: 12.4,
                    MeasurementId: "soma-sistema")
            },
            Causes: new[]
            {
                new CauseHypothesis(CauseKind.Polarity, "sub", "Polaridade do subwoofer invertida.", 0.72, 2.5, 0.7)
            },
            Ab: Array.Empty<AbVariant>());

        var audit = new AuditReport(
            "Projeto do copiloto, r1",
            new[]
            {
                new AuditSection(
                    "symmetry",
                    "Simetria",
                    AuditStatus.Warning,
                    new[]
                    {
                        new AuditItem(
                            "levelSpreadDb",
                            "Diferença de nível entre lados",
                            SheetMetric.Read("levelSpreadDb", "Diferença de nível", "dB", 1.4),
                            "O lado esquerdo lê 1,4 dB acima do direito no ponto p5.")
                    })
            })
        {
            BaseConfigVersionId = "v1",
            Condition = new SheetCondition("r1", "p5", null, "soma prevista")
        };

        CopilotContext context = CopilotContextBuilder.Build(
            CopilotFixtures.Project(), CopilotMode.Copilot, verification, audit);

        Assert.Contains(context.Evidence, item => item.EvidenceId == "verification.sum.System");
        Assert.Contains(context.Evidence, item => item.EvidenceId == "verification.sum.System.band.grave");
        Assert.Contains(context.Evidence, item => item.EvidenceId == "verification.sum.System.band.mid-tweeter");
        Assert.Contains(context.Evidence, item => item.EvidenceId == "verification.cause.Polarity.sub");
        Assert.Contains(context.Evidence, item => item.EvidenceId == "audit.symmetry.levelSpreadDb");

        // The unreadable band is stated as unavailable, never as a 0 dB error.
        CopilotEvidence unreadable = context.Evidence.First(
            item => item.EvidenceId == "verification.sum.System.band.mid-tweeter");
        CopilotQuantity error = unreadable.Readings.First(reading => reading.Key == "rmsError");
        Assert.False(error.IsAvailable);
        Assert.NotNull(error.Reason);

        // Every reading keeps its unit; the band of the junction is stated in Hz from the class itself.
        CopilotEvidence grave = context.Evidence.First(item => item.EvidenceId == "verification.sum.System.band.grave");
        Assert.Equal("grave", grave.Band!.Name);
        Assert.Equal(35.0, grave.Band.LowHz!.Value, 3);
        Assert.Equal(200.0, grave.Band.HighHz!.Value, 3);

        // The base is the applied version the verification compared against, and the point travels with the evidence.
        Assert.Equal("v1", context.BaseId);
        Assert.Contains("p5", context.PointIds);
        Assert.Equal("r1", context.RoundId);
    }

    // A file system that refuses every write: the repository's own content check must fire before anything reaches it.
    private sealed class RefusingFileSystem : IProjectFileSystem
    {
        public void CreateDirectory(string path) => throw new IOException("não deveria gravar");

        public void WriteAllTextDurably(string path, string contents) => throw new IOException("não deveria gravar");

        public void Move(string sourcePath, string destinationPath) => throw new IOException("não deveria gravar");

        public void DeleteFile(string path)
        {
        }

        public string ReadAllText(string path) => throw new FileNotFoundException("não encontrado", path);

        public IReadOnlyList<ProjectFileEntry> EnumerateFiles(string directory, string searchPattern) =>
            Array.Empty<ProjectFileEntry>();
    }
}
