using System.Globalization;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Verification;

namespace Resonalyze.Tuning.Perceptual;

/// <summary>
/// One preset the caller wants in a blind session, before it gets a token: the real preset and, when the T18 levelling
/// already ran, the trim and the residual it computed.
/// </summary>
/// <param name="Kind">Whether <paramref name="PresetId"/> names a configuration version or a variant.</param>
/// <param name="PresetId">The id of the configuration version or variant.</param>
/// <param name="AppliedConfigVersionId">The configuration version the preset puts on the DSP; empty when the caller does
/// not know it yet and the planner must derive it from the project.</param>
/// <param name="TrimDb">The levelling cut, in dB; null when the preset was not levelled.</param>
/// <param name="ResidualDb">The residual difference after the trim, in dB; null when not levelled.</param>
/// <param name="TrimClamped">True when the cut hit the gain floor.</param>
public sealed record PerceptualPresetCandidate(
    PerceptualPresetKind Kind,
    string PresetId,
    string AppliedConfigVersionId,
    double? TrimDb = null,
    double? ResidualDb = null,
    bool TrimClamped = false);

/// <summary>
/// Builds the blind listening order of a session (T26): the presets are shuffled with a seed the caller can fix, and each
/// one leaves with an opaque token — "A", "B", "C"… — in the order it will be heard. The mapping from token to preset stays
/// inside the document until the session is revealed, so nothing the UI shows while the session is open names a preset.
/// </summary>
/// <remarks>
/// The shuffle uses its own small generator instead of <see cref="Random"/>, whose seeded sequence .NET does not promise
/// to keep across versions: a seed recorded in a project must propose the same order when the project is opened again,
/// years later, on another machine. The tokens are assigned by listening position, never by preset, so a token leaks
/// nothing about which configuration is which.
/// </remarks>
public static class PerceptualBlindPlanner
{
    /// <summary>The number of distinct tokens, from "A" to "Z".</summary>
    public const int MaxPresets = 26;

