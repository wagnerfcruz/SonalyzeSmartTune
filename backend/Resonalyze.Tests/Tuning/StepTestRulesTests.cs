using Resonalyze.Dsp;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>The T20 supervised step test and the rules that keep its certifications honest: a peak at the ADC or an
/// acoustic THD reading alone never certifies excursion, temperature or amplifier clipping.</summary>
public class StepTestRulesTests
{
    [Fact]
    public void OnlyTheSupervisedTestCertifiesAmplifierClipping()
    {
        // A trial that observed clipping at a step whose instrument sees the amplifier's output certifies it.
        Assert.True(EnvelopeRules.CertifiesAmplifierClipping(Trial(clipping: -3.0)));
        Assert.False(EnvelopeRules.CertifiesAmplifierClipping(Trial(clipping: null)));
        Assert.False(EnvelopeRules.CertifiesAmplifierClipping(null));

        // The readings the app already takes — an ADC peak, an acoustic THD — are not a trial and never certify it.
        Assert.False(EnvelopeRules.CertifiesAmplifierClipping(AdcPeakOnly()));
        Assert.False(EnvelopeRules.CertifiesAmplifierClipping(AcousticThdOnly()));
    }

    [Theory]
    [InlineData(StepTestInstrument.DspMeter, 10.0, 4.0)]
    [InlineData(StepTestInstrument.DspMeter, null, null)]
    [InlineData(StepTestInstrument.Multimeter, null, 4.0)]
    [InlineData(StepTestInstrument.Multimeter, 10.0, null)]
    [InlineData(StepTestInstrument.Multimeter, 0.0, 4.0)]
    [InlineData(StepTestInstrument.Multimeter, 10.0, 0.0)]
    public void ClippingObservedOnAnInstrumentThatDoesNotSeeTheOutput_CertifiesNothing(
        StepTestInstrument instrument, double? rmsVoltage, double? loadOhms)
    {
        // The adversarial cases: a DSP meter reads the digital level, and a multimeter with no voltage or no load read
        // nothing. Clipping observed there is not a certificate, whatever the flag says.
        var trial = new StepTestTrial(
            "sub",
            new[]
            {
                new StepTestStep(
                    -3.0, rmsVoltage, loadOhms, Bridged: false, 50.0, instrument,
                    CompressionObserved: true, ClippingObserved: true)
            });

        Assert.False(EnvelopeRules.CertifiesAmplifierClipping(trial));
        Assert.False(EnvelopeRules.CertifiesExcursion(trial));
    }

    [Theory]
    [InlineData(StepTestInstrument.Oscilloscope)]
    [InlineData(StepTestInstrument.AudioAnalyzer)]
    public void ClippingObservedOnAnInstrumentThatSeesTheOutput_CertifiesIt(StepTestInstrument instrument)
    {
        var trial = new StepTestTrial(
            "sub",
            new[]
            {
                new StepTestStep(
                    -3.0, RmsVoltage: null, LoadOhms: null, Bridged: false, 50.0, instrument,
                    ClippingObserved: true)
            });

        Assert.True(EnvelopeRules.CertifiesAmplifierClipping(trial));
    }

    [Fact]
    public void AMultimeterThatReadAVoltageAcrossALoad_CertifiesClipping()
    {
        var trial = new StepTestTrial(
            "sub",
            new[]
            {
                new StepTestStep(
                    -3.0, RmsVoltage: 10.0, LoadOhms: 4.0, Bridged: false, 50.0, StepTestInstrument.Multimeter,
                    ClippingObserved: true)
            });

        Assert.True(EnvelopeRules.CertifiesAmplifierClipping(trial));
    }

    [Fact]
    public void OnlyTheSupervisedTestCertifiesExcursion()
    {
        // Excursion is mechanical: no reading this app takes certifies it, not even a compression observed on an
        // electrical step. The rule is stated in code so a caller cannot pass a compression reading off as a certificate.
        Assert.False(EnvelopeRules.CertifiesExcursion(Trial(compression: -6.0)));
        Assert.False(EnvelopeRules.CertifiesExcursion(Trial(compression: null)));
        Assert.False(EnvelopeRules.CertifiesExcursion(null));
        Assert.False(EnvelopeRules.CertifiesExcursion(AdcPeakOnly()));
        Assert.False(EnvelopeRules.CertifiesExcursion(AcousticThdOnly()));
    }

