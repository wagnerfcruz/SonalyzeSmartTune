using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Finetune;

/// <summary>One way's impulse as the fine-tune view band-passes it (Req. 22.5): the loopback-referenced record, its rate
/// and the peak sample its amplitude is scaled to.</summary>
/// <param name="Samples">The impulse, t = 0 at the loopback reference.</param>
/// <param name="SampleRateHz">Its rate.</param>
/// <param name="PeakIndex">The capture's peak sample.</param>
/// <param name="Declared">The chain the capture was taken through, reduced to the stages the capture still carries
/// (Req. 11.12). The filtered IR divides it out before applying the configuration's own chain, so the view shows the
/// arrival the configuration dials and not the round's chain applied twice. Null when there is nothing to remove.</param>
public sealed record WayImpulse(
    IReadOnlyList<double> Samples,
    int SampleRateHz,
    int PeakIndex,
    DeclaredChain? Declared = null);

/// <summary>The two ways' impulses at the point the fine-tune view draws (Req. 22.5). The lower way is the subwoofer and
/// the upper way the midbass of the same side.</summary>
/// <param name="Lower">The lower way's impulse.</param>
/// <param name="Upper">The upper way's impulse.</param>
public sealed record FineTuneImpulses(WayImpulse Lower, WayImpulse Upper);

/// <summary>What the fine-tune tool dials on the junction (Req. 22.1, 22.6): the front block's own delay, the subwoofer's
/// polarity and level, and a rotation only when the profile's own law is verified.</summary>
/// <param name="FrontShiftTicks">The front block's delay, in device ticks — the value the sheet's front channels carry,
/// not an increment over them. The subwoofer sits at 0, so the front's delay relative to the sub is exactly this.</param>
/// <param name="SubInvert">The subwoofer's polarity is inverted.</param>
/// <param name="SubLevelDb">The subwoofer's level relative to the front, in dB.</param>
/// <param name="RotationDegrees">The rotation dialled on the subwoofer; null or zero for none (Req. 22.6).</param>
public sealed record FineTuneConfig(
    int FrontShiftTicks,
    bool SubInvert = false,
    double SubLevelDb = 0.0,
    double? RotationDegrees = null);

/// <summary>What the fine-tune tool asks the evaluator (Req. 22.3–22.8): the junction's plants, the configuration, the
/// cursor and the conditions the reading is reported under.</summary>
/// <param name="Request">The junction's request, exactly as the engine's solver takes it.</param>
/// <param name="Config">The configuration the user dialled.</param>
/// <param name="CursorHz">The frequency the cursor sits at, in Hz.</param>
/// <param name="RoundId">The round the plants came from.</param>
/// <param name="PointId">The microphone point the readings are reported at.</param>
/// <param name="Intent">A new tuning or a reference to an existing preset (Req. 16.9).</param>
/// <param name="PresetConfigVersionId">The existing preset's version; null for a new tuning.</param>
/// <param name="BaseConfigVersionId">The version the configuration derives from (Req. 21.10).</param>
/// <param name="CandidateId">The candidate the configuration derives from; null when it is the user's own.</param>
/// <param name="SolutionId">The solution the configuration came from; null when it did not come from one.</param>
/// <param name="Impulses">The two ways' impulses at the reported point, for the IR_Filtrada; null to omit it.</param>
public sealed record FineTuneInputs(
    SubSolveRequest Request,
    FineTuneConfig Config,
    double CursorHz,
    string RoundId,
    string PointId,
    PresetIntent Intent = PresetIntent.NewTuning,
    string? PresetConfigVersionId = null,
    string? BaseConfigVersionId = null,
    string? CandidateId = null,
    string? SolutionId = null,
    FineTuneImpulses? Impulses = null);

