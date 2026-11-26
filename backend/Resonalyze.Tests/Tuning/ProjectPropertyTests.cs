using System.Text.Json;
using System.Text.Json.Nodes;
using FsCheck.Xunit;
using Resonalyze.Api.Services;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Property tests for project persistence (Properties 2–4, Req. 3.2, 4.1–4.6, 4.9).
/// </summary>
public sealed class ProjectPropertyTests
{
    // Feature: car-audio-alignment-wizard, Property 2: Ida e volta do projeto
    // **Validates: Requirements 3.2, 4.1, 4.2, 4.3, 4.4**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(ProjectGenerators) })]
    public void Project_RoundTrip_PreservesIrSamplesWithinFloat32Tolerance_BitExactOnRepeat_AndRestoresSession(
        ProjectRoundTripCase sample)
    {
        ProjectDocument original = sample.Document;

        // 1. First serialize -> deserialize round-trip (Req. 4.1, 4.3).
        string json1 = ProjectSerializer.Serialize(original);
        ProjectLoadResult load1 = ProjectSerializer.Deserialize(json1);
        Assert.True(load1.IsLoaded, load1.Message);
        ProjectDocument roundTrip1 = load1.Project;

        AssertProjectMetadataEqual(original, roundTrip1);
        Assert.Equal(original.Captures.Count, roundTrip1.Captures.Count);
        for (int i = 0; i < original.Captures.Count; i++)
        {
            CaptureDocument expectedCap = original.Captures[i];
            CaptureDocument actualCap = roundTrip1.Captures[i];
            AssertCaptureMetadataEqual(expectedCap, actualCap);

            double[] rawIr = sample.RawImpulses[i];
            double[] decodedIr1 = Float32Base64.DecodeToDoubles(actualCap.ImpulseFloat32Base64);
            AssertSamplesWithinRelativePeak(rawIr, decodedIr1);

            double[]? rawCoh = sample.RawCoherences[i];
            if (rawCoh is null)
            {
                Assert.Null(actualCap.CoherenceFloat32Base64);
            }
            else
            {
                Assert.NotNull(actualCap.CoherenceFloat32Base64);
                double[] decodedCoh1 = Float32Base64.DecodeToDoubles(actualCap.CoherenceFloat32Base64!);
                AssertSamplesWithinRelativePeak(rawCoh, decodedCoh1);
            }
        }

        // 2. Second serialize -> deserialize round-trip reproduces samples bit-for-bit (Req. 4.4).
        string json2 = ProjectSerializer.Serialize(roundTrip1);
        ProjectLoadResult load2 = ProjectSerializer.Deserialize(json2);
        Assert.True(load2.IsLoaded, load2.Message);
        ProjectDocument roundTrip2 = load2.Project;

        AssertProjectMetadataEqual(roundTrip1, roundTrip2);
        for (int i = 0; i < roundTrip1.Captures.Count; i++)
        {
            CaptureDocument cap1 = roundTrip1.Captures[i];
            CaptureDocument cap2 = roundTrip2.Captures[i];
            AssertCaptureMetadataEqual(cap1, cap2);
            Assert.Equal(cap1.ImpulseFloat32Base64, cap2.ImpulseFloat32Base64);
            Assert.Equal(cap1.CoherenceFloat32Base64, cap2.CoherenceFloat32Base64);

            double[] ir1 = Float32Base64.DecodeToDoubles(cap1.ImpulseFloat32Base64);
            double[] ir2 = Float32Base64.DecodeToDoubles(cap2.ImpulseFloat32Base64);
            AssertBitExact(ir1, ir2);

            if (cap1.CoherenceFloat32Base64 is not null)
            {
                double[] coh1 = Float32Base64.DecodeToDoubles(cap1.CoherenceFloat32Base64);
                double[] coh2 = Float32Base64.DecodeToDoubles(cap2.CoherenceFloat32Base64!);
                AssertBitExact(coh1, coh2);
            }
        }

        // 3. Loading into the measurement session restores all captures with identical IDs and metadata (Req. 3.2, 4.2).
        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        ProjectLoadResult sessionLoad = state.LoadDocument(roundTrip1);
        Assert.True(sessionLoad.IsLoaded, sessionLoad.Message);

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        Assert.Equal(roundTrip1.ProjectId, snapshot.ProjectId);
        Assert.Equal(roundTrip1.Name, snapshot.ProjectName);
        Assert.Equal(roundTrip1.Car.ListeningPosition, snapshot.Car.ListeningPosition);
        Assert.Equal(roundTrip1.Car.Steering, snapshot.Car.Steering);
        Assert.Equal(roundTrip1.Car.Channels, snapshot.Car.Channels);
        Assert.Equal(roundTrip1.Profile.PresetId, snapshot.Profile.PresetId);
        Assert.Equal(roundTrip1.Captures.Count, snapshot.Captures.Count);

        foreach (CaptureDocument cap in roundTrip1.Captures)
        {
            StoredMeasurementRecord? restored = session.TryGet(cap.Id);
            Assert.NotNull(restored);
            Assert.Equal(cap.ChannelId, restored.ChannelId);
            Assert.Equal(cap.PointId, restored.PointId);
            Assert.Equal(cap.RoundId, restored.RoundId);
            Assert.Equal(cap.Kind, restored.Kind);
            Assert.Equal(cap.Sum, restored.Sum);
            Assert.Equal(cap.SampleRateHz, restored.SampleRate);
            Assert.Equal(cap.PeakIndex, restored.PeakIndex);
            Assert.Equal(cap.HasLoopbackReference, restored.HasLoopbackReference);
            Assert.Equal(cap.IsMinimumPhase, restored.IsMinimumPhase);
            Assert.Equal(cap.CalibrationApplied, restored.CalibrationApplied);
            Assert.Equal(cap.LowFrequencyHz, restored.LowFrequencyHz);
            Assert.Equal(cap.HighFrequencyHz, restored.HighFrequencyHz);
            Assert.Equal(cap.Source, restored.Source);
            Assert.Equal(cap.MicPeakDbfs, restored.MicPeakDbfs);
            Assert.Equal(cap.LoopbackPeakDbfs, restored.LoopbackPeakDbfs);
            Assert.Equal(cap.Clipping, restored.ClippingDetected);
            Assert.Equal(cap.CreatedUtc.UtcDateTime, restored.CreatedAtUtc);
            AssertBitExact(Float32Base64.DecodeToDoubles(cap.ImpulseFloat32Base64), restored.ImpulseResponse);

            if (cap.CoherenceFloat32Base64 is null)
            {
                Assert.Null(restored.Coherence);
            }
            else
            {
                Assert.NotNull(restored.Coherence);
                AssertBitExact(Float32Base64.DecodeToDoubles(cap.CoherenceFloat32Base64), restored.Coherence!);
            }
        }
    }

