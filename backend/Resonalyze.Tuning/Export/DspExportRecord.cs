using System.Globalization;
using System.Text.Json.Serialization;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Refinement;

namespace Resonalyze.Tuning.Export;

/// <summary>
/// One channel's file as the project keeps it (T25.3): the destination it was exported for, the file's suggested
/// name, its SHA-256, the fields the operator must dial by hand, and — once that channel's file is read back — its own
/// round-trip verdict. The content itself is not stored — the file lives on the operator's disk — so the hash is what
/// proves a later read is the same file.
/// </summary>
/// <remarks>
/// The verdict is per channel because a format carries one channel's chain: an export of a multi-channel revision is
/// several files, and each is read back and conferred on its own. The members after
/// <paramref name="OmittedOrManualFields"/> default to "not conferred yet", so a file written before the per-channel
/// conference existed reads as pending rather than as attested.
/// </remarks>
/// <param name="ChannelId">The channel the file belongs to.</param>
/// <param name="SuggestedFileName">The suggested file name, with the extension.</param>
/// <param name="ContentSha256">The SHA-256 of the file's content, lowercase hexadecimal.</param>
/// <param name="OmittedOrManualFields">Every field the file does not carry, with the reason and the guidance.</param>
/// <param name="RoundTripVerdict">This channel's round-trip verdict; <see cref="DspRoundTripVerdict.Pending"/> until its
/// file is read back.</param>
/// <param name="Divergences">Every divergence this channel's conference found; null or empty when equivalent or not yet
/// conferred.</param>
/// <param name="RoundTripNote">What this channel's reading proved, in Portuguese; null until its file is read back.</param>
/// <param name="VerifiedUtc">When this channel's file was read back, in UTC; null until then.</param>
/// <param name="ReadContentSha256">The SHA-256 of the text that was read back for this channel, lowercase hexadecimal;
/// null until its file is conferred. It is what proves which file the verdict was made on, and it differs from the
/// exported hash whenever the device's software re-saved the file — which is exactly the case the conference exists to
/// catch.</param>
public sealed record DspExportFileRecord(
    string ChannelId,
    string SuggestedFileName,
    string ContentSha256,
    IReadOnlyList<DspOmittedField> OmittedOrManualFields,
    DspRoundTripVerdict RoundTripVerdict = DspRoundTripVerdict.Pending,
    IReadOnlyList<DspRoundTripDivergence>? Divergences = null,
    string? RoundTripNote = null,
    DateTimeOffset? VerifiedUtc = null,
    string? ReadContentSha256 = null)
{
    /// <summary>The divergences this channel's conference found, never null.</summary>
    public IReadOnlyList<DspRoundTripDivergence> DivergencesFound =>
        Divergences ?? Array.Empty<DspRoundTripDivergence>();

    /// <summary>True when this channel's file has not been read back yet.</summary>
    public bool IsPending => RoundTripVerdict == DspRoundTripVerdict.Pending;

    /// <summary>True when this channel's file was read back and the reading attested equivalence.</summary>
    public bool IsEquivalent => RoundTripVerdict == DspRoundTripVerdict.Equivalent;

    /// <summary>
    /// This channel's record with its conference's result attached. A channel that already carries a verdict is
    /// refused: the first reading is the one that stands, and a second one would silently replace it.
    /// </summary>
    /// <param name="result">The conference's result for this channel.</param>
    /// <param name="readContentSha256">The SHA-256 of the text that was read back.</param>
    /// <param name="nowUtc">When the file was read back.</param>
    /// <exception cref="ArgumentNullException"><paramref name="result"/> is null.</exception>
    /// <exception cref="DspExportRefusal">This channel already carries a verdict.</exception>
    public DspExportFileRecord WithRoundTrip(
        DspRoundTripResult result, string readContentSha256, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(readContentSha256);

        if (!IsPending)
        {
            throw new DspExportRefusal(
                DspExportCodes.AlreadyVerifiedCode,
                $"O arquivo do canal '{ChannelId}' já foi conferido ({RoundTripVerdict}); a primeira leitura é a que vale.");
        }

        return this with
        {
            RoundTripVerdict = result.Verdict,
            Divergences = Array.AsReadOnly(result.Divergences.ToArray()),
            RoundTripNote = result.Note,
            VerifiedUtc = nowUtc,
            ReadContentSha256 = readContentSha256
        };
    }

    /// <summary>
    /// The first problem of this channel's record as content, or null when it holds together: an empty channel or file
    /// name, a hash that is not 64 lowercase hexadecimal digits, a verdict that disagrees with its divergences, or a
    /// verdict without the timestamp and the read hash that prove it.
    /// </summary>
    /// <param name="file">The channel's record.</param>
    /// <exception cref="ArgumentNullException"><paramref name="file"/> is null.</exception>
    public static string? FindProblem(DspExportFileRecord file)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (string.IsNullOrWhiteSpace(file.ChannelId))
        {
            return "um arquivo da exportação não informa o canal";
        }

        if (string.IsNullOrWhiteSpace(file.SuggestedFileName))
        {
            return $"o arquivo do canal '{file.ChannelId}' não informa o nome sugerido";
        }

        if (!IsSha256(file.ContentSha256))
        {
            return $"o SHA-256 do arquivo do canal '{file.ChannelId}' não é hexadecimal de 64 dígitos";
        }

        if (file.OmittedOrManualFields is null)
        {
            return $"o arquivo do canal '{file.ChannelId}' não lista os campos manuais";
        }

        if (!Enum.IsDefined(file.RoundTripVerdict))
        {
            return $"o veredito do arquivo do canal '{file.ChannelId}' não é válido";
        }

        if (file.RoundTripVerdict == DspRoundTripVerdict.Equivalent && file.DivergencesFound.Count > 0)
        {
            return $"o arquivo do canal '{file.ChannelId}' diz ser equivalente e lista divergências";
        }

        if (file.RoundTripVerdict == DspRoundTripVerdict.Divergent && file.DivergencesFound.Count == 0)
        {
            return $"o arquivo do canal '{file.ChannelId}' diz ser divergente e não lista nenhuma divergência";
        }

        if (file.RoundTripVerdict == DspRoundTripVerdict.Pending)
        {
            if (file.VerifiedUtc is not null)
            {
                return $"o arquivo do canal '{file.ChannelId}' está pendente e já informa a data da conferência";
            }

            if (file.ReadContentSha256 is not null)
            {
                return $"o arquivo do canal '{file.ChannelId}' está pendente e já informa o SHA-256 do arquivo lido";
            }

            return null;
        }

        if (file.VerifiedUtc is null)
        {
            return $"o arquivo do canal '{file.ChannelId}' tem veredito e não informa a data da conferência";
        }

        if (!IsSha256(file.ReadContentSha256))
        {
            return $"o SHA-256 do arquivo lido do canal '{file.ChannelId}' não é hexadecimal de 64 dígitos";
        }

        return null;
    }

    internal static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(IsLowerHex);

    private static bool IsLowerHex(char character) =>
        character is (>= '0' and <= '9') or (>= 'a' and <= 'f');
}

