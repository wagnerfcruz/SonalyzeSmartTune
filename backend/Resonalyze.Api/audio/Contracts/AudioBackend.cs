namespace Resonalyze.Audio;

public enum AudioBackend
{
    Wave = 0,
    Asio = 1,
    WasapiShared = 2,
    WasapiExclusive = 3,
    PortAudioMac = 4
}

public static class AudioBackendExtensions
{
    public static bool IsWasapi(this AudioBackend backend) =>
        backend is AudioBackend.WasapiShared or AudioBackend.WasapiExclusive;
}

[System.Flags]
public enum AudioBackendCapabilities
{
    None = 0,
    StableEndpointIds = 1 << 0,
    MultiChannelInput = 1 << 1,
    ExclusiveAccess = 1 << 2,
    DriverControlPanel = 1 << 3,
    PersistentSession = 1 << 4
}

public sealed record AudioBackendDescriptor(
    AudioBackend Id,
    string DisplayName,
    AudioBackendCapabilities Capabilities)
{
    public bool Supports(AudioBackendCapabilities capability) =>
        (Capabilities & capability) == capability;
}
