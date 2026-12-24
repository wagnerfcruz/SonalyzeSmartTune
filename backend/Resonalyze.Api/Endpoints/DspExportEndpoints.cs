using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Export;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Refinement;

namespace Resonalyze.Api.Endpoints;

/// <summary>
/// Request body for <c>POST /api/export</c> (T25.3): the accepted revision to export, the format, and — when the
/// revision is a refinement's — the session and the memory it plays from.
/// </summary>
/// <param name="ConfigVersionId">The configuration version to export; the project's current version when null.</param>
/// <param name="FormatId">The format id, e.g. <c>equalizer-apo</c>; required.</param>
/// <param name="RefinementSessionId">The refinement session whose accepted revision is exported; null exports the
/// version's own base revision.</param>
/// <param name="Slot">The memory to export: "A" for the base, "B" for the accepted delta. Null reads the session's
/// current memory, or A when no session is named.</param>
/// <param name="ExportId">The export's id; drawn when null.</param>
/// <param name="ConfirmMissingHighPass">Confirms that a way with a known Fs and no high-pass is protected outside the
/// DSP; without it the export of such a way answers 409.</param>
public sealed record DspExportRequest(
    string? ConfigVersionId = null,
    string? FormatId = null,
    string? RefinementSessionId = null,
    string? Slot = null,
    string? ExportId = null,
    bool ConfirmMissingHighPass = false);

/// <summary>
/// Request body for <c>POST /api/export/{exportId}/verify-roundtrip</c> (T25.3): the file the operator saved or the
/// device's software wrote, and the channel it belongs to.
/// </summary>
/// <param name="ChannelId">The channel the file was read back for; required.</param>
/// <param name="Content">The file's text; required.</param>
/// <param name="ReadDspOutput">The DSP output the operator says the file was loaded into; null when not stated. A value
/// other than the channel's own output is a swapped destination.</param>
/// <param name="ReadChannelId">The channel the operator says the file was loaded into; null when not stated. A value
/// other than the channel being conferred is a swapped destination.</param>
public sealed record DspRoundTripRequest(
    string? ChannelId = null,
    string? Content = null,
    int? ReadDspOutput = null,
    string? ReadChannelId = null);

/// <summary>One channel's file as the API shows it (T25.3), with that channel's own round-trip verdict.</summary>
/// <param name="ChannelId">The channel the file belongs to.</param>
/// <param name="SuggestedFileName">The suggested file name.</param>
/// <param name="ContentSha256">The SHA-256 of the exported content.</param>
/// <param name="OmittedOrManualFields">Every field the file does not carry.</param>
/// <param name="RoundTripVerdict">This channel's verdict: Pending, Equivalent, Divergent or Unsupported.</param>
/// <param name="Divergences">Every divergence this channel's conference found.</param>
/// <param name="RoundTripNote">What this channel's reading proved, in Portuguese; null until it is read back.</param>
/// <param name="VerifiedUtc">When this channel's file was read back; null until then.</param>
/// <param name="ReadContentSha256">The SHA-256 of the text read back for this channel; null until it is conferred.</param>
public sealed record DspExportFileDto(
    string ChannelId,
    string SuggestedFileName,
    string ContentSha256,
    IReadOnlyList<DspOmittedField> OmittedOrManualFields,
    string RoundTripVerdict,
    IReadOnlyList<DspRoundTripDivergenceDto> Divergences,
    string? RoundTripNote,
    DateTimeOffset? VerifiedUtc,
    string? ReadContentSha256);

/// <summary>One PEQ slot of the sheet as the API shows it (T25.3).</summary>
public sealed record DspExportSlotDto(
    int Slot,
    string Type,
    double FrequencyHz,
    double GainDb,
    double Q,
    string Convention,
    bool Bypassed,
    bool Locked,
    bool InFile);

/// <summary>One channel's line of the sheet as the API shows it (T25.3), with no NaN or infinity anywhere.</summary>
public sealed record DspExportSheetRowDto(
    string ChannelId,
    string ChannelName,
    int DspOutput,
    double DelayMs,
    double DelayCm,
    bool Invert,
    double GainDb,
    string? HighPass,
    string? LowPass,
    double? RotationDegrees,
    string? AllPass,
    bool AllPassInFile,
    double PreampDb,
    string QConvention,
    IReadOnlyList<DspExportSlotDto> Slots);

