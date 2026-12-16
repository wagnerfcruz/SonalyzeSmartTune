using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tuning.Fingerprint;

/// <summary>One rotation capture to fit: the measured rotation with its baseline already divided out, and the angle and
/// crossover it was dialled at (Req. 12.3).</summary>
/// <param name="Relative">The rotation's own response: the capture divided by the baseline with the same filter and no
/// rotation.</param>
/// <param name="Degrees">The angle dialled on the DSP.</param>
/// <param name="ReferenceHz">The crossover the angle was dialled at.</param>
/// <param name="FirstHz">Where the phase error is read from, in Hz.</param>
/// <param name="LastHz">Where the phase error is read up to, in Hz.</param>
public sealed record RotationMeasurement(
    ElectricalResponse Relative,
    double Degrees,
    double ReferenceHz,
    double FirstHz,
    double LastHz);

/// <summary>One model a fit compared, with its error and the chain it stands for.</summary>
/// <param name="Label">The model in Portuguese, e.g. "Linkwitz-Riley de 24 dB/oct em 998 Hz".</param>
/// <param name="Error">The model's error over the band.</param>
/// <param name="Score">The number the models were ranked by; lower is better.</param>
public sealed record FitHypothesis(string Label, FitError Error, double Score);

/// <summary>The outcome of fitting one filter (Req. 12.2, 12.5).</summary>
/// <param name="Best">The filter that best explains the capture: family, slope and fitted frequency.</param>
/// <param name="Nominal">The filter that was dialled.</param>
/// <param name="Edge">The edge that was dialled.</param>
/// <param name="GainDb">The gain the fit removed; the converters' own level difference when the model is right.</param>
/// <param name="ResidualDelayMs">The residual delay the fit removed, within ±1 sample of the rate.</param>
/// <param name="Error">The best model's error over the band where it is above −30 dB.</param>
/// <param name="Verified">The error is within 0.5 dB RMS and 5° RMS, so the fit verifies the fact (Req. 12.5).</param>
/// <param name="FrequencyRatio">The fitted corner over the nominal one; 1.0 when the device runs the dialled corner.</param>
/// <param name="Hypotheses">The models that were compared, best first.</param>
public sealed record FilterFitResult(
    FilterSetting Best,
    FilterSetting Nominal,
    FingerprintFilterEdge Edge,
    double GainDb,
    double ResidualDelayMs,
    FitError Error,
    bool Verified,
    double FrequencyRatio,
    IReadOnlyList<FitHypothesis> Hypotheses)
{
    /// <summary>The best model as the user reads it.</summary>
    public string Label => ElectricalFingerprintFitter.LabelOf(Best, Edge);
}

/// <summary>The outcome of fitting the rotation law (Req. 12.3, 12.5).</summary>
/// <param name="BestLaw">The law that best explains every rotation capture.</param>
/// <param name="Error">Its phase error over every capture's band.</param>
/// <param name="Verified">The error is within the limits, so the law fact is verified.</param>
/// <param name="Hypotheses">The laws that were compared, best first.</param>
public sealed record RotationFitResult(
    IPhaseRotationLaw BestLaw,
    FitError Error,
    bool Verified,
    IReadOnlyList<FitHypothesis> Hypotheses);

/// <summary>The outcome of fitting a dialled all-pass (Req. 12.4, 12.5).</summary>
/// <param name="Law">The all-pass control the fit found: order, Q and corner scale.</param>
/// <param name="Error">Its phase error over the band.</param>
/// <param name="Verified">The error is within the limits, so the all-pass fact is verified.</param>
/// <param name="Hypotheses">The models that were compared, best first.</param>
public sealed record AllPassFitResult(
    AllPassLawFact Law,
    FitError Error,
    bool Verified,
    IReadOnlyList<FitHypothesis> Hypotheses);

/// <summary>
/// Fits the electrical captures of the DSP's own output to models (Req. 12.2–12.6): which filter family, slope and
/// frequency the unit really realizes, which rotation law turns an angle into a filter, and which all-pass its control
/// dials. Errors are read over the band where the response is above −30 dB, in dB RMS and maximum and in degrees RMS and
/// maximum; a fit within 0.5 dB RMS and 5° RMS verifies the fact, and one beyond it leaves the fact as it was and only
/// reports the best hypothesis (Req. 12.6).
/// </summary>
/// <remarks>
/// Every model is evaluated on the same frequency grid as the measurement, so no interpolation stands between the fit and
/// the record. A filter's gain and residual delay are fitted in closed form for each candidate family, slope and corner —
/// the level offset as a mean, the delay as the weighted least squares of the unwrapped phase slope — so only the corner
/// is searched, by a golden section on its logarithm. The residual delay is limited to ±1 sample, the most a capture's
/// own t = 0 can be off by.
/// </remarks>
public static class ElectricalFingerprintFitter
{
    /// <summary>The largest magnitude RMS error a fit may have and still verify the fact (Req. 12.5).</summary>
    public const double MagnitudeRmsLimitDb = 0.5;

    /// <summary>The largest phase RMS error a fit may have and still verify the fact (Req. 12.5).</summary>
    public const double PhaseRmsLimitDeg = 5.0;

    /// <summary>A bin counts while the model is within this many dB of its own peak (Req. 12.2).</summary>
    public const double UsableMagnitudeDb = -30.0;

    /// <summary>Where the model counts as flat, for the converter correction: within a decibel of its peak.</summary>
    public const double CorrectionFloorDb = -1.0;

    /// <summary>The corner search runs over this factor of the nominal frequency, either side.</summary>
    public const double CornerSearchLow = 0.8;
    public const double CornerSearchHigh = 1.25;

    /// <summary>Q searched for a rotation law whose Q is not known; covers the Helix law's Q = 1 with room either side.</summary>
    public const double MinimumLawQ = 0.3;
    public const double MaximumLawQ = 4.0;

    /// <summary>How the magnitude and phase errors weigh against each other when models are ranked. One half a decibel
    /// and five degrees are the approval limits, so scaling the phase by 10 makes the two limits weigh the same.</summary>
    private const double PhaseWeight = 1.0 / 10.0;

    private const int GoldenIterations = 40;
    private const int RotationGridPoints = 48;

