using Resonalyze.Audio;

namespace Resonalyze.Tests.Generators;

/// <summary>
/// A device table a test writes by hand, so the capture's validation runs without a sound card (Req. 8.1, 26.1). The
/// numbers are the ones a request names, exactly as PortAudio's own device numbers are.
/// </summary>
/// <remarks>
/// A negative id is the "system default" the request documents, and it is resolved here the way the PortAudio probe
/// resolves it: to the table's default device, which is the one the test declared with <see cref="WithDefault"/> (or the
/// lowest-numbered device when it declared none). A table with no device at all has no default, so a request naming one is
/// refused — the same answer a host without a sound card gives.
/// </remarks>
public sealed class FakeAudioDeviceProbe : IAudioDeviceProbe
{
    private readonly Dictionary<int, AudioDeviceDescription> devices = [];
    private int? defaultDeviceId;

    /// <summary>A table with one two-input interface and one two-output interface, both at device 0.</summary>
    public static FakeAudioDeviceProbe TwoInTwoOut() =>
        new FakeAudioDeviceProbe().With(0, "Interface de teste", inputs: 2, outputs: 2);

    /// <summary>Adds or replaces a device.</summary>
    public FakeAudioDeviceProbe With(int deviceId, string name, int inputs, int outputs)
    {
        devices[deviceId] = new AudioDeviceDescription(deviceId, name, inputs, outputs);
        return this;
    }

    /// <summary>Names the device a negative id resolves to; without one, the lowest-numbered device is the default.</summary>
    public FakeAudioDeviceProbe WithDefault(int deviceId)
    {
        defaultDeviceId = deviceId;
        return this;
    }

    /// <inheritdoc />
    public bool TryDescribe(int deviceId, AudioEndpointDirection direction, out AudioDeviceDescription description)
    {
        int resolved = deviceId >= 0 ? deviceId : ResolveDefault();
        if (resolved >= 0 && devices.TryGetValue(resolved, out AudioDeviceDescription? found))
        {
            description = found;
            return true;
        }

        description = null!;
        return false;
    }

    private int ResolveDefault()
    {
        if (defaultDeviceId is { } declared)
        {
            return declared;
        }

        int lowest = -1;
        foreach (int id in devices.Keys)
        {
            if (lowest < 0 || id < lowest)
            {
                lowest = id;
            }
        }

        return lowest;
    }
}