/// <summary>
/// One export as the project stores it (T25.3): the revision it was written from, the format, one file per channel
/// with that channel's own round-trip verdict, and the sheet's destination lines. The record is the durable answer to
/// "what was exported, from which revision, and does each file still carry it".
/// </summary>
/// <remarks>
/// The aggregate verdict is DERIVED from the channels, never stored: a format carries one channel's chain, so an
/// export is several files and each is conferred on its own. <see cref="DspRoundTripVerdict.Unsupported"/> wins when
/// the format has no reader, <see cref="DspRoundTripVerdict.Divergent"/> when any conferred channel diverged,
/// <see cref="DspRoundTripVerdict.Pending"/> while any channel is still unread, and
/// <see cref="DspRoundTripVerdict.Equivalent"/> only when every exported channel was conferred as equivalent.
/// </remarks>
/// <param name="Id">The export's id; unique within the project.</param>
/// <param name="ConfigVersionId">The configuration version the revision describes.</param>
/// <param name="RevisionId">The revision's id, e.g. "rev-a" or "rev-b1".</param>
/// <param name="Fingerprint">The fingerprint of the settings the revision dials.</param>
/// <param name="Slot">The memory the DSP plays the revision from.</param>
/// <param name="FormatId">The format id, e.g. <c>equalizer-apo</c>.</param>
/// <param name="FormatName">The format's display name.</param>
/// <param name="Extension">The file's extension, without the dot.</param>
/// <param name="ProfileRevision">A stable string naming the profile the export was validated against.</param>
/// <param name="Files">One file per channel, in channel-id order, each with its own verdict.</param>
/// <param name="Sheet">The synchronized sheet's lines, in channel-id order.</param>
/// <param name="CreatedUtc">When the export was made, in UTC.</param>
public sealed record DspExportRecord(
    string Id,
    string ConfigVersionId,
    string RevisionId,
    string Fingerprint,
    RefinementMemorySlot Slot,
    string FormatId,
    string FormatName,
    string Extension,
    string ProfileRevision,
    IReadOnlyList<DspExportFileRecord> Files,
    IReadOnlyList<DspExportSheetRow> Sheet,
    DateTimeOffset CreatedUtc)
{
    /// <summary>
    /// The export's aggregate verdict, derived from its channels: unsupported when the format has no reader,
    /// divergent when any conferred channel diverged, pending while any channel is still unread, and equivalent only
    /// when every exported channel was conferred as equivalent.
    /// </summary>
    public DspRoundTripVerdict RoundTripVerdict
    {
        get
        {
            bool unsupported = false;
            bool divergent = false;
            bool pending = false;
            foreach (DspExportFileRecord file in Files)
            {
                switch (file.RoundTripVerdict)
                {
                    case DspRoundTripVerdict.Unsupported:
                        unsupported = true;
                        break;
                    case DspRoundTripVerdict.Divergent:
                        divergent = true;
                        break;
                    case DspRoundTripVerdict.Pending:
                        pending = true;
                        break;
                }
            }

            if (unsupported)
            {
                return DspRoundTripVerdict.Unsupported;
            }

            if (divergent)
            {
                return DspRoundTripVerdict.Divergent;
            }

            return pending || Files.Count == 0 ? DspRoundTripVerdict.Pending : DspRoundTripVerdict.Equivalent;
        }
    }

    /// <summary>
    /// Every divergence of every conferred channel, each tagged with the channel it belongs to, in channel-id order.
    /// Empty when no channel diverged.
    /// </summary>
    public IReadOnlyList<DspRoundTripDivergence> Divergences
    {
        get
        {
            var divergences = new List<DspRoundTripDivergence>();
            foreach (DspExportFileRecord file in Files)
            {
                foreach (DspRoundTripDivergence divergence in file.DivergencesFound)
                {
                    divergences.Add(divergence with { ChannelId = file.ChannelId });
                }
            }

            return Array.AsReadOnly(divergences.ToArray());
        }
    }

    /// <summary>
    /// What the readings proved, in Portuguese: the equivalent note when every channel agrees, the divergent note when
    /// any channel diverged, the unsupported declaration when the format has no reader, and — while channels remain
    /// unread — how many are still pending. Null when nothing was read back yet.
    /// </summary>
    public string? RoundTripNote
    {
        get
        {
            int pending = Files.Count(file => file.IsPending);
            if (pending == Files.Count)
            {
                return null;
            }

            return RoundTripVerdict switch
            {
                DspRoundTripVerdict.Unsupported => DspRoundTripResult.Unsupported().Note,
                DspRoundTripVerdict.Divergent => DspRoundTripResult.Divergent(Divergences).Note,
                DspRoundTripVerdict.Pending =>
                    $"Conferência pendente: {pending} de {Files.Count} canais ainda não foram lidos de volta. " +
                    "A equivalência só é atestada quando todos os canais conferirem.",
                _ => DspRoundTripResult.Equivalent().Note
            };
        }
    }

    /// <summary>When the last channel's file was read back, in UTC; null until one is.</summary>
    public DateTimeOffset? VerifiedUtc
    {
        get
        {
            DateTimeOffset? latest = null;
            foreach (DspExportFileRecord file in Files)
            {
                if (file.VerifiedUtc is { } stamp && (latest is null || stamp > latest))
                {
                    latest = stamp;
                }
            }

            return latest;
        }
    }

    /// <summary>True when every exported channel was conferred as equivalent.</summary>
    public bool IsEquivalent => RoundTripVerdict == DspRoundTripVerdict.Equivalent;

    /// <summary>True when no channel has been read back yet.</summary>
    public bool IsPending => RoundTripVerdict == DspRoundTripVerdict.Pending;

    /// <summary>The file of <paramref name="channelId"/>; null when the export has none.</summary>
    public DspExportFileRecord? FileOf(string channelId) =>
        Files.FirstOrDefault(file => string.Equals(file.ChannelId, channelId, StringComparison.Ordinal));

    /// <summary>The sheet line of <paramref name="channelId"/>; null when the export has none.</summary>
    public DspExportSheetRow? RowOf(string channelId) =>
        Sheet.FirstOrDefault(row => string.Equals(row.ChannelId, channelId, StringComparison.Ordinal));

    /// <summary>
    /// This record with one channel's conference result attached (T25.3). Only that channel is refused when it already
    /// carries a verdict; the other channels of the same export stay conferrable, because each file is read back on its
    /// own.
    /// </summary>
    /// <param name="channelId">The channel whose file was read back.</param>
    /// <param name="result">The conference's result for that channel.</param>
    /// <param name="readContentSha256">The SHA-256 of the text that was read back.</param>
    /// <param name="nowUtc">When the file was read back.</param>
    /// <exception cref="ArgumentNullException"><paramref name="result"/> is null.</exception>
    /// <exception cref="DspExportRefusal">The export has no such channel, or that channel already carries a verdict.</exception>
    public DspExportRecord WithChannelRoundTrip(
        string channelId, DspRoundTripResult result, string readContentSha256, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);

        int index = -1;
        for (int i = 0; i < Files.Count; i++)
        {
            if (string.Equals(Files[i].ChannelId, channelId, StringComparison.Ordinal))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            throw new DspExportRefusal(
                DspExportCodes.UnknownChannelCode,
                $"A exportação '{Id}' não tem o canal '{channelId}'.");
        }

        var files = new DspExportFileRecord[Files.Count];
        for (int i = 0; i < files.Length; i++)
        {
            files[i] = i == index
                ? Files[i].WithRoundTrip(result, readContentSha256, nowUtc)
                : Files[i];
        }

        return this with { Files = Array.AsReadOnly(files) };
    }

    /// <summary>
    /// The first problem of <paramref name="record"/> as content, or null when it holds together: an empty id, a
    /// missing revision identity, a format nobody named, no file, a channel whose record breaks its own rules, a sheet
    /// number that is not finite, or a sheet line that does not match the file it describes. The references to the
    /// project's versions belong to <see cref="Projects.ProjectIntegrity"/>, which reads the whole project.
    /// </summary>
    /// <param name="record">The record.</param>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is null.</exception>
    public static string? FindProblem(DspExportRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (string.IsNullOrWhiteSpace(record.Id))
        {
            return "o identificador da exportação está vazio";
        }

        if (string.IsNullOrWhiteSpace(record.ConfigVersionId))
        {
            return $"a exportação '{record.Id}' não informa a versão de configuração";
        }

        if (string.IsNullOrWhiteSpace(record.RevisionId) || string.IsNullOrWhiteSpace(record.Fingerprint))
        {
            return $"a exportação '{record.Id}' precisa do identificador e do fingerprint da revisão";
        }

        if (string.IsNullOrWhiteSpace(record.FormatId) || string.IsNullOrWhiteSpace(record.FormatName))
        {
            return $"a exportação '{record.Id}' não informa o formato";
        }

        if (string.IsNullOrWhiteSpace(record.ProfileRevision))
        {
            return $"a exportação '{record.Id}' não informa a revisão do perfil";
        }

        if (record.Files is null || record.Files.Count == 0)
        {
            return $"a exportação '{record.Id}' não tem nenhum arquivo";
        }

        if (record.Sheet is null || record.Sheet.Count == 0)
        {
            return $"a exportação '{record.Id}' não tem nenhuma linha de folha";
        }

        var channels = new HashSet<string>(StringComparer.Ordinal);
        foreach (DspExportFileRecord file in record.Files)
        {
            if (file is null)
            {
                return $"a exportação '{record.Id}' lista um arquivo vazio";
            }

            if (!channels.Add(file.ChannelId))
            {
                return $"a exportação '{record.Id}' lista o canal '{file.ChannelId}' duas vezes";
            }

            if (DspExportFileRecord.FindProblem(file) is { } fileProblem)
            {
                return $"a exportação '{record.Id}': {fileProblem}";
            }
        }

        foreach (DspExportSheetRow row in record.Sheet)
        {
            if (row is null)
            {
                return $"a exportação '{record.Id}' lista uma linha de folha vazia";
            }

            if (SheetNumbers(row) is { } numberProblem)
            {
                return $"a exportação '{record.Id}': {numberProblem}";
            }

            if (!channels.Contains(row.ChannelId))
            {
                return $"a folha da exportação '{record.Id}' tem o canal '{row.ChannelId}', que não tem arquivo";
            }
        }

        return null;
    }

    // Every number the sheet carries must be finite: a NaN or an infinity would poison the project file and every
    // reader of the sheet.
    private static string? SheetNumbers(DspExportSheetRow row)
    {
        if (!double.IsFinite(row.DelayMs) || !double.IsFinite(row.DelayCm) || !double.IsFinite(row.GainDb) ||
            !double.IsFinite(row.PreampDb))
        {
            return $"a linha de folha do canal '{row.ChannelId}' tem um número que não é finito";
        }

        if (row.RotationDegrees is { } rotation && !double.IsFinite(rotation))
        {
            return $"a rotação de fase da linha de folha do canal '{row.ChannelId}' não é um número finito";
        }

        if (row.AllPass is { } allPass &&
            (!double.IsFinite(allPass.FrequencyHz) || !double.IsFinite(allPass.Q)))
        {
            return $"o all-pass da linha de folha do canal '{row.ChannelId}' tem um número que não é finito";
        }

        foreach (DspExportSlot slot in row.Slots)
        {
            if (!double.IsFinite(slot.FrequencyHz) || !double.IsFinite(slot.GainDb) || !double.IsFinite(slot.Q))
            {
                return $"o slot {slot.Slot} da linha de folha do canal '{row.ChannelId}' tem um número que não é finito";
            }
        }

        return null;
    }

    /// <summary>The record of <paramref name="package"/>, made when the export is written (T25.3).</summary>
    /// <param name="id">The export's id; unique within the project.</param>
    /// <param name="package">The export.</param>
    /// <param name="nowUtc">When the export was made.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static DspExportRecord From(string id, DspExportPackage package, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var files = new DspExportFileRecord[package.Files.Count];
        for (int i = 0; i < files.Length; i++)
        {
            DspChannelFile file = package.Files[i];
            files[i] = new DspExportFileRecord(
                file.ChannelId,
                file.SuggestedFileName,
                file.ContentSha256,
                Array.AsReadOnly(file.OmittedOrManualFields.ToArray()));
        }

        return new DspExportRecord(
            id.Trim(),
            package.ConfigVersionId,
            package.RevisionId,
            package.Fingerprint,
            package.Slot,
            package.FormatId,
            package.FormatName,
            package.Extension,
            package.Sheet.ProfileRevision,
            Array.AsReadOnly(files),
            Array.AsReadOnly(package.Sheet.Rows.ToArray()),
            nowUtc);
    }
}

