using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Junctions;

/// <summary>
/// One way's chain to simulate (Req. 11.6, 13.1): the settings the candidate would dial on the DSP's channel. A null
/// high-pass or low-pass is "no filter"; a rotation and an all-pass are the ones a verified law realizes. This is the
/// minimal description the simulator turns into a complex response on the decision grid.
/// </summary>
/// <param name="HighPass">The high-pass dialled; null for none.</param>
/// <param name="LowPass">The low-pass dialled; null for none.</param>
/// <param name="PeqBank">The declared PEQ bank; null reads as unknown and contributes nothing (Req. 11.11).</param>
/// <param name="Invert">The polarity is at 180°.</param>
/// <param name="GainDb">The output gain, in dB.</param>
/// <param name="DelayMs">The output delay, in ms, added to the candidate's own.</param>
/// <param name="RotationDegrees">The rotation dialled; null or zero for none.</param>
/// <param name="RotationReferenceHz">The crossover the rotation is stated at.</param>
/// <param name="AllPass">The dialled all-pass; null for none.</param>
public sealed record ChannelChain(
    FilterSetting? HighPass = null,
    FilterSetting? LowPass = null,
    DeclaredPeqBank? PeqBank = null,
    bool Invert = false,
    double GainDb = 0.0,
    double DelayMs = 0.0,
    double? RotationDegrees = null,
    double RotationReferenceHz = 0.0,
    AllPassSetting? AllPass = null)
{
    /// <summary>The chain's factors, as a <see cref="DeclaredChain"/>, so the simulation and the deembedding use one
    /// arithmetic for the filters, the rotation and the all-pass.</summary>
    public DeclaredChain AsDeclared() => new(
        HighPass: HighPass,
        LowPass: LowPass,
        Invert: Invert,
        GainDb: GainDb,
        DelayMs: DelayMs,
        RotationDegrees: RotationDegrees,
        RotationReferenceHz: RotationReferenceHz,
        AllPass: AllPass,
        PeqBank: PeqBank);
}

/// <summary>
/// The chain simulator (Req. 11.6, 13.1): turns a way's plant — its capture with the declared chain divided out — into
/// the response the DSP would produce with a candidate's chain, on the decision grid. The plant × filters at the
/// processor's rate × polarity × gain × the candidate's delay × the rotation the profile's verified law realizes. The same
/// function serves the engine and the fine-tune tool, so their predictions cannot disagree.
/// </summary>
public static class ChainSimulator
{
    /// <summary>
    /// Simulates <paramref name="plant"/> through <paramref name="chain"/> at <paramref name="processorSampleRateHz"/>.
    /// The plant's null points stay null: a bin the capture cannot be divided at is not predicted.
    /// </summary>
    /// <param name="plant">The way's plant: its capture with the declared chain already removed.</param>
    /// <param name="chain">The chain the candidate dials.</param>
    /// <param name="processorSampleRateHz">The rate the DSP's filters run at.</param>
    /// <param name="law">The rotation law to realize a rotation with. Null is only allowed for a chain with NO rotation: a
    /// chain that asks for one and gets no law is refused rather than simulated at 0° (Req. 12.7).</param>
    /// <exception cref="ArgumentNullException"><paramref name="plant"/> or <paramref name="chain"/> is null.</exception>
    /// <exception cref="ArgumentException">The chain asks for a rotation but no verified law was supplied.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The processor's rate is not positive.</exception>
    public static PointSpectrum Simulate(
        PointSpectrum plant,
        ChannelChain chain,
        int processorSampleRateHz,
        IPhaseRotationLaw? law = null,
        double besselCornerScale = 1.0)
    {
        ArgumentNullException.ThrowIfNull(plant);
        ArgumentNullException.ThrowIfNull(chain);
        if (processorSampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(processorSampleRateHz), processorSampleRateHz, "The processor sample rate must be positive.");
        }

        RequireLawForRotation(chain, law);
        Func<double, Complex> response = Response(
            chain, processorSampleRateHz, law ?? HelixLaw.Instance, besselCornerScale);
        var values = new Complex?[plant.Count];
        for (int i = 0; i < plant.Count; i++)
        {
            values[i] = plant.Values[i] is { } value ? value * response(plant.FrequenciesHz[i]) : null;
        }

