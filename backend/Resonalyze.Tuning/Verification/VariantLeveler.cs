using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// Levels the project's variants for A/B listening (Req. 23.4, 25.6): each variant's level is the 1/f reading over 100 Hz–10 kHz,
/// the median over the microphone points; the trim is the profile's gain step quantised towards the quietest variant and is
/// cut only; and the best three are shown, always.
/// </summary>
/// <remarks>
/// The quantisation is what makes the A/B honest: two variants whose trims differ by less than the step cannot be dialled
/// apart on the DSP, and the residual the report publishes is exactly the difference that quantisation leaves. When the cut a
/// variant needs is deeper than the profile's gain range allows, the trim stops at the floor and the report says the residual
/// could not be met rather than publishing a number that hides it.
/// </remarks>
public static class VariantLeveler
{
    /// <summary>How many variants the A/B always shows (Req. 25.6).</summary>
    public const int ShownVariants = 3;

    /// <summary>
    /// Levels the project's variants and returns the best <see cref="ShownVariants"/>, best first. Empty when the project has
    /// no variant or no variant could be read at the points it was captured at.
    /// </summary>
    /// <param name="inputs">The round's plants, the profile and the project's variants.</param>
    /// <param name="plants">The round's plants, as <see cref="SumPredictor.Plants"/> read them.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<AbVariant> Level(VerificationInputs inputs, IReadOnlyList<ChannelPlant> plants)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(plants);

        if (inputs.Variants.Count == 0 || plants.Count == 0)
        {
            return Array.Empty<AbVariant>();
        }

        // Every variant gets its level at every point the project measured, and the variant's own level is the median over
        // those points: one point's seat dip must not decide an A/B.
        var levels = new List<(VariantDocument Variant, double LevelDb)>();
        foreach (VariantDocument variant in inputs.Variants.OrderBy(v => v.Id, StringComparer.Ordinal))
        {
            var pointLevels = new List<double>();
            foreach (string point in Points(plants))
            {
                double? level = VariantLevel(inputs.Profile, variant, plants, point);
                if (level is { } value)
                {
                    pointLevels.Add(value);
                }
            }

            double median = BandLevel.Median(pointLevels);
            if (double.IsFinite(median))
            {
                levels.Add((variant, median));
            }
        }

        if (levels.Count == 0)
        {
            return Array.Empty<AbVariant>();
        }

        double quietest = levels.Min(entry => entry.LevelDb);
        var levelled = new List<AbVariant>(levels.Count);
        foreach ((VariantDocument variant, double levelDb) in levels)
        {
            double wanted = quietest - levelDb;
            double trim = Quantize(variant, wanted, inputs.Profile.Grid, out bool clamped);
            double residual = Math.Abs((levelDb + trim) - quietest);
            levelled.Add(new AbVariant(variant.Id, variant.Name, variant.BaseConfigVersionId, levelDb, trim, residual, clamped));
        }

        // The order the panel shows: the least cut first, then the id, so two identical variants never swap places between
        // two runs (Req. 25.4).
        return Array.AsReadOnly(levelled
            .OrderBy(variant => variant.TrimDb)
            .ThenBy(variant => variant.VariantId, StringComparer.Ordinal)
            .Take(ShownVariants)
            .ToArray());
    }

    /// <summary>
    /// The trim a variant at <paramref name="levelDb"/> needs to sit at <paramref name="quietestLevelDb"/>: the wanted cut
    /// quantised on the profile's gain step, clamped to the range's floor. <paramref name="clamped"/> is true when the floor
    /// was reached, so the caller publishes the residual it really has instead of the one the step alone would give.
    /// </summary>
    /// <param name="variant">The variant being levelled.</param>
    /// <param name="wantedCutDb">The exact cut wanted, in dB (≤ 0).</param>
    /// <param name="grid">The device grid whose gain step and range the trim obeys.</param>
    /// <param name="clamped">True when the range's floor cut the trim short.</param>
    internal static double Quantize(VariantDocument variant, double wantedCutDb, DeviceGrid grid, out bool clamped)
    {
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentNullException.ThrowIfNull(grid);

        // Only a cut is a valid levelling: a variant quieter than the quietest would need a boost to reach it, and the
        // method never boosts a variant for an A/B (Req. 23.4). A non-finite want reads as no cut.
        double wanted = double.IsFinite(wantedCutDb) ? Math.Min(0.0, wantedCutDb) : 0.0;
        double quantised = grid.QuantizeGainDb(wanted);

        // QuantizeGainDb already clamps into the range; the flag is read from whether the wanted cut went past the floor.
        clamped = wanted < grid.Gain.MinDb - 1e-9;
        return Math.Min(0.0, quantised);
    }

    /// <summary>
    /// One variant's level at one point: every channel simulated through the variant's own chain, summed, and read as its 1/f
    /// level over the levelling band. Null when the point carries no channel of the variant.
    /// </summary>
    private static double? VariantLevel(
        DeviceProfile profile,
        VariantDocument variant,
        IReadOnlyList<ChannelPlant> plants,
        string point)
    {
        var chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal);
        foreach (ChannelConfig config in variant.Channels)
        {
            chains[config.ChannelId] = SumPredictor.ChainOf(config, profile);
        }

        var members = variant.Channels.Select(config => config.ChannelId).ToArray();
        PredictedSum? sum = SumPredictor.Sum(profile, plants, chains, members, point);

        if (sum is null)
        {
            return null;
        }

        // The sum is read on the verification's shared grid, which spans the whole levelling band.
        return BandLevel.OneOverFLevelDb(sum.Spectrum);
    }

    private static IEnumerable<string> Points(IReadOnlyList<ChannelPlant> plants) =>
        plants.Select(plant => plant.PointId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
}