/// <summary>The synchronized sheet as the API shows it (T25.3).</summary>
public sealed record DspExportSheetDto(
    string ConfigVersionId,
    string RevisionId,
    string Fingerprint,
    string Slot,
    string FormatId,
    string ProfileRevision,
    IReadOnlyList<DspExportSheetRowDto> Rows);

/// <summary>One divergence as the API shows it (T25.3), tagged with the channel it belongs to.</summary>
/// <param name="Code">The stable code, e.g. <c>CHANNEL_SWAPPED</c>.</param>
/// <param name="Message">The divergence in Portuguese.</param>
/// <param name="ChannelId">The channel the divergence belongs to; null when the message already names it.</param>
public sealed record DspRoundTripDivergenceDto(string Code, string Message, string? ChannelId = null);

/// <summary>
/// One export as the API shows it (T25.3): the revision it was written from, the format, the files, the sheet and the
/// round-trip verdict. The file's content is returned only on the export that just wrote it, so the operator can save
/// it; a stored record carries the hash, not the text.
/// </summary>
/// <param name="Id">The export's id.</param>
/// <param name="ConfigVersionId">The configuration version the revision describes.</param>
/// <param name="RevisionId">The revision's id.</param>
/// <param name="Fingerprint">The fingerprint of the settings the revision dials.</param>
/// <param name="Slot">The memory the DSP plays the revision from.</param>
/// <param name="FormatId">The format id.</param>
/// <param name="FormatName">The format's display name.</param>
/// <param name="Extension">The file's extension.</param>
/// <param name="ProfileRevision">The profile the export was validated against.</param>
/// <param name="Files">One file per channel.</param>
/// <param name="Contents">The files' texts, by channel id; empty on a stored record.</param>
/// <param name="Sheet">The synchronized sheet.</param>
/// <param name="RoundTripVerdict">The round-trip verdict.</param>
/// <param name="Divergences">Every divergence the conference found.</param>
/// <param name="RoundTripNote">What the reading proved, in Portuguese; null until the file is read back.</param>
/// <param name="CreatedUtc">When the export was made.</param>
/// <param name="VerifiedUtc">When the last channel's file was read back; null until one is.</param>
public sealed record DspExportDto(
    string Id,
    string ConfigVersionId,
    string RevisionId,
    string Fingerprint,
    string Slot,
    string FormatId,
    string FormatName,
    string Extension,
    string ProfileRevision,
    IReadOnlyList<DspExportFileDto> Files,
    IReadOnlyDictionary<string, string> Contents,
    DspExportSheetDto Sheet,
    string RoundTripVerdict,
    IReadOnlyList<DspRoundTripDivergenceDto> Divergences,
    string? RoundTripNote,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? VerifiedUtc);

/// <summary>
/// The DSP export's HTTP surface (T25.3): the formats, the export of an accepted revision, the round-trip conference
/// and the stored records. The handlers are static so a test calls them without a server; the arithmetic stays in
/// <see cref="DspExporter"/> and <see cref="DspRoundTripVerifier"/>, and every mutation is persisted in
/// <see cref="WizardSessionState"/> under its gate.
/// </summary>
public static class DspExportEndpoints
{
    /// <summary>Problem code of a request naming a version the project does not have.</summary>
    public const string NoVersionCode = DspExportCodes.NoConfigVersionCode;

    /// <summary>Problem code of a request naming a refinement session the project does not have.</summary>
    public const string NoRevisionCode = DspExportCodes.NoRevisionCode;

    /// <summary>Problem code of a format this build does not carry.</summary>
    public const string UnknownFormatCode = DspExportCodes.UnknownFormatCode;

    /// <summary>Problem code of a parameter off the device grid.</summary>
    public const string OffGridCode = DspExportCodes.OffGridCode;

    /// <summary>Problem code of a channel the project does not have.</summary>
    public const string UnknownChannelCode = DspExportCodes.UnknownChannelCode;

    /// <summary>Problem code of an export the project does not have.</summary>
    public const string UnknownExportCode = DspExportCodes.UnknownExportCode;

