using System.Globalization;
using System.Text;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Example and edge-case tests for project serialization, atomic repository writes, session metadata preservation and
/// wizard session defaults (Req. 3.1, 4.1, 4.2, 4.5–4.10).
/// </summary>
public sealed class ProjectExampleTests : IDisposable
{
    private readonly string tempDir = Path.Combine(
        Path.GetTempPath(), $"sonalyze-project-examples-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void NewWizardSession_StartsWithDriverListeningPosition()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        WizardSessionSnapshot snapshot = state.GetSnapshot();

        Assert.Null(snapshot.ProjectId);
        Assert.Equal(ListeningPosition.Driver, snapshot.Car.ListeningPosition);
        Assert.Empty(snapshot.ConfigVersions);
        Assert.Empty(snapshot.Captures);

        // Even after switching to Both, starting a new project restores Driver (Req. 3.1).
        state.SetListeningPosition(ListeningPosition.Both);
        WizardSessionSnapshot reset = state.ResetNewProject("Outro Carro");
        Assert.Equal(ListeningPosition.Driver, reset.Car.ListeningPosition);
        Assert.Equal("Outro Carro", reset.ProjectName);
    }

    [Fact]
    public void TruncatedFile_IsRefusedInPortuguese_AndLeavesSessionIntact()
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        var repo = new ProjectRepository(tempDir);

        SetupSampleProjectState(state, session, captureId: "cap-intact-1", roundId: "r1");
        Assert.True(state.Save(repo, "carro-ativo", "Carro Ativo").Result.IsSaved);

        ProjectDocument brokenDoc = CreateMinimalProject("arquivo-truncado");
        string fullJson = ProjectSerializer.Serialize(brokenDoc);
        Directory.CreateDirectory(tempDir);
        string truncatedPath = Path.Combine(tempDir, "arquivo-truncado" + ProjectRepository.FileExtension);
        File.WriteAllText(truncatedPath, fullJson[..(fullJson.Length / 2)], Encoding.UTF8);

        ProjectLoadResult loadResult = state.Load(repo, "arquivo-truncado");

        Assert.False(loadResult.IsLoaded);
        Assert.Equal(ProjectLoadStatus.Corrupt, loadResult.Status);
        Assert.Equal(ProjectSerializer.CorruptCode, loadResult.Code);
        Assert.Null(loadResult.Project);
        Assert.StartsWith("O arquivo do projeto está corrompido:", loadResult.Message);