    // Feature: car-audio-alignment-wizard, Property 3: Versões só por acréscimo
    // **Validates: Requirements 4.5, 4.6**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(ProjectGenerators) })]
    public void ConfigVersions_AreNumberedSequentially_AndAppendingNeverAltersPriorVersions(
        VersionAppendSequenceCase sample)
    {
        ProjectDocument project = EmptyProject();
        var state = new WizardSessionState(new InMemoryCaptureSession());
        var expectedPrior = new List<ConfigVersion>();

        for (int i = 0; i < sample.Drafts.Count; i++)
        {
            (ConfigVersion draft, List<ChannelConfig> callerMutableList) = sample.Drafts[i];
            ChannelConfig[] snapshotChannels = callerMutableList.ToArray();

            project = ConfigVersionLog.Append(project, draft);
            ConfigVersion stateVersion = state.AppendConfigVersion(draft);

            // Caller mutating its list after Append must not affect stored versions.
            callerMutableList.Add(new ChannelConfig("mutated-after", 99.0, true, -10.0, null, null, null, null, false));

            Assert.Equal(i + 1, project.ConfigVersions.Count);
            ConfigVersion appended = project.ConfigVersions[i];
            Assert.Equal($"v{i}", appended.Id);
            Assert.Equal(i, appended.Sequence);
            Assert.Equal(draft.Kind, appended.Kind);
            Assert.Equal(draft.CreatedUtc, appended.CreatedUtc);
            Assert.Equal(draft.Note, appended.Note);
            Assert.Equal(draft.SourceSolutionId, appended.SourceSolutionId);
            Assert.Equal(snapshotChannels, appended.Channels);

            Assert.Equal(appended.Id, stateVersion.Id);
            Assert.Equal(appended.Sequence, stateVersion.Sequence);
            Assert.Equal(snapshotChannels, stateVersion.Channels);

            // Every previously appended version must remain identical (Req. 4.6).
            for (int priorIndex = 0; priorIndex < i; priorIndex++)
            {
                AssertConfigVersionEqual(expectedPrior[priorIndex], project.ConfigVersions[priorIndex]);
                AssertConfigVersionEqual(expectedPrior[priorIndex], state.GetSnapshot().ConfigVersions[priorIndex]);
            }

            expectedPrior.Add(appended);
        }
    }

