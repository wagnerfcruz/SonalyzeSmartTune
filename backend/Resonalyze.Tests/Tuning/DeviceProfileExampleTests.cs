using System.Globalization;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>Examples for the STEG SS-DSP12 catalog entry, the effective device profile and its grid
/// (Req. 1.1–1.6, 1.9, 2.1, 2.2, 2.5, 2.9, 2.10). Property 1 covers the grid over arbitrary values.</summary>
public class DeviceProfileExampleTests
{
    private const string StegId = "steg-ss-dsp12";

    private static readonly GainRange StegGain = new(MinDb: -20.0, MaxDb: 0.0, StepDb: 0.5);

    // The catalog as it shipped before the STEG entry. None of these entries stated a delay ceiling, a delay step, FIR
    // filters or device facts, and the ids are file identities, so a rename would orphan stored projects.
    private static readonly (string Id, string Manufacturer, string Model, int SampleRateHz, PeqQConvention QConvention,
        bool PhaseControl)[] OriginalPresets =
    [
        ("amp-panacea-v1-v2", "AMP", "Panacea v1/v2", 96_000, PeqQConvention.Symmetric, false),
        ("helix-next-dsp-ultra-xt", "HELIX", "NEXT DSP ULTRA XT", 96_000, PeqQConvention.Rbj, true),
        ("helix-dsp-ultra-s", "HELIX", "DSP ULTRA S", 96_000, PeqQConvention.Rbj, true),
        ("helix-dsp-ultra", "HELIX", "DSP ULTRA", 96_000, PeqQConvention.Rbj, true),
        ("helix-dsp-pro-mk3", "HELIX", "DSP PRO MK3", 96_000, PeqQConvention.Rbj, true),
        ("helix-dsp-pro-mk2", "HELIX", "DSP PRO MK2", 96_000, PeqQConvention.Rbj, true),
        ("helix-dsp-3s", "HELIX", "DSP.3S", 96_000, PeqQConvention.Rbj, true),
        ("helix-dsp-3", "HELIX", "DSP.3", 96_000, PeqQConvention.Rbj, true),
        ("helix-dsp-mini-mk2", "HELIX", "DSP MINI MK2", 96_000, PeqQConvention.Rbj, true),
        ("helix-dsp-mini", "HELIX", "DSP MINI", 96_000, PeqQConvention.Rbj, true),
        ("helix-p-six-dsp-ultimate", "HELIX", "P SIX DSP ULTIMATE", 96_000, PeqQConvention.Rbj, true),
        ("helix-p-six-dsp-mk2", "HELIX", "P SIX DSP MK2", 96_000, PeqQConvention.Rbj, true),
        ("helix-next-v-eight-dsp-ultimate", "HELIX", "NEXT V EIGHT DSP ULTIMATE", 48_000, PeqQConvention.Rbj, true),
        ("helix-v-eight-dsp-mk2", "HELIX", "V EIGHT DSP MK2", 48_000, PeqQConvention.Rbj, true),
        ("helix-v-twelve-dsp-mk2", "HELIX", "V TWELVE DSP MK2", 48_000, PeqQConvention.Rbj, true),
        ("helix-v-twelve-dsp", "HELIX", "V TWELVE DSP", 48_000, PeqQConvention.Rbj, true),
        ("helix-v-eighteen-dsp", "HELIX", "V EIGHTEEN DSP", 48_000, PeqQConvention.Rbj, true),
        ("helix-m-six-dsp", "HELIX", "M SIX DSP", 48_000, PeqQConvention.Rbj, true),
        ("helix-amplify-206-dsp", "HELIX", "AMPLIFY 206 DSP", 48_000, PeqQConvention.Rbj, true),
        ("audison-forza-af-m12-14-bit", "Audison", "Forza AF M12.14 bit", 96_000, PeqQConvention.Rbj, false),
        ("audison-forza-af-m8-14-bit", "Audison", "Forza AF M8.14 bit", 96_000, PeqQConvention.Rbj, false),
        ("audison-forza-af-c8-14-bit", "Audison", "Forza AF C8.14 bit", 96_000, PeqQConvention.Rbj, false),
        ("audison-forza-af-m5-11-bit", "Audison", "Forza AF M5.11 bit", 96_000, PeqQConvention.Rbj, false),
        ("audison-forza-af-c4-10-bit", "Audison", "Forza AF C4.10 bit", 96_000, PeqQConvention.Rbj, false),
        ("audison-forza-af-m1-7-bit", "Audison", "Forza AF M1.7 bit", 96_000, PeqQConvention.Rbj, false),
        ("hertz-s8-dsp", "Hertz", "S8 DSP", 96_000, PeqQConvention.Rbj, false),
        ("mosconi-dsp-8to12-aerospace", "Mosconi", "DSP 8to12 Aerospace", 192_000, PeqQConvention.Rbj, false),
        ("mosconi-dsp-6to8-aerospace", "Mosconi", "DSP 6to8 Aerospace", 96_000, PeqQConvention.Rbj, false),
        ("mosconi-dsp-8to12-pro", "Mosconi", "DSP 8to12 PRO", 96_000, PeqQConvention.Rbj, false),
        ("mosconi-pico-6-8-dsp-v2", "Mosconi", "Pico 6|8 DSP v2", 96_000, PeqQConvention.Rbj, false),
        ("esx-d66sp", "ESX", "D66SP", 96_000, PeqQConvention.Rbj, false),
        ("esx-qe812sp", "ESX", "QE812SP", 96_000, PeqQConvention.Rbj, false),
        ("esx-ve900-7sp", "ESX", "VE900.7SP", 96_000, PeqQConvention.Rbj, false),
        ("esx-ve1000-6sp", "ESX", "VE1000.6SP", 96_000, PeqQConvention.Rbj, false),
        ("esx-ve1300-11spv2", "ESX", "VE1300.11SPv2", 96_000, PeqQConvention.Rbj, false),
        ("minidsp-c-dsp-8x12", "miniDSP", "C-DSP 8x12", 192_000, PeqQConvention.Rbj, false),
        ("minidsp-c-dsp-8x12-dl", "miniDSP", "C-DSP 8x12 DL", 48_000, PeqQConvention.Rbj, false),
        ("minidsp-harmony-8x12-dsp", "miniDSP", "Harmony 8x12 DSP", 48_000, PeqQConvention.Rbj, false),
        ("jl-audio-twk-88", "JL Audio", "TwK 88", 48_000, PeqQConvention.Classic, false),
        ("jl-audio-twk-d8", "JL Audio", "TwK D8", 48_000, PeqQConvention.Classic, false),
        ("arc-audio-arc-1000-6-ips8-8", "ARC Audio", "ARC 1000.6 + IPS8.8", 96_000, PeqQConvention.Rbj, false)
    ];

