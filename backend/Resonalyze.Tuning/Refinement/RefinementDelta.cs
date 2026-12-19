using System.Globalization;
using System.Text.Json.Serialization;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Refinement;

/// <summary>
/// Which of the four candidates of T23 a delta came from. Stored and exchanged as text.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RefinementDeltaKind>))]
public enum RefinementDeltaKind
{
    /// <summary>The preset as it is: the delta changes nothing and reproduces A exactly.</summary>
    Unchanged = 0,

    /// <summary>A retime only: delays, polarity and level, with no EQ and no crossover moved.</summary>
    Retime = 1,

    /// <summary>A contained adjustment: a bounded number of EQ and alignment changes.</summary>
    Minimal = 2,

    /// <summary>A wider alternative: crossovers, EQ and alignment changed together, inside the profile and the envelope.</summary>
    Structural = 3
}

/// <summary>One member of the DSP configuration a delta moves (T23.1). Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RefinementChangeKind>))]
public enum RefinementChangeKind
{
    Delay = 0,
    Polarity = 1,
    Gain = 2,
    HighPass = 3,
    LowPass = 4,
    Rotation = 5,
    AllPass = 6,
    PeqBand = 7
}

/// <summary>
/// One member of one channel that a delta moves (T23.1), with both sides in Portuguese so the user can read what the
/// delta does before applying it. The numbers inside the texts are written with <see cref="PtBr"/>, never with the
/// machine's culture.
/// </summary>
/// <param name="ChannelId">The channel the change belongs to.</param>
/// <param name="Kind">Which member moved.</param>
/// <param name="Before">The value the base revision dials, in Portuguese.</param>
/// <param name="After">The value the candidate dials, in Portuguese.</param>
public sealed record RefinementChange(
    string ChannelId,
    RefinementChangeKind Kind,
    string Before,
    string After);

/// <summary>The stable codes a refused refinement answers with (T23.1).</summary>
public static class RefinementCodes
{
    /// <summary>The delta was computed against another revision, or over settings that have since changed.</summary>
    public const string StaleBaseCode = "REFINEMENT_STALE_BASE";

    /// <summary>The write would land in slot A, which is the backup and is never overwritten.</summary>
    public const string SlotAProtectedCode = "REFINEMENT_SLOT_A_PROTECTED";

    /// <summary>The predicted A and the measured A diverge past the verification's tolerance.</summary>
    public const string DivergentBaseCode = "REFINEMENT_BASE_DIVERGENT";

    /// <summary>The delta names a channel the base revision does not have, or drops one it has.</summary>
    public const string ChannelSetMismatchCode = "REFINEMENT_CHANNEL_SET_MISMATCH";

    /// <summary>Nothing to apply: the candidate is A itself.</summary>
    public const string NoChangeCode = "REFINEMENT_NO_CHANGE";

    /// <summary>The requested memory is not one this flow writes.</summary>
    public const string InvalidSlotCode = "REFINEMENT_INVALID_SLOT";
}

