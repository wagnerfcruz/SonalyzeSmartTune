using System.Globalization;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Fingerprint;

/// <summary>What a fingerprint test setting measures: the DSP's filters, its phase rotation or its all-pass control.</summary>
public enum FingerprintTestKind
{
    /// <summary>E0, everything bypassed: the reference every other capture is divided by.</summary>
    Bypass,

    /// <summary>A crossover edge dialled on the output.</summary>
    Filter,

    /// <summary>A phase-rotation angle stated at a crossover.</summary>
    Rotation,

    /// <summary>A dialled all-pass.</summary>
    AllPass
}

/// <summary>Which edge of a crossover a <see cref="FingerprintTestKind.Filter"/> entry dials.</summary>
public enum FingerprintFilterEdge
{
    HighPass,
    LowPass
}

/// <summary>
/// One configuration the user dials on the DSP for the electrical fingerprint (Req. 12.1), with the entry its capture is
/// compared against. The baseline is what removes the converters, the buffer latency and the sweep itself: dividing one
/// capture by the other leaves only the filter, rotation or all-pass under test.
/// </summary>
/// <param name="Id">Stable id, e.g. <c>hp-lr24-1000</c>.</param>
/// <param name="Title">What to dial, in Portuguese.</param>
/// <param name="Kind">The test's kind.</param>
/// <param name="Setting">The chain to dial on the output: the filter, the rotation or the all-pass.</param>
/// <param name="BaselineId">The entry to measure the same way and compare against; <c>e0</c> is the bypass.</param>
/// <param name="NominalFilter">The filter dialled, as typed into the DSP; null unless <see cref="Kind"/> is
/// <see cref="FingerprintTestKind.Filter"/>.</param>
/// <param name="Edge">The edge the filter is dialled on; null unless <see cref="Kind"/> is
/// <see cref="FingerprintTestKind.Filter"/>.</param>
/// <param name="Degrees">The rotation angle dialled; null unless <see cref="Kind"/> is
/// <see cref="FingerprintTestKind.Rotation"/>.</param>
/// <param name="ReferenceHz">The crossover the rotation is stated at; 0 for other kinds.</param>
/// <param name="FactKey">The profile fact the fit informs.</param>
public sealed record FingerprintStep(
    string Id,
    string Title,
    FingerprintTestKind Kind,
    DeclaredChain Setting,
    string BaselineId,
    FilterSetting? NominalFilter = null,
    FingerprintFilterEdge? Edge = null,
    double? Degrees = null,
    double ReferenceHz = 0.0,
    string FactKey = DeviceFactKeys.FilterGrid);

/// <summary>
/// The test sheet of the electrical fingerprint (Req. 12.1): every configuration to dial on the DSP, in the order to dial
/// them, each with the entry its capture is compared against. The list is built from the device's own grid, so a model
/// that does not offer a filter or a law never gets a step it cannot perform; the STEG SS-DSP12 offers everything.
/// </summary>
public static class FingerprintPlan
{
    /// <summary>The bypass entry's id: the reference of every other capture.</summary>
    public const string BypassId = "e0";

    /// <summary>The crossover every rotation and the all-pass are stated at.</summary>
    public const double RotationReferenceHz = 1_000.0;

    /// <summary>The second crossover a rotation is measured at, so a law's reference can be told from a fixed corner
    /// (Req. 12.3).</summary>
    public const double LowRotationReferenceHz = 500.0;

    /// <summary>The angles dialled at <see cref="RotationReferenceHz"/>.</summary>
    public static IReadOnlyList<double> RotationDegrees { get; } = Array.AsReadOnly(new[] { 90.0, 180.0, 270.0 });

    /// <summary>The angle dialled at <see cref="LowRotationReferenceHz"/>.</summary>
    public const double LowReferenceDegrees = 180.0;

    /// <summary>The slopes each family is tried at, as far as the device offers them.</summary>
    private static readonly int[] TestSlopes = [12, 24, 48];

    private static readonly CrossoverFilterFamily[] TestFamilies =
    [
        CrossoverFilterFamily.Butterworth,
        CrossoverFilterFamily.LinkwitzRiley,
        CrossoverFilterFamily.Bessel
    ];