/// <summary>
/// The result of one fine-tune evaluation (Req. 22.4, 22.5, 22.8, 21.10): the junction's metrics in the same structured
/// contract the sheet uses, the predicted sum, and the filtered IR of both ways at the cursor.
/// </summary>
/// <param name="Context">The intent, the ids, the profile revision, the condition and each metric with its unit.</param>
/// <param name="Config">The configuration the evaluation was taken with.</param>
/// <param name="CursorHz">The cursor the readings were taken at, in Hz.</param>
/// <param name="SubGainDb">The gain the subwoofer's channel physically dials, in dB.</param>
/// <param name="FrontGainDb">The gain the front's channels physically dial, in dB.</param>
/// <param name="CrossingHz">The measured acoustic crossing, in Hz; NaN when the ways do not cross.</param>
/// <param name="MarginOct">The Margin, in octaves.</param>
/// <param name="Width30Oct">The worst-case Largura_30, in octaves.</param>
/// <param name="LossDb">The worst-case Perda_de_Soma, in dB.</param>
/// <param name="DipDb">The median Vale, in dB.</param>
/// <param name="MeetsDipLimit">The Vale passed its limit (Req. 13.8).</param>
/// <param name="RobustNullDb">The Nulo_Robusto, in dB; NaN when unavailable.</param>
/// <param name="PredictedSumDb">The predicted sum, as (Hz, dB) points with their null points preserved.</param>
/// <param name="LowerFilteredIr">The subwoofer's filtered IR at the cursor, as (ms, %) points; empty without impulses.</param>
/// <param name="UpperFilteredIr">The midbass's filtered IR at the cursor, as (ms, %) points; empty without impulses.</param>
/// <param name="RotationOffered">True when the profile's rotation law is verified, so the control may be offered
/// (Req. 22.6).</param>
/// <param name="Visual">The junction's visual readings (T22.3): the coherent ceiling, the phase match, the electrical
/// against the acoustic crossing, and the front anchor. Computed from the same simulated spectra the metrics read.</param>
public sealed record FineTuneEvaluation(
    SheetContext Context,
    FineTuneConfig Config,
    double CursorHz,
    double SubGainDb,
    double FrontGainDb,
    double CrossingHz,
    double MarginOct,
    double Width30Oct,
    double LossDb,
    double DipDb,
    bool MeetsDipLimit,
    double RobustNullDb,
    IReadOnlyList<CurveValue> PredictedSumDb,
    IReadOnlyList<CurveValue> LowerFilteredIr,
    IReadOnlyList<CurveValue> UpperFilteredIr,
    bool RotationOffered,
    JunctionVisualReadings? Visual = null);

/// <summary>
/// The fine-tune tool's evaluator (Req. 22.4, 22.5, 22.8): it predicts the junction through the very functions the engine
/// uses — <see cref="ChainSimulator"/> for the ways, <see cref="JunctionMetrics"/> through
/// <see cref="SubIntegrationSolver.EvaluateAt"/> for the readings — so the sum, the Largura_30 and the Margem the user
/// sees while dragging a control cannot disagree with the ones the solver ranked. The rotation is offered only when
/// <see cref="PhaseControlPolicy"/> allows it, and the filtered IR is the capture band-passed with the configuration's
/// own chain applied, so the arrival the user hears is the one the prediction uses.
/// </summary>
public static class FineTuneEvaluator
{
    /// <summary>The metric keys the fine-tune context carries; the same ones the sheet writes.</summary>
    public const string CrossingHzKey = DspSheetBuilder.CrossingHzKey;
    public const string MarginOctKey = DspSheetBuilder.MarginOctKey;
    public const string Width30OctKey = "width30Oct";
    public const string LossDbKey = "lossDb";
    public const string DipDbKey = "dipDb";
    public const string RobustNullDbKey = "robustNullDb";
    public const string RotationKey = DspSheetBuilder.RotationKey;

    /// <summary>The band of the filtered IR and of the cursor, in octaves (Req. 22.3, 22.5): one octave, the design's
    /// correlation band.</summary>
    public const double PassOctaves = 1.0;

