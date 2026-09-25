using System;
using PortAudioSharp;

namespace Resonalyze.Audio.Mac
{
    public static class TestPortAudio
    {
        public static void Run()
        {
            PortAudio.Initialize();
            Console.WriteLine($"PortAudio Version: {PortAudio.VersionInfo.versionText}");
            int count = PortAudio.DeviceCount;
            Console.WriteLine($"Number of devices: {count}");
            for (int i = 0; i < count; i++)
            {
                var info = PortAudio.GetDeviceInfo(i);
                Console.WriteLine($"Device {i}: {info.name}");
                Console.WriteLine($"  Max Input: {info.maxInputChannels}");
                Console.WriteLine($"  Max Output: {info.maxOutputChannels}");
                Console.WriteLine($"  Default SampleRate: {info.defaultSampleRate}");
            }
            Console.WriteLine($"Default Input Device: {PortAudio.DefaultInputDevice}");
            Console.WriteLine($"Default Output Device: {PortAudio.DefaultOutputDevice}");
            PortAudio.Terminate();
        }
    }
}
