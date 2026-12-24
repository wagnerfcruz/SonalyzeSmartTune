using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// Levels the project's variants for A/B listening (Req. 23.4, 25.6): each variant's level is the 1/f reading over 100 Hz–10 kHz,
/// the median over the microphone points; the best three are selected FIRST, in the project's own ranking; and only then is the
/// trim computed — the profile's gain step quantised towards the quietest OF THOSE THREE, cut only.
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
        foreach (VariantDocument variant in inputs.Variants)
        {
            var pointLevels = new List<double>();
            foreach (string point in Points(plants))
            {
                double? level = VariantLevel(inputs, variant, plants, point);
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

        // The spec's own ranking decides WHICH three are heard before any trim is computed: the project's own variant order,
        // which the wizard writes best first (Req. 23.4, 25.6). Ranking by raw volume or by the resulting trim would pick the
        // three loudest — or the three already quiet — instead of the three best. The order is stable: the same project always
        // yields the same three, and equal levels are only ever chosen by their position, never by a trim that does not exist
        // yet (Req. 25.4).
        IReadOnlyList<(VariantDocument Variant, double LevelDb)> shown = levels
            .Take(ShownVariants)
            .ToArray();

        // The quietest is the quietest OF THOSE THREE, so the reference the listener hears always exists in the set and its
        // trim is exactly 0 dB — it is never a variant that the cut would have dropped from the panel.
        double quietest = shown.Min(entry => entry.LevelDb);
        var levelled = new List<AbVariant>(shown.Count);
        foreach ((VariantDocument variant, double levelDb) in shown)
        {
            double wanted = quietest - levelDb;
            double trim = Quantize(variant, wanted, inputs.Profile.Grid, out bool clamped);
            double residual = Math.Abs((levelDb + trim) - quietest);
            levelled.Add(new AbVariant(variant.Id, variant.Name, variant.BaseConfigVersionId, levelDb, trim, residual, clamped));
        }

        // The order the panel shows preserves the selection's own order (best first), which keeps the A/B's ranking rather
        // than re-sorting by the cut it computed. The three leave with their ids attached.
        return Array.AsReadOnly(levelled.ToArray());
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
    /// level over the levelling band. Null when the point lacks a channel of the variant, or a capture that covers the band.
    /// </summary>
    private static double? VariantLevel(
        VerificationInputs inputs,
        VariantDocument variant,
        IReadOnlyList<ChannelPlant> plants,
        string point)
    {
        // A variant whose EQ or filters are unknown has no level to match by.
        if (!variant.Channels.All(SumPredictor.IsChainDeclared))
        {
            return null;
        }

        DeviceProfile profile = inputs.Profile;
        var chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal);
        foreach (ChannelConfig config in variant.Channels)
        {
            // The channel's ROLE decides where its rotation is stated: a subwoofer at its LOW-pass, every other way at its
            // high-pass (Req. 12.7). Without it a variant's subwoofer had its rotation read at the subsonic corner, and the
            // A/B level would describe a different phase than the report's own sum.
            chains[config.ChannelId] = SumPredictor.ChainOf(config, profile, inputs.RoleOf(config.ChannelId));
        }

        var members = variant.Channels.Select(config => config.ChannelId).ToArray();
        PredictedSum? sum = SumPredictor.Sum(profile, plants, chains, members, point);

        if (sum is null)
        {
            return null;
        }

        // A bin a way was never swept at is not a quiet bin: a level with a gap in it is not the level the ear will hear.
        foreach (string channelId in members)
        {
            Func<double, bool> evidence = VerificationService.EvidenceOf(
                plants, chains[channelId], channelId, point, profile);
            if (sum.Spectrum.FrequenciesHz.Any(hz => hz is >= BandLevel.LowHz and <= BandLevel.HighHz && !evidence(hz)))
            {
                return null;
            }
        }

        // The sum is read on the verification's shared grid, which spans the whole levelling band.
        return BandLevel.OneOverFLevelDb(sum.Spectrum);
    }

    private static IEnumerable<string> Points(IReadOnlyList<ChannelPlant> plants) =>
        plants.Select(plant => plant.PointId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
}