    [Fact]
    public void StegPreset_IsInTheCatalogWithTheDeviceFigures()
    {
        DspProcessorPreset steg = Assert.Single(DspProcessorCatalog.Presets, preset => preset.Id == StegId);

        Assert.Same(steg, DspProcessorCatalog.Preset(StegId));
        Assert.Equal("STEG", steg.Manufacturer);
        Assert.Equal("SS-DSP12", steg.ModelName);
        Assert.Equal("STEG SS-DSP12", steg.DisplayName);
        Assert.Equal(192_000, steg.SampleRateHz);
        Assert.Equal(PeqQConvention.Rbj, steg.QConvention);
        Assert.Equal(0.01, steg.DelayStepMs);
        Assert.Equal(20.0, steg.MaxDelayMs);
        Assert.True(steg.PhaseControl);
        Assert.False(steg.FirFilters);
        Assert.Same(DspDeviceFacts.Steg, steg.Facts);
        Assert.True(DspDeviceFacts.Steg.Polarity);
        Assert.True(DspDeviceFacts.Steg.PhaseRotation);
        Assert.True(DspDeviceFacts.Steg.AllPass);
    }

    [Fact]
    public void StegProfile_StartsWithEveryFactUnverifiedAtTheCatalogDefaults()
    {
        DeviceProfile steg = DeviceProfile.FromPreset(StegId);

        Assert.Equal(StegId, steg.PresetId);
        Assert.Equal("STEG SS-DSP12", steg.DisplayName);
        Assert.Equal(PeqQConvention.Rbj, steg.QConvention);
        Assert.Equal(new DeviceFact<int>(192_000, FactStatus.Unverified), steg.SampleRateHz);
        Assert.Equal(new DeviceFact<double?>(0.01, FactStatus.Unverified), steg.DelayStepMs);
        Assert.Equal(new DeviceFact<double>(20.0, FactStatus.Unverified), steg.MaxDelayMs);
        Assert.Equal(new DeviceFact<bool>(true, FactStatus.Unverified), steg.Polarity);
        Assert.Equal(new DeviceFact<bool>(true, FactStatus.Unverified), steg.PhaseRotation);
        Assert.Equal(new DeviceFact<bool>(true, FactStatus.Unverified), steg.AllPass);
        Assert.True(steg.HasDelayStep);

        // Req. 1.3–1.5: rotation step, rotation and all-pass laws, gain range and step and crossover-frequency step are
        // unverified defaults: 5°, unknown laws, −20 to 0 dB in 0.5 dB steps and 1 Hz.
        Assert.Equal(new DeviceFact<double>(5.0, FactStatus.Unverified), steg.RotationStepDegrees);
        Assert.Equal(new DeviceFact<RotationLawFact?>(null, FactStatus.Unverified), steg.RotationLaw);
        Assert.Equal(new DeviceFact<AllPassLawFact?>(null, FactStatus.Unverified), steg.AllPassLaw);
        Assert.Equal(new DeviceFact<GainRange>(StegGain, FactStatus.Unverified), steg.OutputGain);
        Assert.Equal(new DeviceFact<double>(1.0, FactStatus.Unverified), steg.CrossoverFrequencyStepHz);
        Assert.False(steg.CanProposeRotation);
        Assert.False(steg.CanProposeAllPass);

        Assert.Equal(DeviceFactKeys.All, steg.Facts.Keys);
        Assert.All(steg.Facts.Values, fact =>
        {
            Assert.Equal(FactStatus.Unverified, fact.Status);
            Assert.Null(fact.Error);
        });
        Assert.Empty(steg.Overrides.Facts);

        DeviceGrid grid = steg.Grid;
        Assert.Equal(0.01, grid.DelayStepMs);
        Assert.Equal(2000, grid.MaxDelayTicks);
        Assert.Equal(20.0, grid.MaxDelayMs);
        Assert.Equal(StegGain, grid.Gain);
        Assert.Equal(1.0, grid.CrossoverFrequencyStepHz);
        Assert.Equal(192_000, grid.ProcessorSampleRateHz);
    }

