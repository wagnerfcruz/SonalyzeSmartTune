using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Distortion;

/// <summary>
/// Reads the harmonic distortion of a native capture (Req. 8.1, 8.2): it deconvolves the recorded microphone signal with
/// the inverse filter of the sweep and splits the result into the linear packet and the harmonic packets the
/// exponential-sweep method places before it.
/// </summary>
/// <remarks>
/// The analysis is the distortion analyzer of the engine, not a display: <see cref="DistortionRecord"/> is what a
/// decision reads (the trunk-bass diagnosis of Req. 19 reads HD2/THD between 40 and 100 Hz), and the curves the chart
/// draws are built from it afterwards. A capture taken from a REW export carries no distortion, because the method needs
/// the sweep itself (Req. 9.8).
/// </remarks>
public static class DistortionAnalyzer
{
    /// <summary>The harmonic orders the record keeps: HD2 and HD3, which the method can isolate reliably (Req. 8.1).</summary>
    public const int HighestOrder = 3;

    /// <summary>How far inside each flat edge a reading must sit before it is trusted, in octaves. The packet window
    /// and the sweep's fade overlap there, so the value is a blend of two levels.</summary>
    private const double EdgeGuardOctaves = 1.0 / 3.0;

    /// <summary>Points of every curve, the Grade_Log resolution (Req. 5.1, 8.1).</summary>
    public const int GridPoints = 1_024;

    public const double GridLowHz = 20.0;

    public const double GridHighHz = 20_000.0;

    /// <summary>The deconvolution normalization the app's sweep generator expects (the same one the capture uses).</summary>
    public static double DefaultNormalization(int inverseFilterLength) =>
        inverseFilterLength > 0 ? 2.0 / inverseFilterLength : 2.0;

    /// <summary>
    /// The distortion of one native capture out of the microphone signal and the inverse filter the sweep produced.
    /// </summary>
    /// <param name="microphone">The recorded microphone channel of one sweep run.</param>
    /// <param name="inverseFilter">The inverse filter of the sweep that was played.</param>
    /// <param name="geometry">The sweep's real geometry, which places each harmonic packet.</param>
    /// <param name="calibration">The microphone calibration, or null.</param>
    /// <param name="normalization">Scale of the deconvolution; null uses <see cref="DefaultNormalization"/>.</param>
    public static DistortionRecord Analyze(
        IReadOnlyList<float> microphone,
        IReadOnlyList<float> inverseFilter,
        SweepGeometry geometry,
        CalibrationFile? calibration = null,
        double? normalization = null)
    {
        ArgumentNullException.ThrowIfNull(microphone);
        ArgumentNullException.ThrowIfNull(inverseFilter);
        ArgumentNullException.ThrowIfNull(geometry);
        if (microphone.Count == 0)
        {
            throw new ArgumentException("The microphone signal is empty.", nameof(microphone));
        }
        if (inverseFilter.Count == 0)
        {
            throw new ArgumentException("The inverse filter is empty.", nameof(inverseFilter));
        }

        double scale = normalization ?? DefaultNormalization(inverseFilter.Count);
        SweepDeconvolutionResult deconvolution = SweepAnalysis.DeconvolveWithInverseFilter(
            microphone,
            inverseFilter,
            scale);

        return AnalyzeDeconvolved(deconvolution.ImpulseResponse, deconvolution.PeakIndex, geometry, calibration);
    }

