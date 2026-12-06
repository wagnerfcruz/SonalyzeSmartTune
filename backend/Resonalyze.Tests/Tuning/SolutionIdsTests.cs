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

    /// <summary>
    /// -0.0 and +0.0 are the same number, so they must name the same solution: neither in the subwoofer adjustment nor in
    /// the target's own numbers. The seed is folded onto +0.0 before it is written.
    /// </summary>
    [Fact]
    public void NegativeZeroNamesTheSameSolutionAsPositiveZero()
    {
        string positiveAdjust = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Boosted, 0.0);
        string negativeAdjust = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Boosted, -0.0);
        Assert.Equal(positiveAdjust, negativeAdjust);

        TargetSpec positive = Parametric(0.0, 100.0, 0.0);
        TargetSpec negative = Parametric(-0.0, 100.0, -0.0);
        Assert.Equal(
            SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, positive, 0.0),
            SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, negative, 0.0));

        // An imported point at -0.0 dB is the same point as one at +0.0 dB.
        Assert.Equal(
            SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Imported(0.0, 3.0), 0.0),
            SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, Imported(-0.0, 3.0), 0.0));
    }

    /// <summary>
    /// A project can hold a malformed target — a null point — and the level step is what reports it as
    /// <c>LEVEL_TARGET_INVALID</c>. The id must be computable first, so the seed writes a marker instead of throwing.
    /// </summary>
    [Fact]
    public void ATargetWithANullPointStillNamesASolution()
    {
        var withNull = new TargetSpec(TargetKind.Imported, "Alvo com nulo", null, [new TargetPoint(20.0, 3.0), null!, new TargetPoint(20_000.0, 0.0)]);

        string id = SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, withNull, 0.0);

        Assert.StartsWith("sol-", id, StringComparison.Ordinal);
        Assert.Equal(id, SolutionIds.For(RoundId, ProfileId, ListeningPosition.Driver, PresetIntent.NewTuning, null, null, withNull, 0.0));
    }

    /// <summary>
    /// The seed is dispatched exactly as <c>TargetCurve.FromSpec</c> reads a spec: an imported target is its points, even
    /// when it carries parameters too. Two imported curves that differ only in their points must not share an id.
    /// </summary>
    [Fact]
    public void AnImportedTargetWithParametersIsSeededByItsPoints()
    {
        TargetSpec first = ImportedWithParameters(3.0);
        TargetSpec different = ImportedWithParameters(4.0);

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

    // An imported spec that ALSO carries parameters: the parameters are ignored, as FromSpec ignores them.
    private static TargetSpec ImportedWithParameters(double lowDb) => new(
        TargetKind.Imported,
        "Alvo importado",
        new ParametricTarget(6.0, 100.0, -1.0),
        [new TargetPoint(20.0, lowDb), new TargetPoint(1_000.0, 0.0), new TargetPoint(20_000.0, 3.0)]);

    private static TargetSpec Parametric(double boostDb, double cornerHz, double tiltDb) => new(
        TargetKind.Parametric, "Alvo paramétrico", new ParametricTarget(boostDb, cornerHz, tiltDb), []);
}