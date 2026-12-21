using System.Numerics;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Junctions;

/// <summary>One point of the decision grid: its frequency and its complex response; a null where the reading is
/// unavailable, such as a bin the capture has nothing at.</summary>
/// <param name="FrequencyHz">The frequency of the reading, in Hz.</param>
/// <param name="Value">The complex response; null where the reading is unavailable.</param>
public readonly record struct DecisionPoint(double FrequencyHz, Complex? Value)
{
    /// <summary>True when the point carries a finite response.</summary>
    public bool HasValue => Value is { } value && double.IsFinite(value.Real) && double.IsFinite(value.Imaginary);

    /// <summary>The magnitude in dB; NaN for a null point or a zero response.</summary>
    public double MagnitudeDb
    {
        get
        {
            if (Value is not { } value)
            {
                return double.NaN;
            }

            double magnitude = value.Magnitude;
            return magnitude > 0.0 ? 20.0 * Math.Log10(magnitude) : double.NaN;
        }
    }
}

/// <summary>
/// One way's decision reading (Req. 13.12): its complex response on the method's own grid — a 1/6-octave vector average at
/// 96 points per octave, read through the class's own window — and never through the display smoothing, which must not
/// feed a decision (Req. 5.10). A null point is one the capture has no trustworthy value for.
/// </summary>
/// <param name="FrequenciesHz">The grid, ascending.</param>
/// <param name="Values">One complex value per frequency; null where the reading is unavailable.</param>
/// <param name="SampleRateHz">The rate the response was read at.</param>
public sealed record PointSpectrum(
    IReadOnlyList<double> FrequenciesHz,
    IReadOnlyList<Complex?> Values,
    int SampleRateHz)
{
    /// <summary>The number of points on the grid.</summary>
    public int Count => FrequenciesHz.Count;

    /// <summary>The point at <paramref name="index"/>.</summary>
    public DecisionPoint this[int index] => new(FrequenciesHz[index], Values[index]);

    /// <summary>The magnitudes in dB, NaN where the point is null.</summary>
    public double[] MagnitudeDb()
    {
        var result = new double[Count];
        for (int i = 0; i < Count; i++)
        {
            result[i] = this[i].MagnitudeDb;
        }

        return result;
    }

    /// <summary>The indices whose frequency falls within [<paramref name="lowHz"/>, <paramref name="highHz"/>]; the last
    /// index is one below the first when the band holds no point.</summary>
    public (int First, int Last) Band(double lowHz, double highHz)
    {
        int first = -1;
        int last = -1;
        for (int i = 0; i < Count; i++)
        {
            double hz = FrequenciesHz[i];
            if (hz < lowHz || hz > highHz)
            {
                continue;
            }

            if (first < 0)
            {
                first = i;
            }

            last = i;
        }

        return first < 0 ? (0, -1) : (first, last);
    }

    /// <summary>Which bins carry a finite response, as a mask the width metric uses to stop at an unavailable bin.</summary>
    public bool[] ValidMask()
    {
        var valid = new bool[Count];
        for (int i = 0; i < Count; i++)
        {
            valid[i] = this[i].HasValue;
        }

        return valid;
    }
}

/// <summary>
/// The junction's decision reading (Req. 13.12, 13.15): the method's own windows and 1/6-octave vector averaging applied
/// to a way's impulse response, or to a response that was simulated on a fine grid. The read never touches the display
/// smoothing; it is the only magnitude and phase a junction decision is allowed to see (Req. 5.10).
/// </summary>
/// <remarks>
/// The transform keeps the LOOPBACK's time origin: the DTFT of the windowed segment is rotated by the segment's absolute
/// start sample, so two identical impulses five milliseconds apart come back with a 5 ms phase difference rather than two
/// equal spectra. That is the whole point of a junction read — the relative arrival of the ways is the decision (Req. 13.1,
/// 13.15).
/// </remarks>
public static class JunctionReader
{
    /// <summary>The frequency above which the short window is taken (Req. 13.12).</summary>
    public const double ShortWindowFromHz = 1_000.0;

    // The grid is 96 points per octave, so a 1/6-octave window is 8 points to each side.
    private static readonly int HalfWindowPoints =
        (int)Math.Round(JunctionConstants.AverageOctaves * JunctionConstants.PointsPerOctave / 2.0);

