using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Export;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Clinical audit Wave 2 regression tests covering N06 (export reproduces realizable configuration and grid precision)
/// and N07 (mathematical identity of complex frequency grids).
/// </summary>
public sealed class ClinicalAuditWave2Tests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");
    private static readonly DeviceProfile Neutral = DeviceProfile.FromPreset(DspProcessorCatalog.NeutralPresetId);

    // ===============================================================================================================
    // N06 — EXPORTAÇÃO PRECISA REPRODUZIR A CONFIGURAÇÃO REALIZÁVEL
    // ===============================================================================================================

    [Fact]
    public void N06_OffGridHighPassOrLowPassFrequencyIsRefusedAtExport()
    {
        CarSetup car = SingleMidbassCar();

        // Steg crossover frequency step is 1.0 Hz; 80.3 Hz is off-grid and must be refused instead of silently exported.
        ConfigVersion offGridHpf = Version(new ChannelConfig(
            "mb-left", 0.0, false, 0.0,
            HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.3),
            LowPass: null, RotationDegrees: null, AllPass: null, FiltersDeclared: true,
            PeqBank: DeclaredPeqBank.ConfirmedEmpty));

        DspExportRefusal hpfRefusal = Assert.Throws<DspExportRefusal>(() =>
            DspExporter.Export(offGridHpf, Steg, car, DspExporter.Format("equalizer-apo")));
        Assert.Equal(DspExportCodes.OffGridCode, hpfRefusal.Code);

        ConfigVersion offGridLpf = Version(new ChannelConfig(
            "mb-left", 0.0, false, 0.0,
            HighPass: null,
            LowPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 2_500.4),
            RotationDegrees: null, AllPass: null, FiltersDeclared: true,
            PeqBank: DeclaredPeqBank.ConfirmedEmpty));

        DspExportRefusal lpfRefusal = Assert.Throws<DspExportRefusal>(() =>
            DspExporter.Export(offGridLpf, Steg, car, DspExporter.Format("equalizer-apo")));
        Assert.Equal(DspExportCodes.OffGridCode, lpfRefusal.Code);
    }

    [Fact]
    public void N06_OffGridOutputGainIsRefusedAtExport()
    {
        CarSetup car = SingleMidbassCar();

        // Steg gain step is 0.5 dB; -3.27 dB is off-grid.
        ConfigVersion offGridGain = Version(new ChannelConfig(
            "mb-left", 0.0, false, -3.27,
            HighPass: null, LowPass: null, RotationDegrees: null, AllPass: null, FiltersDeclared: true,
            PeqBank: DeclaredPeqBank.ConfirmedEmpty));

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() =>
            DspExporter.Export(offGridGain, Steg, car, DspExporter.Format("equalizer-apo")));
        Assert.Equal(DspExportCodes.OffGridCode, refusal.Code);
    }

    [Fact]
    public void N06_UnsupportedPhaseRotationControlIsRefusedAtExport()
    {
        CarSetup car = SingleMidbassCar();

        // Neutral generic profile does not declare phase rotation support.
        ConfigVersion withRotation = Version(new ChannelConfig(
            "mb-left", 0.0, false, 0.0,
            HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0),
            LowPass: null, RotationDegrees: 45.0, AllPass: null, FiltersDeclared: true,
            PeqBank: DeclaredPeqBank.ConfirmedEmpty));

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() =>
            DspExporter.Export(withRotation, Neutral, car, DspExporter.Format("equalizer-apo")));
        Assert.Equal(DspExportCodes.UnsupportedControlCode, refusal.Code);
    }

    [Fact]
    public void N06_UnsupportedAllPassControlIsRefusedAtExport()
    {
        CarSetup car = SingleMidbassCar();

        // Neutral generic profile does not declare all-pass support.
        ConfigVersion withAllPass = Version(new ChannelConfig(
            "mb-left", 0.0, false, 0.0,
            HighPass: null, LowPass: null, RotationDegrees: null,
            AllPass: new AllPassSetting(2, 300.0, 0.8),
            FiltersDeclared: true,
            PeqBank: DeclaredPeqBank.ConfirmedEmpty));

        DspExportRefusal refusal = Assert.Throws<DspExportRefusal>(() =>
            DspExporter.Export(withAllPass, Neutral, car, DspExporter.Format("equalizer-apo")));
        Assert.Equal(DspExportCodes.UnsupportedControlCode, refusal.Code);
    }

    [Fact]
    public void N06_ManualInstructionsPreserveDeviceGridPrecision()
    {
        // Fine 0.005 ms delay step and 0.1 Hz crossover step, both user-provided so the grid reflects them.
        DeviceProfile fineProfile = DeviceProfile.FromPreset("steg-ss-dsp12", ProfileOverrides.Empty
            .With(DeviceFactKeys.CrossoverFrequencyStepHz, 0.1, FactStatus.UserProvided)
            .With(DeviceFactKeys.DelayStepMs, 0.005, FactStatus.UserProvided));
        CarSetup car = SingleMidbassCar();

        ConfigVersion fineConfig = Version(new ChannelConfig(
            "mb-left",
            DelayMs: 1.375,
            Invert: false,
            GainDb: -2.5,
            HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.5),
            LowPass: null,
            RotationDegrees: null,
            AllPass: null,
            FiltersDeclared: true,
            PeqBank: DeclaredPeqBank.ConfirmedEmpty));

        DspExportPackage package = DspExporter.Export(fineConfig, fineProfile, car, DspExporter.Format("equalizer-apo"));
        DspChannelFile file = Assert.Single(package.Files);

        DspOmittedField delayField = Assert.Single(file.OmittedOrManualFields, f => f.Field == "delay");
        Assert.Contains("1,375", delayField.Guidance, StringComparison.Ordinal);

        DspOmittedField hpfField = Assert.Single(file.OmittedOrManualFields, f => f.Field == "highPass");
        Assert.Contains("80,5", hpfField.Guidance, StringComparison.Ordinal);
    }

    [Fact]
    public void N06_DelayStepWithoutAShortDecimalKeepsFourDigits()
    {
        // One sample at 48 kHz: 7 steps are 0.145833 ms, which two decimals would round to 0.15.
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12", ProfileOverrides.Empty
            .With(DeviceFactKeys.DelayStepMs, 1.0 / 48.0, FactStatus.UserProvided));
        ConfigVersion version = Version(new ChannelConfig(
            "mb-left", profile.Grid.DelayMs(7), false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty));

        DspChannelFile file = Assert.Single(
            DspExporter.Export(version, profile, SingleMidbassCar(), DspExporter.Format("equalizer-apo")).Files);
        Assert.Contains("0,1458", Assert.Single(file.OmittedOrManualFields, f => f.Field == "delay").Guidance, StringComparison.Ordinal);
    }

    [Fact]
    public void N06_ValidRealizableConfigurationExportsCleanly()
    {
        CarSetup car = SingleMidbassCar();
        ConfigVersion valid = Version(new ChannelConfig(
            "mb-left",
            DelayMs: 1.38,
            Invert: true,
            GainDb: -3.0,
            HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 100.0),
            LowPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 2_500.0),
            RotationDegrees: 45.0,
            AllPass: new AllPassSetting(2, 300.0, 0.8),
            FiltersDeclared: true,
            PeqBank: DeclaredPeqBank.ConfirmedEmpty));

        DspExportPackage package = DspExporter.Export(valid, Steg, car, DspExporter.Format("equalizer-apo"));
        Assert.Single(package.Files);
        Assert.Single(package.Sheet.Rows);
    }

    // ===============================================================================================================
    // N07 — IDENTIDADE MATEMÁTICA DE GRADES COMPLEXAS
    // ===============================================================================================================

    [Fact]
    public void N07_FromGridRejectsNonFiniteNonPositiveOrNonAscendingFrequencies()
    {
        Complex[] values = { Complex.One, Complex.One, Complex.One };

        Assert.Throws<ArgumentException>(() => ElectricalResponse.FromGrid(new[] { 100.0, double.NaN, 1_000.0 }, values));
        Assert.Throws<ArgumentException>(() => ElectricalResponse.FromGrid(new[] { 100.0, double.PositiveInfinity, 1_000.0 }, values));
        Assert.Throws<ArgumentException>(() => ElectricalResponse.FromGrid(new[] { 0.0, 100.0, 1_000.0 }, values));
        Assert.Throws<ArgumentException>(() => ElectricalResponse.FromGrid(new[] { -20.0, 100.0, 1_000.0 }, values));
        Assert.Throws<ArgumentException>(() => ElectricalResponse.FromGrid(new[] { 100.0, 100.0, 1_000.0 }, values));
        Assert.Throws<ArgumentException>(() => ElectricalResponse.FromGrid(new[] { 100.0, 500.0, 400.0 }, values));
    }

    [Fact]
    public void N07_RelativeToRejectsMaterialFrequencyShift()
    {
        // Counterexample from audit: 20000 Hz vs 19998.1 Hz (1.9 Hz shift, material relative error ~9.5e-5) MUST be rejected.
        double[] gridA = { 20.0, 1_000.0, 20_000.0 };
        double[] gridB = { 20.0, 1_000.0, 19_998.1 };
        Complex[] ones = { Complex.One, Complex.One, Complex.One };

        ElectricalResponse a = ElectricalResponse.FromGrid(gridA, ones);
        ElectricalResponse b = ElectricalResponse.FromGrid(gridB, ones);

        Assert.Throws<ArgumentException>(() => a.RelativeTo(b));
    }

    [Fact]
    public void N07_RelativeToAcceptsDoubleRepresentationJitter()
    {
        double[] gridA = { 20.0, 1_000.0, 20_000.0 };
        double[] gridB = { 20.0, 1_000.0 * (1.0 + 1e-11), 20_000.0 * (1.0 - 1e-11) };
        Complex[] ones = { Complex.One, Complex.One, Complex.One };

        ElectricalResponse a = ElectricalResponse.FromGrid(gridA, ones);
        ElectricalResponse b = ElectricalResponse.FromGrid(gridB, ones);

        ElectricalResponse ratio = a.RelativeTo(b);
        Assert.Equal(3, ratio.Count);
        Assert.Equal(1.0, ratio[2].Magnitude, 9);
    }

    [Fact]
    public void N07_JunctionReaderSumRejectsMismatchedFrequencyGrid()
    {
        var first = new PointSpectrum(
            new[] { 40.0, 80.0, 160.0 },
            new Complex?[] { Complex.One, Complex.One, Complex.One },
            48_000);
        var shifted = new PointSpectrum(
            new[] { 40.0, 80.5, 160.0 },
            new Complex?[] { Complex.One, Complex.One, Complex.One },
            48_000);
        var nanGrid = new PointSpectrum(
            new[] { 40.0, double.NaN, 160.0 },
            new Complex?[] { Complex.One, Complex.One, Complex.One },
            48_000);

        Assert.Throws<ArgumentException>(() => JunctionReader.Sum(first, shifted));
        Assert.Throws<ArgumentException>(() => JunctionReader.Sum(first, nanGrid));
    }

    [Fact]
    public void N07_SumPredictorSumRejectsMismatchedFrequencyGrid()
    {
        var plantSub = new ChannelPlant(
            "sub",
            "p5",
            new PointSpectrum(
                new[] { 40.0, 80.0, 160.0 },
                new Complex?[] { Complex.One, Complex.One, Complex.One },
                48_000));
        var plantMbShifted = new ChannelPlant(
            "mb-left",
            "p5",
            new PointSpectrum(
                new[] { 40.0, 80.5, 160.0 },
                new Complex?[] { Complex.One, Complex.One, Complex.One },
                48_000));

        var chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal)
        {
            ["sub"] = new ChannelChain(),
            ["mb-left"] = new ChannelChain()
        };

        Assert.Throws<ArgumentException>(() => SumPredictor.Sum(
            Steg,
            new[] { plantSub, plantMbShifted },
            chains,
            new[] { "sub", "mb-left" },
            "p5"));
    }

    // ===============================================================================================================
    // Helpers
    // ===============================================================================================================

    private static CarSetup SingleMidbassCar() =>
        new(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("mb-left", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 70.0)
            });

    private static ConfigVersion Version(params ChannelConfig[] channels) =>
        new("v1", 1, ConfigKind.Manual, Now, "exportação", null, Array.AsReadOnly(channels));
}
