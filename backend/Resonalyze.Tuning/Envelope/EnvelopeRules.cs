namespace Resonalyze.Tuning.Envelope;

/// <summary>
/// The rules that keep the envelope honest (T20): what a supervised test may certify and what it may not. The
/// acceptance rule is stated in code, not in a comment — a peak at the ADC or an acoustic THD reading alone never
/// certifies excursion, temperature or amplifier clipping, because none of them sees the amplifier's output.
/// </summary>
public static class EnvelopeRules
{
    /// <summary>
    /// True when the reading certifies the amplifier's electrical clipping: the trial must have observed clipping at a
    /// step whose instrument really sees the amplifier's output — an oscilloscope or an audio analyzer, or a multimeter
    /// that read a positive RMS voltage across a positive load. A DSP meter reads the digital level, never the load's
    /// voltage, and a step with no voltage reading certifies nothing; neither does an ADC peak or an acoustic THD
    /// reading, which fold the microphone's and the room's distortion into one number.
    /// </summary>
    public static bool CertifiesAmplifierClipping(StepTestTrial? trial)
    {
        if (trial is null)
        {
            return false;
        }

        foreach (StepTestStep step in trial.Steps)
        {
            if (step.ClippingObserved && SeesAmplifierOutput(step))
            {
                return true;
            }
        }

        // A trial that states its onset without listing the steps that produced it is not a reading this rule can
        // check, so it certifies nothing.
        return false;
    }

    /// <summary>
    /// True when the reading certifies the driver's excursion. Excursion is mechanical: neither an ADC peak nor an
    /// acoustic THD reading reaches it, and a compression observed on an electrical step is the amplifier's or the
    /// chain's, not the cone's travel. The method therefore always returns false — stated in code so a caller cannot
    /// pass a compression reading off as an excursion certificate.
    /// </summary>
    public static bool CertifiesExcursion(StepTestTrial? trial) => false;

    /// <summary>
    /// True when the reading certifies the driver's thermal limit: no reading this app takes does. The supervised test
    /// observes compression and clipping, and temperature is never certified by any of them, so the method always
    /// returns false — stated in code so a caller cannot pass a THD reading off as a thermal certificate.
    /// </summary>
    public static bool CertifiesThermalLimit(StepTestTrial? trial) => false;

    /// <summary>
    /// True when the step's instrument really sees the amplifier's output: an oscilloscope or an audio analyzer always
    /// does; a multimeter does when it read a positive RMS voltage across a positive load. A DSP meter reads the digital
    /// level, and a step with no voltage reading has nothing to certify.
    /// </summary>
    public static bool SeesAmplifierOutput(StepTestStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return step.Instrument switch
        {
            StepTestInstrument.Oscilloscope or StepTestInstrument.AudioAnalyzer => true,
            StepTestInstrument.Multimeter =>
                step.RmsVoltage is { } voltage && voltage > 0.0 && double.IsFinite(voltage) &&
                step.LoadOhms is { } load && load > 0.0 && double.IsFinite(load),
            _ => false
        };
    }

    /// <summary>
    /// The channel's envelope from one supervised test (T20): the reserves the test read, the compression and clipping
    /// onsets it observed and the range it covered. Every limit the test did not read stays unknown — a test that
    /// measured nothing certifies nothing.
    /// </summary>
    public static ChannelEnvelope EnvelopeOf(string channelId, StepTestTrial trial)
    {
        ArgumentNullException.ThrowIfNull(trial);

        return new ChannelEnvelope(
            channelId,
            DigitalHeadroomDb: StageLimit.Measured(trial.DigitalHeadroomDb),
            ElectricalHeadroomDb: StageLimit.Measured(trial.ElectricalHeadroomDb),
            MaxGainCeilingDb: StageLimit.Measured(trial.MaxGainCeilingDb),
            CompressionOnsetDb: StageLimit.Measured(trial.ObservedCompressionOnsetDb),
            ClippingOnsetDb: StageLimit.Measured(trial.ObservedClippingOnsetDb),
            TestedRangeDb: StageLimit.Measured(trial.TestedRangeDb));
    }

    /// <summary>
    /// The envelope of every driver the map lists, one per channel id, in the map's order. A channel with a trial takes
    /// the last one, which is the most recent reading. A channel with no trial keeps every limit unknown — except where
    /// the map states a nominal specification, which is reported as <see cref="LimitOrigin.Nominal"/> and never promoted
    /// to measured.
    /// </summary>
    public static OperationalEnvelope EnvelopeOf(GainStageMap map, IReadOnlyList<StepTestTrial> trials)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(trials);

        var byChannel = new Dictionary<string, StepTestTrial>(StringComparer.Ordinal);
        foreach (StepTestTrial trial in trials)
        {
            byChannel[trial.ChannelId] = trial;
        }

        var channels = new List<ChannelEnvelope>(map.Drivers.Count);
        foreach (DriverStage driver in map.Drivers)
        {
            channels.Add(byChannel.TryGetValue(driver.ChannelId, out StepTestTrial? trial)
                ? EnvelopeOf(driver.ChannelId, trial)
                : NominalEnvelopeOf(map, driver));
        }

        return new OperationalEnvelope(Array.AsReadOnly(channels.ToArray()));
    }

    /// <summary>
    /// The envelope of a channel no trial covered, from what the map states about it: the amplifier's gain range gives a
    /// nominal gain ceiling (its highest setting, which is how much gain the chain accepts before the dial runs out).
    /// The driver's nominal power does not give an electrical reserve, because power alone does not state one in dB, so
    /// that limit stays unknown. Every limit the map does not state stays unknown, and nothing here is ever measured.
    /// </summary>
    public static ChannelEnvelope NominalEnvelopeOf(GainStageMap map, DriverStage driver)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(driver);

        // The amplifier that feeds this driver, when the map states one.
        AmplifierStage? amplifier = null;
        foreach (AmplifierStage candidate in map.Amplifiers)
        {
            if (string.Equals(candidate.ChannelId, driver.ChannelId, StringComparison.Ordinal))
            {
                amplifier = candidate;
                break;
            }
        }

        return new ChannelEnvelope(
            driver.ChannelId,
            DigitalHeadroomDb: StageLimit.Unknown,
            ElectricalHeadroomDb: StageLimit.Unknown,
            // The dial's highest setting is the most gain the chain accepts; a nominal figure, never a measured one.
            MaxGainCeilingDb: StageLimit.Nominal(amplifier?.MaxGainDb),
            CompressionOnsetDb: StageLimit.Unknown,
            ClippingOnsetDb: StageLimit.Unknown,
            TestedRangeDb: StageLimit.Unknown);
    }
}