    /// <summary>
    /// Reads <paramref name="ir"/> on <paramref name="junctionClass"/>'s grid. The regime — the long window below 1 kHz or
    /// the short one from 1 kHz up — is chosen once for the whole junction by the class's crossing window, so the vector
    /// average never straddles the 1 kHz transition inside a read (Req. 13.12). Below 1 kHz the window runs from 5 ms
    /// before the peak to 500 ms after it with a 10 % cosine tail; from 1 kHz up, from 1 ms before the peak to 4 ms after
    /// it with a half-Hann on the last 2 ms. Each reported point is the vector average of the window's response over the
    /// 1/6 octave around it, and every response carries the loopback's absolute time.
    /// </summary>
    /// <param name="ir">The impulse response, t = 0 at the loopback reference.</param>
    /// <param name="sampleRateHz">Its rate.</param>
    /// <param name="junctionClass">The class whose grid and windows the read takes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="ir"/> or <paramref name="junctionClass"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The rate is not positive.</exception>
    public static PointSpectrum Read(IReadOnlyList<Complex> ir, int sampleRateHz, JunctionClass junctionClass) =>
        ReadRaw(ir, sampleRateHz, junctionClass);

    /// <summary>
    /// Reads <paramref name="ir"/> on the class's grid and then DIVIDES it by <paramref name="divisor"/> — the residual chain
    /// the capture still carries — bin by bin, BEFORE the 1/6-octave vector averaging, so the plant the simulator multiplies
    /// is the driver and the cabin without the DSP the capture already played (Req. 11.6, 11.12). The order is the
    /// contract: averaging first and dividing the average would compute mean(H·D)/D, which for a chain that varies in
    /// frequency is not mean(H). A bin where the divisor carries almost nothing (below <paramref name="floorDb"/> of its
    /// own peak) is masked to null before the average, so a ratio of noise never enters a metric.
    /// </summary>
    /// <param name="ir">The impulse response, t = 0 at the loopback reference.</param>
    /// <param name="sampleRateHz">Its rate.</param>
    /// <param name="junctionClass">The class whose grid and windows the read takes.</param>
    /// <param name="divisor">The residual chain's complex response on the grid; null or empty divides nothing.</param>
    /// <param name="floorDb">Where the divisor is too weak to divide by, in dB below its peak.</param>
    /// <exception cref="ArgumentNullException"><paramref name="ir"/> or <paramref name="junctionClass"/> is null.</exception>
    /// <exception cref="ArgumentException">The divisor does not match the grid.</exception>
    public static PointSpectrum ReadDivided(
        IReadOnlyList<Complex> ir,
        int sampleRateHz,
        JunctionClass junctionClass,
        IReadOnlyList<Complex>? divisor,
        double floorDb = Resonalyze.Tuning.Quality.ChainDeembedder.FloorDb)
    {
        (Complex?[] bins, double bulkDelaySeconds) = RawBins(ir, sampleRateHz, junctionClass);
        if (divisor is not { Count: > 0 })
        {
            return Finish(bins, junctionClass, sampleRateHz, bulkDelaySeconds);
        }

        if (divisor.Count != bins.Length)
        {
            throw new ArgumentException("O divisor precisa estar na mesma grade da leitura.", nameof(divisor));
        }

        double peak = 0.0;
        for (int i = 0; i < divisor.Count; i++)
        {
            double magnitude = divisor[i].Magnitude;
            if (double.IsFinite(magnitude) && magnitude > peak)
            {
                peak = magnitude;
            }
        }

        double floor = peak * Math.Pow(10.0, floorDb / 20.0);

        // The division happens on the RAW bins, one per grid point, and only then the 1/6-octave vector average: dividing
        // the averaged reading would compute mean(H·D)/D, which is not mean(H) whenever the chain varies in frequency.
        var divided = new Complex?[bins.Length];
        for (int i = 0; i < bins.Length; i++)
        {
            Complex? value = bins[i];
            Complex chain = divisor[i];
            double magnitude = chain.Magnitude;
            if (value is not { } sample || !(magnitude >= floor) || !(peak > 0.0) || magnitude <= 0.0)
            {
                divided[i] = null;
                continue;
            }

            Complex ratio = sample / chain;
            divided[i] = double.IsFinite(ratio.Real) && double.IsFinite(ratio.Imaginary) ? ratio : null;
        }

        return Finish(divided, junctionClass, sampleRateHz, bulkDelaySeconds);
    }