    /// <summary>True when <paramref name="error"/> is within the approval limits (Req. 12.5).</summary>
    /// <remarks>
    /// The limits are only meaningful on a real measurement: a fit that produced no finite error, or a negative RMS — which
    /// a square root of a negative sum or a NaN can hand up — is not "within half a decibel", it is a fit that failed. Both
    /// are refused here, before the limits are compared, so a broken fit can never approve a fact.
    /// </remarks>
    public static bool IsApproved(FitError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (!double.IsFinite(error.MagnitudeRmsDb) || !double.IsFinite(error.PhaseRmsDeg))
        {
            return false;
        }

        if (error.MagnitudeRmsDb < 0.0 || error.PhaseRmsDeg < 0.0)
        {
            return false;
        }

        return error.MagnitudeRmsDb <= MagnitudeRmsLimitDb && error.PhaseRmsDeg <= PhaseRmsLimitDeg;
    }

    /// <summary>
    /// Fits a filter capture (Req. 12.2): every family and slope of <paramref name="grid"/> is tried, each with its corner
    /// searched around <paramref name="nominal"/>'s, and the model with the smallest error wins. The winner's family and
    /// slope are the device's; the corner is the fitted one, quantized to nothing — it is a measurement of the unit, not a
    /// setting to dial.
    /// </summary>
    /// <param name="relative">The capture divided by its bypass capture.</param>
    /// <param name="grid">The families and slopes the device offers.</param>
    /// <param name="nominal">The filter that was dialled, whose corner centres the search.</param>
    /// <param name="edge">Whether the dialled edge is the high-pass or the low-pass.</param>
    /// <param name="processorSampleRateHz">The rate the device's filters run at.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The capture carries no usable bin, with the reason in Portuguese.</exception>
    public static FilterFitResult FitFilter(
        ElectricalResponse relative,
        IReadOnlyList<FilterFamilySlopes> grid,
        FilterSetting nominal,
        FingerprintFilterEdge edge,
        int processorSampleRateHz)
    {
        ArgumentNullException.ThrowIfNull(relative);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(nominal);
        if (grid.Count == 0)
        {
            throw new ArgumentException("A grade de filtros do perfil está vazia.", nameof(grid));
        }
        if (!(nominal.FrequencyHz > 0.0))
        {
            throw new ArgumentException("A frequência nominal do filtro precisa ser positiva.", nameof(nominal));
        }

        double nyquist = processorSampleRateHz / 2.0;
        double bandLow = Math.Max(relative.FrequenciesHz[0], nominal.FrequencyHz / 16.0);
        double bandHigh = Math.Min(relative.FrequenciesHz[relative.Count - 1], Math.Min(nominal.FrequencyHz * 16.0, nyquist * 0.95));
        if (!(bandHigh > bandLow))
        {
            throw new ArgumentException(
                "A captura elétrica não cobre a banda do filtro que se quer verificar.", nameof(relative));
        }

        var measured = new MeasuredBins(relative, bandLow, bandHigh, processorSampleRateHz);
        if (measured.Count == 0)
        {
            throw new ArgumentException(
                "A captura elétrica não cobre a banda do filtro que se quer verificar.", nameof(relative));
        }

        var hypotheses = new List<(FilterSetting Filter, double GainDb, double DelayMs, FitError Error, double Score)>();
        foreach (FilterFamilySlopes entry in grid)
        {
            foreach (int slope in entry.Slopes)
            {
                var seed = new FilterSetting(entry.Family, slope, nominal.FrequencyHz);
                var searched = SearchCorner(measured, seed, edge, nominal.FrequencyHz, processorSampleRateHz);
                if (searched is { } fit)
                {
                    hypotheses.Add(fit);
                }
            }
        }

        if (hypotheses.Count == 0)
        {
            throw new ArgumentException(
                "Nenhuma família da grade do perfil explicou a captura elétrica dentro da banda lida.", nameof(grid));
        }

        // Deterministic order: the score, then the magnitude error, then the family and slope as the device lists them.
        hypotheses.Sort((left, right) =>
        {
            int byScore = left.Score.CompareTo(right.Score);
            if (byScore != 0)
            {
                return byScore;
            }
            int byMagnitude = left.Error.MagnitudeRmsDb.CompareTo(right.Error.MagnitudeRmsDb);
            if (byMagnitude != 0)
            {
                return byMagnitude;
            }
            int byFamily = left.Filter.Family.CompareTo(right.Filter.Family);
            return byFamily != 0 ? byFamily : left.Filter.SlopeDbPerOctave.CompareTo(right.Filter.SlopeDbPerOctave);
        });

        var best = hypotheses[0];
        var labels = new List<FitHypothesis>(hypotheses.Count);
        foreach (var hypothesis in hypotheses)
        {
            labels.Add(new FitHypothesis(LabelOf(hypothesis.Filter, edge), hypothesis.Error, hypothesis.Score));
        }

        return new FilterFitResult(
            Best: best.Filter,
            Nominal: nominal,
            Edge: edge,
            GainDb: best.GainDb,
            ResidualDelayMs: best.DelayMs,
            Error: best.Error,
            Verified: IsApproved(best.Error),
            FrequencyRatio: best.Filter.FrequencyHz / nominal.FrequencyHz,
            Hypotheses: Array.AsReadOnly(labels.ToArray()));
    }

