namespace Resonalyze.Tuning.Envelope;

/// <summary>
/// One physical gain control of the chain (T20): a knob the user turns outside the DSP's software — the source's volume,
/// an amplifier's gain dial, a DSP's input sensitivity — that every channel wired to it shares. Changing it invalidates
/// every preset that depends on it.
/// </summary>
/// <param name="ControlId">Stable id within the project, e.g. "amp-front".</param>
/// <param name="DisplayName">The name shown to the user, e.g. "Amplificador frontal".</param>
/// <param name="Kind">Where the control sits in the chain.</param>
/// <param name="ChannelIds">The channels the control feeds, by <c>ChannelSetup.ChannelId</c>.</param>
public sealed record GainControl(
    string ControlId,
    string DisplayName,
    GainControlKind Kind,
    IReadOnlyList<string> ChannelIds);

/// <summary>Where a physical gain control sits in the chain.</summary>
public enum GainControlKind
{
    /// <summary>The source's own volume control (head unit, streaming device).</summary>
    Source = 0,

    /// <summary>The DSP's input sensitivity or input gain.</summary>
    DspInput = 1,

    /// <summary>The DSP's output gain, when it is a physical knob rather than a software setting.</summary>
    DspOutput = 2,

    /// <summary>An amplifier's gain dial.</summary>
    Amplifier = 3
}

/// <summary>
/// The chain from the source to the drivers as the project maps it (T20): the source, the DSP's inputs and outputs, the
/// amplification channels — including bridged pairs — and the drivers, with the physical gain controls shared by more
/// than one channel. The map is what a change of gain is judged against: a control that feeds more than one channel
/// invalidates every preset that uses any of them.
/// </summary>
/// <param name="Source">The head unit or streaming device feeding the DSP.</param>
/// <param name="DspInputs">The DSP's inputs in use, by their number.</param>
/// <param name="DspOutputs">The DSP's outputs in use, by their number; each maps to a <c>ChannelSetup.DspOutput</c>.</param>
/// <param name="Amplifiers">The amplification channels, including bridged pairs.</param>
/// <param name="Drivers">The drivers the amplifiers feed, by channel id.</param>
/// <param name="Controls">The physical gain controls, each with the channels it feeds.</param>
public sealed record GainStageMap(
    SourceStage Source,
    IReadOnlyList<DspInputStage> DspInputs,
    IReadOnlyList<DspOutputStage> DspOutputs,
    IReadOnlyList<AmplifierStage> Amplifiers,
    IReadOnlyList<DriverStage> Drivers,
    IReadOnlyList<GainControl> Controls)
{
    /// <summary>The control with <paramref name="controlId"/>; null when the map has none.</summary>
    public GainControl? Control(string? controlId) =>
        string.IsNullOrWhiteSpace(controlId)
            ? null
            : Controls.FirstOrDefault(control =>
                string.Equals(control.ControlId, controlId, StringComparison.Ordinal));

    /// <summary>The channels a control feeds; empty when the map has no such control.</summary>
    public IReadOnlyList<string> ChannelsOf(string? controlId) =>
        Control(controlId)?.ChannelIds ?? Array.Empty<string>();

    /// <summary>True when the control feeds more than one channel, so changing it moves every channel wired to it.</summary>
    public bool IsShared(string controlId) => ChannelsOf(controlId).Count > 1;

    /// <summary>The controls that feed <paramref name="channelId"/>; a channel can sit behind more than one control,
    /// such as a source volume and an amplifier dial.</summary>
    public IReadOnlyList<GainControl> ControlsOf(string channelId)
    {
        var feeding = new List<GainControl>();
        foreach (GainControl control in Controls)
        {
            foreach (string channel in control.ChannelIds)
            {
                if (string.Equals(channel, channelId, StringComparison.Ordinal))
                {
                    feeding.Add(control);
                    break;
                }
            }
        }

        return Array.AsReadOnly(feeding.ToArray());
    }
}

/// <summary>The source feeding the DSP (T20).</summary>
/// <param name="Name">The name shown to the user, e.g. "Pioneer DMH-1770NEX".</param>
/// <param name="MaxOutputLevelDbu">The source's maximum output level, in dBu; null when unknown.</param>
/// <param name="VolumeControlId">The id of the source's volume control in <see cref="GainStageMap.Controls"/>; null when
/// the source has no physical control worth tracking.</param>
public sealed record SourceStage(string Name, double? MaxOutputLevelDbu = null, string? VolumeControlId = null);

/// <summary>One DSP input (T20).</summary>
/// <param name="InputNumber">The input's number on the device, 1-based.</param>
/// <param name="Name">The name shown to the user, e.g. "Entrada A".</param>
/// <param name="SensitivityDbu">The input's sensitivity, in dBu; null when unknown.</param>
public sealed record DspInputStage(int InputNumber, string Name, double? SensitivityDbu = null);

/// <summary>One DSP output (T20).</summary>
/// <param name="OutputNumber">The output's number on the device, 1-based; matches a <c>ChannelSetup.DspOutput</c>.</param>
/// <param name="ChannelId">The channel the output feeds, by <c>ChannelSetup.ChannelId</c>.</param>
public sealed record DspOutputStage(int OutputNumber, string ChannelId);

/// <summary>
/// One amplification channel (T20): a DSP output (or a bridged pair of them) feeding one driver. A bridged pair carries
/// the bridge flag, so the supervised test reads the voltage across the pair — twice the single-ended reading — and the
/// electrical reserve is judged on the pair's own limits.
/// </summary>
/// <param name="AmplifierId">Stable id within the project, e.g. "amp-front".</param>
/// <param name="Name">The name shown to the user, e.g. "Canal frontal esquerdo".</param>
/// <param name="ChannelId">The channel the amplifier feeds, by <c>ChannelSetup.ChannelId</c>.</param>
/// <param name="Bridged">True when two amplifier channels are bridged into one.</param>
/// <param name="NominalPowerW">The nominal power into 4 Ω, in W; null when unknown.</param>
/// <param name="NominalLoadOhms">The nominal load, in Ω; null when unknown.</param>
/// <param name="MinGainDb">The gain dial's lowest setting, in dB; null when unknown.</param>
/// <param name="MaxGainDb">The gain dial's highest setting, in dB; null when unknown.</param>
public sealed record AmplifierStage(
    string AmplifierId,
    string Name,
    string ChannelId,
    bool Bridged = false,
    double? NominalPowerW = null,
    double? NominalLoadOhms = null,
    double? MinGainDb = null,
    double? MaxGainDb = null);

/// <summary>One driver of the chain (T20).</summary>
/// <param name="ChannelId">The channel the driver is wired to, by <c>ChannelSetup.ChannelId</c>.</param>
/// <param name="Name">The name shown to the user, e.g. "Subwoofer 12\"".</param>
/// <param name="NominalPowerW">The nominal power handling, in W; null when unknown.</param>
/// <param name="ImpedanceOhms">The nominal impedance, in Ω; null when unknown.</param>
/// <param name="FsHz">The driver's free-air resonance, in Hz; null when unknown.</param>
public sealed record DriverStage(
    string ChannelId,
    string Name,
    double? NominalPowerW = null,
    double? ImpedanceOhms = null,
    double? FsHz = null);