    [Fact]
    public void NoReadingThisAppTakesCertifiesTheThermalLimit()
    {
        // Temperature is never certified: not by a trial that observed compression, not by clipping, not by any other
        // reading. The rule is stated in code so a caller cannot pass a THD reading off as a thermal certificate.
        Assert.False(EnvelopeRules.CertifiesThermalLimit(Trial(compression: -6.0, clipping: -3.0)));
        Assert.False(EnvelopeRules.CertifiesThermalLimit(AdcPeakOnly()));
        Assert.False(EnvelopeRules.CertifiesThermalLimit(AcousticThdOnly()));
        Assert.False(EnvelopeRules.CertifiesThermalLimit(null));
    }

    [Fact]
    public void TheOnsetsAreReadFromTheStepsInTheOrderTheyRan()
    {
        var trial = new StepTestTrial(
            "sub",
            new[]
            {
                Step(-12.0),
                Step(-9.0, compression: true),
                Step(-6.0, compression: true, clipping: true),
                Step(-3.0, clipping: true)
            });

        StepTestTrial withOnsets = trial.WithOnsetsFromSteps();

        Assert.Equal(-9.0, withOnsets.ObservedCompressionOnsetDb);
        Assert.Equal(-6.0, withOnsets.ObservedClippingOnsetDb);
    }

    [Fact]
    public void ATrialThatObservedNothingKeepsItsOnsetsUnknown()
    {
        var trial = new StepTestTrial("sub", new[] { Step(-12.0), Step(-9.0) });

        StepTestTrial withOnsets = trial.WithOnsetsFromSteps();

        Assert.Null(withOnsets.ObservedCompressionOnsetDb);
        Assert.Null(withOnsets.ObservedClippingOnsetDb);
    }

    [Fact]
    public void TheEnvelopeCarriesTheTrialLimitsAsMeasured()
    {
        StepTestTrial trial = Trial(compression: -6.0, clipping: -3.0, ceiling: 4.0, range: 9.0);
        ChannelEnvelope envelope = EnvelopeRules.EnvelopeOf("sub", trial);

        Assert.Equal("sub", envelope.ChannelId);
        Assert.Equal(LimitOrigin.Measured, envelope.CompressionOnsetDb.Origin);
        Assert.Equal(-6.0, envelope.CompressionOnsetDb.Value);
        Assert.Equal(LimitOrigin.Measured, envelope.ClippingOnsetDb.Origin);
        Assert.Equal(-3.0, envelope.ClippingOnsetDb.Value);
        Assert.Equal(LimitOrigin.Measured, envelope.MaxGainCeilingDb.Origin);
        Assert.Equal(4.0, envelope.MaxGainCeilingDb.Value);
        Assert.Equal(LimitOrigin.Measured, envelope.TestedRangeDb.Origin);
        Assert.Equal(9.0, envelope.TestedRangeDb.Value);

        // A limit the trial did not read stays unknown, never nominal.
        Assert.Equal(LimitOrigin.Unknown, envelope.DigitalHeadroomDb.Origin);
        Assert.Null(envelope.DigitalHeadroomDb.Value);
    }

    [Fact]
    public void TheEnvelopeOfTheMapCoversEveryDriverInTheMapOrder()
    {
        GainStageMap map = EnvelopeDomainTests.Map();
        var trials = new[] { Trial(compression: -6.0) with { ChannelId = "midbass-l" } };

        OperationalEnvelope envelope = EnvelopeRules.EnvelopeOf(map, trials);

        // One envelope per driver, in the map's order; the tested channel carries its reading, the others stay unknown.
        Assert.Equal(new[] { "sub", "midbass-l", "midbass-r" }, envelope.Channels.Select(channel => channel.ChannelId));
        Assert.Equal(-6.0, envelope.Channel("midbass-l")!.CompressionOnsetDb.Value);
        Assert.Equal(LimitOrigin.Unknown, envelope.Channel("sub")!.CompressionOnsetDb.Origin);
        Assert.Equal(LimitOrigin.Unknown, envelope.Channel("midbass-r")!.CompressionOnsetDb.Origin);
    }