    /// <summary>
    /// Fits the rotation law (Req. 12.3): a second-order all-pass at the reference with a free Q (the Helix law's family,
    /// Q = 1 included), a first-order one, an all-pass at a fixed frequency with a free corner, and a constant angle. Each
    /// is scored by its phase error over every capture's band, and the best one wins.
    /// </summary>
    /// <param name="measurements">Every rotation capture, each with its baseline already divided out.</param>
    /// <param name="processorSampleRateHz">The rate the device's filters run at.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">No capture carries a usable bin, with the reason in Portuguese.</exception>
    public static RotationFitResult FitRotation(
        IReadOnlyList<RotationMeasurement> measurements, int processorSampleRateHz)
    {
        ArgumentNullException.ThrowIfNull(measurements);
        if (measurements.Count == 0)
        {
            throw new ArgumentException("Informe ao menos uma captura de rotação para ajustar a lei.", nameof(measurements));
        }

        var bins = new List<MeasuredBins>(measurements.Count);
        foreach (RotationMeasurement measurement in measurements)
        {
            ArgumentNullException.ThrowIfNull(measurement);
            bins.Add(new MeasuredBins(
                measurement.Relative, measurement.FirstHz, measurement.LastHz, processorSampleRateHz));
        }

        var hypotheses = new List<(IPhaseRotationLaw Law, string Label, FitError Error, double Score)>();

        // Second order at the reference, Q free: the Helix law and the units like it live here.
        double bestQ = SearchUniform(minimum: MinimumLawQ, maximum: MaximumLawQ, iterations: GoldenIterations,
            score: q => RotationScore(new AllPassAtReferenceLaw(2, q), bins, measurements));
        hypotheses.Add(Describe(new AllPassAtReferenceLaw(2, Round6(bestQ)), bins, measurements));

        // The first order, which no Q changes.
        hypotheses.Add(Describe(new AllPassAtReferenceLaw(1, 1.0), bins, measurements));

        // A fixed device frequency with a free corner: order 2 over a Q and a corner, and order 1 over its own corner.
        // The two orders have different shapes, so each needs its own corner: reusing the second order's would report a
        // first-order unit as unmatched even when it is right.
        (double bestFixedQ, double bestFixedHz) = SearchFixedReference(bins, measurements, order: 2);
        hypotheses.Add(Describe(new FixedReferenceLaw(2, Round6(bestFixedQ), bestFixedHz), bins, measurements));
        double bestFixedHzFirst = SearchFixedReferenceHz(bins, measurements, order: 1, q: 1.0);
        hypotheses.Add(Describe(new FixedReferenceLaw(1, 1.0, bestFixedHzFirst), bins, measurements));

        // A constant angle, which no all-pass realizes.
        hypotheses.Add(Describe(ConstantLaw.Instance, bins, measurements));

        hypotheses.Sort((left, right) =>
        {
            int byScore = left.Score.CompareTo(right.Score);
            if (byScore != 0)
            {
                return byScore;
            }

            // Of two laws that fit equally well, the simpler one wins: constant before fixed before at-reference, and
            // the first order before the second.
            return Complexity(left.Law).CompareTo(Complexity(right.Law));
        });

        var best = hypotheses[0];
        var labels = new List<FitHypothesis>(hypotheses.Count);
        foreach (var hypothesis in hypotheses)
        {
            labels.Add(new FitHypothesis(hypothesis.Label, hypothesis.Error, hypothesis.Score));
        }

        return new RotationFitResult(
            BestLaw: best.Law,
            Error: best.Error,
            Verified: IsApproved(best.Error),
            Hypotheses: Array.AsReadOnly(labels.ToArray()));
    }

    /// <summary>
    /// Fits a dialled all-pass (Req. 12.4): its order and effective Q, with its corner free around the nominal one, and the
    /// scale between the corner it really runs at and the one dialled. The best model is reported as the all-pass law the
    /// device's control follows.
    /// </summary>
    /// <param name="relative">The all-pass capture divided by its bypass capture.</param>
    /// <param name="nominalHz">The corner dialled on the DSP.</param>
    /// <param name="processorSampleRateHz">The rate the device's filters run at.</param>
    /// <exception cref="ArgumentNullException"><paramref name="relative"/> is null.</exception>
    /// <exception cref="ArgumentException">The nominal frequency or the capture is unusable, with the reason in
    /// Portuguese.</exception>
    public static AllPassFitResult FitAllPass(
        ElectricalResponse relative, double nominalHz, int processorSampleRateHz)
    {
        ArgumentNullException.ThrowIfNull(relative);
        if (!(double.IsFinite(nominalHz) && nominalHz > 0.0))
        {
            throw new ArgumentException("A frequência nominal do all-pass precisa ser positiva.", nameof(nominalHz));
        }

        var bins = new MeasuredBins(
            relative,
            Math.Max(relative.FrequenciesHz[0], nominalHz / 16.0),
            Math.Min(relative.FrequenciesHz[relative.Count - 1], nominalHz * 16.0),
            processorSampleRateHz);
        if (bins.Count == 0)
        {
            throw new ArgumentException(
                "A captura elétrica não cobre a banda do all-pass que se quer verificar.", nameof(relative));
        }

        var hypotheses = new List<(int Order, double Q, double Corner, FitError Error, double Score)>();

        // The second order with a free Q and a free corner: a two-dimensional search, Q outside and the corner inside.
        (double bestQ, double bestCorner2) = SearchAllPass(bins, nominalHz, order: 2);
        hypotheses.Add(Evaluate(bins, nominalHz, order: 2, bestQ, bestCorner2));

        // The first order has no Q: only the corner moves.
        double bestCorner1 = SearchCornerForAllPass(bins, nominalHz, order: 1, q: 1.0,
            nominalHz * CornerSearchLow, nominalHz * CornerSearchHigh);
        hypotheses.Add(Evaluate(bins, nominalHz, order: 1, q: 1.0, bestCorner1));

        hypotheses.Sort((left, right) =>
        {
            int byScore = left.Score.CompareTo(right.Score);
            if (byScore != 0)
            {
                return byScore;
            }
            return left.Order.CompareTo(right.Order);
        });

        var best = hypotheses[0];
        var labels = new List<FitHypothesis>(hypotheses.Count);
        foreach (var hypothesis in hypotheses)
        {
            labels.Add(new FitHypothesis(
                hypothesis.Order == 1
                    ? $"All-pass de 1ª ordem em {Hz(hypothesis.Corner)} Hz"
                    : $"All-pass de 2ª ordem em {Hz(hypothesis.Corner)} Hz, Q {Number(hypothesis.Q)}",
                hypothesis.Error,
                hypothesis.Score));
        }

        double scale = best.Corner / nominalHz;
        return new AllPassFitResult(
            Law: new AllPassLawFact(best.Order, Round6(best.Q), Round6(scale)),
            Error: best.Error,
            Verified: IsApproved(best.Error),
            Hypotheses: Array.AsReadOnly(labels.ToArray()));
    }

