using System.Globalization;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Req. 16.6: a solution's id is a pure function of what the solution is for — the round, the profile, the listening
/// position, the intent, the preset version, the variant, the target curve and the subwoofer adjustment. The same scenario
/// always names the same id, whatever the machine's culture; a different target or a different adjustment names another.
/// </summary>
public sealed class SolutionIdsTests
{
    private const string RoundId = "round-1";
    private const string ProfileId = "steg-ss-dsp12";

    private static readonly TargetSpec Boosted = new(
        TargetKind.Parametric, "Alvo com grave", new ParametricTarget(6.0, 100.0, -1.0), []);

    private static readonly TargetSpec BoostedOtherName = new(
        TargetKind.Parametric, "Outro nome", new ParametricTarget(6.0, 100.0, -1.0), []);

    private static readonly TargetSpec Tilted = new(
        TargetKind.Parametric, "Alvo com grave", new ParametricTarget(6.0, 100.0, -2.0), []);

    [Fact]
    public void TheSameScenarioAlwaysNamesTheSameId()
    {
        string first = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Boosted, 2.0);
        string again = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Boosted, 2.0);

        Assert.Equal(first, again);
        Assert.StartsWith("sol-", first, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    public void TheIdDoesNotDependOnTheMachinesCulture(string culture)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            string baseline = SolutionIds.For(
                RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Boosted, -1.5);

            // The decimal comma of pt-BR and de-DE must never leak into the seed: the id is the same everywhere.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            string elsewhere = SolutionIds.For(
                RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Boosted, -1.5);

            Assert.Equal(baseline, elsewhere);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void ADifferentTargetNamesADifferentId()
    {
        string boosted = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Boosted, 0.0);
        string tilted = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Tilted, 0.0);

        Assert.NotEqual(boosted, tilted);
    }

    [Fact]
    public void ATargetWithNoProjectTargetNamesTheFlatId_AndDiffersFromAnyRealOne()
    {
        string flat = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, null, 0.0);
        string parametric = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Boosted, 0.0);

        Assert.NotEqual(flat, parametric);
        Assert.Equal(flat, SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, null, 0.0));
    }

    /// <summary>
    /// The name is a label, not the curve: renaming the same target leaves the id alone, because the solution is levelled on
    /// the curve, not on what the user called it.
    /// </summary>
    [Fact]
    public void RenamingTheTargetLeavesTheIdAlone()
    {
        string named = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Boosted, 0.0);
        string renamed = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, BoostedOtherName, 0.0);

        Assert.Equal(named, renamed);
    }

    [Fact]
    public void ADifferentSubwooferAdjustmentNamesADifferentId()
    {
        string none = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Boosted, 0.0);
        string raised = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Boosted, 2.0);
        string lowered = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Boosted, -2.0);

        Assert.NotEqual(none, raised);
        Assert.NotEqual(none, lowered);
        Assert.NotEqual(raised, lowered);
    }

    [Fact]
    public void AnImportedTargetEntersTheIdByItsPoints()
    {
        TargetSpec first = Imported(20.0, 3.0);
        TargetSpec same = Imported(20.0, 3.0);
        TargetSpec different = Imported(20.0, 4.0);

        Assert.Equal(
            SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, first, 0.0),
            SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, same, 0.0));
        Assert.NotEqual(
            SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, first, 0.0),
            SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, different, 0.0));
    }

    // A target that covers 1 kHz, so it is a real curve rather than a malformed one; the id never reads its validity.
    private static TargetSpec Imported(double lowDb, double midDb) => new(
        TargetKind.Imported,
        "Alvo importado",
        null,
        [new TargetPoint(20.0, lowDb), new TargetPoint(1_000.0, 0.0), new TargetPoint(20_000.0, midDb)]);
}