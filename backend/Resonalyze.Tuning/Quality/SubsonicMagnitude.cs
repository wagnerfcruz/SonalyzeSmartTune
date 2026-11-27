using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;

namespace Resonalyze.Tuning.Quality;

/// <summary>
/// The magnitude the subsonic detector reads (Req. 11.7): the capture's response with its declared chain divided out,
/// averaged over a 1/6-octave window and sampled on a log grid from <see cref="LowestHz"/> up. This is the decision read
/// of the method — a fixed window and a 1/6-octave average — not the display smoothing, which never feeds a decision
/// (Req. 5.10). The average is taken over power rather than coherently, for the reason given at the average itself.
/// </summary>
/// <remarks>
/// The response is evaluated as the exact discrete-time Fourier transform at each decision frequency, not interpolated
/// between the bins of an FFT of the record. At 12–20 Hz a bin of a half-second record is several hertz wide and the
/// 1/6-octave window is narrower than one bin there, so interpolating between such bins biases the slope by more than a
/// decibel per octave — enough to lose an undeclared subsonic filter. Every ladder sample of every window (1/24-octave
/// steps) lands on one 1/24-octave grid, so one transform pass serves them all.
/// </remarks>
public static class SubsonicMagnitude
{
    /// <summary>The lowest frequency the read starts at, so the 12–20 Hz band is inside the capture when the sweep
    /// starts at 10 Hz (Req. 11.9).</summary>
    public const double LowestHz = 5.0;

    /// <summary>Ratio between neighbouring grid points: 1/24 octave, fine enough for the 12–20 Hz read.</summary>
    public static readonly double GridRatio = Math.Pow(2.0, 1.0 / 24.0);

    /// <summary>Window of the vector average, in octaves.</summary>
    public const double AverageOctaves = 1.0 / 6.0;

    /// <summary>Steps of <see cref="GridRatio"/> inside one <see cref="AverageOctaves"/> window.</summary>
    private const int StepsPerOctave = 24;

    /// <summary>
    /// The capture's magnitude in dB per grid frequency, the declared chain removed. A frequency where the chain carries
    /// almost nothing is skipped, so the nulls <see cref="ChainDeembedder"/> marks never reach the average.
    /// </summary>
    /// <param name="impulse">The capture's impulse, t = 0 at the loopback.</param>
    /// <param name="sampleRateHz">Its rate.</param>
    /// <param name="declared">The chain the DSP was running; transparent for none.</param>
    /// <param name="processorSampleRateHz">The rate the chain's filters run at.</param>
    /// <param name="highestHz">Where the read stops; the detector's 20 Hz plus a margin is enough.</param>
    public static IReadOnlyList<CurveValue> FromCapture(
        IReadOnlyList<double> impulse,
        int sampleRateHz,
        DeclaredChain declared,
        int processorSampleRateHz,
        double highestHz = 40.0,
        double besselCornerScale = 1.0,
        Resonalyze.Tuning.Fingerprint.IPhaseRotationLaw? rotationLaw = null)
    {
        ArgumentNullException.ThrowIfNull(impulse);
        ArgumentNullException.ThrowIfNull(declared);
        if (impulse.Count < 4 || sampleRateHz <= 0 || processorSampleRateHz <= 0)
        {
            return Array.Empty<CurveValue>();
        }

        double top = Math.Min(highestHz, sampleRateHz / 2.0 * 0.95);
        if (!(top > LowestHz))
        {
            return Array.Empty<CurveValue>();
        }

        // Every window's ladder sits on one 1/24-octave grid, so the grid is built a half window to each side of the
        // read and every reported point is an average of neighbouring grid samples.
        int halfWindow = Math.Max(1, (int)Math.Round(AverageOctaves * StepsPerOctave / 2.0));
        double firstHz = LowestHz / Math.Pow(2.0, halfWindow / (double)StepsPerOctave);
        double lastHz = Math.Min(top * Math.Pow(2.0, halfWindow / (double)StepsPerOctave), sampleRateHz / 2.0 * 0.99);

        int gridCount = 0;
        for (double hz = firstHz; hz <= lastHz; hz *= GridRatio)
        {
            gridCount++;
        }

        if (gridCount <= 2 * halfWindow)
        {
            return Array.Empty<CurveValue>();
        }

        var grid = new double[gridCount];
        double cursor = firstHz;
        for (int i = 0; i < gridCount; i++)
        {
            grid[i] = cursor;
            cursor *= GridRatio;
        }

        Complex?[] plant = PlantOnGrid(
            impulse, grid, sampleRateHz, declared, processorSampleRateHz, besselCornerScale, rotationLaw);

        var points = new List<CurveValue>(gridCount);
        for (int centre = halfWindow; centre < gridCount - halfWindow; centre++)
        {
            double hz = grid[centre];
            if (hz < LowestHz || hz > top)
            {
                continue;
            }

            double power = 0.0;
            int samples = 0;
            for (int step = -halfWindow; step <= halfWindow; step++)
            {
                if (plant[centre + step] is { } value)
                {
                    power += value.Magnitude * value.Magnitude;
                    samples++;
                }
            }

            // Power average, not a coherent one. At the subwoofer's bottom octave the filter's own phase can sweep a full
            // 180° inside the window — a Butterworth of 24 dB/oct at 20 Hz crosses it between 17 and 21 Hz — and a
            // coherent average cancels that bin's own magnitude: the very same record then reads 11 dB/octave instead of
            // 19, and an undeclared subsonic filter goes unnoticed. The power mean is stable to the record's wrap and to
            // the window's phase, and still returns 0 dB/octave for a flat response.
            double magnitude = samples > 0 ? Math.Sqrt(power / samples) : double.NaN;
            points.Add(new CurveValue(hz, magnitude > 0.0 ? 20.0 * Math.Log10(magnitude) : double.NaN));
        }

        return Array.AsReadOnly(points.ToArray());
    }