    /// <summary>The error of <paramref name="model"/> against <paramref name="measured"/> over the whole grid, counting the
    /// bins where the model is within <see cref="UsableMagnitudeDb"/> of its own peak.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static FitError Compare(ElectricalResponse measured, Func<double, Complex> model, int sampleRateHz = 0)
    {
        ArgumentNullException.ThrowIfNull(measured);
        ArgumentNullException.ThrowIfNull(model);
        if (measured.Count == 0)
        {
            return new FitError(double.NaN, double.NaN, double.NaN, double.NaN);
        }

        var bins = new MeasuredBins(
            measured,
            measured.FrequenciesHz[0],
            measured.FrequenciesHz[measured.Count - 1],
            sampleRateHz);

        int count = bins.Count;
        var values = new Complex[count];
        var magnitudes = new double[count];
        double peak = 0.0;
        for (int i = 0; i < count; i++)
        {
            Complex value = model(bins.Frequencies[i]);
            values[i] = value;
            double magnitude = value.Magnitude;
            magnitudes[i] = magnitude;
            if (double.IsFinite(magnitude) && magnitude > peak)
            {
                peak = magnitude;
            }
        }

        return ErrorOf(bins, values, magnitudes, peak);
    }

    /// <summary>The filter as the user reads it, e.g. "Passa-altas Linkwitz-Riley de 24 dB/oct em 1000 Hz".</summary>
    public static string LabelOf(FilterSetting filter, FingerprintFilterEdge edge)
    {
        ArgumentNullException.ThrowIfNull(filter);
        string edgeName = edge == FingerprintFilterEdge.HighPass ? "Passa-altas" : "Passa-baixas";
        return $"{edgeName} {Family(filter.Family)} de {filter.SlopeDbPerOctave} dB/oct em {Hz(filter.FrequencyHz)} Hz";
    }

    private static (FilterSetting Filter, double GainDb, double DelayMs, FitError Error, double Score)? SearchCorner(
        MeasuredBins measured,
        FilterSetting seed,
        FingerprintFilterEdge edge,
        double nominalHz,
        int processorSampleRateHz)
    {
        double low = nominalHz * CornerSearchLow;
        double high = nominalHz * CornerSearchHigh;

        // The golden section runs on the logarithm of the corner: the filter's shape scales with the ratio, so the search
        // is uniform in octaves, where the magnitude and phase curves are smooth. The objective takes the log and turns it
        // back into hertz — passing the log along as a frequency would search corners of a few hertz.
        var search = new CornerSearch(_ => 0.0);
        double bestLogCorner = search.GoldenSection(
            Math.Log(low), Math.Log(high), GoldenIterations, out _, evaluate: logCorner =>
                ScoreOf(measured, seed, edge, Math.Exp(logCorner), processorSampleRateHz));
        FilterCandidate best = EvaluateAt(measured, seed, edge, Math.Exp(bestLogCorner), processorSampleRateHz);

        // The golden section assumes one valley; a filter with a resonance can offer two, so the bracketing points are
        // checked too and the best of the three is kept.
        foreach (double corner in new[] { low, high })
        {
            FilterCandidate candidate = EvaluateAt(measured, seed, edge, corner, processorSampleRateHz);
            if (candidate.Score < best.Score)
            {
                best = candidate;
            }
        }

        if (best.Score is double.NaN || !double.IsFinite(best.Score))
        {
            return null;
        }

        return (best.Filter, best.GainDb, best.DelayMs, best.Error, best.Score);
    }

    private static double ScoreOf(
        MeasuredBins measured, FilterSetting seed, FingerprintFilterEdge edge, double corner, int processorSampleRateHz) =>
        EvaluateAt(measured, seed, edge, corner, processorSampleRateHz).Score;

    private static FilterCandidate EvaluateAt(
        MeasuredBins measured, FilterSetting seed, FingerprintFilterEdge edge, double corner, int processorSampleRateHz)
    {
        int count = measured.Count;
        var values = new Complex[count];
        var magnitudes = new double[count];
        double peak = 0.0;

        // The cascade's sections are built ONCE for this corner and evaluated bin by bin into a reused buffer: building
        // them inside the bin loop would allocate a list and recompute every section's trigonometric coefficients for
        // each of hundreds of frequencies, at each of a golden section's forty steps, for each family and slope.
        IReadOnlyList<BiquadCoefficients> sections = CrossoverFilter.BuildSections(
            new CrossoverEdge(seed.Family, corner, seed.SlopeDbPerOctave),
            edge == FingerprintFilterEdge.HighPass,
            processorSampleRateHz);

        for (int i = 0; i < count; i++)
        {
            double hz = measured.Frequencies[i];
            Complex value = Complex.One;
            for (int section = 0; section < sections.Count; section++)
            {
                value *= BiquadResponse.Evaluate(sections[section], hz, processorSampleRateHz);
            }

            values[i] = value;
            double magnitude = value.Magnitude;
            magnitudes[i] = magnitude;
            if (double.IsFinite(magnitude) && magnitude > peak)
            {
                peak = magnitude;
            }
        }

        // The one level and one delay the converter chain leaves in the ratio, fitted at this corner and removed before
        // the error is read.
        (double gainDb, double delayMs) = FitGainAndDelay(measured, values, magnitudes, peak);
        FitError error = ErrorOf(measured, values, magnitudes, peak, gainDb, delayMs);

        var filter = new FilterSetting(seed.Family, seed.SlopeDbPerOctave, Round6(corner));
        bool usable = double.IsFinite(error.MagnitudeRmsDb) && double.IsFinite(error.PhaseRmsDeg);
        return new FilterCandidate(
            filter, gainDb, delayMs, error, usable ? Score(error) : double.PositiveInfinity);
    }

