using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Copilot;

/// <summary>Where one piece of evidence of a copilot context came from (T27).</summary>
public enum CopilotEvidenceKind
{
    /// <summary>A band or cause of the verification report (T18).</summary>
    Verification = 0,

    /// <summary>A section line of the audit report (T19), or the manifest the audit was read under.</summary>
    Audit = 1,

    /// <summary>An attribute tally or a front-bass confirmation of a listening session (T26).</summary>
    Perceptual = 2,

    /// <summary>A value the deterministic engine computed for the session, such as a sum's arrival.</summary>
    Engine = 3
}

/// <summary>
/// One quantity of a copilot context or opinion (T27): a stable key, the label the user reads, the value with an EXPLICIT
/// unit and, when the reading has one, its uncertainty. A quantity never carries a made-up number: when
/// <see cref="Value"/> is null, <see cref="Reason"/> says in Portuguese why it could not be read.
/// </summary>
/// <param name="Key">A stable English key, e.g. <c>rmsError</c>.</param>
/// <param name="Label">The quantity as the user reads it, in Portuguese.</param>
/// <param name="Value">The reading; null when unavailable or not finite.</param>
/// <param name="Unit">The unit the value is expressed in, e.g. <c>dB</c>, <c>ms</c> or <c>Hz</c>. Never empty.</param>
/// <param name="Uncertainty">The uncertainty of the reading in the same unit; null when the source states none.</param>
/// <param name="Reason">Why the reading is unavailable, in Portuguese; null when <paramref name="Value"/> is present.</param>
public sealed record CopilotQuantity(
    string Key,
    string Label,
    double? Value,
    string Unit,
    double? Uncertainty = null,
    string? Reason = null)
{
    /// <summary>True when the quantity carries a finite reading.</summary>
    public bool IsAvailable => Value is { } value && double.IsFinite(value);

    /// <summary>
    /// A quantity with a reading. A non-finite value is refused, so no context or opinion ever carries NaN or an infinity.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not finite.</exception>
    public static CopilotQuantity Read(string key, string label, double value, string unit, double? uncertainty = null)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Uma leitura do copiloto precisa ser um número finito.");
        }

        return new CopilotQuantity(
            key,
            label,
            value,
            unit,
            uncertainty is { } spread && double.IsFinite(spread) ? spread : null);
    }

    /// <summary>A quantity nobody could read, with the reason in Portuguese.</summary>
    public static CopilotQuantity Unavailable(string key, string label, string unit, string reason) =>
        new(key, label, Value: null, unit, Uncertainty: null, reason);

    /// <summary>The value as invariant text, or the reason; for messages and logs, never for the JSON.</summary>
    public string Describe() => Value is { } value
        ? string.Create(CultureInfo.InvariantCulture, $"{value:0.###} {Unit}")
        : $"{Unit} indisponível";
}

/// <summary>
/// The band an opinion is about (T27): a named junction, a frequency range, or both. A range is stated in Hz and its
/// bounds are inclusive; a name alone is resolved by the caller against the junction classes.
/// </summary>
/// <param name="Name">The junction or band name, e.g. <c>grave</c>; null when the band is stated only in Hz.</param>
/// <param name="LowHz">The lower bound, in Hz; null when the band is named only.</param>
/// <param name="HighHz">The upper bound, in Hz; null when the band is named only.</param>
public sealed record CopilotBandRef(string? Name, double? LowHz, double? HighHz)
{
    /// <summary>A band named by its junction class.</summary>
    public static CopilotBandRef Named(string name) => new(name, null, null);

    /// <summary>A band stated as a frequency range, in Hz.</summary>
    public static CopilotBandRef Range(double lowHz, double highHz) => new(null, lowHz, highHz);

    /// <summary>True when the band names something or states a usable range.</summary>
    public bool IsUsable =>
        !string.IsNullOrWhiteSpace(Name) ||
        (LowHz is { } low && HighHz is { } high && double.IsFinite(low) && double.IsFinite(high) && low > 0 && low <= high);
}