/// <summary>A refused refinement operation, with its stable code and the reason in Portuguese.</summary>
public sealed class RefinementRefusal : Exception
{
    /// <summary>A refusal with its code and the reason in Portuguese.</summary>
    /// <param name="code">One of <see cref="RefinementCodes"/>.</param>
    /// <param name="message">The reason, in Portuguese.</param>
    public RefinementRefusal(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>The stable English code, e.g. <see cref="RefinementCodes.StaleBaseCode"/>.</summary>
    public string Code { get; }
}

/// <summary>
/// One candidate's delta over a base revision (T23.1): the exact settings the candidate would dial, the revision it was
/// computed against, and the members it moves. The delta carries the resulting channel settings rather than a patch of
/// differences, so applying it is a replacement and never a re-interpretation — and so T25 can export exactly what was
/// accepted.
/// </summary>
/// <remarks>
/// Two invariants are structural, not conventions:
/// <list type="bullet">
/// <item>An empty delta (<see cref="IsEmpty"/>) dials the base revision's settings unchanged and fingerprints the same,
/// so applying it reproduces A exactly.</item>
/// <item>A delta is bound to <see cref="Base"/> by id AND fingerprint. Applying it over another revision, or over the
/// same revision whose settings have changed, is refused with <see cref="RefinementCodes.StaleBaseCode"/>.</item>
/// </list>
/// </remarks>
/// <param name="DeltaId">The delta's id, unique within the refinement session.</param>
/// <param name="Kind">Which of the four candidates produced it.</param>
/// <param name="Base">The revision the delta was computed against.</param>
/// <param name="Fingerprint">The <see cref="RefinementFingerprint"/> of <paramref name="Channels"/>.</param>
/// <param name="Channels">The settings the candidate dials, in the base revision's channel order.</param>
/// <param name="Changes">The members the candidate moves, in channel and member order; empty for an empty delta.</param>
/// <param name="Summary">What the candidate does, in Portuguese.</param>
public sealed record RefinementDelta(
    string DeltaId,
    RefinementDeltaKind Kind,
    RefinementRevision Base,
    string Fingerprint,
    IReadOnlyList<ChannelConfig> Channels,
    IReadOnlyList<RefinementChange> Changes,
    string Summary)
{
    /// <summary>The empty delta of <paramref name="baseRevision"/>: the settings that came in, unchanged.</summary>
    /// <param name="baseRevision">The revision the delta is computed against.</param>
    /// <param name="channels">The revision's settings.</param>
    /// <param name="deltaId">The delta's id; "delta-a" when null.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static RefinementDelta Unchanged(
        RefinementRevision baseRevision, IReadOnlyList<ChannelConfig> channels, string? deltaId = null)
    {
        ArgumentNullException.ThrowIfNull(baseRevision);
        ArgumentNullException.ThrowIfNull(channels);

        ChannelConfig[] copy = Copy(channels);
        return new RefinementDelta(
            string.IsNullOrWhiteSpace(deltaId) ? "delta-a" : deltaId.Trim(),
            RefinementDeltaKind.Unchanged,
            baseRevision,
            RefinementFingerprint.Of(copy),
            Array.AsReadOnly(copy),
            Array.Empty<RefinementChange>(),
            "Nenhuma mudança: o preset atual é reproduzido exatamente.");
    }

    /// <summary>
    /// The delta that turns <paramref name="baseRevision"/> into <paramref name="candidate"/>: its channel set must match
    /// the revision's exactly, and its fingerprint and change list are derived here, never trusted from the caller.
    /// </summary>
    /// <param name="deltaId">The delta's id.</param>
    /// <param name="kind">Which candidate produced it.</param>
    /// <param name="baseRevision">The revision it is computed against.</param>
    /// <param name="baseChannels">The revision's settings.</param>
    /// <param name="candidate">The settings the candidate dials.</param>
    /// <param name="summary">What the candidate does, in Portuguese.</param>
    /// <exception cref="RefinementRefusal">The channel sets differ.</exception>
    public static RefinementDelta Create(
        string deltaId,
        RefinementDeltaKind kind,
        RefinementRevision baseRevision,
        IReadOnlyList<ChannelConfig> baseChannels,
        IReadOnlyList<ChannelConfig> candidate,
        string summary)
    {
        ArgumentNullException.ThrowIfNull(baseRevision);
        ArgumentNullException.ThrowIfNull(baseChannels);
        ArgumentNullException.ThrowIfNull(candidate);

        ChannelConfig[] baseCopy = Copy(baseChannels);
        ChannelConfig[] candidateCopy = Copy(candidate);
        if (baseCopy.Length != candidateCopy.Length)
        {
            throw new RefinementRefusal(
                RefinementCodes.ChannelSetMismatchCode,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"O candidato tem {candidateCopy.Length} canais e a revisão base tem {baseCopy.Length}: um delta nunca acrescenta nem remove canais."));
        }

