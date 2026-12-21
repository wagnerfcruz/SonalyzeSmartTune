using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tuning.Junctions;

/// <summary>
/// The grid the crossover planner searches (Req. 15.1, 15.3): the families, slopes and frequencies of the
/// <see cref="DeviceProfile"/>'s own <see cref="DeviceGrid"/>, walked on a 1/6-octave lattice with a ±1/12-octave
/// refinement, plus the required bass seeds — Bessel 24 dB/oct with the sub's low-pass at 45–50 Hz against the midbass's
/// high-pass at 65–75 Hz, and Linkwitz-Riley 24 dB/oct with both corners at 60–80 Hz.
/// </summary>
/// <remarks>
/// Every produced <see cref="FilterSetting"/> went through <see cref="DeviceGrid.CheckFilter"/>, so its family and slope
/// are on the device and its corner is a multiple of the device's crossover step below half the processor rate. The search
/// never invents a frequency the DSP cannot dial: the lattice's octave spacing is a <em>proposal</em> that is then snapped
/// to the device's step (Req. 15.13).
/// </remarks>
public static class CrossoverCandidateSpace
{
    /// <summary>The lattice's spacing in octaves (Req. 15.1).</summary>
    public const double LatticeOctaves = 1.0 / 6.0;

    /// <summary>The refinement around a lattice point, in octaves (Req. 15.1).</summary>
    public const double RefineOctaves = 1.0 / 12.0;

    /// <summary>
    /// The rate the planner realizes its filters at (Req. 15). The junction tuner and the auto-setup are driven at this
    /// rate rather than at the measurement's, because a bilinear-warped corner differs between the two and the device
    /// runs at 192 kHz.
    /// </summary>
    public const int ProcessorSampleRateHz = 192_000;

    /// <summary>The Bessel seed's subwoofer low-pass corners, in Hz (Req. 15.3).</summary>
    public static IReadOnlyList<double> BesselSeedSubLowPassHz { get; } = Array.AsReadOnly(new[] { 45.0, 50.0 });

    /// <summary>The Bessel seed's midbass high-pass corners, in Hz (Req. 15.3).</summary>
    public static IReadOnlyList<double> BesselSeedMidbassHighPassHz { get; } = Array.AsReadOnly(new[] { 65.0, 70.0, 75.0 });

    /// <summary>The Linkwitz-Riley seed's shared corners, in Hz (Req. 15.3).</summary>
    public static IReadOnlyList<double> LinkwitzRileySeedHz { get; } = Array.AsReadOnly(new[] { 60.0, 70.0, 80.0 });