    /// <summary>
    /// The default sheet for <paramref name="profile"/>: the bypass, the high-passes of <see cref="RotationReferenceHz"/> in
    /// the three families at 12, 24 and 48 dB/oct, the low-passes of the same corner in LR24 and BE24, the LR24
    /// high-pass at <see cref="LowRotationReferenceHz"/>, the rotations of Req. 12.3, and the device's all-pass at
    /// <see cref="RotationReferenceHz"/> when it has one.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    public static IReadOnlyList<FingerprintStep> Default(DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var steps = new List<FingerprintStep>(24)
        {
            new(
                BypassId,
                "E0 — tudo desligado: sem filtro, sem rotação e sem all-pass. Esta é a referência de todas as medições.",
                FingerprintTestKind.Bypass,
                DeclaredChain.Transparent,
                BaselineId: BypassId,
                FactKey: DeviceFactKeys.FilterGrid)
        };

        string highPassAtOneKilo = string.Empty;
        foreach (CrossoverFilterFamily family in TestFamilies)
        {
            foreach (int slope in TestSlopes)
            {
                var filter = new FilterSetting(family, slope, RotationReferenceHz);
                if (!IsOnGrid(profile, filter))
                {
                    continue;
                }

                string id = IdOf("hp", family, slope, RotationReferenceHz);
                steps.Add(FilterStep(id, filter, FingerprintFilterEdge.HighPass, BypassId));
                if (family == CrossoverFilterFamily.LinkwitzRiley && slope == 24)
                {
                    highPassAtOneKilo = id;
                }
            }
        }

        foreach (int slope in new[] { 24 })
        {
            foreach (CrossoverFilterFamily family in new[] { CrossoverFilterFamily.LinkwitzRiley, CrossoverFilterFamily.Bessel })
            {
                var filter = new FilterSetting(family, slope, RotationReferenceHz);
                if (IsOnGrid(profile, filter))
                {
                    steps.Add(FilterStep(IdOf("lp", family, slope, RotationReferenceHz), filter, FingerprintFilterEdge.LowPass, BypassId));
                }
            }
        }

