using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>The profile a new project starts on (T20): the brand-neutral one, with the named models still selectable.</summary>
public class NeutralProfileDefaultTests
{
    [Fact]
    public void ANewSessionStartsOnTheNeutralProfile()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        DeviceProfile profile = state.GetSnapshot().Profile;

        Assert.Equal(DspProcessorCatalog.NeutralPresetId, WizardSessionState.DefaultPresetId);
        Assert.Equal(DspProcessorCatalog.NeutralPresetId, profile.PresetId);
        Assert.Equal("DSP Padrão / Genérico", profile.DisplayName);
        Assert.Equal(string.Empty, DspProcessorCatalog.Preset(profile.PresetId)!.Manufacturer);
    }

    [Fact]
    public void ANewProjectResetsToTheNeutralProfile()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetProfile(DeviceProfile.FromPreset("steg-ss-dsp12"));

        WizardSessionSnapshot reset = state.ResetNewProject("Outro Carro");

        Assert.Equal(DspProcessorCatalog.NeutralPresetId, reset.Profile.PresetId);
    }

    [Fact]
    public void ANamedModelCanStillBeChosen()
    {
        // The neutral default does not remove the catalog: a project can still start on the STEG, and the session keeps
        // the profile it was given.
        var state = new WizardSessionState(new InMemoryCaptureSession());

        WizardSessionSnapshot reset = state.ResetNewProject("Civic STEG", presetId: "steg-ss-dsp12");

        Assert.Equal("steg-ss-dsp12", reset.Profile.PresetId);
        Assert.Equal("STEG SS-DSP12", reset.Profile.DisplayName);
        Assert.Equal(0.01, reset.Profile.Grid.DelayStepMs);
    }

    [Fact]
    public void TheNeutralProfileIsTheFirstEntryOfTheCatalogTheApiLists()
    {
        // The setup screen reads the catalog in order, so the neutral profile is the one it offers first.
        Assert.Equal(DspProcessorCatalog.NeutralPresetId, DspProcessorCatalog.Presets[0].Id);
        Assert.Contains(DspProcessorCatalog.Presets, preset => preset.Id == "steg-ss-dsp12");
    }
}
