namespace Resonalyze.Tuning.Profiles;

/// <summary>Keys of the facts a <see cref="DeviceProfile"/> resolves, as a project stores them and the user edits them.
/// <see cref="All"/> lists them in display order.</summary>
public static class DeviceFactKeys
{
    /// <summary>The device's filter rate, in Hz (<see cref="int"/>).</summary>
    public const string SampleRateHz = "sampleRateHz";

    /// <summary>Output-delay resolution, in ms (<see cref="double"/>); unknown (null) on catalog models without one.</summary>
    public const string DelayStepMs = "delayStepMs";

    /// <summary>Output-delay ceiling, in ms (<see cref="double"/>).</summary>
    public const string MaxDelayMs = "maxDelayMs";

    /// <summary>Filter families with their slopes (read-only list of <see cref="FilterFamilySlopes"/>).</summary>
    public const string FilterGrid = "filterGrid";

    /// <summary>Crossover-frequency resolution, in Hz (<see cref="double"/>).</summary>
    public const string CrossoverFrequencyStepHz = "crossoverFrequencyStepHz";

    /// <summary>0/180° per output (<see cref="bool"/>).</summary>
    public const string Polarity = "polarity";

    /// <summary>Phase rotation per output (<see cref="bool"/>).</summary>
    public const string PhaseRotation = "phaseRotation";

    /// <summary>Phase-rotation resolution, in degrees (<see cref="double"/>).</summary>
    public const string RotationStepDegrees = "rotationStepDegrees";

    /// <summary>How a rotation angle becomes a filter (<see cref="Resonalyze.Dsp.RotationLawFact"/>); null until known.</summary>
    public const string RotationLaw = "rotationLaw";

    /// <summary>A dialled all-pass per output (<see cref="bool"/>).</summary>
    public const string AllPass = "allPass";

    /// <summary>Order, Q and corner of the all-pass control (<see cref="Resonalyze.Dsp.AllPassLawFact"/>); null until known.</summary>
    public const string AllPassLaw = "allPassLaw";

    /// <summary>Output-gain range and step (<see cref="Resonalyze.Dsp.GainRange"/>).</summary>
    public const string GainRange = "gainRange";

    /// <summary>The corner a Bessel filter really runs at over the frequency dialled (<see cref="double"/>): 1 is as
    /// dialled, 0.97 is 3 % low. Verified by the electrical fingerprint (Req. 12.2).</summary>
    public const string BesselCornerScale = "besselCornerScale";

    // The fact's name in Portuguese with its article, for messages.
    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        [SampleRateHz] = "a taxa interna",
        [DelayStepMs] = "o passo do delay de saída",
        [MaxDelayMs] = "o teto do delay de saída",
        [FilterGrid] = "as famílias e inclinações de filtro",
        [CrossoverFrequencyStepHz] = "o passo de frequência de crossover",
        [Polarity] = "a polaridade",
        [PhaseRotation] = "a rotação de fase",
        [RotationStepDegrees] = "o passo de rotação de fase",
        [RotationLaw] = "a lei de rotação de fase",
        [AllPass] = "o all-pass",
        [AllPassLaw] = "a lei do all-pass",
        [GainRange] = "a faixa de ganho de saída",
        [BesselCornerScale] = "o fator de canto do filtro Bessel"
    };

    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly(new[]
    {
        SampleRateHz,
        DelayStepMs,
        MaxDelayMs,
        FilterGrid,
        CrossoverFrequencyStepHz,
        Polarity,
        PhaseRotation,
        RotationStepDegrees,
        RotationLaw,
        AllPass,
        AllPassLaw,
        GainRange,
        BesselCornerScale
    });

    public static bool IsKnown(string? factKey) => factKey is not null && Labels.ContainsKey(factKey);

    /// <summary>The fact's name in Portuguese with its article ("a taxa interna").</summary>
    internal static string Label(string factKey) => Labels[factKey];
}
