using System;
using System.Collections.Generic;
using Resonalyze.Audio;
using PortAudioSharp;

namespace Resonalyze.Audio.Enumeration;

public class MacAudioDeviceCatalog
{
    public IReadOnlyList<AudioEndpointDescriptor> GetEndpoints()
    {
        var endpoints = new List<AudioEndpointDescriptor>();
        try {
            PortAudio.Initialize();
            int count = PortAudio.DeviceCount;
            for (int i = 0; i < count; i++) {
                var info = PortAudio.GetDeviceInfo(i);
                if (info.maxInputChannels > 0)
                {
                    endpoints.Add(new AudioEndpointDescriptor(
                        Id: i.ToString(),
                        DisplayName: info.name + " (In)",
                        Direction: AudioEndpointDirection.Capture,
                        PreferredFormat: new AudioFormat(48000, 32, info.maxInputChannels, AudioSampleEncoding.IeeeFloat),
                        ChannelCount: info.maxInputChannels,
                        IsAvailable: true,
                        IsDefault: i == PortAudio.DefaultInputDevice
                    ));
                }
                if (info.maxOutputChannels > 0)
                {
                    endpoints.Add(new AudioEndpointDescriptor(
                        Id: i.ToString(),
                        DisplayName: info.name + " (Out)",
                        Direction: AudioEndpointDirection.Render,
                        PreferredFormat: new AudioFormat(48000, 32, info.maxOutputChannels, AudioSampleEncoding.IeeeFloat),
                        ChannelCount: info.maxOutputChannels,
                        IsAvailable: true,
                        IsDefault: i == PortAudio.DefaultOutputDevice
                    ));
                }
            }
        } catch {
        }
        return endpoints;
    }
}
