using System.Globalization;
using Resonalyze.Tuning.Audit;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Perceptual;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Verification;

namespace Resonalyze.Tuning.Copilot;

/// <summary>
/// Builds the deterministic context a copilot reads (T27) from the reports this project already produces: the verification
/// report (T18), the audit report (T19) and the listening summary (T26), plus the session's own identity. Nothing here
/// calls a model or reads a clock: the same project, the same reports and the same revision give the same context, on any
/// machine and under any culture, so an opinion may be checked against it and a benchmark may compare modes fairly.
/// </summary>
/// <remarks>
/// Every reading keeps its unit and its evidence keeps a stable id, because the opinion cites ids only. The engine computes
/// every applicable value here, whether or not a copilot is configured: the offline mode completes the adjustment from this
/// same context.
/// </remarks>
public static class CopilotContextBuilder
{
    /// <summary>The prefix of the id of a verification reading.</summary>
    public const string VerificationEvidencePrefix = "verification";

    /// <summary>The prefix of the id of an audit reading.</summary>
    public const string AuditEvidencePrefix = "audit";

    /// <summary>The prefix of the id of a listening reading.</summary>
    public const string PerceptualEvidencePrefix = "perceptual";

    /// <summary>
    /// The context of <paramref name="project"/> under <paramref name="mode"/>. The verification and the audit are optional:
    /// a project that has not been verified yet still yields a context, and the absence is stated as an unavailable value
    /// rather than a made-up one.
    /// </summary>
    /// <param name="project">The project as its file stores it.</param>
    /// <param name="mode">The mode the context is requested in.</param>
    /// <param name="verification">The verification report, when one was run over the project.</param>
    /// <param name="audit">The audit report, when one was run over the project.</param>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    public static CopilotContext Build(
        ProjectDocument project,
        CopilotMode mode,
        VerificationReport? verification = null,
        AuditReport? audit = null)
    {
        ArgumentNullException.ThrowIfNull(project);

        string revision = CopilotSessionRevision.Of(project);
        string? baseId = BaseIdOf(project, verification);
        IReadOnlyList<string> candidates = CandidateIdsOf(project, verification, audit);

        var evidence = new List<CopilotEvidence>();
        if (verification is not null)
        {
            AddVerification(evidence, verification);
        }

        if (audit is not null)
        {
            AddAudit(evidence, audit);
        }

        AddPerceptual(evidence, project);

        // The order is the ids' own, so two builds of the same session list the evidence identically and an opinion's
        // citations can be compared without depending on the order the reports happened to be produced in.
        evidence.Sort((left, right) => string.CompareOrdinal(left.EvidenceId, right.EvidenceId));

        return new CopilotContext(
            revision,
            mode,
            project.ProjectId,
            baseId,
            candidates,
            RoundIdOf(verification, project),
            PointIdsOf(project, verification),
            Array.AsReadOnly(evidence.ToArray()),
            ValuesOf(project, verification, audit));
    }

    // The base is the version actually applied, which is what the verification compared against; a project that was never
    // verified falls back to its latest configuration version.
    private static string? BaseIdOf(ProjectDocument project, VerificationReport? verification)
    {
        if (verification?.Context.AppliedConfigVersionId is { Length: > 0 } applied)
        {
            return applied;
        }

        return project.ConfigVersions.Count > 0 ? project.ConfigVersions[^1].Id : null;
    }

    // The candidates an opinion may name: the variants based on the base — the alternatives the listener compares — plus
    // the base a variant was built on and the candidate the audit read, when they differ.
    private static IReadOnlyList<string> CandidateIdsOf(
        ProjectDocument project, VerificationReport? verification, AuditReport? audit)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        string? baseId = BaseIdOf(project, verification);

        foreach (VariantDocument variant in project.Variants)
        {
            if (baseId is null || string.Equals(variant.BaseConfigVersionId, baseId, StringComparison.Ordinal))
            {
                ids.Add(variant.Id);
            }
        }

        if (verification?.Context.BaseConfigVersionId is { Length: > 0 } verificationBase)
        {
            ids.Add(verificationBase);
        }

        if (audit?.CandidateId is { Length: > 0 } auditCandidate)
        {
            ids.Add(auditCandidate);
        }

        string[] ordered = ids.ToArray();
        Array.Sort(ordered, StringComparer.Ordinal);
        return Array.AsReadOnly(ordered);
    }

    private static string? RoundIdOf(VerificationReport? verification, ProjectDocument project)
    {
        if (verification?.Context.RoundId is { Length: > 0 } roundId)
        {
            return roundId;
        }

        return project.Rounds.Count > 0 ? project.Rounds[^1].Id : null;
    }

    private static IReadOnlyList<string> PointIdsOf(ProjectDocument project, VerificationReport? verification)
    {
        var points = new HashSet<string>(StringComparer.Ordinal);
        if (verification is not null)
        {
            foreach (SumComparison sum in verification.Sums)
            {
                if (!string.IsNullOrWhiteSpace(sum.PointId))
                {
                    points.Add(sum.PointId);
                }
            }
        }

        foreach (CaptureDocument capture in project.Captures)
        {
            if (!string.IsNullOrWhiteSpace(capture.PointId))
            {
                points.Add(capture.PointId);
            }
        }

        string[] ordered = points.ToArray();
        Array.Sort(ordered, StringComparer.Ordinal);
        return Array.AsReadOnly(ordered);
    }

    private static void AddVerification(List<CopilotEvidence> evidence, VerificationReport report)
    {
        foreach (SumComparison sum in report.Sums)
        {
            string sumKey = sum.Key.Length > 0 ? sum.Key : "sum";

            // The sum's own verdict, with the reading the approval used.
            var readings = new List<CopilotQuantity>(2)
            {
                sum.WorstRmsErrorDb is { } worst
                    ? CopilotQuantity.Read("worstRmsError", "pior erro RMS", worst, "dB")
                    : CopilotQuantity.Unavailable(
                        "worstRmsError", "pior erro RMS", "dB", "nenhuma banda da soma pôde ser lida"),
                sum.MeasuredArrivalMs is { } arrival
                    ? CopilotQuantity.Read("measuredArrival", "chegada medida", arrival, "ms")
                    : CopilotQuantity.Unavailable(
                        "measuredArrival", "chegada medida", "ms", "a soma não tem referência de chegada")
            };

            evidence.Add(new CopilotEvidence(
                $"{VerificationEvidencePrefix}.sum.{sumKey}",
                CopilotEvidenceKind.Verification,
                sum.MeasurementId,
                Band: null,
                sum.PointId,
                sum.ChannelOrGroupId,
                Array.AsReadOnly(readings.ToArray()),
                sum.MagnitudePassed
                    ? $"A soma {sumKey} no ponto {sum.PointId} está dentro da tolerância de {PtBr.Number(VerificationTolerances.ApprovalDb)} dB."
                    : $"A soma {sumKey} no ponto {sum.PointId} não passou: {DescribeUnreadable(sum)}"));

            foreach (SumBand band in sum.Bands)
            {
                evidence.Add(BandEvidence(sum, band, sumKey));
            }
        }

        for (int i = 0; i < report.Causes.Count; i++)
        {
            CauseHypothesis cause = report.Causes[i];
            string causeKey = cause.ChannelId is { Length: > 0 } channel ? $"{cause.Kind}.{channel}" : cause.Kind.ToString();
            evidence.Add(new CopilotEvidence(
                $"{VerificationEvidencePrefix}.cause.{causeKey}",
                CopilotEvidenceKind.Verification,
                report.Context.RoundId,
                Band: null,
                PointId: null,
                cause.ChannelId,
                Array.AsReadOnly(new[]
                {
                    CopilotQuantity.Read("explainedFraction", "fração do erro explicada", cause.ExplainedFraction, "fração"),
                    CopilotQuantity.Read("errorBefore", "erro antes", cause.ErrorBeforeDb, "dB"),
                    CopilotQuantity.Read("errorAfter", "erro depois", cause.ErrorAfterDb, "dB")
                }),
                cause.Description));
        }
    }

    private static CopilotEvidence BandEvidence(SumComparison sum, SumBand band, string sumKey)
    {
        var readings = new List<CopilotQuantity>(4)
        {
            band.RmsErrorDb is { } error
                ? CopilotQuantity.Read("rmsError", "erro RMS", error, "dB")
                : CopilotQuantity.Unavailable("rmsError", "erro RMS", "dB", "a banda não pôde ser lida"),
            band.ArrivalDifferenceMs is { } shift
                ? CopilotQuantity.Read("arrivalDifference", "diferença de chegada", shift, "ms")
                : CopilotQuantity.Unavailable(
                    "arrivalDifference", "diferença de chegada", "ms", "a banda não tem chegada legível")
        };

        if (band.PredictedDipDb is { } predicted)
        {
            readings.Add(CopilotQuantity.Read("predictedDip", "vale previsto", predicted, "dB"));
        }

        if (band.MeasuredDipDb is { } measured)
        {
            readings.Add(CopilotQuantity.Read("measuredDip", "vale medido", measured, "dB"));
        }

        readings.Add(CopilotQuantity.Read("bins", "bins lidos", band.Bins, "bin"));

        JunctionClass? junction = JunctionClass.All.FirstOrDefault(
            candidate => string.Equals(candidate.Name, band.Junction, StringComparison.Ordinal));
        CopilotBandRef bandRef = junction is null
            ? CopilotBandRef.Named(band.Junction)
            : new CopilotBandRef(
                junction.Name,
                VerificationTolerances.BandOf(junction).LowHz,
                VerificationTolerances.BandOf(junction).HighHz);

        string summary = band.RmsErrorDb is { } rms
            ? $"A banda {band.Junction} da soma {sumKey} lê {PtBr.Number(rms, 2)} dB de erro RMS sobre {band.Bins} bin(s)."
            : $"A banda {band.Junction} da soma {sumKey} não tem leitura: o erro RMS está indisponível.";

        return new CopilotEvidence(
            $"{VerificationEvidencePrefix}.sum.{sumKey}.band.{band.Junction}",
            CopilotEvidenceKind.Verification,
            sum.MeasurementId,
            bandRef,
            sum.PointId,
            sum.ChannelOrGroupId,
            Array.AsReadOnly(readings.ToArray()),
            summary);
    }

    private static void AddAudit(List<CopilotEvidence> evidence, AuditReport report)
    {
        foreach (AuditSection section in report.Sections)
        {
            foreach (AuditItem item in section.Items)
            {
                var readings = new List<CopilotQuantity>(1);
                if (item.Metric is { } metric)
                {
                    readings.Add(metric.Value is { } value && double.IsFinite(value)
                        ? CopilotQuantity.Read(metric.Key, metric.Label, value, metric.Unit ?? "adimensional")
                        : CopilotQuantity.Unavailable(
                            metric.Key,
                            metric.Label,
                            metric.Unit ?? "adimensional",
                            metric.Reason ?? "a leitura não está disponível"));
                }

                evidence.Add(new CopilotEvidence(
                    $"{AuditEvidencePrefix}.{section.Key}.{item.Key}",
                    CopilotEvidenceKind.Audit,
                    section.Key,
                    Band: null,
                    report.Condition?.PointId,
                    report.Condition?.ChannelOrGroupId,
                    Array.AsReadOnly(readings.ToArray()),
                    item.Detail));
            }
        }
    }

    private static void AddPerceptual(List<CopilotEvidence> evidence, ProjectDocument project)
    {
        foreach (PerceptualSessionDocument session in project.Sessions)
        {
            PerceptualSummary summary = PerceptualSummaryBuilder.Build(session);

            foreach (PerceptualAttributeSummary attribute in summary.Attributes)
            {
                var readings = new List<CopilotQuantity>(attribute.Tallies.Count + 2);
                foreach (PerceptualAttributeTally tally in attribute.Tallies)
                {
                    readings.Add(CopilotQuantity.Read($"wins.{tally.Token}", $"vitórias de {tally.Token}", tally.Wins, "ficha"));
                }

                readings.Add(CopilotQuantity.Read("ties", "empates", attribute.Ties, "julgamento"));
                readings.Add(CopilotQuantity.Read("inconclusive", "inconclusivos", attribute.Inconclusive, "julgamento"));

                evidence.Add(new CopilotEvidence(
                    $"{PerceptualEvidencePrefix}.{session.Id}.{attribute.Attribute}",
                    CopilotEvidenceKind.Perceptual,
                    session.Id,
                    Band: null,
                    PointId: null,
                    ChannelOrGroupId: null,
                    Array.AsReadOnly(readings.ToArray()),
                    $"A escuta cega registrou {attribute.Tallies.Count} preset(s) em {attribute.Label}, com {attribute.Ties} empate(s) e {attribute.Inconclusive} inconclusivo(s)."));
            }

            foreach (PerceptualFrontBassConfirmation confirmation in summary.FrontBassConfirmations)
            {
                evidence.Add(new CopilotEvidence(
                    $"{PerceptualEvidencePrefix}.{session.Id}.frontBass.{confirmation.SheetId}",
                    CopilotEvidenceKind.Perceptual,
                    session.Id,
                    Band: null,
                    PointId: null,
                    ChannelOrGroupId: confirmation.AppliedConfigVersionId,
                    Array.AsReadOnly(new[]
                    {
                        CopilotQuantity.Read("round", "rodada", confirmation.Round, "rodada")
                    }),
                    $"O ataque do grave foi confirmado à frente na faixa '{confirmation.Excerpt}' sobre o preset {confirmation.Token}."));
            }
        }
    }

    private static IReadOnlyList<CopilotQuantity> ValuesOf(
        ProjectDocument project, VerificationReport? verification, AuditReport? audit)
    {
        var values = new List<CopilotQuantity>(6)
        {
            CopilotQuantity.Read("configVersions", "versões de configuração", project.ConfigVersions.Count, "versão"),
            CopilotQuantity.Read("rounds", "rodadas", project.Rounds.Count, "rodada"),
            CopilotQuantity.Read("captures", "capturas", project.Captures.Count, "captura"),
            CopilotQuantity.Read("perceptualSheets", "fichas de escuta", SheetsOf(project), "ficha")
        };

        if (verification is not null)
        {
            values.Add(CopilotQuantity.Read("sumsCompared", "somas comparadas", verification.Sums.Count, "soma"));
            values.Add(verification.Sums.Count > 0 && verification.Sums.All(sum => sum.WorstRmsErrorDb is not null)
                ? CopilotQuantity.Read(
                    "worstRmsError",
                    "pior erro RMS entre as somas",
                    verification.Sums.Max(sum => sum.WorstRmsErrorDb!.Value),
                    "dB")
                : CopilotQuantity.Unavailable(
                    "worstRmsError", "pior erro RMS entre as somas", "dB", "nem toda soma tem banda legível"));
            values.Add(CopilotQuantity.Read("causes", "causas suspeitas", verification.Causes.Count, "causa"));
        }
        else
        {
            values.Add(CopilotQuantity.Unavailable(
                "sumsCompared", "somas comparadas", "soma", "a sessão ainda não foi verificada"));
        }

        if (audit is not null)
        {
            values.Add(CopilotQuantity.Read("auditSections", "seções auditadas", audit.Sections.Count, "seção"));
        }

        return Array.AsReadOnly(values.ToArray());
    }

    private static int SheetsOf(ProjectDocument project)
    {
        int count = 0;
        foreach (PerceptualSessionDocument session in project.Sessions)
        {
            count += session.Entries.Count;
        }

        return count;
    }

    private static string DescribeUnreadable(SumComparison sum)
    {
        if (sum.Bands.Count == 0)
        {
            return "a soma não cobre nenhuma junção";
        }

        IReadOnlyList<string> unreadable = sum.UnreadableBands;
        return unreadable.Count > 0
            ? $"as bandas {PtBr.List(unreadable.ToList())} não puderam ser lidas"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"uma banda excede {VerificationTolerances.ApprovalDb:0.##} dB ou a tolerância de chegada");
    }
}