    /// <summary>
    /// Every filter the device can dial between <paramref name="bounds"/>, on the 1/6-octave lattice snapped to the
    /// profile's crossover step, for every family and slope of the profile. The bounds themselves are included through the
    /// lattice's own endpoints, so a window narrower than one step still yields at least one filter.
    /// </summary>
    /// <param name="profile">The device whose grid decides the families, slopes and step.</param>
    /// <param name="bounds">Where the corner may sit, in Hz.</param>
    /// <param name="stepOct">The lattice's spacing in octaves; <see cref="LatticeOctaves"/> by default.</param>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    public static IReadOnlyList<FilterSetting> Lattice(
        DeviceProfile profile, (double Lo, double Hi) bounds, double stepOct = LatticeOctaves)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!(bounds.Lo > 0.0) || !(bounds.Hi >= bounds.Lo))
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), bounds, "A janela da grade precisa de limites válidos.");
        }

        if (!(stepOct > 0.0) || !double.IsFinite(stepOct))
        {
            throw new ArgumentOutOfRangeException(nameof(stepOct), stepOct, "O passo da grade precisa ser positivo.");
        }

        double ratio = Math.Pow(2.0, stepOct);
        var result = new List<FilterSetting>();
        var seen = new HashSet<(CrossoverFilterFamily, int, double)>();

        foreach (FilterFamilySlopes entry in profile.Grid.Filters)
        {
            foreach (int slope in entry.Slopes)
            {
                double cursor = bounds.Lo;
                while (cursor <= bounds.Hi * (1.0 + 1e-9))
                {
                    Add(entry.Family, slope, cursor);
                    cursor *= ratio;
                }

                // A window narrower than one lattice step still has to offer its own high edge, which the walk skips.
                Add(entry.Family, slope, bounds.Hi);
            }
        }

        return Array.AsReadOnly(result.ToArray());

        void Add(CrossoverFilterFamily family, int slope, double hz)
        {
            // The base lattice is drawn on the AUTO-SETUP's own lattice first (40 * 2^(3/6) = 56.57 Hz becomes 55 Hz), then
            // quantized onto the device's frequency step. The design's grade is stated on that lattice (design C3), and
            // skipping it let a corner land between the steps the optimizer itself searches.
            double onLattice = CrossoverAutoSetup.RoundToLattice(hz);
            double snapped = profile.Grid.QuantizeFrequencyHz(onLattice);
            if (snapped < bounds.Lo - 1e-9 || snapped > bounds.Hi + 1e-9)
            {
                return;
            }

            GridResult<FilterSetting> checkedFilter =
                profile.Grid.CheckFilter(new FilterSetting(family, slope, snapped));
            if (!checkedFilter.IsAccepted || !seen.Add((family, slope, checkedFilter.Value.FrequencyHz)))
            {
                return;
            }

            result.Add(checkedFilter.Value);
        }
    }

    /// <summary>
    /// The required bass seeds (Req. 15.3): Bessel 24 dB/oct with the sub's low-pass in 45–50 Hz against the midbass's
    /// high-pass in 65–75 Hz, and Linkwitz-Riley 24 dB/oct with both corners in 60–80 Hz. A seed the device cannot realize
    /// is skipped, and the caller learns that from the returned list rather than from an exception. The pairs come first in
    /// the seed order of the design, so a test can assert their presence without depending on a sort.
    /// </summary>
    /// <param name="profile">The device whose grid must accept the seeds.</param>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    public static IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> BassSeeds(DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var seeds = new List<(FilterSetting SubLp, FilterSetting MbHp)>();
        foreach (double subLp in BesselSeedSubLowPassHz)
        {
            foreach (double mbHp in BesselSeedMidbassHighPassHz)
            {
                if (Accept(profile, CrossoverFilterFamily.Bessel, 24, subLp) is { } sub &&
                    Accept(profile, CrossoverFilterFamily.Bessel, 24, mbHp) is { } mid)
                {
                    seeds.Add((sub, mid));
                }
            }
        }

        foreach (double hz in LinkwitzRileySeedHz)
        {
            if (Accept(profile, CrossoverFilterFamily.LinkwitzRiley, 24, hz) is { } edge &&
                Accept(profile, CrossoverFilterFamily.LinkwitzRiley, 24, hz) is { } other)
            {
                seeds.Add((edge, other));
            }
        }

        return Array.AsReadOnly(seeds.ToArray());
    }

    /// <summary>
    /// Every bass pair the search starts from: the seeds, then the cross product of the sub's low-pass lattice and the
    /// midbass's high-pass lattice inside the bass class's bounds. Pairs are deduplicated, seeds first, so a seed is never
    /// lost to a lattice duplicate.
    /// </summary>
    /// <param name="profile">The device whose grid the pairs come from.</param>
    /// <param name="junction">The class whose bounds frame the lattice; <see cref="JunctionClass.Bass"/> by default.</param>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> or <paramref name="junction"/> is null.</exception>
    public static IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> BassPairs(
        DeviceProfile profile, JunctionClass? junction = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        junction ??= JunctionClass.Bass;

        var pairs = new List<(FilterSetting SubLp, FilterSetting MbHp)>();
        var seen = new HashSet<(CrossoverFilterFamily, int, double, CrossoverFilterFamily, int, double)>();

        void Add((FilterSetting SubLp, FilterSetting MbHp) pair)
        {
            var key = (pair.SubLp.Family, pair.SubLp.SlopeDbPerOctave, pair.SubLp.FrequencyHz,
                pair.MbHp.Family, pair.MbHp.SlopeDbPerOctave, pair.MbHp.FrequencyHz);
            if (seen.Add(key))
            {
                pairs.Add(pair);
            }
        }

        foreach ((FilterSetting subLp, FilterSetting mbHp) in BassSeeds(profile))
        {
            Add((subLp, mbHp));
        }

        IReadOnlyList<FilterSetting> lowPasses = Lattice(profile, junction.LowPassBounds);
        IReadOnlyList<FilterSetting> highPasses = Lattice(profile, junction.HighPassBounds);
        foreach (FilterSetting subLp in lowPasses)
        {
            foreach (FilterSetting mbHp in highPasses)
            {
                Add((subLp, mbHp));
            }
        }

        return Array.AsReadOnly(pairs.ToArray());
    }

    /// <summary>
    /// The refinement around <paramref name="pair"/> (Req. 15.1): the same families and slopes with each corner moved by
    /// exactly ±1/12 octave — 80 Hz gives 75.51 Hz and 84.76 Hz, the neighbours the design asks for — snapped to the
    /// device's step and kept inside the class's own bounds. The pair itself comes back too, so the result always holds
    /// the point it refines.
    /// </summary>
    /// <param name="profile">The device whose grid the refinement lands on.</param>
    /// <param name="pair">The lattice pair to refine.</param>
    /// <param name="bounds">The class's corner window, in Hz; a neighbour outside it is dropped. The bass class by
    /// default.</param>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    public static IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> Refine(
        DeviceProfile profile,
        (FilterSetting SubLp, FilterSetting MbHp) pair,
        (double Lo, double Hi)? bounds = null)
    {
        ArgumentNullException.ThrowIfNull(profile);

        // Each edge is refined inside ITS OWN window. The two windows differ (the bass low-pass reaches 200 Hz while the
        // midbass high-pass stops at 125 Hz), and one shared window would either refuse every low-pass above the high-pass
        // ceiling — the pair would never be refined — or let a high-pass above its own ceiling through.
        (double lowPassLo, double lowPassHi) = bounds ?? JunctionClass.Bass.LowPassBounds;
        (double highPassLo, double highPassHi) = bounds ?? JunctionClass.Bass.HighPassBounds;

        // Exactly ±1/12 octave: one step of the refinement, not half of it. Dividing by two here was the defect the audit
        // found — it produced ±1/24 octave neighbours (77.72 and 82.34 Hz from 80 Hz) instead of the design's pair.
        double span = Math.Pow(2.0, RefineOctaves);
        var refined = new List<(FilterSetting SubLp, FilterSetting MbHp)>();
        var seen = new HashSet<(CrossoverFilterFamily, int, double, CrossoverFilterFamily, int, double)>();
        foreach (double subScale in new[] { 1.0, span, 1.0 / span })
        {
            foreach (double midScale in new[] { 1.0, span, 1.0 / span })
            {
                FilterSetting? sub = Move(profile, pair.SubLp, subScale, lowPassLo, lowPassHi);
                FilterSetting? mid = Move(profile, pair.MbHp, midScale, highPassLo, highPassHi);
                if (sub is null || mid is null)
                {
                    continue;
                }

                var key = (sub.Family, sub.SlopeDbPerOctave, sub.FrequencyHz,
                    mid.Family, mid.SlopeDbPerOctave, mid.FrequencyHz);
                if (seen.Add(key))
                {
                    refined.Add((sub, mid));
                }
            }
        }

        return Array.AsReadOnly(refined.ToArray());
    }

    /// <summary>
    /// True when <paramref name="filter"/>'s family and slope are offered together by the profile (Req. 15.1). The tuner
    /// receives families and slopes as two separate lists, so it can propose a combination the device does not have — a
    /// profile with Butterworth 12/24 and Linkwitz-Riley 24 must never let Linkwitz-Riley 12 through. This is the check
    /// that keeps the association the two lists lose.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static bool IsOfferedBy(DeviceProfile profile, FilterSetting filter)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(filter);

        foreach (FilterFamilySlopes entry in profile.Grid.Filters)
        {
            if (entry.Family == filter.Family)
            {
                return entry.Slopes.Contains(filter.SlopeDbPerOctave);
            }
        }

        return false;
    }

    /// <summary>
    /// The options the junction tuner runs with for this device (Req. 15.1), one entry per SET of family/slope pairs the
    /// device really offers — every family carrying only its OWN slopes. The tuner reads families and slopes as two flat
    /// lists, so a single call can only be honest when all the families it names share the same slope list; joining them in
    /// one call is what either lost the slopes a family alone offers (an intersection) or let a family borrow a slope it
    /// does not have (a union). Each entry here is run on its own and the results are merged by the caller, so no offered
    /// combination is lost and no unoffered one is invented.
    /// </summary>
    /// <param name="profile">The device whose families and slopes the tuner may use.</param>
    /// <param name="lowHz">The corner window's low edge, in Hz.</param>
    /// <param name="highHz">The corner window's high edge, in Hz.</param>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    public static IReadOnlyList<JunctionTuneOptions> TuneOptionGroups(DeviceProfile profile, double lowHz, double highHz)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var familiesBySlopes = new List<(int[] Slopes, List<CrossoverFilterFamily> Families)>();
        foreach (FilterFamilySlopes entry in profile.Grid.Filters)
        {
            int[] slopes = entry.Slopes.Distinct().Order().ToArray();
            if (slopes.Length == 0)
            {
                continue;
            }

            int existing = familiesBySlopes.FindIndex(grouped => grouped.Slopes.AsSpan().SequenceEqual(slopes));
            if (existing < 0)
            {
                familiesBySlopes.Add((slopes, new List<CrossoverFilterFamily> { entry.Family }));
            }
            else
            {
                familiesBySlopes[existing].Families.Add(entry.Family);
            }
        }

        var result = new JunctionTuneOptions[familiesBySlopes.Count];
        for (int i = 0; i < familiesBySlopes.Count; i++)
        {
            (int[] slopes, List<CrossoverFilterFamily> families) = familiesBySlopes[i];
            result[i] = new JunctionTuneOptions(
                Families: families.Distinct().ToArray(),
                Slopes: slopes,
                MinCrossoverHz: lowHz,
                MaxCrossoverHz: highHz,
                IndependentSlopes: true,
                ProcessorSampleRateHz: profile.Grid.ProcessorSampleRateHz);
        }

        return Array.AsReadOnly(result);
    }

    /// <summary>
    /// The slopes the profile offers for one family, ascending; empty when the family is not on the device at all
    /// (Req. 15.1). A caller that needs a real pair of edges — the auto-setup's window, the tuner's proposal — reads this
    /// instead of the flat union of every slope, which loses the family it belongs to.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    public static IReadOnlyList<int> SlopesOf(DeviceProfile profile, CrossoverFilterFamily family)
    {
        ArgumentNullException.ThrowIfNull(profile);

        foreach (FilterFamilySlopes entry in profile.Grid.Filters)
        {
            if (entry.Family == family)
            {
                return Array.AsReadOnly(entry.Slopes.ToArray());
            }
        }

        return Array.Empty<int>();
    }

    /// <summary>
    /// The options the auto-setup's window resolution runs with for this device (Req. 15.1): the profile's families, the
    /// junction bounds and the profile's own processor sample rate.
    /// </summary>
    /// <param name="profile">The device whose families the window resolution may use.</param>
    /// <param name="sampleRateHz">The measurement's rate, which bounds where the drivers were read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    public static CrossoverAutoSetupOptions AutoSetupOptions(DeviceProfile profile, double sampleRateHz)
    {
        ArgumentNullException.ThrowIfNull(profile);

        IReadOnlyList<CrossoverFilterFamily> families = profile.Grid.Filters
            .Select(entry => entry.Family)
            .Distinct()
            .ToArray();

        return new CrossoverAutoSetupOptions(
            Families: families,
            MinCrossoverHz: 20.0,
            MaxCrossoverHz: Math.Min(20_000.0, sampleRateHz * 0.49),
            IndependentSlopes: true,
            SampleRateHz: sampleRateHz,
            ProcessorSampleRateHz: profile.Grid.ProcessorSampleRateHz);
    }

    // A refined corner is re-checked against the device AND the class's window, so a neighbour of the lattice lands on the
    // profile's step rather than on a fractional frequency the DSP cannot dial, and never wanders out of the junction it
    // belongs to (Req. 15.1, 15.13). The canonical value CheckFilter returns is what comes back.
    private static FilterSetting? Move(
        DeviceProfile profile, FilterSetting filter, double scale, double lowHz, double highHz)
    {
        FilterSetting candidate = scale == 1.0
            ? filter
            : filter with { FrequencyHz = filter.FrequencyHz * scale };

        GridResult<FilterSetting> moved = profile.Grid.CheckFilter(candidate);
        if (!moved.IsAccepted)
        {
            return null;
        }

        double movedHz = moved.Value.FrequencyHz;
        return movedHz >= lowHz - 1e-9 && movedHz <= highHz + 1e-9 ? moved.Value : null;
    }

    private static FilterSetting? Accept(
        DeviceProfile profile, CrossoverFilterFamily family, int slope, double frequencyHz)
    {
        GridResult<FilterSetting> checkedFilter = profile.Grid.CheckFilter(new(family, slope, frequencyHz));
        return checkedFilter.IsAccepted ? checkedFilter.Value : null;
    }
}