    [Fact]
    public void TheLastTrialOfAChannelIsTheOneTheEnvelopeReads()
    {
        GainStageMap map = EnvelopeDomainTests.Map();
        var trials = new[]
        {
            Trial(compression: -6.0) with { ChannelId = "sub" },
            Trial(compression: -9.0) with { ChannelId = "sub" }
        };

        OperationalEnvelope envelope = EnvelopeRules.EnvelopeOf(map, trials);

        Assert.Equal(-9.0, envelope.Channel("sub")!.CompressionOnsetDb.Value);
    }

    [Fact]
    public void AChannelWithoutATrialReportsTheMapsNominalSpecificationAsNominal()
    {
        // The map states the front amplifier's gain range (0 to 6 dB), so a channel with no trial reports a NOMINAL gain
        // ceiling — never a measured one, and never unknown when the map states it.
        GainStageMap map = EnvelopeDomainTests.Map();

        OperationalEnvelope envelope = EnvelopeRules.EnvelopeOf(map, Array.Empty<StepTestTrial>());

        ChannelEnvelope midbass = envelope.Channel("midbass-l")!;
        Assert.Equal(LimitOrigin.Nominal, midbass.MaxGainCeilingDb.Origin);
        Assert.Equal(6.0, midbass.MaxGainCeilingDb.Value);
        Assert.Null(midbass.MaxGainCeilingDb.MeasuredValue);

        // Everything the map does not state stays unknown.
        Assert.Equal(LimitOrigin.Unknown, midbass.ElectricalHeadroomDb.Origin);
        Assert.Equal(LimitOrigin.Unknown, midbass.CompressionOnsetDb.Origin);
        Assert.Equal(LimitOrigin.Unknown, midbass.ClippingOnsetDb.Origin);
        Assert.Equal(LimitOrigin.Unknown, midbass.TestedRangeDb.Origin);
    }

    [Fact]
    public void AChannelWithNoAmplifierInTheMapReportsAnUnknownCeiling()
    {
        // The map has no amplifier feeding the right midbass, so nothing states its ceiling: unknown, not nominal.
        GainStageMap map = EnvelopeDomainTests.Map();

        OperationalEnvelope envelope = EnvelopeRules.EnvelopeOf(map, Array.Empty<StepTestTrial>());

        ChannelEnvelope right = envelope.Channel("midbass-r")!;
        Assert.Equal(LimitOrigin.Unknown, right.MaxGainCeilingDb.Origin);
        Assert.Null(right.MaxGainCeilingDb.Value);
    }

    [Fact]
    public void ATrialOverridesTheNominalSpecificationWithAMeasuredOne()
    {
        // A trial that read the ceiling reports it as measured, which is stronger than the map's nominal figure.
        GainStageMap map = EnvelopeDomainTests.Map();
        var trials = new[] { Trial(ceiling: 3.0) with { ChannelId = "midbass-l" } };

        OperationalEnvelope envelope = EnvelopeRules.EnvelopeOf(map, trials);

        ChannelEnvelope midbass = envelope.Channel("midbass-l")!;
        Assert.Equal(LimitOrigin.Measured, midbass.MaxGainCeilingDb.Origin);
        Assert.Equal(3.0, midbass.MaxGainCeilingDb.Value);
    }

    // A trial that observed clipping and compression, with the reserves stated.
    private static StepTestTrial Trial(
        double? compression = null, double? clipping = null, double? ceiling = null, double? range = null) =>
        new(
            "sub",
            new[] { Step(-12.0), Step(-6.0, compression: compression is not null, clipping: clipping is not null) },
            DigitalHeadroomDb: null,
            ElectricalHeadroomDb: null,
            MaxGainCeilingDb: ceiling,
            ObservedCompressionOnsetDb: compression,
            ObservedClippingOnsetDb: clipping,
            TestedRangeDb: range);

    // A reading with only the microphone's peak: the app's own capture, which sees nothing of the amplifier.
    private static StepTestTrial AdcPeakOnly() => new(
        "sub",
        new[] { new StepTestStep(-6.0, RmsVoltage: null, LoadOhms: null, Bridged: false, 50.0, StepTestInstrument.DspMeter) });

