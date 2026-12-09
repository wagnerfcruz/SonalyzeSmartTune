using Resonalyze.Audit;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Audit;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Sheets;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The audit CLI's example cases (Req. 24.1, 24.4, 26.5): a report written from a project file, the exit code 2 for
/// invalid input and for an incomplete manifest, the same audit from a folder of REW exports, and the exit code 3 for an
/// unexpected error that names the exception type without its stack.
/// </summary>
public sealed class AuditCommandTests : IDisposable
{
    private readonly string root;

    public AuditCommandTests()
    {
        this.root = Path.Combine(Path.GetTempPath(), "resonalyze-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this.root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(this.root, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temporary directory never fails a test.
        }
    }

    [Fact]
    public void AProjectAndASheetProduceBothFiles()
    {
        string projectPath = this.WriteProject();
        string sheetPath = this.WriteSheet();
        string outDirectory = Path.Combine(this.root, "saida");

        (int code, string stdout, string stderr) = Run(
            "--project", projectPath, "--config", sheetPath, "--out", outDirectory);

        Assert.Equal(AuditCommand.ExitOk, code);
        Assert.Empty(stderr);
        Assert.Contains("auditoria.md", stdout, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(outDirectory, AuditReportWriter.MarkdownFileName)));
        Assert.True(File.Exists(Path.Combine(outDirectory, AuditReportWriter.JsonFileName)));
    }

    [Fact]
    public void TheCsvSheetAuditsLikeTheJsonOne()
    {
        string projectPath = this.WriteProject();
        string jsonPath = this.WriteSheet();
        string csvPath = Path.Combine(this.root, "folha.csv");
        File.WriteAllText(csvPath, DspSheetCsv.Write(AuditFixtures.Sheet(AuditFixtures.Project())));

        string firstOut = Path.Combine(this.root, "json");
        string secondOut = Path.Combine(this.root, "csv");
        Assert.Equal(AuditCommand.ExitOk, Run("--project", projectPath, "--config", jsonPath, "--out", firstOut).Code);
        Assert.Equal(AuditCommand.ExitOk, Run("--project", projectPath, "--config", csvPath, "--out", secondOut).Code);

        Assert.Equal(
            File.ReadAllText(Path.Combine(firstOut, AuditReportWriter.MarkdownFileName)),
            File.ReadAllText(Path.Combine(secondOut, AuditReportWriter.MarkdownFileName)));
    }

    [Fact]
    public void AMissingProjectIsInvalidInput()
    {
        string sheetPath = this.WriteSheet();

        (int code, string _, string stderr) = Run(
            "--project", Path.Combine(this.root, "nao-existe.sstproj.json"), "--config", sheetPath,
            "--out", Path.Combine(this.root, "saida"));

        Assert.Equal(AuditCommand.ExitInvalidInput, code);
        Assert.Contains("não existe", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void ACorruptProjectIsInvalidInput()
    {
        string projectPath = Path.Combine(this.root, "corrompido.sstproj.json");
        File.WriteAllText(projectPath, "{ isto não é um projeto }");
        string sheetPath = this.WriteSheet();

        (int code, string _, string stderr) = Run(
            "--project", projectPath, "--config", sheetPath, "--out", Path.Combine(this.root, "saida"));

        Assert.Equal(AuditCommand.ExitInvalidInput, code);
        Assert.NotEmpty(stderr);
    }

    [Fact]
    public void AnIncompleteSheetIsInvalidInput()
    {
        string projectPath = this.WriteProject();

        // A sheet that leaves the rear channels out: the audit refuses it instead of auditing half a car (Req. 24.4).
        ProjectDocument project = AuditFixtures.Project();
        DspSheet full = AuditFixtures.Sheet(project);
        DspSheet partial = full with
        {
            Rows = Array.AsReadOnly(full.Rows
                .Where(row => !row.ChannelId.StartsWith("rear-", StringComparison.Ordinal))
                .ToArray())
        };
        string sheetPath = Path.Combine(this.root, "folha-incompleta.json");
        File.WriteAllText(sheetPath, DspSheetJson.Write(partial));

        (int code, string _, string stderr) = Run(
            "--project", projectPath, "--config", sheetPath, "--out", Path.Combine(this.root, "saida"));

        Assert.Equal(AuditCommand.ExitInvalidInput, code);
        Assert.Contains("não cobre todo o carro", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void AnIncompleteManifestIsInvalidInput()
    {
        string rewDirectory = Path.Combine(this.root, "rew");
        Directory.CreateDirectory(rewDirectory);
        string manifestPath = Path.Combine(this.root, "manifesto.json");

        // No channels at all: the manifest is incomplete (Req. 24.4).
        File.WriteAllText(
            manifestPath,
            "{\"formatVersion\":1,\"roundId\":\"r1\",\"sampleRateHz\":48000,\"channels\":[]}");
        string sheetPath = this.WriteSheet();

        (int code, string _, string stderr) = Run(
            "--rew-dir", rewDirectory, "--manifest", manifestPath, "--config", sheetPath,
            "--out", Path.Combine(this.root, "saida"));

        Assert.Equal(AuditCommand.ExitInvalidInput, code);
        Assert.Contains("nenhum canal", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void ARewFolderWithAManifestAuditsTheSameCar()
    {
        // The synthetic car's captures written as REW text exports, one file per channel and point, with a manifest that
        // names every channel — so the audit reads the same car through the REW path (Req. 24.1).
        string rewDirectory = Path.Combine(this.root, "rew");
        Directory.CreateDirectory(rewDirectory);
        ProjectDocument project = AuditFixtures.Project();
        var channels = new List<string>();
        foreach (ChannelSetup channel in project.Car.Channels.OrderBy(c => c.ChannelId, StringComparer.Ordinal))
        {
            var files = new List<string>();
            foreach (string point in Resonalyze.Tuning.Wizard.ListeningPresetEvaluator.DriverPoints)
            {
                CaptureDocument capture = project.Captures.First(candidate =>
                    string.Equals(candidate.ChannelId, channel.ChannelId, StringComparison.Ordinal) &&
                    string.Equals(candidate.PointId, point, StringComparison.Ordinal));
                double[] impulse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
                string fileName = $"{channel.ChannelId}-{point}.txt";
                File.WriteAllText(
                    Path.Combine(rewDirectory, fileName),
                    RewImpulseTextWriter.Write(impulse, AuditFixtures.SampleRate, 0.0, capture.PeakIndex));
                files.Add($"\"{point}\":\"{fileName}\"");
            }

            channels.Add(
                $"{{\"channelId\":\"{channel.ChannelId}\",\"displayName\":\"{channel.ChannelId}\"," +
                $"\"role\":\"{channel.Role}\",\"side\":\"{channel.Side}\",\"tapeDistanceCm\":95.0," +
                $"\"files\":{{{string.Join(",", files)}}}}}");
        }

        string manifestPath = Path.Combine(this.root, "manifesto.json");
        File.WriteAllText(
            manifestPath,
            "{\"formatVersion\":1,\"roundId\":\"r1\",\"sampleRateHz\":48000,\"channels\":[" +
            string.Join(",", channels) + "]}");
        string sheetPath = this.WriteSheet();
        string outDirectory = Path.Combine(this.root, "rew-saida");

        (int code, string _, string stderr) = Run(
            "--rew-dir", rewDirectory, "--manifest", manifestPath, "--config", sheetPath, "--out", outDirectory);

        Assert.True(code == AuditCommand.ExitOk, stderr);
        Assert.True(File.Exists(Path.Combine(outDirectory, AuditReportWriter.MarkdownFileName)));
    }

    [Fact]
    public void AnUnexpectedErrorNamesTheExceptionTypeWithoutItsStack()
    {
        // The output writer throws: the command must still answer with the exit code 3 and a message naming the type, and
        // never let the exception escape (Req. 24.4, design's error table). The message names the type and carries no
        // stack: no "at " frames and no "em " frames of a Portuguese stack trace.
        var output = new ThrowingWriter();
        var stderr = new StringWriter();
        int code = AuditCommand.Run(new[] { AuditCommand.HelpOption }, output, stderr);

        Assert.Equal(AuditCommand.ExitUnexpected, code);
        string text = stderr.ToString();
        Assert.Contains(nameof(InvalidOperationException), text, StringComparison.Ordinal);
        Assert.DoesNotContain("at ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("em ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("StackTrace", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("../fora-da-pasta.txt")]
    [InlineData("sub/../../fora-da-pasta.txt")]
    public void AManifestFileOutsideTheExportFolderIsRefused(string file)
    {
        // An absolute path, or one that climbs out of the export folder with "..", would let a manifest read any file on the
        // machine: the CLI answers with the exit code 2 and a Portuguese message (Req. 24.4).
        string rewDirectory = Path.Combine(this.root, "rew");
        Directory.CreateDirectory(rewDirectory);
        string manifestPath = Path.Combine(this.root, "manifesto-fora.json");
        File.WriteAllText(
            manifestPath,
            "{\"formatVersion\":1,\"roundId\":\"r1\",\"sampleRateHz\":48000,\"channels\":[" +
            "{\"channelId\":\"sub\",\"displayName\":\"Sub\",\"role\":\"Subwoofer\",\"side\":\"Mono\"," +
            "\"tapeDistanceCm\":250.0,\"files\":{\"p1\":\"" + file.Replace("\\", "\\\\", StringComparison.Ordinal) +
            "\"}}]}");
        string sheetPath = this.WriteSheet();

        (int code, string _, string stderr) = Run(
            "--rew-dir", rewDirectory, "--manifest", manifestPath, "--config", sheetPath,
            "--out", Path.Combine(this.root, "saida-fora"));

        Assert.Equal(AuditCommand.ExitInvalidInput, code);
        Assert.Contains("relativo", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void NoArgumentsPrintTheUsageAndFail()
    {
        (int code, string stdout, string stderr) = Run();

        Assert.Equal(AuditCommand.ExitInvalidInput, code);
        Assert.Contains("Uso:", stdout, StringComparison.Ordinal);
        Assert.Empty(stderr);
    }

    [Fact]
    public void BothProjectAndRewDirectoryAreRefused()
    {
        (int code, string _, string stderr) = Run(
            "--project", "a.json", "--rew-dir", "b", "--manifest", "c.json", "--config", "d.json");

        Assert.Equal(AuditCommand.ExitInvalidInput, code);
        Assert.Contains("não os dois", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void ARewDirectoryWithoutAManifestIsRefused()
    {
        (int code, string _, string stderr) = Run("--rew-dir", this.root, "--config", "folha.json");

        Assert.Equal(AuditCommand.ExitInvalidInput, code);
        Assert.Contains("--manifest", stderr, StringComparison.Ordinal);
    }

    private (int Code, string Stdout, string Stderr) Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int code = AuditCommand.Run(args, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }

    private string WriteProject()
    {
        string path = Path.Combine(this.root, "carro.sstproj.json");
        File.WriteAllText(path, ProjectSerializer.Serialize(AuditFixtures.Project()));
        return path;
    }

    private string WriteSheet()
    {
        string path = Path.Combine(this.root, "folha.json");
        File.WriteAllText(path, DspSheetJson.Write(AuditFixtures.Sheet(AuditFixtures.Project())));
        return path;
    }

    private sealed class ThrowingWriter : TextWriter
    {
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

        public override void Write(char value) => throw new InvalidOperationException("saída indisponível");

        public override void Write(string? value) => throw new InvalidOperationException("saída indisponível");
    }
}