    /// <summary>
    /// The level and residual delay that best bring <paramref name="values"/> onto <paramref name="measured"/>, over the
    /// bins where the model is within <see cref="UsableMagnitudeDb"/> of its peak.
    /// </summary>
    /// <remarks>
    /// The delay is found without unwrapping any phase: for a delay d the best complex scale is the weighted mean of the
    /// per-bin ratios r = H_medido/H_modelo turned back by e^(+jωd), so the delay that minimizes the residual is the one
    /// maximizing |Σ w·r·e^(+jωd)|. A coarse grid over ±1 sample brackets that maximum and a golden section refines it.
    /// Wrapping each bin's phase difference on its own would fold the lag into the wrong cycle near Nyquist and read a
    /// quarter sample of delay where there is none; this cannot.
    /// </remarks>
    private static (double GainDb, double DelayMs) FitGainAndDelay(
        MeasuredBins measured, Complex[] values, double[] magnitudes, double peak)
    {
        // The correction is read only where the model is flat — its own passband, within a decibel of the peak before
        // it starts rolling off. Every family and slope is flat there, and a corner that is a little high or low moves
        // that plateau's edge without changing what the correction is: the converters'. Fitting it over the whole band
        // instead lets a wrong corner borrow a gain and a delay from its own skirt, which is exactly the direction in
        // which the search then drifts.
        double floor = peak * Math.Pow(10.0, CorrectionFloorDb / 20.0);
        var ratios = new Complex[measured.Count];
        var weights = new double[measured.Count];
        var omegas = new double[measured.Count];
        var valid = new bool[measured.Count];
        int bins = 0;
        for (int i = 0; i < measured.Count; i++)
        {
            valid[i] = false;
            if (!(magnitudes[i] >= floor) || !(magnitudes[i] > 0.0) || !double.IsFinite(magnitudes[i]))
            {
                continue;
            }

            Complex sample = measured.Values[i];
            double measuredMagnitude = sample.Magnitude;
            if (!double.IsFinite(measuredMagnitude) || !(measuredMagnitude > 0.0))
            {
                continue;
            }

            ratios[i] = sample / values[i];
            // The model's own magnitude is the weight: a bin in the stopband carries no phase worth trusting.
            weights[i] = magnitudes[i];
            // Radians per second: the delay is in seconds, so the exponent is 2πfτ and nothing else.
            omegas[i] = Math.Tau * measured.Frequencies[i];
            valid[i] = true;
            bins++;
        }

        if (bins == 0)
        {
            return (0.0, 0.0);
        }

        double SampleMagnitude(double delaySeconds)
        {
            Complex sum = Complex.Zero;
            double weightSum = 0.0;
            for (int i = 0; i < ratios.Length; i++)
            {
                if (!valid[i])
                {
                    continue;
                }

                sum += weights[i] * ratios[i] * Complex.FromPolarCoordinates(1.0, omegas[i] * delaySeconds);
                weightSum += weights[i];
            }

            return weightSum > 0.0 ? sum.Magnitude / weightSum : 0.0;
        }

        // Coarse grid over ±1 sample, then a golden section on the logarithm-free interval around the best point.
        double limit = 1.0 / measured.SampleRateHz;
        const int grid = 129;
        double bestDelay = 0.0;
        double bestMagnitude = -1.0;
        double step = 2.0 * limit / (grid - 1);
        for (int i = 0; i < grid; i++)
        {
            double delay = -limit + i * step;
            double magnitude = SampleMagnitude(delay);
            if (magnitude > bestMagnitude)
            {
                bestMagnitude = magnitude;
                bestDelay = delay;
            }
        }

        double low = Math.Max(-limit, bestDelay - step);
        double high = Math.Min(limit, bestDelay + step);
        var search = new CornerSearch(_ => 0.0);
        double refined = search.GoldenSection(low, high, 40, out _, evaluate: delay => -SampleMagnitude(delay));
        if (SampleMagnitude(refined) >= bestMagnitude)
        {
            bestDelay = refined;
            bestMagnitude = SampleMagnitude(refined);
        }

        // The level is the magnitude of the same weighted mean at the fitted delay: a real scale, so a polarity inversion
        // stays in the phase error instead of being absorbed by the fit.
        Complex scale = Complex.Zero;
        double totalWeight = 0.0;
        for (int i = 0; i < ratios.Length; i++)
        {
            if (!valid[i])
            {
                continue;
            }

            scale += weights[i] * ratios[i] * Complex.FromPolarCoordinates(1.0, omegas[i] * bestDelay);
            totalWeight += weights[i];
        }

        double gain = totalWeight > 0.0 ? scale.Magnitude / totalWeight : 1.0;
        double gainDb = gain > 0.0 ? 20.0 * Math.Log10(gain) : 0.0;
        return (double.IsFinite(gainDb) ? gainDb : 0.0, bestDelay * 1000.0);
    }

    private static FitError ErrorOf(
        MeasuredBins measured, Complex[] values, double[] magnitudes, double peak, double gainDb = 0.0, double delayMs = 0.0)
    {
        double floor = peak * Math.Pow(10.0, UsableMagnitudeDb / 20.0);
        double gain = Math.Pow(10.0, gainDb / 20.0);
        double delaySeconds = delayMs / 1000.0;

        double magnitudeSquares = 0.0;
        double magnitudeWorst = 0.0;
        double phaseSquares = 0.0;
        double phaseWorst = 0.0;
        int bins = 0;

        for (int i = 0; i < measured.Count; i++)
        {
            if (!(magnitudes[i] >= floor) || !double.IsFinite(magnitudes[i]))
            {
                continue;
            }

            Complex sample = measured.Values[i];
            double measuredMagnitude = sample.Magnitude;
            if (!double.IsFinite(measuredMagnitude) || !(measuredMagnitude > 0.0))
            {
                continue;
            }

            double magnitudeErrorDb = 20.0 * Math.Log10(measuredMagnitude / (magnitudes[i] * gain));

            double modelPhase = values[i].Phase - Math.Tau * measured.Frequencies[i] * delaySeconds;
            double difference = measured.Phases[i] - modelPhase;
            while (difference > Math.PI)
            {
                difference -= Math.Tau;
            }
            while (difference <= -Math.PI)
            {
                difference += Math.Tau;
            }

            double phaseErrorDeg = difference * 180.0 / Math.PI;
            magnitudeSquares += magnitudeErrorDb * magnitudeErrorDb;
            magnitudeWorst = Math.Max(magnitudeWorst, Math.Abs(magnitudeErrorDb));
            phaseSquares += phaseErrorDeg * phaseErrorDeg;
            phaseWorst = Math.Max(phaseWorst, Math.Abs(phaseErrorDeg));
            bins++;
        }

        if (bins == 0)
        {
            return new FitError(double.NaN, double.NaN, double.NaN, double.NaN);
        }

        return new FitError(
            Math.Sqrt(magnitudeSquares / bins),
            magnitudeWorst,
            Math.Sqrt(phaseSquares / bins),
            phaseWorst);
    }