/// <summary>
/// One piece of evidence the copilot may reference (T27): a stable id, where it came from, the band, the point and the
/// channel it belongs to, the readings with their units and the summary in Portuguese. The opinion cites evidence by id
/// only, so a value is never restated without the reading that produced it.
/// </summary>
/// <param name="EvidenceId">A stable id, unique inside the context, e.g. <c>verification.sum.System.band.grave</c>.</param>
/// <param name="Kind">Where the evidence came from.</param>
/// <param name="SourceId">The report's own identifier, e.g. a measurement id, a section key or a session id.</param>
/// <param name="Band">The band the evidence is about; null when it covers the whole system.</param>
/// <param name="PointId">The microphone point; null when the evidence is not read at a point.</param>
/// <param name="ChannelOrGroupId">The channel or group; null when the evidence covers the system.</param>
/// <param name="Readings">The readings, each with its unit.</param>
/// <param name="Summary">What the evidence says, in Portuguese.</param>
public sealed record CopilotEvidence(
    string EvidenceId,
    CopilotEvidenceKind Kind,
    string SourceId,
    CopilotBandRef? Band,
    string? PointId,
    string? ChannelOrGroupId,
    IReadOnlyList<CopilotQuantity> Readings,
    string Summary);

/// <summary>
/// The deterministic context of a session (T27): what the engine computed and what the listening panel heard, reduced to
/// evidence with stable ids, plus the revision the whole package belongs to. A model reads this and may only cite what is
/// in it; the engine never asks a model for a number it can compute itself.
/// </summary>
/// <param name="SessionRevisionId">The revision of the session the context was built from; an opinion of another revision
/// is refused.</param>
/// <param name="Mode">The mode the context was requested in.</param>
/// <param name="ProjectId">The open project; empty when no project is open.</param>
/// <param name="BaseId">The configuration version the session derives from; null when the project has none.</param>
/// <param name="CandidateIds">The candidate ids the opinion may name, in ordinal order.</param>
/// <param name="RoundId">The round the evidence was read in; null when no round was measured.</param>
/// <param name="PointIds">The microphone points the evidence covers, in ordinal order.</param>
/// <param name="Evidence">The evidence, in a deterministic order.</param>
/// <param name="Values">The values the engine computed for the session, with their units.</param>
public sealed record CopilotContext(
    string SessionRevisionId,
    CopilotMode Mode,
    string ProjectId,
    string? BaseId,
    IReadOnlyList<string> CandidateIds,
    string? RoundId,
    IReadOnlyList<string> PointIds,
    IReadOnlyList<CopilotEvidence> Evidence,
    IReadOnlyList<CopilotQuantity> Values)
{
    /// <summary>The evidence with <paramref name="evidenceId"/>; null when the context has none.</summary>
    public CopilotEvidence? Find(string? evidenceId) =>
        evidenceId is null
            ? null
            : Evidence.FirstOrDefault(item => string.Equals(item.EvidenceId, evidenceId, StringComparison.Ordinal));

    /// <summary>True when <paramref name="candidateId"/> is one of the context's candidates.</summary>
    public bool HasCandidate(string? candidateId) =>
        candidateId is not null && CandidateIds.Contains(candidateId, StringComparer.Ordinal);
}

/// <summary>
/// The revision of a session as the copilot sees it (T27): a stable digest of everything an opinion may depend on — the
/// project's identity, its configuration versions, its rounds, its captures and its listening sessions. Two builds over the
/// same content give the same revision on any machine and under any culture, so an opinion is only accepted while the
/// session it read is still the session that exists.
/// </summary>
public static class CopilotSessionRevision
{
    /// <summary>The revision of <paramref name="project"/>, as 32 lowercase hexadecimal characters.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    public static string Of(ProjectDocument project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var text = new StringBuilder(1024);
        Append(text, "project", project.ProjectId);
        Append(text, "name", project.Name);
        Append(text, "preset", project.Profile.PresetId);

        // A version is immutable once stored (Req. 4.6), so its id and the settings it carries are the whole of it.
        foreach (ConfigVersion version in project.ConfigVersions)
        {
            Append(text, "version", version.Id);
            Append(text, "kind", version.Kind.ToString());
            foreach (ChannelConfig channel in version.Channels)
            {
                Append(text, "channel", channel.ChannelId);
                Append(text, "delay", channel.DelayMs);
                Append(text, "gain", channel.GainDb);
                Append(text, "invert", channel.Invert);
                AppendFilter(text, "hp", channel.HighPass);
                AppendFilter(text, "lp", channel.LowPass);
                Append(text, "rotation", channel.RotationDegrees);
                Append(text, "allPass", channel.AllPass?.FrequencyHz);
                Append(text, "allPassOrder", channel.AllPass?.Order);
                Append(text, "allPassQ", channel.AllPass?.Q);
                AppendBank(text, channel.PeqBank);
            }
        }