    /// <summary>
    /// The distortion of an already deconvolved impulse. Split out so a caller that keeps the deconvolution (the capture
    /// keeps its IR) never deconvolves the same run twice.
    /// </summary>
    public static DistortionRecord AnalyzeDeconvolved(
        ReadOnlySpan<double> deconvolved,
        int peakIndex,
        SweepGeometry geometry,
        CalibrationFile? calibration = null)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        if (deconvolved.Length == 0)
        {
            throw new ArgumentException("The deconvolved impulse is empty.", nameof(deconvolved));
        }
        if (peakIndex < 0 || peakIndex >= deconvolved.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(peakIndex));
        }

        var options = new DistortionOptions(
            MaxHarmonic: HighestOrder,
            LowFrequencyHz: GridLowHz,
            HighFrequencyHz: GridHighHz,
            GridPoints: GridPoints,
            IncludeNoise: true);

        EssSweepMetadata metadata = geometry.ToMetadata(peakIndex);
        EssHarmonicDecomposition decomposition = EssDistortion.Decompose(deconvolved, metadata, options);
        NoiseEstimate? noise = EssNoise.EstimateNoise(deconvolved, decomposition, options);
        DistortionSpectrum spectrum = EssDistortion.ComputeDistortion(decomposition, calibration, options, noise);

        var rawHarmonicValidity = new Dictionary<int, bool>();
        foreach (HarmonicPacketValidity packet in decomposition.Validity.Packets)
        {
            rawHarmonicValidity[packet.Order] = packet.IsReliable;
        }

        var harmonics = new Dictionary<int, double?[]>();
        var unreliable = new List<int>();
        for (int order = 2; order <= HighestOrder; order++)
        {
            if (!rawHarmonicValidity.TryGetValue(order, out bool reliable) || !reliable)
            {
                unreliable.Add(order);
            }

            harmonics[order] = spectrum.HarmonicDistortionRatio.TryGetValue(order, out double[]? ratio)
                ? ToNullable(ratio)
                : new double?[spectrum.Frequencies.Length];
        }

        var fundamental = ToFundamentalDb(spectrum.LinearAmplitude);
        var thd = ToNullable(spectrum.ThdRatio);
        var noiseFloor = spectrum.NoiseFloorRatio is { } floor ? ToNullable(floor) : new double?[spectrum.Frequencies.Length];

        var warnings = new List<string>(spectrum.Warnings);
        if (spectrum.Noise is null)
        {
            warnings.Add("Sem piso de ruído estimado: a cauda da captura não deu uma leitura confiável, então não há como marcar as harmônicas abaixo do piso.");
        }

        MaskUnreliableBands(spectrum.Frequencies, fundamental, harmonics, thd, noiseFloor, geometry, warnings);

        return new DistortionRecord(
            FrequenciesHz: spectrum.Frequencies,
            FundamentalDb: fundamental,
            HarmonicRatio: harmonics,
            ThdRatio: thd,
            NoiseFloorRatio: noiseFloor,
            UnreliableOrders: unreliable,
            Warnings: warnings);
    }

    /// <summary>
    /// Nulls the bands the method cannot read, instead of reporting a number that looks like a level. Two bands are
    /// nulled: below the sweep's flat start, where the excitation is fading in and both the fundamental and the harmonic
    /// read low, and above <c>flatEnd / order</c> for each order, where the harmonic product would pass the sweep's own
    /// fade-out and the packet is a taper rather than a level.
    /// </summary>
    private static void MaskUnreliableBands(
        double[] frequencies,
        double?[] fundamental,
        IReadOnlyDictionary<int, double?[]> harmonics,
        double?[] thd,
        double?[] noiseFloor,
        SweepGeometry geometry,
        List<string> warnings)
    {
        double? flatStart = geometry.FullAmplitudeLowFrequencyHz;
        if (flatStart is > 0 && flatStart.Value > frequencies[0])
        {
            // The guard of EdgeGuardOctaves is the ramp itself: the envelope is not yet flat on its very first cycles,
            // and the packet window straddles that ramp, so a value read right at the edge is a blend and reads low.
            double firstUsable = flatStart.Value * Math.Pow(2.0, EdgeGuardOctaves);
            int below = 0;
            while (below < frequencies.Length && frequencies[below] < firstUsable)
            {
                below++;
            }

            for (int i = 0; i < below; i++)
            {
                fundamental[i] = null;
                thd[i] = null;
                noiseFloor[i] = null;
                foreach (double?[] curve in harmonics.Values)
                {
                    curve[i] = null;
                }
            }

            warnings.Add(
                $"Abaixo de {PtBr.Number(flatStart.Value, 1)} Hz a varredura está no fade de entrada: a distorção não é lida nessa faixa.");
        }

        double? flatEnd = geometry.FullAmplitudeEndFrequencyHz;
        if (flatEnd is > 0)
        {
            foreach ((int order, double?[] curve) in harmonics)
            {
                double ceiling = flatEnd.Value / Math.Pow(2.0, EdgeGuardOctaves) / order;
                if (!(ceiling < frequencies[^1]))
                {
                    continue;
                }

                for (int i = 0; i < frequencies.Length; i++)
                {
                    if (frequencies[i] > ceiling)
                    {
                        curve[i] = null;
                    }
                }
            }
        }
    }

    /// <summary>The fundamental in dB, with an unreliable point left null rather than a fictitious level.</summary>
    private static double?[] ToFundamentalDb(double[] amplitude)
    {
        var result = new double?[amplitude.Length];
        for (int i = 0; i < amplitude.Length; i++)
        {
            double value = amplitude[i];
            result[i] = double.IsFinite(value) && value > 0.0
                ? 20.0 * Math.Log10(value)
                : null;
        }

        return result;
    }

    /// <summary>Ratios as the record carries them: a point the analysis could not read is null, never NaN.</summary>
    private static double?[] ToNullable(double[] values)
    {
        var result = new double?[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            result[i] = double.IsFinite(values[i]) && values[i] > 0.0 ? values[i] : null;
        }

        return result;
    }
}
