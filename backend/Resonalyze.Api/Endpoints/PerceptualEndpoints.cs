using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Perceptual;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Api.Endpoints;

/// <summary>One preset of a blind session as the request names it (T26).</summary>
/// <param name="Kind">"ConfigVersion" or "Variant".</param>
/// <param name="PresetId">The id of the configuration version or variant.</param>
/// <param name="AppliedConfigVersionId">The version the preset applies; null when the caller lets the route derive it,
/// which only works for a configuration version preset.</param>
/// <param name="TrimDb">The levelling cut, in dB; null when not levelled.</param>
/// <param name="ResidualDb">The residual after the trim, in dB; null when not levelled.</param>
/// <param name="TrimClamped">True when the cut hit the gain floor.</param>
public sealed record PerceptualPresetRequest(
    PerceptualPresetKind Kind,
    string PresetId,
    string? AppliedConfigVersionId = null,
    double? TrimDb = null,
    double? ResidualDb = null,
    bool TrimClamped = false);

/// <summary>Request body for <c>POST /api/perceptual/sessions</c> (T26).</summary>
/// <param name="Id">The session id; generated when null.</param>
/// <param name="Name">The session name.</param>
/// <param name="RubricId">The rubric id; the neutral rubric when null.</param>
/// <param name="Position">The listening position; the driver's seat when null.</param>
/// <param name="Seat">Where the listener sits.</param>
/// <param name="Season">The season or campaign.</param>
/// <param name="Seed">The seed of the listening order; drawn when null, which is the default.</param>
/// <param name="Presets">The levelled presets to hear.</param>
public sealed record PerceptualSessionRequest(
    string? Id,
    string? Name,
    string? RubricId,
    ListeningPosition? Position,
    string? Seat,
    string? Season,
    int? Seed,
    IReadOnlyList<PerceptualPresetRequest>? Presets);

/// <summary>One attribute judged in one round, as the request names it (T26).</summary>
/// <param name="Attribute">The attribute; null is refused.</param>
/// <param name="Verdict">"Preferred", "Tie" or "Inconclusive"; null is refused.</param>
/// <param name="PreferredToken">The token preferred; required for a preference and refused for a tie or an
/// inconclusive.</param>
/// <param name="Notes">What the listener heard.</param>
public sealed record PerceptualJudgementRequest(
    PerceptualAttribute? Attribute,
    PerceptualVerdict? Verdict,
    string? PreferredToken = null,
    string? Notes = null);

/// <summary>Request body for <c>POST /api/perceptual/sessions/{id}/entries</c> (T26).</summary>
/// <param name="Id">The sheet id; generated when null.</param>
/// <param name="TrackId">The user's track identifier.</param>
/// <param name="TrackName">The user's track name.</param>
/// <param name="Excerpt">The excerpt label, e.g. "0:42–1:05".</param>
/// <param name="Round">The round number, from 1.</param>
/// <param name="Seat">Where the listener sat.</param>
/// <param name="Judgements">The attributes judged.</param>
/// <param name="FrontBassAttackConfirmed">True when the listener confirmed the front bass attack.</param>
/// <param name="FrontBassToken">The token of the applied preset the confirmation is bound to.</param>
/// <param name="Evidence">The evidence note.</param>
public sealed record PerceptualSheetRequest(
    string? Id,
    string? TrackId,
    string? TrackName,
    string? Excerpt,
    int? Round,
    string? Seat,
    IReadOnlyList<PerceptualJudgementRequest>? Judgements,
    bool FrontBassAttackConfirmed = false,
    string? FrontBassToken = null,
    string? Evidence = null);

/// <summary>One judgement as the API writes it (T26).</summary>
public sealed record PerceptualJudgementDto(
    PerceptualAttribute Attribute,
    string AttributeLabel,
    PerceptualVerdict Verdict,
    string VerdictLabel,
    string? PreferredToken,
    string? Notes);

