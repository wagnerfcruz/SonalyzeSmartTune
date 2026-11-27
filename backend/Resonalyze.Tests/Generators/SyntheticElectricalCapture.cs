using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tests.Generators;

/// <summary>
/// Synthetic electrical captures of a processor (Req. 12.1, 26.1): the impulse the model really produces, run through the
/// same converter chain on every setting — a common delay, a common gain and converter noise — so the capture is causal
/// and decaying like a real one and the setting under test is the only thing that differs between a capture and its
/// bypass.
/// </summary>
/// <remarks>
/// The impulse is built in the time domain, not by laying the frequency response on a spectrum: a circular spectrum makes
/// the record periodic, and the DFT of that record is only the model at the FFT's own bins, so a fit reading between the
/// bins would see the wrap's ripple rather than the filter. Cascading the biquads on a unit impulse gives exactly the
/// record a sweep deconvolution recovers.
/// </remarks>
public static class SyntheticElectricalCapture
{
    /// <summary>The length of every synthesized capture; a power of two.</summary>
    public const int Length = 32_768;

    /// <summary>The rate the captures are synthesized at: the processor's own, so the filters the fit models at that rate
    /// are the filters the capture really ran (Req. 12.1).</summary>
    public const int ProcessorRate = 192_000;

    /// <summary>Residual delay the "converters" share, in samples: 149 samples is not a whole millisecond at 192 kHz.</summary>
    private const int ConverterDelaySamples = 149;

    /// <summary>The converter chain's own gain, so the fit has a level to remove.</summary>
    private const double ConverterGainDb = -6.0;

    /// <summary>A capture of the biquad cascade <paramref name="sections"/> at <paramref name="sampleRateHz"/>, with
    /// converter noise at <paramref name="noiseDbfs"/> relative to the impulse's peak (Req. 12.8: the properties measure
    /// at −90 dB).</summary>
    /// <param name="sections">The digital filters the DSP runs, in series.</param>
    /// <param name="sampleRateHz">The rate.</param>
    /// <param name="noiseDbfs">The noise floor relative to the peak; 0 for a noiseless capture.</param>
    public static ElectricalCapture Capture(
        IReadOnlyList<BiquadCoefficients> sections,
        int sampleRateHz = ProcessorRate,
        double noiseDbfs = -90.0)
    {
        ArgumentNullException.ThrowIfNull(sections);

        // The biquads run on a unit impulse in double precision, in two passes so the output of one section feeds the
        // next without an intermediate allocation per section.
        int length = Length - ConverterDelaySamples;
        var signal = new double[length];
        signal[0] = 1.0;
        var scratch = new double[length];
        foreach (BiquadCoefficients section in sections)
        {
            Run(section, signal, scratch);
            (signal, scratch) = (scratch, signal);
            Array.Clear(scratch);
        }

        var impulse = new double[Length];
        double gain = Math.Pow(10.0, ConverterGainDb / 20.0);
        double peak = 0.0;
        for (int i = 0; i < length; i++)
        {
            impulse[i + ConverterDelaySamples] = signal[i] * gain;
            peak = Math.Max(peak, Math.Abs(impulse[i + ConverterDelaySamples]));
        }

        if (noiseDbfs < 0.0 && peak > 0.0)
        {
            double amplitude = peak * Math.Pow(10.0, noiseDbfs / 20.0);
            var random = new Random(Seed(noiseDbfs));
            for (int i = 0; i < Length; i++)
            {
                impulse[i] += (random.NextDouble() * 2.0 - 1.0) * amplitude;
            }
        }

        return new ElectricalCapture(Array.AsReadOnly(impulse), sampleRateHz);
    }

