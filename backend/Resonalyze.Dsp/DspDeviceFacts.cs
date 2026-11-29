using System.Text.Json.Serialization;

namespace Resonalyze.Dsp;

/// <summary>How far a device fact is trusted: a catalog default nobody confirmed on a unit, a value the user read off the
/// device's own software, or one fitted to electrical measurements of the device. Exchanged as text ("UserProvided");
/// integer values are read too.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FactStatus>))]
public enum FactStatus
{
    Unverified,
    UserProvided,
    Verified
}

/// <summary>A catalog value for one device fact and how far it is trusted.</summary>
public sealed record FactDefault<T>(T Value, FactStatus Status);

/// <summary>Output gains the device accepts: multiples of <see cref="StepDb"/> within [<see cref="MinDb"/>, <see cref="MaxDb"/>].
/// A <see cref="MaxDb"/> of 0 makes the control cut only.</summary>
public sealed record GainRange(double MinDb, double MaxDb, double StepDb);

/// <summary>The filter a phase-rotation angle becomes on the device.</summary>
public enum RotationLawKind
{
    /// <summary>An all-pass whose corner is solved so the angle lands on the reference; the Helix law is order 2, Q = 1,
    /// referenced to the channel crossover.</summary>
    AllPassAtReference,

    /// <summary>The angle is stated at a fixed device frequency, whatever the channel crossover.</summary>
    FixedReference,

    /// <summary>The same angle at every frequency.</summary>
    Constant
}

public enum RotationReference
{
    /// <summary>The channel's configured crossover.</summary>
    ChannelCrossover,

    /// <summary><see cref="RotationLawFact.FixedReferenceHz"/>.</summary>
    FixedFrequency
}

/// <summary>How the device realizes a rotation angle. <see cref="FixedReferenceHz"/> is read only with
/// <see cref="RotationReference.FixedFrequency"/>.</summary>
public sealed record RotationLawFact(
    RotationLawKind Kind,
    int AllPassOrder,
    double Q,
    RotationReference Reference,
    double? FixedReferenceHz);

/// <summary>How the device realizes its all-pass control: section order, the Q used when none is dialled, and the realized
/// corner over the dialled frequency (1 = as dialled).</summary>
public sealed record AllPassLawFact(int Order, double QDefault, double FrequencyScale);

/// <summary>What a device offers beyond <see cref="DspProcessorPreset"/>'s rate and delay figures. Each tunable fact carries
/// its <see cref="FactStatus"/>; a null law is unknown until the user states it or the electrical fingerprint fits it.</summary>
/// <param name="FilterGrid">Slopes per family that the device accepts and <see cref="CrossoverFilter"/> simulates.</param>
/// <param name="Polarity">0/180° per output.</param>
/// <param name="PhaseRotation">Rotation over 0–360° per output, in <paramref name="RotationStepDegrees"/> steps.</param>
/// <param name="AllPass">A dialled all-pass per output.</param>
/// <param name="BesselCornerScale">The corner a Bessel filter really runs at over the dialled one; 1 assumed until the
/// electrical fingerprint measures it (Req. 12.2).</param>
public sealed record DspDeviceFacts(
    IReadOnlyList<(CrossoverFilterFamily Family, IReadOnlyList<int> Slopes)> FilterGrid,
    bool Polarity,
    bool PhaseRotation,
    bool AllPass,
    FactDefault<double> RotationStepDegrees,
    FactDefault<double> CrossoverFrequencyStepHz,
    FactDefault<GainRange> OutputGain,
    FactDefault<RotationLawFact?> RotationLaw,
    FactDefault<AllPassLawFact?> AllPassLaw,
    FactDefault<double>? BesselCornerScale = null)
{
    private const int StegMinSlopeDbPerOctave = 6;
    private const int StegMaxSlopeDbPerOctave = 48;

    /// <summary>STEG SS-DSP12 defaults, none confirmed on a unit yet: Butterworth, Linkwitz-Riley and Bessel over 6–48 dB/oct
    /// as far as the simulator goes (BW 6–48 by 6, LR 12/24/36/48, Bessel 6/12/18/24/36/48), −20 to 0 dB output gain in
    /// 0.5 dB steps, 5° rotation steps, 1 Hz crossover steps, and unknown rotation and all-pass laws.</summary>
    public static DspDeviceFacts Steg { get; } = new(
        FilterGrid:
        [
            (CrossoverFilterFamily.Butterworth, StegSlopes(CrossoverFilterFamily.Butterworth)),
            (CrossoverFilterFamily.LinkwitzRiley, StegSlopes(CrossoverFilterFamily.LinkwitzRiley)),
            (CrossoverFilterFamily.Bessel, StegSlopes(CrossoverFilterFamily.Bessel))
        ],
        Polarity: true,
        PhaseRotation: true,
        AllPass: true,
        RotationStepDegrees: new(5.0, FactStatus.Unverified),
        CrossoverFrequencyStepHz: new(1.0, FactStatus.Unverified),
        OutputGain: new(new GainRange(MinDb: -20.0, MaxDb: 0.0, StepDb: 0.5), FactStatus.Unverified),
        RotationLaw: new(null, FactStatus.Unverified),
        AllPassLaw: new(null, FactStatus.Unverified));

    // The device's slope range clipped to what CrossoverFilter realizes, so a grid slope never fails in simulation.
    private static IReadOnlyList<int> StegSlopes(CrossoverFilterFamily family) =>
        Array.AsReadOnly(CrossoverFilter.SupportedSlopes(family)
            .Where(slope => slope is >= StegMinSlopeDbPerOctave and <= StegMaxSlopeDbPerOctave)
            .ToArray());
}
