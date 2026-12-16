using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Quality;

/// <summary>
/// The chain a channel was playing through when a capture was taken (Req. 11.6): the DeclaredChain a
/// <see cref="ConfigVersion"/> states for that channel. The engine removes it from the capture before simulating a new
/// chain, so the prediction starts from the driver and the cabin rather than from the DSP it already heard.
/// </summary>
/// <param name="HighPass">The active high-pass; null for none.</param>
/// <param name="LowPass">The active low-pass; null for none.</param>
/// <param name="Invert">The polarity is at 180°.</param>
/// <param name="GainDb">The output gain, in dB.</param>
/// <param name="DelayMs">The output delay, in ms.</param>
/// <param name="RotationDegrees">The phase rotation, in degrees; null or zero when off.</param>
/// <param name="RotationReferenceHz">The crossover the rotation is stated at; the channel's own crossover.</param>
/// <param name="AllPass">The dialled all-pass; null for none.</param>
/// <param name="PeqBank">The declared PEQ bank; an unknown bank is not transparent and its prediction is indeterminate
/// (Req. 11.11).</param>
public sealed record DeclaredChain(
    FilterSetting? HighPass = null,
    FilterSetting? LowPass = null,
    bool Invert = false,
    double GainDb = 0.0,
    double DelayMs = 0.0,
    double? RotationDegrees = null,
    double RotationReferenceHz = 0.0,
    AllPassSetting? AllPass = null,
    DeclaredPeqBank? PeqBank = null)
{
    /// <summary>The bank as the chain reads it: an absent bank is unknown, never empty (Req. 11.11).</summary>
    public DeclaredPeqBank ResolvedPeqBank => PeqBank ?? DeclaredPeqBank.Unknown;

    /// <summary>A channel with nothing dialled: unity gain, no delay, no filter.</summary>
    public static DeclaredChain Transparent { get; } = new();

    /// <summary>The chain of <paramref name="config"/>, with <paramref name="rotationReferenceHz"/> the corner the
    /// rotation is stated at.</summary>
    /// <param name="config">The channel's settings.</param>
    /// <param name="rotationReferenceHz">The corner the rotation is stated at; when null it follows the channel's role.</param>
    /// <param name="role">The channel's role: a subwoofer states its rotation at its LOW-pass (the corner it is listed next
    /// to on the DSP), every other way at its high-pass. Null keeps the high-pass-first default.</param>
    /// <exception cref="ArgumentException"><paramref name="config"/> is null.</exception>
    public static DeclaredChain From(ChannelConfig config, double? rotationReferenceHz = null, ChannelRole? role = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        return new DeclaredChain(
            HighPass: config.HighPass,
            LowPass: config.LowPass,
            Invert: config.Invert,
            GainDb: config.GainDb,
            DelayMs: config.DelayMs,
            RotationDegrees: config.RotationDegrees,
            RotationReferenceHz: rotationReferenceHz ?? RotationReferenceOf(config, role),
            AllPass: config.AllPass,
            PeqBank: config.PeqBank);
    }

    /// <summary>
    /// The corner a channel's rotation is stated at (Req. 12.7): a subwoofer's LOW-pass, because that is the corner the
    /// control is listed next to on the DSP and the one its band is bounded by; every other way's high-pass, or its low-pass
    /// when it has none. Reading the high-pass first on a subwoofer put the rotation at its subsonic corner (say 20 Hz) and
    /// made the engine report an artificial 145.5° error at the 70 Hz crossing.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="config"/> is null.</exception>
    public static double RotationReferenceOf(ChannelConfig config, ChannelRole? role)
    {
        ArgumentNullException.ThrowIfNull(config);
        return role == ChannelRole.Subwoofer
            ? config.LowPass?.FrequencyHz ?? config.HighPass?.FrequencyHz ?? 0.0
            : config.HighPass?.FrequencyHz ?? config.LowPass?.FrequencyHz ?? 0.0;
    }

    /// <summary>True when the chain does nothing: no filter, unity gain, no delay, normal polarity, and a bank that is
    /// declared transparent. An unknown bank is never transparent — the prediction would be a guess (Req. 11.11).</summary>
    public bool IsTransparent =>
        HighPass is null && LowPass is null && !Invert && GainDb == 0.0 && DelayMs == 0.0 &&
        (RotationDegrees is not { } degrees || !(degrees > 0.0)) && AllPass is null &&
        ResolvedPeqBank.IsDeclaredTransparent;

    /// <summary>True when a high-pass is declared for the channel; the subsonic detector reads this (Req. 11.7).</summary>
    public bool HasHighPass => HighPass is not null;
}

