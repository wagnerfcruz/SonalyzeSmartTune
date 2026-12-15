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
    double ImpulsePreMs = DisplayOptions.DefaultImpulsePreMs,
    double ImpulsePostMs = DisplayOptions.DefaultImpulsePostMs,
    int MaxImpulsePoints = DisplayCurveBuilder.MaxImpulsePoints)
{
    /// <summary>How far before the peak the impulse view starts, in ms (Req. 5.12).</summary>
    public const double DefaultImpulsePreMs = 20.0;

    /// <summary>How far after the peak the impulse view ends, in ms (Req. 5.12).</summary>
    public const double DefaultImpulsePostMs = 180.0;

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

        // The magnitude reader already smoothed its curve in a fractional-octave window on the log grid (Req. 5.9), so
        // the builder only lands it on its own copy of the grid: smoothing it again would narrow the curve twice. A band
        // the capture did not cover carries no reading on any frequency curve, so the coverage mask applies to all of
        // them (Req. 5.7).
        IReadOnlyList<CurveValue> magnitudeGrid = MaskUnmeasured(
            ResampleLogCurve(magnitude.Points),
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
        WrappedPoint? previous = null;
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
                (Math.Abs(value - before.Y) > WrapBreakDegrees ||
                 CutBucket(phase) != CutBucket(before.Unwrapped)))
            {
                wrapped.Add(new CurveValue((before.Value.X + point.X) * 0.5, null));
            }

            wrapped.Add(new CurveValue(point.X, value));
            previous = new WrappedPoint(wrapped[^1], phase);
        }

        return wrapped;
    }

    // The branch cut at 180° + 360k divides the unwrapped phase into half-open turns. Two neighbours in different turns
    // crossed the cut between them even when their wrapped values agree, as 10° and 370° do. A point exactly on a cut
    // belongs to the turn of arrival — the (−180°, 180°] convention WrapDegrees follows — so 0° → 180° is no crossing
    // while 180° → 181° is one.
    // The turn is read from the difference between the phase and its wrapped value, not from (phase − 180): right next
    // to the cut that subtraction rounds to the neighbouring turn in floating point, which put
    // BitIncrement(−180°) one turn back and invented a break above it. The difference is a whole number of turns and
    // stays exact, so the index is simply that number.
    private static double CutBucket(double unwrappedDegrees)
    {
        double wrapped = WrapDegrees(unwrappedDegrees);
        return Math.Round((unwrappedDegrees - wrapped) / 360.0);
    }

    // A wrapped point beside the unwrapped value it came from, so the next point can tell which turn it was in.
    private readonly record struct WrappedPoint(CurveValue Value, double Unwrapped)
    {
        public bool HasValue => Value.HasValue;

        public double Y => Value.Y ?? double.NaN;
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
    /// neighbour to the geometric mean with its upper one. Outside the finite input range, or at an explicitly invalid
    /// centre, the reading is null. Within range, multiple valid bins are averaged, an isolated exact bin keeps its
    /// value, and a cell of invalid bins stays null. A single off-centre bin or an empty cell needs two adjacent valid
    /// neighbours for log-frequency interpolation (Req. 5.7, 5.8).
    /// </summary>
    public IReadOnlyList<CurveValue> ResampleToGrid(IReadOnlyList<SignalPoint> linearBins) =>
        ResampleLogCurve(linearBins, power: false);

    // The same resampling for a curve of linear amplitudes: the cell's bins are averaged in power and only then
    // converted to decibels, which is what a mean of magnitudes means (Req. 5.11). Phase and group delay keep the plain
    // mean, since their readings are degrees and milliseconds, not amplitudes.
    private IReadOnlyList<CurveValue> ResampleAmplitudeToGrid(IReadOnlyList<SignalPoint> linearBins) =>
        ResampleLogCurve(linearBins, power: true);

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
                // CurveValue.HasValue, not the nullable's: a NaN sample carries no reading either (Req. 5.7).
                if (!samples[(int)i].HasValue)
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

            // The bins stay linear amplitudes: the cell aggregates them in power and only then reads decibels.
            double meanPower = power / pointSpectra.Count;
            Complex meanResponse = sum / pointSpectra.Count;
            rmsBins.Add(new SignalPoint(frequency, Math.Sqrt(meanPower)));
            vectorBins.Add(new SignalPoint(frequency, meanResponse.Magnitude));
        }

        IReadOnlyList<CurveValue> rms = ResampleAmplitudeToGrid(rmsBins);
        IReadOnlyList<CurveValue> vector = ResampleAmplitudeToGrid(vectorBins);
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

        List<SignalPoint> smoothed = DataHelper.SmoothLogGrid(points, smoothingOctaves);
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

    // <paramref name="power"/> selects the unit of the mean: decibels, read as they are, or linear amplitudes, averaged
    // in power. Bracketing is linear in log f either way, which is the same interpolation for both units.
    private IReadOnlyList<CurveValue> ResampleLogCurve(IReadOnlyList<SignalPoint> linearBins, bool power = false)
    {
        var points = new List<CurveValue>(grid.Count);
        int firstFinite = 0;
        while (firstFinite < linearBins.Count && !IsFiniteBin(linearBins[firstFinite]))
        {
            firstFinite++;
        }

        if (firstFinite == linearBins.Count)
        {
            foreach (double frequency in grid)
            {
                points.Add(new CurveValue(frequency, null));
            }

            return points;
        }

        int lastFinite = linearBins.Count - 1;
        while (lastFinite > firstFinite && !IsFiniteBin(linearBins[lastFinite]))
        {
            lastFinite--;
        }

        double minFrequency = linearBins[firstFinite].X;
        double maxFrequency = linearBins[lastFinite].X;
        double ratio = grid.Count > 1 ? grid[1] / grid[0] : 1.0;
        double root = Math.Sqrt(ratio);
        int searchFrom = 0;

        for (int band = 0; band < grid.Count; band++)
        {
            // Use the same rounding allowance as an exact bin when the grids were computed independently.
            double center = grid[band];
            double tolerance = center * BinFrequencyTolerance;
            if (center < minFrequency - tolerance || center > maxFrequency + tolerance)
            {
                points.Add(new CurveValue(center, null));
                continue;
            }

            double low = band == 0 ? grid[0] / root : Math.Sqrt(grid[band - 1] * grid[band]);
            double high = band == grid.Count - 1
                ? grid[^1] * root
                : Math.Sqrt(grid[band] * grid[band + 1]);

            // Bins are ascending, so the scan only moves forward.
            while (searchFrom < linearBins.Count && linearBins[searchFrom].X < low)
            {
                searchFrom++;
            }

            int first = searchFrom;
            int last = first;
            while (last < linearBins.Count && linearBins[last].X < high)
            {
                last++;
            }

            // 1. A bin sitting on the grid frequency that says "nothing measured" is a gap the capture declared: the
            // point is a null, and bridging across it would invent a reading.
            int exact = IndexAt(linearBins, first, last, grid[band]);
            if (exact >= 0 && !double.IsFinite(linearBins[exact].Y))
            {
                points.Add(new CurveValue(grid[band], null));
                continue;
            }

            double sum = 0.0;
            int valid = 0;
            for (int bin = first; bin < last; bin++)
            {
                if (double.IsFinite(linearBins[bin].Y))
                {
                    sum += power ? linearBins[bin].Y * linearBins[bin].Y : linearBins[bin].Y;
                    valid++;
                }
            }

            // 2. Two or more valid bins in the cell: their mean, the exact one included when it is finite. A mean of
            // amplitudes is taken in power, so two bins of 1 and 10 read 17.03 dB rather than 10 dB.
            if (valid >= 2)
            {
                double mean = sum / valid;
                points.Add(new CurveValue(
                    grid[band], power ? DataHelper.AmplitudeToDecibels(Math.Sqrt(mean)) : mean));
                continue;
            }

            // 3. A cell holding bins none of which is valid: the measurement marked this stretch as missing, so the
            // point is a null — a rejected reading is not a hole to bridge.
            if (valid == 0 && last > first)
            {
                points.Add(new CurveValue(grid[band], null));
                continue;
            }

            // 4. A single valid bin on the grid frequency reads as itself; a single one off the centre is bridged in
            // log f, like a cell no bin falls into. Nothing is extrapolated past the first or last valid bin.
            points.Add(exact >= 0
                ? new CurveValue(
                    grid[band],
                    power ? DataHelper.AmplitudeToDecibels(linearBins[exact].Y) : linearBins[exact].Y)
                : new CurveValue(
                    grid[band],
                    BracketedValue(linearBins, grid[band], power)));
        }

        return points;
    }

    private static bool IsFiniteBin(SignalPoint bin) => double.IsFinite(bin.X) && double.IsFinite(bin.Y);

    private const double BinFrequencyTolerance = 1e-9;

    // The bin on <paramref name="frequency"/> inside [first, last), or -1. The input may hold one bin per grid frequency
    // exactly, as the spectrum reader hands it, so the comparison forgives IEEE-754 rounding and nothing more.
    private static int IndexAt(IReadOnlyList<SignalPoint> bins, int first, int last, double frequency)
    {
        for (int bin = first; bin < last; bin++)
        {
            if (Math.Abs(bins[bin].X - frequency) <= frequency * BinFrequencyTolerance)
            {
                return bin;
            }
        }

        return -1;
    }

    // Linear in log f between the two valid bins that bracket <paramref name="frequency"/> and touch each other in the
    // input. A null when either side is missing (no extrapolation past the first or last valid bin) or when an invalid
    // bin sits between them.
    private static double? BracketedValue(IReadOnlyList<SignalPoint> bins, double frequency, bool power = false)
    {
        int above = FirstFiniteAtOrAbove(bins, frequency);
        int below = LastFiniteBelow(bins, frequency);
        if (below < 0 || above >= bins.Count || above != below + 1)
        {
            return null;
        }

        double lowFrequency = bins[below].X;
        double highFrequency = bins[above].X;
        if (!(highFrequency > lowFrequency))
        {
            return power ? DataHelper.AmplitudeToDecibels(bins[above].Y) : bins[above].Y;
        }

        // An amplitude is bridged in power, so the result is the same curve a mean of amplitudes would give.
        double low = power ? bins[below].Y * bins[below].Y : bins[below].Y;
        double high = power ? bins[above].Y * bins[above].Y : bins[above].Y;
        double fraction = Math.Log(frequency / lowFrequency) / Math.Log(highFrequency / lowFrequency);
        double value = low + fraction * (high - low);
        return power ? DataHelper.AmplitudeToDecibels(Math.Sqrt(value)) : value;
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

        // The peak index comes from the file: it is checked before it is used, never trusted to be inside the record.
        int peakIndex = measurement.PeakIndex;
        if (peakIndex < 0 || peakIndex >= ir.Length)
        {
            return (Array.Empty<CurveValue>(), 0.0, 0.0);
        }

        double peakValue = ir[peakIndex].Magnitude;
        int peakLag = (int)DspMath.ToSignedLag(peakIndex, ir.Length);
        double peakMs = peakLag * 1000.0 / sampleRate;

        // The window is read from the circular record: the pre-roll reaches back into its tail, where the samples before
        // t = 0 live.
        (int startLag, int endLag) = CircularWindow(
            ir.Length,
            peakLag,
            sampleRate,
            options.ImpulsePreMs,
            options.ImpulsePostMs);

        // The curve is drawn as a percentage of the window's own absolute peak, so no sample can leave ±100 %; the
        // declared peak keeps its own value in the metadata, which is what the reader of the capture reports.
        double windowPeak = 0.0;
        for (int lag = startLag; lag < endLag; lag++)
        {
            double magnitude = Math.Abs(ir[DspMath.WrapIndex(lag, ir.Length)].Real);
            if (magnitude > windowPeak)
            {
                windowPeak = magnitude;
            }
        }

        double scale = windowPeak > 0.0 ? 100.0 / windowPeak : 0.0;

        var samples = new List<CurveValue>(Math.Max(0, endLag - startLag));
        for (int lag = startLag; lag < endLag; lag++)
        {
            samples.Add(new CurveValue(lag * 1000.0 / sampleRate, ir[DspMath.WrapIndex(lag, ir.Length)].Real * scale));
        }

        return (DecimateMinMax(samples, options.MaxImpulsePoints), peakValue, peakMs);
    }

    /// <summary>
    /// The lags of the display window of <paramref name="peakLag"/> in a circular record of <paramref name="length"/>
    /// samples. The requested pre-roll and tail are kept whole whenever they fit in the record, so the published lags
    /// stay continuous around the arrival even when the peak sits near the record's half turn — the caller reads each
    /// one through <see cref="DspMath.WrapIndex"/>. A longer request keeps one whole record inside the requested window,
    /// including the peak. The end is exclusive, so even a sub-sample tail includes the peak sample.
    /// </summary>
    /// <returns>The first lag, inclusive, and the lag just past the last one.</returns>
    public static (int StartLag, int EndLag) CircularWindow(
        int length,
        int peakLag,
        int sampleRate,
        double preMs,
        double postMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);

        // The exclusive end must pass the peak. A full record can therefore contain at most length - 1 pre-roll samples.
        int preSamples = Math.Clamp(int.CreateSaturating(Math.Round(sampleRate * preMs / 1000.0)), 0, length - 1);
        int postSamples = Math.Clamp(int.CreateSaturating(Math.Round(sampleRate * postMs / 1000.0)), 1, length);

        long requestedStart = (long)peakLag - preSamples;
        long requestedEnd = (long)peakLag + postSamples;
        long count = Math.Min(length, requestedEnd - requestedStart);

        // Every start in this interval fits all count samples inside the request. Prefer the usual signed time axis
        // when there is a choice. If the request fits as-is, both limits are its start.
        long signedStart = -(length - 1L) / 2;
        long start = Math.Clamp(signedStart, requestedStart, requestedEnd - count);
        return (checked((int)start), checked((int)(start + count)));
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