    /// <summary>The raw (undivided) read of <paramref name="ir"/> on the class's grid, before the vector averaging.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The rate is not positive.</exception>
    public static PointSpectrum ReadRaw(IReadOnlyList<Complex> ir, int sampleRateHz, JunctionClass junctionClass)
    {
        (Complex?[] bins, double bulkDelaySeconds) = RawBins(ir, sampleRateHz, junctionClass);
        return Finish(bins, junctionClass, sampleRateHz, bulkDelaySeconds);
    }

    // The transform of the windowed segment at every point of the class's grid, before the 1/6-octave average.
    private static (Complex?[] Bins, double BulkDelaySeconds) RawBins(
        IReadOnlyList<Complex> ir, int sampleRateHz, JunctionClass junctionClass)
    {
        ArgumentNullException.ThrowIfNull(ir);
        ArgumentNullException.ThrowIfNull(junctionClass);
        if (sampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sampleRateHz), sampleRateHz, "The junction reading needs a positive sample rate.");
        }

        double[] grid = GridOf(junctionClass);
        var raw = new Complex?[grid.Length];
        double bulkDelaySeconds = 0.0;
        if (ir.Count > 0)
        {
            int peak = PeakIndex(ir);
            bulkDelaySeconds = peak / (double)sampleRateHz;

            // The regime is the junction's, not the bin's: a junction whose crossing sits below 1 kHz is read through the
            // long window on every bin, and one whose crossing sits at or above it through the short window on every bin.
            // Choosing per bin would let the 1/6-octave average straddle the transition, where the two windows disagree.
            bool shortWindow = UsesShortWindow(junctionClass);
            (Complex[] window, int start) = Window(ir, sampleRateHz, peak, shortWindow);
            // No bin AT or ABOVE Nyquist is published: at f = rate/2 the transform degenerates to a real alternating sum
            // with no phase, and past it the bin is an alias of a lower frequency. A 32 kHz capture therefore ends its
            // reading at 16 kHz, whatever the class's own grid reaches.
            double nyquist = sampleRateHz / 2.0;
            for (int i = 0; i < grid.Length; i++)
            {
                raw[i] = grid[i] < nyquist ? Transform(window, sampleRateHz, grid[i], start) : null;
            }
        }

        return (raw, bulkDelaySeconds);
    }

    // The published reading: the class's grid with the raw bins averaged over the 1/6-octave window. A centre at or above
    // Nyquist is not published at all — the reading ends where the capture does, whatever the class's own grid reaches.
    private static PointSpectrum Finish(
        Complex?[] raw, JunctionClass junctionClass, int sampleRateHz, double bulkDelaySeconds)
    {
        double[] grid = GridOf(junctionClass);
        Complex?[] averaged = AverageOverOctave(grid, raw, bulkDelaySeconds);
        double nyquist = sampleRateHz / 2.0;
        for (int i = 0; i < grid.Length; i++)
        {
            if (!(grid[i] < nyquist))
            {
                averaged[i] = null;
            }
        }

        return new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(averaged), sampleRateHz);
    }

    /// <summary>
    /// True when a junction's crossing sits at or above <see cref="ShortWindowFromHz"/>, so its whole read takes the short
    /// window (Req. 13.12). The bass and midbass↔mid junctions are read through the long window; the mid↔tweeter one
    /// through the short window.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="junctionClass"/> is null.</exception>
    public static bool UsesShortWindow(JunctionClass junctionClass)
    {
        ArgumentNullException.ThrowIfNull(junctionClass);
        return junctionClass.CrossingWindow.Lo >= ShortWindowFromHz;
    }

    /// <summary>
    /// The reading of a response already sampled on <paramref name="frequenciesHz"/>, averaged over the same 1/6-octave
    /// window the impulse path uses. The absolute time is the caller's: the values carry whatever phase the source had.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The lists differ in length.</exception>
    public static PointSpectrum Average(
        IReadOnlyList<double> frequenciesHz,
        IReadOnlyList<Complex> values,
        JunctionClass junctionClass,
        int sampleRateHz)
    {
        ArgumentNullException.ThrowIfNull(frequenciesHz);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(junctionClass);
        if (frequenciesHz.Count != values.Count)
        {
            throw new ArgumentException(
                "The frequencies and the values of a response must have the same length.", nameof(values));
        }

        double[] grid = GridOf(junctionClass);
        var raw = new Complex?[grid.Length];

        // Remove bulk linear propagation delay before complex 1/6-octave averaging and restore exact phase at each
        // grid centre, so flight-time phase wrapping never causes sinc attenuation or phase inversion.
        double nyquist = sampleRateHz / 2.0;
        var nullableSource = new Complex?[values.Count];
        for (int j = 0; j < values.Count; j++)
        {
            Complex v = values[j];
            nullableSource[j] = frequenciesHz[j] < nyquist && double.IsFinite(v.Real) && double.IsFinite(v.Imaginary)
                ? v
                : null;
        }

        double tauRef = EstimateBulkDelaySeconds(frequenciesHz, nullableSource, hintSeconds: 0.0);

        double halfRatio = Math.Pow(2.0, JunctionConstants.AverageOctaves / 2.0);
        for (int i = 0; i < grid.Length; i++)
        {
            double centre = grid[i];
            if (!(centre < nyquist))
            {
                raw[i] = null;
                continue;
            }

            double low = centre / halfRatio;
            double high = centre * halfRatio;
            Complex sum = Complex.Zero;
            int count = 0;
            for (int j = 0; j < frequenciesHz.Count; j++)
            {
                double hz = frequenciesHz[j];
                if (hz < low || hz > high || nullableSource[j] is not { } value)
                {
                    continue;
                }

                Complex derotated = tauRef == 0.0
                    ? value
                    : value * Complex.FromPolarCoordinates(1.0, Math.Tau * hz * tauRef);
                sum += derotated;
                count++;
            }

            if (count > 0)
            {
                Complex mean = sum / count;
                raw[i] = tauRef == 0.0
                    ? mean
                    : mean * Complex.FromPolarCoordinates(1.0, -Math.Tau * centre * tauRef);
            }
            else
            {
                raw[i] = null;
            }
        }

        return new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(raw), sampleRateHz);
    }

    /// <summary>
    /// Applies a delay to every point of <paramref name="spectrum"/> — e^(−j2πfτ) — which is what the simulator does to
    /// place a way at its delay before summing. Null points stay null.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="spectrum"/> is null.</exception>
    public static PointSpectrum Delay(PointSpectrum spectrum, double delayMs)
    {
        ArgumentNullException.ThrowIfNull(spectrum);
        double seconds = delayMs / 1000.0;
        var values = new Complex?[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i] is { } value
                ? value * Complex.FromPolarCoordinates(1.0, -Math.Tau * spectrum.FrequenciesHz[i] * seconds)
                : null;
        }

        return new PointSpectrum(spectrum.FrequenciesHz, Array.AsReadOnly(values), spectrum.SampleRateHz);
    }

    /// <summary>Scales every point by <paramref name="gainDb"/>; null points stay null.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="spectrum"/> is null.</exception>
    public static PointSpectrum Scale(PointSpectrum spectrum, double gainDb)
    {
        ArgumentNullException.ThrowIfNull(spectrum);
        double gain = Math.Pow(10.0, gainDb / 20.0);
        var values = new Complex?[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i] is { } value ? value * gain : null;
        }

        return new PointSpectrum(spectrum.FrequenciesHz, Array.AsReadOnly(values), spectrum.SampleRateHz);
    }

    /// <summary>Multiplies every point by <paramref name="factor"/>; null points stay null.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PointSpectrum Multiply(PointSpectrum spectrum, Func<double, Complex> factor)
    {
        ArgumentNullException.ThrowIfNull(spectrum);
        ArgumentNullException.ThrowIfNull(factor);
        var values = new Complex?[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i] is { } value ? value * factor(spectrum.FrequenciesHz[i]) : null;
        }

        return new PointSpectrum(spectrum.FrequenciesHz, Array.AsReadOnly(values), spectrum.SampleRateHz);
    }

    /// <summary>Adds two readings point by point; a point is null when either side is.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The grids differ.</exception>
    public static PointSpectrum Sum(PointSpectrum first, PointSpectrum second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (first.Count != second.Count)
        {
            throw new ArgumentException("The two readings must be on the same grid.", nameof(second));
        }

        for (int i = 0; i < first.Count; i++)
        {
            double tolerance = Math.Max(1e-6, 1e-4 * Math.Max(Math.Abs(first.FrequenciesHz[i]), Math.Abs(second.FrequenciesHz[i])));
            if (Math.Abs(first.FrequenciesHz[i] - second.FrequenciesHz[i]) > tolerance)
            {
                throw new ArgumentException("The two readings must be on the same grid.", nameof(second));
            }
        }

        var values = new Complex?[first.Count];
        for (int i = 0; i < first.Count; i++)
        {
            values[i] = first.Values[i] is { } a && second.Values[i] is { } b ? a + b : null;
        }

        return new PointSpectrum(first.FrequenciesHz, Array.AsReadOnly(values), first.SampleRateHz);
    }

    /// <summary>The index of the largest absolute sample, or 0 for a silent record.</summary>
    public static int PeakIndex(IReadOnlyList<Complex> ir)
    {
        ArgumentNullException.ThrowIfNull(ir);

        int peak = 0;
        double magnitude = 0.0;
        for (int i = 0; i < ir.Count; i++)
        {
            double value = ir[i].Magnitude;
            if (value > magnitude)
            {
                magnitude = value;
                peak = i;
            }
        }

        return peak;
    }

    /// <summary>The class's grid: 96 points per octave from its low edge to its high one, and never PAST it — the last
    /// point is the last one at or below <see cref="JunctionClass.Grid"/>'s upper edge, so a class read on 20–630 Hz does
    /// not publish a bin at 630.82 Hz that its own limit does not cover.</summary>
    public static double[] GridOf(JunctionClass junctionClass)
    {
        ArgumentNullException.ThrowIfNull(junctionClass);

        double ratio = Math.Pow(2.0, 1.0 / JunctionConstants.PointsPerOctave);
        double limit = junctionClass.Grid.Hi;
        var grid = new List<double>(512);
        for (double value = junctionClass.Grid.Lo; value <= limit; value *= ratio)
        {
            grid.Add(value);
        }

        return grid.ToArray();
    }

    private static Complex?[] AverageOverOctave(double[] grid, Complex?[] raw, double bulkDelayHintSeconds)
    {
        // Remove the bulk linear delay ramp before complex 1/6-octave vector averaging and re-apply the exact
        // propagation phase at each bin centre, preventing sinc attenuation and 180° phase flips at non-zero delays.
        double tauRef = EstimateBulkDelaySeconds(grid, raw, bulkDelayHintSeconds);
        var derotated = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            if (raw[i] is { } value)
            {
                derotated[i] = tauRef == 0.0
                    ? value
                    : value * Complex.FromPolarCoordinates(1.0, Math.Tau * grid[i] * tauRef);
            }
        }

        var averaged = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            int low = Math.Max(0, i - HalfWindowPoints);
            int high = Math.Min(grid.Length - 1, i + HalfWindowPoints);
            Complex sum = Complex.Zero;
            int count = 0;
            for (int j = low; j <= high; j++)
            {
                if (derotated[j] is { } value)
                {
                    sum += value;
                    count++;
                }
            }

            if (count > 0)
            {
                Complex mean = sum / count;
                averaged[i] = tauRef == 0.0
                    ? mean
                    : mean * Complex.FromPolarCoordinates(1.0, -Math.Tau * grid[i] * tauRef);
            }
        }

        return averaged;
    }

    // Refines a bulk delay hint (seconds) using the median adjacent-bin phase slope over the lowest valid bins
    // (where Δf is smallest, keeping the aliasing threshold 1/(2·Δf) well above automotive delays).
    private static double EstimateBulkDelaySeconds(
        IReadOnlyList<double> frequenciesHz, IReadOnlyList<Complex?> raw, double hintSeconds)
    {
        double hint = double.IsFinite(hintSeconds) ? hintSeconds : 0.0;
        var residuals = new List<double>(32);
        int prevIndex = -1;
        Complex prevDerot = Complex.Zero;
        for (int i = 0; i < frequenciesHz.Count && i < raw.Count && residuals.Count < 32; i++)
        {
            if (raw[i] is not { } value || !(value.Magnitude > 0.0))
            {
                continue;
            }

            Complex derot = hint == 0.0
                ? value
                : value * Complex.FromPolarCoordinates(1.0, Math.Tau * frequenciesHz[i] * hint);
            if (prevIndex >= 0)
            {
                double df = frequenciesHz[i] - frequenciesHz[prevIndex];
                if (df > 0.0)
                {
                    Complex product = derot * Complex.Conjugate(prevDerot);
                    double deltaTau = -product.Phase / (Math.Tau * df);
                    if (double.IsFinite(deltaTau))
                    {
                        residuals.Add(deltaTau);
                    }
                }
            }

            prevIndex = i;
            prevDerot = derot;
        }

        if (residuals.Count == 0)
        {
            return hint;
        }

        residuals.Sort();
        int mid = residuals.Count / 2;
        double medianResidual = residuals.Count % 2 == 1
            ? residuals[mid]
            : 0.5 * (residuals[mid - 1] + residuals[mid]);
        return hint + medianResidual;
    }

    // The windowed segment of the impulse around its own peak, with the segment's ABSOLUTE start sample: the transform
    // rotates by that start, so the way's phase keeps the loopback's time origin.
    private static (Complex[] Window, int Start) Window(
        IReadOnlyList<Complex> ir, int sampleRateHz, int peak, bool shortWindow)
    {
        double preMs = shortWindow ? JunctionConstants.ReadAbovePreMs : JunctionConstants.ReadBelowPreMs;
        double postMs = shortWindow ? JunctionConstants.ReadAbovePostMs : JunctionConstants.ReadBelowPostMs;
        int pre = (int)Math.Round(sampleRateHz * preMs / 1000.0);
        int post = (int)Math.Round(sampleRateHz * postMs / 1000.0);
        int length = Math.Max(1, pre + post);
        var window = new Complex[length];

        // The taper covers a fraction of the POST-peak side only, so its cosine reaches zero exactly at the window's end:
        // a taper measured from the window's start plus a fraction of the whole window runs past the record and never
        // reaches zero, which leaves a step at the cut that the transform reads as a broadband smear.
        int taper = shortWindow
            ? (int)Math.Round(sampleRateHz * JunctionConstants.ReadAboveTaperMs / 1000.0)
            : (int)Math.Round(post * JunctionConstants.ReadBelowTaperFraction);
        taper = Math.Clamp(taper, 0, length);
        int taperStart = length - taper;

        int start = peak - pre;
        for (int i = 0; i < length; i++)
        {
            int index = start + i;
            if (index < 0 || index >= ir.Count)
            {
                continue;
            }

            double weight = 1.0;
            if (taper > 0 && i >= taperStart)
            {
                // A half cosine from 1 to 0 over the taper, which is the cosine tail below 1 kHz and the half-Hann above.
                double t = (i - taperStart + 1) / (double)(taper + 1);
                weight = 0.5 * (1.0 + Math.Cos(Math.PI * t));
            }

            window[i] = ir[index] * weight;
        }

        return (window, start);
    }

    private static Complex? Transform(Complex[] window, int sampleRateHz, double hz, int startSample)
    {
        // The DTFT of the windowed impulse at one frequency, by an advancing complex multiply: one multiply-add per sample,
        // and the rotation is reset from the exact angle so its magnitude cannot drift over the long window. The rotation
        // starts at the window's ABSOLUTE start sample, so the result is referenced to the loopback (t = 0) and not to the
        // way's own peak: two ways that arrive at different times keep that difference in their phase.
        double angle = -Math.Tau * hz / sampleRateHz;
        Complex step = Complex.FromPolarCoordinates(1.0, angle);
        Complex rotation = Complex.FromPolarCoordinates(1.0, angle * startSample);
        Complex sum = Complex.Zero;
        for (int i = 0; i < window.Length; i++)
        {
            if (window[i] != Complex.Zero)
            {
                sum += window[i] * rotation;
            }

            rotation *= step;
            if ((i & 0xFF) == 0xFF)
            {
                rotation = Complex.FromPolarCoordinates(1.0, angle * (startSample + i + 1));
            }
        }

        return double.IsFinite(sum.Real) && double.IsFinite(sum.Imaginary) ? sum : null;
    }
}
