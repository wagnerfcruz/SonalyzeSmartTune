using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Wizard;

public static class WizardChains
{
    public static WizardWay WithEdges(WizardWay way, CrossoverPlan plan)
    {
        var config = way.Config ?? throw new InvalidOperationException("Falta a configuração da via.");
        foreach (var junction in plan.Junctions)
        {
            var (lower, upper, _) = Roles(junction.Junction);
            var best = junction.Top[0];
            if (way.Role == lower) config = config with { LowPass = best.LowerLowPass };
            if (way.Role == upper) config = config with { HighPass = best.UpperHighPass };
        }
        return way with { Config = config };
    }

    public static (ChannelRole Lower, ChannelRole Upper, JunctionClass Class) Roles(string id) => id switch
    {
        CrossoverPlanner.SubMidbass => (ChannelRole.Subwoofer, ChannelRole.Midbass, JunctionClass.Bass),
        CrossoverPlanner.MidbassMidrange => (ChannelRole.Midbass, ChannelRole.Midrange, JunctionClass.MidbassMid),
        CrossoverPlanner.MidrangeTweeter => (ChannelRole.Midrange, ChannelRole.Tweeter, JunctionClass.MidTweeter),
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    public static ChannelChain FixedFrontStages(WizardWay way) => new(
        PeqBank: way.Config?.PeqBank, Invert: way.Config?.Invert ?? false, GainDb: way.Config?.GainDb ?? 0,
        RotationDegrees: way.Config?.RotationDegrees, AllPass: way.Config?.AllPass,
        // The rotation's reference is the one the declared chain states: the channel's crossover, with the subwoofer read at
        // its LOW-pass and every other way at its high-pass (Req. 12.7). Reading the high-pass first would state a
        // subwoofer's rotation at its 20 Hz subsonic instead of the 70 Hz crossing it was dialled at.
        RotationReferenceHz: way.Config is { } config
            ? DeclaredChain.RotationReferenceOf(config, way.Role)
            : 0.0);

    public static PointSpectrum Simulate(PointSpectrum plant, ChannelChain chain, DeviceProfile profile) =>
        // The VERIFIED law, never the assumed model: a chain that dials a rotation on a profile whose law is not verified is
        // refused by the simulator instead of being predicted at the Helix model's angle (Req. 12.7).
        ChainSimulator.Simulate(plant, chain, profile.Grid.ProcessorSampleRateHz,
            ChainSimulator.VerifiedLawFor(profile), ChainSimulator.BesselCornerScaleOf(profile));

    public static FrontWay ForRefiner(WizardWay way, DeviceProfile profile, int seedTicks)
    {
        var chain = FixedFrontStages(way) with { HighPass = way.Config?.HighPass, LowPass = way.Config?.LowPass };
        IReadOnlyDictionary<string, PointSpectrum> Filtered(JunctionClass junction) =>
            way.Spectra(junction).ToDictionary(pair => pair.Key, pair => Simulate(pair.Value, chain, profile));

        return new FrontWay(way.ChannelId, way.Role, way.Side,
            Filtered(way.Role == ChannelRole.Tweeter ? JunctionClass.MidTweeter : JunctionClass.MidbassMid),
            seedTicks, way.Role == ChannelRole.Midrange ? Filtered(JunctionClass.MidTweeter) : null);
    }
}
