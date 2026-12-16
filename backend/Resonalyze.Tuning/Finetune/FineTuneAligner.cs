using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tuning.Finetune;

/// <summary>
/// What "alinhar no cursor" found (Req. 22.3): the delay between the two ways the band-limited correlation read, the
/// device tick nearest to it and the value the device would dial, with the correlation's own quality.
/// </summary>
/// <param name="RawDelayMs">The delay the LOWER way needs to reach the upper one, in ms. It is the negative of the delay
/// the correlation adds to the upper way, so it is positive when the upper way is the late one — the number the user reads
/// as "quanto atrasar o sub".</param>
/// <param name="Ticks">The device tick nearest to <paramref name="RawDelayMs"/>; may be outside [0, MaxDelayTicks], which
/// <paramref name="IsFeasible"/> then reports.</param>
/// <param name="DelayMs">The delay of <paramref name="Ticks"/> on the grid, in ms.</param>
/// <param name="IsFeasible">True when the device takes <paramref name="Ticks"/>.</param>
/// <param name="Coefficient">The correlation coefficient of the winning lobe, in [−1, 1].</param>
/// <param name="InvertPolarity">True when the ways only align with the upper one inverted.</param>
/// <param name="EdgePinned">The lobe was found on the search window's edge, so its position is a window artifact.</param>
/// <param name="CursorHz">The cursor the correlation was band-limited around, in Hz.</param>
/// <param name="BandLowHz">The lower edge of the correlation's band, in Hz.</param>
/// <param name="BandHighHz">Its upper edge, in Hz.</param>
/// <param name="Reason">Why the result is not usable, in Portuguese; null when it is.</param>
public sealed record FineTuneAlignment(
    double RawDelayMs,
    int Ticks,
    double DelayMs,
    bool IsFeasible,
    double Coefficient,
    bool InvertPolarity,
    bool EdgePinned,
    double CursorHz,
    double BandLowHz,
    double BandHighHz,
    string? Reason)
{
    /// <summary>True when the reading can be dialled: the device takes the tick and the lobe was not pinned on the
    /// window's edge.</summary>
    public bool IsUsable => IsFeasible && !EdgePinned && Reason is null;
}

/// <summary>
/// The fine-tune tool's "align at cursor" (Req. 22.3, Property 42): the delay between the two ways read by a
/// band-limited normalized cross-correlation one octave wide around the cursor, then snapped to the device's own delay
/// grid. The correlation is <see cref="VirtualCrossoverAnalysis.FindBandLimitedCorrelationDelay"/>, the same function the
/// engine and the capture gates use, so the reading cannot disagree with them.
/// </summary>
public static class FineTuneAligner
{
    /// <summary>The width of the correlation band, in octaves (Req. 22.3): one.</summary>
    public const double PassOctaves = 1.0;

    /// <summary>The half-window of the search, in ms. The design reads a junction within ±10 ms, and the device's own
    /// delay ceiling can be larger, so the window is whichever is bigger.</summary>
    public const double SearchRangeMs = 10.0;