    /// <summary>The fade on each side of the filtered IR's pass band, in octaves.</summary>
    public const double FadeOctaves = FilteredImpulse.FadeOctaves;

    /// <summary>
    /// Evaluates <paramref name="inputs"/> through the engine's own functions and returns the metrics in the sheet's
    /// structured contract (Req. 22.4, 22.8, 21.10). The configuration is validated first: a delay off the device's grid,
    /// a rotation the profile's law does not verify, or a level outside the grid is refused with the reason in
    /// Portuguese, never silently clamped into a prediction the user did not dial.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="inputs"/> or one of its parts is null.</exception>
    /// <exception cref="ArgumentException">The configuration is not one the device accepts, with the reason in
    /// Portuguese.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The cursor is not a positive frequency.</exception>
    public static FineTuneEvaluation Evaluate(FineTuneInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(inputs.Request);
        ArgumentNullException.ThrowIfNull(inputs.Config);

        SubSolveRequest request = inputs.Request;
        DeviceProfile profile = request.Profile;
        DeviceGrid grid = profile.Grid;
        JunctionClass junction = request.JunctionClass ?? JunctionClass.Bass;

        if (!(double.IsFinite(inputs.CursorHz) && inputs.CursorHz > 0.0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(inputs), inputs.CursorHz, "A frequência do cursor precisa ser positiva.");
        }

        GridResult<int> delay = grid.CheckDelayTicks(inputs.Config.FrontShiftTicks);
        if (delay.Status != GridStatus.Accepted)
        {
            throw new ArgumentException(delay.Message, nameof(inputs));
        }

        if (!double.IsFinite(inputs.Config.SubLevelDb))
        {
            throw new ArgumentException("O nível do sub precisa ser um número finito de decibéis.", nameof(inputs));
        }

        RotationChoice? rotation = ResolveRotation(profile, request, junction, inputs.Config.RotationDegrees);

        // The engine's own evaluation, with the Margin read from the evaluated neighbourhood: the fine-tune view reports the
        // same numbers the ranking used (Req. 13.3, 22.8).
        // The curve the view plots is the point the user selected; the metrics stay worst-case over every point.
        JunctionScore score = SubIntegrationSolver.EvaluateAt(
            request, inputs.Config.FrontShiftTicks, inputs.Config.SubInvert, inputs.Config.SubLevelDb, rotation,
            displayPointId: inputs.PointId);

        (double subGainDb, double frontGainDb) =
            SubIntegrationSolver.RealizableGains(inputs.Config.SubLevelDb, request.Filters.SubLevelHighDb, grid);
        double referenceHz = RotationReferenceOf(request, junction);

        // The two ways' chains, built ONCE and used by both the filtered IR and the visual readings, so the curves the view
        // draws and the readings beside them describe the same configuration.
        var subChain = new ChannelChain(
            HighPass: request.Filters.SubHighPass,
            LowPass: request.Filters.SubLowPass,
            Invert: inputs.Config.SubInvert,
            GainDb: subGainDb,
            DelayMs: 0.0,
            RotationDegrees: rotation?.Degrees,
            RotationReferenceHz: referenceHz,
            AllPass: null);
        MidbassFilters midbassFilters = request.Left.Filters
            ?? new MidbassFilters(request.Filters.MidbassHighPass, request.Filters.MidbassLowPass);
        var midbassChain = new ChannelChain(
            HighPass: midbassFilters.HighPass,
            LowPass: midbassFilters.LowPass,
            GainDb: frontGainDb,
            DelayMs: grid.DelayMs(inputs.Config.FrontShiftTicks) + request.Left.SideDelayMs);

        IReadOnlyList<CurveValue> lower = Array.Empty<CurveValue>();
        IReadOnlyList<CurveValue> upper = Array.Empty<CurveValue>();
        if (inputs.Impulses is { } impulses)
        {
            lower = FilteredWay(impulses.Lower, subChain, profile, inputs.CursorHz);
            upper = FilteredWay(impulses.Upper, midbassChain, profile, inputs.CursorHz);
        }

        // The visual readings come from the SIMULATED spectra of the evaluated configuration, never from the raw plants:
        // a shadow drawn against a car with no filters on it would sit beside metrics that describe a different car.
        (PointSpectrum simulatedLower, PointSpectrum simulatedUpper) =
            SimulatedDisplaySpectra(request, subChain, midbassChain, profile, inputs.PointId);

        var context = new SheetContext(
            inputs.Intent,
            inputs.PresetConfigVersionId,
            inputs.BaseConfigVersionId,
            inputs.CandidateId,
            "preset:" + profile.PresetId,
            inputs.SolutionId,
            new SheetCondition(inputs.RoundId, inputs.PointId, null, "soma prevista no cursor"),
            Metrics(score, rotation, profile));

        return new FineTuneEvaluation(
            context,
            inputs.Config,
            inputs.CursorHz,
            subGainDb,
            frontGainDb,
            score.CrossingHz,
            score.MarginOct,
            score.WorstWidthOct,
            score.WorstLossDb,
            score.MedianDipDb,
            score.MeetsDipLimit,
            score.RobustNullDb,
            score.PredictedSumDb,
            lower,
            upper,
            PhaseControlPolicy.CanProposeRotation(profile),
            JunctionVisualReadings.Read(
                simulatedLower, simulatedUpper, junction, ElectricalCrossingOf(request, junction)));
    }

