using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>The wizard's level step on its own, where a whole solve is not needed: a target that cannot be read keeps the
/// solver's sheet and says why, and the helpers replay a sheet row's chain and gains as the sheet's own replay does.</summary>
public sealed class WizardSolveLevelTests
{
    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");

    private static SheetRow Row(string id, double gainDb, FilterSetting? highPass = null, FilterSetting? lowPass = null) =>
        new(id, id, 1.25, 42.9, false, null, null, highPass, lowPass, gainDb, DeclaredPeqBank.ConfirmedEmpty);

    [Fact]
    public void ATargetThatCannotBeRead_KeepsTheSolversSheet_AndSaysWhy()
    {
        // An imported target that does not reach 1 kHz cannot be anchored, so nothing can be levelled on it.
        var target = new TargetSpec(TargetKind.Imported, "Alvo curto", null, [new TargetPoint(20.0, 3.0), new TargetPoint(200.0, 0.0)]);
        var inputs = new WizardInputs(
            WizardSolveProject.Build([], ListeningPosition.Driver), WizardSolveFixture.RoundId, "v0", Steg,
            ListeningPosition.Driver, false, target);
        SheetRow[] sheet = [Row("mid-l", -1.5), Row("sub", -4.0)];
        JunctionReport[] junctions = [];
        var plan = new CrossoverPlan([], [], string.Empty, []);

        WizardLevelStep step = WizardLevels.Apply(inputs, [], plan, [], ListeningPresetEvaluator.DriverPoints, sheet, junctions, 0);

        Assert.Same(sheet, step.Sheet);
        Assert.Same(junctions, step.Junctions);
        Assert.Null(step.Level);
        WizardMessage warning = Assert.Single(step.Messages);
        Assert.Equal(WizardLevels.TargetInvalidCode, warning.Code);
        Assert.Equal(WizardMessageSeverity.Warning, warning.Severity);
        Assert.Contains("1 kHz", warning.Message, StringComparison.Ordinal);
        Assert.Contains("Os ganhos do solucionador foram mantidos", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WithGains_ChangesOnlyTheGainsItNames_AndChainOfStatesTheRotationWhereTheSheetsReplayDoes()
    {
        var highPass = new FilterSetting(Resonalyze.Dsp.CrossoverFilterFamily.LinkwitzRiley, 24, 80.0);
        var lowPass = new FilterSetting(Resonalyze.Dsp.CrossoverFilterFamily.LinkwitzRiley, 24, 63.0);
        SheetRow[] sheet = [Row("mb-l", -2.0, highPass, null), Row("rear-l", -12.0), Row("sub", -4.0, null, lowPass)];

        IReadOnlyList<SheetRow> levelled = WizardLevels.WithGains(sheet, new Dictionary<string, double> { ["mb-l"] = 0.0, ["sub"] = -6.5 });

        Assert.Equal([0.0, -12.0, -6.5], levelled.Select(row => row.GainDb));
        Assert.Equal(sheet.Select(row => row with { GainDb = 0.0 }), levelled.Select(row => row with { GainDb = 0.0 }));
        ChannelChain midbass = WizardLevels.ChainOf(sheet[0] with { RotationDegrees = 90.0 }, ChannelRole.Midbass);
        ChannelChain sub = WizardLevels.ChainOf(sheet[2] with { RotationDegrees = 90.0 }, ChannelRole.Subwoofer);
        Assert.Equal(80.0, midbass.RotationReferenceHz);
        Assert.Equal(63.0, sub.RotationReferenceHz);
        Assert.Equal(-2.0, midbass.GainDb);
        Assert.Equal(1.25, midbass.DelayMs);
        Assert.Equal(DeclaredPeqBank.ConfirmedEmpty, midbass.PeqBank);
    }
}