    /// <summary>
    /// Aligns the upper way to the lower one at <paramref name="cursorHz"/> (Req. 22.3): the band-limited correlation
    /// around the cursor gives the delay to add to <paramref name="upper"/>, which <see cref="DeviceGrid.ToDelayTicks"/>
    /// then snaps to the device's grid. The sign convention is the correlation's own: a positive delay is added to the
    /// upper way.
    /// </summary>
    /// <param name="lower">The lower way's impulse, t = 0 at the loopback.</param>
    /// <param name="upper">The upper way's impulse, same reference.</param>
    /// <param name="sampleRateHz">Their rate.</param>
    /// <param name="cursorHz">The cursor, in Hz; the band is one octave around it.</param>
    /// <param name="grid">The device's grid the reading is snapped to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="lower"/>, <paramref name="upper"/> or <paramref name="grid"/>
    /// is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The rate or the cursor is not positive.</exception>
    /// <exception cref="ArgumentException">An impulse is empty.</exception>
    public static FineTuneAlignment AlignAtCursor(
        IReadOnlyList<double> lower,
        IReadOnlyList<double> upper,
        int sampleRateHz,
        double cursorHz,
        DeviceGrid grid)
    {
        ArgumentNullException.ThrowIfNull(lower);
        ArgumentNullException.ThrowIfNull(upper);
        ArgumentNullException.ThrowIfNull(grid);
        if (sampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRateHz), sampleRateHz, "A taxa precisa ser positiva.");
        }
        if (!(double.IsFinite(cursorHz) && cursorHz > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(cursorHz), cursorHz, "A frequência do cursor precisa ser positiva.");
        }
        if (lower.Count == 0 || upper.Count == 0)
        {
            throw new ArgumentException("Os dois impulsos são necessários para alinhar no cursor.");
        }

        double searchRangeMs = Math.Max(SearchRangeMs, grid.MaxDelayMs);
        CorrelationAlignmentResult correlation = VirtualCrossoverAnalysis.FindBandLimitedCorrelationDelay(
            ToComplex(lower), ToComplex(upper), sampleRateHz, cursorHz, PassOctaves, searchRangeMs);

        // The polarity is a SEPARATE control of the tool (Req. 22.1), so the alignment reports the delay of the ways as
        // they are dialled: the same-polarity lobe decides, and the inverted one is only the answer when it is clearly
        // stronger. Inside a one-octave band the two lobes are nearly equal in height, and letting the taller one decide
        // would flip the polarity on a fraction of a decibel of noise — a reading the user did not ask for.
        CorrelationDelayCandidate positive = correlation.PositivePeak;
        CorrelationDelayCandidate negative = correlation.NegativeTrough;
        bool inverted = Math.Abs(negative.Coefficient) > Math.Abs(positive.Coefficient) + PolarityMargin;
        CorrelationDelayCandidate best = inverted ? negative : positive;

        // The correlation's own peak is refined on the sample grid, which at a low cursor is coarse: a one-octave band at
        // 45 Hz is a broad lobe, and the parabolic refinement of a sampled peak is biased by more than a device tick. The
        // band-limited correlation is therefore evaluated at fractional lags around the coarse peak, on the same weighted
        // cross-spectrum, so the reading lands on the tick the true delay is on (Property 42).
        double refinedLagMs = RefineLagMs(
            ToComplex(lower), ToComplex(upper), sampleRateHz, cursorHz, best.DelayMs, inverted);

        // The correlation returns the delay to ADD to the second (upper) way. The tool dials the delay of the LOWER way,
        // so the reading is its negative: the upper way being late by τ means the sub must be delayed by τ.
        double rawDelayMs = -refinedLagMs;
        int ticks = grid.ToDelayTicks(rawDelayMs);
        GridResult<int> check = grid.CheckDelayTicks(ticks);
        string? reason = null;
        if (best.EdgePinned)
        {
            reason = "A correlação achou o pico na borda da janela de busca; o atraso não é confiável. " +
                     "Aproxime o cursor do cruzamento ou ajuste o delay à mão.";
        }
        else if (check.Status != GridStatus.Accepted)
        {
            reason = check.Message;
        }

        return new FineTuneAlignment(
            rawDelayMs,
            ticks,
            grid.DelayMs(ticks),
            check.Status == GridStatus.Accepted,
            best.Coefficient,
            inverted,
            best.EdgePinned,
            cursorHz,
            correlation.BandLowHz,
            correlation.BandHighHz,
            reason);
    }

    /// <summary>How much stronger the inverted lobe must be before the alignment reports an inverted polarity, as a
    /// difference of correlation coefficients.</summary>
    public const double PolarityMargin = 0.15;

    /// <summary>The half-width of the fractional-lag search around the coarse peak, in ms: two device ticks, so the
    /// refinement can never walk to another lobe.</summary>
    public const double RefineHalfWidthMs = 0.02;

    /// <summary>How many ternary-search iterations the refinement runs: each one shrinks the bracket by a third, so 80
    /// iterations take a 40 µs bracket below a nanosecond.</summary>
    public const int RefineIterations = 80;

    /// <summary>
    /// The band-limited correlation evaluated at FRACTIONAL lags around <paramref name="coarseLagMs"/>, on the same
    /// weighted cross-spectrum the correlation itself uses: the lag whose coefficient is the extremum of the requested
    /// sign. A sampled peak's parabolic refinement is biased by more than a device tick at a low cursor, where a
    /// one-octave lobe is broad; evaluating the correlation at the fractional lag directly has no such bias.
    /// </summary>
    /// <param name="lower">The lower way's impulse.</param>
    /// <param name="upper">The upper way's impulse.</param>
    /// <param name="sampleRateHz">Their rate.</param>
    /// <param name="cursorHz">The cursor, in Hz.</param>
    /// <param name="coarseLagMs">The coarse peak the correlation found, in ms.</param>
    /// <param name="inverted">True to look for the trough instead of the peak.</param>
    /// <exception cref="ArgumentNullException">An impulse is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The rate or the cursor is not positive.</exception>
    public static double RefineLagMs(
        Complex[] lower,
        Complex[] upper,
        int sampleRateHz,
        double cursorHz,
        double coarseLagMs,
        bool inverted)
    {
        ArgumentNullException.ThrowIfNull(lower);
        ArgumentNullException.ThrowIfNull(upper);
        if (sampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRateHz), sampleRateHz, "A taxa precisa ser positiva.");
        }
        if (!(double.IsFinite(cursorHz) && cursorHz > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(cursorHz), cursorHz, "A frequência do cursor precisa ser positiva.");
        }

        // The band and the weights are the correlation's own: the same raised-cosine over log frequency, squared, so the
        // refined reading is the same quantity the coarse one was.
        double nyquist = sampleRateHz / 2.0;
        double halfOctaves = PassOctaves / 2.0;
        double lowHz = Math.Max(20.0, cursorHz / Math.Pow(2.0, halfOctaves));
        double highHz = Math.Min(nyquist * 0.95, cursorHz * Math.Pow(2.0, halfOctaves));
        if (highHz <= lowHz)
        {
            highHz = Math.Min(nyquist * 0.95, Math.Max(lowHz * Math.Sqrt(2.0), lowHz + 1.0));
        }

        int fftLength = DspMath.NextPowerOfTwo(lower.Length + upper.Length);
        Complex[] lowerSpectrum = Forward(lower, fftLength);
        Complex[] upperSpectrum = Forward(upper, fftLength);

        // The weighted cross-spectrum, kept once: every fractional lag is one sum over it.
        var cross = new Complex[fftLength];
        for (int k = 0; k < fftLength; k++)
        {
            double frequency = (double)k / fftLength * sampleRateHz;
            if (frequency > nyquist)
            {
                frequency = sampleRateHz - frequency;
            }

            double weight = BandWeight(frequency, lowHz, highHz);
            cross[k] = weight * weight * lowerSpectrum[k] * Complex.Conjugate(upperSpectrum[k]);
        }

        // A ternary search on the bracket around the coarse peak: the lobe is smooth and unimodal inside it, and a
        // discrete scan would stop on the scan's own grid — which at a low cursor is coarser than a device tick.
        double sign = inverted ? -1.0 : 1.0;
        double low = coarseLagMs - RefineHalfWidthMs;
        double high = coarseLagMs + RefineHalfWidthMs;
        for (int i = 0; i < RefineIterations; i++)
        {
            double left = low + (high - low) / 3.0;
            double right = high - (high - low) / 3.0;
            if (sign * CorrelationAt(cross, sampleRateHz, left / 1000.0) <
                sign * CorrelationAt(cross, sampleRateHz, right / 1000.0))
            {
                low = left;
            }
            else
            {
                high = right;
            }
        }

        return (low + high) / 2.0;
    }

    // The correlation at one lag, in seconds: the inverse transform's value at that lag, taken as the sum over the
    // weighted cross-spectrum of e^{+j2πfτ}. The frequency is SIGNED — the upper half of the spectrum is the
    // negative-frequency mirror — so the rotation is the conjugate there, exactly as the inverse transform applies it.
    // The sign of the lag is the correlation's own: a positive lag is added to the second way.
    private static double CorrelationAt(Complex[] cross, int sampleRateHz, double lagSeconds)
    {
        int length = cross.Length;
        int last = length / 2;
        double sum = 0.0;
        for (int k = 0; k < length; k++)
        {
            double frequency = (k <= last ? k : k - length) * (double)sampleRateHz / length;
            double angle = Math.Tau * frequency * lagSeconds;
            Complex rotation = Complex.FromPolarCoordinates(1.0, angle);
            sum += (cross[k] * rotation).Real;
        }

        return sum / length;
    }

    private static Complex[] Forward(Complex[] samples, int fftLength)
    {
        var spectrum = new Complex[fftLength];
        Array.Copy(samples, spectrum, samples.Length);
        MathNet.Numerics.IntegralTransforms.Fourier.Forward(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);
        return spectrum;
    }

    // The raised cosine over log frequency the correlation weights its bins with: no brickwall ringing.
    private static double BandWeight(double frequencyHz, double lowHz, double highHz)
    {
        if (frequencyHz <= lowHz || frequencyHz >= highHz)
        {
            return 0.0;
        }

        double position = (Math.Log2(frequencyHz) - Math.Log2(lowHz)) / (Math.Log2(highHz) - Math.Log2(lowHz));
        return 0.5 - 0.5 * Math.Cos(Math.Tau * position);
    }

    /// <summary>
    /// The positions a Salto_de_Ciclo lands on (Req. 22.2, 14.5): every delay the device takes that differs from
    /// <paramref name="referenceTicks"/> by a whole number of cycles of the crossing, within the device's ceiling. A cycle
    /// at 70 Hz lasts 14.29 ms, so the marks are the n·T positions the design names, never a fixed period of the class's
    /// window.
    /// </summary>
    /// <param name="referenceTicks">The delay the marks are counted from, in ticks.</param>
    /// <param name="crossingHz">The measured acoustic crossing, in Hz; NaN or zero yields no marks.</param>
    /// <param name="grid">The device's grid.</param>
    /// <exception cref="ArgumentNullException"><paramref name="grid"/> is null.</exception>
    public static IReadOnlyList<int> CycleSkipMarks(int referenceTicks, double crossingHz, DeviceGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (!(double.IsFinite(crossingHz) && crossingHz > 0.0))
        {
            return Array.Empty<int>();
        }

        // Each mark is n cycles quantized ONCE, not the period quantized and then multiplied: at 120 Hz the period is
        // 8,3333 ms, which the 0,01 ms grid rounds to 833 ticks, and two cycles of that are 1666 — a tick short of the
        // 1667 the two cycles really are. The error grows with n, so the labels would drift off the nulls they name.
        var marks = new List<int>();
        for (int cycles = 1; ; cycles++)
        {
            int offset = grid.ToDelayTicks(cycles * 1000.0 / crossingHz);
            if (offset <= 0)
            {
                // A crossing so high that a cycle is below one device tick has no mark to land on; stopping here keeps the
                // loop from adding the reference itself forever.
                break;
            }

            int above = referenceTicks + offset;
            int below = referenceTicks - offset;
            bool any = false;
            if (above <= grid.MaxDelayTicks)
            {
                marks.Add(above);
                any = true;
            }

            if (below >= 0)
            {
                marks.Add(below);
                any = true;
            }

            if (!any)
            {
                break;
            }
        }

        marks.Sort();
        return Array.AsReadOnly(marks.ToArray());
    }

    private static Complex[] ToComplex(IReadOnlyList<double> samples)
    {
        var values = new Complex[samples.Count];
        for (int i = 0; i < samples.Count; i++)
        {
            values[i] = new Complex(samples[i], 0.0);
        }

        return values;
    }
}