    private static double Score(FitError error) =>
        Math.Sqrt(
            error.MagnitudeRmsDb * error.MagnitudeRmsDb +
            PhaseWeight * PhaseWeight * error.PhaseRmsDeg * error.PhaseRmsDeg);


    private static double WrapRadians(double radians)
    {
        while (radians > Math.PI)
        {
            radians -= Math.Tau;
        }
        while (radians <= -Math.PI)
        {
            radians += Math.Tau;
        }

        return radians;
    }

    /// <summary>
    /// The number the laws are ranked by while searching: the same measured error <see cref="Describe"/> reports, so the
    /// winner of the search is the model the report shows (Req. 12.3).
    /// </summary>
    private static double RotationScore(
        IPhaseRotationLaw law, List<MeasuredBins> bins, IReadOnlyList<RotationMeasurement> measurements)
    {
        FitError error = RotationError(law, bins, measurements);
        return double.IsFinite(error.PhaseRmsDeg) && double.IsFinite(error.MagnitudeRmsDb)
            ? Score(error)
            : double.PositiveInfinity;
    }

    private static (IPhaseRotationLaw Law, string Label, FitError Error, double Score) Describe(
        IPhaseRotationLaw law, List<MeasuredBins> bins, IReadOnlyList<RotationMeasurement> measurements)
    {
        FitError error = RotationError(law, bins, measurements);
        double score = double.IsFinite(error.PhaseRmsDeg) && double.IsFinite(error.MagnitudeRmsDb)
            ? Score(error)
            : double.PositiveInfinity;
        return (law, LawLabel(law), error, score);
    }

    /// <summary>
    /// The error of <paramref name="law"/> over every rotation capture: the phase against the model and the magnitude
    /// against the unit magnitude every rotation must keep. The magnitude is measured, not assumed zero — a response with
    /// the right phase and a ripple of several dB must not be approved (Req. 12.3, 12.5).
    /// </summary>
    private static FitError RotationError(
        IPhaseRotationLaw law, List<MeasuredBins> bins, IReadOnlyList<RotationMeasurement> measurements)
    {
        ArgumentNullException.ThrowIfNull(law);

        double phaseSquares = 0.0;
        double phaseWorst = 0.0;
        double magnitudeSquares = 0.0;
        double magnitudeWorst = 0.0;
        int total = 0;
        for (int index = 0; index < bins.Count; index++)
        {
            MeasuredBins measured = bins[index];
            if (measured.Count == 0)
            {
                continue;
            }

            RotationMeasurement definition = measurements[index];
            IReadOnlyList<BiquadCoefficients> sections = law.Sections(
                definition.Degrees, definition.ReferenceHz, measured.SampleRateHz);
            bool constant = law is ConstantLaw && sections.Count == 0;
            double constantPhase = constant ? -definition.Degrees * Math.PI / 180.0 : 0.0;
            var modelValues = new Complex[measured.Count];
            for (int i = 0; i < measured.Count; i++)
            {
                Complex model = Complex.One;
                for (int section = 0; section < sections.Count; section++)
                {
                    model *= BiquadResponse.Evaluate(sections[section], measured.Frequencies[i], measured.SampleRateHz);
                }

                modelValues[i] = constant ? Complex.FromPolarCoordinates(1.0, constantPhase) : model;

                Complex sample = measured.Values[i];
                double magnitude = sample.Magnitude;
                if (magnitude > 0.0 && double.IsFinite(magnitude))
                {
                    double magnitudeErrorDb = 20.0 * Math.Log10(magnitude / modelValues[i].Magnitude);
                    magnitudeSquares += magnitudeErrorDb * magnitudeErrorDb;
                    magnitudeWorst = Math.Max(magnitudeWorst, Math.Abs(magnitudeErrorDb));
                }

                double difference = WrapRadians(measured.Phases[i] - modelValues[i].Phase);
                double degrees = difference * 180.0 / Math.PI;
                phaseSquares += degrees * degrees;
                phaseWorst = Math.Max(phaseWorst, Math.Abs(degrees));
                total++;
            }
        }

        if (total == 0)
        {
            return new FitError(double.NaN, double.NaN, double.NaN, double.NaN);
        }

        return new FitError(
            Math.Sqrt(magnitudeSquares / total),
            magnitudeWorst,
            Math.Sqrt(phaseSquares / total),
            phaseWorst);
    }

    private static (double Q, double Corner) SearchAllPass(MeasuredBins bins, double nominalHz, int order)
    {
        double bestQ = 1.0;
        double bestCorner = nominalHz;
        double bestScore = double.PositiveInfinity;

        int qSteps = order == 1 ? 1 : 12;
        for (int qIndex = 0; qIndex < qSteps; qIndex++)
        {
            double q = order == 1
                ? 1.0
                : MinimumLawQ * Math.Pow(MaximumLawQ / MinimumLawQ, qIndex / (double)(qSteps - 1));
            double corner = SearchCornerForAllPass(
                bins, nominalHz, order, q, nominalHz * CornerSearchLow, nominalHz * CornerSearchHigh);
            FitError error = AllPassError(bins, order, q, corner);
            double score = Score(error);
            if (score < bestScore)
            {
                bestScore = score;
                bestQ = q;
                bestCorner = corner;
            }
        }

        // A local refinement of Q around the coarse winner, with the corner searched inside it.
        double low = Math.Max(MinimumLawQ, bestQ / 1.5);
        double high = Math.Min(MaximumLawQ, bestQ * 1.5);
        if (order == 2 && high > low)
        {
            var qSearch = new CornerSearch(_ => 0.0);
            double candidateLogQ = qSearch.GoldenSection(Math.Log(low), Math.Log(high), GoldenIterations, out _, evaluate: logQ =>
            {
                double q = Math.Exp(logQ);
                double corner = SearchCornerForAllPass(
                    bins, nominalHz, order, q, nominalHz * CornerSearchLow, nominalHz * CornerSearchHigh);
                return Score(AllPassError(bins, order, q, corner));
            });
            double refinedQ = Math.Exp(candidateLogQ);
            double refinedCorner = SearchCornerForAllPass(
                bins, nominalHz, order, refinedQ, nominalHz * CornerSearchLow, nominalHz * CornerSearchHigh);
            if (Score(AllPassError(bins, order, refinedQ, refinedCorner)) < bestScore)
            {
                bestQ = refinedQ;
                bestCorner = refinedCorner;
            }
        }

        return (bestQ, bestCorner);
    }