    /// <summary>
    /// Plans the session's presets in a random order with opaque tokens.
    /// </summary>
    /// <param name="candidates">The presets to hear, one per distinct preset.</param>
    /// <param name="seed">The seed to shuffle with; a fresh one is drawn when null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="candidates"/> is null or holds a null item.</exception>
    /// <exception cref="ArgumentException">There are no presets, more than <see cref="MaxPresets"/>, or the same preset or
    /// applied version appears twice; the message is in Portuguese.</exception>
    public static PerceptualPlan Plan(IReadOnlyList<PerceptualPresetCandidate> candidates, int? seed = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        if (candidates.Count == 0)
        {
            throw new ArgumentException("A sessão cega precisa de pelo menos um preset.", nameof(candidates));
        }

        if (candidates.Count > MaxPresets)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"A sessão cega aceita no máximo {MaxPresets} presets, um por token de A a Z."),
                nameof(candidates));
        }

        var presets = new HashSet<string>(StringComparer.Ordinal);
        foreach (PerceptualPresetCandidate candidate in candidates)
        {
            ArgumentNullException.ThrowIfNull(candidate, nameof(candidates));
            if (string.IsNullOrWhiteSpace(candidate.PresetId))
            {
                throw new ArgumentException("Todo preset da sessão precisa de um identificador.", nameof(candidates));
            }

            // Two presets may well apply the SAME configuration version — the A/B variants of T18 are usually built on one
            // base — so only the preset itself has to be distinct. What the listener hears is the preset, not the version
            // it starts from.
            if (!presets.Add(PresetKey(candidate.Kind, candidate.PresetId)))
            {
                throw new ArgumentException(
                    $"O preset '{candidate.PresetId}' aparece mais de uma vez na sessão cega.", nameof(candidates));
            }
        }

        int resolvedSeed = seed ?? FreshSeed();
        int[] order = ShuffledOrder(candidates.Count, resolvedSeed);
        var entries = new List<PerceptualPresetEntry>(candidates.Count);
        for (int position = 0; position < order.Length; position++)
        {
            PerceptualPresetCandidate candidate = candidates[order[position]];
            entries.Add(new PerceptualPresetEntry(
                TokenFor(position),
                candidate.Kind,
                candidate.PresetId,
                candidate.AppliedConfigVersionId,
                candidate.TrimDb,
                candidate.ResidualDb,
                candidate.TrimClamped,
                position));
        }

        return new PerceptualPlan(resolvedSeed, Array.AsReadOnly(entries.ToArray()));
    }

    /// <summary>
    /// Plans the session from the A/B levelling of T18: each <see cref="AbVariant"/> arrives with the trim and residual the
    /// levelling computed, and the variant's base version is what the preset applies.
    /// </summary>
    /// <param name="variants">The levelled variants, best first.</param>
    /// <param name="seed">The seed to shuffle with; a fresh one is drawn when null.</param>
    /// <exception cref="ArgumentException">There are no variants, or the same variant appears twice.</exception>
    public static PerceptualPlan PlanFromLevelled(IReadOnlyList<AbVariant> variants, int? seed = null)
    {
        ArgumentNullException.ThrowIfNull(variants);

        var candidates = new List<PerceptualPresetCandidate>(variants.Count);
        foreach (AbVariant variant in variants)
        {
            ArgumentNullException.ThrowIfNull(variant, nameof(variants));
            candidates.Add(new PerceptualPresetCandidate(
                PerceptualPresetKind.Variant,
                variant.VariantId,
                variant.BaseConfigVersionId,
                variant.TrimDb,
                variant.ResidualDb,
                variant.Clamped));
        }

        return Plan(candidates, seed);
    }

    /// <summary>The token of the preset heard in <paramref name="position"/>: "A" for 0, "B" for 1, …</summary>
    /// <exception cref="ArgumentOutOfRangeException">The position is negative or past <see cref="MaxPresets"/>.</exception>
    public static string TokenFor(int position)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        if (position >= MaxPresets)
        {
            throw new ArgumentOutOfRangeException(
                nameof(position), position, $"A sessão cega aceita no máximo {MaxPresets} presets.");
        }

        return ((char)('A' + position)).ToString();
    }

    /// <summary>The seed as the document stores it: eight lowercase hexadecimal digits.</summary>
    public static string FormatSeed(int seed) => seed.ToString("x8", CultureInfo.InvariantCulture);

    /// <summary>The seed <paramref name="text"/> holds, or null when it is not a seed this app writes.</summary>
    public static int? ParseSeed(string? text) =>
        text is { Length: 8 } && int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int seed)
            ? seed
            : null;

    // A fresh seed from the clock and the process, never from a global generator two sessions could share.
    private static int FreshSeed() =>
        unchecked((int)(DateTime.UtcNow.Ticks ^ Environment.CurrentManagedThreadId * 0x9E3779B1u));

    // Fisher–Yates over a SplitMix64 stream: every permutation is reachable, and the same seed always gives the same
    // order on every platform and runtime.
    private static int[] ShuffledOrder(int count, int seed)
    {
        var order = new int[count];
        for (int i = 0; i < count; i++)
        {
            order[i] = i;
        }

        ulong state = unchecked((ulong)(uint)seed * 0x9E3779B97F4A7C15UL + 0x6A09E667F3BCC909UL);
        for (int i = count - 1; i > 0; i--)
        {
            state = Next(state);
            int j = (int)(Next(state) % (ulong)(i + 1));
            (order[i], order[j]) = (order[j], order[i]);
        }

        return order;
    }

    private static ulong Next(ulong state)
    {
        state += 0x9E3779B97F4A7C15UL;
        ulong z = state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    private static string PresetKey(PerceptualPresetKind kind, string id) =>
        string.Create(CultureInfo.InvariantCulture, $"{kind}:{id}");
}

/// <summary>The result of planning a blind session: the seed that reproduces the order and the presets with their
/// tokens.</summary>
/// <param name="Seed">The seed, as drawn or as given.</param>
/// <param name="Presets">The presets in the proposed listening order, each with its token.</param>
public sealed record PerceptualPlan(int Seed, IReadOnlyList<PerceptualPresetEntry> Presets)
{
    /// <summary>The seed as the document stores it.</summary>
    public string SeedText => PerceptualBlindPlanner.FormatSeed(Seed);
}