        foreach (RoundDocument round in project.Rounds)
        {
            Append(text, "round", round.Id);
            Append(text, "roundVersion", round.ConfigVersionId);
            Append(text, "roundRate", round.SampleRateHz);
        }

        // The captures enter by identity and metadata only: an impulse response is far too large to hash per request, and
        // the id of a capture never changes once recorded.
        foreach (CaptureDocument capture in project.Captures)
        {
            Append(text, "capture", capture.Id);
            Append(text, "captureRound", capture.RoundId);
            Append(text, "captureKind", capture.Kind.ToString());
            Append(text, "capturePoint", capture.PointId);
        }

        foreach (VariantDocument variant in project.Variants)
        {
            Append(text, "variant", variant.Id);
            Append(text, "variantBase", variant.BaseConfigVersionId);
        }

        foreach (Perceptual.PerceptualSessionDocument session in project.Sessions)
        {
            Append(text, "session", session.Id);
            Append(text, "sessionRevealed", session.RevealedUtc is not null);
            foreach (Perceptual.PerceptualSheetEntry sheet in session.Entries)
            {
                Append(text, "sheet", sheet.Id);
                Append(text, "sheetRound", sheet.Round);
            }
        }

        // Include the normalized non-sensitive copilot configuration (mode, seats, normalized origin and effective path)
        // without accepted opinions or credentials, so switching provider origin invalidates stale opinions without
        // causing circular invalidation when an opinion is recorded.
        CopilotEndpointPolicy.AppendConfigurationIdentity(text, project.CopilotState.Configuration);

        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
        return Convert.ToHexString(digest, 0, 16).ToLowerInvariant();
    }

    // Every field is written with an invariant form and a separator that cannot appear in a name, so two different
    // sessions never produce the same text.
    private static void Append(StringBuilder text, string field, string? value)
    {
        text.Append(field).Append('=').Append(value ?? "-").Append('\u001f');
    }

    // A crossover's family and slope decide the response as much as its corner does, so all three enter the digest: a
    // change of family at the same frequency is a different configuration.
    private static void AppendFilter(StringBuilder text, string field, Profiles.FilterSetting? filter)
    {
        if (filter is null)
        {
            Append(text, field, (string?)null);
            return;
        }

        Append(text, $"{field}.family", filter.Family.ToString());
        Append(text, $"{field}.slope", filter.SlopeDbPerOctave);
        Append(text, $"{field}.frequency", filter.FrequencyHz);
    }

    // The bank enters by state and, when known, by every band's own numbers: a PEQ edit (T22) that moved a frequency, a
    // gain, a Q or a bypass must change the revision, or an opinion taken before the edit would still look current.
    private static void AppendBank(StringBuilder text, DeclaredPeqBank? bank)
    {
        Append(text, "bank", bank?.State.ToString());
        if (bank is null)
        {
            return;
        }

        Append(text, "bankSlots", bank.Slots.Count);
        foreach (DeclaredPeqSlot slot in bank.Slots)
        {
            Append(text, "slot", slot.Slot);
            Append(text, "slotType", slot.Type.ToString());
            Append(text, "slotFrequency", slot.FrequencyHz);
            Append(text, "slotGain", slot.GainDb);
            Append(text, "slotQ", slot.Q);
            Append(text, "slotConvention", slot.Convention.ToString());
            Append(text, "slotBypassed", slot.Bypassed);
        }
    }

    private static void Append(StringBuilder text, string field, double? value) =>
        Append(text, field, value is { } number ? number.ToString("R", CultureInfo.InvariantCulture) : null);

    private static void Append(StringBuilder text, string field, int? value) =>
        Append(text, field, value?.ToString(CultureInfo.InvariantCulture));

    private static void Append(StringBuilder text, string field, bool value) =>
        Append(text, field, value ? "1" : "0");
}
