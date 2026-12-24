using System.Collections.Concurrent;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Copilot;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Perceptual;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Export;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Refinement;
using Resonalyze.Tuning.Review;

namespace Resonalyze.Api.Services;

/// <summary>
/// Abstraction over the active measurement session store so <see cref="WizardSessionState"/> uses
/// <see cref="MeasurementSessionStore"/> in the running application and can be isolated in parallel tests.
/// </summary>
public interface ICaptureSession
{
    IReadOnlyList<StoredMeasurementRecord> GetAll();
    StoredMeasurementRecord? TryGet(string? id);
    void AddOrUpdate(StoredMeasurementRecord record);
    void ReplaceAll(IEnumerable<StoredMeasurementRecord> records);
}

/// <summary>The application's static <see cref="MeasurementSessionStore"/> exposed as an <see cref="ICaptureSession"/>.</summary>
public sealed class GlobalCaptureSession : ICaptureSession
{
    private GlobalCaptureSession()
    {
    }

    public static GlobalCaptureSession Instance { get; } = new();

    public IReadOnlyList<StoredMeasurementRecord> GetAll() => MeasurementSessionStore.GetAll();

    public StoredMeasurementRecord? TryGet(string? id) => MeasurementSessionStore.TryGet(id);

    public void AddOrUpdate(StoredMeasurementRecord record) => MeasurementSessionStore.AddOrUpdate(record);

    public void ReplaceAll(IEnumerable<StoredMeasurementRecord> records) => MeasurementSessionStore.ReplaceAll(records);
}

/// <summary>Isolated in-memory capture session for tests.</summary>
public sealed class InMemoryCaptureSession : ICaptureSession
{
    private readonly ConcurrentDictionary<string, StoredMeasurementRecord> store = new(StringComparer.OrdinalIgnoreCase);
    private readonly object mutationLock = new();

    public IReadOnlyList<StoredMeasurementRecord> GetAll() =>
        store.Values.OrderBy(record => record.CreatedAtUtc).ThenBy(record => record.Id, StringComparer.Ordinal).ToList();

    public StoredMeasurementRecord? TryGet(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : store.TryGetValue(id, out StoredMeasurementRecord? record) ? record : null;

    public void AddOrUpdate(StoredMeasurementRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (mutationLock)
        {
            store[record.Id] = record;
        }
    }

    public void ReplaceAll(IEnumerable<StoredMeasurementRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        List<StoredMeasurementRecord> snapshot = records.ToList();
        lock (mutationLock)
        {
            store.Clear();
            foreach (StoredMeasurementRecord record in snapshot)
            {
                ArgumentNullException.ThrowIfNull(record);
                store[record.Id] = record;
            }
        }
    }
}

/// <summary>Immutable point-in-time snapshot of <see cref="WizardSessionState"/>.</summary>
public sealed record WizardSessionSnapshot(
    string? ProjectId,
    string ProjectName,
    DateTimeOffset? CreatedUtc,
    DateTimeOffset? UpdatedUtc,
    CarSetup Car,
    DeviceProfile Profile,
    FingerprintReport? Fingerprint,
    TargetSpec? Target,
    IReadOnlyList<ConfigVersion> ConfigVersions,
    ConfigVersion? CurrentConfigVersion,
    IReadOnlyList<RoundDocument> Rounds,
    IReadOnlyList<VariantDocument> Variants,
    IReadOnlyList<StoredMeasurementRecord> Captures,
    GainStageMap? EnvelopeMap = null,
    IReadOnlyList<StepTestTrial>? EnvelopeTrials = null,
    IReadOnlyList<MmmObservation>? MmmObservations = null,
    IReadOnlyList<PerceptualSessionDocument>? PerceptualSessions = null,
    IReadOnlyList<RefinementSessionDocument>? RefinementSessions = null,
    CopilotProjectState? Copilot = null,
    IReadOnlyList<DspExportRecord>? DspExports = null,
    IReadOnlyList<GuidedDecisionRecord>? GuidedDecisions = null,
    string? EnvelopeMapRevision = null)
{
    /// <summary>The MMM observations of the session, never null.</summary>
    public IReadOnlyList<MmmObservation> Observations => MmmObservations ?? Array.Empty<MmmObservation>();

    /// <summary>The perceptual sessions of the session, never null.</summary>
    public IReadOnlyList<PerceptualSessionDocument> Sessions =>
        PerceptualSessions ?? Array.Empty<PerceptualSessionDocument>();

    /// <summary>The refinement sessions (T23) of the session, never null.</summary>
    public IReadOnlyList<RefinementSessionDocument> Refinements =>
        RefinementSessions ?? Array.Empty<RefinementSessionDocument>();

    /// <summary>The copilot's state of the session, never null: a session without it reads as the copilot off.</summary>
    public CopilotProjectState CopilotState => Copilot ?? CopilotProjectState.Off;

    /// <summary>The DSP exports (T25) of the session, never null.</summary>
    public IReadOnlyList<DspExportRecord> Exports => DspExports ?? Array.Empty<DspExportRecord>();

    /// <summary>The guided decisions (T30) of the session, never null.</summary>
    public IReadOnlyList<GuidedDecisionRecord> GuidedDecisionRecords =>
        GuidedDecisions ?? Array.Empty<GuidedDecisionRecord>();
}

/// <summary>Outcome of saving the current wizard session through <see cref="ProjectRepository"/>.</summary>
public sealed record ProjectSaveOutcome(ProjectSaveResult Result, ProjectDocument? Document);

/// <summary>Outcome status of atomically committing a supervised envelope step test (T20).</summary>
public enum EnvelopeTrialCommitStatus
{
    Recorded = 0,
    MapMissing = 1,
    StaleMap = 2,
    UnknownChannel = 3
}

/// <summary>Atomic commit result for a supervised envelope step test (T20).</summary>
public sealed record EnvelopeTrialCommitResult(
    EnvelopeTrialCommitStatus Status,
    GainStageMap? Map,
    IReadOnlyList<StepTestTrial> Trials,
    string? MapRevision,
    string? Message = null);

/// <summary>Outcome status of atomically recording a channel's declared PEQ bank (N02).</summary>
public enum PeqBankEditStatus
{
    Updated = 0,
    NoConfigVersion = 1,
    UnknownChannel = 2,
    VersionConflict = 3,
    EnvelopeConflict = 4,
    ValidationRejected = 5
}

/// <summary>Atomic commit result for editing a channel's declared PEQ bank without mutating historical versions (N02).</summary>
public sealed record PeqBankEditOutcome(
    PeqBankEditStatus Status,
    ConfigVersion? Version,
    string? CurrentConfigVersionId,
    string? CurrentEnvelopeMapRevision,
    string? ErrorTitle = null,
    string? ErrorCode = null,
    string? ErrorDetail = null);

/// <summary>
/// In-memory singleton holding the active wizard project state (profile, car topology, listening position, target curve,
/// configuration versions, measurement rounds and variants) alongside the session captures (Req. 3.1, 3.2, 4.1, 4.2, 4.8).
/// All reads, mutations, saves, loads and version appends are serialized with a <see cref="SemaphoreSlim"/>.
/// </summary>
public sealed class WizardSessionState
{
    /// <summary>The profile a new project starts on: the brand-neutral one (T20), so the user is never pushed onto a
    /// processor they do not own. The named models, the STEG SS-DSP12 included, stay selectable in the catalog.</summary>
    public const string DefaultPresetId = DspProcessorCatalog.NeutralPresetId;
    public const string DefaultProjectName = "Novo Projeto";

    private readonly ICaptureSession captureSession;
    private readonly SemaphoreSlim gate = new(1, 1);

    private string? projectId;
    private string projectName = DefaultProjectName;
    private DateTimeOffset? createdUtc;
    private DateTimeOffset? updatedUtc;
    private CarSetup car = new(ListeningPosition.Driver, SteeringSide.Lhd, Array.Empty<ChannelSetup>());
    private DeviceProfile profile = DeviceProfile.FromPreset(DefaultPresetId);
    private FingerprintReport? fingerprint;
    private TargetSpec? target;
    private IReadOnlyList<ConfigVersion> configVersions = Array.Empty<ConfigVersion>();
    private IReadOnlyList<RoundDocument> rounds = Array.Empty<RoundDocument>();
    private IReadOnlyList<VariantDocument> variants = Array.Empty<VariantDocument>();
    private GainStageMap? envelopeMap;
    private IReadOnlyList<StepTestTrial> envelopeTrials = Array.Empty<StepTestTrial>();
    private string envelopeSessionToken = Guid.NewGuid().ToString("N");
    private long envelopeMapRevisionCounter;
    private IReadOnlyList<MmmObservation> mmmObservations = Array.Empty<MmmObservation>();
    private IReadOnlyList<PerceptualSessionDocument> perceptualSessions = Array.Empty<PerceptualSessionDocument>();
    private IReadOnlyList<RefinementSessionDocument> refinementSessions = Array.Empty<RefinementSessionDocument>();
    private CopilotProjectState copilot = CopilotProjectState.Off;
    private IReadOnlyList<DspExportRecord> dspExports = Array.Empty<DspExportRecord>();
    private IReadOnlyList<GuidedDecisionRecord> guidedDecisions = Array.Empty<GuidedDecisionRecord>();