    // Feature: car-audio-alignment-wizard, Property 4: Identificadores de projeto seguros
    // **Validates: Requirements 4.9**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(ProjectGenerators) })]
    public void ProjectIds_AreAcceptedIfAndOnlyIfValidSlug_AndEveryIoPathStaysInsideRoot(
        ProjectIdCandidate candidate)
    {
        string? id = candidate.Value;
        bool expectedValid = IsExpectedSlug(id);

        Assert.Equal(expectedValid, ProjectRepository.IsValidId(id));

        var spy = new RecordingProjectFileSystem();
        string root = Path.Combine(Path.GetTempPath(), "sst-prop4-root");
        var repo = new ProjectRepository(root, spy);
        ProjectDocument project = EmptyProject() with { ProjectId = id ?? string.Empty };

        ProjectSaveResult save = repo.Save(project);
        ProjectLoadResult load = id is null ? repo.Load(string.Empty) : repo.Load(id);

        if (!expectedValid)
        {
            Assert.False(save.IsSaved);
            Assert.Equal(ProjectSaveStatus.InvalidId, save.Status);
            Assert.Equal(ProjectRepository.InvalidIdCode, save.Code);

            Assert.False(load.IsLoaded);
            Assert.Equal(ProjectLoadStatus.InvalidId, load.Status);
            Assert.Equal(ProjectRepository.InvalidIdCode, load.Code);

            // No file system path is ever touched when the id is invalid.
            Assert.Empty(spy.TouchedPaths);
            return;
        }

        Assert.True(save.IsSaved, save.Message);
        Assert.True(load.IsLoaded, load.Message);
        Assert.Equal(id, load.Project.ProjectId);

        Assert.NotEmpty(spy.TouchedPaths);
        string expectedPrefix = id + ProjectRepository.FileExtension;
        foreach (string path in spy.TouchedPaths)
        {
            Assert.Equal(repo.RootDirectory, Path.GetDirectoryName(path));
            Assert.StartsWith(expectedPrefix, Path.GetFileName(path), StringComparison.Ordinal);
        }
    }

    // Independent character-by-character oracle for ^[a-z0-9]+(-[a-z0-9]+)*$ with length 1..64.
    private static bool IsExpectedSlug(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64)
        {
            return false;
        }
        if (id[0] == '-' || id[^1] == '-')
        {
            return false;
        }

        bool previousWasHyphen = false;
        foreach (char c in id)
        {
            if (c == '-')
            {
                if (previousWasHyphen)
                {
                    return false;
                }

                previousWasHyphen = true;
            }
            else if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                previousWasHyphen = false;
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    private static void AssertSamplesWithinRelativePeak(double[] expected, double[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        double peak = expected.Length == 0 ? 0.0 : expected.Max(Math.Abs);
        double tolerance = peak * 1e-6;
        for (int i = 0; i < expected.Length; i++)
        {
            double diff = Math.Abs(expected[i] - actual[i]);
            Assert.True(
                diff <= tolerance,
                $"Sample {i}: expected {expected[i]:R}, actual {actual[i]:R}, diff {diff:R} > tol {tolerance:R}.");
        }
    }

    private static void AssertBitExact(double[] expected, double[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected[i]), BitConverter.DoubleToInt64Bits(actual[i]));
        }
    }

    private static void AssertProjectMetadataEqual(ProjectDocument expected, ProjectDocument actual)
    {
        Assert.Equal(expected.FormatVersion, actual.FormatVersion);
        Assert.Equal(expected.ProjectId, actual.ProjectId);
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.CreatedUtc, actual.CreatedUtc);
        Assert.Equal(expected.UpdatedUtc, actual.UpdatedUtc);

        Assert.Equal(expected.Car.ListeningPosition, actual.Car.ListeningPosition);
        Assert.Equal(expected.Car.Steering, actual.Car.Steering);
        Assert.Equal(expected.Car.Channels, actual.Car.Channels);