/// <summary>One sheet as the API writes it (T26).</summary>
public sealed record PerceptualSheetDto(
    string Id,
    string TrackId,
    string TrackName,
    string Excerpt,
    int Round,
    string Seat,
    IReadOnlyList<PerceptualJudgementDto> Judgements,
    bool FrontBassAttackConfirmed,
    string? FrontBassToken,
    string? Evidence,
    DateTimeOffset CreatedUtc);

/// <summary>
/// One preset of a session as the API writes it (T26). While the session is blind, <see cref="Kind"/>,
/// <see cref="PresetId"/>, <see cref="AppliedConfigVersionId"/>, <see cref="TrimDb"/>, <see cref="ResidualDb"/> and
/// <see cref="TrimClamped"/> are null: the client only learns which configuration a token is after the reveal.
/// </summary>
public sealed record PerceptualPresetDto(
    string Token,
    PerceptualPresetKind? Kind,
    string? PresetId,
    string? AppliedConfigVersionId,
    double? TrimDb,
    double? ResidualDb,
    bool? TrimClamped,
    int OrderIndex);

/// <summary>
/// A blind session as the API writes it (T26): the rubric, where and when it was heard, the seed of the order, the
/// presets with their tokens, the sheets and the summary. <see cref="IsOfficialScore"/> is always false and
/// <see cref="NoOfficialScoreStatement"/> says the sheet offers evidence and never estimates an official score.
/// </summary>
public sealed record PerceptualSessionDto(
    string Id,
    string Name,
    string RubricId,
    string RubricName,
    string Disclaimer,
    ListeningPosition Position,
    string Seat,
    string Season,
    string? Seed,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? RevealedUtc,
    bool IsRevealed,
    bool IsOfficialScore,
    string NoOfficialScoreStatement,
    IReadOnlyList<PerceptualPresetDto> Presets,
    IReadOnlyList<PerceptualSheetDto> Entries,
    PerceptualSummaryDto Summary);

/// <summary>One token's wins on one attribute (T26).</summary>
public sealed record PerceptualAttributeTallyDto(string Token, int Wins);

/// <summary>The tally of one attribute (T26).</summary>
public sealed record PerceptualAttributeSummaryDto(
    PerceptualAttribute Attribute,
    string Label,
    IReadOnlyList<PerceptualAttributeTallyDto> Tallies,
    int Ties,
    int Inconclusive);

/// <summary>One confirmed front bass attack (T26).</summary>
public sealed record PerceptualFrontBassDto(
    string SheetId,
    string TrackId,
    string Excerpt,
    int Round,
    string Token,
    string? AppliedConfigVersionId);

/// <summary>One excerpt the user supplied (T26).</summary>
public sealed record PerceptualExcerptDto(string TrackId, string TrackName, string Excerpt, int Rounds);

/// <summary>
/// The comparative summary of a session (T26). It counts what the listener reported and carries no weighted total, no
/// ranking and no classification; <see cref="IsOfficialScore"/> is always false.
/// </summary>
public sealed record PerceptualSummaryDto(
    string SessionId,
    bool IsRevealed,
    bool IsOfficialScore,
    string NoOfficialScoreStatement,
    IReadOnlyList<PerceptualAttributeSummaryDto> Attributes,
    IReadOnlyList<PerceptualFrontBassDto> FrontBassConfirmations,
    IReadOnlyList<PerceptualExcerptDto> Excerpts,
    int Ties,
    int Inconclusive,
    IReadOnlyList<string> Messages);

/// <summary>The rubric as the API writes it (T26).</summary>
public sealed record PerceptualRubricDto(
    string Id,
    string Name,
    string Disclaimer,
    IReadOnlyList<PerceptualCriterionDto> Criteria);

/// <summary>One criterion of a rubric (T26).</summary>
public sealed record PerceptualCriterionDto(
    string CriterionId,
    string Name,
    PerceptualAttribute Attribute,
    string AttributeLabel,
    string Guidance);