/// <summary>
/// The response of a <see cref="DeclaredChain"/> on a uniform frequency grid, and what is left of a capture once the
/// chain is removed (Req. 11.6).
/// </summary>
/// <param name="Chain">The chain's own complex response, one value per frequency.</param>
/// <param name="Plant">The capture with the chain divided out; null where the chain has no energy to divide by.</param>
public sealed record DeembedResult(IReadOnlyList<Complex> Chain, IReadOnlyList<Complex?> Plant)
{
    /// <summary>True when no bin fell below the floor, so the plant is complete.</summary>
    public bool IsComplete
    {
        get
        {
            foreach (Complex? value in Plant)
            {
                if (value is null)
                {
                    return false;
                }
            }

            return true;
        }
    }
}

/// <summary>
/// Removes the declared filters from a capture (Req. 11.6): H_planta(f) = H_captura(f) / D(f), with D the response of the
/// chain the DSP was running — crossovers, polarity, gain, delay, rotation and all-pass — evaluated at the processor's
/// rate. Bins where the chain carries almost nothing (|D| below <see cref="FloorDb"/>) are marked null instead of being
/// divided by noise, and fall out of every metric that reads the plant.
/// </summary>
public static class ChainDeembedder
{
    /// <summary>Bins where the chain is this far down carry no information: |D| below −40 dB.</summary>
    public const double FloorDb = -40.0;

    /// <summary>
    /// The chain reduced to its residual stages (Req. 11.12): the stages a capture already recorded as removed are taken
    /// out of it, so the division removes each electrical stage exactly once. A stage is dropped only when the capture
    /// names it in <see cref="CaptureProcessing.CompensatedStageIds"/>.
    /// </summary>
    /// <param name="chain">The chain the round declared.</param>
    /// <param name="processing">What the capture already had removed; null removes nothing.</param>
    public static DeclaredChain Residual(DeclaredChain chain, CaptureProcessing? processing)
    {
        ArgumentNullException.ThrowIfNull(chain);
        if (processing is null || processing.CompensatedStageIds.Count == 0)
        {
            return chain;
        }

        bool crossoverRemoved = processing.HasCompensated(StageIds.Crossover);
        return chain with
        {
            HighPass = crossoverRemoved ? null : chain.HighPass,
            LowPass = crossoverRemoved ? null : chain.LowPass,
            RotationDegrees = processing.HasCompensated(StageIds.Rotation) ? null : chain.RotationDegrees,
            AllPass = processing.HasCompensated(StageIds.AllPass) ? null : chain.AllPass,
            PeqBank = processing.HasCompensated(StageIds.PeqBank) ? DeclaredPeqBank.ConfirmedEmpty : chain.PeqBank
        };
    }

    /// <summary>The chain's complex response on <paramref name="frequencies"/> at the processor's rate.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The processor's rate is not positive.</exception>
    public static Complex[] ChainResponse(
        IReadOnlyList<double> frequencies,
        DeclaredChain chain,
        int processorSampleRateHz,
        double besselCornerScale = 1.0,
        Resonalyze.Tuning.Fingerprint.IPhaseRotationLaw? rotationLaw = null)
    {
        ArgumentNullException.ThrowIfNull(frequencies);
        ArgumentNullException.ThrowIfNull(chain);
        if (processorSampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(processorSampleRateHz), processorSampleRateHz, "The processor sample rate must be positive.");
        }

        CrossoverSpec spec = SpecOf(chain, besselCornerScale);
        AllPassSpec? rotation = ResolveRotation(chain, processorSampleRateHz, rotationLaw);
        AllPassSpec? allPass = chain.AllPass is { } setting
            ? new AllPassSpec(setting.Order == 1 ? AllPassType.FirstOrder : AllPassType.SecondOrder,
                setting.FrequencyHz, setting.Order == 1 ? 1.0 : setting.Q)
            : null;

        double gain = Math.Pow(10.0, chain.GainDb / 20.0);
        double sign = chain.Invert ? -1.0 : 1.0;

        // The declared bank's active slots, already restated in the RBJ convention. Their coefficients are computed ONCE
        // and the whole sweep is multiplied through them, so a bank of ten slots does not rebuild a biquad per bin. A bank
        // whose state is unknown contributes nothing, because nothing was declared (Req. 11.11).
        PeqBand[] peqBands = chain.ResolvedPeqBank.ActiveBands();
        var peqSections = new BiquadCoefficients[peqBands.Length];
        for (int i = 0; i < peqBands.Length; i++)
        {
            peqSections[i] = PeqBiquad.Compute(peqBands[i], processorSampleRateHz);
        }

