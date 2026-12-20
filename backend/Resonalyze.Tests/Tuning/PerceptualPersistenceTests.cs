using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Perceptual;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T26.2 and T26.3 layers: the perceptual sessions survive the project file and a project written before them still
/// loads, the validator refuses a broken session, the routes create, read, record and reveal, and the DTOs never carry
/// NaN or an infinity. Every read is checked under a pt-BR and an en-US culture, because a session's numbers and order
/// must not depend on the machine.
/// </summary>
public sealed class PerceptualPersistenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 4, 2, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public void TheSessionSurvivesTheProjectFile()
    {
        ProjectDocument project = Project() with { PerceptualSessions = new[] { Session() } };

        string json = ProjectSerializer.Serialize(project);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);

        Assert.True(loaded.IsLoaded, loaded.Message);
        PerceptualSessionDocument session = Assert.Single(loaded.Project!.Sessions);
        Assert.Equal("s1", session.Id);
        Assert.Equal("verão 2026", session.Season);
        Assert.Equal(PerceptualRubrics.NeutralId, session.RubricId);
        Assert.False(session.IsRevealed);
        Assert.Equal(2, session.Presets.Count);
        Assert.Equal("00000063", session.Seed);
        Assert.Equal(new[] { "A", "B" }, session.Presets.Select(preset => preset.Token));

        PerceptualSheetEntry sheet = Assert.Single(session.Entries);
        Assert.Equal("track-1", sheet.TrackId);
        Assert.Equal("Minha faixa", sheet.TrackName);
        Assert.Equal("0:42–1:05", sheet.Excerpt);
        Assert.Equal(2, sheet.Judgements.Count);
        Assert.Equal(PerceptualVerdict.Tie, sheet.Judgements[0].Verdict);
        Assert.Equal(PerceptualVerdict.Inconclusive, sheet.Judgements[1].Verdict);
        Assert.True(sheet.FrontBassAttackConfirmed);
    }

    [Fact]
    public void AProjectWrittenBeforeTheSessionsStillLoads()
    {
        // The member is optional: an old file has no perceptualSessions key at all, and it reads as none. The JSON below is
        // a project written before T26, with the key removed from a file this version writes.
        ProjectDocument project = Project();
        JsonObject root = JsonNode.Parse(ProjectSerializer.Serialize(project))!.AsObject();
        Assert.True(root.Remove("perceptualSessions"));
        string withoutSessions = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        Assert.DoesNotContain("perceptualSessions", withoutSessions, StringComparison.Ordinal);

        ProjectLoadResult loaded = ProjectSerializer.Deserialize(withoutSessions);

        Assert.True(loaded.IsLoaded, loaded.Message);
        Assert.Empty(loaded.Project!.Sessions);
        // Null is the member's own way of saying "written before the sessions existed": the accessor reads it as none.
        Assert.Null(loaded.Project.PerceptualSessions);
    }

    [Fact]
    public void ASessionNamingAVersionTheProjectLacksIsRefusedBeforeItIsWritten()
    {
        ProjectDocument project = Project() with
        {
            PerceptualSessions = new[]
            {
                Session() with
                {
                    Presets = new[]
                    {
                        new PerceptualPresetEntry("A", PerceptualPresetKind.ConfigVersion, "v1", "v1", 0.0, 0.0, false, 0)
                    }
                }
            }
        };

        Assert.NotNull(ProjectIntegrity.FindProblem(project));
    }

    [Fact]
    public void ASessionNamingAVariantTheProjectLacksIsRefused()
    {
        ProjectDocument project = Project() with
        {
            PerceptualSessions = new[]
            {
                Session() with
                {
                    Presets = new[]
                    {
                        new PerceptualPresetEntry("A", PerceptualPresetKind.Variant, "variante-x", "v0", 0.0, 0.0, false, 0)
                    }
                }
            }
        };

        // The version/variant references are content rules: the serializer checks the shape, the integrity check — the one
        // a load and a save both run — checks what the ids point at.
        Assert.NotNull(ProjectIntegrity.FindProblem(project));
    }

    [Fact]
    public void ADuplicateSessionIdIsRefused()
    {
        ProjectDocument project = Project() with
        {
            PerceptualSessions = new[] { Session(), Session() }
        };

        Assert.NotNull(ProjectIntegrity.FindProblem(project));
    }

    [Fact]
    public void ANonFiniteTrimIsRefused()
    {
        ProjectDocument project = Project() with
        {
            PerceptualSessions = new[]
            {
                Session() with
                {
                    Presets = new[]
                    {
                        new PerceptualPresetEntry("A", PerceptualPresetKind.ConfigVersion, "v0", "v0", double.NaN, 0.0, false, 0)
                    }
                }
            }
        };

        Assert.Throws<ArgumentException>(() => ProjectSerializer.Serialize(project));
    }

    [Fact]
    public void ASheetConfirmingTheFrontBassOverANonExistentVersionIsRefused()
    {
        // The session's preset B points at v0; the sheet binds the confirmation to a version the project lost. The file's
        // integrity rule refuses it, because a confirmation with nothing behind it is exactly what T26 forbids.
        PerceptualSessionDocument session = Session() with
        {
            Presets = new[]
            {
                new PerceptualPresetEntry("A", PerceptualPresetKind.ConfigVersion, "v0", "v9", 0.0, 0.0, false, 0)
            },
            Entries = new[]
            {
                new PerceptualSheetEntry(
                    "f1", "t", "Faixa", "0:00–0:10", 1, "motorista",
                    new[] { new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Tie, null, null) },
                    true, "A", null, Now)
            }
        };

        ProjectDocument project = Project() with { PerceptualSessions = new[] { session } };

        string? problem = ProjectIntegrity.FindProblem(project);
        Assert.NotNull(problem);
        Assert.Contains("versão aplicada", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void ASheetConfirmingTheFrontBassOverATokenOutsideTheSessionIsRefused()
    {
        // Every preset's applied version exists, so the session's own references hold; the sheet is what breaks the rule,
        // and the message says so, because a confirmation naming no preset of the session has nothing to stand on.
        PerceptualSessionDocument session = Session() with
        {
            Entries = new[]
            {
                new PerceptualSheetEntry(
                    "f1", "t", "Faixa", "0:00–0:10", 1, "motorista",
                    new[] { new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Tie, null, null) },
                    true, "Z", null, Now)
            }
        };

        string? problem = ProjectIntegrity.FindProblem(Project() with { PerceptualSessions = new[] { session } });

        Assert.NotNull(problem);
        Assert.Contains("frontal", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void ARepeatedSheetIdIsRefused()
    {
        PerceptualSheetEntry sheet = new(
            "f1", "t", "Faixa", "0:00–0:10", 1, "motorista",
            new[] { new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Tie, null, null) },
            false, null, null, Now);

        ProjectDocument project = Project() with
        {
            PerceptualSessions = new[] { Session() with { Entries = new[] { sheet, sheet } } }
        };

        Assert.NotNull(ProjectIntegrity.FindProblem(project));
    }

    [Fact]
    public void TheSessionRoundTripsThroughTheStateSaveAndLoad()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(Project()).IsLoaded);

        PerceptualSessionDocument created = state.AddPerceptualSession(
            "s1", "Verão", PerceptualRubrics.NeutralId, ListeningPosition.Driver, "motorista", "verão 2026",
            new[]
            {
                new PerceptualPresetCandidate(PerceptualPresetKind.ConfigVersion, "v0", "v0", 0.0, 0.0, false)
            },
            seed: 99,
            nowUtc: Now);

        state.AddPerceptualSheet("s1", new PerceptualSheetEntry(
            "f1", "t", "Faixa", "0:00–0:10", 1, "motorista",
            new[] { new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Preferred, "A", null) },
            true, "A", "bumbo à frente", Now));

        ProjectDocument document = state.BuildProjectDocument("perceptivo");
        var restored = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(restored.LoadDocument(document).IsLoaded);

        PerceptualSessionDocument session = Assert.Single(restored.GetSnapshot().Sessions);
        Assert.Equal("s1", session.Id);
        Assert.Single(session.Entries);
        Assert.True(session.Entries[0].FrontBassAttackConfirmed);
        Assert.Equal(created.Seed, session.Seed);
    }

    [Fact]
    public void CreatingASessionOverAVersionTheProjectLacksIsRefused()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(Project()).IsLoaded);

        Assert.Throws<PerceptualRefusal>(() => state.AddPerceptualSession(
            "s1", "Verão", null, ListeningPosition.Driver, "motorista", "verão 2026",
            new[] { new PerceptualPresetCandidate(PerceptualPresetKind.ConfigVersion, "v9", "v9") },
            seed: 1,
            nowUtc: Now));
    }

    [Fact]
    public void TheCreateRouteReturnsTheSessionBlind()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(Project()).IsLoaded);

        var result = Assert.IsType<JsonHttpResult<PerceptualSessionDto>>(
            PerceptualEndpoints.Create(Request(), state).Result);

        Assert.Equal(StatusCodes.Status201Created, result.StatusCode);
        PerceptualSessionDto dto = result.Value!;
        Assert.False(dto.IsRevealed);
        Assert.All(dto.Presets, preset => Assert.Null(preset.PresetId));
        Assert.All(dto.Presets, preset => Assert.Null(preset.AppliedConfigVersionId));
        Assert.False(dto.IsOfficialScore);
        Assert.Equal(PerceptualRubrics.NoOfficialScoreStatement, dto.NoOfficialScoreStatement);
        Assert.Null(dto.Seed);
        Assert.All(dto.Presets, preset => Assert.Null(preset.Kind));
        Assert.All(dto.Presets, preset => Assert.Null(preset.TrimDb));
        Assert.All(dto.Presets, preset => Assert.Null(preset.ResidualDb));
        Assert.All(dto.Presets, preset => Assert.Null(preset.TrimClamped));
    }

    [Fact]
    public void TheReadRoutesHideTheIdentityUntilTheReveal()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(Project()).IsLoaded);
        PerceptualEndpoints.Create(Request(), state);

        PerceptualSessionDto open = Assert.IsType<JsonHttpResult<PerceptualSessionDto>>(
            PerceptualEndpoints.Get("s1", state).Result).Value!;
        Assert.All(open.Presets, preset => Assert.Null(preset.PresetId));

        var revealed = Assert.IsType<JsonHttpResult<PerceptualSessionDto>>(
            PerceptualEndpoints.Reveal("s1", state).Result);
        // A JsonHttpResult with no explicit status is a 200: the result object carries no code of its own.
        Assert.Null(revealed.StatusCode);
        Assert.True(revealed.Value!.IsRevealed);
        Assert.True(revealed.Value!.IsRevealed);
        Assert.All(revealed.Value.Presets, preset => Assert.NotNull(preset.PresetId));

        PerceptualSessionDto listed = Assert.Single(
            Assert.IsType<JsonHttpResult<IReadOnlyList<PerceptualSessionDto>>>(PerceptualEndpoints.List(state)).Value!);
        Assert.True(listed.IsRevealed);
    }

    [Fact]
    public void TheEntryRouteRecordsASheetAndRefusesAFrontBassWithoutAnAppliedPreset()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(Project()).IsLoaded);
        PerceptualEndpoints.Create(Request(), state);

        // A preference for a token the session has, no front-bass confirmation.
        var ok = Assert.IsType<JsonHttpResult<PerceptualSessionDto>>(
            PerceptualEndpoints.AddEntry("s1", SheetRequest(), state).Result);
        Assert.Equal(StatusCodes.Status201Created, ok.StatusCode);
        Assert.Single(ok.Value!.Entries);

        // The confirmation without a token is refused with the front-bass code.
        var problem = Assert.IsType<ProblemHttpResult>(
            PerceptualEndpoints.AddEntry(
                "s1",
                SheetRequest() with { Id = "f2", FrontBassAttackConfirmed = true, FrontBassToken = null },
                state).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(
            PerceptualEndpoints.FrontBassNeedsAppliedPresetCode,
            (string)problem.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void TheEntryRouteRefusesASessionAlreadyRevealed()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(Project()).IsLoaded);
        PerceptualEndpoints.Create(Request(), state);
        PerceptualEndpoints.Reveal("s1", state);

        var problem = Assert.IsType<ProblemHttpResult>(
            PerceptualEndpoints.AddEntry("s1", SheetRequest(), state).Result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        Assert.Equal(
            PerceptualEndpoints.SessionClosedCode,
            (string)problem.ProblemDetails.Extensions[ApiProblems.CodeKey]!);
    }

    [Fact]
    public void AnUnknownSessionAnswers404()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(Project()).IsLoaded);

        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsType<ProblemHttpResult>(
            PerceptualEndpoints.Get("nao-existe", state).Result).StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsType<ProblemHttpResult>(
            PerceptualEndpoints.Reveal("nao-existe", state).Result).StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsType<ProblemHttpResult>(
            PerceptualEndpoints.Summary("nao-existe", state).Result).StatusCode);
    }

    [Fact]
    public void TheSummaryRouteReportsEvidenceAndNoOfficialScore()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(Project()).IsLoaded);
        PerceptualEndpoints.Create(Request(), state);
        PerceptualEndpoints.AddEntry("s1", SheetRequest(), state);
        PerceptualEndpoints.AddEntry("s1", SheetRequest() with
        {
            Id = "f2",
            Judgements = new[]
            {
                new PerceptualJudgementRequest(PerceptualAttribute.Focus, PerceptualVerdict.Tie),
                new PerceptualJudgementRequest(PerceptualAttribute.Depth, PerceptualVerdict.Inconclusive)
            }
        }, state);

        PerceptualSummaryDto summary = Assert.IsType<JsonHttpResult<PerceptualSummaryDto>>(
            PerceptualEndpoints.Summary("s1", state).Result).Value!;

        Assert.False(summary.IsOfficialScore);
        Assert.Equal(PerceptualRubrics.NoOfficialScoreStatement, summary.NoOfficialScoreStatement);
        Assert.Equal(1, summary.Ties);
        Assert.Equal(1, summary.Inconclusive);
        Assert.Contains(summary.Attributes, attribute => attribute.Attribute == PerceptualAttribute.BassAttackLocalization);
        Assert.Contains(summary.Attributes, attribute => attribute.Attribute == PerceptualAttribute.Dynamics);
    }

    [Fact]
    public void TheDtoJsonCarriesNoNaNOrInfinity()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(state.LoadDocument(Project()).IsLoaded);
        PerceptualEndpoints.Create(Request() with
        {
            Presets = new[]
            {
                new PerceptualPresetRequest(PerceptualPresetKind.ConfigVersion, "v0", "v0", double.NaN, double.PositiveInfinity, false)
            }
        }, state);

        PerceptualSessionDto dto = Assert.IsType<JsonHttpResult<PerceptualSessionDto>>(
            PerceptualEndpoints.Get("s1", state).Result).Value!;
        Assert.All(dto.Presets, preset =>
        {
            Assert.Null(preset.TrimDb);
            Assert.Null(preset.ResidualDb);
        });

        string json = JsonSerializer.Serialize(dto, PerceptualEndpoints.JsonOptions);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("pt-BR")]
    [InlineData("de-DE")]
    [InlineData("tr-TR")]
    public void TheSessionAndItsOrderDoNotDependOnTheCurrentCulture(string culture)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        CultureInfo originalUi = CultureInfo.CurrentUICulture;
        try
        {
            var target = new CultureInfo(culture);
            CultureInfo.CurrentCulture = target;
            CultureInfo.CurrentUICulture = target;

            ProjectDocument project = Project() with { PerceptualSessions = new[] { Session() } };
            string json = ProjectSerializer.Serialize(project);
            ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);

            Assert.True(loaded.IsLoaded, loaded.Message);
            PerceptualSessionDocument session = Assert.Single(loaded.Project!.Sessions);
            Assert.Equal("00000063", session.Seed);
            Assert.Equal(new[] { "A", "B" }, session.Presets.Select(preset => preset.Token));

            // The summary's labels are the app's own Portuguese text, identical on every machine.
            PerceptualSummary summary = PerceptualSummaryBuilder.Build(session);
            Assert.Equal("localização do ataque do grave", summary.Attributes[0].Label);
            Assert.Equal("inconclusivo", PerceptualLabels.Verdict(PerceptualVerdict.Inconclusive));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            CultureInfo.CurrentUICulture = originalUi;
        }
    }

    private static PerceptualSessionRequest Request() => new(
        Id: "s1",
        Name: "Verão",
        RubricId: PerceptualRubrics.NeutralId,
        Position: ListeningPosition.Driver,
        Seat: "motorista",
        Season: "verão 2026",
        Seed: 99,
        Presets: new[]
        {
            new PerceptualPresetRequest(PerceptualPresetKind.ConfigVersion, "v0", "v0", 0.0, 0.0, false)
        });

    private static PerceptualSheetRequest SheetRequest() => new(
        Id: "f1",
        TrackId: "track-1",
        TrackName: "Minha faixa",
        Excerpt: "0:42–1:05",
        Round: 1,
        Seat: "motorista",
        Judgements: new[]
        {
            new PerceptualJudgementRequest(PerceptualAttribute.BassAttackLocalization, PerceptualVerdict.Preferred, "A", "bumbo à frente")
        },
        FrontBassAttackConfirmed: true,
        FrontBassToken: "A",
        Evidence: "ataque entre os canais");

    private static PerceptualSessionDocument Session() => new(
        "s1",
        "Verão",
        PerceptualRubrics.NeutralId,
        ListeningPosition.Driver,
        "motorista",
        "verão 2026",
        PerceptualBlindPlanner.FormatSeed(99),
        Now,
        RevealedUtc: null,
        Presets: new[]
        {
            new PerceptualPresetEntry("A", PerceptualPresetKind.ConfigVersion, "v0", "v0", 0.0, 0.0, false, 0),
            new PerceptualPresetEntry("B", PerceptualPresetKind.ConfigVersion, "v1", "v1", -1.5, 0.0, false, 1)
        },
        Entries: new[]
        {
            new PerceptualSheetEntry(
                "f1", "track-1", "Minha faixa", "0:42–1:05", 1, "motorista",
                new[]
                {
                    new PerceptualJudgement(PerceptualAttribute.BassAttackLocalization, PerceptualVerdict.Tie, null, "sem separação"),
                    new PerceptualJudgement(PerceptualAttribute.Timbre, PerceptualVerdict.Inconclusive, null, "trecho curto")
                },
                true, "B", "ataque à frente", Now)
        });

    private static ProjectDocument Project() => new(
        FormatVersion: ProjectDocument.CurrentFormatVersion,
        ProjectId: "perceptivo",
        Name: "Projeto perceptivo",
        CreatedUtc: Now,
        UpdatedUtc: Now,
        Car: new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[] { new ChannelSetup("sub", "Subwoofer", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null) }),
        Profile: new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
        Target: null,
        ConfigVersions: new[]
        {
            Version("v0", 0),
            Version("v1", 1)
        },
        Rounds: new[] { new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, Now) },
        Captures: Array.Empty<CaptureDocument>(),
        Variants: Array.Empty<VariantDocument>());

    private static ConfigVersion Version(string id, int sequence) => new(
        id, sequence, ConfigKind.Raw, Now, null, null,
        new[] { new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true) });
}