    /// <summary>A capture of a filter expressed as a complex response, by laying it on a spectrum and taking the inverse
    /// transform. Used only where the model has no biquad form, and always with the response truncated to the record's own
    /// bins so the record is what the model says at those bins.</summary>
    public static ElectricalCapture FromResponse(
        Func<double, Complex> model, int sampleRateHz = ProcessorRate, double noiseDbfs = -90.0)
    {
        ArgumentNullException.ThrowIfNull(model);

        var spectrum = new Complex[Length];
        int half = Length / 2;
        for (int bin = 1; bin <= half; bin++)
        {
            double hz = (double)bin * sampleRateHz / Length;
            Complex value = model(hz) *
                Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * ConverterDelaySamples / sampleRateHz) *
                Math.Pow(10.0, ConverterGainDb / 20.0);
            if (bin == half)
            {
                spectrum[bin] = new Complex(value.Real, 0.0);
            }
            else
            {
                spectrum[bin] = value;
                spectrum[Length - bin] = Complex.Conjugate(value);
            }
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        var impulse = new double[Length];
        double peak = 0.0;
        for (int i = 0; i < Length; i++)
        {
            impulse[i] = spectrum[i].Real;
            peak = Math.Max(peak, Math.Abs(impulse[i]));
        }

        if (noiseDbfs < 0.0 && peak > 0.0)
        {
            double amplitude = peak * Math.Pow(10.0, noiseDbfs / 20.0);
            var random = new Random(Seed(noiseDbfs));
            for (int i = 0; i < Length; i++)
            {
                impulse[i] += (random.NextDouble() * 2.0 - 1.0) * amplitude;
            }
        }

        return new ElectricalCapture(Array.AsReadOnly(impulse), sampleRateHz);
    }

    /// <summary>The bypass capture: the converters alone, with no filter.</summary>
    public static ElectricalCapture Bypass(int sampleRateHz = ProcessorRate, double noiseDbfs = -90.0) =>
        Capture(Array.Empty<BiquadCoefficients>(), sampleRateHz, noiseDbfs);

    /// <summary>A crossover edge as the device runs it.</summary>
    public static ElectricalCapture Filter(
        CrossoverFilterFamily family,
        int slope,
        double frequencyHz,
        bool highPass,
        int sampleRateHz = ProcessorRate,
        double noiseDbfs = -90.0) =>
        Capture(
            CrossoverFilter.BuildSections(new CrossoverEdge(family, frequencyHz, slope), highPass, sampleRateHz),
            sampleRateHz,
            noiseDbfs);

    /// <summary>A rotation as <paramref name="law"/> realizes it, cascaded after the high-pass it is stated over.</summary>
    public static ElectricalCapture Rotation(
        IPhaseRotationLaw law,
        double degrees,
        double referenceHz,
        FilterSetting? highPass = null,
        int sampleRateHz = ProcessorRate,
        double noiseDbfs = -90.0)
    {
        ArgumentNullException.ThrowIfNull(law);

        var sections = new List<BiquadCoefficients>();
        if (highPass is { } filter)
        {
            sections.AddRange(CrossoverFilter.BuildSections(
                new CrossoverEdge(filter.Family, filter.FrequencyHz, filter.SlopeDbPerOctave), highPass: true, sampleRateHz));
        }

        if (law.Realize(degrees, referenceHz, sampleRateHz) is { } spec)
        {
            sections.AddRange(AllPassFilter.BuildSections(spec, sampleRateHz));
            return Capture(sections, sampleRateHz, noiseDbfs);
        }

        // A constant-angle law has no filter. Applying its phasor to a real record would rotate every bin, which an ordinary
        // time-domain cascade cannot do; the frequency-domain synthesis below does, so the capture is built as a spectrum and
        // the cascade multiplied in bin by bin.
        return FromCascadeWithPhasor(sections, law.Response(degrees, referenceHz, 0.0, sampleRateHz), sampleRateHz, noiseDbfs);
    }

