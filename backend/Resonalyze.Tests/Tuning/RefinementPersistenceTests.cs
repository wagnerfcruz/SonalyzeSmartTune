using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Refinement;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The refinement session (T23.3): applying a delta into memory B, returning to A, the refusals, and the session's
/// round-trip through the project file — a project written before the sessions still loads, and the settings the accepted
/// delta dials come back exactly.
/// </summary>
public sealed class RefinementPersistenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheSessionAppliesIntoMemoryBAndReturnsToA()
    {
        ChannelConfig[] baseChannels = Channels(gain: 0.0, delay: 0.0);
        RefinementRevision baseRevision = RefinementRevision.Base(Version(baseChannels));
        RefinementDelta delta = RefinementDelta.Create(
            "delta-minimal", RefinementDeltaKind.Minimal, baseRevision, baseChannels,
            Channels(gain: -1.5, delay: 0.2), "ajuste");

        RefinementSessionDocument session = Session(baseRevision, delta);

        Assert.True(session.IsOnBase);
        Assert.Equal(RefinementMemorySlot.A, session.CurrentSlot);

        RefinementSessionDocument applied = RefinementSessionLog.Accept(
            session, delta, baseChannels, "rev-b1", "v1", Now);

        Assert.False(applied.IsOnBase);
        Assert.Equal(RefinementMemorySlot.B, applied.CurrentSlot);
        Assert.Equal("rev-b1", applied.CurrentRevision.RevisionId);
        Assert.Equal(delta.Fingerprint, applied.CurrentRevision.Fingerprint);
        Assert.Equal(RefinementMemorySlot.B, applied.CurrentRevision.Slot);

        // The base is intact: it is still A, with A's fingerprint.
        Assert.Equal(RefinementMemorySlot.A, applied.Base.Slot);
        Assert.Equal(baseRevision.Fingerprint, applied.Base.Fingerprint);

        RefinementSessionDocument returned = RefinementSessionLog.ReturnToBase(applied, Now);
        Assert.True(returned.IsOnBase);
        Assert.Equal(RefinementMemorySlot.A, returned.CurrentSlot);
        Assert.Equal("rev-a", returned.CurrentRevision.RevisionId);
        Assert.True(RefinementDelta.SameSettings(baseChannels, returned.CurrentChannels(baseChannels)));

        // The accepted revision stays recorded, so the operator can go back to it.
        Assert.NotNull(returned.Applied);
        Assert.Equal("rev-b1", returned.Applied!.Revision.RevisionId);
    }

    [Fact]
    public void AcceptingADeltaTheSessionNeverEvaluatedIsRefused()
    {
        ChannelConfig[] baseChannels = Channels(gain: 0.0, delay: 0.0);
        RefinementRevision baseRevision = RefinementRevision.Base(Version(baseChannels));
        RefinementDelta recorded = RefinementDelta.Create(
            "delta-minimal", RefinementDeltaKind.Minimal, baseRevision, baseChannels,
            Channels(gain: -1.5, delay: 0.0), "ajuste");
        RefinementDelta other = RefinementDelta.Create(
            "delta-other", RefinementDeltaKind.Structural, baseRevision, baseChannels,
            Channels(gain: -4.0, delay: 0.0), "outro");

        RefinementSessionDocument session = Session(baseRevision, recorded);

        RefinementRefusal refusal = Assert.Throws<RefinementRefusal>(() =>
            RefinementSessionLog.Accept(session, other, baseChannels, "rev-b1", "v1", Now));
        Assert.Equal(RefinementSessionLog.UnknownDeltaCode, refusal.Code);
    }

    [Fact]
    public void AcceptingTheEmptyDeltaIsRefusedBecauseItIsA()
    {
        ChannelConfig[] baseChannels = Channels(gain: 0.0, delay: 0.0);
        RefinementRevision baseRevision = RefinementRevision.Base(Version(baseChannels));
        RefinementDelta empty = RefinementDelta.Unchanged(baseRevision, baseChannels);
        RefinementSessionDocument session = Session(baseRevision, empty);

        RefinementRefusal refusal = Assert.Throws<RefinementRefusal>(() =>
            RefinementSessionLog.Accept(session, empty, baseChannels, "rev-b1", "v1", Now));
        Assert.Equal(RefinementCodes.NoChangeCode, refusal.Code);
    }

    [Fact]
    public void ASessionOnBWithNoAppliedDeltaIsRefusedAsContent()
    {
        ChannelConfig[] baseChannels = Channels(gain: 0.0, delay: 0.0);
        RefinementRevision baseRevision = RefinementRevision.Base(Version(baseChannels));
        RefinementSessionDocument session = Session(baseRevision, RefinementDelta.Unchanged(baseRevision, baseChannels));

        Assert.Null(RefinementSessionLog.FindProblem(session));
        Assert.NotNull(RefinementSessionLog.FindProblem(session with { CurrentSlot = RefinementMemorySlot.B }));
    }

    [Fact]
    public void TheSessionSurvivesTheProjectFile()
    {
        ChannelConfig[] baseChannels = Channels(gain: 0.0, delay: 0.0);
        RefinementRevision baseRevision = RefinementRevision.Base(Version(baseChannels));
        RefinementDelta delta = RefinementDelta.Create(
            "delta-minimal", RefinementDeltaKind.Minimal, baseRevision, baseChannels,
            Channels(gain: -1.5, delay: 0.2), "ajuste");
        RefinementSessionDocument applied = RefinementSessionLog.Accept(
            Session(baseRevision, delta), delta, baseChannels, "rev-b1", "v1", Now);

        ProjectDocument project = Project(baseChannels) with
        {
            RefinementSessions = new[] { applied }
        };

        string json = ProjectSerializer.Serialize(project);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(json);

        Assert.True(loaded.IsLoaded, loaded.Message);
        RefinementSessionDocument session = Assert.Single(loaded.Project!.Refinements);
        Assert.Equal("ref-1", session.Id);
        Assert.False(session.IsOnBase);
        Assert.Equal("rev-b1", session.Applied!.Revision.RevisionId);
        Assert.Equal(RefinementMemorySlot.B, session.Applied.Revision.Slot);
        Assert.Equal(baseRevision.Fingerprint, session.Base.Fingerprint);
        Assert.Equal(2, session.Applied.Channels.Count);
        Assert.Equal(-1.5, session.Applied.Channels[0].GainDb, 12);
    }

    [Fact]
    public void AProjectWrittenBeforeTheRefinementsStillLoads()
    {
        ProjectDocument project = Project(Channels(gain: 0.0, delay: 0.0));
        var root = System.Text.Json.Nodes.JsonNode.Parse(ProjectSerializer.Serialize(project))!.AsObject();
        Assert.True(root.Remove("refinementSessions"));
        string withoutRefinements = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

        ProjectLoadResult loaded = ProjectSerializer.Deserialize(withoutRefinements);

        Assert.True(loaded.IsLoaded, loaded.Message);
        Assert.Empty(loaded.Project!.Refinements);
        Assert.Null(loaded.Project.RefinementSessions);
    }

    private static RefinementSessionDocument Session(RefinementRevision baseRevision, RefinementDelta delta)
    {
        RefinementCandidate candidate = new(
            delta.Kind,
            delta,
            new RefinementMetrics(null, null, null, new Dictionary<string, double?>(), null, 0),
            RefinementMetricsReader.Compare(
                new RefinementMetrics(null, null, null, new Dictionary<string, double?>(), null, 0),
                new RefinementMetrics(null, null, null, new Dictionary<string, double?>(), null, delta.ChangeCount)),
            Recommended: false,
            Preserved: false,
            Reason: "candidato");

        RefinementCandidate unchanged = candidate with
        {
            Kind = RefinementDeltaKind.Unchanged,
            Delta = RefinementDelta.Unchanged(baseRevision, delta.Channels, "delta-a")
        };

        RefinementEvaluation evaluation = new(
            candidate.Metrics,
            new[] { unchanged, candidate },
            unchanged,
            PreservedBase: true,
            "justificativa");

        return RefinementSessionLog.Create(
            "ref-1", "r0", baseRevision.ConfigVersionId, baseRevision, evaluation, Now);
    }

    private static ProjectDocument Project(IReadOnlyList<ChannelConfig> channels) =>
        new(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "ref-projeto",
            Name: "Projeto",
            CreatedUtc: Now,
            UpdatedUtc: Now,
            Car: new CarSetup(
                ListeningPosition.Driver,
                SteeringSide.Lhd,
                Array.AsReadOnly(new[]
                {
                    new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
                    new ChannelSetup("mb-left", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0)
                })),
            Profile: new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
            Target: null,
            ConfigVersions: Array.AsReadOnly(new[] { Version(channels) }),
            Rounds: Array.AsReadOnly(new[]
            {
                new RoundDocument("r0", "v0", 48_000, CaptureSource.Native, Now)
            }),
            Captures: Array.Empty<CaptureDocument>(),
            Variants: Array.Empty<VariantDocument>());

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
