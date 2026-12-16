using PortAudioSharp;

namespace Resonalyze.Audio.Mac;

/// <summary>The PortAudio device table as an <see cref="IAudioDeviceProbe"/>: what CoreAudio reports for a device number,
/// read without opening a stream.</summary>
/// <remarks>
/// The device numbers are PortAudio's own, the same ones <see cref="MacAudioBackend"/> opens, so the validation and the
/// stream can never disagree about which device a number names. A negative number is the "system default" the request
/// documents, and it is resolved here to the host's default device for the direction being asked about — the input default
/// and the output default are different devices on a Mac with an aggregate interface.
/// </remarks>
public sealed class PortAudioDeviceProbe : IAudioDeviceProbe
{
    /// <inheritdoc />
    public bool TryDescribe(int deviceId, AudioEndpointDirection direction, out AudioDeviceDescription description)
    {
        description = null!;
        int resolved = deviceId >= 0
            ? deviceId
            : direction == AudioEndpointDirection.Capture
                ? PortAudio.DefaultInputDevice
                : PortAudio.DefaultOutputDevice;
        if (resolved < 0 || resolved >= PortAudio.DeviceCount)
        {
            return false;
        }

        DeviceInfo info = PortAudio.GetDeviceInfo(resolved);
        description = new AudioDeviceDescription(
            resolved,
            string.IsNullOrWhiteSpace(info.name) ? $"Dispositivo {resolved}" : info.name,
            info.maxInputChannels,
            info.maxOutputChannels);
        return true;
    }
}