        AssertProfileStateEqual(expected.Profile, actual.Profile);
        AssertTargetEqual(expected.Target, actual.Target);

        Assert.Equal(expected.ConfigVersions.Count, actual.ConfigVersions.Count);
        for (int i = 0; i < expected.ConfigVersions.Count; i++)
        {
            AssertConfigVersionEqual(expected.ConfigVersions[i], actual.ConfigVersions[i]);
        }

        Assert.Equal(expected.Rounds, actual.Rounds);

        Assert.Equal(expected.Variants.Count, actual.Variants.Count);
        for (int i = 0; i < expected.Variants.Count; i++)
        {
            VariantDocument ev = expected.Variants[i];
            VariantDocument av = actual.Variants[i];
            Assert.Equal(ev.Id, av.Id);
            Assert.Equal(ev.Name, av.Name);
            Assert.Equal(ev.BaseConfigVersionId, av.BaseConfigVersionId);
            Assert.Equal(ev.Origin, av.Origin);
            Assert.Equal(ev.Channels, av.Channels);
        }
    }

    private static void AssertProfileStateEqual(ProfileState expected, ProfileState actual)
    {
        Assert.Equal(expected.PresetId, actual.PresetId);
        Assert.Equal(expected.Facts.Keys.OrderBy(k => k, StringComparer.Ordinal), actual.Facts.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (string key in expected.Facts.Keys)
        {
            FactState ef = expected.Facts[key];
            FactState af = actual.Facts[key];
            Assert.Equal(ef.Status, af.Status);
            Assert.Equal(ef.Error, af.Error);
            AssertJsonEqual(ef.Value, af.Value);
        }

        if (expected.Fingerprint is null)
        {
            Assert.Null(actual.Fingerprint);
        }
        else
        {
            Assert.NotNull(actual.Fingerprint);
            Assert.Equal(expected.Fingerprint.CreatedUtc, actual.Fingerprint!.CreatedUtc);
            Assert.Equal(expected.Fingerprint.Fits.Count, actual.Fingerprint.Fits.Count);
            for (int i = 0; i < expected.Fingerprint.Fits.Count; i++)
            {
                FingerprintFit ef = expected.Fingerprint.Fits[i];
                FingerprintFit af = actual.Fingerprint.Fits[i];
                Assert.Equal(ef.TestId, af.TestId);
                Assert.Equal(ef.FactKey, af.FactKey);
                Assert.Equal(ef.Error, af.Error);
                Assert.Equal(ef.Verified, af.Verified);
                Assert.Equal(ef.Message, af.Message);
                AssertJsonEqual(ef.Nominal, af.Nominal);
                AssertJsonEqual(ef.BestHypothesis, af.BestHypothesis);
            }
        }
    }

    private static void AssertTargetEqual(TargetSpec? expected, TargetSpec? actual)
    {
        if (expected is null)
        {
            Assert.Null(actual);
            return;
        }

        Assert.NotNull(actual);
        Assert.Equal(expected.Kind, actual!.Kind);
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Parametric, actual.Parametric);
        Assert.Equal(expected.Points, actual.Points);
    }

    private static void AssertConfigVersionEqual(ConfigVersion expected, ConfigVersion actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.Sequence, actual.Sequence);
        Assert.Equal(expected.Kind, actual.Kind);
        Assert.Equal(expected.CreatedUtc, actual.CreatedUtc);
        Assert.Equal(expected.Note, actual.Note);
        Assert.Equal(expected.SourceSolutionId, actual.SourceSolutionId);
        Assert.Equal(expected.Channels, actual.Channels);
    }

    private static void AssertCaptureMetadataEqual(CaptureDocument expected, CaptureDocument actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.ChannelId, actual.ChannelId);
        Assert.Equal(expected.PointId, actual.PointId);
        Assert.Equal(expected.RoundId, actual.RoundId);
        Assert.Equal(expected.Kind, actual.Kind);
        Assert.Equal(expected.Sum, actual.Sum);
        Assert.Equal(expected.SampleRateHz, actual.SampleRateHz);
        Assert.Equal(expected.PeakIndex, actual.PeakIndex);
        Assert.Equal(expected.HasLoopbackReference, actual.HasLoopbackReference);
        Assert.Equal(expected.IsMinimumPhase, actual.IsMinimumPhase);
        Assert.Equal(expected.CalibrationApplied, actual.CalibrationApplied);
        Assert.Equal(expected.LowFrequencyHz, actual.LowFrequencyHz);
        Assert.Equal(expected.HighFrequencyHz, actual.HighFrequencyHz);
        Assert.Equal(expected.Source, actual.Source);
        Assert.Equal(expected.MicPeakDbfs, actual.MicPeakDbfs);
        Assert.Equal(expected.LoopbackPeakDbfs, actual.LoopbackPeakDbfs);
        Assert.Equal(expected.Clipping, actual.Clipping);
        Assert.Equal(expected.CreatedUtc, actual.CreatedUtc);

        if (expected.Quality is null)
        {
            Assert.Null(actual.Quality);
        }
        else
        {
            Assert.NotNull(actual.Quality);
            Assert.Equal(expected.Quality.Overall, actual.Quality!.Overall);
            Assert.Equal(expected.Quality.Checks, actual.Quality.Checks);
        }

        if (expected.Distortion is null)
        {
            Assert.Null(actual.Distortion);
        }
        else
        {
            Assert.NotNull(actual.Distortion);
            DistortionRecord ed = expected.Distortion;
            DistortionRecord ad = actual.Distortion!;
            Assert.Equal(ed.FrequenciesHz, ad.FrequenciesHz);
            Assert.Equal(ed.FundamentalDb, ad.FundamentalDb);
            Assert.Equal(ed.ThdRatio, ad.ThdRatio);
            Assert.Equal(ed.NoiseFloorRatio, ad.NoiseFloorRatio);
            Assert.Equal(ed.UnreliableOrders, ad.UnreliableOrders);
            Assert.Equal(ed.Warnings, ad.Warnings);
            Assert.Equal(ed.HarmonicRatio.Keys.OrderBy(k => k), ad.HarmonicRatio.Keys.OrderBy(k => k));
            foreach (int order in ed.HarmonicRatio.Keys)
            {
                Assert.Equal(ed.HarmonicRatio[order], ad.HarmonicRatio[order]);
            }
        }
    }

    private static void AssertJsonEqual(JsonElement expected, JsonElement actual)
    {
        JsonNode? expectedNode = JsonNode.Parse(expected.GetRawText());
        JsonNode? actualNode = JsonNode.Parse(actual.GetRawText());
        Assert.True(
            JsonNode.DeepEquals(expectedNode, actualNode),
            $"JSON mismatch: expected {expected.GetRawText()}, actual {actual.GetRawText()}.");
    }

    private static ProjectDocument EmptyProject() =>
        new(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "teste",
            Name: "Teste",
            CreatedUtc: DateTimeOffset.UtcNow,
            UpdatedUtc: DateTimeOffset.UtcNow,
            Car: new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.Empty<ChannelSetup>()),
            Profile: ProjectMapper.ToProfileState(DeviceProfile.FromPreset("steg-ss-dsp12")),
            Target: null,
            ConfigVersions: Array.Empty<ConfigVersion>(),
            Rounds: Array.Empty<RoundDocument>(),
            Captures: Array.Empty<CaptureDocument>(),
            Variants: Array.Empty<VariantDocument>());

    private sealed class RecordingProjectFileSystem : IProjectFileSystem
    {
        private readonly Dictionary<string, string> files = new(StringComparer.Ordinal);
        public List<string> TouchedPaths { get; } = new();

        public void CreateDirectory(string path)
        {
        }

        public void WriteAllTextDurably(string path, string contents)
        {
            TouchedPaths.Add(path);
            files[path] = contents;
        }

        public void Move(string sourcePath, string destinationPath)
        {
            TouchedPaths.Add(sourcePath);
            TouchedPaths.Add(destinationPath);
            files[destinationPath] = files[sourcePath];
            files.Remove(sourcePath);
        }

        public void DeleteFile(string path)
        {
            TouchedPaths.Add(path);
            files.Remove(path);
        }

        public string ReadAllText(string path)
        {
            TouchedPaths.Add(path);
            return files.TryGetValue(path, out string? content)
                ? content
                : throw new FileNotFoundException("Not found", path);
        }

        public IReadOnlyList<ProjectFileEntry> EnumerateFiles(string directory, string searchPattern) =>
            Array.Empty<ProjectFileEntry>();
    }
}