    [Fact]
    public void StegGrid_UsesTheUnverifiedGainAndCrossoverFrequencySteps()
    {
        DeviceGrid grid = DeviceProfile.FromPreset(StegId).Grid;

        // Cut only, −20 to 0 dB in 0.5 dB steps (Req. 1.4).
        Assert.Equal(-12.5, grid.QuantizeGainDb(-12.3));
        Assert.Equal(0.0, grid.QuantizeGainDb(3.0));
        Assert.Equal(-20.0, grid.QuantizeGainDb(-26.0));

        // Whole hertz (Req. 1.5).
        Assert.Equal(80.0, grid.QuantizeFrequencyHz(80.4));
        Assert.Equal(81.0, grid.QuantizeFrequencyHz(80.5));
    }

    [Fact]
    public void StegFilterGrid_OffersTheSlopesTheSimulatorRealizesBetween6And48DbPerOctave()
    {
        DeviceProfile steg = DeviceProfile.FromPreset(StegId);

        Assert.Equal(FactStatus.Unverified, steg.FilterGrid.Status);
        Assert.Equal(
            new[] { CrossoverFilterFamily.Butterworth, CrossoverFilterFamily.LinkwitzRiley, CrossoverFilterFamily.Bessel },
            steg.Grid.Filters.Select(entry => entry.Family));
        Assert.Equal(new[] { 6, 12, 18, 24, 30, 36, 42, 48 }, SlopesOf(steg, CrossoverFilterFamily.Butterworth));
        Assert.Equal(new[] { 12, 24, 36, 48 }, SlopesOf(steg, CrossoverFilterFamily.LinkwitzRiley));
        Assert.Equal(new[] { 6, 12, 18, 24, 36, 48 }, SlopesOf(steg, CrossoverFilterFamily.Bessel));

        // 18 dB/oct exists for Butterworth but not for Linkwitz-Riley; the corner lands on the 1 Hz step.
        GridResult<FilterSetting> butterworth = steg.Grid.CheckFilter(
            new FilterSetting(CrossoverFilterFamily.Butterworth, 18, 80.4));
        Assert.Equal(GridStatus.Accepted, butterworth.Status);
        Assert.Equal(new FilterSetting(CrossoverFilterFamily.Butterworth, 18, 80.0), butterworth.Value);

        GridResult<FilterSetting> linkwitzRiley = steg.Grid.CheckFilter(
            new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 18, 80.0));
        Assert.Equal(GridStatus.Rejected, linkwitzRiley.Status);
        Assert.Equal("FILTER_SLOPE_NOT_ON_DEVICE", linkwitzRiley.Code);
        Assert.Equal(
            "A inclinação de 18 dB/oct não está disponível para Linkwitz-Riley neste perfil; use 12, 24, 36 ou 48 dB/oct.",
            linkwitzRiley.Message);