        return new PointSpectrum(plant.FrequenciesHz, Array.AsReadOnly(values), plant.SampleRateHz);
    }

    /// <summary>
    /// True when <paramref name="chain"/> can be predicted with <paramref name="law"/>: a chain with no rotation always can,
    /// and one with a rotation only when the law realizes it. A law that returns no filter for the angle — a first-order
    /// all-pass asked for 180°, or a constant-angle law, which rotates by a phasor — must not be simulated as 0°: the
    /// prediction is then indeterminate (Req. 12.7).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="chain"/> or <paramref name="law"/> is null.</exception>
    public static bool CanSimulate(ChannelChain chain, int processorSampleRateHz, IPhaseRotationLaw law)
    {
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(law);
        if (chain.RotationDegrees is not { } degrees || !(degrees > 0.0) || !(chain.RotationReferenceHz > 0.0))
        {
            return true;
        }

        return RotationResponse(degrees, chain.RotationReferenceHz, processorSampleRateHz, law) is not null;
    }

    /// <summary>
    /// The complex factor a rotation applies at one frequency: the law's own response, which is the all-pass it realizes or,
    /// for a law without a filter, the constant phasor. Null when the law cannot deliver the angle at all.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="law"/> is null.</exception>
    public static Complex? RotationResponse(
        double degrees, double referenceHz, int processorSampleRateHz, IPhaseRotationLaw law)
    {
        ArgumentNullException.ThrowIfNull(law);
        if (!(degrees > 0.0) || !(referenceHz > 0.0))
        {
            return Complex.One;
        }

        // A constant-angle law has no filter but does deliver its angle as a phasor: the simulator must apply that phasor,
        // not 0° (Req. 12.7).
        if (law is ConstantLaw)
        {
            return law.Response(degrees, referenceHz, referenceHz, processorSampleRateHz);
        }

        return law.Realize(degrees, referenceHz, processorSampleRateHz) is null
            ? null
            : law.Response(degrees, referenceHz, referenceHz, processorSampleRateHz);
    }

    /// <summary>
    /// The complex response of <paramref name="chain"/> at one frequency — the product the simulation multiplies the plant
    /// by. A rotation is realized by <paramref name="law"/>, never by an assumed one (Req. 12.7), and a Bessel filter's
    /// corner is its dialled corner times the verified <paramref name="besselCornerScale"/>, so the synthesis runs the same
    /// corner the division removed (Req. 12.2, 11.12).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="chain"/> is null.</exception>
    /// <exception cref="ArgumentException">The chain dials a rotation and <paramref name="law"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The processor's rate is not positive.</exception>
    public static Complex ResponseAt(
        double frequencyHz,
        ChannelChain chain,
        int processorSampleRateHz,
        IPhaseRotationLaw? law = null,
        double besselCornerScale = 1.0)
    {
        RequireLawForRotation(chain, law);
        return Response(chain, processorSampleRateHz, law ?? HelixLaw.Instance, besselCornerScale)(frequencyHz);
    }

    /// <summary>
    /// The product a candidate's chain multiplies each bin by, as a function of frequency. It is built once and reused for
    /// every bin, so the biquads and the crossover's sections are computed once, not once per point. A chain that dials a
    /// rotation must be given the profile's verified law: <paramref name="law"/> null is only valid for a chain with no
    /// rotation (Req. 12.7).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="chain"/> is null.</exception>
    /// <exception cref="ArgumentException">The chain dials a rotation and <paramref name="law"/> is null.</exception>
    public static Func<double, Complex> Response(
        ChannelChain chain, int processorSampleRateHz, IPhaseRotationLaw? law, double besselCornerScale = 1.0)
    {
        ArgumentNullException.ThrowIfNull(chain);
        RequireLawForRotation(chain, law);
        law ??= HelixLaw.Instance;

        DeclaredChain declared = chain.AsDeclared();
        double scale = double.IsFinite(besselCornerScale) && besselCornerScale > 0.0 ? besselCornerScale : 1.0;

        // The biquad sections of the crossover and of the PEQ bank are built once, then evaluated bin by bin. Rotation and
        // all-pass are all-pass sections: unit magnitude, so only their angle matters.
        CrossoverSpec crossover = declared.HighPass is null && declared.LowPass is null
            ? CrossoverSpec.Off
            : new CrossoverSpec(
                declared.HighPass is not null && declared.LowPass is not null
                    ? CrossoverKind.BandPass
                    : declared.HighPass is not null ? CrossoverKind.HighPass : CrossoverKind.LowPass,
                LowPassEdge: declared.LowPass is { } lowPass
                    ? new CrossoverEdge(lowPass.Family, ScaledCorner(lowPass, scale), lowPass.SlopeDbPerOctave)
                    : null,
                HighPassEdge: declared.HighPass is { } highPass
                    ? new CrossoverEdge(highPass.Family, ScaledCorner(highPass, scale), highPass.SlopeDbPerOctave)
                    : null);

        AllPassSpec? rotation = null;
        if (declared.RotationDegrees is { } degrees &&
            degrees > 0.0 && declared.RotationReferenceHz > 0.0 &&
            law is not ConstantLaw)
        {
            rotation = law.Realize(degrees, declared.RotationReferenceHz, processorSampleRateHz)
                ?? throw new ArgumentException(
                    $"A lei de rotação do perfil não consegue realizar {PtBr.Number(degrees, 2)}° em " +
                    $"{PtBr.Number(declared.RotationReferenceHz, 0)} Hz (Req. 12.7).",
                    nameof(chain));
        }

        // A law without a filter (a constant angle) still rotates: it applies its own phasor at every frequency, which the
        // simulator must reproduce instead of silently falling back to 0° (Req. 12.7).
        double? rotationDegrees = law is ConstantLaw && declared.RotationDegrees is { } constant &&
                                  constant > 0.0 && declared.RotationReferenceHz > 0.0
            ? constant
            : null;
        double rotationReferenceHz = declared.RotationReferenceHz;

        AllPassSpec? allPass = declared.AllPass is { } setting
            ? new AllPassSpec(
                setting.Order == 1 ? AllPassType.FirstOrder : AllPassType.SecondOrder,
                setting.FrequencyHz,
                setting.Order == 1 ? 1.0 : setting.Q)
            : null;

        double gain = Math.Pow(10.0, declared.GainDb / 20.0) * (declared.Invert ? -1.0 : 1.0);
        double delayMs = declared.DelayMs;
        PeqBand[] peqBands = declared.ResolvedPeqBank.ActiveBands();
        var peqSections = new BiquadCoefficients[peqBands.Length];
        for (int i = 0; i < peqBands.Length; i++)
        {
            peqSections[i] = PeqBiquad.Compute(peqBands[i], processorSampleRateHz);
        }

        return hz =>
        {
            Complex value = gain;
            if (crossover.Kind != CrossoverKind.Off)
            {
                value *= CrossoverFilter.Response(crossover, hz, processorSampleRateHz);
            }

            if (rotation is { } rotationSpec)
            {
                value *= AllPassFilter.Response(rotationSpec, hz, processorSampleRateHz);
            }
            else if (rotationDegrees is { } constant)
            {
                value *= law.Response(constant, rotationReferenceHz, hz, processorSampleRateHz);
            }

            if (allPass is { } allPassSpec)
            {
                value *= AllPassFilter.Response(allPassSpec, hz, processorSampleRateHz);
            }

            for (int i = 0; i < peqSections.Length; i++)
            {
                value *= BiquadResponse.Evaluate(peqSections[i], hz, processorSampleRateHz);
            }

            if (delayMs != 0.0)
            {
                value *= Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delayMs / 1000.0);
            }

            return value;
        };
    }

    /// <summary>
    /// The corner a Bessel edge really runs at: the dialled corner times the profile's verified corner scale, and the
    /// dialled corner for the other families, which are realized exactly (Req. 12.2).
    /// </summary>
    public static double ScaledCorner(FilterSetting filter, double besselCornerScale)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return filter.Family == CrossoverFilterFamily.Bessel && besselCornerScale > 0.0
            ? filter.FrequencyHz * besselCornerScale
            : filter.FrequencyHz;
    }

    /// <summary>
    /// The rotation law a profile's VERIFIED fact realizes, or null when the law is not verified (Req. 12.7). This is the
    /// law every simulation of a chain that dials a rotation must use: <see cref="LawFor"/> keeps the Helix model only for
    /// chains with NO rotation, and a rotation handed to <see cref="Simulate"/> without a verified law is refused instead of
    /// being predicted at an assumed angle.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    public static IPhaseRotationLaw? VerifiedLawFor(DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.CanProposeRotation && profile.RotationLaw.Value is { } fact
            ? PhaseRotationLaws.FromFact(fact)
            : null;
    }

    /// <summary>
    /// Refuses a chain that dials a rotation when no law can realize it: the angle would otherwise be predicted at 0° (or at
    /// an assumed law), which is a chain the DSP does not run (Req. 12.7).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="chain"/> is null.</exception>
    /// <exception cref="ArgumentException">The chain dials a rotation and <paramref name="law"/> is null.</exception>
    public static void RequireLawForRotation(ChannelChain chain, IPhaseRotationLaw? law)
    {
        ArgumentNullException.ThrowIfNull(chain);
        if (DialsRotation(chain) && law is null)
        {
            throw new ArgumentException(
                "A cadeia pede uma rotação de fase, mas a lei de rotação do perfil não está verificada (Req. 12.7).",
                nameof(law));
        }
    }

    /// <summary>True when the chain asks the DSP for a phase rotation: an angle above zero at a positive reference.</summary>
    public static bool DialsRotation(ChannelChain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);
        return chain.RotationDegrees is { } degrees && degrees > 0.0 && chain.RotationReferenceHz > 0.0;
    }

    /// <summary>
    /// The rotation law a profile's verified fact realizes, or the Helix model when nothing was verified: a rotation may be
    /// simulated with the assumed law only for a channel with no rotation (Req. 12.7). A chain that dials a rotation must be
    /// simulated with <see cref="VerifiedLawFor"/>; <see cref="RequireLawForRotation"/> refuses the assumed law otherwise.
    /// </summary>
    public static IPhaseRotationLaw LawFor(DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return PhaseRotationLaws.FromFact(profile.RotationLaw.Value);
    }

    /// <summary>The Bessel corner scale a profile's fact states, or 1 when it is not verified (Req. 12.2).</summary>
    public static double BesselCornerScaleOf(DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.BesselCornerScale is { Status: FactStatus.Verified, Value: > 0.0 } fact
            ? fact.Value
            : 1.0;
    }
}