        var lowReferenceFilter = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, LowRotationReferenceHz);
        bool hasLowReference = IsOnGrid(profile, lowReferenceFilter);
        string lowReferenceId = IdOf("hp", CrossoverFilterFamily.LinkwitzRiley, 24, LowRotationReferenceHz);
        if (hasLowReference)
        {
            steps.Add(FilterStep(lowReferenceId, lowReferenceFilter, FingerprintFilterEdge.HighPass, BypassId));
        }

        if (profile.PhaseRotation.Value && !string.IsNullOrEmpty(highPassAtOneKilo))
        {
            foreach (double degrees in RotationDegrees)
            {
                steps.Add(RotationStep(degrees, RotationReferenceHz, highPassAtOneKilo));
            }
        }

        if (profile.PhaseRotation.Value && hasLowReference && !string.IsNullOrEmpty(highPassAtOneKilo))
        {
            steps.Add(RotationStep(LowReferenceDegrees, LowRotationReferenceHz, lowReferenceId));
        }

        if (profile.AllPass.Value)
        {
            // The all-pass is dialled at the crossover with its own default Q, which is what the fit has to recover.
            var allPass = new AllPassSetting(Order: 2, FrequencyHz: RotationReferenceHz, Q: 1.0);
            steps.Add(new FingerprintStep(
                IdOf("ap", CrossoverFilterFamily.Butterworth, 0, RotationReferenceHz),
                $"All-pass do aparelho em {Hz(RotationReferenceHz)} Hz, na frequência nominal e com o Q padrão do " +
                "controle (deixe o Q como o aparelho mostra).",
                FingerprintTestKind.AllPass,
                DeclaredChain.Transparent with { AllPass = allPass },
                BaselineId: BypassId,
                ReferenceHz: RotationReferenceHz,
                FactKey: DeviceFactKeys.AllPassLaw));
        }

        return Array.AsReadOnly(steps.ToArray());
    }

    /// <summary>The step of <paramref name="plan"/> with <paramref name="id"/>, or null when the sheet has none.</summary>
    public static FingerprintStep? Find(IReadOnlyList<FingerprintStep> plan, string? id)
    {
        ArgumentNullException.ThrowIfNull(plan);
        foreach (FingerprintStep step in plan)
        {
            if (string.Equals(step.Id, id, StringComparison.Ordinal))
            {
                return step;
            }
        }

        return null;
    }

    /// <summary>True when the device's grid takes <paramref name="filter"/> as dialled.</summary>
    public static bool IsOnGrid(DeviceProfile profile, FilterSetting filter)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(filter);

        FilterFamilySlopes? offered = null;
        foreach (FilterFamilySlopes entry in profile.Grid.Filters)
        {
            if (entry.Family == filter.Family)
            {
                offered = entry;
                break;
            }
        }

        return offered is not null &&
               offered.Slopes.Contains(filter.SlopeDbPerOctave) &&
               filter.FrequencyHz > 0.0 &&
               filter.FrequencyHz < profile.Grid.ProcessorSampleRateHz / 2.0;
    }

    /// <summary>The id of a filter step: <c>hp-lr24-1000</c>.</summary>
    public static string IdOf(string prefix, CrossoverFilterFamily family, int slope, double frequencyHz)
    {
        string familyCode = family switch
        {
            CrossoverFilterFamily.Butterworth => "bw",
            CrossoverFilterFamily.LinkwitzRiley => "lr",
            CrossoverFilterFamily.Bessel => "be",
            _ => "x"
        };

        string frequency = frequencyHz.ToString("0", CultureInfo.InvariantCulture);
        return slope > 0
            ? $"{prefix}-{familyCode}{slope}-{frequency}"
            : $"{prefix}-{familyCode}-{frequency}";
    }

    private static FingerprintStep FilterStep(
        string id, FilterSetting filter, FingerprintFilterEdge edge, string baselineId)
    {
        string slope = filter.SlopeDbPerOctave.ToString(CultureInfo.InvariantCulture);
        string title = edge == FingerprintFilterEdge.HighPass
            ? $"Passa-altas {Display(filter.Family)} de {slope} dB/oct em {Hz(filter.FrequencyHz)} Hz."
            : $"Passa-baixas {Display(filter.Family)} de {slope} dB/oct em {Hz(filter.FrequencyHz)} Hz.";

        return new FingerprintStep(
            id,
            title,
            FingerprintTestKind.Filter,
            DeclaredChain.Transparent with
            {
                HighPass = edge == FingerprintFilterEdge.HighPass ? filter : null,
                LowPass = edge == FingerprintFilterEdge.LowPass ? filter : null
            },
            baselineId,
            NominalFilter: filter,
            Edge: edge,
            ReferenceHz: filter.FrequencyHz,
            FactKey: DeviceFactKeys.FilterGrid);
    }

    private static FingerprintStep RotationStep(double degrees, double referenceHz, string baselineId)
    {
        string angle = degrees.ToString("0", CultureInfo.InvariantCulture);
        return new FingerprintStep(
            $"rot-{angle}-{referenceHz.ToString("0", CultureInfo.InvariantCulture)}",
            $"Rotação de fase de {angle}° com o passa-altas Linkwitz-Riley de 24 dB/oct em {Hz(referenceHz)} Hz " +
            "ligado na mesma saída.",
            FingerprintTestKind.Rotation,
            DeclaredChain.Transparent with
            {
                HighPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, referenceHz),
                RotationDegrees = degrees,
                RotationReferenceHz = referenceHz
            },
            baselineId,
            Degrees: degrees,
            ReferenceHz: referenceHz,
            FactKey: DeviceFactKeys.RotationLaw);
    }

    private static string Display(CrossoverFilterFamily family) => family switch
    {
        CrossoverFilterFamily.Butterworth => "Butterworth",
        CrossoverFilterFamily.LinkwitzRiley => "Linkwitz-Riley",
        CrossoverFilterFamily.Bessel => "Bessel",
        CrossoverFilterFamily.Chebyshev => "Chebyshev",
        _ => family.ToString()
    };

    private static string Hz(double value) => value.ToString("0", CultureInfo.InvariantCulture);
}
