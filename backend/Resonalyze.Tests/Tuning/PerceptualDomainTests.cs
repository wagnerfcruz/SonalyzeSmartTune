using System.Text.Json;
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
/// The T26.1 domain: the blind order is reproducible from its seed and hides the identity until the reveal, the sheet
/// accepts a tie and an inconclusive verdict, the levelled trim and the residual travel with each preset, and a front bass
/// attack is only confirmed over a preset that is really applied.
/// </summary>
public sealed class PerceptualDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheSameSeedProposesTheSameOrder()
    {
        IReadOnlyList<PerceptualPresetCandidate> candidates = Candidates(5);

        PerceptualPlan first = PerceptualBlindPlanner.Plan(candidates, seed: 1234);
        PerceptualPlan second = PerceptualBlindPlanner.Plan(candidates, seed: 1234);

        Assert.Equal(
            first.Presets.Select(preset => preset.PresetId),
            second.Presets.Select(preset => preset.PresetId));
        Assert.Equal(first.SeedText, second.SeedText);
        Assert.Equal("000004d2", first.SeedText);
    }

    [Fact]
    public void DifferentSeedsProposeDifferentOrders()
    {
        // With five presets, two seeds landing on the same permutation is possible but the two below are fixed and known to
        // differ; the assertion is about the planner, not about probability.
        IReadOnlyList<PerceptualPresetCandidate> candidates = Candidates(5);

        string[] first = PerceptualBlindPlanner.Plan(candidates, seed: 1).Presets.Select(p => p.PresetId).ToArray();
        string[] second = PerceptualBlindPlanner.Plan(candidates, seed: 2).Presets.Select(p => p.PresetId).ToArray();

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void EveryPresetGetsATokenAndTheTokensFollowTheListeningOrder()
    {
        PerceptualPlan plan = PerceptualBlindPlanner.Plan(Candidates(4), seed: 7);

        Assert.Equal(new[] { "A", "B", "C", "D" }, plan.Presets.Select(preset => preset.Token));
        Assert.Equal(new[] { 0, 1, 2, 3 }, plan.Presets.Select(preset => preset.OrderIndex));
        Assert.Equal(4, plan.Presets.Select(preset => preset.PresetId).Distinct().Count());
    }

    [Fact]
    public void TheTokenLeaksNothingAboutThePreset()
    {
        // The tokens are assigned by listening position, so the preset that ends up on "A" changes with the seed while the
        // token sequence never does: a token says nothing about which configuration is behind it.
        string[] first = PerceptualBlindPlanner.Plan(Candidates(3), seed: 10).Presets.Select(p => p.PresetId).ToArray();
        string[] second = PerceptualBlindPlanner.Plan(Candidates(3), seed: 11).Presets.Select(p => p.PresetId).ToArray();

        Assert.NotEqual(first, second);
        Assert.Equal(new[] { "A", "B", "C" }, PerceptualBlindPlanner.Plan(Candidates(3), seed: 11).Presets.Select(p => p.Token));
    }

    [Fact]
    public void ThePlannerCarriesTheLevelledTrimAndResidual()
    {
        // The three variants of one A/B are built on the same base version, which is the normal case: what differs is the
        // preset, not the version it starts from.
        var variants = new[]
        {
            new Resonalyze.Tuning.Verification.AbVariant("var-a", "A", "v1", 88.0, 0.0, 0.0, false),
            new Resonalyze.Tuning.Verification.AbVariant("var-b", "B", "v1", 89.5, -1.5, 0.0, false),
            new Resonalyze.Tuning.Verification.AbVariant("var-c", "C", "v1", 96.0, -8.0, 0.5, true)
        };

        PerceptualPlan plan = PerceptualBlindPlanner.PlanFromLevelled(variants, seed: 42);

        Assert.Equal(3, plan.Presets.Count);
        foreach (PerceptualPresetEntry preset in plan.Presets)
        {
            Resonalyze.Tuning.Verification.AbVariant source = Assert.Single(
                variants, variant => variant.VariantId == preset.PresetId);
            Assert.Equal(source.TrimDb, preset.TrimDb);
            Assert.Equal(source.ResidualDb, preset.ResidualDb);
            Assert.Equal(source.Clamped, preset.TrimClamped);
            Assert.Equal(source.BaseConfigVersionId, preset.AppliedConfigVersionId);
            Assert.Equal(PerceptualPresetKind.Variant, preset.Kind);
        }
    }

    [Fact]
    public void ARepeatedPresetIsRefused()
    {
        var candidates = new[]
        {
            new PerceptualPresetCandidate(PerceptualPresetKind.ConfigVersion, "v1", "v1"),
            new PerceptualPresetCandidate(PerceptualPresetKind.ConfigVersion, "v1", "v1")
        };

        Assert.Throws<ArgumentException>(() => PerceptualBlindPlanner.Plan(candidates, seed: 1));
    }

    [Fact]
    public void AnEmptySessionIsRefused()
    {
        Assert.Throws<ArgumentException>(() => PerceptualBlindPlanner.Plan(Array.Empty<PerceptualPresetCandidate>(), seed: 1));
    }

    [Fact]
    public void ATieAndAnInconclusiveVerdictAreAcceptedAndCarryNoToken()
    {
        PerceptualSessionDocument session = Session();
        var sheet = new PerceptualSheetEntry(
            "f1", "track-1", "Faixa do usuário", "0:42–1:05", 1, "motorista",
            new[]
            {
                new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Tie, null, "não deu para separar"),
                new PerceptualJudgement(PerceptualAttribute.Depth, PerceptualVerdict.Inconclusive, null, "trecho curto"),
                new PerceptualJudgement(PerceptualAttribute.Timbre, PerceptualVerdict.Preferred, "B", null)
            },
            FrontBassAttackConfirmed: false,
            FrontBassToken: null,
            Evidence: "voz central",
            Now);

        PerceptualSessionDocument updated = PerceptualSessionLog.AddSheet(session, sheet, Versions("v1", "v2"));

        Assert.Single(updated.Entries);
        PerceptualSummary summary = PerceptualSummaryBuilder.Build(updated);
        Assert.Equal(1, summary.Ties);
        Assert.Equal(1, summary.Inconclusive);
    }

    [Fact]
    public void APreferenceWithoutATokenIsRefused()
    {
        PerceptualSessionDocument session = Session();
        var sheet = new PerceptualSheetEntry(
            "f1", "t", "Faixa", "0:00–0:10", 1, "motorista",
            new[] { new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Preferred, null, null) },
            false, null, null, Now);

        PerceptualRefusal refusal = Assert.Throws<PerceptualRefusal>(
            () => PerceptualSessionLog.AddSheet(session, sheet, Versions("v1", "v2")));
        Assert.Equal(PerceptualSessionLog.InvalidSheetCode, refusal.Code);
    }

    [Fact]
    public void ATieWithATokenIsRefused()
    {
        PerceptualSessionDocument session = Session();
        var sheet = new PerceptualSheetEntry(
            "f1", "t", "Faixa", "0:00–0:10", 1, "motorista",
            new[] { new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Tie, "A", null) },
            false, null, null, Now);

        Assert.Throws<PerceptualRefusal>(() => PerceptualSessionLog.AddSheet(session, sheet, Versions("v1", "v2")));
    }

    [Fact]
    public void TheFrontBassAttackIsRefusedWithoutAnAppliedPreset()
    {
        PerceptualSessionDocument session = Session();
        var sheet = new PerceptualSheetEntry(
            "f1", "t", "Faixa", "0:00–0:10", 1, "motorista",
            new[] { new PerceptualJudgement(PerceptualAttribute.BassAttackLocalization, PerceptualVerdict.Preferred, "A", null) },
            FrontBassAttackConfirmed: true,
            FrontBassToken: null,
            Evidence: null,
            Now);

        PerceptualRefusal refusal = Assert.Throws<PerceptualRefusal>(
            () => PerceptualSessionLog.AddSheet(session, sheet, Versions("v1", "v2")));

        Assert.Equal(PerceptualSessionLog.FrontBassNeedsAppliedPresetCode, refusal.Code);
    }

    [Fact]
    public void TheFrontBassAttackIsRefusedWhenItsPresetVersionNoLongerExists()
    {
        PerceptualSessionDocument session = Session();
        string tokenOfV1 = Assert.Single(session.Presets, preset => preset.AppliedConfigVersionId == "v1").Token;
        var sheet = new PerceptualSheetEntry(
            "f1", "t", "Faixa", "0:00–0:10", 1, "motorista",
            Array.Empty<PerceptualJudgement>(),
            FrontBassAttackConfirmed: true,
            FrontBassToken: tokenOfV1,
            Evidence: null,
            Now);

        // The session's presets point at v0 and v1, and this project has lost v1.
        PerceptualRefusal refusal = Assert.Throws<PerceptualRefusal>(
            () => PerceptualSessionLog.AddSheet(session, sheet, Versions("v0")));
        Assert.Equal(PerceptualSessionLog.FrontBassNeedsAppliedPresetCode, refusal.Code);
    }

    [Fact]
    public void TheFrontBassAttackIsAcceptedOverAnAppliedPreset()
    {
        PerceptualSessionDocument session = Session();
        var sheet = new PerceptualSheetEntry(
            "f1", "t", "Faixa", "0:00–0:10", 1, "motorista",
            new[] { new PerceptualJudgement(PerceptualAttribute.BassAttackLocalization, PerceptualVerdict.Preferred, "A", "bumbo à frente") },
            FrontBassAttackConfirmed: true,
            FrontBassToken: "A",
            Evidence: "ataque entre os canais",
            Now);

        PerceptualSessionDocument updated = PerceptualSessionLog.AddSheet(session, sheet, Versions("v0", "v1", "v2"));

        PerceptualFrontBassConfirmation confirmation = Assert.Single(
            PerceptualSummaryBuilder.Build(updated).FrontBassConfirmations);
        Assert.Equal("A", confirmation.Token);
        Assert.Equal(
            Assert.Single(session.Presets, preset => preset.Token == "A").AppliedConfigVersionId,
            confirmation.AppliedConfigVersionId);
    }

    [Fact]
    public void AFrontBassTokenOutsideTheSessionIsRefused()
    {
        PerceptualSessionDocument session = Session();
        var sheet = new PerceptualSheetEntry(
            "f1", "t", "Faixa", "0:00–0:10", 1, "motorista",
            Array.Empty<PerceptualJudgement>(),
            true, "Z", null, Now);

        PerceptualRefusal refusal = Assert.Throws<PerceptualRefusal>(
            () => PerceptualSessionLog.AddSheet(session, sheet, Versions("v1", "v2")));
        Assert.Equal(PerceptualSessionLog.FrontBassNeedsAppliedPresetCode, refusal.Code);
    }

    [Fact]
    public void TheSessionStaysBlindUntilItIsRevealed()
    {
        PerceptualSessionDocument session = Session();
        PerceptualSummary blind = PerceptualSummaryBuilder.Build(session);

        Assert.False(blind.IsRevealed);
        Assert.All(blind.Presets, preset => Assert.Empty(preset.PresetId));
        Assert.All(blind.Presets, preset => Assert.Empty(preset.AppliedConfigVersionId));

        PerceptualSessionDocument revealed = PerceptualSessionLog.Reveal(session, Now.AddHours(1));
        PerceptualSummary open = PerceptualSummaryBuilder.Build(revealed);

        Assert.True(open.IsRevealed);
        Assert.All(open.Presets, preset => Assert.NotEmpty(preset.PresetId));
        Assert.Equal(Now.AddHours(1), revealed.RevealedUtc);
    }

    [Fact]
    public void ARevealedSessionAcceptsNoNewSheet()
    {
        PerceptualSessionDocument revealed = PerceptualSessionLog.Reveal(Session(), Now.AddHours(1));
        var sheet = new PerceptualSheetEntry(
            "f2", "t", "Faixa", "0:00–0:10", 1, "motorista",
            new[] { new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Tie, null, null) },
            false, null, null, Now);

        PerceptualRefusal refusal = Assert.Throws<PerceptualRefusal>(
            () => PerceptualSessionLog.AddSheet(revealed, sheet, Versions("v1", "v2")));
        Assert.Equal(PerceptualSessionLog.SessionClosedCode, refusal.Code);
    }

    [Fact]
    public void RevealingTwiceKeepsTheFirstTimestamp()
    {
        PerceptualSessionDocument once = PerceptualSessionLog.Reveal(Session(), Now.AddHours(1));
        PerceptualSessionDocument twice = PerceptualSessionLog.Reveal(once, Now.AddHours(5));

        Assert.Equal(Now.AddHours(1), twice.RevealedUtc);
    }

    [Fact]
    public void TheSummaryNeverEstimatesAnOfficialScore()
    {
        PerceptualSessionDocument session = PerceptualSessionLog.Reveal(Session(), Now.AddHours(1));
        PerceptualSummary summary = PerceptualSummaryBuilder.Build(session);

        Assert.False(summary.IsOfficialScore);
        Assert.Equal(PerceptualRubrics.NoOfficialScoreStatement, summary.NoOfficialScoreStatement);
        Assert.Contains("não calcula", summary.NoOfficialScoreStatement, StringComparison.Ordinal);
        Assert.Contains("EMMA", summary.NoOfficialScoreStatement, StringComparison.Ordinal);
        Assert.Contains("AYA", summary.NoOfficialScoreStatement, StringComparison.Ordinal);

        // The summary is a count per attribute: no weighted total, no ranking, no classification.
        Assert.All(summary.Attributes, attribute => Assert.Equal(7, summary.Attributes.Count));
    }

    [Fact]
    public void TheSummaryCountsWinsPerAttributeAndKeepsTiesOutOfTheTokens()
    {
        PerceptualSessionDocument session = Session();
        PerceptualSessionDocument first = PerceptualSessionLog.AddSheet(session, Sheet("f1", 1,
            new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Preferred, "A", null)), Versions("v1", "v2"));
        PerceptualSessionDocument second = PerceptualSessionLog.AddSheet(first, Sheet("f2", 2,
            new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Preferred, "A", null)), Versions("v1", "v2"));
        PerceptualSessionDocument third = PerceptualSessionLog.AddSheet(second, Sheet("f3", 3,
            new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Tie, null, null)), Versions("v1", "v2"));

        PerceptualSummary summary = PerceptualSummaryBuilder.Build(third);
        PerceptualAttributeSummary focus = Assert.Single(summary.Attributes, a => a.Attribute == PerceptualAttribute.Focus);

        Assert.Equal(2, Assert.Single(focus.Tallies, tally => tally.Token == "A").Wins);
        Assert.Equal(0, Assert.Single(focus.Tallies, tally => tally.Token == "B").Wins);
        Assert.Equal(1, focus.Ties);
    }

    [Fact]
    public void TheExcerptsAreTheUsersOwnIdentifiersAndCountTheirRounds()
    {
        PerceptualSessionDocument session = Session();
        PerceptualSessionDocument first = PerceptualSessionLog.AddSheet(session, Sheet("f1", 1,
            new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Tie, null, null), "track-9", "Minha faixa", "1:00–1:20"),
            Versions("v1", "v2"));
        PerceptualSessionDocument second = PerceptualSessionLog.AddSheet(first, Sheet("f2", 2,
            new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Tie, null, null), "track-9", "Minha faixa", "1:00–1:20"),
            Versions("v1", "v2"));

        PerceptualExcerpt excerpt = Assert.Single(PerceptualSummaryBuilder.Build(second).Excerpts);
        Assert.Equal("track-9", excerpt.TrackId);
        Assert.Equal("Minha faixa", excerpt.TrackName);
        Assert.Equal(2, excerpt.Rounds);
    }

    [Fact]
    public void TheSeedRoundTripsThroughItsTextForm()
    {
        Assert.Equal(1234, PerceptualBlindPlanner.ParseSeed(PerceptualBlindPlanner.FormatSeed(1234)));
        Assert.Null(PerceptualBlindPlanner.ParseSeed("nao-e-seed"));
        Assert.Null(PerceptualBlindPlanner.ParseSeed(null));
    }

    private static IReadOnlyList<PerceptualPresetCandidate> Candidates(int count)
    {
        var list = new List<PerceptualPresetCandidate>(count);
        for (int i = 0; i < count; i++)
        {
            string id = $"v{i}";
            list.Add(new PerceptualPresetCandidate(PerceptualPresetKind.ConfigVersion, id, id, 0.0, 0.0, false));
        }

        return list;
    }

    private static PerceptualSessionDocument Session() => PerceptualSessionLog.Create(
        "s1",
        "Sessão de verão",
        PerceptualRubrics.NeutralId,
        ListeningPosition.Driver,
        "motorista",
        "verão 2026",
        Candidates(2),
        Versions("v0", "v1", "v2"),
        Now,
        seed: 99);

    private static PerceptualSheetEntry Sheet(
        string id,
        int round,
        PerceptualJudgement judgement,
        string trackId = "track-1",
        string trackName = "Faixa",
        string excerpt = "0:00–0:20") =>
        new(id, trackId, trackName, excerpt, round, "motorista", new[] { judgement }, false, null, null, Now);

    private static IReadOnlySet<string> Versions(params string[] ids) =>
        new HashSet<string>(ids, StringComparer.Ordinal);
}