    private static double SearchCornerForAllPass(
        MeasuredBins bins, double nominalHz, int order, double q, double low, double high)
    {
        var search = new CornerSearch(_ => 0.0);
        double best = search.GoldenSection(Math.Log(low), Math.Log(high), GoldenIterations, out _, evaluate: logCorner =>
            Score(AllPassError(bins, order, q, Math.Exp(logCorner))));
        return Math.Exp(best);
    }

    /// <summary>
    /// The error of one all-pass model: the phase against the model and the magnitude against the unit magnitude an all-pass
    /// must keep. Measured, never assumed — a response with the right phase and a dBs-deep ripple must not be approved
    /// (Req. 12.4, 12.5).
    /// </summary>
    private static FitError AllPassError(MeasuredBins bins, int order, double q, double corner)
    {
        AllPassType type = order == 1 ? AllPassType.FirstOrder : AllPassType.SecondOrder;
        var spec = new AllPassSpec(type, corner, q);

        double phaseSquares = 0.0;
        double phaseWorst = 0.0;
        double magnitudeSquares = 0.0;
        double magnitudeWorst = 0.0;
        int count = 0;
        for (int i = 0; i < bins.Count; i++)
        {
            Complex model = AllPassFilter.Response(spec, bins.Frequencies[i], bins.SampleRateHz);

            double measuredMagnitude = bins.Values[i].Magnitude;
            if (measuredMagnitude > 0.0 && double.IsFinite(measuredMagnitude) && model.Magnitude > 0.0)
            {
                double magnitudeErrorDb = 20.0 * Math.Log10(measuredMagnitude / model.Magnitude);
                magnitudeSquares += magnitudeErrorDb * magnitudeErrorDb;
                magnitudeWorst = Math.Max(magnitudeWorst, Math.Abs(magnitudeErrorDb));
            }

            double difference = WrapRadians(bins.Phases[i] - model.Phase);
            double degrees = difference * 180.0 / Math.PI;
            phaseSquares += degrees * degrees;
            phaseWorst = Math.Max(phaseWorst, Math.Abs(degrees));
            count++;
        }

        return count == 0
            ? new FitError(double.NaN, double.NaN, double.NaN, double.NaN)
            : new FitError(
                Math.Sqrt(magnitudeSquares / count),
                magnitudeWorst,
                Math.Sqrt(phaseSquares / count),
                phaseWorst);
    }

    private static (int Order, double Q, double Corner, FitError Error, double Score) Evaluate(
        MeasuredBins bins, double nominalHz, int order, double q, double corner)
    {
        FitError error = AllPassError(bins, order, q, corner);
        double score = double.IsFinite(error.PhaseRmsDeg) ? Score(error) : double.PositiveInfinity;
        return (order, q, corner, error, score);
    }

    private static (double Q, double Corner) SearchFixedReference(
        List<MeasuredBins> bins, IReadOnlyList<RotationMeasurement> measurements, int order)
    {
        double bestQ = 1.0;
        double bestHz = SearchFixedReferenceHz(bins, measurements, order, q: 1.0);
        double bestScore = RotationScore(new FixedReferenceLaw(order, 1.0, bestHz), bins, measurements);
        if (order == 1)
        {
            return (1.0, bestHz);
        }

        const int qSteps = 10;
        for (int qIndex = 0; qIndex < qSteps; qIndex++)
        {
            double q = MinimumLawQ * Math.Pow(MaximumLawQ / MinimumLawQ, qIndex / (double)(qSteps - 1));
            double hz = SearchFixedReferenceHz(bins, measurements, order, q);
            double score = RotationScore(new FixedReferenceLaw(order, q, hz), bins, measurements);
            if (score < bestScore)
            {
                bestScore = score;
                bestQ = q;
                bestHz = hz;
            }
        }

        // Alternate a refinement of each parameter, holding the other at its best, until neither moves.
        var search = new CornerSearch(_ => 0.0);
        for (int round = 0; round < 4; round++)
        {
            double qLow = Math.Max(MinimumLawQ, bestQ / 1.25);
            double qHigh = Math.Min(MaximumLawQ, bestQ * 1.25);
            double refinedQ = Math.Exp(search.GoldenSection(Math.Log(qLow), Math.Log(qHigh), GoldenIterations, out _,
                evaluate: logQ => RotationScore(new FixedReferenceLaw(order, Math.Exp(logQ), bestHz), bins, measurements)));

            double refinedHz = SearchFixedReferenceHz(bins, measurements, order, refinedQ);
            bool moved = Math.Abs(refinedQ - bestQ) > 1e-6 || Math.Abs(refinedHz - bestHz) > 1e-6;
            bestQ = refinedQ;
            bestHz = refinedHz;
            if (!moved)
            {
                break;
            }
        }

        return (bestQ, bestHz);
    }

    /// <summary>The corner of a fixed-reference law of <paramref name="order"/> and <paramref name="q"/> that best explains
    /// every rotation capture, on a logarithmic search over a quarter to four times the lowest crossover measured.</summary>
    private static double SearchFixedReferenceHz(
        List<MeasuredBins> bins, IReadOnlyList<RotationMeasurement> measurements, int order, double q)
    {
        double referenceHz = ReferenceOf(measurements);
        var search = new CornerSearch(_ => 0.0);
        double low = Math.Log(referenceHz * 0.25);
        double high = Math.Log(referenceHz * 4.0);
        return Math.Exp(search.GoldenSection(low, high, GoldenIterations, out _,
            evaluate: logHz => RotationScore(new FixedReferenceLaw(order, q, Math.Exp(logHz)), bins, measurements)));
    }

    private static double ReferenceOf(IReadOnlyList<RotationMeasurement> measurements)
    {
        double referenceHz = measurements[0].ReferenceHz;
        foreach (RotationMeasurement measurement in measurements)
        {
            referenceHz = Math.Min(referenceHz, measurement.ReferenceHz);
        }

        return referenceHz;
    }

