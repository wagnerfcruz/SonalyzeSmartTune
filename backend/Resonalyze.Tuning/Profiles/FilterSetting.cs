using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Profiles;

/// <summary>One crossover edge as typed into the DSP: family, slope and corner frequency.</summary>
public sealed record FilterSetting(CrossoverFilterFamily Family, int SlopeDbPerOctave, double FrequencyHz);

/// <summary>The slopes, ascending, that a device offers for one filter family.</summary>
public sealed record FilterFamilySlopes(CrossoverFilterFamily Family, IReadOnlyList<int> Slopes);

internal static class FilterFamilies
{
    /// <summary>Families a <see cref="FilterSetting"/> describes completely; Chebyshev also needs a ripple.</summary>
    public static IReadOnlyList<CrossoverFilterFamily> Settable { get; } = Array.AsReadOnly(new[]
    {
        CrossoverFilterFamily.Butterworth,
        CrossoverFilterFamily.LinkwitzRiley,
        CrossoverFilterFamily.Bessel
    });

    /// <summary>The family as the user reads it on the DSP.</summary>
    public static string Display(CrossoverFilterFamily family) => family switch
    {
        CrossoverFilterFamily.Butterworth => "Butterworth",
        CrossoverFilterFamily.LinkwitzRiley => "Linkwitz-Riley",
        CrossoverFilterFamily.Bessel => "Bessel",
        CrossoverFilterFamily.Chebyshev => "Chebyshev",
        _ => family.ToString()
    };
}