/// <summary>
/// The perceptual endpoints (T26): <c>GET /api/perceptual/rubrics</c> lists the rubrics,
/// <c>POST /api/perceptual/sessions</c> creates a blind session, <c>GET /api/perceptual/sessions</c> and
/// <c>GET /api/perceptual/sessions/{id}</c> read them, <c>POST /api/perceptual/sessions/{id}/entries</c> records a sheet,
/// <c>POST /api/perceptual/sessions/{id}/reveal</c> reveals the mapping and
/// <c>GET /api/perceptual/sessions/{id}/summary</c> returns the comparative summary. The handlers are static so tests call
/// them without a running server.
/// </summary>
public static class PerceptualEndpoints
{
    /// <summary>Problem code of a session the project does not have.</summary>
    public const string UnknownSessionCode = PerceptualSessionLog.UnknownSessionCode;

    /// <summary>Problem code of a session that is already revealed.</summary>
    public const string SessionClosedCode = PerceptualSessionLog.SessionClosedCode;

    /// <summary>Problem code of a front bass confirmation with no applied preset behind it.</summary>
    public const string FrontBassNeedsAppliedPresetCode = PerceptualSessionLog.FrontBassNeedsAppliedPresetCode;

    /// <summary>Problem code of an invalid request or sheet.</summary>
    public const string InvalidRequestCode = PerceptualSessionLog.InvalidSheetCode;

