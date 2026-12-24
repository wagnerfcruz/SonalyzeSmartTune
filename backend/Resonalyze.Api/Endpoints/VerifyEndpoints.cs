using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Api.Endpoints;

/// <summary>Request body for <c>POST /api/verify</c> (Req. 23.1–23.3, 23.5).</summary>
/// <param name="RoundId">The round the verification sums were taken in; required.</param>
/// <param name="AppliedConfigVersionId">The configuration version applied to the DSP; its prediction is what the sums are
/// compared with. Required.</param>
/// <param name="MeasurementIds">The verification-sum captures to compare, by id; null or empty verifies every sum of the
/// round.</param>
public sealed record VerifyRequest(
    string? RoundId = null,
    string? AppliedConfigVersionId = null,
    IReadOnlyList<string>? MeasurementIds = null);

/// <summary>One junction band of one compared sum, as the API shows it (Req. 23.1).</summary>
public sealed record SumBandDto(
    string Junction,
    double? RmsErrorDb,
    double? PredictedDipDb,
    double? MeasuredDipDb,
    int Bins,
    double? ArrivalDifferenceMs);

/// <summary>One compared sum, as the API shows it (Req. 23.1, 23.5).</summary>
/// <param name="Passed">The sum's own verdict: every band it covers was readable and within the limits.</param>
/// <param name="UnreadableBands">The junctions this sum covers that the capture could not be read in.</param>
/// <param name="CoverageComplete">False when the capture covers fewer junctions than the sum claims: the comparison is
/// incomplete, which is a different answer from a measured failure.</param>
public sealed record SumComparisonDto(
    string? Kind,
    string? ChannelOrGroupId,
    IReadOnlyList<string> MemberChannelIds,
    string PointId,
    IReadOnlyList<SumBandDto> Bands,
    double? WorstRmsErrorDb,
    double? MeasuredArrivalMs,
    string MeasurementId,
    bool Passed,
    IReadOnlyList<string> UnreadableBands,
    bool CoverageComplete);

/// <summary>One suggested cause, as the API shows it (Req. 23.3).</summary>
public sealed record CauseDto(
    string Kind,
    string? ChannelId,
    string Description,
    double ExplainedFraction,
    double ErrorBeforeDb,
    double ErrorAfterDb);

/// <summary>One variant levelled for A/B listening (Req. 23.4).</summary>
public sealed record AbVariantDto(
    string VariantId,
    string Name,
    string BaseConfigVersionId,
    double LevelDb,
    double TrimDb,
    double ResidualDb,
    bool Clamped);

/// <summary>The report's own context, echoed so a client never has to re-derive it (Req. 16.9, 21.10).</summary>
public sealed record VerificationContextDto(
    string Intent,
    string? PresetConfigVersionId,
    string RoundId,
    string? RoundConfigVersionId,
    string? AppliedConfigVersionId,
    string? BaseConfigVersionId);

/// <summary>One requested verification sum that could not be compared (N04).</summary>
public sealed record VerificationRefusalDto(
    string MeasurementId,
    string? Key,
    string? PointId,
    string Reason,
    string Code,
    string Message,
    IReadOnlyList<string>? MissingChannelIds = null);

/// <summary>The verification's whole answer as the API shows it (Req. 23.1–23.4).</summary>
public sealed record VerifyDto(
    bool Passed,
    VerificationContextDto Context,
    IReadOnlyList<SumComparisonDto> Sums,
    IReadOnlyList<CauseDto> Causes,
    IReadOnlyList<AbVariantDto> Ab,
    IReadOnlyList<VerificationRefusalDto>? Refusals = null);

/// <summary>The A/B alone, with the message a client shows when the project has nothing to compare (Req. 23.4, 25.6).</summary>
public sealed record AbDto(
    VerificationContextDto Context,
    IReadOnlyList<AbVariantDto> Variants,
    IReadOnlyList<string> Messages);

