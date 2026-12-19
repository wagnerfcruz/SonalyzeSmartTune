using System.Globalization;
using System.Text.Json;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Refinement;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The refinement's domain (T23.1): the base/candidate identity, the versioned delta, its refusals and the memory rule.
/// Every case asserts on the contract T25 will read — the revision's id and fingerprint and the memory it plays from —
/// so a delta can never be applied over settings it never saw.
/// </summary>
public sealed class RefinementDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheBaseRevisionPlaysFromSlotAAndFingerprintsItsSettings()
    {
        ConfigVersion version = Version(Channels(gain: 0.0, delay: 0.0));

        RefinementRevision revision = RefinementRevision.Base(version);

        Assert.Equal(RefinementRevision.BaseRevisionId, revision.RevisionId);
        Assert.Equal("v0", revision.ConfigVersionId);
        Assert.Equal(RefinementMemorySlot.A, revision.Slot);
        Assert.Equal(64, revision.Fingerprint.Length);
        Assert.Matches("^[0-9a-f]{64}$", revision.Fingerprint);
    }

    [Fact]
    public void TheFingerprintIgnoresTheListOrderAndChangesWithAnyMember()
    {
        ChannelConfig[] forward = Channels(gain: -3.0, delay: 1.2);
        ChannelConfig[] reversed = forward.Reverse().ToArray();

        Assert.Equal(RefinementFingerprint.Of(forward), RefinementFingerprint.Of(reversed));

        // A single delay tick, a polarity flip, a band's Q: each is a different configuration.
        Assert.NotEqual(RefinementFingerprint.Of(forward), RefinementFingerprint.Of(Channels(gain: -3.0, delay: 1.21)));
        Assert.NotEqual(RefinementFingerprint.Of(forward), RefinementFingerprint.Of(Channels(gain: -3.0, delay: 1.2, invert: true)));
        Assert.NotEqual(
            RefinementFingerprint.Of(forward),
            RefinementFingerprint.Of(Channels(gain: -3.0, delay: 1.2, q: 1.1)));
    }

    [Fact]
    public void TheEmptyDeltaReproducesAExactly()
    {
        ChannelConfig[] baseChannels = Channels(gain: -2.5, delay: 0.8);
        RefinementRevision baseRevision = RefinementRevision.Base(Version(baseChannels));

        RefinementDelta empty = RefinementDelta.Unchanged(baseRevision, baseChannels);

        Assert.True(empty.IsEmpty);
        Assert.Equal(0, empty.ChangeCount);
        Assert.Empty(empty.Changes);
        Assert.Equal(RefinementFingerprint.Of(baseChannels), empty.Fingerprint);
        Assert.Equal(baseRevision.Fingerprint, empty.Fingerprint);
        Assert.True(RefinementDelta.SameSettings(baseChannels, empty.Channels));

        // Applying it produces a revision that dials A's settings, so A is reproduced exactly.
        RefinementRevision produced = empty.Apply(
            baseRevision, baseChannels, RefinementMemorySlot.B, "rev-b1", "v1");
        Assert.Equal(baseRevision.Fingerprint, produced.Fingerprint);
    }

    [Fact]
    public void ADeltaListsEveryMemberItMovesWithBothSides()
    {
        ChannelConfig[] baseChannels = Channels(gain: 0.0, delay: 0.0);
        RefinementRevision baseRevision = RefinementRevision.Base(Version(baseChannels));

        ChannelConfig[] candidate = Channels(gain: -2.0, delay: 0.4);
        RefinementDelta delta = RefinementDelta.Create(
            "delta-retime", RefinementDeltaKind.Retime, baseRevision, baseChannels, candidate, "retimado");

        Assert.False(delta.IsEmpty);

        // The fixture moves the delay and the gain on both channels, and the sub's bank gain follows its gain: three
        // members on the sub and two on the midbass.
        Assert.Equal(5, delta.ChangeCount);
        Assert.Equal(3, delta.Changes.Count(change => change.ChannelId == "sub"));
        Assert.Equal(2, delta.Changes.Count(change => change.ChannelId == "mb-left"));
        Assert.Contains(delta.Changes, change => change.Kind == RefinementChangeKind.Delay && change.ChannelId == "sub");
        Assert.Contains(delta.Changes, change => change.Kind == RefinementChangeKind.Gain && change.ChannelId == "sub");

        // The texts are Portuguese and carry the invariant number with a decimal comma.
        RefinementChange gain = delta.Changes.Single(change =>
            change.Kind == RefinementChangeKind.Gain && change.ChannelId == "sub");
        Assert.Equal("0,00 dB", gain.Before);
        Assert.Equal("-2,00 dB", gain.After);
    }

    [Fact]
    public void ADeltaForAnotherRevisionIsRefusedWithItsOwnCode()
    {
        ChannelConfig[] baseChannels = Channels(gain: 0.0, delay: 0.0);
        RefinementRevision baseRevision = RefinementRevision.Base(Version(baseChannels));
        RefinementDelta delta = RefinementDelta.Create(
            "delta-retime", RefinementDeltaKind.Retime, baseRevision, baseChannels,
            Channels(gain: -2.0, delay: 0.0), "retimado");

        // Another revision: the id differs.
        var other = new RefinementRevision("rev-b1", "v1", baseRevision.Fingerprint, RefinementMemorySlot.B);
        Assert.False(delta.AppliesOver(other));
        RefinementRefusal refusal = Assert.Throws<RefinementRefusal>(() =>
            delta.Apply(other, baseChannels, RefinementMemorySlot.B, "rev-b2", "v1"));
        Assert.Equal(RefinementCodes.StaleBaseCode, refusal.Code);

        // The same id over settings that changed: the fingerprint differs, so it is stale too.
        var changed = baseRevision with { Fingerprint = RefinementFingerprint.Of(Channels(gain: -1.0, delay: 0.0)) };
        RefinementRefusal stale = Assert.Throws<RefinementRefusal>(() =>
            delta.Apply(changed, baseChannels, RefinementMemorySlot.B, "rev-b2", "v1"));
        Assert.Equal(RefinementCodes.StaleBaseCode, stale.Code);
    }

    [Fact]
    public void WritingSlotAIsRefusedAndTheBackupIsNeverOverwritten()
    {
        ChannelConfig[] baseChannels = Channels(gain: 0.0, delay: 0.0);
        RefinementRevision baseRevision = RefinementRevision.Base(Version(baseChannels));
        RefinementDelta delta = RefinementDelta.Create(
            "delta-minimal", RefinementDeltaKind.Minimal, baseRevision, baseChannels,
            Channels(gain: -1.5, delay: 0.2), "ajuste");

        RefinementRefusal refusal = Assert.Throws<RefinementRefusal>(() =>
            delta.Apply(baseRevision, baseChannels, RefinementMemorySlot.A, "rev-a2", "v1"));
        Assert.Equal(RefinementCodes.SlotAProtectedCode, refusal.Code);

        // The delta is untouched: the base still fingerprints the same settings.
        Assert.Equal(RefinementFingerprint.Of(baseChannels), baseRevision.Fingerprint);
    }

    [Fact]
    public void ACandidateThatDropsOrAddsAChannelIsRefused()
    {
        ChannelConfig[] baseChannels = Channels(gain: 0.0, delay: 0.0);
        RefinementRevision baseRevision = RefinementRevision.Base(Version(baseChannels));

        RefinementRefusal refusal = Assert.Throws<RefinementRefusal>(() => RefinementDelta.Create(
            "delta-x", RefinementDeltaKind.Structural, baseRevision, baseChannels,
            new[] { baseChannels[0] }, "incompleto"));
        Assert.Equal(RefinementCodes.ChannelSetMismatchCode, refusal.Code);
    }

    private static ConfigVersion Version(IReadOnlyList<ChannelConfig> channels) =>
        new("v0", 0, ConfigKind.Raw, Now, null, null, Array.AsReadOnly(channels.ToArray()));

    private static ChannelConfig[] Channels(double gain, double delay, bool invert = false, double q = 1.0) =>
        new[]
        {
            new ChannelConfig("sub", delay, invert, gain, null, null, null, null, true,
                DeclaredPeqBank.Known(new[]
                {
                    new DeclaredPeqSlot(1, PeqBandType.Peaking, 60.0, gain, q, PeqQConvention.Rbj, false, "usuário")
                })),
            new ChannelConfig("mb-left", delay, false, gain, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };
}
