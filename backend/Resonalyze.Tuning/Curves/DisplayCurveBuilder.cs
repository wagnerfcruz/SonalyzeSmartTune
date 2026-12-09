using System.Numerics;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Curves;

/// <summary>
/// What the curves of one capture are drawn with. <see cref="SmoothingCode"/> follows
/// <see cref="SpectrumSmoothing"/>: 1, 3, 6 (the default, 1/6 octave), 12, 24, 48, the psychoacoustic code or 0 for none
/// (Req. 5.9). <see cref="FdwCycles"/> is the frequency-dependent window of the phase and group delay (15 by default,
/// Req. 5.5). These options never reach an engine decision (Req. 5.10).
/// </summary>
/// <param name="SmoothingCode">A <see cref="SpectrumSmoothing"/> code; 6 (1/6 octave) when null.</param>
/// <param name="FdwCycles">Cycles inside the frequency-dependent gate; 15 when null.</param>
/// <param name="ImpulsePreMs">How far before the peak the impulse view starts; 20 ms by default.</param>
/// <param name="ImpulsePostMs">How far after the peak the impulse view ends; 180 ms by default.</param>
/// <param name="MaxImpulsePoints">The decimation ceiling of the impulse view; 4000 by default (Req. 5.12).</param>
public sealed record DisplayOptions(
    int? SmoothingCode = null,
    int? FdwCycles = null,
    double ImpulsePreMs = 20.0,
    double ImpulsePostMs = 180.0,
    int MaxImpulsePoints = DisplayCurveBuilder.MaxImpulsePoints)
{
    /// <summary>1/6 octave: the app-wide default of the display (Req. 5.9).</summary>
    public const int DefaultSmoothingCode = 6;

    /// <summary>The REW-style 15-cycle window (Req. 5.5).</summary>
    public const int DefaultFdwCycles = PhaseAnalysisSettings.DisplayFdwCycles;

    public int ResolvedSmoothingCode => SmoothingCode ?? DefaultSmoothingCode;

    /// <summary>True when <see cref="SmoothingCode"/> is one the display accepts (Req. 5.9).</summary>
    public bool HasAcceptedSmoothingCode => DisplayCurveBuilder.AcceptedSmoothingCodes.Contains(ResolvedSmoothingCode);

    /// <summary>The smoothing width in octaves; 0 when the code asks for none.</summary>
    public double SmoothingOctaves =>
        SpectrumSmoothing.SmoothingOctaves(ResolvedSmoothingCode);

    public int ResolvedFdwCycles => FdwCycles ?? DefaultFdwCycles;
}

/// <summary>A point average over the microphones of one capture. Only ever drawn (Req. 5.11).</summary>
/// <param name="Rms">10·log10 of the mean power: the level a listener hears.</param>
/// <param name="Vectorial">20·log10 of the mean complex response: what sums coherently.</param>
public sealed record PointAverage(IReadOnlyList<CurveValue> Rms, IReadOnlyList<CurveValue> Vectorial)
{
    /// <summary>Always true: point averages are display-only (Req. 5.11).</summary>
    public bool DisplayOnly => true;
}

/// <summary>Every curve of one capture on the Grade_Log (Req. 5.1). Every list has one point per
/// <see cref="LogGrid"/> frequency — or, for <see cref="Impulse"/>, per decimated time — in order, with null values for
/// bands nothing was measured in (Req. 5.7). <see cref="PhaseWrapped"/> additionally carries a null point at every wrap
/// (Req. 5.4), so it is the only curve with more points than the grid.</summary>
public sealed record DisplayCurves(
    IReadOnlyList<CurveValue> Magnitude,
    IReadOnlyList<CurveValue> Phase,
    IReadOnlyList<CurveValue> PhaseWrapped,
    IReadOnlyList<CurveValue> MinimumPhase,
    IReadOnlyList<CurveValue> ExcessPhase,
    IReadOnlyList<CurveValue> GroupDelay,
    IReadOnlyList<CurveValue> MinimumGroupDelay,
    IReadOnlyList<CurveValue> ExcessGroupDelay,
    IReadOnlyList<CurveValue> Coherence,
    IReadOnlyList<CurveValue> Impulse,
    PointAverage? PointAverage,
    double PhaseDetrendMs,
    double SmoothingOctaves,
    int SmoothingCode,
    double ImpulsePeakValue,
    double ImpulseRefMs,
    double PeakMs)
{
    /// <summary>0 ms on the impulse axis: the loopback reference "T" marker.</summary>
    public double ImpulseZeroMs => 0.0;
}

