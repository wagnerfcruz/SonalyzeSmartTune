namespace Resonalyze.Audio;

/// <summary>What one audio device offers, as the capture needs it before it opens a stream: how many input and output
/// channels it has. A device the host does not know is reported as absent rather than as a device with zero channels.</summary>
/// <param name="DeviceId">The host's own device number.</param>
/// <param name="Name">The device's name, for the message the user reads.</param>
/// <param name="MaxInputChannels">How many input channels it can open.</param>
/// <param name="MaxOutputChannels">How many output channels it can open.</param>
public sealed record AudioDeviceDescription(
    int DeviceId,
    string Name,
    int MaxInputChannels,
    int MaxOutputChannels);

/// <summary>
/// Asks the host what a device offers, without opening it (Req. 8.1). The capture validates the devices and the channels
/// against this BEFORE the sweep, so a request naming a channel the interface does not have is refused with a reason
/// instead of being silently served by another channel.
/// </summary>
/// <remarks>
/// It is a separate contract from <see cref="IAudioBackend"/> on purpose: the backend opens streams, which needs hardware,
/// while this only reads the host's device table, which a test can answer from a table of its own. The app registers the
/// PortAudio probe; the tests hand the capture service a fake one, so the whole validation path runs without a device.
/// </remarks>
public interface IAudioDeviceProbe
{
    /// <summary>
    /// Describes <paramref name="deviceId"/> for <paramref name="direction"/>; false when the host has no such device. A
    /// negative id is the "system default" the request documents, resolved by the probe to the host's default device for
    /// that direction.
    /// </summary>
    bool TryDescribe(int deviceId, AudioEndpointDirection direction, out AudioDeviceDescription description);
}

/// <summary>
/// The probe of a host that cannot be asked — the default when none is registered. It reports every device as absent, so a
/// capture that names one is refused rather than opened blind; the app always registers a real probe.
/// </summary>
public sealed class UnavailableAudioDeviceProbe : IAudioDeviceProbe
{
    /// <summary>The single instance: the probe holds no state.</summary>
    public static UnavailableAudioDeviceProbe Instance { get; } = new();

    /// <inheritdoc />
    public bool TryDescribe(int deviceId, AudioEndpointDirection direction, out AudioDeviceDescription description)
    {
        description = null!;
        return false;
    }
}