    /// <summary>Response JSON options matching the other endpoint modules (camelCase, text enums).</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    public static IEndpointRouteBuilder MapPerceptualEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/perceptual/rubrics", ListRubrics);
        endpoints.MapPost("/api/perceptual/sessions", (PerceptualSessionRequest? body, WizardSessionState state) =>
            Create(body, state));
        endpoints.MapGet("/api/perceptual/sessions", List);
        endpoints.MapGet("/api/perceptual/sessions/{id}", Get);
        endpoints.MapPost("/api/perceptual/sessions/{id}/entries", (string id, PerceptualSheetRequest? body,
            WizardSessionState state) => AddEntry(id, body, state));
        endpoints.MapPost("/api/perceptual/sessions/{id}/reveal", (string id, WizardSessionState state) =>
            Reveal(id, state));
        endpoints.MapGet("/api/perceptual/sessions/{id}/summary", Summary);
        return endpoints;
    }

    /// <summary><c>GET /api/perceptual/rubrics</c>: the rubrics this app ships, the neutral one first.</summary>
    public static JsonHttpResult<IReadOnlyList<PerceptualRubricDto>> ListRubrics() =>
        TypedResults.Json<IReadOnlyList<PerceptualRubricDto>>(
            new[] { ToRubricDto(PerceptualRubrics.Neutral) }, JsonOptions);

    /// <summary><c>POST /api/perceptual/sessions</c>: creates a blind session with a random order and opaque tokens.</summary>
    public static Results<JsonHttpResult<PerceptualSessionDto>, ProblemHttpResult> Create(
        PerceptualSessionRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (request?.Presets is not { Count: > 0 } presets)
        {
            return Invalid("Informe ao menos um preset para a sessão cega.");
        }

        var candidates = new List<PerceptualPresetCandidate>(presets.Count);
        foreach (PerceptualPresetRequest preset in presets)
        {
            if (preset is null || string.IsNullOrWhiteSpace(preset.PresetId))
            {
                return Invalid("Todo preset da sessão cega precisa de um identificador.");
            }

            if (!Enum.IsDefined(preset.Kind))
            {
                return Invalid($"A origem do preset '{preset.PresetId}' não é válida.");
            }

            // A configuration version preset applies itself: the caller need not repeat the id, and repeating a different
            // one would describe a version that is not the preset being heard.
            string applied = preset.Kind == PerceptualPresetKind.ConfigVersion
                ? string.IsNullOrWhiteSpace(preset.AppliedConfigVersionId) ? preset.PresetId : preset.AppliedConfigVersionId
                : preset.AppliedConfigVersionId ?? string.Empty;

            candidates.Add(new PerceptualPresetCandidate(
                preset.Kind,
                preset.PresetId,
                applied,
                preset.TrimDb,
                preset.ResidualDb,
                preset.TrimClamped));
        }

        try
        {
            PerceptualSessionDocument session = state.AddPerceptualSession(
                request.Id,
                request.Name,
                request.RubricId,
                request.Position ?? ListeningPosition.Driver,
                request.Seat,
                request.Season,
                candidates,
                request.Seed);

            return TypedResults.Json(ToDto(session), JsonOptions, statusCode: StatusCodes.Status201Created);
        }
        catch (PerceptualRefusal refusal)
        {
            return Refusal(refusal);
        }
        catch (ArgumentException exception)
        {
            return Invalid(exception.Message);
        }
    }

    /// <summary><c>GET /api/perceptual/sessions</c>: every session of the open project, in the order they were added.</summary>
    public static JsonHttpResult<IReadOnlyList<PerceptualSessionDto>> List(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        IReadOnlyList<PerceptualSessionDocument> sessions = state.GetSnapshot().Sessions;
        var dtos = new List<PerceptualSessionDto>(sessions.Count);
        foreach (PerceptualSessionDocument session in sessions)
        {
            dtos.Add(ToDto(session));
        }

        return TypedResults.Json<IReadOnlyList<PerceptualSessionDto>>(dtos, JsonOptions);
    }

    /// <summary><c>GET /api/perceptual/sessions/{id}</c>: one session, its tokens hidden while it is blind.</summary>
    public static Results<JsonHttpResult<PerceptualSessionDto>, ProblemHttpResult> Get(
        string? id, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        PerceptualSessionDocument? session = Find(state, id);
        return session is null ? Unknown(id) : TypedResults.Json(ToDto(session), JsonOptions);
    }

    /// <summary><c>POST /api/perceptual/sessions/{id}/entries</c>: records one sheet of one round.</summary>
    public static Results<JsonHttpResult<PerceptualSessionDto>, ProblemHttpResult> AddEntry(
        string? id, PerceptualSheetRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (request is null)
        {
            return Invalid("Informe a ficha de escuta.");
        }

        if (string.IsNullOrWhiteSpace(request.TrackId) || string.IsNullOrWhiteSpace(request.TrackName) ||
            string.IsNullOrWhiteSpace(request.Excerpt))
        {
            return Invalid("Informe o identificador, o nome e o trecho da faixa do usuário.");
        }

        if (request.Round is not { } round || round < 1)
        {
            return Invalid("Informe a rodada da escuta, a partir de 1.");
        }

        if (request.Judgements is not { Count: > 0 } judgements)
        {
            return Invalid("Informe ao menos um atributo julgado na ficha.");
        }

        var mapped = new List<PerceptualJudgement>(judgements.Count);
        foreach (PerceptualJudgementRequest judgement in judgements)
        {
            if (judgement?.Attribute is not { } attribute || judgement.Verdict is not { } verdict)
            {
                return Invalid("Todo julgamento precisa do atributo e do resultado.");
            }

            mapped.Add(new PerceptualJudgement(attribute, verdict, judgement.PreferredToken, judgement.Notes));
        }

        var sheet = new PerceptualSheetEntry(
            string.IsNullOrWhiteSpace(request.Id) ? $"ficha-{Guid.NewGuid():N}" : request.Id.Trim(),
            request.TrackId.Trim(),
            request.TrackName.Trim(),
            request.Excerpt.Trim(),
            round,
            request.Seat?.Trim() ?? string.Empty,
            Array.AsReadOnly(mapped.ToArray()),
            request.FrontBassAttackConfirmed,
            request.FrontBassToken,
            request.Evidence,
            DateTimeOffset.UtcNow);

        try
        {
            PerceptualSessionDocument updated = state.AddPerceptualSheet(id, sheet);
            return TypedResults.Json(ToDto(updated), JsonOptions, statusCode: StatusCodes.Status201Created);
        }
        catch (PerceptualRefusal refusal)
        {
            return Refusal(refusal);
        }
    }

    /// <summary><c>POST /api/perceptual/sessions/{id}/reveal</c>: reveals the token-to-preset mapping.</summary>
    public static Results<JsonHttpResult<PerceptualSessionDto>, ProblemHttpResult> Reveal(
        string? id, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        try
        {
            return TypedResults.Json(ToDto(state.RevealPerceptualSession(id)), JsonOptions);
        }
        catch (PerceptualRefusal refusal)
        {
            return Refusal(refusal);
        }
    }

    /// <summary><c>GET /api/perceptual/sessions/{id}/summary</c>: the comparative summary of one session.</summary>
    public static Results<JsonHttpResult<PerceptualSummaryDto>, ProblemHttpResult> Summary(
        string? id, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        PerceptualSessionDocument? session = Find(state, id);
        return session is null
            ? Unknown(id)
            : TypedResults.Json(ToSummaryDto(PerceptualSummaryBuilder.Build(session)), JsonOptions);
    }

    /// <summary>A session as the UI reads it; the real preset ids appear only after the reveal.</summary>
    public static PerceptualSessionDto ToDto(PerceptualSessionDocument session)
    {
        ArgumentNullException.ThrowIfNull(session);
        PerceptualRubric rubric = PerceptualRubrics.Find(session.RubricId) ?? PerceptualRubrics.Neutral;

        var presets = new List<PerceptualPresetDto>(session.Presets.Count);
        foreach (PerceptualPresetEntry preset in session.Presets)
        {
            presets.Add(new PerceptualPresetDto(
                preset.Token,
                session.IsRevealed ? preset.Kind : null,
                session.IsRevealed ? preset.PresetId : null,
                session.IsRevealed ? preset.AppliedConfigVersionId : null,
                session.IsRevealed ? Finite(preset.TrimDb) : null,
                session.IsRevealed ? Finite(preset.ResidualDb) : null,
                session.IsRevealed ? preset.TrimClamped : null,
                preset.OrderIndex));
        }

        var entries = new List<PerceptualSheetDto>(session.Entries.Count);
        foreach (PerceptualSheetEntry sheet in session.Entries)
        {
            var judgements = new List<PerceptualJudgementDto>(sheet.Judgements.Count);
            foreach (PerceptualJudgement judgement in sheet.Judgements)
            {
                judgements.Add(new PerceptualJudgementDto(
                    judgement.Attribute,
                    PerceptualLabels.Attribute(judgement.Attribute),
                    judgement.Verdict,
                    PerceptualLabels.Verdict(judgement.Verdict),
                    judgement.PreferredToken,
                    judgement.Notes));
            }

            entries.Add(new PerceptualSheetDto(
                sheet.Id,
                sheet.TrackId,
                sheet.TrackName,
                sheet.Excerpt,
                sheet.Round,
                sheet.Seat,
                Array.AsReadOnly(judgements.ToArray()),
                sheet.FrontBassAttackConfirmed,
                sheet.FrontBassToken,
                sheet.Evidence,
                sheet.CreatedUtc));
        }

        return new PerceptualSessionDto(
            session.Id,
            session.Name,
            rubric.Id,
            rubric.Name,
            rubric.Disclaimer,
            session.Position,
            session.Seat,
            session.Season,
            session.IsRevealed ? session.Seed : null,
            session.CreatedUtc,
            session.RevealedUtc,
            session.IsRevealed,
            IsOfficialScore: false,
            PerceptualRubrics.NoOfficialScoreStatement,
            Array.AsReadOnly(presets.ToArray()),
            Array.AsReadOnly(entries.ToArray()),
            ToSummaryDto(PerceptualSummaryBuilder.Build(session)));
    }

    /// <summary>The summary as the API writes it.</summary>
    public static PerceptualSummaryDto ToSummaryDto(PerceptualSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        var attributes = new List<PerceptualAttributeSummaryDto>(summary.Attributes.Count);
        foreach (PerceptualAttributeSummary attribute in summary.Attributes)
        {
            var tallies = new List<PerceptualAttributeTallyDto>(attribute.Tallies.Count);
            foreach (PerceptualAttributeTally tally in attribute.Tallies)
            {
                tallies.Add(new PerceptualAttributeTallyDto(tally.Token, tally.Wins));
            }

            attributes.Add(new PerceptualAttributeSummaryDto(
                attribute.Attribute,
                attribute.Label,
                Array.AsReadOnly(tallies.ToArray()),
                attribute.Ties,
                attribute.Inconclusive));
        }

        var confirmations = new List<PerceptualFrontBassDto>(summary.FrontBassConfirmations.Count);
        foreach (PerceptualFrontBassConfirmation confirmation in summary.FrontBassConfirmations)
        {
            confirmations.Add(new PerceptualFrontBassDto(
                confirmation.SheetId,
                confirmation.TrackId,
                confirmation.Excerpt,
                confirmation.Round,
                confirmation.Token,
                summary.IsRevealed ? confirmation.AppliedConfigVersionId : null));
        }

        var excerpts = new List<PerceptualExcerptDto>(summary.Excerpts.Count);
        foreach (PerceptualExcerpt excerpt in summary.Excerpts)
        {
            excerpts.Add(new PerceptualExcerptDto(excerpt.TrackId, excerpt.TrackName, excerpt.Excerpt, excerpt.Rounds));
        }

        return new PerceptualSummaryDto(
            summary.SessionId,
            summary.IsRevealed,
            summary.IsOfficialScore,
            summary.NoOfficialScoreStatement,
            Array.AsReadOnly(attributes.ToArray()),
            Array.AsReadOnly(confirmations.ToArray()),
            Array.AsReadOnly(excerpts.ToArray()),
            summary.Ties,
            summary.Inconclusive,
            summary.Messages);
    }

    private static PerceptualRubricDto ToRubricDto(PerceptualRubric rubric)
    {
        var criteria = new List<PerceptualCriterionDto>(rubric.Criteria.Count);
        foreach (PerceptualCriterion criterion in rubric.Criteria)
        {
            criteria.Add(new PerceptualCriterionDto(
                criterion.CriterionId,
                criterion.Name,
                criterion.Attribute,
                PerceptualLabels.Attribute(criterion.Attribute),
                criterion.Guidance));
        }

        return new PerceptualRubricDto(rubric.Id, rubric.Name, rubric.Disclaimer, Array.AsReadOnly(criteria.ToArray()));
    }

    // A DTO never carries NaN or ±Infinity: JSON has no literal for them, and the serializer's named-literal handling
    // would put them in the text as strings a client does not expect. A number nobody recorded is null.
    private static double? Finite(double? value) => value is { } number && double.IsFinite(number) ? number : null;

    private static PerceptualSessionDocument? Find(WizardSessionState state, string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        foreach (PerceptualSessionDocument session in state.GetSnapshot().Sessions)
        {
            if (string.Equals(session.Id, id, StringComparison.Ordinal))
            {
                return session;
            }
        }

        return null;
    }

    private static ProblemHttpResult Unknown(string? id) =>
        ApiProblems.Create(
            StatusCodes.Status404NotFound, "Sessão não encontrada", UnknownSessionCode,
            $"A sessão perceptiva '{id}' não está no projeto aberto.");

    private static ProblemHttpResult Refusal(PerceptualRefusal refusal) => ApiProblems.Create(
        refusal.Code switch
        {
            UnknownSessionCode => StatusCodes.Status404NotFound,
            SessionClosedCode => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        },
        refusal.Code == UnknownSessionCode ? "Sessão não encontrada" : "Requisição recusada",
        refusal.Code,
        refusal.Message);

    private static ProblemHttpResult Invalid(string message) =>
        ApiProblems.Create(StatusCodes.Status400BadRequest, "Requisição inválida", InvalidRequestCode, message);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }
}