        var response = new Complex[frequencies.Count];
        for (int i = 0; i < frequencies.Count; i++)
        {
            double hz = frequencies[i];
            Complex value = sign * gain;
            if (spec.Kind != CrossoverKind.Off)
            {
                value *= CrossoverFilter.Response(spec, hz, processorSampleRateHz);
            }
            if (rotationLaw is { } law && chain.RotationDegrees is { } rotatedDegrees &&
                rotatedDegrees > 0.0 && chain.RotationReferenceHz > 0.0)
            {
                // The verified law is the one the division uses, so a constant-angle law applies its phasor exactly as the
                // synthesis does, and an all-pass law realizes the same filter on both sides (Req. 11.12, 12.7).
                value *= law.Response(rotatedDegrees, chain.RotationReferenceHz, hz, processorSampleRateHz);
            }
            else if (rotation is { } rotationSpec)
            {
                value *= AllPassFilter.Response(rotationSpec, hz, processorSampleRateHz);
            }
            if (allPass is { } allPassSpec)
            {
                value *= AllPassFilter.Response(allPassSpec, hz, processorSampleRateHz);
            }
            if (chain.DelayMs != 0.0)
            {
                value *= Complex.FromPolarCoordinates(1.0, -2.0 * Math.PI * hz * chain.DelayMs / 1000.0);
            }

            for (int section = 0; section < peqSections.Length; section++)
            {
                value *= BiquadResponse.Evaluate(peqSections[section], hz, processorSampleRateHz);
            }

            response[i] = value;
        }