/// <summary>
/// The formats the export offers (T25.3), as <c>GET /api/export/formats</c> lists them: the id, the name, the
/// extension, whether the format has a round-trip reader, and which fields it never carries — the ones the operator
/// must always dial by hand.
/// </summary>
/// <param name="Id">The stable format id, e.g. <c>equalizer-apo</c>.</param>
/// <param name="Name">The format's display name.</param>
/// <param name="Extension">The file's extension, without the dot.</param>
/// <param name="CanExport">True when the format writes files.</param>
/// <param name="HasRoundTripReader">True when the format reads a file back, so a round-trip conference is possible.</param>
/// <param name="CarriesPreamp">True when the format has a preamp slot.</param>
/// <param name="SupportsShelvingFilters">True when the format realizes shelves.</param>
/// <param name="AllPassOrders">The all-pass orders the format realizes, e.g. <c>[2]</c>.</param>
/// <param name="ManualFields">The fields the format never carries, in Portuguese, so the operator knows before
/// choosing it.</param>
public sealed record DspExportFormatInfo(
    string Id,
    string Name,
    string Extension,
    bool CanExport,
    bool HasRoundTripReader,
    bool CarriesPreamp,
    bool SupportsShelvingFilters,
    IReadOnlyList<int> AllPassOrders,
    IReadOnlyList<string> ManualFields)
{
    /// <summary>The formats the export offers, in <see cref="EqProfileFormats.All"/> order.</summary>
    public static IReadOnlyList<DspExportFormatInfo> All()
    {
        var formats = new DspExportFormatInfo[EqProfileFormats.All.Count];
        for (int i = 0; i < formats.Length; i++)
        {
            IEqProfileFormat format = EqProfileFormats.All[i];
            var orders = new List<int>(2);
            if (format.SupportsAllPass(PeqBandType.AllPassFirstOrder))
            {
                orders.Add(1);
            }

            if (format.SupportsAllPass(PeqBandType.AllPassSecondOrder))
            {
                orders.Add(2);
            }

            var manual = new List<string>(6);
            if (!format.CarriesPreamp)
            {
                manual.Add("preamp (ganho de saída do canal)");
            }

            manual.Add("delay");
            manual.Add("polaridade");
            manual.Add("high-pass e low-pass");
            manual.Add("rotação de fase");
            if (orders.Count == 0)
            {
                manual.Add("all-pass");
            }

            if (!format.SupportsShelvingFilters)
            {
                manual.Add("shelves (low shelf e high shelf)");
            }

            formats[i] = new DspExportFormatInfo(
                DspExporter.FormatId(format),
                format.Name,
                format.Extension,
                format.CanExport,
                format.CanImport,
                format.CarriesPreamp,
                format.SupportsShelvingFilters,
                Array.AsReadOnly(orders.ToArray()),
                Array.AsReadOnly(manual.ToArray()));
        }

        return Array.AsReadOnly(formats);
    }
}
