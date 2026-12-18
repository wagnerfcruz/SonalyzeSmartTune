namespace Resonalyze.Tuning.Envelope;

/// <summary>
/// One supervised step of a step test (T20): the level the chain was driven at and what the operator observed there.
/// The trial is the only reading that may certify an electrical limit — a peak at the ADC or an acoustic THD reading
/// alone never does, because neither sees the amplifier's output.
/// </summary>
/// <param name="OutputLevelDb">The level the chain was driven at, in dB relative to the reference the test states.</param>
/// <param name="RmsVoltage">The RMS voltage measured across the load, in V; null when the instrument did not read it.</param>
/// <param name="LoadOhms">The load the amplifier drove, in Ω; null when unknown.</param>
/// <param name="Bridged">True when the voltage was read across a bridged pair.</param>
/// <param name="FrequencyHz">The test tone's frequency, in Hz.</param>
/// <param name="Instrument">The instrument that read the voltage.</param>
/// <param name="NoiseFloorDbfs">The instrument's noise floor, in dBFS; null when unknown.</param>
/// <param name="ReferenceLevelDbfs">The reference level the test was anchored to, in dBFS; null when unknown.</param>
/// <param name="CompressionObserved">True when the operator observed compression at this step.</param>
/// <param name="ClippingObserved">True when the operator observed clipping at this step.</param>
public sealed record StepTestStep(
    double OutputLevelDb,
    double? RmsVoltage,
    double? LoadOhms,
    bool Bridged,
    double FrequencyHz,
    StepTestInstrument Instrument,
    double? NoiseFloorDbfs = null,
    double? ReferenceLevelDbfs = null,
    bool CompressionObserved = false,
    bool ClippingObserved = false);

/// <summary>The instrument that read the voltage of a step test.</summary>
public enum StepTestInstrument
{
    /// <summary>A true-RMS multimeter across the load.</summary>
    Multimeter = 0,

    /// <summary>An oscilloscope, read for the waveform's peak and its clipping.</summary>
    Oscilloscope = 1,

    /// <summary>An audio analyzer, such as an AP or a sound-card analyzer.</summary>
    AudioAnalyzer = 2,

    /// <summary>The DSP's own output meter, which reads the digital level rather than the load's voltage.</summary>
    DspMeter = 3
}

/// <summary>
/// One supervised step test of one channel (T20): the steps it ran, the reserves it read and the onsets it observed.
/// The trial is what the envelope is built from, and what it did not observe stays unknown.
/// </summary>
/// <param name="ChannelId">The channel the test drove, by <c>ChannelSetup.ChannelId</c>.</param>
/// <param name="Steps">The steps, in the order they were run.</param>
/// <param name="DigitalHeadroomDb">The digital reserve the test read, in dB below full scale; null when not read.</param>
/// <param name="ElectricalHeadroomDb">The electrical reserve the test read, in dB below clipping; null when not read.</param>
/// <param name="MaxGainCeilingDb">How much gain the chain still accepts, in dB; null when not read.</param>
/// <param name="ObservedCompressionOnsetDb">The level where compression was first observed, in dB; null when not
/// observed.</param>
/// <param name="ObservedClippingOnsetDb">The level where clipping was first observed, in dB; null when not observed.</param>
/// <param name="TestedRangeDb">The output range the test covered, in dB; null when no step ran.</param>
public sealed record StepTestTrial(
    string ChannelId,
    IReadOnlyList<StepTestStep> Steps,
    double? DigitalHeadroomDb = null,
    double? ElectricalHeadroomDb = null,
    double? MaxGainCeilingDb = null,
    double? ObservedCompressionOnsetDb = null,
    double? ObservedClippingOnsetDb = null,
    double? TestedRangeDb = null)
{
    /// <summary>The trial with the onsets read from its own steps: the first step that observed compression and the
    /// first that observed clipping, in the order the steps ran. A trial whose steps observed neither keeps the onsets
    /// it was given.</summary>
    public StepTestTrial WithOnsetsFromSteps()
    {
        double? compression = ObservedCompressionOnsetDb;
        double? clipping = ObservedClippingOnsetDb;
        foreach (StepTestStep step in Steps)
        {
            if (compression is null && step.CompressionObserved)
            {
                compression = step.OutputLevelDb;
            }

            if (clipping is null && step.ClippingObserved)
            {
                clipping = step.OutputLevelDb;
            }
        }

        return this with { ObservedCompressionOnsetDb = compression, ObservedClippingOnsetDb = clipping };
    }
}