/// <summary>
/// <c>POST /api/verify</c> and <c>GET /api/variants/ab</c> (Req. 23.1–23.4): the handlers are static so a test calls them
/// without a server, and the verification itself stays in <see cref="VerificationService"/> with no dependency on ASP.NET.
/// </summary>
public static class VerificationEndpoints
{
    /// <summary>Problem code of a request without a round, or with one the project does not have.</summary>
    public const string VerifyNoRoundCode = "VERIFY_NO_ROUND";

    /// <summary>Problem code of a request without the applied version, or with one the project does not have.</summary>
    public const string VerifyNoVersionCode = "VERIFY_NO_VERSION";

    /// <summary>Problem code of a request naming a capture that is not a verification sum of the round.</summary>
    public const string VerifyUnknownSumCode = "VERIFY_UNKNOWN_SUM";

    /// <summary>Problem code of a round with no verification sum to compare at all.</summary>
    public const string VerifyNoSumCode = "VERIFY_NO_SUM";

    private static readonly JsonSerializerOptions Json = ProjectEndpoints.JsonOptions;

    /// <summary>Maps the verification routes.</summary>
    public static IEndpointRouteBuilder MapVerifyEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/verify", (VerifyRequest? request, WizardSessionState state) => Verify(request, state));
        endpoints.MapGet(
            "/api/variants/ab",
            (string? roundId, string? appliedConfigVersionId, WizardSessionState state) =>
                Ab(roundId, appliedConfigVersionId, state));
        return endpoints;
    }

    /// <summary>Runs the verification over the open project.</summary>
    public static Results<JsonHttpResult<VerifyDto>, ProblemHttpResult> Verify(
        [FromBody] VerifyRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new VerifyRequest();

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        if (Resolve(request.RoundId, request.AppliedConfigVersionId, snapshot, out ProblemHttpResult? problem) is not { } context)
        {
            return problem!;
        }

        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);
        var inputs = InputsOf(snapshot, documents, context, request.MeasurementIds);

        if (request.MeasurementIds is { Count: > 0 } requested)
        {
            IReadOnlyList<CaptureDocument> sums = VerificationService.SumCaptures(inputs);
            foreach (string id in requested.Order(StringComparer.Ordinal))
            {
                if (!sums.Any(capture => string.Equals(capture.Id, id, StringComparison.Ordinal)))
                {
                    return ApiProblems.Create(
                        StatusCodes.Status400BadRequest, "Soma desconhecida", VerifyUnknownSumCode,
                        $"A rodada '{context.RoundId}' não tem a soma '{id}' como captura de verificação.");
                }
            }
        }

        if (VerificationService.SumCaptures(inputs).Count == 0)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Nenhuma soma medida", VerifyNoSumCode,
                "A rodada não tem somas de verificação para comparar. Meça as quatro somas antes de verificar.");
        }

        VerificationReport report = VerificationService.Verify(inputs);
        return TypedResults.Json(ToVerifyDto(report), Json, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>Levels the project's variants for A/B listening.</summary>
    public static Results<JsonHttpResult<AbDto>, ProblemHttpResult> Ab(
        string? roundId, string? appliedConfigVersionId, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        if (Resolve(roundId, appliedConfigVersionId, snapshot, out ProblemHttpResult? problem) is not { } context)
        {
            return problem!;
        }

        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);
        var inputs = InputsOf(snapshot, documents, context, targetSumIds: null);
        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(inputs, refusals: null);
        IReadOnlyList<AbVariant> variants = VariantLeveler.Level(inputs, plants);

        var messages = new List<string>(1);
        if (variants.Count == 0)
        {
            messages.Add(snapshot.Variants.Count == 0
                ? "O projeto ainda não tem variantes. Salve uma variante no ajuste fino para comparar no ouvido."
                : "Nenhuma variante pôde ser lida nas capturas desta rodada. Cada via precisa de captura cobrindo de 100 Hz a " +
                  "10 kHz, exceto onde o filtro dela já a silencia.");
        }
        else if (variants.Count < VariantLeveler.ShownVariants)
        {
            messages.Add($"O projeto tem {PtBr.Number(variants.Count)} variante(s) comparável(is).");
        }

        return TypedResults.Json(
            new AbDto(
                ToContextDto(context),
                Array.AsReadOnly(variants.Select(ToAbDto).ToArray()),
                Array.AsReadOnly(messages.ToArray())),
            Json, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>Builds what the verification reads from the session and the request.</summary>
    private static VerificationInputs InputsOf(
        WizardSessionSnapshot snapshot,
        IReadOnlyList<CaptureDocument> documents,
        VerificationContext context,
        IReadOnlyList<string>? targetSumIds)
    {
        IReadOnlyList<ChannelConfig> applied = snapshot.ConfigVersions
            .FirstOrDefault(version => string.Equals(version.Id, context.AppliedConfigVersionId, StringComparison.Ordinal))
            ?.Channels ?? Array.Empty<ChannelConfig>();

        return new VerificationInputs(
            QualityEndpoints.ToSnapshot(snapshot),
            documents,
            context,
            applied,
            snapshot.Profile,
            snapshot.Variants,
            targetSumIds,
            PlantRoundId: AcquisitionRoundOf(snapshot, context.RoundId));
    }

    /// <summary>
    /// The round the PLANTS come from (Req. 23.1): the acquisition round, whose individual captures measured each channel
    /// before the sheet was applied. The verification round may be a newer one — the applied version's, where the sums were
    /// recorded — and reading the cabin from there would find no capture at all.
    /// </summary>
    /// <remarks>
    /// The acquisition round is the LAST round that actually carries acoustic captures of the channels at the points the
    /// verification reads, and it is never the verification round itself: the two are the same in a project that has not
    /// applied a sheet, which is exactly what a project with only r0/v0 has.
    ///
    /// When more than one round qualifies, the one whose captures were taken at the SAME sample rate as the verification
    /// round wins: the plants are convolved with the sums' own impulses, and a round measured at another rate would be
    /// resampled — or, worse, compared at the wrong time base. Only when no candidate shares the rate does the newest
    /// round win, which is the behaviour a project with a single rate always had.
    /// </remarks>
    public static string AcquisitionRoundOf(WizardSessionSnapshot snapshot, string verificationRoundId)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);

        // A round that carries the acoustic captures the prediction reads is an acquisition round. The verification
        // round itself is excluded, so a project with only one round falls back to it and nothing changes.
        CaptureDocument[] acoustic = documents
            .Where(capture => capture.Kind == CaptureKind.Acoustic && capture.RoundId is not null)
            .ToArray();
        if (acoustic.Length == 0)
        {
            return verificationRoundId;
        }

        RoundDocument[] candidates = snapshot.Rounds
            .Where(round => !string.Equals(round.Id, verificationRoundId, StringComparison.Ordinal))
            .Where(round => acoustic.Any(capture =>
                string.Equals(capture.RoundId, round.Id, StringComparison.Ordinal)))
            .ToArray();
        if (candidates.Length == 0)
        {
            return verificationRoundId;
        }

        // The rate the verification round itself is declared at — the field the round carries, NOT its captures: the round
        // is created empty and filled as the sums are recorded, so reading the rate from the captures would find none.
        int? verificationRate = snapshot.Rounds
            .FirstOrDefault(round => string.Equals(round.Id, verificationRoundId, StringComparison.Ordinal))
            ?.SampleRateHz;

        RoundDocument? chosen = verificationRate is { } rate
            ? candidates
                .Where(round => acoustic.Any(capture =>
                    string.Equals(capture.RoundId, round.Id, StringComparison.Ordinal) &&
                    capture.SampleRateHz == rate))
                .OrderBy(round => round.CreatedUtc)
                .LastOrDefault()
            : null;

        chosen ??= candidates.OrderBy(round => round.CreatedUtc).LastOrDefault();
        return chosen?.Id ?? verificationRoundId;
    }

    /// <summary>
    /// Resolves the round and the applied version from the request, or the problem to answer with. A missing or unknown
    /// round or version is a 400 with its own code (Req. 23.1).
    /// </summary>
    private static VerificationContext? Resolve(
        string? roundId, string? appliedVersionId, WizardSessionSnapshot snapshot, out ProblemHttpResult? problem)
    {
        problem = null;
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);

        if (string.IsNullOrWhiteSpace(roundId) || project.Round(roundId) is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem rodada", VerifyNoRoundCode,
                string.IsNullOrWhiteSpace(roundId)
                    ? "Informe a rodada em que as somas foram medidas."
                    : $"A rodada '{roundId}' não existe no projeto.");
            return null;
        }

        if (string.IsNullOrWhiteSpace(appliedVersionId) || project.ConfigVersion(appliedVersionId) is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Versão aplicada desconhecida", VerifyNoVersionCode,
                string.IsNullOrWhiteSpace(appliedVersionId)
                    ? "Informe a versão de configuração aplicada no DSP: é contra ela que as somas são comparadas."
                    : $"O projeto não tem a versão de configuração '{appliedVersionId}'.");
            return null;
        }

        // The five references stay distinct (Req. 16.9): the round's raw version, the applied one, the preset a reference
        // names, the intent that reference implies and the base the variant being heard starts from.
        ConfigVersion applied = project.ConfigVersion(appliedVersionId)!;

        // The base is the one the variant ACTUALLY being verified was built on — resolved from the applied version, never
        // from whichever variant happens to sort first: a project may hold variants of different bases, and borrowing another
        // adjustment's base would misreport what the listener is comparing (Req. 23.5). A version that is not a variant (a
        // hand-typed one, the raw round, an exported solution) has no variant base at all, and the answer says so.
        string? baseVersion = BaseVersionOf(applied, snapshot.Variants);

        return new VerificationContext(
            Intent: applied.Kind == ConfigKind.Solution ? nameof(PresetIntent.ExistingPreset) : nameof(PresetIntent.NewTuning),
            PresetConfigVersionId: applied.Kind == ConfigKind.Solution ? applied.Id : null,
            RoundId: roundId!,
            RoundConfigVersionId: project.Round(roundId!)!.ConfigVersionId,
            AppliedConfigVersionId: applied.Id,
            BaseConfigVersionId: baseVersion);
    }

    /// <summary>
    /// The base configuration version of the variant the applied version IS, or null when the applied version is not a
    /// variant. The project stores variants apart from versions, so a version counts as a variant when it carries the
    /// variant's id (a version named after the variant it applies) or when every one of its channels is dialled exactly as the
    /// variant's — the same settings on the DSP, which is what "hearing that variant" means. The first variant in the project's
    /// own order wins a tie, never an arbitrary one, so the same project always resolves the same base (Req. 23.5, 25.4).
    /// </summary>
    private static string? BaseVersionOf(ConfigVersion applied, IReadOnlyList<VariantDocument> variants)
    {
        VariantDocument? variant =
            variants.FirstOrDefault(candidate => string.Equals(candidate.Id, applied.Id, StringComparison.Ordinal)) ??
            variants.FirstOrDefault(candidate => SameChannels(candidate.Channels, applied.Channels));
        return variant?.BaseConfigVersionId;
    }

    /// <summary>True when two channel lists dial exactly the same settings, channel for channel.</summary>
    private static bool SameChannels(IReadOnlyList<ChannelConfig> left, IReadOnlyList<ChannelConfig> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        foreach (ChannelConfig config in left)
        {
            // The PEQ bank is compared BY VALUE: it arrives as a separate list instance from the session, so a reference
            // comparison would read two identical banks as different and misreport which variant the applied version is.
            if (!right.Any(other => SameChannel(config, other)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True when two channels dial the same settings, including the same PEQ bank declared slot by slot. Every
    /// member is compared by value, not by the record's own equality: the bank is a list instance, which would compare by
    /// reference.</summary>
    private static bool SameChannel(ChannelConfig left, ChannelConfig right) =>
        string.Equals(left.ChannelId, right.ChannelId, StringComparison.Ordinal) &&
        left.DelayMs == right.DelayMs &&
        left.Invert == right.Invert &&
        left.GainDb == right.GainDb &&
        Equals(left.HighPass, right.HighPass) &&
        Equals(left.LowPass, right.LowPass) &&
        left.RotationDegrees == right.RotationDegrees &&
        Equals(left.AllPass, right.AllPass) &&
        left.FiltersDeclared == right.FiltersDeclared &&
        SamePeqBank(left.PeqBank, right.PeqBank);

    /// <summary>True when two declared PEQ banks say the same thing, slot by slot; null counts as an unknown bank.</summary>
    private static bool SamePeqBank(DeclaredPeqBank? left, DeclaredPeqBank? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        return left.State == right.State && left.Slots.SequenceEqual(right.Slots);
    }

    /// <summary>Projects the report onto the API's own DTOs.</summary>
    /// <param name="report">The verification's answer.</param>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is null.</exception>
    public static VerifyDto ToVerifyDto(VerificationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        return new VerifyDto(
            report.Passed,
            ToContextDto(report.Context),
            Array.AsReadOnly(report.Sums.Select(ToSumDto).ToArray()),
            Array.AsReadOnly(report.Causes
                .Select(cause => new CauseDto(
                    cause.Kind.ToString(), cause.ChannelId, cause.Description,
                    cause.ExplainedFraction, cause.ErrorBeforeDb, cause.ErrorAfterDb))
                .ToArray()),
            Array.AsReadOnly(report.Ab.Select(ToAbDto).ToArray()),
            Array.AsReadOnly(report.UnresolvedSums
                .Select(refusal => new VerificationRefusalDto(
                    refusal.MeasurementId,
                    refusal.Key,
                    refusal.PointId,
                    refusal.Reason.ToString(),
                    refusal.Code,
                    refusal.Message,
                    refusal.MissingChannelIds))
                .ToArray()));
    }

    /// <summary>Projects one comparison onto the API's own DTO.</summary>
    /// <param name="sum">The comparison.</param>
    /// <exception cref="ArgumentNullException"><paramref name="sum"/> is null.</exception>
    public static SumComparisonDto ToSumDto(SumComparison sum)
    {
        ArgumentNullException.ThrowIfNull(sum);

        return new SumComparisonDto(
            sum.Kind?.ToString(),
            sum.ChannelOrGroupId,
            sum.MemberChannelIds,
            sum.PointId,
            Array.AsReadOnly(sum.Bands
                .Select(band => new SumBandDto(
                    band.Junction, band.RmsErrorDb, band.PredictedDipDb, band.MeasuredDipDb, band.Bins,
                    band.ArrivalDifferenceMs))
                .ToArray()),
            sum.WorstRmsErrorDb,
            sum.MeasuredArrivalMs,
            sum.MeasurementId,
            sum.MagnitudePassed,
            sum.UnreadableBands,
            sum.HasFullCoverage);
    }

    private static AbVariantDto ToAbDto(AbVariant variant) =>
        new(variant.VariantId, variant.Name, variant.BaseConfigVersionId,
            variant.LevelDb, variant.TrimDb, variant.ResidualDb, variant.Clamped);

    private static VerificationContextDto ToContextDto(VerificationContext context) =>
        new(context.Intent, context.PresetConfigVersionId, context.RoundId, context.RoundConfigVersionId,
            context.AppliedConfigVersionId, context.BaseConfigVersionId);
}