using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Refinement;

/// <summary>
/// The memory the DSP plays a revision from (T23.1): the base preset keeps slot A as its backup, and every accepted
/// delta is written to another memory — B — so the configuration the user started from is never overwritten and can
/// always be recalled. Stored and exchanged as text.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RefinementMemorySlot>))]
public enum RefinementMemorySlot
{
    /// <summary>The memory the preset the user brought was loaded in. It is the backup: nothing in the refinement flow
    /// ever writes it.</summary>
    A = 0,

    /// <summary>The memory a candidate delta is applied to, leaving A intact.</summary>
    B = 1
}

/// <summary>
/// The identity of one refinement revision (T23.1): which configuration version it describes, which memory the DSP
/// plays it from, and a fingerprint of the exact settings it dials. The fingerprint is what makes a delta provably
/// bound to the revision it was computed against — a delta carrying another revision's fingerprint is refused, never
/// applied over settings it never saw.
/// </summary>
/// <remarks>
/// The record is a plain serialisable value: T25 reads the base/candidate identity from here to export a DSP file, so
/// nothing in it may be derived from a live session, a capture or the machine's culture.
/// </remarks>
/// <param name="RevisionId">The revision's id, e.g. "rev-a" for the base or "rev-b1" for the first delta applied to B.</param>
/// <param name="ConfigVersionId">The configuration version the revision describes.</param>
/// <param name="Fingerprint">The <see cref="RefinementFingerprint"/> of the version's channel settings.</param>
/// <param name="Slot">The memory the DSP plays it from.</param>
public sealed record RefinementRevision(
    string RevisionId,
    string ConfigVersionId,
    string Fingerprint,
    RefinementMemorySlot Slot)
{
    /// <summary>The revision id of the base preset, always played from slot A.</summary>
    public const string BaseRevisionId = "rev-a";

    /// <summary>True when the two revisions dial exactly the same settings in the same memory.</summary>
    /// <param name="other">The other revision.</param>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
    public bool IsSameRevisionAs(RefinementRevision other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return string.Equals(RevisionId, other.RevisionId, StringComparison.Ordinal) &&
               string.Equals(Fingerprint, other.Fingerprint, StringComparison.Ordinal) &&
               Slot == other.Slot;
    }

    /// <summary>
    /// True when <paramref name="other"/> names the same revision AND dials the same settings: the test a delta must
    /// pass before it is applied. A revision whose id matches but whose fingerprint does not is a DIFFERENT
    /// configuration that happens to reuse an id, and applying the delta to it would write settings nobody computed.
    /// </summary>
    /// <param name="other">The revision the delta is being applied over.</param>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
    public bool Matches(RefinementRevision other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return string.Equals(RevisionId, other.RevisionId, StringComparison.Ordinal) &&
               string.Equals(Fingerprint, other.Fingerprint, StringComparison.Ordinal);
    }

    /// <summary>The base revision of <paramref name="configVersion"/>: slot A, the id the flow always starts from.</summary>
    /// <param name="configVersion">The version the user brought as the current preset.</param>
    /// <exception cref="ArgumentNullException"><paramref name="configVersion"/> is null.</exception>
    public static RefinementRevision Base(ConfigVersion configVersion)
    {
        ArgumentNullException.ThrowIfNull(configVersion);
        return new RefinementRevision(
            BaseRevisionId,
            configVersion.Id,
            RefinementFingerprint.Of(configVersion.Channels),
            RefinementMemorySlot.A);
    }
}