    public WizardSessionState()
        : this(GlobalCaptureSession.Instance)
    {
    }

    public WizardSessionState(ICaptureSession captureSession)
    {
        ArgumentNullException.ThrowIfNull(captureSession);
        this.captureSession = captureSession;
    }

    /// <summary>The last solution of the open project, reused while its inputs do not change.</summary>
    public SolveMemo Solves { get; } = new();

    /// <summary>Returns a consistent snapshot of the open project, state and session captures.</summary>
    public WizardSessionSnapshot GetSnapshot()
    {
        gate.Wait();
        try
        {
            return SnapshotCore();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Starts a fresh project with <see cref="ListeningPosition.Driver"/> (Req. 3.1) and clears captures.</summary>
    public WizardSessionSnapshot ResetNewProject(
        string? name = null,
        string presetId = DefaultPresetId,
        SteeringSide steering = SteeringSide.Lhd)
    {
        if (!Enum.IsDefined(steering))
        {
            throw new ArgumentOutOfRangeException(nameof(steering), steering, "O lado de direção informado não é válido.");
        }

        DeviceProfile freshProfile = DeviceProfile.FromPreset(presetId);

        gate.Wait();
        try
        {
            projectId = null;
            projectName = string.IsNullOrWhiteSpace(name) ? DefaultProjectName : name.Trim();
            createdUtc = null;
            updatedUtc = null;
            car = new CarSetup(ListeningPosition.Driver, steering, Array.Empty<ChannelSetup>());
            profile = freshProfile;
            fingerprint = null;
            target = null;
            configVersions = Array.Empty<ConfigVersion>();
            rounds = Array.Empty<RoundDocument>();
            variants = Array.Empty<VariantDocument>();
            envelopeMap = null;
            envelopeTrials = Array.Empty<StepTestTrial>();
            envelopeSessionToken = Guid.NewGuid().ToString("N");
            envelopeMapRevisionCounter++;
            mmmObservations = Array.Empty<MmmObservation>();
            perceptualSessions = Array.Empty<PerceptualSessionDocument>();
            refinementSessions = Array.Empty<RefinementSessionDocument>();
            copilot = CopilotProjectState.Off;
            dspExports = Array.Empty<DspExportRecord>();
            guidedDecisions = Array.Empty<GuidedDecisionRecord>();
            captureSession.ReplaceAll(Array.Empty<StoredMeasurementRecord>());
            return SnapshotCore();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Updates the car topology, steering side and listening position.</summary>
    public void SetCarSetup(CarSetup newCar)
    {
        ArgumentNullException.ThrowIfNull(newCar);
        if (!Enum.IsDefined(newCar.ListeningPosition))
        {
            throw new ArgumentOutOfRangeException(
                nameof(newCar), newCar.ListeningPosition, "A posição de escuta informada não é válida.");
        }
        if (!Enum.IsDefined(newCar.Steering))
        {
            throw new ArgumentOutOfRangeException(
                nameof(newCar), newCar.Steering, "O lado de direção informado não é válido.");
        }
        if (newCar.Channels is null)
        {
            throw new ArgumentException("Informe a lista de canais do carro.", nameof(newCar));
        }

        ChannelSetup[] channelsCopy = newCar.Channels.ToArray();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (ChannelSetup channel in channelsCopy)
        {
            ArgumentNullException.ThrowIfNull(channel);
            if (string.IsNullOrWhiteSpace(channel.ChannelId))
            {
                throw new ArgumentException("Todo canal precisa ter um identificador.", nameof(newCar));
            }
            if (!seenIds.Add(channel.ChannelId))
            {
                throw new ArgumentException($"O identificador de canal '{channel.ChannelId}' está repetido.", nameof(newCar));
            }
        }

        gate.Wait();
        try
        {
            car = newCar with { Channels = Array.AsReadOnly(channelsCopy) };
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Changes only the listening position (<see cref="ListeningPosition.Driver"/> or <see cref="ListeningPosition.Both"/>).</summary>
    public void SetListeningPosition(ListeningPosition listeningPosition)
    {
        if (!Enum.IsDefined(listeningPosition))
        {
            throw new ArgumentOutOfRangeException(
                nameof(listeningPosition), listeningPosition, "A posição de escuta informada não é válida.");
        }

        gate.Wait();
        try
        {
            car = car with { ListeningPosition = listeningPosition };
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Replaces the effective processor profile and optionally its electrical-fingerprint report.</summary>
    public void SetProfile(DeviceProfile newProfile, FingerprintReport? newFingerprint = null)
    {
        ArgumentNullException.ThrowIfNull(newProfile);

        gate.Wait();
        try
        {
            profile = newProfile;
            fingerprint = newFingerprint;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Updates the effective processor profile atomically using <paramref name="updater"/>.</summary>
    public DeviceProfile UpdateProfile(Func<DeviceProfile, DeviceProfile> updater)
    {
        ArgumentNullException.ThrowIfNull(updater);

        gate.Wait();
        try
        {
            DeviceProfile updated = updater(profile) ?? throw new InvalidOperationException("Updated profile cannot be null.");
            profile = updated;
            return updated;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Sets or clears the electrical-fingerprint report.</summary>
    public void SetFingerprint(FingerprintReport? newFingerprint)
    {
        gate.Wait();
        try
        {
            fingerprint = newFingerprint;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Sets or clears the target curve.</summary>
    public void SetTarget(TargetSpec? newTarget)
    {
        gate.Wait();
        try
        {
            target = newTarget;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Sets or clears the chain's gain stage map (T20), invalidating trials of physically affected or removed channels.</summary>
    public string? SetEnvelopeMap(GainStageMap? map)
    {
        gate.Wait();
        try
        {
            GainStageMap? previous = envelopeMap;
            bool physicalChange = (previous is null) != (map is null) ||
                (previous is not null && map is not null &&
                 (!string.Equals(EnvelopeRules.MapFingerprint(previous), EnvelopeRules.MapFingerprint(map), StringComparison.Ordinal) ||
                  EnvelopeRules.AffectedChannels(previous, map).Count > 0));

            envelopeTrials = EnvelopeRules.RetainValidTrials(previous, map, envelopeTrials);
            envelopeMap = map;
            if (physicalChange)
            {
                envelopeMapRevisionCounter++;
            }

            return CurrentEnvelopeMapRevisionCore();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Records one channel's declared PEQ bank by appending a new immutable configuration version (N02), preserving
    /// every prior version and its round/variant/export links as well as all other channels and parameters.
    /// </summary>
    /// <param name="channelId">The channel whose bank is recorded.</param>
    /// <param name="bank">The bank to record.</param>
    /// <returns>The newly published version, or null when the project has no current version or no such channel.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public ConfigVersion? SetChannelPeqBank(string channelId, DeclaredPeqBank bank)
    {
        PeqBankEditOutcome outcome = UpdateChannelPeqBank(channelId, bank);
        return outcome.Status == PeqBankEditStatus.Updated ? outcome.Version : null;
    }

    /// <summary>
    /// Atomically validates base version, envelope revision and optional domain rules under the session gate, then
    /// publishes a new immutable <see cref="ConfigVersion"/> with <paramref name="bank"/> on <paramref name="channelId"/>
    /// (N02). Historical versions — especially any referenced by measured rounds — are never mutated, and refusals or
    /// exceptions never leave orphan versions behind.
    /// </summary>
    public PeqBankEditOutcome UpdateChannelPeqBank(
        string channelId,
        DeclaredPeqBank bank,
        string? expectedConfigVersionId = null,
        string? expectedEnvelopeMapRevision = null,
        Func<WizardSessionSnapshot, (string Title, string Code, string Detail)?>? validateUnderLock = null,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);

        gate.Wait();
        try
        {
            string? currentEnvRev = CurrentEnvelopeMapRevisionCore();
            if (configVersions.Count == 0)
            {
                return new PeqBankEditOutcome(
                    PeqBankEditStatus.NoConfigVersion,
                    Version: null,
                    CurrentConfigVersionId: null,
                    CurrentEnvelopeMapRevision: currentEnvRev,
                    ErrorTitle: "Sem configuração para editar",
                    ErrorDetail: "O projeto ainda não tem uma versão de configuração; crie a configuração inicial antes de editar o PEQ.");
            }

            ConfigVersion current = configVersions[^1];

            if (!string.IsNullOrWhiteSpace(expectedConfigVersionId) &&
                !string.Equals(expectedConfigVersionId.Trim(), current.Id, StringComparison.Ordinal))
            {
                return new PeqBankEditOutcome(
                    PeqBankEditStatus.VersionConflict,
                    Version: null,
                    CurrentConfigVersionId: current.Id,
                    CurrentEnvelopeMapRevision: currentEnvRev,
                    ErrorTitle: "Conflito de versão de configuração",
                    ErrorDetail: $"A versão esperada '{expectedConfigVersionId.Trim()}' não é mais a atual ('{current.Id}'). " +
                        "Atualize a sessão antes de editar o banco PEQ.");
            }

            if (expectedEnvelopeMapRevision is not null &&
                !string.Equals(expectedEnvelopeMapRevision.Trim(), currentEnvRev ?? string.Empty, StringComparison.Ordinal))
            {
                return new PeqBankEditOutcome(
                    PeqBankEditStatus.EnvelopeConflict,
                    Version: null,
                    CurrentConfigVersionId: current.Id,
                    CurrentEnvelopeMapRevision: currentEnvRev,
                    ErrorTitle: "Envelope operacional alterado",
                    ErrorDetail: "O mapa de estágios de ganho mudou desde a leitura anterior. Recarregue o envelope antes de salvar o PEQ.");
            }

            int index = -1;
            for (int i = 0; i < current.Channels.Count; i++)
            {
                if (string.Equals(current.Channels[i].ChannelId, channelId, StringComparison.Ordinal))
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
            {
                return new PeqBankEditOutcome(
                    PeqBankEditStatus.UnknownChannel,
                    Version: null,
                    CurrentConfigVersionId: current.Id,
                    CurrentEnvelopeMapRevision: currentEnvRev,
                    ErrorTitle: "Canal ausente na configuração",
                    ErrorDetail: $"A versão atual '{current.Id}' não tem o canal '{channelId}'.");
            }

            if (validateUnderLock is not null)
            {
                WizardSessionSnapshot liveSnapshot = SnapshotCore();
                (string Title, string Code, string Detail)? validationProblem = validateUnderLock(liveSnapshot);
                if (validationProblem is { } problem)
                {
                    return new PeqBankEditOutcome(
                        PeqBankEditStatus.ValidationRejected,
                        Version: null,
                        CurrentConfigVersionId: current.Id,
                        CurrentEnvelopeMapRevision: currentEnvRev,
                        ErrorTitle: problem.Title,
                        ErrorCode: problem.Code,
                        ErrorDetail: problem.Detail);
                }
            }

            var channels = new ChannelConfig[current.Channels.Count];
            for (int i = 0; i < channels.Length; i++)
            {
                channels[i] = i == index ? current.Channels[i] with { PeqBank = bank } : current.Channels[i];
            }

            DateTimeOffset stamp = nowUtc ?? DateTimeOffset.UtcNow;
            var draft = new ConfigVersion(
                Id: ConfigVersion.IdFor(configVersions.Count),
                Sequence: configVersions.Count,
                Kind: ConfigKind.Manual,
                CreatedUtc: stamp,
                Note: $"Edição manual de PEQ ({channelId}) a partir de {current.Id}",
                SourceSolutionId: current.SourceSolutionId,
                Channels: Array.AsReadOnly(channels));

            // Stage the append before publishing so any refusal or exception leaves configVersions intact.
            IReadOnlyList<ConfigVersion> nextVersions = StageAppendConfigVersionCore(draft);
            configVersions = nextVersions;
            ConfigVersion published = configVersions[^1];

            return new PeqBankEditOutcome(
                PeqBankEditStatus.Updated,
                Version: published,
                CurrentConfigVersionId: published.Id,
                CurrentEnvelopeMapRevision: currentEnvRev);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Appends one supervised step test (T20), keeping the trials already recorded.</summary>
    /// <exception cref="ArgumentException">The trial names no channel, with the reason in Portuguese.</exception>
    public void AddEnvelopeTrial(StepTestTrial trial)
    {
        ArgumentNullException.ThrowIfNull(trial);
        if (string.IsNullOrWhiteSpace(trial.ChannelId))
        {
            throw new ArgumentException("O ensaio precisa informar o canal ensaiado.", nameof(trial));
        }

        gate.Wait();
        try
        {
            envelopeTrials = Array.AsReadOnly(envelopeTrials.Concat(new[] { trial }).ToArray());
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Atomically validates the active gain stage map revision and records a supervised step test (T20) under the
    /// session gate, returning the committed state from which the HTTP response is built.
    /// </summary>
    public EnvelopeTrialCommitResult TryAddEnvelopeTrial(StepTestTrial trial, string? expectedMapRevision = null)
    {
        ArgumentNullException.ThrowIfNull(trial);
        if (string.IsNullOrWhiteSpace(trial.ChannelId))
        {
            throw new ArgumentException("O ensaio precisa informar o canal ensaiado.", nameof(trial));
        }

        gate.Wait();
        try
        {
            if (envelopeMap is null)
            {
                return new EnvelopeTrialCommitResult(
                    EnvelopeTrialCommitStatus.MapMissing,
                    Map: null,
                    Trials: Array.Empty<StepTestTrial>(),
                    MapRevision: null,
                    Message: "Declare o mapa de estágios de ganho antes de registrar um ensaio.");
            }

            string currentRevision = CurrentEnvelopeMapRevisionCore()!;
            if (string.IsNullOrWhiteSpace(expectedMapRevision) ||
                !string.Equals(expectedMapRevision.Trim(), currentRevision, StringComparison.Ordinal))
            {
                return new EnvelopeTrialCommitResult(
                    EnvelopeTrialCommitStatus.StaleMap,
                    envelopeMap,
                    envelopeTrials,
                    currentRevision,
                    "A revisão do mapa está ausente ou obsoleta. Atualize o mapa e repita o ensaio.");
            }

            if (!envelopeMap.Drivers.Any(driver =>
                    string.Equals(driver.ChannelId, trial.ChannelId, StringComparison.Ordinal)))
            {
                return new EnvelopeTrialCommitResult(
                    EnvelopeTrialCommitStatus.UnknownChannel,
                    envelopeMap,
                    envelopeTrials,
                    currentRevision,
                    $"O canal '{trial.ChannelId}' não está declarado no mapa de estágios de ganho atual.");
            }

            envelopeTrials = Array.AsReadOnly(envelopeTrials.Concat(new[] { trial }).ToArray());
            return new EnvelopeTrialCommitResult(
                EnvelopeTrialCommitStatus.Recorded,
                envelopeMap,
                envelopeTrials,
                currentRevision);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Appends <paramref name="draft"/> as the next configuration version (<c>v{n}</c>) using
    /// <see cref="ConfigVersionLog.Append"/>, leaving every prior version unchanged (Req. 4.5, 4.6).</summary>
    public ConfigVersion AppendConfigVersion(ConfigVersion draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        gate.Wait();
        try
        {
            DateTimeOffset stamp = DateTimeOffset.UtcNow;
            ProjectDocument container = BuildDocumentCore(
                id: projectId ?? "draft",
                name: projectName,
                created: createdUtc ?? stamp,
                updated: stamp,
                captures: Array.Empty<CaptureDocument>());

            ProjectDocument updated = ConfigVersionLog.Append(container, draft);
            configVersions = updated.ConfigVersions;
            return configVersions[^1];
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Publishes the initial configuration and its capture destinations as one session change.</summary>
    public WizardSessionSnapshot? TryDeclareBaseline(string? expectedProjectId, DeviceProfile expectedProfile,
        CarSetup setup, DeviceProfile effective, TargetSpec curve, ConfigVersion baseline, RoundDocument round)
    {
        gate.Wait();
        try
        {
            if (projectId != expectedProjectId || profile != expectedProfile || configVersions.Count != 0 ||
                rounds.Count != 0)
                return null;

            car = setup;
            if (profile.PresetId != effective.PresetId) fingerprint = null;
            profile = effective;
            target = curve;
            configVersions = new[] { baseline };
            rounds = new[] { round };
            return SnapshotCore();
        }
        finally
        {
            gate.Release();
        }
    }

    public bool TryInstallTrunkRound(MeasurementSessionStore.SyntheticTrunkRound demo)
    {
        gate.Wait();
        try
        {
            if (configVersions.Count != 0 || rounds.Count != 0) return false;
            foreach (var capture in demo.Captures) captureSession.AddOrUpdate(capture.Record);
            car = demo.Car;
            configVersions = [demo.Baseline];
            rounds = [demo.Round];
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Registers a measurement round referencing an existing configuration version.</summary>
    public void AddRound(RoundDocument round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (string.IsNullOrWhiteSpace(round.Id))
        {
            throw new ArgumentException("A rodada precisa ter um identificador.", nameof(round));
        }

        gate.Wait();
        try
        {
            if (rounds.Any(existing => string.Equals(existing.Id, round.Id, StringComparison.Ordinal)))
            {
                throw new ArgumentException($"Já existe uma rodada com o identificador '{round.Id}'.", nameof(round));
            }
            if (!configVersions.Any(version => string.Equals(version.Id, round.ConfigVersionId, StringComparison.Ordinal)))
            {
                throw new ArgumentException(
                    $"A rodada '{round.Id}' referencia a versão '{round.ConfigVersionId}', que não existe no projeto.",
                    nameof(round));
            }

            rounds = Array.AsReadOnly(rounds.Concat(new[] { round }).ToArray());
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Commits a capture only while its selected round and channel still belong to the active project.</summary>
    internal bool TryAddCapture(StoredMeasurementRecord capture, RoundDocument round, ChannelSetup channel) =>
        TryAddCapture(capture, round, channel, out _);

    /// <summary>
    /// Atomically commits a capture while its selected round and channel still belong to the active project, reporting
    /// whether an existing capture with the same identifier was replaced.
    /// </summary>
    internal bool TryAddCapture(
        StoredMeasurementRecord capture, RoundDocument round, ChannelSetup channel, out bool isUpdate)
    {
        gate.Wait();
        try
        {
            if (!rounds.Any(current => ReferenceEquals(current, round)) ||
                !car.Channels.Any(current => ReferenceEquals(current, channel)))
            {
                isUpdate = false;
                return false;
            }

            isUpdate = captureSession.TryGet(capture.Id) is not null;
            captureSession.AddOrUpdate(capture);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Replaces a session capture in place — used when the quality gate records its verdict on a capture
    /// already taken (Req. 10.1).</summary>
    /// <exception cref="ArgumentException">The capture has no identifier or is not in the session.</exception>
    internal void UpdateCapture(StoredMeasurementRecord capture)
    {
        ArgumentNullException.ThrowIfNull(capture);
        if (string.IsNullOrWhiteSpace(capture.Id))
        {
            throw new ArgumentException("A captura precisa ter um identificador.", nameof(capture));
        }

        gate.Wait();
        try
        {
            if (captureSession.TryGet(capture.Id) is null)
            {
                throw new ArgumentException($"A captura '{capture.Id}' não está na sessão de medição.", nameof(capture));
            }

            captureSession.AddOrUpdate(capture);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Registers a configuration variant for A/B listening referencing an existing configuration version.</summary>
    public void AddVariant(VariantDocument variant)
    {
        ArgumentNullException.ThrowIfNull(variant);
        if (string.IsNullOrWhiteSpace(variant.Id))
        {
            throw new ArgumentException("A variante precisa ter um identificador.", nameof(variant));
        }
        if (variant.Channels is null)
        {
            throw new ArgumentException("A variante precisa informar as configurações de canais.", nameof(variant));
        }

        gate.Wait();
        try
        {
            if (variants.Any(existing => string.Equals(existing.Id, variant.Id, StringComparison.Ordinal)))
            {
                throw new ArgumentException($"Já existe uma variante com o identificador '{variant.Id}'.", nameof(variant));
            }
            if (!configVersions.Any(version => string.Equals(version.Id, variant.BaseConfigVersionId, StringComparison.Ordinal)))
            {
                throw new ArgumentException(
                    $"A variante '{variant.Id}' referencia a versão '{variant.BaseConfigVersionId}', que não existe no projeto.",
                    nameof(variant));
            }

            VariantDocument copied = variant with { Channels = Array.AsReadOnly(variant.Channels.ToArray()) };
            variants = Array.AsReadOnly(variants.Concat(new[] { copied }).ToArray());
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Registers an MMM observation of an existing round (T21). The id must be unique among the observations and the
    /// captures, and the round must exist; an observation of a round the project does not have is refused, as the
    /// project file would refuse it.
    /// </summary>
    /// <exception cref="ArgumentException">The id is empty or repeated, or the round does not exist.</exception>
    public void AddMmmObservation(MmmObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (string.IsNullOrWhiteSpace(observation.Id))
        {
            throw new ArgumentException("A observação MMM precisa ter um identificador.", nameof(observation));
        }

        gate.Wait();
        try
        {
            if (mmmObservations.Any(existing => string.Equals(existing.Id, observation.Id, StringComparison.Ordinal)) ||
                captureSession.GetAll().Any(capture => string.Equals(capture.Id, observation.Id, StringComparison.Ordinal)))
            {
                throw new ArgumentException($"Já existe uma captura ou observação com o identificador '{observation.Id}'.", nameof(observation));
            }

            if (!rounds.Any(round => string.Equals(round.Id, observation.RoundId, StringComparison.Ordinal)))
            {
                throw new ArgumentException(
                    $"A observação '{observation.Id}' referencia a rodada '{observation.RoundId}', que não existe no projeto.",
                    nameof(observation));
            }

            mmmObservations = Array.AsReadOnly(mmmObservations.Concat(new[] { observation }).ToArray());
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Creates a blind perceptual session (T26) from the levelled presets and appends it to the project. The applied
    /// version of every preset must exist in the open project, and the session id must be new.
    /// </summary>
    /// <exception cref="ArgumentException">A member is missing, with the reason in Portuguese.</exception>
    /// <exception cref="PerceptualRefusal">The session cannot be created; the code tells why.</exception>
    public PerceptualSessionDocument AddPerceptualSession(
        string? id,
        string? name,
        string? rubricId,
        ListeningPosition position,
        string? seat,
        string? season,
        IReadOnlyList<PerceptualPresetCandidate>? candidates,
        int? seed = null,
        DateTimeOffset? nowUtc = null)
    {
        if (candidates is not { Count: > 0 })
        {
            throw new ArgumentException("Informe ao menos um preset para a sessão cega.", nameof(candidates));
        }

        gate.Wait();
        try
        {
            var versionIds = new HashSet<string>(
                configVersions.Select(version => version.Id), StringComparer.Ordinal);

            // A variant preset that does not state its applied version applies the version it was built from, which is what
            // the A/B levelling of T18 already publishes.
            var resolved = new List<PerceptualPresetCandidate>(candidates.Count);
            foreach (PerceptualPresetCandidate candidate in candidates)
            {
                bool exists = candidate.Kind switch
                {
                    PerceptualPresetKind.ConfigVersion => versionIds.Contains(candidate.PresetId),
                    PerceptualPresetKind.Variant => variants.Any(
                        variant => string.Equals(variant.Id, candidate.PresetId, StringComparison.Ordinal)),
                    _ => false
                };

                if (!exists)
                {
                    throw new PerceptualRefusal(
                        PerceptualSessionLog.InvalidSheetCode,
                        $"O preset '{candidate.PresetId}' não existe no projeto aberto.");
                }

                string applied = candidate.AppliedConfigVersionId;
                if (string.IsNullOrWhiteSpace(applied) && candidate.Kind == PerceptualPresetKind.Variant)
                {
                    applied = variants
                        .FirstOrDefault(variant => string.Equals(variant.Id, candidate.PresetId, StringComparison.Ordinal))
                        ?.BaseConfigVersionId ?? string.Empty;
                }

                resolved.Add(candidate with { AppliedConfigVersionId = applied });
            }

            string resolvedId = string.IsNullOrWhiteSpace(id) ? $"perceptiva-{Guid.NewGuid():N}" : id.Trim();
            if (perceptualSessions.Any(existing => string.Equals(existing.Id, resolvedId, StringComparison.Ordinal)))
            {
                throw new PerceptualRefusal(
                    PerceptualSessionLog.InvalidSheetCode,
                    $"Já existe uma sessão perceptiva com o identificador '{resolvedId}'.");
            }

            PerceptualSessionDocument session = PerceptualSessionLog.Create(
                resolvedId,
                name ?? string.Empty,
                rubricId,
                position,
                seat ?? string.Empty,
                season ?? string.Empty,
                resolved,
                versionIds,
                nowUtc ?? DateTimeOffset.UtcNow,
                seed);

            perceptualSessions = Array.AsReadOnly(perceptualSessions.Concat(new[] { session }).ToArray());
            return session;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Appends one sheet to the perceptual session <paramref name="sessionId"/> (T26).</summary>
    /// <exception cref="PerceptualRefusal">The session does not exist, is revealed, or the sheet breaks a rule.</exception>
    public PerceptualSessionDocument AddPerceptualSheet(string? sessionId, PerceptualSheetEntry sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        gate.Wait();
        try
        {
            int index = IndexOfSession(sessionId);
            var versionIds = new HashSet<string>(
                configVersions.Select(version => version.Id), StringComparer.Ordinal);
            PerceptualSessionDocument updated = PerceptualSessionLog.AddSheet(perceptualSessions[index], sheet, versionIds);
            perceptualSessions = Replace(index, updated);
            return updated;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Reveals the perceptual session <paramref name="sessionId"/> (T26): the tokens resolve to the real presets and the
    /// session accepts no new sheet. Revealing twice is a no-op that keeps the first timestamp.
    /// </summary>
    /// <exception cref="PerceptualRefusal">The session does not exist.</exception>
    public PerceptualSessionDocument RevealPerceptualSession(string? sessionId, DateTimeOffset? nowUtc = null)
    {
        gate.Wait();
        try
        {
            int index = IndexOfSession(sessionId);
            PerceptualSessionDocument updated = PerceptualSessionLog.Reveal(
                perceptualSessions[index], nowUtc ?? DateTimeOffset.UtcNow);
            perceptualSessions = Replace(index, updated);
            return updated;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Appends a refinement session (T23) to the project. The session's own content is checked by
    /// <see cref="RefinementSessionLog.FindProblem"/> and its round and versions must exist, so a session the project file
    /// would refuse never reaches the in-memory state.
    /// </summary>
    /// <param name="session">The session to record.</param>
    /// <exception cref="RefinementRefusal">The session cannot be recorded; the code says why.</exception>
    public RefinementSessionDocument AddRefinementSession(RefinementSessionDocument session)
    {
        ArgumentNullException.ThrowIfNull(session);

        gate.Wait();
        try
        {
            if (refinementSessions.Any(existing =>
                    string.Equals(existing.Id, session.Id, StringComparison.Ordinal)))
            {
                throw new RefinementRefusal(
                    RefinementSessionLog.UnknownSessionCode,
                    $"Já existe uma sessão de refinamento com o identificador '{session.Id}'.");
            }

            if (RefinementSessionLog.FindProblem(session) is { } problem)
            {
                throw new RefinementRefusal(RefinementSessionLog.InvalidCandidatesCode, problem);
            }

            if (!rounds.Any(round => string.Equals(round.Id, session.RoundId, StringComparison.Ordinal)))
            {
                throw new RefinementRefusal(
                    RefinementSessionLog.InvalidCandidatesCode,
                    $"A sessão '{session.Id}' referencia a rodada '{session.RoundId}', que não existe no projeto.");
            }

            RequireVersion(session.AppliedConfigVersionId);
            RequireVersion(session.Base.ConfigVersionId);
            if (session.Applied is { } applied)
            {
                RequireVersion(applied.Revision.ConfigVersionId);
            }

            RefinementSessionDocument copied = session with
            {
                Base = session.Base,
                Candidates = Array.AsReadOnly(session.Candidates.ToArray()),
                Applied = session.Applied is { } record
                    ? record with { Channels = Array.AsReadOnly(record.Channels.ToArray()) }
                    : null
            };

            refinementSessions = Array.AsReadOnly(refinementSessions.Concat(new[] { copied }).ToArray());
            return copied;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Accepts a refinement delta into another memory (T23): the session plays the accepted revision from slot B, the base
    /// memory A is left untouched, and the state is mutated for real — a route that only answered 200 would discard the
    /// acceptance the operator just made.
    /// </summary>
    /// <param name="sessionId">The session.</param>
    /// <param name="delta">The delta to accept.</param>
    /// <param name="revisionId">The new revision's id.</param>
    /// <param name="configVersionId">The configuration version the new revision describes.</param>
    /// <param name="nowUtc">When it is applied.</param>
    /// <exception cref="RefinementRefusal">The delta cannot be accepted; the code says why.</exception>
    public RefinementSessionDocument ApplyRefinementDelta(
        string? sessionId,
        RefinementDelta delta,
        string? revisionId,
        string? configVersionId,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(delta);

        gate.Wait();
        try
        {
            int index = IndexOfRefinement(sessionId);
            RefinementSessionDocument session = refinementSessions[index];
            DateTimeOffset stamp = nowUtc ?? DateTimeOffset.UtcNow;
            IReadOnlyList<ChannelConfig> currentChannels = CurrentRefinementChannels(session);

            // A version saved after the session was computed is the user's own newer word: applying a delta measured on the
            // older one would replace it silently. The session's own memories (A, B and the delta itself) are no conflict.
            if (configVersions.Count > 0 && configVersions[^1] is { } newest && newest.CreatedUtc > session.CreatedUtc)
            {
                string saved = RefinementFingerprint.Of(newest.Channels);
                if (saved != RefinementFingerprint.Of(currentChannels) && saved != delta.Fingerprint &&
                    (session.Applied is null || saved != RefinementFingerprint.Of(session.Applied.Channels)))
                {
                    throw new RefinementRefusal(
                        RefinementCodes.StaleBaseCode,
                        $"A versão '{newest.Id}' foi salva depois deste refinamento e seria substituída por ele. " +
                        "Calcule o refinamento de novo a partir dela.");
                }
            }

            // Stage the candidate version without mutating session state until every validation and Accept succeeds.
            IReadOnlyList<ConfigVersion>? nextConfigVersions = null;
            string versionId;
            if (string.IsNullOrWhiteSpace(configVersionId))
            {
                var draft = new ConfigVersion(
                    Id: ConfigVersion.IdFor(configVersions.Count),
                    Sequence: configVersions.Count,
                    Kind: ConfigKind.Manual,
                    CreatedUtc: stamp,
                    Note: $"Refinamento {session.Id}: {delta.DeltaId}",
                    SourceSolutionId: null,
                    Channels: delta.Channels);
                nextConfigVersions = StageAppendConfigVersionCore(draft);
                versionId = nextConfigVersions[^1].Id;
            }
            else
            {
                ConfigVersion existing = configVersions.FirstOrDefault(version =>
                    string.Equals(version.Id, configVersionId.Trim(), StringComparison.Ordinal))
                    ?? throw new RefinementRefusal(
                        RefinementCodes.StaleBaseCode,
                        $"A versão de configuração '{configVersionId}' não existe no projeto.");
                if (!string.Equals(
                        RefinementFingerprint.Of(existing.Channels), delta.Fingerprint, StringComparison.Ordinal))
                {
                    throw new RefinementRefusal(
                        RefinementCodes.StaleBaseCode,
                        $"A versão '{existing.Id}' não usa as configurações do delta '{delta.DeltaId}': " +
                        "aplicar o delta sobre ela descreveria uma configuração que ninguém mediu.");
                }

                versionId = existing.Id;
            }

            RefinementSessionDocument updated = RefinementSessionLog.Accept(
                session,
                delta,
                currentChannels,
                string.IsNullOrWhiteSpace(revisionId) ? $"rev-b{index + 1}" : revisionId.Trim(),
                versionId,
                stamp);

            if (RefinementSessionLog.FindProblem(updated) is { } problem)
            {
                throw new RefinementRefusal(RefinementSessionLog.InvalidCandidatesCode, problem);
            }

            IReadOnlyList<RefinementSessionDocument> nextRefinementSessions = ReplaceRefinement(index, updated);

            // Publish both collections atomically only after all validations succeeded.
            if (nextConfigVersions is not null)
            {
                configVersions = nextConfigVersions;
            }

            refinementSessions = nextRefinementSessions;
            return updated;
        }
        finally
        {
            gate.Release();
        }
    }

    // Computes the next version list without mutating session state. The caller already holds the gate.
    private IReadOnlyList<ConfigVersion> StageAppendConfigVersionCore(ConfigVersion draft)
    {
        DateTimeOffset stamp = draft.CreatedUtc;
        ProjectDocument container = BuildDocumentCore(
            id: projectId ?? "draft",
            name: projectName,
            created: createdUtc ?? stamp,
            updated: stamp,
            captures: Array.Empty<CaptureDocument>());

        ProjectDocument updated = ConfigVersionLog.Append(container, draft);
        return updated.ConfigVersions;
    }

    /// <summary>
    /// Returns the DSP to the initial memory A of a refinement session (T23), keeping the accepted revision recorded so the
    /// operator can go back to it. Idempotent: a session already on A is returned unchanged.
    /// </summary>
    /// <param name="sessionId">The session.</param>
    /// <param name="nowUtc">When the return happened.</param>
    /// <exception cref="RefinementRefusal">The session does not exist.</exception>
    public RefinementSessionDocument ReturnRefinementToBase(string? sessionId, DateTimeOffset? nowUtc = null)
    {
        gate.Wait();
        try
        {
            int index = IndexOfRefinement(sessionId);
            RefinementSessionDocument updated = RefinementSessionLog.ReturnToBase(
                refinementSessions[index], nowUtc ?? DateTimeOffset.UtcNow);
            if (!ReferenceEquals(updated, refinementSessions[index]))
            {
                refinementSessions = ReplaceRefinement(index, updated);
            }

            return updated;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// The channel settings the session's current revision dials (T23): the accepted delta's when it plays memory B, and
    /// A's otherwise — read from the version the session names, never from the project's current version, which may have
    /// moved on since the refinement started.
    /// </summary>
    /// <param name="sessionId">The session.</param>
    /// <exception cref="RefinementRefusal">The session, or the version it names, does not exist.</exception>
    public IReadOnlyList<ChannelConfig> RefinementChannels(string? sessionId)
    {
        gate.Wait();
        try
        {
            RefinementSessionDocument session = refinementSessions[IndexOfRefinement(sessionId)];
            return CurrentRefinementChannels(session);
        }
        finally
        {
            gate.Release();
        }
    }

    private IReadOnlyList<ChannelConfig> CurrentRefinementChannels(RefinementSessionDocument session)
    {
        if (!session.IsOnBase)
        {
            return session.Applied!.Channels;
        }

        ConfigVersion version = configVersions.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, session.Base.ConfigVersionId, StringComparison.Ordinal))
            ?? throw new RefinementRefusal(
                RefinementSessionLog.UnknownSessionCode,
                $"A versão de configuração '{session.Base.ConfigVersionId}' da sessão '{session.Id}' não existe no projeto.");
        return version.Channels;
    }

    private int IndexOfRefinement(string? sessionId)
    {
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            for (int i = 0; i < refinementSessions.Count; i++)
            {
                if (string.Equals(refinementSessions[i].Id, sessionId, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }

        throw new RefinementRefusal(
            RefinementSessionLog.UnknownSessionCode,
            $"A sessão de refinamento '{sessionId}' não está no projeto aberto.");
    }

    private IReadOnlyList<RefinementSessionDocument> ReplaceRefinement(
        int index, RefinementSessionDocument session)
    {
        RefinementSessionDocument[] copy = refinementSessions.ToArray();
        copy[index] = session;
        return Array.AsReadOnly(copy);
    }

    private void RequireVersion(string? versionId)
    {
        if (string.IsNullOrWhiteSpace(versionId) ||
            !configVersions.Any(version => string.Equals(version.Id, versionId, StringComparison.Ordinal)))
        {
            throw new RefinementRefusal(
                RefinementSessionLog.InvalidCandidatesCode,
                $"A versão de configuração '{versionId}' não existe no projeto.");
        }
    }

    /// <summary>
    /// Replaces the copilot's non-sensitive configuration (T27): the mode and each role's provider and model. A
    /// configuration the project file would refuse is refused here with the same reason, so the in-memory session and the
    /// saved one always agree. No credential passes through this method.
    /// </summary>
    /// <exception cref="CopilotRefusal">The configuration does not hold together; the message is in Portuguese.</exception>
    public CopilotConfiguration SetCopilotConfiguration(CopilotConfiguration? configuration)
    {
        if (configuration is null)
        {
            throw new CopilotRefusal(CopilotRefusal.InvalidCode, "Informe a configuração do copiloto.");
        }

        CopilotConfiguration normalized = configuration with
        {
            Primary = configuration.Primary is null
                ? null!
                : configuration.Primary with
                {
                    ProviderId = CopilotProviders.NormalizeId(configuration.Primary.ProviderId),
                    Model = CopilotProviders.NormalizeId(configuration.Primary.Model),
                    Endpoint = string.IsNullOrWhiteSpace(configuration.Primary.Endpoint)
                        ? null
                        : configuration.Primary.Endpoint.Trim()
                },
            Reviewer = configuration.Reviewer is null
                ? null
                : configuration.Reviewer with
                {
                    ProviderId = CopilotProviders.NormalizeId(configuration.Reviewer.ProviderId),
                    Model = CopilotProviders.NormalizeId(configuration.Reviewer.Model),
                    Endpoint = string.IsNullOrWhiteSpace(configuration.Reviewer.Endpoint)
                        ? null
                        : configuration.Reviewer.Endpoint.Trim()
                }
        };

        if (normalized.FindProblem() is { } problem)
        {
            throw new CopilotRefusal(CopilotRefusal.InvalidCode, $"A configuração do copiloto é inválida: {problem}.");
        }

        gate.Wait();
        try
        {
            copilot = copilot with { Configuration = normalized };
            return copilot.Configuration;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Records an accepted opinion and, when the mode has a reviewer, its review (T27). Mode, live session revision,
    /// configured seat provenance and review rules are validated atomically under the session gate so concurrent
    /// configuration changes or project switches never commit a stale or mismatched opinion.
    /// </summary>
    /// <param name="opinion">The opinion to record.</param>
    /// <param name="review">The reviewer's answer; null when the mode has none.</param>
    /// <param name="context">The deterministic context it was produced from.</param>
    /// <param name="nowUtc">When it is accepted.</param>
    /// <exception cref="CopilotRefusal">The opinion or the review is refused; the message is in Portuguese.</exception>
    public CopilotAcceptedOpinion AcceptCopilotOpinion(
        CopilotOpinion? opinion,
        CopilotReview? review,
        CopilotContext context,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        gate.Wait();
        try
        {
            CopilotConfiguration activeConfig = copilot.Configuration;
            if (!activeConfig.UsesProvider)
            {
                throw new CopilotRefusal(
                    CopilotRefusal.OfflineModeCode,
                    "O copiloto está desligado: o motor determinístico calcula todos os valores e nenhum parecer é registrado.");
            }

            if (!activeConfig.UsesReviewer && review is not null)
            {
                throw new CopilotRefusal(
                    CopilotRefusal.NoReviewerCode,
                    "O modo atual não tem revisor: configure o modo com revisor antes de registrar uma revisão.");
            }

            if (activeConfig.UsesReviewer && review is null)
            {
                throw new CopilotRefusal(
                    CopilotRefusal.NoReviewerCode,
                    "O modo com revisor exige a revisão do segundo modelo antes de registrar o parecer.");
            }

            // Re-verify the live session revision under the gate so concurrent edits or project switches fail cleanly.
            string liveRevision = CurrentCopilotSessionRevisionCore();
            if (!string.Equals(liveRevision, context.SessionRevisionId, StringComparison.Ordinal))
            {
                throw new CopilotRefusal(
                    CopilotRefusal.StaleRevisionCode,
                    "A sessão ou o projeto mudou desde a geração do contexto. Peça um novo parecer sobre o contexto atual.");
            }

            CopilotOpinion accepted = CopilotOpinionValidator.Accept(opinion, context, activeConfig);
            CopilotReview? acceptedReview = review is null
                ? null
                : CopilotOpinionValidator.Accept(review, accepted, context, activeConfig);

            var evidenceIds = new List<string>(context.Evidence.Count);
            foreach (CopilotEvidence evidence in context.Evidence)
            {
                evidenceIds.Add(evidence.EvidenceId);
            }

            var entry = new CopilotAcceptedOpinion(
                accepted,
                acceptedReview,
                nowUtc ?? DateTimeOffset.UtcNow,
                Array.AsReadOnly(evidenceIds.ToArray()));

            // The opinions of one revision are a single answer: a second opinion of the same revision replaces the first, so
            // the list never holds two contradictory answers to the same question, while earlier revisions remain as history.
            var kept = new List<CopilotAcceptedOpinion>(copilot.Accepted.Count + 1);
            foreach (CopilotAcceptedOpinion existing in copilot.Accepted)
            {
                if (!string.Equals(
                        existing.Opinion.SessionRevisionId, accepted.SessionRevisionId, StringComparison.Ordinal))
                {
                    kept.Add(existing);
                }
            }

            kept.Add(entry);
            copilot = copilot with { Opinions = Array.AsReadOnly(kept.ToArray()) };
            return entry;
        }
        finally
        {
            gate.Release();
        }
    }

    private string CurrentCopilotSessionRevisionCore()
    {
        IReadOnlyList<CaptureDocument> liveCaptures;
        try
        {
            liveCaptures = ProjectMapper.ToCaptureDocuments(captureSession.GetAll());
        }
        catch (ArgumentException)
        {
            liveCaptures = Array.Empty<CaptureDocument>();
        }

        DateTimeOffset stamp = DateTimeOffset.UtcNow;
        ProjectDocument liveProject = BuildDocumentCore(
            id: projectId ?? string.Empty,
            name: projectName,
            created: createdUtc ?? stamp,
            updated: updatedUtc ?? stamp,
            captures: liveCaptures);
        return CopilotSessionRevision.Of(liveProject);
    }

    private int IndexOfSession(string? sessionId)
    {
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            for (int i = 0; i < perceptualSessions.Count; i++)
            {
                if (string.Equals(perceptualSessions[i].Id, sessionId, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }

        throw new PerceptualRefusal(
            PerceptualSessionLog.UnknownSessionCode,
            $"A sessão perceptiva '{sessionId}' não está no projeto aberto.");
    }

    private IReadOnlyList<PerceptualSessionDocument> Replace(int index, PerceptualSessionDocument session)
    {
        PerceptualSessionDocument[] copy = perceptualSessions.ToArray();
        copy[index] = session;
        return Array.AsReadOnly(copy);
    }

    /// <summary>
    /// Records a DSP export (T25.3): the export of an accepted revision, with its files, its sheet and the fields the
    /// operator must dial by hand. The record's version must exist and its id must be new; a record the project file
    /// would refuse never reaches the in-memory state.
    /// </summary>
    /// <param name="record">The export to record.</param>
    /// <returns>The record as it was stored.</returns>
    /// <exception cref="DspExportRefusal">The record cannot be stored; the code says why.</exception>
    public DspExportRecord AddDspExport(DspExportRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        gate.Wait();
        try
        {
            if (dspExports.Any(existing => string.Equals(existing.Id, record.Id, StringComparison.Ordinal)))
            {
                throw new DspExportRefusal(
                    DspExportCodes.UnknownExportCode,
                    $"Já existe uma exportação com o identificador '{record.Id}'.");
            }

            if (DspExportRecord.FindProblem(record) is { } problem)
            {
                throw new DspExportRefusal(DspExportCodes.UnknownExportCode, problem);
            }

            if (!configVersions.Any(version =>
                    string.Equals(version.Id, record.ConfigVersionId, StringComparison.Ordinal)))
            {
                throw new DspExportRefusal(
                    DspExportCodes.NoConfigVersionCode,
                    $"A versão de configuração '{record.ConfigVersionId}' da exportação não existe no projeto.");
            }

            DspExportRecord copied = record with
            {
                Files = Array.AsReadOnly(record.Files.ToArray()),
                Sheet = Array.AsReadOnly(record.Sheet.ToArray())
            };

            dspExports = Array.AsReadOnly(dspExports.Concat(new[] { copied }).ToArray());
            return copied;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Attaches one channel's round-trip conference result to an export (T25.3). The record must exist, the channel must
    /// be one of its files, and only THAT channel must still be pending: a format carries one channel's chain, so each
    /// file is read back on its own, and conferring the midbass never blocks the tweeter. The SHA-256 of the text read
    /// back is stored with the verdict, so the record says which file the verdict was made on — a file the device's
    /// software re-saved has its own hash, and that is what the conference is there to catch.
    /// </summary>
    /// <param name="exportId">The export to confer.</param>
    /// <param name="channelId">The channel whose file was read back.</param>
    /// <param name="content">The file's text, as saved or as the device wrote it.</param>
    /// <param name="result">The conference's result for that channel.</param>
    /// <param name="nowUtc">When the file was read back.</param>
    /// <returns>The record with the channel's verdict attached and the aggregate verdict re-derived.</returns>
    /// <exception cref="DspExportRefusal">The record cannot be conferred; the code says why.</exception>
    public DspExportRecord VerifyDspExport(
        string? exportId,
        string? channelId,
        string? content,
        DspRoundTripResult result,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(result);

        gate.Wait();
        try
        {
            int index = IndexOfExport(exportId);
            DspExportRecord record = dspExports[index];

            DspExportFileRecord? file = string.IsNullOrWhiteSpace(channelId) ? null : record.FileOf(channelId);
            if (file is null)
            {
                throw new DspExportRefusal(
                    DspExportCodes.UnknownChannelCode,
                    $"A exportação '{record.Id}' não tem o canal '{channelId}'.");
            }

            DspExportRecord updated = record.WithChannelRoundTrip(
                channelId!,
                result,
                DspExporter.Sha256(content ?? string.Empty),
                nowUtc ?? DateTimeOffset.UtcNow);
            dspExports = ReplaceExport(index, updated);
            return updated;
        }
        finally
        {
            gate.Release();
        }
    }

    private int IndexOfExport(string? exportId)
    {
        if (!string.IsNullOrWhiteSpace(exportId))
        {
            for (int i = 0; i < dspExports.Count; i++)
            {
                if (string.Equals(dspExports[i].Id, exportId, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }

        throw new DspExportRefusal(
            DspExportCodes.UnknownExportCode,
            $"A exportação '{exportId}' não está no projeto aberto.");
    }

    /// <summary>
    /// Opens a guided decision (T30): the predictions taken BEFORE the presets were applied, the plan they justify and
    /// the repeatability the plan was read with. The record's id must be new and its round and version must exist, so a
    /// decision the project file would refuse never reaches the in-memory state.
    /// </summary>
    /// <param name="record">The decision to open, with its verdict still pending.</param>
    /// <returns>The decision as it was stored.</returns>
    /// <exception cref="GuidedDecisionRefusal">The decision cannot be stored; the code says why.</exception>
    public GuidedDecisionRecord AddGuidedDecision(GuidedDecisionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        gate.Wait();
        try
        {
            if (guidedDecisions.Any(existing => string.Equals(existing.Id, record.Id, StringComparison.Ordinal)))
            {
                throw new GuidedDecisionRefusal(
                    GuidedDecisionCodes.UnknownDecisionCode,
                    $"Já existe uma decisão guiada com o identificador '{record.Id}'.");
            }

            if (record.Outcome is not null)
            {
                throw new GuidedDecisionRefusal(
                    GuidedDecisionCodes.InvalidRecordCode,
                    $"A decisão '{record.Id}' é aberta com o plano e as previsões: o veredito só é gravado ao decidir.");
            }

            if (!rounds.Any(round => string.Equals(round.Id, record.RoundId, StringComparison.Ordinal)))
            {
                throw new GuidedDecisionRefusal(
                    GuidedDecisionCodes.InvalidRecordCode,
                    $"A rodada '{record.RoundId}' da decisão guiada não existe no projeto.");
            }

            if (!configVersions.Any(version =>
                    string.Equals(version.Id, record.ConfigVersionId, StringComparison.Ordinal)))
            {
                throw new GuidedDecisionRefusal(
                    GuidedDecisionCodes.InvalidRecordCode,
                    $"A versão de configuração '{record.ConfigVersionId}' da decisão guiada não existe no projeto.");
            }

            if (GuidedDecisionRecord.FindProblem(record) is { } problem)
            {
                throw new GuidedDecisionRefusal(GuidedDecisionCodes.InvalidRecordCode, problem);
            }

            GuidedDecisionRecord copied = CopyOf(record);
            guidedDecisions = Array.AsReadOnly(guidedDecisions.Concat(new[] { copied }).ToArray());
            return copied;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Attaches one control measurement to an open guided decision (T30). The step must be one of the plan's own, and a
    /// finalized decision refuses further measurements: the first verdict is the one that stands.
    /// </summary>
    /// <param name="decisionId">The decision to attach the measurement to.</param>
    /// <param name="measurement">The measurement.</param>
    /// <returns>The decision with the measurement attached.</returns>
    /// <exception cref="GuidedDecisionRefusal">The decision or the step does not exist, or the decision is finalized.</exception>
    public GuidedDecisionRecord RecordGuidedMeasurement(string? decisionId, GuidedMeasurement measurement)
    {
        ArgumentNullException.ThrowIfNull(measurement);

        gate.Wait();
        try
        {
            int index = IndexOfGuidedDecision(decisionId);
            GuidedDecisionRecord updated = guidedDecisions[index].WithMeasurement(measurement);
            guidedDecisions = ReplaceGuidedDecision(index, updated);
            return guidedDecisions[index];
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Writes the verdict of an open guided decision (T30). The verdict is evaluated from the record's own predictions,
    /// plan and measurements, so a caller never types an outcome that contradicts the evidence it attached.
    /// </summary>
    /// <param name="decisionId">The decision to finalize.</param>
    /// <param name="ab">The levelled A/B, when it was heard; null otherwise.</param>
    /// <param name="nowUtc">When the verdict is written; the current UTC time when null.</param>
    /// <returns>The finalized decision.</returns>
    /// <exception cref="GuidedDecisionRefusal">The decision does not exist or already carries a verdict.</exception>
    public GuidedDecisionRecord FinalizeGuidedDecision(
        string? decisionId, GuidedAbResult? ab = null, DateTimeOffset? nowUtc = null)
    {
        gate.Wait();
        try
        {
            int index = IndexOfGuidedDecision(decisionId);
            GuidedDecisionRecord record = guidedDecisions[index];
            if (record.IsFinalized)
            {
                throw new GuidedDecisionRefusal(
                    GuidedDecisionCodes.AlreadyFinalizedCode,
                    $"A decisão guiada '{record.Id}' já foi finalizada com o veredito {record.Verdict}.");
            }

            GuidedDecisionRecord withAb = ab is null ? record : record with { Ab = ab };
            GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(withAb);
            GuidedDecisionRecord updated = withAb.WithOutcome(outcome, nowUtc);
            guidedDecisions = ReplaceGuidedDecision(index, updated);
            return guidedDecisions[index];
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Atomically attaches all control measurements and finalizes an open guided decision (T30) under a single gate
    /// acquisition, so concurrent decide requests never interleave measurements before writing the verdict.
    /// </summary>
    public GuidedDecisionRecord DecideGuidedDecision(
        string? decisionId,
        IReadOnlyList<GuidedMeasurement> measurements,
        GuidedAbResult? ab = null,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(measurements);

        gate.Wait();
        try
        {
            int index = IndexOfGuidedDecision(decisionId);
            GuidedDecisionRecord record = guidedDecisions[index];
            if (record.IsFinalized)
            {
                throw new GuidedDecisionRefusal(
                    GuidedDecisionCodes.AlreadyFinalizedCode,
                    $"A decisão guiada '{record.Id}' já foi finalizada com o veredito {record.Verdict}.");
            }

            GuidedDecisionRecord current = record;
            foreach (GuidedMeasurement measurement in measurements)
            {
                current = current.WithMeasurement(measurement);
            }

            GuidedDecisionRecord withAb = ab is null ? current : current with { Ab = ab };
            GuidedDecisionOutcome outcome = GuidedDecisionEvaluator.Evaluate(withAb);
            GuidedDecisionRecord updated = withAb.WithOutcome(outcome, nowUtc);
            guidedDecisions = ReplaceGuidedDecision(index, updated);
            return guidedDecisions[index];
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The guided decision named <paramref name="decisionId"/>; null when the project has none.</summary>
    /// <param name="decisionId">The decision's id.</param>
    public GuidedDecisionRecord? GuidedDecisionOf(string? decisionId)
    {
        gate.Wait();
        try
        {
            return guidedDecisions.FirstOrDefault(decision =>
                string.Equals(decision.Id, decisionId, StringComparison.Ordinal));
        }
        finally
        {
            gate.Release();
        }
    }

    private int IndexOfGuidedDecision(string? decisionId)
    {
        if (!string.IsNullOrWhiteSpace(decisionId))
        {
            for (int i = 0; i < guidedDecisions.Count; i++)
            {
                if (string.Equals(guidedDecisions[i].Id, decisionId, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }

        throw new GuidedDecisionRefusal(
            GuidedDecisionCodes.UnknownDecisionCode,
            $"A decisão guiada '{decisionId}' não está no projeto aberto.");
    }

    private IReadOnlyList<GuidedDecisionRecord> ReplaceGuidedDecision(int index, GuidedDecisionRecord record)
    {
        GuidedDecisionRecord[] copy = guidedDecisions.ToArray();
        copy[index] = record;
        return Array.AsReadOnly(copy);
    }

    // The record's lists are copied, so the state never shares a mutable list with the caller.
    private static GuidedDecisionRecord CopyOf(GuidedDecisionRecord record) => record with
    {
        Predictions = record.Predictions with
        {
            Positions = Array.AsReadOnly(record.Predictions.Positions.ToArray()),
            Candidates = Array.AsReadOnly(record.Predictions.Candidates.ToArray())
        },
        Plan = record.Plan with { Steps = Array.AsReadOnly(record.Plan.Steps.ToArray()) },
        Measurements = Array.AsReadOnly(record.Measurements.ToArray())
    };

    private IReadOnlyList<DspExportRecord> ReplaceExport(int index, DspExportRecord record)
    {
        DspExportRecord[] copy = dspExports.ToArray();
        copy[index] = record;
        return Array.AsReadOnly(copy);
    }

    /// <summary>Builds a <see cref="ProjectDocument"/> from the current wizard state and session captures.</summary>
    public ProjectDocument BuildProjectDocument(
        string targetProjectId,
        string? targetProjectName = null,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(targetProjectId);

        gate.Wait();
        try
        {
            DateTimeOffset stamp = nowUtc ?? DateTimeOffset.UtcNow;
            string resolvedName = ResolveProjectName(targetProjectName, targetProjectId);
            IReadOnlyList<CaptureDocument> captures = ProjectMapper.ToCaptureDocuments(captureSession.GetAll());
            return BuildDocumentCore(targetProjectId, resolvedName, createdUtc ?? stamp, stamp, captures);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Saves the current wizard state and captures atomically via <paramref name="repository"/>.
    /// When saving fails, the in-memory project identity and timestamps stay unchanged.</summary>
    public ProjectSaveOutcome Save(
        ProjectRepository repository,
        string targetProjectId,
        string? targetProjectName = null,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(targetProjectId);

        gate.Wait();
        try
        {
            DateTimeOffset stamp = nowUtc ?? DateTimeOffset.UtcNow;
            string resolvedName = ResolveProjectName(targetProjectName, targetProjectId);

            IReadOnlyList<CaptureDocument> captures;
            try
            {
                captures = ProjectMapper.ToCaptureDocuments(captureSession.GetAll());
            }
            catch (ArgumentException exception)
            {
                return new ProjectSaveOutcome(
                    new ProjectSaveResult(
                        ProjectSaveStatus.InvalidContent,
                        ProjectRepository.InvalidContentCode,
                        $"O projeto não pode ser gravado: {exception.Message}"),
                    Document: null);
            }

            ProjectDocument document = BuildDocumentCore(targetProjectId, resolvedName, createdUtc ?? stamp, stamp, captures);
            ProjectSaveResult result = repository.Save(document);
            if (!result.IsSaved)
            {
                return new ProjectSaveOutcome(result, Document: null);
            }

            projectId = document.ProjectId;
            projectName = document.Name;
            createdUtc = document.CreatedUtc;
            updatedUtc = document.UpdatedUtc;
            return new ProjectSaveOutcome(result, document);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Loads <paramref name="targetProjectId"/> from <paramref name="repository"/> and restores the wizard state
    /// and measurement session captures (Req. 4.2). A refusal keeps the current session completely intact (Req. 4.8).</summary>
    public ProjectLoadResult Load(ProjectRepository repository, string targetProjectId)
    {
        ArgumentNullException.ThrowIfNull(repository);

        gate.Wait();
        try
        {
            ProjectLoadResult result = repository.Load(targetProjectId);
            if (!result.IsLoaded)
            {
                return result;
            }

            return LoadDocumentCore(result.Project);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Restores <paramref name="document"/> into this state and its capture session atomically.
    /// If conversion fails, the existing session remains untouched.</summary>
    public ProjectLoadResult LoadDocument(ProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        gate.Wait();
        try
        {
            return LoadDocumentCore(document);
        }
        finally
        {
            gate.Release();
        }
    }

    private ProjectLoadResult LoadDocumentCore(ProjectDocument document)
    {
        DeviceProfile restoredProfile;
        IReadOnlyList<StoredMeasurementRecord> restoredCaptures;
        try
        {
            restoredProfile = ProjectMapper.ToDeviceProfile(document.Profile);
            restoredCaptures = ProjectMapper.ToSessionRecords(document.Captures, document.Car);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            return new ProjectLoadResult(
                ProjectLoadStatus.Corrupt,
                Project: null,
                ProjectSerializer.CorruptCode,
                $"O arquivo do projeto está corrompido: {exception.Message}");
        }

        CarSetup restoredCar = document.Car with { Channels = Array.AsReadOnly(document.Car.Channels.ToArray()) };
        IReadOnlyList<ConfigVersion> restoredVersions = Array.AsReadOnly(
            document.ConfigVersions.Select(version => version with { Channels = Array.AsReadOnly(version.Channels.ToArray()) }).ToArray());
        IReadOnlyList<RoundDocument> restoredRounds = Array.AsReadOnly(document.Rounds.ToArray());
        IReadOnlyList<VariantDocument> restoredVariants = Array.AsReadOnly(
            document.Variants.Select(variant => variant with { Channels = Array.AsReadOnly(variant.Channels.ToArray()) }).ToArray());
        IReadOnlyList<MmmObservation> restoredObservations = Array.AsReadOnly(document.Observations.ToArray());
        IReadOnlyList<PerceptualSessionDocument> restoredSessions = Array.AsReadOnly(document.Sessions.ToArray());
        IReadOnlyList<RefinementSessionDocument> restoredRefinements = Array.AsReadOnly(document.Refinements.ToArray());
        IReadOnlyList<DspExportRecord> restoredExports = Array.AsReadOnly(document.Exports.ToArray());
        IReadOnlyList<GuidedDecisionRecord> restoredDecisions =
            Array.AsReadOnly(document.GuidedDecisionRecords.ToArray());

        captureSession.ReplaceAll(restoredCaptures);

        projectId = document.ProjectId;
        projectName = document.Name;
        createdUtc = document.CreatedUtc;
        updatedUtc = document.UpdatedUtc;
        car = restoredCar;
        profile = restoredProfile;
        fingerprint = document.Profile.Fingerprint;
        target = document.Target;
        configVersions = restoredVersions;
        rounds = restoredRounds;
        variants = restoredVariants;
        envelopeMap = document.EnvelopeMap;
        envelopeTrials = document.EnvelopeTrials is { } trials
            ? Array.AsReadOnly(trials.ToArray())
            : Array.Empty<StepTestTrial>();
        envelopeSessionToken = Guid.NewGuid().ToString("N");
        envelopeMapRevisionCounter++;
        mmmObservations = restoredObservations;
        perceptualSessions = restoredSessions;
        refinementSessions = restoredRefinements;
        copilot = document.CopilotState;
        dspExports = restoredExports;
        guidedDecisions = restoredDecisions;

        return new ProjectLoadResult(ProjectLoadStatus.Loaded, document);
    }

    private ProjectDocument BuildDocumentCore(
        string id,
        string name,
        DateTimeOffset created,
        DateTimeOffset updated,
        IReadOnlyList<CaptureDocument> captures) =>
        new(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: id,
            Name: name,
            CreatedUtc: created,
            UpdatedUtc: updated,
            Car: car,
            Profile: ProjectMapper.ToProfileState(profile, fingerprint),
            Target: target,
            ConfigVersions: configVersions,
            Rounds: rounds,
            Captures: captures,
            Variants: variants,
            EnvelopeMap: envelopeMap,
            EnvelopeTrials: envelopeTrials,
            MmmObservations: mmmObservations,
            PerceptualSessions: perceptualSessions,
            RefinementSessions: refinementSessions,
            Copilot: copilot,
            DspExports: dspExports,
            GuidedDecisions: guidedDecisions);

    private string ResolveProjectName(string? requestedName, string fallbackProjectId) =>
        !string.IsNullOrWhiteSpace(requestedName) ? requestedName.Trim()
        : !string.IsNullOrWhiteSpace(projectName) && projectName != DefaultProjectName ? projectName
        : projectId is not null ? projectName
        : fallbackProjectId;

    private WizardSessionSnapshot SnapshotCore() =>
        new(
            ProjectId: projectId,
            ProjectName: projectName,
            CreatedUtc: createdUtc,
            UpdatedUtc: updatedUtc,
            Car: car,
            Profile: profile,
            Fingerprint: fingerprint,
            Target: target,
            ConfigVersions: configVersions,
            CurrentConfigVersion: configVersions.Count > 0 ? configVersions[^1] : null,
            Rounds: rounds,
            Variants: variants,
            Captures: captureSession.GetAll(),
            EnvelopeMap: envelopeMap,
            EnvelopeTrials: envelopeTrials,
            MmmObservations: mmmObservations,
            PerceptualSessions: perceptualSessions,
            RefinementSessions: refinementSessions,
            Copilot: copilot,
            DspExports: dspExports,
            GuidedDecisions: guidedDecisions,
            EnvelopeMapRevision: CurrentEnvelopeMapRevisionCore());

    private string? CurrentEnvelopeMapRevisionCore() =>
        envelopeMap is null
            ? null
            : string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"env-{envelopeSessionToken}-{envelopeMapRevisionCounter}-{EnvelopeRules.MapFingerprint(envelopeMap)}");
}