        GridResult<FilterSetting> chebyshev = steg.Grid.CheckFilter(
            new FilterSetting(CrossoverFilterFamily.Chebyshev, 24, 80.0));
        Assert.Equal(GridStatus.Rejected, chebyshev.Status);
        Assert.Equal("FILTER_FAMILY_NOT_ON_DEVICE", chebyshev.Code);
        Assert.Equal(
            "A família Chebyshev não está na grade de filtros deste perfil; use Butterworth, Linkwitz-Riley ou Bessel.",
            chebyshev.Message);
    }

    [Theory]
    [InlineData(1.379, 138, 1.38, "1.38", 47.36)]
    [InlineData(14.285, 1429, 14.29, "14.29", 490.43)]
    [InlineData(20.0, 2000, 20.0, "20.00", 686.4)]
    public void StegGrid_PutsADelayOnWholeHundredthsOfAMillisecondAndShowsItInCm(
        double requestedMs,
        int expectedTicks,
        double expectedMs,
        string shownMs,
        double expectedCm)
    {
        DeviceGrid grid = DeviceProfile.FromPreset(StegId).Grid;

        int ticks = grid.ToDelayTicks(requestedMs);

        Assert.Equal(expectedTicks, ticks);
        Assert.Equal(expectedMs, grid.DelayMs(ticks));
        Assert.Equal(shownMs, grid.DelayMs(ticks).ToString("F2", CultureInfo.InvariantCulture));
        Assert.Equal(ticks, grid.ToDelayTicks(grid.DelayMs(ticks)));
        // 343.2 m/s: 1 ms is 34.32 cm (Req. 2.10).
        Assert.Equal(expectedCm, grid.DelayCm(ticks));
        Assert.True(grid.CheckDelayTicks(ticks).IsAccepted);
    }

    [Fact]
    public void StegGrid_MarksADelayPastTheCeilingInfeasibleWithTheChannelAndTheExcess()
    {
        DeviceGrid grid = DeviceProfile.FromPreset(StegId).Grid;

        GridResult<int> check = grid.CheckDelayTicks(grid.ToDelayTicks(21.0), "Tweeter FL");

        Assert.Equal(GridStatus.Infeasible, check.Status);
        Assert.Equal(2100, check.Value);
        Assert.Equal("DELAY_ABOVE_CEILING", check.Code);
        Assert.Equal(1.0, check.ExcessMs);
        Assert.Equal("O delay de 21,00 ms do canal Tweeter FL passa do teto de 20,00 ms em 1,00 ms.", check.Message);
    }

    [Fact]
    public void UserEdit_StoresTheNewValueAsUserProvidedAndLeavesTheCatalogProfileAlone()
    {
        DeviceProfile catalog = DeviceProfile.FromPreset(StegId);
        var statedGain = new GainRange(MinDb: -30.0, MaxDb: 0.0, StepDb: 1.0);

        DeviceProfile edited = catalog.WithUserValue(DeviceFactKeys.GainRange, statedGain);

        Assert.Equal(new DeviceFact<GainRange>(statedGain, FactStatus.UserProvided), edited.OutputGain);
        Assert.Equal(FactStatus.UserProvided, edited.Facts[DeviceFactKeys.GainRange].Status);
        Assert.All(
            edited.Facts.Where(fact => fact.Key != DeviceFactKeys.GainRange),
            fact => Assert.Equal(FactStatus.Unverified, fact.Value.Status));
        // The car's layer, which the project stores, holds just the stated fact.
        KeyValuePair<string, DeviceFact<object>> stored = Assert.Single(edited.Overrides.Facts);
        Assert.Equal(DeviceFactKeys.GainRange, stored.Key);
        Assert.Equal(new DeviceFact<object>(statedGain, FactStatus.UserProvided), stored.Value);
        // The grid follows the stated range and step.
        Assert.Equal(-25.0, edited.Grid.QuantizeGainDb(-25.4));
        Assert.Equal(-30.0, edited.Grid.QuantizeGainDb(-40.0));

        Assert.Equal(new DeviceFact<GainRange>(StegGain, FactStatus.Unverified), catalog.OutputGain);
        Assert.Empty(catalog.Overrides.Facts);
    }

    [Fact]
    public void UserEdit_OfAVerifiedFactMarksItUserProvidedWithoutTheFit()
    {
        var fit = new FitError(MagnitudeRmsDb: 0.1, MagnitudeMaxDb: 0.3, PhaseRmsDeg: 1.2, PhaseMaxDeg: 3.4);
        DeviceProfile verified = DeviceProfile.FromPreset(StegId)
            .WithFingerprint(DeviceFactKeys.RotationStepDegrees, 5.0, fit);
        Assert.Equal(new DeviceFact<double>(5.0, FactStatus.Verified, fit), verified.RotationStepDegrees);

        DeviceProfile edited = verified.WithUserValue(DeviceFactKeys.RotationStepDegrees, 2.5);

        Assert.Equal(new DeviceFact<double>(2.5, FactStatus.UserProvided), edited.RotationStepDegrees);
    }

    [Fact]
    public void OtherPresets_KeepTheirCatalogFiguresAndTheEngineDefaults()
    {
        foreach (var original in OriginalPresets)
        {
            DspProcessorPreset? preset = DspProcessorCatalog.Preset(original.Id);
            Assert.True(preset is not null, $"'{original.Id}' is no longer in the catalog.");
            Assert.Equal(
                (original.Manufacturer, original.Model, original.SampleRateHz, original.QConvention, original.PhaseControl),
                (preset.Manufacturer, preset.ModelName, preset.SampleRateHz, preset.QConvention, preset.PhaseControl));
            Assert.Null(preset.MaxDelayMs);
            Assert.False(preset.FirFilters);
            Assert.Null(preset.DelayStepMs);
            Assert.Null(preset.Facts);
            Assert.Equal(AutoAlignmentEngine.DefaultMaxDelayMs, preset.ToProfile().MaxDelayMs);

            // Req. 1.9 and 2.9: the effective profile keeps the rate, the Q convention and the ceiling the model had,
            // and without a stated delay step its grid steps by the sample period.
            DeviceProfile profile = DeviceProfile.FromPreset(original.Id);
            Assert.Equal(original.SampleRateHz, profile.SampleRateHz.Value);
            Assert.Equal(original.QConvention, profile.QConvention);
            Assert.Equal(AutoAlignmentEngine.DefaultMaxDelayMs, profile.MaxDelayMs.Value);
            Assert.False(profile.HasDelayStep);
            Assert.Equal(1000.0 / original.SampleRateHz, profile.Grid.DelayStepMs);
            Assert.Equal(AutoAlignmentEngine.DefaultMaxDelayMs, profile.Grid.MaxDelayMs, 9);
        }
    }

    private static int[] SlopesOf(DeviceProfile profile, CrossoverFilterFamily family) =>
        profile.FilterGrid.Value.Single(entry => entry.Family == family).Slopes.ToArray();
}