/// <summary>
/// The fingerprint of a set of channel settings (T23.1): a SHA-256 over a canonical, culture-invariant text of every
/// member the DSP dials, so two settings that sound the same fingerprint the same and any change at all — a delay
/// tick, a polarity, a band's Q, a bypassed slot — changes the value.
/// </summary>
/// <remarks>
/// The canonical text is deliberately explicit rather than a JSON dump: the project file's own serialiser may add a
/// member in a later format version, and a fingerprint that changed because of an unrelated member would refuse every
/// delta a user already saved. Only what the DSP plays enters here, in a fixed order.
/// </remarks>
public static class RefinementFingerprint
{
    /// <summary>The fingerprint of <paramref name="channels"/>, lowercase hexadecimal.</summary>
    /// <param name="channels">The channel settings to fingerprint; their order does not matter.</param>
    /// <exception cref="ArgumentNullException"><paramref name="channels"/> is null.</exception>
    /// <exception cref="ArgumentException">A channel is null.</exception>
    public static string Of(IReadOnlyList<ChannelConfig> channels)
    {
        ArgumentNullException.ThrowIfNull(channels);

        // Ordering by id makes the fingerprint independent of the list's own order: the same settings listed in another
        // sequence are the same configuration.
        var ordered = new ChannelConfig[channels.Count];
        for (int i = 0; i < channels.Count; i++)
        {
            ordered[i] = channels[i] ??
                throw new ArgumentException("Uma configuração de canal não pode ser nula.", nameof(channels));
        }

        Array.Sort(ordered, static (left, right) =>
            string.CompareOrdinal(left.ChannelId, right.ChannelId));

        var text = new StringBuilder(ordered.Length * 96);
        foreach (ChannelConfig channel in ordered)
        {
            AppendChannel(text, channel);
        }

        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
        return Convert.ToHexString(digest).ToLowerInvariant();
    }

    /// <summary>The fingerprint of one channel's settings, alone.</summary>
    /// <param name="channel">The channel settings.</param>
    /// <exception cref="ArgumentNullException"><paramref name="channel"/> is null.</exception>
    public static string OfChannel(ChannelConfig channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var text = new StringBuilder(96);
        AppendChannel(text, channel);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }

    private static void AppendChannel(StringBuilder text, ChannelConfig channel)
    {
        text.Append("channel=").Append(channel.ChannelId).Append(';');
        text.Append("delay=").Append(Number(channel.DelayMs)).Append(';');
        text.Append("invert=").Append(channel.Invert ? '1' : '0').Append(';');
        text.Append("gain=").Append(Number(channel.GainDb)).Append(';');
        text.Append("hp=").Append(Filter(channel.HighPass)).Append(';');
        text.Append("lp=").Append(Filter(channel.LowPass)).Append(';');
        text.Append("rotation=").Append(
            channel.RotationDegrees is { } degrees ? Number(degrees) : "off").Append(';');
        text.Append("ap=").Append(AllPass(channel.AllPass)).Append(';');
        text.Append("declared=").Append(channel.FiltersDeclared ? '1' : '0').Append(';');
        text.Append("bank=").Append(Bank(channel.PeqBank)).Append('\n');
    }

    private static string Filter(FilterSetting? filter) =>
        filter is null
            ? "none"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{filter.Family}/{filter.SlopeDbPerOctave}/{Number(filter.FrequencyHz)}");

    private static string AllPass(AllPassSetting? allPass) =>
        allPass is null
            ? "none"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{allPass.Order}/{Number(allPass.FrequencyHz)}/{Number(allPass.Q)}");

    private static string Bank(DeclaredPeqBank? bank)
    {
        if (bank is null)
        {
            return "none";
        }

        var text = new StringBuilder(bank.State.ToString());
        foreach (DeclaredPeqSlot slot in bank.Slots)
        {
            text.Append('|')
                .Append(Number(slot.Slot)).Append(',')
                .Append(slot.Type).Append(',')
                .Append(Number(slot.FrequencyHz)).Append(',')
                .Append(Number(slot.GainDb)).Append(',')
                .Append(Number(slot.Q)).Append(',')
                .Append(slot.Convention).Append(',')
                .Append(slot.Bypassed ? '1' : '0');
        }

        return text.ToString();
    }

    // "R" round-trips a double exactly and never writes a group separator; InvariantCulture keeps the decimal point the
    // same on a pt-BR machine, so the same settings fingerprint the same everywhere.
    private static string Number(double value) =>
        value.ToString("R", CultureInfo.InvariantCulture);
}