/// <summary>
/// Builds the REW-style display curves of one capture (Req. 5.1–5.9, 5.11–5.14): every frequency curve is resampled onto
/// the <see cref="LogGrid"/>, smoothed with the display smoothing and keeps a null where a band has no valid data. This
/// is the display path only; the engine reads its own decision windows (Req. 5.10).
/// </summary>
public sealed class DisplayCurveBuilder
{
    /// <summary>Ceiling of the decimated impulse view: 2000 columns of a minimum and a maximum (Req. 5.12).</summary>
    public const int MaxImpulsePoints = 4000;

    /// <summary>The display smoothing codes <see cref="DisplayOptions"/> accepts: 1, 3, 6, 12, 24 and 48 (1/N octave),
    /// <see cref="SpectrumSmoothing.PsychoacousticCode"/> and 0 for none (Req. 5.9).</summary>
    public static IReadOnlyList<int> AcceptedSmoothingCodes { get; } =
    [
        0, 1, 3, 6, 12, 24, 48, SpectrumSmoothing.PsychoacousticCode
    ];

    /// <summary>Discontinuity that counts as a wrap: a neighbour off by more than this many degrees gets a null between.</summary>
    public const double WrapBreakDegrees = 180.0;

    private readonly IReadOnlyList<double> grid;

    /// <summary>One builder for the app's Grade_Log: building a curve read does not change it, and the grid is shared.</summary>
    public static DisplayCurveBuilder Shared { get; } = new();

    public DisplayCurveBuilder(IReadOnlyList<double>? grid = null)
    {
        IReadOnlyList<double> resolved = grid ?? LogGrid.Default;
        if (resolved.Count < 2)
        {
            throw new ArgumentException("A Grade_Log precisa de pelo menos dois pontos.", nameof(grid));
        }

        this.grid = resolved;
    }

    public IReadOnlyList<double> Grid => grid;

    /// <param name="measurement">The capture, referenced to the loopback.</param>
    /// <param name="coherence">γ² on a uniform 0…Nyquist grid (the store's layout); null when the source carries none.</param>
    /// <param name="options">Display smoothing, FDW cycles and impulse extent.</param>
    public DisplayCurves Build(IImpulseMeasurement measurement, double[]? coherence, DisplayOptions options)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        ArgumentNullException.ThrowIfNull(options);
        ValidateOptions(options);

        DisplayOptions resolved = options.SmoothingCode is null
            ? options with { SmoothingCode = DisplayOptions.DefaultSmoothingCode }
            : options;

        // The gate follows the response's own start, so a long arrival never falls into the fade-out of the window: the
        // same anchor the magnitude reader uses. Without one, 0 ms.
        double gateOffsetMs = TransferIrStartCache.ResolveStartMs(measurement) ?? 0.0;

        // Phase, minimum and excess phase and the group delays are resampled first and smoothed on the Grade_Log, so
        // every curve of the view carries the one display width (Req. 5.9). Magnitude keeps the spectrum reader's own
        // log-grid resampling, which lands on this same grid.
        double smoothingInverseOctaves = 0.0;
        PhaseAnalysisSettings phaseSettings = new(
            PhaseWindowMode.FrequencyDependent,
            resolved.ResolvedFdwCycles,
            PhaseDetrendMode.Auto,
            ManualDetrendMilliseconds: 0.0,
            GateOffsetMs: gateOffsetMs,
            LeftMs: 2.0,
            PlateauMs: 10.0,
            RightMs: 5.0,
            Unwrap: true,
            SmoothingInverseOctaves: smoothingInverseOctaves);

