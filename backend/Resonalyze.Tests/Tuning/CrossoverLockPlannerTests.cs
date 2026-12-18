using Resonalyze.Dsp;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T20.2 crossover locks, exercised through the real planner rather than through the constants: the widened bass
/// low-pass window really reaches the delivered candidates, and a driver's Fs floor really refuses an unsafe high-pass.
/// </summary>
public class CrossoverLockPlannerTests
{
    [Fact]
    public void TheWidenedBassWindow_ReachesThePlannersOwnPairSet()
    {
        // The plan's pair set is the class's window, so a corner above the old 125 Hz ceiling is now offered to the solver
        // — and the acoustic leak gates that guard the midbass band are the same ones.
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");

        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> pairs = CrossoverCandidateSpace.BassPairs(profile);

        Assert.Contains(pairs, pair => pair.SubLp.FrequencyHz > 125.0 && pair.SubLp.FrequencyHz <= 200.0);

        // The high-pass side is untouched: no midbass high-pass above 125 Hz is proposed by the lattice.
        Assert.DoesNotContain(pairs, pair => pair.MbHp.FrequencyHz > 125.0);
    }

    [Fact]
    public void TheRefinementOfAWidenedPair_StaysInsideTheWindow()
    {
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        var pair = (SubLp: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 160.0),
            MbHp: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0));

        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> refined =
            CrossoverCandidateSpace.Refine(profile, pair);

        Assert.NotEmpty(refined);
        Assert.All(refined, candidate =>
        {
            Assert.InRange(candidate.SubLp.FrequencyHz, 40.0, 200.0);
            Assert.InRange(candidate.MbHp.FrequencyHz, 40.0, 125.0);
        });
    }

    [Fact]
    public void TheBassPairsRespectTheMidbassFsFloorWhenOneIsStated()
    {
        // A 50 Hz midbass needs 100 Hz at 24 dB/oct: the pairs whose high-pass sits below that are refused, and the ones at
        // or above it survive.
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> all = CrossoverCandidateSpace.BassPairs(profile);

        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> safe = all
            .Where(pair => DriverProtection.IsSafeHighPass(pair.MbHp, 50.0))
            .ToArray();

        Assert.NotEmpty(safe);
        Assert.True(safe.Count < all.Count, "a 50 Hz floor must refuse the lattice's lowest high-passes");
        Assert.All(safe, pair => Assert.True(pair.MbHp.FrequencyHz >= 100.0 - 1e-9));
    }

    [Fact]
    public void AMidbassWhoseFloorExceedsTheBassWindow_LeavesNoPairForTheBassJunction()
    {
        // The consequence the floor states, made explicit: a 70 Hz midbass needs 140 Hz at 24 dB/oct, and the bass junction
        // cannot propose a high-pass above its own 125 Hz ceiling — so that midbass cannot be crossed in the bass window at
        // that slope. The planner then delivers no bass candidate rather than an unsafe one; the floor is not quietly
        // dropped to keep the window populated.
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> all = CrossoverCandidateSpace.BassPairs(profile);

        IReadOnlyList<(FilterSetting SubLp, FilterSetting MbHp)> safe = all
            .Where(pair => DriverProtection.IsSafeHighPass(pair.MbHp, 70.0))
            .ToArray();

        Assert.Empty(safe);
        Assert.Equal(140.0, DriverProtection.MinSafeHighPassHz(70.0, 24));
        Assert.True(JunctionClass.Bass.HighPassBounds.Hi < 140.0);
    }
}