    /// <summary>
    /// The rotation a configuration asks for, realized by the profile's verified law (Req. 22.6): null when none is
    /// dialled, the law's own choice when the angle is one the profile offers. A rotation on a profile whose law is not
    /// verified, or an angle the law cannot deliver, is refused instead of being simulated at 0°.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    /// <exception cref="ArgumentException">The angle cannot be dialled on this profile, with the reason in Portuguese.</exception>
    public static RotationChoice? ResolveRotation(
        DeviceProfile profile, SubSolveRequest request, JunctionClass junction, double? degrees)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(junction);

        if (degrees is not { } angle || !(angle > 0.0))
        {
            return null;
        }

        if (!PhaseControlPolicy.CanProposeRotation(profile))
        {
            throw new ArgumentException(
                "A lei de rotação deste perfil não está verificada; a rotação de fase não pode ser oferecida.");
        }

        double referenceHz = RotationReferenceOf(request, junction);
        foreach (RotationChoice choice in PhaseControlPolicy.RotationChoices(profile, referenceHz))
        {
            if (Math.Abs(choice.Degrees - angle) <= 1e-6)
            {
                return choice;
            }
        }

        throw new ArgumentException(
            $"A rotação de {PtBr.Number(angle, 2)}° não é realizável pela lei verificada deste perfil em " +
            $"{PtBr.Number(referenceHz, 0)} Hz.");
    }

    /// <summary>
    /// The two ways' simulated spectra at the point the view reads, through the chains the configuration dials. This is
    /// what the visual readings are computed from, so the coherent ceiling beside the metrics describes the same car the
    /// metrics do. Both ways come from the SAME point, so the shadow is drawn at one seat and not across two.
    /// </summary>
    /// <param name="request">The junction's request.</param>
    /// <param name="subChain">The chain the subwoofer dials.</param>
    /// <param name="upperChain">The chain the upper way dials.</param>
    /// <param name="profile">The profile the simulation runs at.</param>
    /// <param name="displayPoint">The point to read; the first point of the left side when null.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static (PointSpectrum Lower, PointSpectrum Upper) SimulatedDisplaySpectra(
        SubSolveRequest request,
        ChannelChain subChain,
        ChannelChain upperChain,
        DeviceProfile profile,
        string? displayPoint = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(subChain);
        ArgumentNullException.ThrowIfNull(upperChain);
        ArgumentNullException.ThrowIfNull(profile);

        JunctionPoint? chosen = null;
        foreach (JunctionSide side in new[] { request.Left, request.Right })
        {
            foreach (JunctionPoint point in side.Points)
            {
                if (displayPoint is null || string.Equals(point.PointId, displayPoint, StringComparison.Ordinal))
                {
                    chosen = point;
                    break;
                }
            }

            if (chosen is not null)
            {
                break;
            }
        }

        if (chosen is null)
        {
            throw new ArgumentException(
                "A junção não tem nenhum ponto para desenhar a leitura visual.", nameof(request));
        }

        int rate = profile.Grid.ProcessorSampleRateHz;
        IPhaseRotationLaw law = ChainSimulator.LawFor(profile);
        double bessel = ChainSimulator.BesselCornerScaleOf(profile);

        return (
            ChainSimulator.Simulate(chosen.Sub.Spectrum, subChain, rate, law, bessel),
            ChainSimulator.Simulate(chosen.Midbass.Spectrum, upperChain, rate, law, bessel));
    }

    /// <summary>
    /// Where the two ways' ELECTRICAL corners meet (UX innovation #4), in Hz: the geometric mean of the lower way's
    /// low-pass and the upper way's high-pass when both are stated, NaN when one is not. It is the number the view shows
    /// beside the acoustic crossing, so the user reads "LR24 80 Hz → acoustic 87 Hz".
    /// </summary>
    public static double ElectricalCrossingOf(SubSolveRequest request, JunctionClass junction)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(junction);

        MidbassFilters midbass = request.Left.Filters
            ?? new MidbassFilters(request.Filters.MidbassHighPass, request.Filters.MidbassLowPass);
        double? lowPass = request.Filters.SubLowPass?.FrequencyHz;
        double? highPass = midbass.HighPass?.FrequencyHz;
        if (lowPass is not { } lp || highPass is not { } hp || !(lp > 0.0) || !(hp > 0.0))
        {
            return double.NaN;
        }

        return Math.Sqrt(lp * hp);
    }

    /// <summary>The frequency a rotation is stated at, exactly as the engine reads it: the subwoofer's low-pass, then its high-pass,
    /// then the lower edge of the crossing window when neither filter has a corner.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> or <paramref name="junction"/> is null.</exception>
    public static double RotationReferenceOf(SubSolveRequest request, JunctionClass junction)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(junction);
        return SubIntegrationSolver.RotationReferenceOf(request, junction);
    }

    /// <summary>
    /// One way's capture with the chain it was taken through divided out (Req. 11.12): the record the way's own driver
    /// and cabin produced, on the loopback-referenced time axis. This is the signal the tool aligns and predicts from —
    /// the round's filters, gain and delay are removed once here and re-applied once by the configuration's own chain,
    /// never twice. A capture with nothing declared comes back unchanged.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The rate is not positive.</exception>
    public static double[] Deembed(WayImpulse impulse, DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(impulse);
        ArgumentNullException.ThrowIfNull(profile);
        if (impulse.SampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(impulse), impulse.SampleRateHz, "A taxa do impulso precisa ser positiva.");
        }

        int length = impulse.Samples.Count;
        var samples = new double[length];
        for (int i = 0; i < length; i++)
        {
            samples[i] = impulse.Samples[i];
        }

        if (length == 0 || impulse.Declared is not { } declaredChain || declaredChain.IsTransparent)
        {
            return samples;
        }

        Func<double, Complex> divisor = ChainSimulator.Response(
            new ChannelChain(
                HighPass: declaredChain.HighPass,
                LowPass: declaredChain.LowPass,
                PeqBank: declaredChain.PeqBank,
                Invert: declaredChain.Invert,
                GainDb: declaredChain.GainDb,
                DelayMs: declaredChain.DelayMs,
                RotationDegrees: declaredChain.RotationDegrees,
                RotationReferenceHz: declaredChain.RotationReferenceHz,
                AllPass: declaredChain.AllPass),
            profile.Grid.ProcessorSampleRateHz, ChainSimulator.VerifiedLawFor(profile),
            ChainSimulator.BesselCornerScaleOf(profile));

        var spectrum = new Complex[length];
        for (int i = 0; i < length; i++)
        {
            spectrum[i] = new Complex(samples[i], 0.0);
        }

        Fourier.Forward(spectrum, FourierOptions.Matlab);
        double binHz = (double)impulse.SampleRateHz / length;
        int last = length / 2;
        double floor = Math.Pow(10.0, ChainDeembedder.FloorDb / 20.0);
        for (int i = 0; i <= last; i++)
        {
            double hz = i * binHz;
            Complex value = divisor(hz);
            if (i == 0 || (length % 2 == 0 && i == last))
            {
                spectrum[i] = value.Magnitude >= floor
                    ? new Complex((spectrum[i] / value).Real, 0.0)
                    : Complex.Zero;
            }
            else
            {
                spectrum[i] = value.Magnitude >= floor ? spectrum[i] / value : Complex.Zero;
                spectrum[length - i] = Complex.Conjugate(spectrum[i]);
            }
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);
        for (int i = 0; i < length; i++)
        {
            samples[i] = spectrum[i].Real;
        }

        return samples;
    }

    /// <summary>
    /// One way's IR_Filtrada (Req. 22.5): the capture with the chain it was taken through divided out (Req. 11.12), then
    /// through the configuration's own chain, then through a zero-phase band-pass of <see cref="PassOctaves"/> around
    /// <paramref name="centerHz"/>, on the loopback-referenced time axis, as (ms, % of the capture's peak) points. The
    /// division is what makes the view show the arrival the configuration DIALS: without it the round's own filters,
    /// gain and delay would be applied a second time on top of the ones the capture already recorded.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The cursor or the rate is not positive.</exception>
    public static IReadOnlyList<CurveValue> FilteredWay(
        WayImpulse impulse, ChannelChain chain, DeviceProfile profile, double centerHz)
    {
        ArgumentNullException.ThrowIfNull(impulse);
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(profile);
        if (!(double.IsFinite(centerHz) && centerHz > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(centerHz), centerHz, "A frequência do cursor precisa ser positiva.");
        }
        if (impulse.SampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(impulse), impulse.SampleRateHz, "A taxa do impulso precisa ser positiva.");
        }
        if (impulse.Samples.Count == 0)
        {
            return Array.Empty<CurveValue>();
        }

        int length = impulse.Samples.Count;
        double[] mask = BandpassWindow.Create(
            length, impulse.SampleRateHz, centerHz, PassOctaves, FadeOctaves);
        Func<double, Complex> response = ChainSimulator.Response(
            chain, profile.Grid.ProcessorSampleRateHz, ChainSimulator.VerifiedLawFor(profile),
            ChainSimulator.BesselCornerScaleOf(profile));

        // The capture with its own chain divided out, computed ONCE by Deembed and then carried through the
        // configuration's response: each electrical stage reaches the view exactly once.
        double[] deembedded = Deembed(impulse, profile);

        var spectrum = new Complex[length];
        for (int i = 0; i < length; i++)
        {
            spectrum[i] = new Complex(deembedded[i], 0.0);
        }

        Fourier.Forward(spectrum, FourierOptions.Matlab);
        double binHz = (double)impulse.SampleRateHz / length;
        int last = length / 2;
        for (int i = 0; i <= last; i++)
        {
            // Compute the non-negative half explicitly and mirror its conjugate into the negative-frequency bins so the
            // inverse FFT is strictly real-valued for every filter and rotation law (including ConstantLaw).
            double hz = i * binHz;
            Complex h = response(hz);
            if (i == 0 || (length % 2 == 0 && i == last))
            {
                spectrum[i] = new Complex((spectrum[i] * mask[i] * h).Real, 0.0);
            }
            else
            {
                spectrum[i] *= mask[i] * h;
                spectrum[length - i] = Complex.Conjugate(spectrum[i]);
            }
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);

        int peakIndex = impulse.PeakIndex >= 0 && impulse.PeakIndex < length ? impulse.PeakIndex : 0;
        double peakValue = Math.Abs(deembedded[peakIndex]);
        double scale = peakValue > 0.0 ? 100.0 / peakValue : 0.0;

        var samples = new List<CurveValue>(length);
        for (int i = 0; i < length; i++)
        {
            double timeMs = DspMath.ToSignedLag(i, length) * 1000.0 / impulse.SampleRateHz;
            samples.Add(new CurveValue(timeMs, spectrum[i].Real * scale));
        }

        samples.Sort(static (a, b) => a.X.CompareTo(b.X));
        return DisplayCurveBuilder.DecimateMinMax(samples, DisplayCurveBuilder.MaxImpulsePoints);
    }

    /// <summary>The metrics of one evaluation in the sheet's structured contract (Req. 21.10, 22.4): each reading with its
    /// unit, or the reason it is unavailable.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="score"/> or <paramref name="profile"/> is null.</exception>
    public static IReadOnlyList<SheetMetric> Metrics(
        JunctionScore score, RotationChoice? rotation, DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(score);
        ArgumentNullException.ThrowIfNull(profile);

        var metrics = new List<SheetMetric>(6)
        {
            double.IsFinite(score.CrossingHz)
                ? SheetMetric.Read(CrossingHzKey, "Cruzamento acústico", "Hz", score.CrossingHz)
                : SheetMetric.Unavailable(
                    CrossingHzKey, "Cruzamento acústico", "Hz",
                    "As duas vias não se cruzam nesta configuração; não há cruzamento a medir."),
            double.IsFinite(score.MarginOct)
                ? SheetMetric.Read(MarginOctKey, "Margem da Largura_30", "oct", score.MarginOct)
                : SheetMetric.Unavailable(
                    MarginOctKey, "Margem da Largura_30", "oct", "A configuração não tem margem a medir."),
            double.IsFinite(score.WorstWidthOct)
                ? SheetMetric.Read(Width30OctKey, "Largura_30 pior caso", "oct", score.WorstWidthOct)
                : SheetMetric.Unavailable(
                    Width30OctKey, "Largura_30 pior caso", "oct", "A configuração não tem largura a medir."),
            double.IsFinite(score.WorstLossDb)
                ? SheetMetric.Read(LossDbKey, "Perda de soma pior", "dB", score.WorstLossDb)
                : SheetMetric.Unavailable(LossDbKey, "Perda de soma pior", "dB", "A perda não pôde ser lida."),
            double.IsFinite(score.MedianDipDb)
                ? SheetMetric.Read(DipDbKey, "Vale mediano", "dB", score.MedianDipDb)
                : SheetMetric.Unavailable(DipDbKey, "Vale mediano", "dB", "O vale não pôde ser lido."),
            double.IsFinite(score.RobustNullDb)
                ? SheetMetric.Read(RobustNullDbKey, "Nulo robusto", "dB", score.RobustNullDb)
                : SheetMetric.Unavailable(RobustNullDbKey, "Nulo robusto", "dB", "O nulo robusto não pôde ser lido.")
        };

        if (rotation is { } choice)
        {
            metrics.Add(SheetMetric.Read(RotationKey, "Rotação de fase", "graus", choice.Degrees));
        }
        else
        {
            metrics.Add(SheetMetric.Unavailable(
                RotationKey, "Rotação de fase", "graus",
                profile.CanProposeRotation
                    ? "Nenhuma rotação foi dialada nesta configuração."
                    : "A lei de rotação deste perfil não está verificada; nenhuma rotação é oferecida.",
                profile.CanProposeRotation ? SheetMetric.NotProposedCode : SheetMetric.LawNotVerifiedCode));
        }

        return Array.AsReadOnly(metrics.ToArray());
    }
}