        IReadOnlyList<RefinementChange> changes = ChangesBetween(baseCopy, candidateCopy);
        return new RefinementDelta(
            deltaId,
            kind,
            baseRevision,
            RefinementFingerprint.Of(candidateCopy),
            Array.AsReadOnly(candidateCopy),
            changes,
            summary);
    }

    /// <summary>True when the delta dials exactly the base revision's settings: applying it reproduces A.</summary>
    public bool IsEmpty => Changes.Count == 0;

    /// <summary>How many members the delta moves: the number of changes the comparison exposes.</summary>
    public int ChangeCount => Changes.Count;

    /// <summary>
    /// True when this delta can be applied over <paramref name="currentBase"/>: same revision id and same fingerprint.
    /// A delta for another revision, or for the same id over settings that have changed, is stale.
    /// </summary>
    /// <param name="currentBase">The revision the session is on now.</param>
    /// <exception cref="ArgumentNullException"><paramref name="currentBase"/> is null.</exception>
    public bool AppliesOver(RefinementRevision currentBase)
    {
        ArgumentNullException.ThrowIfNull(currentBase);
        return Base.Matches(currentBase);
    }

    /// <summary>
    /// Applies the delta to <paramref name="targetSlot"/>, refusing a stale base, slot A, or a channel set that does not
    /// match the revision it claims to be based on. The returned revision is the candidate's, played from
    /// <paramref name="targetSlot"/>.
    /// </summary>
    /// <param name="currentBase">The revision the session is on now.</param>
    /// <param name="currentChannels">That revision's settings, as the session holds them.</param>
    /// <param name="targetSlot">The memory to write; must be <see cref="RefinementMemorySlot.B"/>.</param>
    /// <param name="revisionId">The new revision's id.</param>
    /// <param name="configVersionId">The configuration version the applied revision describes.</param>
    /// <exception cref="RefinementRefusal">The delta cannot be applied; the code says why.</exception>
    public RefinementRevision Apply(
        RefinementRevision currentBase,
        IReadOnlyList<ChannelConfig> currentChannels,
        RefinementMemorySlot targetSlot,
        string revisionId,
        string configVersionId)
    {
        ArgumentNullException.ThrowIfNull(currentBase);
        ArgumentNullException.ThrowIfNull(currentChannels);

        if (targetSlot == RefinementMemorySlot.A)
        {
            // The base is the backup: writing it would destroy the only copy of the configuration the user measured.
            throw new RefinementRefusal(
                RefinementCodes.SlotAProtectedCode,
                "A memória A é o backup do preset e nunca é sobrescrita. Aplique o delta em outra memória (B).");
        }

        if (targetSlot != RefinementMemorySlot.B)
        {
            throw new RefinementRefusal(
                RefinementCodes.InvalidSlotCode,
                "O refinamento escreve somente na memória B; a memória A permanece como backup.");
        }

        if (!AppliesOver(currentBase))
        {
            throw new RefinementRefusal(
                RefinementCodes.StaleBaseCode,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Este delta foi calculado para a revisão '{Base.RevisionId}' e não pode ser aplicado sobre a revisão atual '{currentBase.RevisionId}'. Gere os candidatos novamente."));
        }

        // The fingerprint proves the delta's revision, but the SETTINGS are what the new revision will dial: a session
        // whose base settings no longer match what the delta saw would silently write a mix of two configurations.
        if (RefinementFingerprint.Of(currentChannels) != currentBase.Fingerprint)
        {
            throw new RefinementRefusal(
                RefinementCodes.StaleBaseCode,
                "As configurações atuais da revisão base não correspondem ao que este delta viu. Gere os candidatos novamente.");
        }

        if (!SameChannelSet(currentChannels, Channels))
        {
            throw new RefinementRefusal(
                RefinementCodes.ChannelSetMismatchCode,
                "O conjunto de canais do delta não corresponde ao da revisão base.");
        }

        return new RefinementRevision(
            revisionId,
            configVersionId,
            Fingerprint,
            targetSlot);
    }

    /// <summary>
    /// The changes that turn <paramref name="before"/> into <paramref name="after"/>, channel by channel and member by
    /// member. A channel present in one list and absent from the other is not a change of a member: it is a different
    /// channel set, and <see cref="Create"/> refuses it before reaching here.
    /// </summary>
    /// <param name="before">The base revision's settings.</param>
    /// <param name="after">The candidate's settings.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<RefinementChange> ChangesBetween(
        IReadOnlyList<ChannelConfig> before, IReadOnlyList<ChannelConfig> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var changes = new List<RefinementChange>();
        foreach (ChannelConfig source in before)
        {
            ChannelConfig? target = after.FirstOrDefault(candidate =>
                string.Equals(candidate.ChannelId, source.ChannelId, StringComparison.Ordinal));
            if (target is null)
            {
                continue;
            }

            if (source.DelayMs != target.DelayMs)
            {
                changes.Add(new RefinementChange(
                    source.ChannelId, RefinementChangeKind.Delay,
                    PtBr.Number(source.DelayMs, 3) + " ms", PtBr.Number(target.DelayMs, 3) + " ms"));
            }

            if (source.Invert != target.Invert)
            {
                changes.Add(new RefinementChange(
                    source.ChannelId, RefinementChangeKind.Polarity,
                    Polarity(source.Invert), Polarity(target.Invert)));
            }

            if (source.GainDb != target.GainDb)
            {
                changes.Add(new RefinementChange(
                    source.ChannelId, RefinementChangeKind.Gain,
                    PtBr.Number(source.GainDb, 2) + " dB", PtBr.Number(target.GainDb, 2) + " dB"));
            }

            if (!Equals(source.HighPass, target.HighPass))
            {
                changes.Add(new RefinementChange(
                    source.ChannelId, RefinementChangeKind.HighPass,
                    Filter(source.HighPass), Filter(target.HighPass)));
            }

            if (!Equals(source.LowPass, target.LowPass))
            {
                changes.Add(new RefinementChange(
                    source.ChannelId, RefinementChangeKind.LowPass,
                    Filter(source.LowPass), Filter(target.LowPass)));
            }

            if (source.RotationDegrees != target.RotationDegrees)
            {
                changes.Add(new RefinementChange(
                    source.ChannelId, RefinementChangeKind.Rotation,
                    Rotation(source.RotationDegrees), Rotation(target.RotationDegrees)));
            }

            if (!Equals(source.AllPass, target.AllPass))
            {
                changes.Add(new RefinementChange(
                    source.ChannelId, RefinementChangeKind.AllPass,
                    AllPass(source.AllPass), AllPass(target.AllPass)));
            }

            if (!SameBank(source.PeqBank, target.PeqBank))
            {
                changes.Add(new RefinementChange(
                    source.ChannelId, RefinementChangeKind.PeqBand,
                    Bank(source.PeqBank), Bank(target.PeqBank)));
            }
        }

        return Array.AsReadOnly(changes.ToArray());
    }

    /// <summary>
    /// True when two settings lists dial exactly the same members, channel for channel. Every member is compared by
    /// value: the PEQ bank is a list instance, which would compare by reference.
    /// </summary>
    /// <param name="left">One list.</param>
    /// <param name="right">The other.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static bool SameSettings(IReadOnlyList<ChannelConfig> left, IReadOnlyList<ChannelConfig> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        if (left.Count != right.Count)
        {
            return false;
        }

        foreach (ChannelConfig config in left)
        {
            ChannelConfig? other = right.FirstOrDefault(candidate =>
                string.Equals(candidate.ChannelId, config.ChannelId, StringComparison.Ordinal));
            if (other is null || !SameChannel(config, other))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameChannelSet(
        IReadOnlyList<ChannelConfig> left, IReadOnlyList<ChannelConfig> right) =>
        left.Count == right.Count &&
        left.All(config => right.Any(other =>
            string.Equals(other.ChannelId, config.ChannelId, StringComparison.Ordinal)));

    private static bool SameChannel(ChannelConfig left, ChannelConfig right) =>
        string.Equals(left.ChannelId, right.ChannelId, StringComparison.Ordinal) &&
        left.DelayMs == right.DelayMs &&
        left.Invert == right.Invert &&
        left.GainDb == right.GainDb &&
        Equals(left.HighPass, right.HighPass) &&
        Equals(left.LowPass, right.LowPass) &&
        left.RotationDegrees == right.RotationDegrees &&
        Equals(left.AllPass, right.AllPass) &&
        left.FiltersDeclared == right.FiltersDeclared &&
        SameBank(left.PeqBank, right.PeqBank);

    private static bool SameBank(DeclaredPeqBank? left, DeclaredPeqBank? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        return left.State == right.State && left.Slots.SequenceEqual(right.Slots);
    }

    private static ChannelConfig[] Copy(IReadOnlyList<ChannelConfig> channels)
    {
        var copy = new ChannelConfig[channels.Count];
        for (int i = 0; i < channels.Count; i++)
        {
            copy[i] = channels[i] ??
                throw new ArgumentException("Uma configuração de canal não pode ser nula.", nameof(channels));
        }

        return copy;
    }

    private static string Polarity(bool invert) => invert ? "invertida (180°)" : "normal (0°)";

    private static string Rotation(double? degrees) =>
        degrees is { } value ? PtBr.Number(value, 0) + "°" : "desligada";

    private static string Filter(FilterSetting? filter) =>
        filter is null
            ? "nenhum"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{filter.Family} {filter.SlopeDbPerOctave} dB/oct em {PtBr.Number(filter.FrequencyHz, 0)} Hz");

    private static string AllPass(AllPassSetting? allPass) =>
        allPass is null
            ? "nenhum"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"ordem {allPass.Order} em {PtBr.Number(allPass.FrequencyHz, 0)} Hz (Q {PtBr.Number(allPass.Q, 2)})");

    private static string Bank(DeclaredPeqBank? bank) => bank is null
        ? "não declarado"
        : bank.State switch
        {
            PeqDeclarationState.Unknown => "não declarado",
            PeqDeclarationState.ConfirmedEmpty => "confirmado vazio",
            _ => string.Create(
                CultureInfo.InvariantCulture,
                $"{bank.Slots.Count} banda(s)")
        };
}
