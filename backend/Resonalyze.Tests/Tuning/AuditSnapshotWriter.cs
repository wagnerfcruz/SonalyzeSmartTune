using System.Globalization;
using Resonalyze.Tuning.Audit;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Writes the audit's checked-in snapshot (Req. 26.5). It is a generator, not a test: it is skipped unless the environment
/// variable <c>RESONALYZE_WRITE_SNAPSHOTS</c> is set to <c>1</c>, so a normal test run never rewrites the fixtures.
/// </summary>
public sealed class AuditSnapshotWriter
{
    [Fact]
    public void WriteWhenAsked()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("RESONALYZE_WRITE_SNAPSHOTS"), "1", StringComparison.Ordinal))
        {
            return;
        }

        ProjectDocument project = AuditFixtures.Project();
        AuditRunResult result = AuditService.Run(
            new AuditInputs(project, AuditFixtures.Sheet(project), AuditFixtures.RoundId));
        Assert.True(result.IsCompleted, result.Message);

        string directory = Path.Combine(RepositoryRoot(), "backend", "Resonalyze.Tests", "Tuning", "Snapshots");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, AuditReportWriter.MarkdownFileName),
            AuditReportWriter.ToMarkdown(result.Report!));
        File.WriteAllText(Path.Combine(directory, AuditReportWriter.JsonFileName),
            AuditReportWriter.ToJson(result.Report!));
    }

    private static string RepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "CLAUDE.md")))
        {
            directory = Path.GetDirectoryName(directory);
        }

        return directory ?? throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }
}