    /// <summary>Problem code of a format without a round-trip reader.</summary>
    public const string ReadUnsupportedCode = DspExportCodes.ReadUnsupportedCode;

    /// <summary>Problem code of an export already conferred.</summary>
    public const string AlreadyVerifiedCode = DspExportCodes.AlreadyVerifiedCode;

    /// <summary>Problem code of a request missing a required member.</summary>
    public const string InvalidRequestCode = "INVALID_REQUEST";

    private static readonly JsonSerializerOptions Json = ProjectEndpoints.JsonOptions;

    /// <summary>Maps the export routes.</summary>
    public static IEndpointRouteBuilder MapDspExportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/export/formats", () => Formats());
        endpoints.MapGet("/api/export", (WizardSessionState state) => List(state));
        endpoints.MapGet("/api/export/{exportId}", (string exportId, WizardSessionState state) => Get(exportId, state));
        endpoints.MapPost("/api/export", (DspExportRequest? body, WizardSessionState state) => Export(body, state));
        endpoints.MapPost("/api/export/{exportId}/verify-roundtrip",
            (string exportId, DspRoundTripRequest? body, WizardSessionState state) =>
                VerifyRoundTrip(exportId, body, state));
        return endpoints;
    }

    /// <summary><c>GET /api/export/formats</c>: every format, with its reader and the fields it never carries.</summary>
    public static JsonHttpResult<IReadOnlyList<DspExportFormatInfo>> Formats() =>
        TypedResults.Json(DspExportFormatInfo.All(), Json, statusCode: StatusCodes.Status200OK);

    /// <summary><c>GET /api/export</c>: every export of the project, in the order they were made.</summary>
    public static JsonHttpResult<IReadOnlyList<DspExportDto>> List(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        return TypedResults.Json<IReadOnlyList<DspExportDto>>(
            Array.AsReadOnly(snapshot.Exports.Select(record => ToDto(record, contents: null)).ToArray()),
            Json,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary><c>GET /api/export/{exportId}</c>: one export, or 404.</summary>
    public static Results<JsonHttpResult<DspExportDto>, ProblemHttpResult> Get(
        string exportId, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        DspExportRecord? record = snapshot.Exports.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, exportId, StringComparison.Ordinal));
        if (record is null)
        {
            return UnknownExport(exportId);
        }

        return TypedResults.Json(ToDto(record, contents: null), Json, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>
    /// <c>POST /api/export</c>: exports an accepted revision — the version's own base, or the base/candidate revision of
    /// a refinement session — as the chosen format, and records the export in the wizard state. A 200 that discarded
    /// the record would lose the hash the round-trip conference reads the file back against.
    /// </summary>
    public static Results<JsonHttpResult<DspExportDto>, ProblemHttpResult> Export(
        DspExportRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new DspExportRequest();

        if (string.IsNullOrWhiteSpace(request.FormatId))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Formato não informado", InvalidRequestCode,
                "Informe o formato do arquivo a exportar; GET /api/export/formats lista os disponíveis.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        if (!TryResolve(snapshot, request, out ConfigVersion version, out RefinementRevision revision,
                out ProblemHttpResult? problem))
        {
            return problem!;
        }

        IEqProfileFormat format;
        try
        {
            format = DspExporter.Format(request.FormatId.Trim());
        }
        catch (DspExportRefusal refusal)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Formato desconhecido", refusal.Code, refusal.Message);
        }

        DspExportPackage package;
        try
        {
            package = DspExporter.Export(version, snapshot.Profile, snapshot.Car, format, revision, snapshot.EnvelopeMap,
                request.ConfirmMissingHighPass);
        }
        catch (DspExportRefusal refusal)
        {
            return ApiProblems.Create(
                refusal.Code == DspExportCodes.MissingHighPassCode
                    ? StatusCodes.Status409Conflict
                    : StatusCodes.Status422UnprocessableEntity,
                "Exportação recusada", refusal.Code, refusal.Message);
        }

        string id = string.IsNullOrWhiteSpace(request.ExportId)
            ? "exp-" + Guid.NewGuid().ToString("N")
            : request.ExportId.Trim();
        DspExportRecord record = DspExportRecord.From(id, package, DateTimeOffset.UtcNow);
        try
        {
            DspExportRecord stored = state.AddDspExport(record);
            var contents = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (DspChannelFile file in package.Files)
            {
                contents[file.ChannelId] = file.Content;
            }

            return TypedResults.Json(
                ToDto(stored, contents), Json, statusCode: StatusCodes.Status201Created);
        }
        catch (DspExportRefusal refusal)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Exportação recusada", refusal.Code, refusal.Message);
        }
    }

    /// <summary>
    /// <c>POST /api/export/{exportId}/verify-roundtrip</c>: reads the file back and confers it against the export. A
    /// format without a reader answers 200 with the UNSUPPORTED verdict — the declaration is the answer, not an error —
    /// and a divergence answers 200 with the DIVERGENT verdict and every divergence listed, because the conference ran
    /// and its result is what the operator needs. The verdict is persisted on the record.
    /// </summary>
    public static Results<JsonHttpResult<DspExportDto>, ProblemHttpResult> VerifyRoundTrip(
        string exportId, DspRoundTripRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new DspRoundTripRequest();

        if (string.IsNullOrWhiteSpace(request.ChannelId) || request.Content is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Requisição inválida", InvalidRequestCode,
                "Informe o canal e o conteúdo do arquivo lido.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        DspExportRecord? record = snapshot.Exports.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, exportId, StringComparison.Ordinal));
        if (record is null)
        {
            return UnknownExport(exportId);
        }

        // Only the channel being conferred is refused when it already carries a verdict: each file is read back on its
        // own, so conferring one channel never blocks the others of the same export.
        DspExportFileRecord? file = record.FileOf(request.ChannelId.Trim());
        if (file is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Canal desconhecido", UnknownChannelCode,
                $"A exportação '{exportId}' não tem o canal '{request.ChannelId.Trim()}'.");
        }

        if (!file.IsPending)
        {
            return ApiProblems.Create(
                StatusCodes.Status409Conflict, "Arquivo já conferido", AlreadyVerifiedCode,
                $"O arquivo do canal '{file.ChannelId}' da exportação '{exportId}' já foi conferido " +
                $"({file.RoundTripVerdict}); a primeira leitura é a que vale.");
        }

        IEqProfileFormat format;
        try
        {
            format = DspExporter.Format(record.FormatId);
        }
        catch (DspExportRefusal refusal)
        {
            return ApiProblems.Create(
                StatusCodes.Status409Conflict, "Formato desconhecido", refusal.Code, refusal.Message);
        }

        ProductEqCapabilities capabilities = ProductEqCapabilities.FromProfile(snapshot.Profile);
        DspRoundTripResult result;
        try
        {
            result = DspRoundTripVerifier.Verify(
                ToPackage(record),
                format,
                request.Content,
                request.ChannelId.Trim(),
                snapshot.Profile,
                capabilities,
                request.ReadDspOutput,
                request.ReadChannelId);
        }
        catch (DspExportRefusal refusal)
        {
            int status = refusal.Code switch
            {
                DspExportCodes.ReadUnsupportedCode => StatusCodes.Status422UnprocessableEntity,
                DspExportCodes.UnknownChannelCode => StatusCodes.Status400BadRequest,
                _ => StatusCodes.Status422UnprocessableEntity
            };
            return ApiProblems.Create(status, "Conferência recusada", refusal.Code, refusal.Message);
        }

        try
        {
            DspExportRecord updated = state.VerifyDspExport(
                exportId, request.ChannelId.Trim(), request.Content, result);
            return TypedResults.Json(ToDto(updated, contents: null), Json, statusCode: StatusCodes.Status200OK);
        }
        catch (DspExportRefusal refusal)
        {
            int status = refusal.Code switch
            {
                DspExportCodes.AlreadyVerifiedCode => StatusCodes.Status409Conflict,
                DspExportCodes.UnknownExportCode => StatusCodes.Status404NotFound,
                _ => StatusCodes.Status400BadRequest
            };
            return ApiProblems.Create(status, "Conferência recusada", refusal.Code, refusal.Message);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Resolution helpers
    // ---------------------------------------------------------------------------------------------------------------

    // The version and the revision to export: the refinement session's memory when one is named, the version's own
    // base otherwise. A slot the session does not have, or a version the project lost, is refused before any export.
    private static bool TryResolve(
        WizardSessionSnapshot snapshot,
        DspExportRequest request,
        out ConfigVersion version,
        out RefinementRevision revision,
        out ProblemHttpResult? problem)
    {
        version = null!;
        revision = null!;
        problem = null;

        if (!string.IsNullOrWhiteSpace(request.RefinementSessionId))
        {
            RefinementSessionDocument? session = snapshot.Refinements.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, request.RefinementSessionId.Trim(), StringComparison.Ordinal));
            if (session is null)
            {
                problem = ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Sessão de refinamento desconhecida", NoRevisionCode,
                    $"A sessão de refinamento '{request.RefinementSessionId}' não está no projeto aberto.");
                return false;
            }

            RefinementMemorySlot slot = session.CurrentSlot;
            if (!string.IsNullOrWhiteSpace(request.Slot) &&
                !Enum.TryParse(request.Slot.Trim(), ignoreCase: true, out slot))
            {
                problem = ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Memória inválida", NoRevisionCode,
                    $"A memória '{request.Slot}' não existe; use A ou B.");
                return false;
            }

            if (slot == RefinementMemorySlot.B && session.Applied is null)
            {
                problem = ApiProblems.Create(
                    StatusCodes.Status409Conflict, "Memória B vazia", NoRevisionCode,
                    $"A sessão '{session.Id}' não tem nenhum delta aplicado na memória B; exporte a memória A.");
                return false;
            }

            RefinementRevision bound = slot == RefinementMemorySlot.B ? session.Applied!.Revision : session.Base;
            ConfigVersion? found = snapshot.ConfigVersions.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, bound.ConfigVersionId, StringComparison.Ordinal));
            if (found is null)
            {
                problem = ApiProblems.Create(
                    StatusCodes.Status409Conflict, "Versão da revisão ausente", NoRevisionCode,
                    $"A versão de configuração '{bound.ConfigVersionId}' da revisão '{bound.RevisionId}' não " +
                    "existe mais no projeto.");
                return false;
            }

            version = found;
            revision = bound;
            return true;
        }

        string? versionId = string.IsNullOrWhiteSpace(request.ConfigVersionId)
            ? snapshot.CurrentConfigVersion?.Id
            : request.ConfigVersionId.Trim();
        ConfigVersion? resolved = versionId is null
            ? null
            : snapshot.ConfigVersions.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, versionId, StringComparison.Ordinal));
        if (resolved is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Versão desconhecida", NoVersionCode,
                versionId is null
                    ? "O projeto ainda não tem uma versão de configuração; crie a configuração inicial antes de exportar."
                    : $"O projeto não tem a versão de configuração '{versionId}'.");
            return false;
        }

        version = resolved;
        revision = RefinementRevision.Base(resolved);
        return true;
    }

    // The export a stored record describes, rebuilt from the record itself: the sheet's rows are the ones the export
    // wrote, so the conference compares the file with what was exported and never with a fresh calculation.
    private static DspExportPackage ToPackage(DspExportRecord record) =>
        new(
            record.ConfigVersionId,
            record.RevisionId,
            record.Fingerprint,
            record.Slot,
            record.FormatId,
            record.FormatName,
            record.Extension,
            Array.AsReadOnly(record.Files
                .Select(file => new DspChannelFile(
                    file.ChannelId,
                    file.SuggestedFileName,
                    string.Empty,
                    file.ContentSha256,
                    file.OmittedOrManualFields))
                .ToArray()),
            new DspExportSheet(
                record.ConfigVersionId,
                record.RevisionId,
                record.Fingerprint,
                record.Slot,
                record.FormatId,
                record.ProfileRevision,
                record.Sheet));

    private static ProblemHttpResult UnknownExport(string exportId) =>
        ApiProblems.Create(
            StatusCodes.Status404NotFound, "Exportação desconhecida", UnknownExportCode,
            $"A exportação '{exportId}' não está no projeto aberto.");

    // ---------------------------------------------------------------------------------------------------------------
    // DTO mapping
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The export as the API shows it (T25.3), with every non-finite scalar turned into null.</summary>
    /// <param name="record">The stored export.</param>
    /// <param name="contents">The files' texts, by channel id; null on a stored record.</param>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is null.</exception>
    public static DspExportDto ToDto(DspExportRecord record, IReadOnlyDictionary<string, string>? contents)
    {
        ArgumentNullException.ThrowIfNull(record);

        var files = new DspExportFileDto[record.Files.Count];
        for (int i = 0; i < files.Length; i++)
        {
            DspExportFileRecord file = record.Files[i];
            files[i] = new DspExportFileDto(
                file.ChannelId,
                file.SuggestedFileName,
                file.ContentSha256,
                Array.AsReadOnly(file.OmittedOrManualFields.ToArray()),
                file.RoundTripVerdict.ToString(),
                Array.AsReadOnly(file.DivergencesFound
                    .Select(divergence => new DspRoundTripDivergenceDto(
                        divergence.Code, divergence.Message, divergence.ChannelId))
                    .ToArray()),
                file.RoundTripNote,
                file.VerifiedUtc,
                file.ReadContentSha256);
        }

        var rows = new DspExportSheetRowDto[record.Sheet.Count];
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i] = ToRowDto(record.Sheet[i]);
        }

        return new DspExportDto(
            record.Id,
            record.ConfigVersionId,
            record.RevisionId,
            record.Fingerprint,
            record.Slot.ToString(),
            record.FormatId,
            record.FormatName,
            record.Extension,
            record.ProfileRevision,
            Array.AsReadOnly(files),
            contents ?? new Dictionary<string, string>(StringComparer.Ordinal),
            new DspExportSheetDto(
                record.ConfigVersionId,
                record.RevisionId,
                record.Fingerprint,
                record.Slot.ToString(),
                record.FormatId,
                record.ProfileRevision,
                Array.AsReadOnly(rows)),
            record.RoundTripVerdict.ToString(),
            Array.AsReadOnly(record.Divergences
                .Select(divergence => new DspRoundTripDivergenceDto(
                    divergence.Code, divergence.Message, divergence.ChannelId))
                .ToArray()),
            record.RoundTripNote,
            record.CreatedUtc,
            record.VerifiedUtc);
    }

    /// <summary>One sheet line as the API shows it (T25.3).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="row"/> is null.</exception>
    public static DspExportSheetRowDto ToRowDto(DspExportSheetRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        var slots = new DspExportSlotDto[row.Slots.Count];
        for (int i = 0; i < slots.Length; i++)
        {
            DspExportSlot slot = row.Slots[i];
            slots[i] = new DspExportSlotDto(
                slot.Slot,
                slot.Type.ToString(),
                slot.FrequencyHz,
                slot.GainDb,
                slot.Q,
                slot.Convention.ToString(),
                slot.Bypassed,
                slot.Locked,
                slot.InFile);
        }

        return new DspExportSheetRowDto(
            row.ChannelId,
            row.ChannelName,
            row.DspOutput,
            row.DelayMs,
            row.DelayCm,
            row.Invert,
            row.GainDb,
            FilterText(row.HighPass),
            FilterText(row.LowPass),
            Fn(row.RotationDegrees),
            row.AllPass is { } allPass
                ? string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{allPass.Order}ª ordem em {PtBr.Number(allPass.FrequencyHz, 1)} Hz, Q {PtBr.Number(allPass.Q, 3)}")
                : null,
            row.AllPassInFile,
            row.PreampDb,
            row.QConvention.ToString(),
            Array.AsReadOnly(slots));
    }

    private static string? FilterText(FilterSetting? filter) =>
        filter is null
            ? null
            : $"{FamilyText(filter.Family)} {filter.SlopeDbPerOctave} dB/oct em " +
              $"{PtBr.Number(filter.FrequencyHz, 1)} Hz";

    private static string FamilyText(CrossoverFilterFamily family) => family switch
    {
        CrossoverFilterFamily.Butterworth => "Butterworth",
        CrossoverFilterFamily.LinkwitzRiley => "Linkwitz-Riley",
        CrossoverFilterFamily.Bessel => "Bessel",
        CrossoverFilterFamily.Chebyshev => "Chebyshev",
        _ => family.ToString()
    };

    private static double? Fn(double? value) => value is { } number && double.IsFinite(number) ? number : null;
}
