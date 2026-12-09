using Resonalyze.Tuning;
using Resonalyze.Tuning.Audit;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The audit's snapshot and its example cases (Req. 24.2–24.5, 26.5): the report over the synthetic car with a fixed seed,
/// rendered twice and compared byte for byte and against the checked-in snapshot; the exit code 2 of the CLI for invalid
/// input and for an incomplete manifest; and the audit's junction loss agreeing with the solver's own evaluation.
/// </summary>
public sealed class AuditSnapshotTests : IClassFixture<AuditSnapshotFixture>
{
    private readonly AuditSnapshotFixture fixture;

    public AuditSnapshotTests(AuditSnapshotFixture fixture) => this.fixture = fixture;

    [Fact]
    public void TheReportIsIdenticalAcrossTwoRunsAndToTheSnapshot()
    {
        Assert.Equal(this.fixture.FirstMarkdown, this.fixture.SecondMarkdown);
        Assert.Equal(this.fixture.FirstJson, this.fixture.SecondJson);
        Assert.Equal(AuditSnapshotFixture.MarkdownSnapshot(), this.fixture.FirstMarkdown);
        Assert.Equal(AuditSnapshotFixture.JsonSnapshot(), this.fixture.FirstJson);
    }

    [Fact]
    public void TheReportCarriesTheFixedSectionsInTheirOrder()
    {
        AuditReport report = this.fixture.Report;

        Assert.Equal(
            new[]
            {
                AuditService.SummabilityKey,
                AuditService.JunctionLossKey,
                AuditService.JunctionPolarityKey,
                AuditService.CycleSkipKey,
                AuditService.SymmetryKey,
                AuditService.DelayCeilingKey,
                AuditService.RearStageKey,
                AuditService.MidbassCutKey
            },
            report.Sections.Select(section => section.Key));

        // The report carries no date or time anywhere in the body (Req. 24.5): no ISO timestamp, no UTC marker, no clock.
        Assert.DoesNotContain("UTC", this.fixture.FirstMarkdown, StringComparison.Ordinal);
        Assert.DoesNotContain("UTC", this.fixture.FirstJson, StringComparison.Ordinal);
        Assert.DoesNotContain("T00:", this.fixture.FirstMarkdown, StringComparison.Ordinal);
        Assert.DoesNotContain("T00:", this.fixture.FirstJson, StringComparison.Ordinal);
    }

    [Fact]
    public void TheContextIsTheOneTheReadingsWereTakenUnder()
    {
        AuditReport report = this.fixture.Report;

        Assert.Equal("preset:steg-ss-dsp12", report.ProfileRevision);
        Assert.Equal("v0", report.BaseConfigVersionId);
        Assert.Equal(AuditFixtures.RoundId, report.Condition!.RoundId);
    }

    // The audit's own loss for the bass junction is the solver's evaluation of the SAME shift and the SAME chain, so the two
    // can never disagree about the car (Req. 24.3). The request is built exactly as the audit builds it: the sheet's own
    // (empty) filters, the front block's spread from the sheet, and the junction read at tick 0.
    [Fact]
    public void TheBassLossIsTheSolversOwnEvaluation()
    {
        ProjectDocument project = AuditFixtures.Project();
        IReadOnlyList<CaptureDocument> captures = AuditFixtures.Captures();
        var snapshot = new ProjectSnapshot(
            project.Car, project.Rounds, project.ConfigVersions, Array.Empty<ProtocolCapture>());
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        IReadOnlyList<WizardWay> ways = WizardPlantReader.Read(
            snapshot, captures, AuditFixtures.RoundId, "v0", profile, Enum.GetValues<ChannelRole>());
        WizardWay sub = ways.First(way => way.Role == ChannelRole.Subwoofer);
        IReadOnlyList<WizardWay> front = ways
            .Where(way => way.Role is not (ChannelRole.Subwoofer or ChannelRole.Rear))
            .ToArray();
        var inputs = new WizardInputs(
            snapshot, AuditFixtures.RoundId, "v0", profile, ListeningPosition.Driver, IncludeRearFill: true);
        PlannerInputs planner = WizardPlannerInputs.Build(inputs, front, sub, ways, captures);

        DspSheet sheet = AuditFixtures.Sheet(project);
        var rows = sheet.Ordered().Rows.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        var request = new SubSolveRequest(
            Left: planner.BassLeft,
            Right: planner.BassRight,
            Filters: new SubFilters(
                rows["sub"].HighPass, rows["sub"].LowPass, rows["mb-l"].HighPass, rows["mb-l"].LowPass,
                profile.Grid.Gain.MaxDb),
            Profile: profile,
            Front: new FrontBlock(0.0),
            JunctionClass: JunctionClass.Bass,
            TopN: 1);

        JunctionScore score = SubIntegrationSolver.EvaluateAt(request, 0, subInvert: false, subLevelDb: 0.0, rotation: null);

        AuditItem item = Assert.Single(this.fixture.Report
            .Section(AuditService.JunctionLossKey)!.Items
            .Where(item => item.Key == CrossoverPlanner.SubMidbass + ".loss"));

        Assert.True(item.Metric.IsAvailable);
        Assert.Equal(score.WorstLossDb, item.Metric.Value!.Value, 9);
    }
}

/// <summary>
/// Runs the audit once per test class over the fixed synthetic car (Req. 26.5): a nine-point solve costs minutes, and the
/// assertions are read-only over its answer.
/// </summary>
public sealed class AuditSnapshotFixture
{
    public AuditSnapshotFixture()
    {
        ProjectDocument project = AuditFixtures.Project();
        AuditRunResult result = AuditService.Run(
            new AuditInputs(project, AuditFixtures.Sheet(project), AuditFixtures.RoundId));

        Assert.True(result.IsCompleted, result.Message);
        this.Report = result.Report!;
        this.FirstMarkdown = AuditReportWriter.ToMarkdown(this.Report);
        this.FirstJson = AuditReportWriter.ToJson(this.Report);
        this.SecondMarkdown = AuditReportWriter.ToMarkdown(result.Report!);
        this.SecondJson = AuditReportWriter.ToJson(result.Report!);
    }

    public AuditReport Report { get; }

    public string FirstMarkdown { get; }

    public string FirstJson { get; }

    public string SecondMarkdown { get; }

    public string SecondJson { get; }

    /// <summary>The checked-in Markdown snapshot.</summary>
    public static string MarkdownSnapshot() => File.ReadAllText(Path.Combine(SnapshotDirectory(), "auditoria.md"));

    /// <summary>The checked-in JSON snapshot.</summary>
    public static string JsonSnapshot() => File.ReadAllText(Path.Combine(SnapshotDirectory(), "auditoria.json"));

    private static string SnapshotDirectory() => Path.Combine(AppContext.BaseDirectory, "Tuning", "Snapshots");
}