using System.Globalization;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Refinement;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The decision over the four candidates (T23.2): a gain inside the repeatability preserves A with the justification in
/// Portuguese, a gain above it recommends the candidate, and neither answer depends on the machine's culture.
/// </summary>
public sealed class RefinementDecisionTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ACandidateInsideTheRepeatabilityPreservesA()
    {
        // The candidate improves the worst junction dip by 0.05 dB: inside the 0.1 dB near-tie the junction method already
        // uses, so A is preserved with the justification in Portuguese.
        RefinementEvaluation evaluation = Decide(improvementDb: 0.05);

        Assert.True(evaluation.PreservedBase);
        Assert.Equal(RefinementDeltaKind.Unchanged, evaluation.Recommended.Kind);
        Assert.Contains("repetibilidade", evaluation.Justification, StringComparison.OrdinalIgnoreCase);
        Assert.All(
            evaluation.Candidates.Where(candidate => candidate.Kind != RefinementDeltaKind.Unchanged),
            candidate => Assert.True(candidate.Preserved));
    }

    [Fact]
    public void ACandidateAboveTheRepeatabilityIsRecommended()
    {
        RefinementEvaluation evaluation = Decide(improvementDb: 1.5);

        Assert.False(evaluation.PreservedBase);
        Assert.Equal(RefinementDeltaKind.Minimal, evaluation.Recommended.Kind);
        Assert.True(evaluation.Recommended.Comparison.GainDb > RefinementRepeatability.GainDb);
        Assert.Contains(
            evaluation.Candidates,
            candidate => candidate.Kind == RefinementDeltaKind.Unchanged && !candidate.Recommended);
    }

    [Fact]
    public void TheDecisionIsTheSameUnderBothCultures()
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            string english = Text(Decide(improvementDb: 1.5));

            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
            string portuguese = Text(Decide(improvementDb: 1.5));

            Assert.Equal(english, portuguese);
            Assert.DoesNotContain("NaN", english, StringComparison.Ordinal);
            Assert.DoesNotContain("Infinity", english, StringComparison.Ordinal);
            Assert.Contains(",", english, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void ADecisionWithoutAIsRefused()
    {
        RefinementMetrics metrics = Metrics(-4.0, 1.0, 2.0, 0);
        RefinementCandidate only = Candidate(
            RefinementDeltaKind.Minimal, "delta-minimal", RefinementRevision.Base(Version(Channels())),
            Channels(), Channels(gain: -1.0), metrics, metrics);

        Assert.Throws<ArgumentException>(() => RefinementCandidateBuilder.Decide(metrics, new[] { only }));
    }

    private static string Text(RefinementEvaluation evaluation) => string.Join(
        "|",
        evaluation.Justification,
        string.Join(
            ";",
            evaluation.Candidates.Select(candidate =>
                $"{candidate.Kind}:{candidate.Recommended}:{candidate.Preserved}:{candidate.Reason}")));

    private static RefinementEvaluation Decide(double improvementDb)
    {
        ChannelConfig[] channels = Channels();
        RefinementRevision baseRevision = RefinementRevision.Base(Version(channels));

        RefinementMetrics baseMetrics = Metrics(-4.0, 1.0, 2.0, 0);
        RefinementMetrics improvedMetrics = Metrics(-4.0 + improvementDb, 1.0, 2.0 - improvementDb, 2);

        RefinementCandidate unchanged = Candidate(
            RefinementDeltaKind.Unchanged, "delta-a", baseRevision, channels, channels, baseMetrics, baseMetrics);
        RefinementCandidate minimal = Candidate(
            RefinementDeltaKind.Minimal, "delta-minimal", baseRevision, channels,
            Channels(gain: -improvementDb), baseMetrics, improvedMetrics);

        return RefinementCandidateBuilder.Decide(baseMetrics, new[] { unchanged, minimal });
    }

    private static RefinementMetrics Metrics(double dip, double symmetry, double deviation, int changes) =>
        new(
            TimbreDifferenceDb: 0.0,
            TimbreDeviationDb: deviation,
            SymmetryDb: symmetry,
            new Dictionary<string, double?>(StringComparer.Ordinal)
            {
                ["grave"] = dip,
                ["midbass-mid"] = -1.0,
                ["mid-tweeter"] = -0.5
            },
            WorstJunctionDipDb: dip,
            ChangeCount: changes);

    private static RefinementCandidate Candidate(
        RefinementDeltaKind kind,
        string deltaId,
        RefinementRevision baseRevision,
        IReadOnlyList<ChannelConfig> baseChannels,
        IReadOnlyList<ChannelConfig> channels,
        RefinementMetrics baseMetrics,
        RefinementMetrics metrics)
    {
        RefinementDelta delta = RefinementDelta.Create(
            deltaId, kind, baseRevision, baseChannels, channels, "candidato");
        return new RefinementCandidate(
            kind, delta, metrics, RefinementMetricsReader.Compare(baseMetrics, metrics),
            Recommended: false, Preserved: false, Reason: string.Empty);
    }

    private static ConfigVersion Version(IReadOnlyList<ChannelConfig> channels) =>
        new("v0", 0, ConfigKind.Raw, Now, null, null, Array.AsReadOnly(channels.ToArray()));

    private static ChannelConfig[] Channels(double gain = 0.0) =>
        new[]
        {
            new ChannelConfig("sub", 0.0, false, gain, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty),
            new ChannelConfig("mb-left", 0.0, false, gain, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)
        };
}
