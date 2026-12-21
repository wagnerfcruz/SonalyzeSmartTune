using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Api.Services;

internal static class WizardAlignmentSeed
{
    public static IReadOnlyDictionary<string, int>? Read(WizardInputs inputs, IReadOnlyList<WizardWay> front)
    {
        var request = new AutoAlignStudioRequest
        {
            RightHandDrive = inputs.Project.Car.Steering == SteeringSide.Rhd,
            // A lone midbass pair is a single alignment. The stereo cascade needs adjacent ways on each side.
            TuneBothSides = front.Count > 2,
            BalanceGains = false,
            ProfileId = inputs.Profile.PresetId
        };
        foreach (var way in front)
        {
            var measured = way.Measurements["p5"];
            var capture = measured.Capture;
            var impulse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
            if (Math.Abs(measured.ResidualDelayMs) > 1e-12 && capture.SampleRateHz > 0)
            {
                double shiftSamples = measured.ResidualDelayMs * capture.SampleRateHz / 1000.0;
                impulse = Resonalyze.Dsp.FractionalSampleShift.AdvanceCircular(impulse, shiftSamples);
            }
            request.Channels.Add(new VirtualChannelDto
            {
                Id = way.ChannelId, Name = way.Channel.DisplayName, Role = way.Role.ToString(), Side = way.Side.ToString(),
                SampleRate = capture.SampleRateHz, FullImpulse = impulse, PolarityLocked = true
            });
        }

        var seed = AutoAlignmentService.RunAutoAlign(request, inputs.Profile);
        if (!seed.Success || !seed.Feasible || seed.Channels.Count != front.Count) return null;
        return seed.Channels.ToDictionary(c => c.Id, c => inputs.Profile.Grid.ToDelayTicks(c.NewDelayMs));
    }
}