    // A reading with only the acoustic THD: the room's and the driver's distortion folded into one number.
    private static StepTestTrial AcousticThdOnly() => new(
        "sub",
        new[] { new StepTestStep(-6.0, RmsVoltage: null, LoadOhms: null, Bridged: false, 50.0, StepTestInstrument.DspMeter) });

    private static StepTestStep Step(double level, bool compression = false, bool clipping = false) =>
        new(
            level,
            RmsVoltage: 10.0,
            LoadOhms: 4.0,
            Bridged: false,
            FrequencyHz: 50.0,
            Instrument: StepTestInstrument.Multimeter,
            NoiseFloorDbfs: -80.0,
            ReferenceLevelDbfs: -6.0,
            CompressionObserved: compression,
            ClippingObserved: clipping);
}

/// <summary>The T20 mechanical protection: the Fs floor of a high-pass and the subsonic filter of a vented box.</summary>
public class DriverProtectionTests
{
    [Theory]
    [InlineData(70.0, 24, 140.0)]
    [InlineData(70.0, 36, 140.0)]
    [InlineData(70.0, 12, 210.0)]
    [InlineData(70.0, 6, 280.0)]
    [InlineData(70.0, 18, 210.0)]
    public void TheFloorRisesAsTheSlopeFalls(double fs, int slope, double expected)
    {
        Assert.Equal(expected, DriverProtection.MinSafeHighPassHz(fs, slope));
        Assert.Equal(expected / fs, DriverProtection.MultipleFor(slope));
    }

    [Fact]
    public void ADriverWhoseFsNobodyStatedHasNoFloor()
    {
        Assert.Null(DriverProtection.MinSafeHighPassHz(null, 24));
        Assert.Null(DriverProtection.MinSafeHighPassHz(0.0, 24));
        Assert.Null(DriverProtection.MinSafeHighPassHz(double.NaN, 24));
    }

    [Fact]
    public void AHighPassAtOrAboveTheFloorIsSafe()
    {
        var atFloor = new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 140.0);
        var aboveFloor = new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 160.0);
        var belowFloor = new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 139.0);
        var shallowBelow = new FilterSetting(CrossoverFilterFamily.Butterworth, 6, 200.0);

        Assert.True(DriverProtection.IsSafeHighPass(atFloor, 70.0));
        Assert.True(DriverProtection.IsSafeHighPass(aboveFloor, 70.0));
        Assert.False(DriverProtection.IsSafeHighPass(belowFloor, 70.0));

        // A 6 dB/oct filter needs 4×Fs, so 200 Hz on a 70 Hz driver is below the 280 Hz floor.
        Assert.False(DriverProtection.IsSafeHighPass(shallowBelow, 70.0));
    }

    [Fact]
    public void AHighPassWithoutAnFsToEnforceIsNeverRefused()
    {
        var low = new FilterSetting(CrossoverFilterFamily.Butterworth, 6, 40.0);
        Assert.True(DriverProtection.IsSafeHighPass(low, null));
        Assert.True(DriverProtection.IsSafeHighPass(null, 70.0));
    }

    [Fact]
    public void TheFloorsOfTheMapCoverOnlyTheDriversThatStateAnFs()
    {
        GainStageMap map = EnvelopeDomainTests.Map();

        IReadOnlyDictionary<string, double> floors = DriverProtection.FloorsOf(map, steepestSlopeDbPerOctave: 48);

        // The sub states Fs 28 Hz and the midbasses 70 Hz; every driver of the map states one, so all three are covered.
        Assert.Equal(3, floors.Count);
        Assert.Equal(56.0, floors["sub"]);
        Assert.Equal(140.0, floors["midbass-l"]);
        Assert.Equal(140.0, floors["midbass-r"]);
    }

    [Fact]
    public void ASubsonicFilterAtOrBelowTheDuctTuningProtectsTheDriver()
    {
        var atTuning = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 32.0);
        var belowTuning = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 28.0);
        var aboveTuning = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 40.0);

        Assert.True(new SubsonicProtection(atTuning, SubBoxKind.Vented, 32.0).IsAtOrBelowTuning);
        Assert.True(new SubsonicProtection(belowTuning, SubBoxKind.Vented, 32.0).IsAtOrBelowTuning);
        Assert.False(new SubsonicProtection(aboveTuning, SubBoxKind.Vented, 32.0).IsAtOrBelowTuning);

        // A sealed box has no duct to unload, and a tuning nobody stated cannot be checked.
        Assert.True(new SubsonicProtection(aboveTuning, SubBoxKind.Sealed, 32.0).IsAtOrBelowTuning);
        Assert.True(new SubsonicProtection(aboveTuning, SubBoxKind.Vented, null).IsAtOrBelowTuning);
        Assert.False(SubsonicProtection.None.IsActive);
        Assert.True(SubsonicProtection.None.IsAtOrBelowTuning);
    }
}

