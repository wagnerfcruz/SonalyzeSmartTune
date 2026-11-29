using System.Globalization;
using System.Text.Json.Serialization;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tuning.Projects;

/// <summary>An immutable record of the DSP configuration (Versao_de_Configuracao, Req. 4.5): each channel's delay,
/// polarity, filters, rotation, all-pass and gain. Versions are numbered v0, v1, … in the order they are added and never
/// change once stored (Req. 4.6).</summary>
/// <param name="Id"><see cref="IdFor"/> of <paramref name="Sequence"/>: "v0", "v1", …</param>
/// <param name="Sequence">0 for the raw configuration active during the first captures, then 1, 2, … in the order the
/// versions are added.</param>
/// <param name="Kind">Where the configuration came from.</param>
/// <param name="CreatedUtc">When the version was recorded, in UTC.</param>
/// <param name="Note">The user's note; null when there is none.</param>
/// <param name="SourceSolutionId">The wizard solution the version was exported from; null for the other kinds.</param>
/// <param name="Channels">The settings of each channel.</param>
public sealed record ConfigVersion(
    string Id,
    int Sequence,
    ConfigKind Kind,
    DateTimeOffset CreatedUtc,
    string? Note,
    string? SourceSolutionId,
    IReadOnlyList<ChannelConfig> Channels)
{
    /// <summary>The id of the version numbered <paramref name="sequence"/>: "v" followed by the number, e.g. "v0".</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sequence"/> is negative.</exception>
    public static string IdFor(int sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        return string.Create(CultureInfo.InvariantCulture, $"v{sequence}");
    }
}

/// <summary>Where a configuration version came from. Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ConfigKind>))]
public enum ConfigKind
{
    /// <summary>A configuration the user declared as active on the DSP before tuning, such as v0 for the first captures
    /// (Req. 4.5, 20.8).</summary>
    Raw = 0,

    /// <summary>A wizard solution exported as a DSP sheet (Req. 21.7).</summary>
    Solution = 1,

    /// <summary>Entered by the user.</summary>
    Manual = 2,

    /// <summary>Read from a DSP sheet in JSON or CSV.</summary>
    Imported = 3
}

/// <summary>One channel's settings in a configuration version, as entered on the DSP.</summary>
/// <param name="ChannelId">The channel's <see cref="ChannelSetup.ChannelId"/>.</param>
/// <param name="DelayMs">The output delay, in ms.</param>
/// <param name="Invert">The polarity is at 180°.</param>
/// <param name="GainDb">The output gain, in dB.</param>
/// <param name="HighPass">The active high-pass; null when there is none.</param>
/// <param name="LowPass">The active low-pass; null when there is none.</param>
/// <param name="RotationDegrees">The phase rotation, from 0° to 360°; null when off.</param>
/// <param name="AllPass">The active all-pass; null when off.</param>
/// <param name="FiltersDeclared">The user declared this channel's active filters for the version, "no filter" included
/// (Req. 11.4). Captures of a channel without declared filters fail the quality gate (Req. 11.5).</param>
/// <param name="PeqBank">The channel's declared PEQ bank; null in a project written before the bank was recorded, which
/// reads as <see cref="PeqDeclarationState.Unknown"/> and keeps a prediction that depends on it indeterminate
/// (Req. 11.11).</param>
public sealed record ChannelConfig(
    string ChannelId,
    double DelayMs,
    bool Invert,
    double GainDb,
    FilterSetting? HighPass,
    FilterSetting? LowPass,
    double? RotationDegrees,
    AllPassSetting? AllPass,
    bool FiltersDeclared,
    DeclaredPeqBank? PeqBank = null);

/// <summary>An all-pass as dialled on the DSP.</summary>
/// <param name="Order">The section order: 1 or 2.</param>
/// <param name="FrequencyHz">The corner frequency, in Hz.</param>
/// <param name="Q">The width of a second-order section; a first-order section has no Q.</param>
public sealed record AllPassSetting(int Order, double FrequencyHz, double Q);