    /// <summary>The cascade run on an impulse and then turned by a constant phasor in the frequency domain, which is what a
    /// constant-angle law does and no biquad cascade can.</summary>
    private static ElectricalCapture FromCascadeWithPhasor(
        IReadOnlyList<BiquadCoefficients> sections, Complex phasor, int sampleRateHz, double noiseDbfs)
    {
        ElectricalCapture cascade = Capture(sections, sampleRateHz, noiseDbfs: 0.0);
        int length = Length;
        var spectrum = new Complex[length];
        for (int i = 0; i < length; i++)
        {
            spectrum[i] = new Complex(cascade.ImpulseResponse[i], 0.0);
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Forward(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        // The phasor turns the positive frequencies by its angle and the negative ones by the conjugate, so the record stays
        // real — the ordinary meaning of rotating a real signal by a constant angle.
        int half = length / 2;
        for (int bin = 0; bin <= half; bin++)
        {
            spectrum[bin] *= phasor;
            if (bin != 0 && bin != half)
            {
                spectrum[length - bin] *= Complex.Conjugate(phasor);
            }
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        var impulse = new double[length];
        double peak = 0.0;
        for (int i = 0; i < length; i++)
        {
            impulse[i] = spectrum[i].Real;
            peak = Math.Max(peak, Math.Abs(impulse[i]));
        }

        if (noiseDbfs < 0.0 && peak > 0.0)
        {
            double amplitude = peak * Math.Pow(10.0, noiseDbfs / 20.0);
            var random = new Random(Seed(noiseDbfs));
            for (int i = 0; i < length; i++)
            {
                impulse[i] += (random.NextDouble() * 2.0 - 1.0) * amplitude;
            }
        }

        return new ElectricalCapture(Array.AsReadOnly(impulse), sampleRateHz);
    }

    /// <summary>A dialled all-pass, with the corner scale a device's control applies.</summary>
    public static ElectricalCapture AllPass(
        int order,
        double q,
        double frequencyHz,
        double cornerScale = 1.0,
        int sampleRateHz = ProcessorRate,
        double noiseDbfs = -90.0) =>
        Capture(
            AllPassFilter.BuildSections(
                new AllPassSpec(
                    order == 1 ? AllPassType.FirstOrder : AllPassType.SecondOrder,
                    frequencyHz * cornerScale,
                    order == 1 ? 1.0 : q),
                sampleRateHz),
            sampleRateHz,
            noiseDbfs);

    /// <summary>The sections of a crossover edge, for a caller that wants to combine them with others.</summary>
    public static IReadOnlyList<BiquadCoefficients> Sections(
        CrossoverFilterFamily family, int slope, double frequencyHz, bool highPass, int sampleRateHz = ProcessorRate) =>
        CrossoverFilter.BuildSections(new CrossoverEdge(family, frequencyHz, slope), highPass, sampleRateHz);

    /// <summary>The response of a capture on the electrical grid the fit reads.</summary>
    public static ElectricalResponse Response(ElectricalCapture capture, double lowHz = 20.0, double highHz = 20_000.0) =>
        ElectricalResponse.FromCapture(capture, lowHz, highHz, points: 480);

    // H(z) = (b0 + b1 z^-1 + b2 z^-2) / (1 - a1 z^-1 - a2 z^-2), the engine's additive-feedback convention.
    private static void Run(BiquadCoefficients section, double[] input, double[] output)
    {
        double x1 = 0.0;
        double x2 = 0.0;
        double y1 = 0.0;
        double y2 = 0.0;
        for (int i = 0; i < input.Length; i++)
        {
            double x0 = input[i];
            double y0 = section.B0 * x0 + section.B1 * x1 + section.B2 * x2 + section.A1 * y1 + section.A2 * y2;
            output[i] = y0;
            x2 = x1;
            x1 = x0;
            y2 = y1;
            y1 = y0;
        }
    }

    private static int Seed(double noiseDbfs) => unchecked((int)(Math.Abs(noiseDbfs) * 1000.0) + 20261126);
}
