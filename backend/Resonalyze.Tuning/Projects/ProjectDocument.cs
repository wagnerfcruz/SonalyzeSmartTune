using Resonalyze.Tuning.Envelope;

namespace Resonalyze.Tuning.Projects;

using Resonalyze.Tuning.Quality;

/// <summary>
/// One car's project as its file stores it (Req. 4.1): the car's channels and listening position, the processor profile
/// with the status of each fact, the target curve, the configuration versions with their declared filters, the
/// measurement rounds, the captures, the MMM observations and the variants kept for A/B listening. Like any record, a
/// document compares its collections by reference, so two documents with the same content are compared member by member.
/// </summary>
/// <param name="FormatVersion">The file format; files written now carry <see cref="CurrentFormatVersion"/>.</param>
/// <param name="ProjectId">Lowercase letters and digits in groups joined by single hyphens, 1 to 64 characters
/// (Req. 4.9); the project file is named after it.</param>
/// <param name="Name">The name the user gave the project, e.g. "Civic STEG".</param>
/// <param name="CreatedUtc">When the project was created, in UTC.</param>
/// <param name="UpdatedUtc">When the project was last saved, in UTC.</param>
/// <param name="Car">The car's channels, steering side and listening position.</param>
/// <param name="Profile">The processor preset and the car's facts with their status.</param>
/// <param name="Target">The target curve; null until the user chooses one.</param>
/// <param name="ConfigVersions">v0, v1, … in sequence order. Versions are only ever appended (Req. 4.5, 4.6).</param>
/// <param name="Rounds">The measurement rounds, in the order they were taken.</param>
/// <param name="Captures">The captures of every round.</param>
/// <param name="Variants">The configurations saved for A/B listening.</param>
/// <param name="EnvelopeMap">The chain's gain stage map (T20); null until the user declares it, and for a project written
/// before the map was recorded.</param>
/// <param name="EnvelopeTrials">The supervised step tests (T20), in the order they were run; null until the first test
/// and for a project written before they were recorded.</param>
/// <param name="MmmObservations">The MMM observations of every round (T21): statistical magnitudes, never complex
/// responses. Null in a project written before the observations were recorded, which reads as none.</param>
/// <param name="PerceptualSessions">The blind listening sessions (T26), in the order they were created. Null in a project
/// written before the sessions were recorded, which reads as none.</param>
/// <param name="RefinementSessions">The refinement sessions (T23), in the order they were created: the base preset A with
/// its backup memory, the candidates evaluated and the delta accepted into the other memory. Null in a project written
/// before the sessions were recorded, which reads as none.</param>
/// <param name="Copilot">The copilot's non-sensitive configuration and the opinions accepted against a session revision
/// (T27). It never holds a credential: the key lives in the operating system's secret store. Null in a project written
/// before the copilot was configured, which reads as the copilot off.</param>
/// <param name="DspExports">The DSP exports (T25), in the order they were made: the file, the synchronized sheet and
/// the round-trip conference of each accepted revision that was exported. Null in a project written before the
/// exports were recorded, which reads as none.</param>
/// <param name="GuidedDecisions">The guided decisions (T30), in the order they were opened: the predictions taken
/// before the presets were applied, the plan they justify, the control measurements and the verdict. Null in a project
/// written before the decisions were recorded, which reads as none.</param>
public sealed record ProjectDocument(
    int FormatVersion,
    string ProjectId,
    string Name,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    CarSetup Car,
    ProfileState Profile,
    TargetSpec? Target,
    IReadOnlyList<ConfigVersion> ConfigVersions,
    IReadOnlyList<RoundDocument> Rounds,
    IReadOnlyList<CaptureDocument> Captures,
    IReadOnlyList<VariantDocument> Variants,
    GainStageMap? EnvelopeMap = null,
    IReadOnlyList<StepTestTrial>? EnvelopeTrials = null,
    IReadOnlyList<MmmObservation>? MmmObservations = null,
    IReadOnlyList<Perceptual.PerceptualSessionDocument>? PerceptualSessions = null,
    IReadOnlyList<Refinement.RefinementSessionDocument>? RefinementSessions = null,
    Copilot.CopilotProjectState? Copilot = null,
    IReadOnlyList<Export.DspExportRecord>? DspExports = null,
    IReadOnlyList<Review.GuidedDecisionRecord>? GuidedDecisions = null)
{
    /// <summary>The project file format this version of SmartTune writes and reads.</summary>
    public const int CurrentFormatVersion = 1;

    /// <summary>The MMM observations, never null: a project without them reads as an empty list.</summary>
    public IReadOnlyList<MmmObservation> Observations => MmmObservations ?? Array.Empty<MmmObservation>();

    /// <summary>The perceptual sessions, never null: a project without them reads as an empty list.</summary>
    public IReadOnlyList<Perceptual.PerceptualSessionDocument> Sessions =>
        PerceptualSessions ?? Array.Empty<Perceptual.PerceptualSessionDocument>();

    /// <summary>The refinement sessions, never null: a project without them reads as an empty list.</summary>
    public IReadOnlyList<Refinement.RefinementSessionDocument> Refinements =>
        RefinementSessions ?? Array.Empty<Refinement.RefinementSessionDocument>();

    /// <summary>The copilot's state, never null: a project without it reads as the copilot off with no opinion.</summary>
    public global::Resonalyze.Tuning.Copilot.CopilotProjectState CopilotState =>
        Copilot ?? global::Resonalyze.Tuning.Copilot.CopilotProjectState.Off;

    /// <summary>The DSP exports, never null: a project without them reads as an empty list.</summary>
    public IReadOnlyList<Export.DspExportRecord> Exports => DspExports ?? Array.Empty<Export.DspExportRecord>();

    /// <summary>The guided decisions (T30), never null: a project without them reads as an empty list.</summary>
    public IReadOnlyList<Review.GuidedDecisionRecord> GuidedDecisionRecords =>
        GuidedDecisions ?? Array.Empty<Review.GuidedDecisionRecord>();
}