        var magnitudeOptions = new FrequencyResponseOptions
        {
            SmoothingInverseOctaves = resolved.ResolvedSmoothingCode
        };

        AnalysisCurve magnitude = DataHelper.GetPrimarySpectrum(measurement, magnitudeOptions, null);
        AnalysisCurve unwrapped = DataHelper.GetPhase(measurement, phaseSettings, coherence);
        AnalysisCurve minimumPhase = DataHelper.GetMinimumPhase(measurement, phaseSettings);
        AnalysisCurve excessPhase = DataHelper.GetExcessPhase(measurement, phaseSettings, coherence);

        GroupDelayCurveSet groupDelay = DataHelper.GetGroupDelayCurves(
            measurement,
            phaseSettings,
            smoothingInverseOctaves,
            magnitudeGateDb: -30.0,
            includeMinimumPhase: true);

        double detrendMs = DataHelper.ResolvePhaseDetrendMilliseconds(measurement, phaseSettings);

        // The magnitude reader resamples onto its own copy of this grid; sampling it onto the builder's grid keeps every
        // curve on exactly the same frequencies (Req. 5.1, 5.8). A band the capture did not cover carries no reading on
        // any frequency curve, so the coverage mask applies to all of them (Req. 5.7).
        IReadOnlyList<CurveValue> magnitudeGrid = MaskUnmeasured(
            Smooth(ResampleLogCurve(magnitude.Points), resolved.SmoothingOctaves),
            measurement);
        IReadOnlyList<CurveValue> phaseGrid = MaskUnmeasured(
            Smooth(ResampleLogCurve(unwrapped.Points), resolved.SmoothingOctaves),
            measurement);
        IReadOnlyList<CurveValue> coherenceGrid = MaskUnmeasured(
            SmoothCoherence(coherence, measurement, resolved),
            measurement);

        (IReadOnlyList<CurveValue> impulse, double peakValue, double peakMs) =
            BuildImpulse(measurement, resolved);