/// <summary>The T20 crossover locks: the THD limit per junction class and the bass low-pass bounds.</summary>
public class CrossoverLocksTests
{
    [Fact]
    public void EachJunctionClassCarriesItsOwnThdLimit()
    {
        Assert.Equal(10.0, JunctionClass.Bass.ThdWarnPercent);
        Assert.Equal(3.0, JunctionClass.MidbassMid.ThdWarnPercent);
        Assert.Equal(2.0, JunctionClass.MidTweeter.ThdWarnPercent);
    }

    [Fact]
    public void TheOptionsReadTheJunctionsOwnLimitAndAnOverrideWins()
    {
        var options = new PlannerOptions();

        // Null reads each junction's own limit.
        Assert.Null(options.ThdWarnPercent);
        Assert.Equal(10.0, options.ThdWarnPercentOf(JunctionClass.Bass));
        Assert.Equal(3.0, options.ThdWarnPercentOf(JunctionClass.MidbassMid));
        Assert.Equal(2.0, options.ThdWarnPercentOf(JunctionClass.MidTweeter));

        // A stated number overrides every junction with it.
        var overridden = options with { ThdWarnPercent = 5.0 };
        Assert.Equal(5.0, overridden.ThdWarnPercentOf(JunctionClass.Bass));
        Assert.Equal(5.0, overridden.ThdWarnPercentOf(JunctionClass.MidbassMid));
        Assert.Equal(5.0, overridden.ThdWarnPercentOf(JunctionClass.MidTweeter));
    }

    [Fact]
    public void TheThdLabelStatesTheJunctionsOwnLimit()
    {
        Assert.Equal("Distorção acima de 10 % na banda da junção.", CrossoverPlanner.ThdWarningLabelOf(JunctionClass.Bass));
        Assert.Equal("Distorção acima de 3 % na banda da junção.", CrossoverPlanner.ThdWarningLabelOf(JunctionClass.MidbassMid));
        Assert.Equal("Distorção acima de 2 % na banda da junção.", CrossoverPlanner.ThdWarningLabelOf(JunctionClass.MidTweeter));
    }

    [Fact]
    public void TheBassLowPassReaches200HzAndTheHighPassStaysAt125()
    {
        // The low-pass reaches 200 Hz so a sub with an early natural roll-off can still cross acoustically at 80–100 Hz;
        // the high-pass stays at 125 Hz, and the acoustic leak gates are untouched.
        Assert.Equal((40.0, 200.0), JunctionClass.Bass.LowPassBounds);
        Assert.Equal((40.0, 125.0), JunctionClass.Bass.HighPassBounds);
        Assert.Equal(-24.0, JunctionConstants.LeakDb);
        Assert.Equal(-30.0, JunctionConstants.UpperLeakDb);
    }

    [Fact]
    public void TheLatticeOffersSubLowPassesAbove125Hz()
    {
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");

        IReadOnlyList<FilterSetting> lowPasses = CrossoverCandidateSpace.Lattice(
            profile, JunctionClass.Bass.LowPassBounds);

        // The widened bounds really reach the lattice: corners above 125 Hz are offered, on the device's own grid.
        Assert.Contains(lowPasses, filter => filter.FrequencyHz > 125.0);
        Assert.All(lowPasses, filter => Assert.InRange(filter.FrequencyHz, 40.0, 200.0));
    }
}