        // Current session stays completely intact (Req. 4.8).
        WizardSessionSnapshot after = state.GetSnapshot();
        Assert.Equal("carro-ativo", after.ProjectId);
        Assert.Equal("Carro Ativo", after.ProjectName);
        Assert.Single(after.ConfigVersions);
        Assert.Single(session.GetAll());
        Assert.NotNull(session.TryGet("cap-intact-1"));
    }

    [Fact]
    public void FormatVersion99_IsRefusedInPortuguese_AndLeavesSessionIntact()
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        var repo = new ProjectRepository(tempDir);

        SetupSampleProjectState(state, session, captureId: "cap-intact-99", roundId: "r1");
        Assert.True(state.Save(repo, "carro-ativo", "Carro Ativo").Result.IsSaved);

        string jsonV1 = ProjectSerializer.Serialize(CreateMinimalProject("versao-futura"));
        string jsonV99 = jsonV1.Replace("\"formatVersion\": 1", "\"formatVersion\": 99", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(tempDir, "versao-futura" + ProjectRepository.FileExtension), jsonV99, Encoding.UTF8);

        ProjectLoadResult loadResult = state.Load(repo, "versao-futura");

        Assert.False(loadResult.IsLoaded);
        Assert.Equal(ProjectLoadStatus.UnknownFormatVersion, loadResult.Status);
        Assert.Equal(ProjectSerializer.UnknownFormatVersionCode, loadResult.Code);
        Assert.Contains("99", loadResult.Message);
        Assert.Contains("1", loadResult.Message);
        Assert.Contains("versão", loadResult.Message, StringComparison.OrdinalIgnoreCase);

        // Current session stays untouched (Req. 4.8).
        WizardSessionSnapshot after = state.GetSnapshot();
        Assert.Equal("carro-ativo", after.ProjectId);
        Assert.NotNull(session.TryGet("cap-intact-99"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Civic_STEG")]
    [InlineData("../fora")]
    [InlineData("-inicio")]
    [InlineData("fim-")]
    [InlineData("duplo--hifen")]
    [InlineData("a/b")]
    public void InvalidId_IsRefusedInPortuguese_WithoutTouchingDiskOrSession(string badId)
    {
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        var repo = new ProjectRepository(tempDir);

        SetupSampleProjectState(state, session, captureId: "cap-id-check", roundId: "r1");
        Assert.True(state.Save(repo, "carro-valido", "Carro Válido").Result.IsSaved);

        ProjectSaveOutcome saveOutcome = state.Save(repo, badId);
        Assert.False(saveOutcome.Result.IsSaved);
        Assert.Equal(ProjectSaveStatus.InvalidId, saveOutcome.Result.Status);
        Assert.Equal(ProjectRepository.InvalidIdCode, saveOutcome.Result.Code);
        Assert.Contains("inválido", saveOutcome.Result.Message);

        ProjectLoadResult loadResult = state.Load(repo, badId);
        Assert.False(loadResult.IsLoaded);
        Assert.Equal(ProjectLoadStatus.InvalidId, loadResult.Status);
        Assert.Equal(ProjectRepository.InvalidIdCode, loadResult.Code);
        Assert.Contains("inválido", loadResult.Message);

        // Open project and captures did not change.
        Assert.Equal("carro-valido", state.GetSnapshot().ProjectId);
        Assert.NotNull(session.TryGet("cap-id-check"));
        Assert.Single(repo.List());
    }

    [Theory]
    [InlineData(FailureStage.WriteTmp)]
    [InlineData(FailureStage.Move)]
    public void InjectedWriteFailure_PreservesPreviousProjectFile_AndCleansUpTmp(FailureStage stage)
    {
        var faultyFs = new FaultyProjectFileSystem(PhysicalProjectFileSystem.Instance);
        var repo = new ProjectRepository(tempDir, faultyFs);

        ProjectDocument original = CreateMinimalProject("civic-steg", name: "Versão Original", note: "primeiro save");
        Assert.True(repo.Save(original).IsSaved);

        string expectedPath = Path.Combine(tempDir, "civic-steg" + ProjectRepository.FileExtension);
        string originalBytes = File.ReadAllText(expectedPath, Encoding.UTF8);

        faultyFs.FailAt = stage;
        ProjectDocument updated = CreateMinimalProject("civic-steg", name: "Versão Falha", note: "segundo save");
        ProjectSaveResult failedSave = repo.Save(updated);

        Assert.False(failedSave.IsSaved);
        Assert.Equal(ProjectSaveStatus.WriteFailed, failedSave.Status);
        Assert.Equal(ProjectRepository.WriteFailedCode, failedSave.Code);
        Assert.Contains("continua intacta", failedSave.Message);

        // Temporary file must be deleted and previous content preserved verbatim (Req. 4.10).
        Assert.False(File.Exists(Path.Combine(tempDir, "civic-steg" + ProjectRepository.TemporaryFileExtension)));
        Assert.Equal(originalBytes, File.ReadAllText(expectedPath, Encoding.UTF8));

        ProjectLoadResult reloaded = repo.Load("civic-steg");
        Assert.True(reloaded.IsLoaded);
        Assert.Equal("Versão Original", reloaded.Project.Name);
        Assert.Equal("primeiro save", Assert.Single(reloaded.Project.ConfigVersions).Note);
    }

    [Fact]
    public void MeasurementSessionStore_PreservesExistingCalls_AndStoresOptionalProjectMetadata()
    {
        double[] ir = new double[512];
        ir[64] = 0.75;

        // Legacy signature (no project metadata) keeps working and estimates single-sweep coherence.
        StoredMeasurementRecord legacy = MeasurementSessionStore.Save(
            "t26-legacy-call",
            48_000,
            ir,
            64,
            null,
            true,
            20,
            20_000,
            id: "t26-legacy-call");
        Assert.Null(legacy.ChannelId);
        Assert.Null(legacy.PointId);
        Assert.Null(legacy.RoundId);
        Assert.Equal(CaptureSource.Native, legacy.Source);
        Assert.Equal(CaptureKind.Acoustic, legacy.Kind);
        Assert.False(legacy.IsMinimumPhase);
        Assert.NotNull(legacy.Coherence);

        // REW save with project metadata preserves Coherence == null and all optional fields.
        var quality = new QualityVerdict(
            CheckStatus.NotEvaluated,
            [new QualityCheck("COHERENCE", CheckStatus.NotEvaluated, "Sem coerência no REW.", null, 0.8)]);
        var distortion = new DistortionRecord(
            [100.0],
            [0.0],
            new Dictionary<int, double?[]> { [2] = [0.01] },
            [0.01],
            [1e-4],
            Array.Empty<int>(),
            Array.Empty<string>());

        StoredMeasurementRecord rew = MeasurementSessionStore.Save(
            name: "t26-rew-call",
            sampleRate: 48_000,
            impulseResponse: ir,
            peakIndex: 64,
            coherence: null,
            hasLoopbackReference: true,
            lowFrequencyHz: 20.0,
            highFrequencyHz: 20_000.0,
            id: "t26-rew-call",
            channelId: "sub",
            pointId: "p5",
            roundId: "r1",
            source: CaptureSource.Rew,
            kind: CaptureKind.Acoustic,
            isMinimumPhase: false,
            distortion: distortion,
            quality: quality,
            sum: null,
            calibrationApplied: false);

        Assert.Null(rew.Coherence);
        Assert.Equal("sub", rew.ChannelId);
        Assert.Equal("p5", rew.PointId);
        Assert.Equal("r1", rew.RoundId);
        Assert.Equal(CaptureSource.Rew, rew.Source);
        Assert.Equal(CaptureKind.Acoustic, rew.Kind);
        Assert.Same(distortion, rew.Distortion);
        Assert.Same(quality, rew.Quality);

        CaptureDocument mapped = ProjectMapper.ToCaptureDocument(rew);
        StoredMeasurementRecord restored = ProjectMapper.ToSessionRecord(mapped);
        Assert.Equal(rew.Id, restored.Id);
        Assert.Equal(rew.ChannelId, restored.ChannelId);
        Assert.Equal(rew.PointId, restored.PointId);
        Assert.Equal(rew.RoundId, restored.RoundId);
        Assert.Equal(rew.Source, restored.Source);
        Assert.Equal(rew.Kind, restored.Kind);
        Assert.Null(restored.Coherence);
        Assert.Equal(quality.Overall, restored.Quality?.Overall);
    }

    [Fact]
    public void ResolveRootDirectory_UsesDefaultOrExpandsTilde()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal(
            Path.Combine(home, "Documents", "SonalyzeSmartTune", "Projetos"),
            ProjectRepository.ResolveRootDirectory(null));
        Assert.Equal(
            Path.Combine(home, "Documents", "SonalyzeSmartTune", "Projetos"),
            ProjectRepository.ResolveRootDirectory("   "));
        Assert.Equal(
            Path.GetFullPath(Path.Combine(home, "meus-projetos")),
            ProjectRepository.ResolveRootDirectory("~/meus-projetos"));
    }

    internal static void SetupSampleProjectState(
        WizardSessionState state,
        InMemoryCaptureSession session,
        string captureId,
        string roundId)
    {
        state.SetCarSetup(new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            [new ChannelSetup("sub", "Subwoofer", 7, ChannelRole.Subwoofer, ChannelSide.Mono, 255.0)]));

        var v0 = new ConfigVersion(
            string.Empty,
            0,
            ConfigKind.Raw,
            DateTimeOffset.UtcNow,
            "v0 inicial",
            null,
            [
                new ChannelConfig(
                    "sub",
                    0.0,
                    false,
                    0.0,
                    new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 20.0),
                    null,
                    null,
                    null,
                    FiltersDeclared: true)
            ]);
        ConfigVersion appended = state.AppendConfigVersion(v0);
        state.AddRound(new RoundDocument(roundId, appended.Id, 48_000, CaptureSource.Native, DateTimeOffset.UtcNow));

        double[] ir = new double[256];
        ir[32] = 0.5;
        StoredMeasurementRecord record = MeasurementSessionStore.Save(
            name: "Sub (p5)",
            sampleRate: 48_000,
            impulseResponse: ir,
            peakIndex: 32,
            id: captureId,
            channelId: "sub",
            pointId: "p5",
            roundId: roundId,
            source: CaptureSource.Native,
            kind: CaptureKind.Acoustic);
        session.AddOrUpdate(record);
    }

    private static ProjectDocument CreateMinimalProject(string id, string name = "Projeto Teste", string? note = null)
    {
        DateTimeOffset now = new(2026, 11, 24, 22, 0, 0, TimeSpan.Zero);
        return new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: id,
            Name: name,
            CreatedUtc: now,
            UpdatedUtc: now,
            Car: new CarSetup(
                ListeningPosition.Driver,
                SteeringSide.Lhd,
                [new ChannelSetup("sub", "Subwoofer", 7, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0)]),
            Profile: ProjectMapper.ToProfileState(DeviceProfile.FromPreset("steg-ss-dsp12")),
            Target: null,
            ConfigVersions:
            [
                new ConfigVersion(
                    "v0",
                    0,
                    ConfigKind.Raw,
                    now,
                    note,
                    null,
                    [new ChannelConfig("sub", 0, false, 0, null, null, null, null, true)])
            ],
            Rounds: Array.Empty<RoundDocument>(),
            Captures: Array.Empty<CaptureDocument>(),
            Variants: Array.Empty<VariantDocument>());
    }

    public enum FailureStage
    {
        WriteTmp,
        Move
    }

    private sealed class FaultyProjectFileSystem(IProjectFileSystem inner) : IProjectFileSystem
    {
        public FailureStage? FailAt { get; set; }

        public void CreateDirectory(string path) => inner.CreateDirectory(path);

        public void WriteAllTextDurably(string path, string contents)
        {
            if (FailAt == FailureStage.WriteTmp)
            {
                // Simulate a partial write on the .tmp file before disk failure.
                inner.WriteAllTextDurably(path, contents[..Math.Min(24, contents.Length)]);
                throw new IOException("Disco cheio simulado durante gravação temporária.");
            }

            inner.WriteAllTextDurably(path, contents);
        }

        public void Move(string sourcePath, string destinationPath)
        {
            if (FailAt == FailureStage.Move)
            {
                throw new IOException("Falha simulada ao substituir o arquivo do projeto.");
            }

            inner.Move(sourcePath, destinationPath);
        }

        public void DeleteFile(string path) => inner.DeleteFile(path);

        public string ReadAllText(string path) => inner.ReadAllText(path);

        public IReadOnlyList<ProjectFileEntry> EnumerateFiles(string directory, string searchPattern) =>
            inner.EnumerateFiles(directory, searchPattern);
    }
}