    /// <summary>
    /// The deembedded plant on <paramref name="frequencies"/>: for each one, the capture's DTFT divided by the declared
    /// chain's response and multiplied by the inverse of the residual arrival's linear phase. Null where the chain carries
    /// almost nothing (Req. 11.6).
    /// </summary>
    private static Complex?[] PlantOnGrid(
        IReadOnlyList<double> impulse,
        double[] frequencies,
        int sampleRateHz,
        DeclaredChain declared,
        int processorSampleRateHz,
        double besselCornerScale,
        Resonalyze.Tuning.Fingerprint.IPhaseRotationLaw? rotationLaw)
    {
        // ChainDeembedder already divides out the declared DSP delay, so only what is left of the arrival is removed
        // here. The rotation is exact and allocation-free, and keeps the reported phase comparable from point to point.
        double declaredDelaySeconds = double.IsFinite(declared.DelayMs) ? declared.DelayMs / 1000.0 : 0.0;
        double residualSeconds = ArrivalSeconds(impulse, sampleRateHz) - declaredDelaySeconds;

        Complex[] chainResponse = ChainDeembedder.ChainResponse(
            frequencies, declared, processorSampleRateHz, besselCornerScale, rotationLaw);
        double[] chainMagnitude = ChainDeembedder.ChainMagnitude(
            frequencies, declared, processorSampleRateHz, besselCornerScale);
        double floorAmplitude = Math.Pow(10.0, ChainDeembedder.FloorDb / 20.0);

        var plant = new Complex?[frequencies.Length];
        for (int k = 0; k < frequencies.Length; k++)
        {
            double magnitude = chainMagnitude[k];
            if (!(magnitude >= floorAmplitude) || !double.IsFinite(magnitude))
            {
                continue;
            }

            Complex spectrum = DiscreteTimeFourier(impulse, frequencies[k], sampleRateHz);
            Complex aligned = spectrum / chainResponse[k] *
                Complex.FromPolarCoordinates(1.0, 2.0 * Math.PI * frequencies[k] * residualSeconds);

            plant[k] = double.IsFinite(magnitude) && double.IsFinite(aligned.Real) && double.IsFinite(aligned.Imaginary)
                ? aligned
                : null;
        }

        return plant;
    }

    /// <summary>
    /// The DTFT of <paramref name="samples"/> at <paramref name="hz"/>: Σ x[n]·e^(−j2πfn/fs). The rotation advances by a
    /// complex multiply instead of a sine and cosine per sample — one multiply-add per non-zero sample, no allocation and
    /// no LINQ — and is reset from the angle at intervals so its module cannot drift over a long record.
    /// </summary>
    private static Complex DiscreteTimeFourier(IReadOnlyList<double> samples, double hz, int sampleRateHz)
    {
        double angle = -2.0 * Math.PI * hz / sampleRateHz;
        Complex step = Complex.FromPolarCoordinates(1.0, angle);
        Complex rotation = Complex.One;
        Complex sum = Complex.Zero;

        int length = samples.Count;
        for (int i = 0; i < length; i++)
        {
            double sample = samples[i];
            if (sample != 0.0)
            {
                sum += sample * rotation;
            }

            rotation *= step;
            if ((i & 0xFF) == 0xFF)
            {
                rotation = Complex.FromPolarCoordinates(1.0, angle * (i + 1));
            }
        }

        return sum;
    }

    /// <summary>The arrival the capture's linear phase carries: the signed time of its largest sample, in seconds.</summary>
    private static double ArrivalSeconds(IReadOnlyList<double> impulse, int sampleRateHz)
    {
        int peak = 0;
        double magnitude = 0.0;
        for (int i = 0; i < impulse.Count; i++)
        {
            double sample = Math.Abs(impulse[i]);
            if (sample > magnitude)
            {
                magnitude = sample;
                peak = i;
            }
        }

        return DspMath.ToSignedLag(peak, impulse.Count) / (double)sampleRateHz;
    }
}