        return new DisplayCurves(
            Magnitude: magnitudeGrid,
            Phase: phaseGrid,
            PhaseWrapped: WrapWithBreaks(phaseGrid),
            MinimumPhase: MaskUnmeasured(
                Smooth(ResampleLogCurve(minimumPhase.Points), resolved.SmoothingOctaves),
                measurement),
            ExcessPhase: MaskUnmeasured(
                Smooth(ResampleLogCurve(excessPhase.Points), resolved.SmoothingOctaves),
                measurement),
            GroupDelay: MaskUnmeasured(
                Smooth(ResampleLogCurve(groupDelay.Measured.Points), resolved.SmoothingOctaves),
                measurement),
            MinimumGroupDelay: groupDelay.Minimum is { } minimum
                ? MaskUnmeasured(
                    Smooth(ResampleLogCurve(minimum.Points), resolved.SmoothingOctaves),
                    measurement)
                : [],
            ExcessGroupDelay: groupDelay.Excess is { } excess
                ? MaskUnmeasured(
                    Smooth(ResampleLogCurve(excess.Points), resolved.SmoothingOctaves),
                    measurement)
                : [],
            Coherence: coherenceGrid,
            Impulse: impulse,
            PointAverage: null,
            PhaseDetrendMs: detrendMs,
            SmoothingOctaves: resolved.SmoothingOctaves,
            SmoothingCode: resolved.ResolvedSmoothingCode,
            ImpulsePeakValue: peakValue,
            ImpulseRefMs: peakMs,
            PeakMs: peakMs);
    }

    /// <summary>The unwrapped phase wrapped into (−180°, 180°], with a null point between any two neighbours more than
    /// 180° apart (Req. 5.4). Every non-null value stays congruent, modulo 360°, to its unwrapped value.</summary>
    public static IReadOnlyList<CurveValue> WrapWithBreaks(IReadOnlyList<CurveValue> unwrappedDeg)
    {
        ArgumentNullException.ThrowIfNull(unwrappedDeg);

        var wrapped = new List<CurveValue>(unwrappedDeg.Count + 8);
        CurveValue? previous = null;
        foreach (CurveValue point in unwrappedDeg)
        {
            if (!point.HasValue || point.Y is not { } phase)
            {
                wrapped.Add(new CurveValue(point.X, null));
                previous = null;
                continue;
            }

            double value = WrapDegrees(phase);
            if (previous is { } before && before.HasValue &&
                Math.Abs(value - before.Y!.Value) > WrapBreakDegrees)
            {
                wrapped.Add(new CurveValue((before.X + point.X) * 0.5, null));
            }

            wrapped.Add(new CurveValue(point.X, value));
            previous = wrapped[^1];
        }

        return wrapped;
    }

    /// <summary>Wraps one angle into (−180°, 180°].</summary>
    public static double WrapDegrees(double degrees)
    {
        if (!double.IsFinite(degrees))
        {
            return double.NaN;
        }

        double wrapped = degrees % 360.0;
        if (wrapped <= -180.0)
        {
            wrapped += 360.0;
        }
        else if (wrapped > 180.0)
        {
            wrapped -= 360.0;
        }

        return wrapped == 180.0 ? 180.0 : wrapped;
    }

    /// <summary>
    /// Linear FFT bins onto the Grade_Log. Each grid frequency owns the band from the geometric mean with its lower
    /// neighbour to the geometric mean with its upper one: two or more valid bins are averaged, fewer are bridged by
    /// linear interpolation in log f between the bracketing bins, and a band with nothing valid on both sides is null.
    /// Frequencies are handed out unrounded (Req. 5.8) and no point is ever removed (Req. 5.7).
    /// </summary>
    public IReadOnlyList<CurveValue> ResampleToGrid(IReadOnlyList<SignalPoint> linearBins) =>
        ResampleLogCurve(linearBins);

    /// <summary>Decimates by column of minimum and maximum so a long impulse keeps its two extremes (Req. 5.12).</summary>
    public static IReadOnlyList<CurveValue> DecimateMinMax(
        IReadOnlyList<CurveValue> samples,
        int maxPoints = MaxImpulsePoints)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (maxPoints < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPoints), maxPoints, "A decimação precisa de pelo menos 2 pontos.");
        }

        if (samples.Count <= maxPoints)
        {
            return samples;
        }

        // One column holds a minimum and a maximum, so a curve of maxPoints points spans maxPoints/2 columns.
        int columns = Math.Max(1, maxPoints / 2);
        var decimated = new List<CurveValue>(maxPoints);
        for (int column = 0; column < columns; column++)
        {
            long first = column * samples.Count / columns;
            long last = (column + 1L) * samples.Count / columns;
            if (last <= first)
            {
                continue;
            }

            int lowest = -1;
            int highest = -1;
            for (long i = first; i < last; i++)
            {
                if (!samples[(int)i].Y.HasValue)
                {
                    continue;
                }

                if (lowest < 0 || samples[(int)i].Y!.Value < samples[lowest].Y!.Value)
                {
                    lowest = (int)i;
                }

                if (highest < 0 || samples[(int)i].Y!.Value > samples[highest].Y!.Value)
                {
                    highest = (int)i;
                }
            }

            if (lowest < 0)
            {
                // A column with nothing measured keeps its first sample: every point comes from the input (Req. 5.12).
                decimated.Add(samples[(int)first]);
                continue;
            }

            // Time order is kept so the series stays monotonic in X.
            if (lowest <= highest)
            {
                decimated.Add(samples[lowest]);
                if (highest != lowest)
                {
                    decimated.Add(samples[highest]);
                }
            }
            else
            {
                decimated.Add(samples[highest]);
                decimated.Add(samples[lowest]);
            }
        }

        return decimated;
    }

    /// <summary>
    /// The RMS (10·log10 of the mean power) and vectorial (20·log10 of the mean complex response) averages of several
    /// point spectra on the Grade_Log. Both are display-only (Req. 5.11): the vectorial average never exceeds the RMS one,
    /// since |mean H|² ≤ mean |H|².
    /// </summary>
    public PointAverage Average(
        IReadOnlyList<Complex[]> pointSpectra,
        double binWidthHz,
        DisplayOptions options)
    {
        ArgumentNullException.ThrowIfNull(pointSpectra);
        ArgumentNullException.ThrowIfNull(options);
        if (pointSpectra.Count == 0)
        {
            throw new ArgumentException("A média precisa de pelo menos um ponto.", nameof(pointSpectra));
        }

        if (!(double.IsFinite(binWidthHz) && binWidthHz > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(binWidthHz), binWidthHz, "A largura dos bins precisa ser positiva.");
        }

        int half = pointSpectra.Min(spectrum => spectrum.Length) / 2;
        if (half < 2)
        {
            throw new ArgumentException("Cada espectro precisa de pelo menos dois bins.", nameof(pointSpectra));
        }

        var rmsBins = new List<SignalPoint>(half);
        var vectorBins = new List<SignalPoint>(half);
        for (int bin = 1; bin < half; bin++)
        {
            double frequency = bin * binWidthHz;
            double power = 0.0;
            Complex sum = Complex.Zero;
            foreach (Complex[] spectrum in pointSpectra)
            {
                power += spectrum[bin].Magnitude * spectrum[bin].Magnitude;
                sum += spectrum[bin];
            }

            double meanPower = power / pointSpectra.Count;
            Complex meanResponse = sum / pointSpectra.Count;
            rmsBins.Add(new SignalPoint(
                frequency, DataHelper.AmplitudeToDecibels(Math.Sqrt(meanPower))));
            vectorBins.Add(new SignalPoint(
                frequency, DataHelper.AmplitudeToDecibels(meanResponse.Magnitude)));
        }

        IReadOnlyList<CurveValue> rms = ResampleToGrid(rmsBins);
        IReadOnlyList<CurveValue> vector = ResampleToGrid(vectorBins);
        return new PointAverage(
            Smooth(rms, options.SmoothingOctaves),
            Smooth(vector, options.SmoothingOctaves));
    }

    /// <summary>Applies the display smoothing to a curve on the Grade_Log, leaving nulls in place.</summary>
    internal IReadOnlyList<CurveValue> Smooth(IReadOnlyList<CurveValue> curve, double smoothingOctaves)
    {
        if (!(smoothingOctaves > 0.0) || curve.Count < 2)
        {
            return curve;
        }

        var points = new List<SignalPoint>(curve.Count);
        foreach (CurveValue point in curve)
        {
            points.Add(new SignalPoint(point.X, point.Y ?? double.NaN));
        }

        List<SignalPoint> smoothed = DataHelper.SmoothLinear(points, smoothingOctaves);
        var result = new List<CurveValue>(smoothed.Count);
        for (int i = 0; i < smoothed.Count; i++)
        {
            result.Add(CurveValue.From(curve[i].X, smoothed[i].Y));
        }

        return result;
    }

    /// <summary>Nulls every band outside what the capture measured (Req. 5.7): a band below
    /// <see cref="IImpulseMeasurement.LowestMeasuredFrequencyHz"/> or above
    /// <see cref="IImpulseMeasurement.HighestMeasuredFrequencyHz"/> carries no data, however far the smoothing spreads.
    /// The edge is honoured with a relative tolerance: the Grade_Log's first and last frequencies come out as
    /// 20.000000000000004 and 20000.000000000004 Hz, so a capture declaring 20 Hz to 20 kHz would otherwise lose its own
    /// edge points to IEEE-754 rounding. The tolerance is 1e-9 relative, about 2e-5 Hz at 20 kHz — far below a grid step
    /// (about 0.13 Hz there), so it forgives rounding and nothing else.</summary>
    private static IReadOnlyList<CurveValue> MaskUnmeasured(
        IReadOnlyList<CurveValue> curve,
        IImpulseMeasurement measurement)
    {
        double lowest = measurement.LowestMeasuredFrequencyHz;
        double highest = measurement.HighestMeasuredFrequencyHz;
        bool maskBelow = lowest > 0.0 && double.IsFinite(lowest);
        bool maskAbove = highest > 0.0 && double.IsFinite(highest);
        if (!maskBelow && !maskAbove)
        {
            return curve;
        }

        const double RelativeTolerance = 1e-9;

        var masked = new List<CurveValue>(curve.Count);
        foreach (CurveValue point in curve)
        {
            masked.Add(maskBelow && point.X < lowest * (1.0 - RelativeTolerance) ||
                       maskAbove && point.X > highest * (1.0 + RelativeTolerance)
                ? new CurveValue(point.X, null)
                : point);
        }

        return masked;
    }

    private IReadOnlyList<CurveValue> ResampleLogCurve(IReadOnlyList<SignalPoint> linearBins)
    {
        var points = new List<CurveValue>(grid.Count);
        if (linearBins.Count == 0)
        {
            foreach (double frequency in grid)
            {
                points.Add(new CurveValue(frequency, null));
            }

            return points;
        }

        double ratio = grid.Count > 1 ? grid[1] / grid[0] : 1.0;
        double root = Math.Sqrt(ratio);
        int searchFrom = 0;

        for (int band = 0; band < grid.Count; band++)
        {
            double low = band == 0 ? grid[0] / root : Math.Sqrt(grid[band - 1] * grid[band]);
            double high = band == grid.Count - 1
                ? grid[^1] * root
                : Math.Sqrt(grid[band] * grid[band + 1]);

            // Bins are ascending, so the scan only moves forward.
            while (searchFrom < linearBins.Count && linearBins[searchFrom].X < low)
            {
                searchFrom++;
            }

            double sum = 0.0;
            int valid = 0;
            for (int bin = searchFrom; bin < linearBins.Count && linearBins[bin].X < high; bin++)
            {
                if (double.IsFinite(linearBins[bin].Y))
                {
                    sum += linearBins[bin].Y;
                    valid++;
                }
            }

            // Two or more bins in the cell: their mean. Fewer: bridge the neighbours in log f, or leave the null.
            points.Add(valid >= 2
                ? new CurveValue(grid[band], sum / valid)
                : new CurveValue(grid[band], BracketedValue(linearBins, grid[band])));
        }

        return points;
    }

    // Linear in log f between the nearest finite bins below and above; null when either side is missing.
    private static double? BracketedValue(IReadOnlyList<SignalPoint> bins, double frequency)
    {
        int above = FirstFiniteAtOrAbove(bins, frequency);
        int below = LastFiniteBelow(bins, frequency);
        if (below < 0 || above >= bins.Count)
        {
            return null;
        }

        double lowFrequency = bins[below].X;
        double highFrequency = bins[above].X;
        if (!(highFrequency > lowFrequency))
        {
            return bins[above].Y;
        }

        double fraction = Math.Log(frequency / lowFrequency) / Math.Log(highFrequency / lowFrequency);
        return bins[below].Y + fraction * (bins[above].Y - bins[below].Y);
    }

    private static int FirstFiniteAtOrAbove(IReadOnlyList<SignalPoint> bins, double frequency)
    {
        int low = 0;
        int high = bins.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (bins[middle].X < frequency)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        for (int i = low; i < bins.Count; i++)
        {
            if (double.IsFinite(bins[i].Y))
            {
                return i;
            }
        }

        return bins.Count;
    }

    private static int LastFiniteBelow(IReadOnlyList<SignalPoint> bins, double frequency)
    {
        int low = 0;
        int high = bins.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (bins[middle].X < frequency)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        for (int i = low - 1; i >= 0; i--)
        {
            if (double.IsFinite(bins[i].Y))
            {
                return i;
            }
        }

        return -1;
    }

    // γ² smoothed in a fractional-octave window as wide as the display smoothing, sampled on the grid, kept in [0, 1].
    // The store keeps coherence in one of two layouts: the whole symmetric FFT (one entry per bin of the impulse's own
    // length, the second half mirrored) or the half spectrum 0…Nyquist. Which one it is follows from the length.
    private IReadOnlyList<CurveValue> SmoothCoherence(
        double[]? coherence,
        IImpulseMeasurement measurement,
        DisplayOptions options)
    {
        var points = new List<CurveValue>(grid.Count);
        if (coherence is not { Length: > 1 } gamma || measurement.SampleRate <= 0)
        {
            foreach (double frequency in grid)
            {
                points.Add(new CurveValue(frequency, null));
            }

            return points;
        }

        int impulseLength = measurement.ImpulseResponse?.Length ?? 0;
        bool fullSpectrum = impulseLength > 2 && gamma.Length == impulseLength;
        int lastBin = fullSpectrum ? gamma.Length / 2 : gamma.Length - 1;
        double binWidthHz = fullSpectrum
            ? (double)measurement.SampleRate / gamma.Length
            : measurement.SampleRate / 2.0 / lastBin;
        double halfWidthOctaves = 0.5 * options.SmoothingOctaves;

        foreach (double frequency in grid)
        {
            double low = halfWidthOctaves > 0.0
                ? frequency / Math.Pow(2.0, halfWidthOctaves)
                : frequency;
            double high = halfWidthOctaves > 0.0
                ? frequency * Math.Pow(2.0, halfWidthOctaves)
                : frequency;

            int firstBin = Math.Max(1, (int)Math.Floor(low / binWidthHz));
            int last = Math.Min(lastBin, (int)Math.Ceiling(high / binWidthHz));
            if (firstBin > last)
            {
                firstBin = Math.Clamp((int)Math.Round(frequency / binWidthHz), 1, lastBin);
                last = firstBin;
            }

            double sum = 0.0;
            int valid = 0;
            for (int bin = firstBin; bin <= last; bin++)
            {
                if (double.IsFinite(gamma[bin]))
                {
                    sum += gamma[bin];
                    valid++;
                }
            }

            points.Add(valid == 0
                ? new CurveValue(frequency, null)
                : new CurveValue(frequency, Math.Clamp(sum / valid, 0.0, 1.0)));
        }

        return points;
    }

    private static (IReadOnlyList<CurveValue> Impulse, double PeakValue, double PeakMs) BuildImpulse(
        IImpulseMeasurement measurement,
        DisplayOptions options)
    {
        int sampleRate = measurement.SampleRate;
        var impulse = measurement.ImpulseResponse;
        if (impulse is not { Length: > 0 } ir || sampleRate <= 0)
        {
            return (Array.Empty<CurveValue>(), 0.0, 0.0);
        }

        int peakIndex = measurement.PeakIndex;
        double peakValue = ir[peakIndex].Magnitude;
        double peakMs = DspMath.ToSignedLag(peakIndex, ir.Length) * 1000.0 / sampleRate;

        int first = Math.Max(0, peakIndex - (int)(sampleRate * options.ImpulsePreMs / 1000.0));
        int last = Math.Min(ir.Length, peakIndex + (int)(sampleRate * options.ImpulsePostMs / 1000.0));
        double scale = peakValue > 0.0 ? 100.0 / peakValue : 0.0;

        var samples = new List<CurveValue>(Math.Max(0, last - first));
        for (int i = first; i < last; i++)
        {
            double timeMs = DspMath.ToSignedLag(i, ir.Length) * 1000.0 / sampleRate;
            samples.Add(new CurveValue(timeMs, ir[i].Real * scale));
        }

        return (DecimateMinMax(samples, options.MaxImpulsePoints), peakValue, peakMs);
    }

    private static void ValidateOptions(DisplayOptions options)
    {
        if (!options.HasAcceptedSmoothingCode)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), options.SmoothingCode, "A suavização de exibição precisa ser 1, 3, 6, 12, 24 ou 48 (1/N de oitava), psicoacústica ou 0.");
        }

        if (options.ResolvedFdwCycles <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.FdwCycles, "A janela FDW precisa de ciclos positivos.");
        }

        if (!(options.ImpulsePostMs > 0) || options.ImpulsePreMs < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options, "A janela do impulso precisa de uma extensão positiva.");
        }

        if (options.MaxImpulsePoints < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxImpulsePoints, "A decimação precisa de pelo menos 2 pontos.");
        }
    }
}
