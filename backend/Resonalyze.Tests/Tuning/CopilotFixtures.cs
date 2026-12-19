using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Copilot;
using Resonalyze.Tuning.Perceptual;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The fixtures the T27 tests share: a project with two configuration versions, a round and a revealed listening session,
/// so the deterministic context has real evidence to cite, and the small builders of an opinion, a review and a
/// configuration. Everything is fixed — no clock, no random — so the revision and the evidence ids are the same on every
/// run and under every culture.
/// </summary>
internal static class CopilotFixtures
{
    public static readonly DateTimeOffset Now = new(2026, 5, 2, 10, 0, 0, TimeSpan.Zero);

    public static ProjectDocument Project() => new(
        FormatVersion: ProjectDocument.CurrentFormatVersion,
        ProjectId: "copiloto",
        Name: "Projeto do copiloto",
        CreatedUtc: Now,
        UpdatedUtc: Now,
        Car: new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("sub", "Subwoofer", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null),
                new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0)
            }),
        Profile: new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
        Target: null,
        ConfigVersions: new[] { Version("v0", 0), Version("v1", 1) },
        Rounds: new[] { new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, Now) },
        Captures: Array.Empty<CaptureDocument>(),
        Variants: new[]
        {
            new VariantDocument(
                "variante-1", "Ajuste mínimo", "v1",
                new[] { new ChannelConfig("sub", 0.0, false, -1.0, null, null, null, null, true) },
                "ajuste fino")
        },
        PerceptualSessions: new[] { Session() });

    public static PerceptualSessionDocument Session() => new(
        Id: "s1",
        Name: "Verão",
        RubricId: PerceptualRubrics.NeutralId,
        Position: ListeningPosition.Driver,
        Seat: "motorista",
        Season: "verão 2026",
        Seed: "00000063",
        CreatedUtc: Now,
        RevealedUtc: Now,
        Presets: new[]
        {
            new PerceptualPresetEntry("A", PerceptualPresetKind.ConfigVersion, "v0", "v0", 0.0, 0.0, false, 0),
            new PerceptualPresetEntry("B", PerceptualPresetKind.Variant, "variante-1", "v1", -1.0, 0.0, false, 1)
        },
        Entries: new[]
        {
            new PerceptualSheetEntry(
                "f1", "track-1", "Minha faixa", "0:42–1:05", 1, "motorista",
                new[]
                {
                    new PerceptualJudgement(PerceptualAttribute.Timbre, PerceptualVerdict.Preferred, "B", "mais natural"),
                    new PerceptualJudgement(PerceptualAttribute.Focus, PerceptualVerdict.Tie, null, null)
                },
                FrontBassAttackConfirmed: true,
                FrontBassToken: "B",
                Evidence: "bumbo à frente",
                CreatedUtc: Now)
        });

    public static ConfigVersion Version(string id, int sequence) => new(
        id,
        sequence,
        ConfigKind.Raw,
        Now,
        null,
        null,
        new[]
        {
            new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true),
            new ChannelConfig("mb-l", 1.2, false, -0.5, null, null, null, null, true)
        });

    public static CopilotConfiguration Configuration(CopilotMode mode) => mode switch
    {
        CopilotMode.Offline => CopilotConfiguration.Off,
        CopilotMode.Copilot => new CopilotConfiguration(
            CopilotMode.Copilot,
            new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "principal-gpt")),
        _ => new CopilotConfiguration(
            CopilotMode.CopilotWithReviewer,
            new CopilotSeat(CopilotRole.Primary, CopilotProviders.OpenAiCompatibleId, "principal-gpt"),
            new CopilotSeat(CopilotRole.Reviewer, "anthropic-compatible", "revisor-gpt"))
    };

    public static CopilotProvenance Provenance(CopilotRole role) => new(
        role == CopilotRole.Primary ? CopilotProviders.OpenAiCompatibleId : "anthropic-compatible",
        role == CopilotRole.Primary ? "principal-gpt" : "revisor-gpt",
        role,
        string.Empty,
        Now);

    public static CopilotOpinion Opinion(CopilotContext context)
    {
        string evidenceId = context.Evidence.Count > 0
            ? context.Evidence[0].EvidenceId
            : "perceptual.s1.Timbre";

        return new CopilotOpinion(
            SessionRevisionId: context.SessionRevisionId,
            BaseId: context.BaseId ?? "v1",
            CandidateIds: context.CandidateIds,
            Band: CopilotBandRef.Range(45.0, 110.0),
            PointId: null,
            Observations: new[]
            {
                new CopilotObservation(evidenceId, CopilotQuantity.Read("wins", "vitórias", 1, "ficha"))
            },
            EvidenceIds: new[] { evidenceId },
            Uncertainties: new[]
            {
                new CopilotUncertainty(
                    "cobertura",
                    "a evidência cobre uma única ficha de escuta",
                    CopilotQuantity.Read("sheets", "fichas", 1, "ficha"))
            },
            Hypothesis: "O ajuste mínimo preserva o timbre e mantém o ataque do grave à frente.",
            DiscriminatingTest:
                "Remedir a soma do sistema no ponto p5 e conferir se o erro RMS da banda do grave fica em 1 dB ou menos.",
            Provenance: new CopilotProvenance(
                CopilotProviders.OpenAiCompatibleId,
                "principal-gpt",
                CopilotRole.Primary,
                context.SessionRevisionId,
                Now));
    }

    public static CopilotReview Review(CopilotOpinion opinion, CopilotReviewVerdict verdict) => new(
        SessionRevisionId: opinion.SessionRevisionId,
        PrimaryProvider: opinion.Provenance.Provider,
        PrimaryModel: opinion.Provenance.Model,
        Verdict: verdict,
        DisputedEvidenceIds: Array.Empty<string>(),
        Reasoning: "A leitura confere com o que a escuta registrou.",
        DiscriminatingTest: verdict == CopilotReviewVerdict.Disagrees
            ? "Remedir a soma do sistema no ponto p5 antes de aceitar o parecer."
            : null,
        Provenance: new CopilotProvenance(
            "anthropic-compatible",
            "revisor-gpt",
            CopilotRole.Reviewer,
            opinion.SessionRevisionId,
            Now));

    /// <summary>The session snapshot of <paramref name="project"/>, as the API would build it.</summary>
    public static WizardSessionSnapshot Snapshot(ProjectDocument project)
    {
        DeviceProfile profile = DeviceProfile.FromPreset(project.Profile.PresetId);
        return new WizardSessionSnapshot(
            project.ProjectId,
            project.Name,
            project.CreatedUtc,
            project.UpdatedUtc,
            project.Car,
            profile,
            project.Profile.Fingerprint,
            project.Target,
            project.ConfigVersions,
            project.ConfigVersions.Count > 0 ? project.ConfigVersions[^1] : null,
            project.Rounds,
            project.Variants,
            Array.Empty<StoredMeasurementRecord>(),
            project.EnvelopeMap,
            project.EnvelopeTrials,
            project.Observations,
            project.Sessions,
            RefinementSessions: project.Refinements,
            Copilot: project.CopilotState);
    }
}