        return response;
    }

    /// <summary>
    /// The magnitude of <paramref name="chain"/> on <paramref name="frequencies"/>, built from the factors that actually
    /// carry magnitude — gain, polarity and the crossovers — and never from the unit-modulus ones (delay, rotation,
    /// all-pass). Those can round a product to just under its exact value, so a decision taken on the full response would
    /// misjudge a chain sitting exactly on <see cref="FloorDb"/>; the decision belongs to this magnitude, while
    /// <see cref="ChainResponse"/> stays the complete divisor.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The processor's rate is not positive.</exception>
    public static double[] ChainMagnitude(
        IReadOnlyList<double> frequencies,
        DeclaredChain chain,
        int processorSampleRateHz,
        double besselCornerScale = 1.0)
    {
        ArgumentNullException.ThrowIfNull(frequencies);
        ArgumentNullException.ThrowIfNull(chain);
        if (processorSampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(processorSampleRateHz), processorSampleRateHz, "The processor sample rate must be positive.");
        }

        CrossoverSpec spec = SpecOf(chain, besselCornerScale);

        // Polarity and gain are applied with the same arithmetic as ChainResponse, then taken as a magnitude: |D| is what
        // the −40 dB decision reads, and the sign only ever rotates the phase.
        double magnitude = Math.Abs((chain.Invert ? -1.0 : 1.0) * Math.Pow(10.0, chain.GainDb / 20.0));

        PeqBand[] peqBands = chain.ResolvedPeqBank.ActiveBands();
        var peqSections = new BiquadCoefficients[peqBands.Length];
        for (int i = 0; i < peqBands.Length; i++)
        {
            peqSections[i] = PeqBiquad.Compute(peqBands[i], processorSampleRateHz);
        }

        var magnitudes = new double[frequencies.Count];
        for (int i = 0; i < frequencies.Count; i++)
        {
            double bin = spec.Kind == CrossoverKind.Off
                ? magnitude
                : magnitude * CrossoverFilter.Response(spec, frequencies[i], processorSampleRateHz).Magnitude;
            for (int section = 0; section < peqSections.Length; section++)
            {
                bin *= BiquadResponse.Evaluate(peqSections[section], frequencies[i], processorSampleRateHz).Magnitude;
            }

            magnitudes[i] = bin;
        }

        return magnitudes;
    }

    /// <summary>
    /// Divides <paramref name="spectrum"/> by the chain's response on <paramref name="frequencies"/> (Req. 11.6). A bin
    /// where the chain sits below <see cref="FloorDb"/> is null, and so is a bin the capture has no value at.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The spectrum and the grid have different lengths.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The processor's rate is not positive.</exception>
    public static DeembedResult Deembed(
        IReadOnlyList<Complex> spectrum,
        IReadOnlyList<double> frequencies,
        DeclaredChain chain,
        int processorSampleRateHz,
        double besselCornerScale = 1.0,
        Resonalyze.Tuning.Fingerprint.IPhaseRotationLaw? rotationLaw = null)
    {
        ArgumentNullException.ThrowIfNull(spectrum);
        ArgumentNullException.ThrowIfNull(frequencies);
        ArgumentNullException.ThrowIfNull(chain);
        if (spectrum.Count != frequencies.Count)
        {
            throw new ArgumentException(
                "O espectro e a grade de frequências precisam ter o mesmo tamanho.", nameof(frequencies));
        }

        Complex[] chainResponse = ChainResponse(
            frequencies, chain, processorSampleRateHz, besselCornerScale, rotationLaw);
        double[] floorDecisions = ChainMagnitude(frequencies, chain, processorSampleRateHz, besselCornerScale);
        double floorAmplitude = Math.Pow(10.0, FloorDb / 20.0);

        var plant = new Complex?[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            // The floor is decided on the magnitude BEFORE the unit-modulus factors (delay, rotation, all-pass) are
            // applied: multiplying an exactly −40 dB gain by such a factor can land on 0.009999999999999998, which would
            // drop a bin the contract keeps (Req. 11.6 keeps |D| == −40 dB). The divisor itself stays the full complex
            // response, so H / D is what the capture is really divided by.
            double magnitude = floorDecisions[i];
            plant[i] = magnitude >= floorAmplitude && double.IsFinite(magnitude) && double.IsFinite(chainResponse[i].Real)
                ? spectrum[i] / chainResponse[i]
                : null;
        }

        return new DeembedResult(Array.AsReadOnly(chainResponse), Array.AsReadOnly(plant));
    }

    /// <summary>The band of <paramref name="frequencies"/> where the plant has a value: the lowest and highest bin the
    /// chain left intact; null when it left none.</summary>
    public static (double LowHz, double HighHz)? IntactBand(
        IReadOnlyList<Complex?> plant, IReadOnlyList<double> frequencies)
    {
        ArgumentNullException.ThrowIfNull(plant);
        ArgumentNullException.ThrowIfNull(frequencies);

        double low = double.NaN;
        double high = double.NaN;
        for (int i = 0; i < plant.Count && i < frequencies.Count; i++)
        {
            if (plant[i] is null)
            {
                continue;
            }

            if (double.IsNaN(low))
            {
                low = frequencies[i];
            }

            high = frequencies[i];
        }

        return double.IsNaN(low) ? null : (low, high);
    }

    private static CrossoverSpec SpecOf(DeclaredChain chain, double besselCornerScale)
    {
        double scale = double.IsFinite(besselCornerScale) && besselCornerScale > 0.0 ? besselCornerScale : 1.0;

        // A Bessel edge runs at its dialled corner times the profile's verified corner scale, so the divisor is the filter
        // the unit really plays (Req. 12.2, 11.12). The other families are realized exactly.
        static double Corner(FilterSetting filter, double scale) =>
            filter.Family == CrossoverFilterFamily.Bessel ? filter.FrequencyHz * scale : filter.FrequencyHz;

        CrossoverEdge? lowPass = chain.LowPass is { } lp
            ? new CrossoverEdge(lp.Family, Corner(lp, scale), lp.SlopeDbPerOctave)
            : null;
        CrossoverEdge? highPass = chain.HighPass is { } hp
            ? new CrossoverEdge(hp.Family, Corner(hp, scale), hp.SlopeDbPerOctave)
            : null;

        return (lowPass, highPass) switch
        {
            (null, null) => CrossoverSpec.Off,
            ({ } onlyLow, null) => new CrossoverSpec(CrossoverKind.LowPass, LowPassEdge: onlyLow),
            (null, { } onlyHigh) => new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: onlyHigh),
            _ => new CrossoverSpec(CrossoverKind.BandPass, LowPassEdge: lowPass, HighPassEdge: highPass)
        };
    }

    private static AllPassSpec? ResolveRotation(
        DeclaredChain chain,
        int processorSampleRateHz,
        Resonalyze.Tuning.Fingerprint.IPhaseRotationLaw? rotationLaw)
    {
        if (chain.RotationDegrees is not { } degrees || !(degrees > 0.0) || !(chain.RotationReferenceHz > 0.0))
        {
            return null;
        }

        // With a verified law, the rotation is whatever that law realizes; without one, the app's own model of the control
        // (the Helix law) stands in, which is all a chain with no rotation can be divided by (Req. 12.7).
        if (rotationLaw is { } law)
        {
            return law.Realize(degrees, chain.RotationReferenceHz, processorSampleRateHz);
        }

        var rotation = new PhaseRotationSpec(degrees, chain.RotationReferenceHz);
        return rotation.IsTransparent ? null : PhaseRotationControl.Realize(rotation, processorSampleRateHz);
    }
}
