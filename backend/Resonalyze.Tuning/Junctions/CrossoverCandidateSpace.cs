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
            double snapped = profile.Grid.QuantizeFrequencyHz(hz);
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
    /// The refinement around <paramref name="pair"/>: the same families and slopes with each corner moved by
    /// ±1/12 octave, snapped to the device and deduplicated against the pair itself (Req. 15.1).
    /// </summary>
    /// <param name="profile">The device whose grid the refinement lands on.</param>
    /// <param name="pair">The lattice pair to refine.</param>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    public static IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> Refine(
        DeviceProfile profile, (FilterSetting SubLp, FilterSetting MbHp) pair)
    {
        ArgumentNullException.ThrowIfNull(profile);

        double span = Math.Pow(2.0, RefineOctaves / 2.0);
        var refined = new List<(FilterSetting SubLp, FilterSetting MbHp)>();
        var seen = new HashSet<(CrossoverFilterFamily, int, double, CrossoverFilterFamily, int, double)>();
        foreach (double subScale in new[] { 1.0, span, 1.0 / span })
        {
            foreach (double midScale in new[] { 1.0, span, 1.0 / span })
            {
                FilterSetting? sub = Move(profile, pair.SubLp, subScale);
                FilterSetting? mid = Move(profile, pair.MbHp, midScale);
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
    /// The options the junction tuner runs with for this device (Req. 15.1): the profile's families, its slopes and 192 kHz.
    /// The tuner writes one crossover for every side, so the sides are kept alike.
    /// </summary>
    /// <param name="profile">The device whose families and slopes the tuner may use.</param>
    /// <param name="lowHz">The corner window's low edge, in Hz.</param>
    /// <param name="highHz">The corner window's high edge, in Hz.</param>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    public static JunctionTuneOptions TuneOptions(DeviceProfile profile, double lowHz, double highHz)
    {
        ArgumentNullException.ThrowIfNull(profile);

        IReadOnlyList<CrossoverFilterFamily> families = profile.Grid.Filters
            .Select(entry => entry.Family)
            .Distinct()
            .ToArray();
        int[] slopes = profile.Grid.Filters
            .SelectMany(entry => entry.Slopes)
            .Distinct()
            .Order()
            .ToArray();

        return new JunctionTuneOptions(
            Families: families,
            Slopes: slopes,
            MinCrossoverHz: lowHz,
            MaxCrossoverHz: highHz,
            IndependentSlopes: true,
            ProcessorSampleRateHz: ProcessorSampleRateHz);
    }

    /// <summary>
    /// The options the auto-setup's window resolution runs with for this device (Req. 15.1): the profile's families, the
    /// junction bounds and 192 kHz.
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
            ProcessorSampleRateHz: ProcessorSampleRateHz);
    }

    // A refined corner is re-checked against the device, so a neighbour of the lattice lands on the profile's step rather
    // than on a fractional frequency the DSP cannot dial (Req. 15.1, 15.13).
    private static FilterSetting? Move(DeviceProfile profile, FilterSetting filter, double scale)
    {
        if (scale == 1.0)
        {
            return profile.Grid.CheckFilter(filter).IsAccepted ? filter : null;
        }

        GridResult<FilterSetting> moved = profile.Grid.CheckFilter(
            filter with { FrequencyHz = filter.FrequencyHz * scale });
        return moved.IsAccepted ? moved.Value : null;
    }

    private static FilterSetting? Accept(
        DeviceProfile profile, CrossoverFilterFamily family, int slope, double frequencyHz)
    {
        GridResult<FilterSetting> checkedFilter = profile.Grid.CheckFilter(new(family, slope, frequencyHz));
        return checkedFilter.IsAccepted ? checkedFilter.Value : null;
    }
}