    private static double SearchUniform(
        double minimum, double maximum, int iterations, Func<double, double> score)
    {
        double best = minimum;
        double bestScore = score(minimum);
        for (int i = 1; i < RotationGridPoints; i++)
        {
            double candidate = minimum * Math.Pow(maximum / minimum, i / (double)(RotationGridPoints - 1));
            double candidateScore = score(candidate);
            if (candidateScore < bestScore)
            {
                bestScore = candidateScore;
                best = candidate;
            }
        }

        // A golden section over the log of the parameter around the coarse winner refines it.
        double low = Math.Max(minimum, best / 1.6);
        double high = Math.Min(maximum, best * 1.6);
        var search = new CornerSearch(_ => 0.0);
        double refined = search.GoldenSection(Math.Log(low), Math.Log(high), iterations, out _, evaluate: logValue =>
            score(Math.Exp(logValue)));
        double refinedScore = score(Math.Exp(refined));
        return refinedScore < bestScore ? Math.Exp(refined) : best;
    }

    private static int Complexity(IPhaseRotationLaw law) => law switch
    {
        ConstantLaw => 0,
        FixedReferenceLaw fixedLaw => fixedLaw.Order == 1 ? 1 : 3,
        AllPassAtReferenceLaw atReference => atReference.Order == 1 ? 2 : 4,
        _ => 5
    };

    private static string LawLabel(IPhaseRotationLaw law) => law switch
    {
        ConstantLaw => "Ângulo constante em toda a faixa",
        FixedReferenceLaw fixedLaw => fixedLaw.Order == 1
            ? $"All-pass de 1ª ordem com referência fixa em {Hz(fixedLaw.FixedReferenceHz)} Hz"
            : $"All-pass de 2ª ordem com referência fixa em {Hz(fixedLaw.FixedReferenceHz)} Hz, " +
              $"Q {Number(fixedLaw.Q)}",
        AllPassAtReferenceLaw atReference => atReference.Order == 1
            ? "All-pass de 1ª ordem no crossover do canal"
            : $"All-pass de 2ª ordem no crossover do canal, Q {Number(atReference.Q)} (a lei Helix usa Q 1)",
        _ => law.Fact.Kind.ToString()
    };

    private static double Round6(double value) => Math.Round(value, 6, MidpointRounding.AwayFromZero);

    private static string Family(CrossoverFilterFamily family) => family switch
    {
        CrossoverFilterFamily.Butterworth => "Butterworth",
        CrossoverFilterFamily.LinkwitzRiley => "Linkwitz-Riley",
        CrossoverFilterFamily.Bessel => "Bessel",
        CrossoverFilterFamily.Chebyshev => "Chebyshev",
        _ => family.ToString()
    };

    private static string Hz(double value) => value.ToString("0", System.Globalization.CultureInfo.InvariantCulture);

    private static string Number(double value) =>
        value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

    private sealed record FilterCandidate(
        FilterSetting Filter, double GainDb, double DelayMs, FitError Error, double Score);

    /// <summary>The measured bins of one capture over a band, with each bin's phase kept unwrapped to (−π, π] once.</summary>
    private sealed class MeasuredBins
    {
        private readonly double[] frequencies;
        private readonly Complex[] values;
        private readonly double[] phases;

        public MeasuredBins(ElectricalResponse response, double lowHz, double highHz, int sampleRateHz)
        {
            ArgumentNullException.ThrowIfNull(response);

            SampleRateHz = sampleRateHz;
            Response = response;
            var selected = new List<int>(response.Count);
            for (int i = 0; i < response.Count; i++)
            {
                double hz = response.FrequenciesHz[i];
                if (hz < lowHz || hz > highHz)
                {
                    continue;
                }

                Complex value = response[i];
                if (!double.IsFinite(value.Real) || !double.IsFinite(value.Imaginary) || !(value.Magnitude > 0.0))
                {
                    continue;
                }

                selected.Add(i);
            }

            frequencies = new double[selected.Count];
            values = new Complex[selected.Count];
            phases = new double[selected.Count];
            for (int k = 0; k < selected.Count; k++)
            {
                int index = selected[k];
                frequencies[k] = response.FrequenciesHz[index];
                values[k] = response[index];
                phases[k] = values[k].Phase;
            }

            LowHz = lowHz;
            HighHz = highHz;
        }

        public int SampleRateHz { get; }

        /// <summary>The response the bins were read from, for a second band of the same capture.</summary>
        public ElectricalResponse Response { get; }

        public double LowHz { get; }

        public double HighHz { get; }

        public int Count => frequencies.Length;

        public double[] Frequencies => frequencies;

        public Complex[] Values => values;

        public double[] Phases => phases;
    }

    /// <summary>One-dimensional minimization on the logarithm of a parameter by a golden section, terminating on the
    /// bracket's width rather than on a function-value difference, so a flat objective still converges.</summary>
    private sealed class CornerSearch(Func<double, double> score)
    {
        private const double InverseGolden = 0.6180339887498949;

        public double GoldenSection(double low, double high, int iterations, out double bestScore) =>
            GoldenSection(low, high, iterations, out bestScore, evaluate: null);

        public double GoldenSection(
            double low, double high, int iterations, out double bestScore, Func<double, double>? evaluate)
        {
            Func<double, double> objective = evaluate ?? score;
            double a = low;
            double b = high;
            double x1 = b - InverseGolden * (b - a);
            double x2 = a + InverseGolden * (b - a);
            double f1 = objective(x1);
            double f2 = objective(x2);

            for (int i = 0; i < iterations; i++)
            {
                if (f1 <= f2)
                {
                    b = x2;
                    x2 = x1;
                    f2 = f1;
                    x1 = b - InverseGolden * (b - a);
                    f1 = objective(x1);
                }
                else
                {
                    a = x1;
                    x1 = x2;
                    f1 = f2;
                    x2 = a + InverseGolden * (b - a);
                    f2 = objective(x2);
                }
            }

            bestScore = Math.Min(f1, f2);
            return f1 <= f2 ? x1 : x2;
        }
    }
}
