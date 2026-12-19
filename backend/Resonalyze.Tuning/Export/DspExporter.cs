using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Refinement;

namespace Resonalyze.Tuning.Export;

/// <summary>Stable codes of an export refusal (T25.1). English SNAKE_CASE, as the tests and the CLI read them.</summary>
public static class DspExportCodes
{
    /// <summary>The request names a configuration version the project does not have.</summary>
    public const string NoConfigVersionCode = "DSP_EXPORT_NO_CONFIG_VERSION";

    /// <summary>The request names a revision that does not describe the version being exported.</summary>
    public const string NoRevisionCode = "DSP_EXPORT_NO_REVISION";

    /// <summary>The request names a format <see cref="EqProfileFormats"/> does not carry.</summary>
    public const string UnknownFormatCode = "DSP_EXPORT_UNKNOWN_FORMAT";

    /// <summary>The format cannot export: it is import-only.</summary>
    public const string FormatNotExportableCode = "DSP_EXPORT_FORMAT_NOT_EXPORTABLE";

    /// <summary>A channel of the version is not a channel of the car, so its destination is unknown.</summary>
    public const string UnknownChannelCode = "DSP_EXPORT_UNKNOWN_CHANNEL";

    /// <summary>A parameter sits off the device grid: a delay above the ceiling, a gain off the range or step, a filter
    /// family or slope the device does not offer, or a PEQ band the processor does not realize.</summary>
    public const string OffGridCode = "DSP_EXPORT_OFF_GRID";

    /// <summary>The bank of a channel is unknown, so the file would carry an EQ nobody declared.</summary>
    public const string UnknownBankCode = "DSP_EXPORT_UNKNOWN_BANK";

    /// <summary>The bank holds more bands than the format's file takes.</summary>
    public const string BankTooLargeCode = "DSP_EXPORT_BANK_TOO_LARGE";

    /// <summary>A round-trip read of a format that has no reader.</summary>
    public const string ReadUnsupportedCode = "DSP_EXPORT_READ_UNSUPPORTED";

    /// <summary>The file read back was not recognised as the format it claims.</summary>
    public const string ReadUnrecognizedCode = "DSP_EXPORT_READ_UNRECOGNIZED";

    /// <summary>The export record the request names does not exist.</summary>
    public const string UnknownExportCode = "DSP_EXPORT_UNKNOWN_EXPORT";

    /// <summary>The export record already carries a round-trip verdict.</summary>
    public const string AlreadyVerifiedCode = "DSP_EXPORT_ALREADY_VERIFIED";
}

/// <summary>A refused export or round-trip operation, with its stable code and the reason in Portuguese.</summary>
public sealed class DspExportRefusal(string code, string message) : Exception(message)
{
    /// <summary>One of <see cref="DspExportCodes"/>.</summary>
    public string Code { get; } = code;
}

/// <summary>
/// The verdict of a round-trip conference (T25.2): <see cref="Equivalent"/> only when the file read back carries the
/// same destination channel, the same bank inside the device's resolution and the same cascade response;
/// <see cref="Divergent"/> when any of those broke; <see cref="Unsupported"/> when the format has no reader, in which
/// case nothing is ever attested. Stored and exchanged as text.
/// </summary>
public enum DspRoundTripVerdict
{
    /// <summary>Not conferred yet: the export exists, the file has not been read back.</summary>
    Pending = 0,

    /// <summary>Channel, bank and response agree within the device's resolution. The reading proves the CONTENT of the
    /// file; the control measurement (T18) is what verifies the result in the car.</summary>
    Equivalent = 1,

    /// <summary>Something the DSP dials was lost or changed: an omitted all-pass, a lost preamp, a swapped channel, a
    /// band or Q off the resolution. Equivalence is NOT attested and every divergence is listed.</summary>
    Divergent = 2,

    /// <summary>The format has no reader, so nothing can be attested. Declared explicitly, never silently.</summary>
    Unsupported = 3
}

/// <summary>Stable codes of a round-trip divergence (T25.2), each naming the kind of difference found.</summary>
public static class DspDivergenceCodes
{
    /// <summary>The file belongs to another channel than the one it was exported for.</summary>
    public const string ChannelSwapped = "CHANNEL_SWAPPED";

    /// <summary>The file carries no channel at all, so the destination cannot be confirmed.</summary>
    public const string ChannelMissing = "CHANNEL_MISSING";

    /// <summary>A band of the accepted revision is absent from the file.</summary>
    public const string BandMissing = "BAND_MISSING";

    /// <summary>The file carries a band the accepted revision does not have.</summary>
    public const string BandExtra = "BAND_EXTRA";

    /// <summary>A band's shape (bell, shelf, all-pass order) changed.</summary>
    public const string BandTypeChanged = "BAND_TYPE_CHANGED";

    /// <summary>A band's frequency moved past the device's resolution.</summary>
    public const string FrequencyDivergent = "FREQUENCY_DIVERGENT";

    /// <summary>A band's gain moved past the device's resolution.</summary>
    public const string GainDivergent = "GAIN_DIVERGENT";

    /// <summary>A band's Q moved past the resolution, which is what a Q convention swapped at export shows as.</summary>
    public const string QDivergent = "Q_DIVERGENT";

    /// <summary>The preamp the format carries was lost or changed.</summary>
    public const string PreampDivergent = "PREAMP_DIVERGENT";

    /// <summary>The channel has an output gain and the file does not carry it: the format has no preamp slot, so the
    /// gain stayed on the sheet and never reached the file. Equivalence cannot be attested automatically.</summary>
    public const string PreampLost = "PREAMP_LOST";

    /// <summary>The all-pass the revision dials is absent from the file.</summary>
    public const string AllPassMissing = "ALL_PASS_MISSING";

    /// <summary>The channel's all-pass is not carried by the format's file: it is a manual field of the sheet, so the
    /// file alone cannot prove the all-pass landed.</summary>
    public const string AllPassOmitted = "ALL_PASS_OMITTED";

    /// <summary>An active slot of the bank (a shelf or an all-pass the format refuses, or an all-pass slot) does not
    /// travel in the file: it is a manual field of the sheet.</summary>
    public const string FilterOmitted = "FILTER_OMITTED";

    /// <summary>The cascade's magnitude moved past the tolerance the device's resolution allows.</summary>
    public const string ResponseDivergent = "RESPONSE_DIVERGENT";
}

/// <summary>One divergence of a round-trip conference (T25.2), with the stable code that names its kind.</summary>
/// <param name="Code">One of <see cref="DspDivergenceCodes"/>.</param>
/// <param name="Message">The divergence in Portuguese, naming the channel and the values when they help.</param>
/// <param name="ChannelId">The channel the divergence belongs to; null when the conference is of a single channel and the
/// message names it. The export record tags each divergence with its channel when it aggregates them.</param>
public sealed record DspRoundTripDivergence(string Code, string Message, string? ChannelId = null);

/// <summary>
/// The result of a round-trip conference (T25.2): the verdict, every divergence when it blocked, and the note that
/// says what the reading proves. An equivalent verdict carries no divergence.
/// </summary>
/// <param name="Verdict">The verdict.</param>
/// <param name="Divergences">Every divergence found, in the order they were found; empty when equivalent.</param>
/// <param name="Note">What the reading proves, in Portuguese: the file's content on equivalence, the control
/// measurement's role, or the unsupported-format declaration.</param>
public sealed record DspRoundTripResult(
    DspRoundTripVerdict Verdict,
    IReadOnlyList<DspRoundTripDivergence> Divergences,
    string Note)
{
    /// <summary>An equivalent reading, with the note that keeps the file-versus-car distinction explicit.</summary>
    public static DspRoundTripResult Equivalent() => new(
        DspRoundTripVerdict.Equivalent,
        Array.Empty<DspRoundTripDivergence>(),
        "A leitura comprova o conteúdo do arquivo: canal, banco e resposta dentro da resolução do dispositivo. " +
        "A medição de controle (T18) é a que verifica o resultado no carro.");

    /// <summary>A blocked reading, with every divergence listed.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="divergences"/> is null.</exception>
    public static DspRoundTripResult Divergent(IReadOnlyList<DspRoundTripDivergence> divergences)
    {
        ArgumentNullException.ThrowIfNull(divergences);
        return new DspRoundTripResult(
            DspRoundTripVerdict.Divergent,
            divergences,
            "A equivalência não pode ser atestada: corrija cada divergência listada antes de considerar o arquivo " +
            "aplicado.");
    }

    /// <summary>The explicit declaration of a format without a reader.</summary>
    public static DspRoundTripResult Unsupported() => new(
        DspRoundTripVerdict.Unsupported,
        Array.Empty<DspRoundTripDivergence>(),
        "Leitura não suportada para este formato: não existe leitor compatível, então nenhuma equivalência é " +
        "atestada. Confira os campos manuais no software do DSP e use a medição de controle (T18) no carro.");
}

/// <summary>
/// One field the exported file does not carry (T25.1): what it is, why the format omits it, and what the operator must
/// dial by hand in the DSP's own software. The sheet carries the value; the file does not.
/// </summary>
/// <param name="Field">Stable English key of the field, e.g. <c>allPass</c>, <c>preamp</c>, <c>delay</c>.</param>
/// <param name="Reason">Why the format omits it, in Portuguese.</param>
/// <param name="Guidance">What to dial by hand, in Portuguese, naming the channel and the value when they help.</param>
public sealed record DspOmittedField(string Field, string Reason, string Guidance);

/// <summary>
/// One PEQ slot of the export sheet (T25.1): the slot's position on the device, its shape, corner and shape numbers
/// in the convention the device dials, and whether it is bypassed or locked.
/// </summary>
/// <param name="Slot">The device's slot number, from 1.</param>
/// <param name="Type">The band shape.</param>
/// <param name="FrequencyHz">The band's frequency, in Hz.</param>
/// <param name="GainDb">The band's gain, in dB.</param>
/// <param name="Q">The band's Q, in <paramref name="Convention"/>.</param>
/// <param name="Convention">The Q convention the number is dialled in.</param>
/// <param name="Bypassed">The slot is bypassed, so it contributes nothing.</param>
/// <param name="Locked">The slot was locked by the operator, so the tuner kept it as it is.</param>
/// <param name="InFile">True when the slot travels in the exported file; false when it is bypassed or dropped.</param>
public sealed record DspExportSlot(
    int Slot,
    PeqBandType Type,
    double FrequencyHz,
    double GainDb,
    double Q,
    PeqQConvention Convention,
    bool Bypassed,
    bool Locked,
    bool InFile)
{
    /// <summary>True when the slot does not change the response: bypassed, or a band that contributes nothing.</summary>
    public bool IsTransparent =>
        Bypassed || Q <= 0 || FrequencyHz <= 0 || (GainDb == 0 && !Type.IsAllPass());
}

/// <summary>
/// One channel's line of the synchronized sheet (T25.1): the destination the file belongs to and the fields of the
/// accepted revision as the device's grid states them, built from the same revision the file was written from and
/// never recalculated.
/// </summary>
/// <param name="ChannelId">The channel's id in the project.</param>
/// <param name="ChannelName">Its display name, the label the operator reads on the DSP.</param>
/// <param name="DspOutput">The DSP output the channel feeds.</param>
/// <param name="DelayMs">The output delay, in ms, on the device's grid.</param>
/// <param name="DelayCm">The same delay as a distance, in cm.</param>
/// <param name="Invert">The polarity is at 180°.</param>
/// <param name="GainDb">The output gain, in dB, on the device's grid.</param>
/// <param name="HighPass">The active high-pass; null when there is none.</param>
/// <param name="LowPass">The active low-pass; null when there is none.</param>
/// <param name="RotationDegrees">The phase rotation; null when off.</param>
/// <param name="AllPass">The active all-pass; null when off.</param>
/// <param name="AllPassInFile">True when the channel's all-pass was written into the file as a band; false when the
/// format does not realize that order and the operator must dial it by hand.</param>
/// <param name="PreampDb">The preamp the file carries for this channel, in dB; 0 when the format carries none.</param>
/// <param name="QConvention">The Q convention the sheet's numbers are dialled in: the profile's own.</param>
/// <param name="Slots">The PEQ slots in device order, with their state.</param>
public sealed record DspExportSheetRow(
    string ChannelId,
    string ChannelName,
    int DspOutput,
    double DelayMs,
    double DelayCm,
    bool Invert,
    double GainDb,
    FilterSetting? HighPass,
    FilterSetting? LowPass,
    double? RotationDegrees,
    AllPassSetting? AllPass,
    bool AllPassInFile,
    double PreampDb,
    PeqQConvention QConvention,
    IReadOnlyList<DspExportSlot> Slots);

/// <summary>
/// The synchronized sheet of an export (T25.1): one line per channel of the accepted revision, in channel-id order,
/// carrying the identity of the revision the files were written from. The sheet and the files are generated
/// together, from the same revision, and never recalculated apart.
/// </summary>
/// <param name="ConfigVersionId">The configuration version the revision describes.</param>
/// <param name="RevisionId">The revision's id, e.g. "rev-a" or "rev-b1".</param>
/// <param name="Fingerprint">The fingerprint of the settings the revision dials.</param>
/// <param name="Slot">The memory the DSP plays the revision from.</param>
/// <param name="FormatId">The format id of the files the sheet travels with.</param>
/// <param name="ProfileRevision">A stable string naming the profile the sheet was validated against, e.g.
/// <c>preset:steg-ss-dsp12</c>.</param>
/// <param name="Rows">One line per channel, ordered by channel id.</param>
public sealed record DspExportSheet(
    string ConfigVersionId,
    string RevisionId,
    string Fingerprint,
    RefinementMemorySlot Slot,
    string FormatId,
    string ProfileRevision,
    IReadOnlyList<DspExportSheetRow> Rows);

/// <summary>
/// One channel's exported file (T25.1): the content, its suggested name and SHA-256, and every field the operator must
/// dial by hand because the file does not carry it.
/// </summary>
/// <param name="ChannelId">The channel the file belongs to.</param>
/// <param name="SuggestedFileName">The suggested file name, with the extension.</param>
/// <param name="Content">The file's text.</param>
/// <param name="ContentSha256">The SHA-256 of <paramref name="Content"/>, lowercase hexadecimal.</param>
/// <param name="OmittedOrManualFields">Every field the file does not carry, with the reason and the guidance.</param>
public sealed record DspChannelFile(
    string ChannelId,
    string SuggestedFileName,
    string Content,
    string ContentSha256,
    IReadOnlyList<DspOmittedField> OmittedOrManualFields);

/// <summary>
/// The export of one accepted revision (T25.1): the files, one per channel, the synchronized sheet and the identity
/// of the revision they were written from. A format carries one channel's chain, so a multi-channel revision becomes
/// one file per channel, each with its own hash.
/// </summary>
/// <param name="ConfigVersionId">The configuration version the revision describes.</param>
/// <param name="RevisionId">The revision's id.</param>
/// <param name="Fingerprint">The fingerprint of the settings the revision dials.</param>
/// <param name="Slot">The memory the DSP plays the revision from.</param>
/// <param name="FormatId">The format id, e.g. <c>equalizer-apo</c>.</param>
/// <param name="FormatName">The format's display name.</param>
/// <param name="Extension">The file's extension, without the dot.</param>
/// <param name="Files">One file per channel, in channel-id order.</param>
/// <param name="Sheet">The synchronized sheet.</param>
public sealed record DspExportPackage(
    string ConfigVersionId,
    string RevisionId,
    string Fingerprint,
    RefinementMemorySlot Slot,
    string FormatId,
    string FormatName,
    string Extension,
    IReadOnlyList<DspChannelFile> Files,
    DspExportSheet Sheet);

/// <summary>
/// The export pipeline (T25.1): turns an accepted configuration version — or the revision a refinement session
/// accepted — into the files, the synchronized sheet and the list of omitted or manual fields, validating every
/// parameter against the profile's grid before anything is written.
/// </summary>
/// <remarks>
/// The files and the sheet come from the SAME revision and are never recalculated apart, which is the roadmap's rule
/// that the sheet and the file of T25 use the same EQ and alignment revision the operator accepted. The PEQ numbers
/// are restated in the profile's own Q convention, so what the operator dials is what the device realizes; the
/// round-trip conference converts them back to RBJ before comparing.
/// </remarks>
public static class DspExporter
{
    /// <summary>
    /// Exports <paramref name="version"/> as <paramref name="format"/>, one file per channel. Every channel must belong
    /// to the car, every parameter must sit on the profile's grid and every bank must be declared; a violation is
    /// refused with a stable code and the reason in Portuguese.
    /// </summary>
    /// <param name="version">The accepted configuration version.</param>
    /// <param name="profile">The active device profile.</param>
    /// <param name="car">The car, whose channels name the destination outputs and labels.</param>
    /// <param name="format">The format to write.</param>
    /// <param name="revision">The revision the export is bound to; null reads the version's own base revision.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="DspExportRefusal">The export cannot be made; the code says why.</exception>
    public static DspExportPackage Export(
        ConfigVersion version,
        DeviceProfile profile,
        CarSetup car,
        IEqProfileFormat format,
        RefinementRevision? revision = null)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(car);
        ArgumentNullException.ThrowIfNull(format);

        if (!format.CanExport)
        {
            throw new DspExportRefusal(
                DspExportCodes.FormatNotExportableCode,
                $"O formato '{format.Name}' não exporta arquivos; escolha um formato de exportação.");
        }

        RefinementRevision bound = BoundRevision(version, revision);
        ProductEqCapabilities capabilities = ProductEqCapabilities.FromProfile(profile);
        int capacity = BandCapacity(format);

        var rows = new List<DspExportSheetRow>(version.Channels.Count);
        var files = new List<DspChannelFile>(version.Channels.Count);
        foreach (ChannelConfig channel in Ordered(version.Channels))
        {
            ChannelSetup setup = SetupOf(car, channel.ChannelId);
            ValidateChannel(channel, profile, setup.ChannelId);
            DeclaredPeqBank bank = BankOf(channel);
            ValidateBank(channel, bank, capabilities);

            IReadOnlyList<PeqBand> bands = BandsInFile(channel, bank, format, profile);
            bool allPassInFile = channel.AllPass is { } channelAllPass &&
                                 format.SupportsAllPass(channelAllPass.Order == 1
                                     ? PeqBandType.AllPassFirstOrder
                                     : PeqBandType.AllPassSecondOrder);
            if (bands.Count > capacity)
            {
                throw new DspExportRefusal(
                    DspExportCodes.BankTooLargeCode,
                    $"O canal '{channel.ChannelId}' tem {bands.Count} bandas a exportar, e o formato " +
                    $"{format.Name} aceita {capacity}.");
            }

            double preampDb = format.CarriesPreamp ? channel.GainDb : 0.0;
            string content = Write(format, new EqualizationCurve(bands, preampDb), channel.ChannelId);
            files.Add(new DspChannelFile(
                channel.ChannelId,
                SuggestedFileName(version, channel.ChannelId, format),
                content,
                Sha256(content),
                OmittedFields(format, channel, bank, bands, profile)));

            rows.Add(Row(profile, car, channel, setup, bank, preampDb, allPassInFile, format));
        }

        return new DspExportPackage(
            version.Id,
            bound.RevisionId,
            bound.Fingerprint,
            bound.Slot,
            FormatId(format),
            format.Name,
            format.Extension,
            Array.AsReadOnly(files.ToArray()),
            new DspExportSheet(
                version.Id,
                bound.RevisionId,
                bound.Fingerprint,
                bound.Slot,
                FormatId(format),
                "preset:" + profile.PresetId,
                Array.AsReadOnly(rows.ToArray())));
    }

    /// <summary>
    /// The format with <paramref name="formatId"/>, or the refusal that names the id. The miniDSP entries are labelled
    /// with their rate, so each device rate has its own id.
    /// </summary>
    /// <exception cref="DspExportRefusal">No format carries the id.</exception>
    public static IEqProfileFormat Format(string formatId)
    {
        foreach (IEqProfileFormat format in EqProfileFormats.All)
        {
            if (string.Equals(FormatId(format), formatId, StringComparison.Ordinal))
            {
                return format;
            }
        }

        throw new DspExportRefusal(
            DspExportCodes.UnknownFormatCode,
            $"O formato '{formatId}' não existe. Use GET /api/export/formats para listar os formatos disponíveis.");
    }

    /// <summary>The stable id of <paramref name="format"/>: the class name without the "Format" suffix, in kebab-case,
    /// plus the device rate for the entries that carry one (miniDSP's coefficients are rate-specific).</summary>
    public static string FormatId(IEqProfileFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);

        string name = format.GetType().Name;
        string stem = name.EndsWith("Format", StringComparison.Ordinal)
            ? name[..^"Format".Length]
            : name;
        var builder = new StringBuilder(stem.Length + 8);
        foreach (char character in stem)
        {
            if (char.IsUpper(character))
            {
                if (builder.Length > 0)
                {
                    builder.Append('-');
                }

                builder.Append(char.ToLowerInvariant(character));
            }
            else
            {
                builder.Append(character);
            }
        }

        return format switch
        {
            MiniDspFormat mini => string.Create(
                CultureInfo.InvariantCulture, $"{builder}-{mini.RateHz:0}"),
            _ => builder.ToString()
        };
    }

    /// <summary>
    /// The fields <paramref name="format"/> does not carry for this channel (T25.1): each with the reason in
    /// Portuguese and the guidance to dial it by hand in the DSP's own software. A field the channel does not use is
    /// not listed: only what the operator would otherwise lose.
    /// </summary>
    /// <param name="format">The format written.</param>
    /// <param name="channel">The channel's settings.</param>
    /// <param name="bank">The channel's declared bank.</param>
    /// <param name="bands">The bands the file actually carries, so a shelf or all-pass the format dropped is reported.</param>
    /// <param name="profile">The active profile, for the distance of the delay.</param>
    public static IReadOnlyList<DspOmittedField> OmittedFields(
        IEqProfileFormat format,
        ChannelConfig channel,
        DeclaredPeqBank bank,
        IReadOnlyList<PeqBand> bands,
        DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(bands);
        ArgumentNullException.ThrowIfNull(profile);

        var omitted = new List<DspOmittedField>();

        if (!format.CarriesPreamp && channel.GainDb != 0.0)
        {
            omitted.Add(new DspOmittedField(
                "preamp",
                $"O formato {format.Name} não carrega preamp: o ganho de saída fica no canal do DSP, não no arquivo.",
                $"Digite o ganho de saída de {PtBr.Number(channel.GainDb, 2)} dB no canal '{channel.ChannelId}' do " +
                "software do DSP."));
        }

        if (channel.DelayMs != 0.0)
        {
            int ticks = profile.Grid.ToDelayTicks(channel.DelayMs);
            omitted.Add(new DspOmittedField(
                "delay",
                "O arquivo de EQ carrega o banco de PEQ e o preamp: o delay é um ajuste do canal, não do arquivo.",
                $"Digite o delay de {PtBr.Number(profile.Grid.DelayMs(ticks), 2)} ms " +
                $"({PtBr.Number(profile.Grid.DelayCm(ticks), 2)} cm) no canal '{channel.ChannelId}' do software do DSP."));
        }

        if (channel.Invert)
        {
            omitted.Add(new DspOmittedField(
                "polarity",
                "O arquivo de EQ não carrega polaridade: a inversão é um ajuste do canal.",
                $"Inverta a polaridade (180°) do canal '{channel.ChannelId}' no software do DSP."));
        }

        if (channel.HighPass is { } highPass)
        {
            omitted.Add(new DspOmittedField(
                "highPass",
                "O arquivo de EQ não carrega crossover: o high-pass é um ajuste do canal.",
                $"Digite o high-pass {FilterFamilies.Display(highPass.Family)} de " +
                $"{PtBr.Number(highPass.SlopeDbPerOctave, 0)} dB/oct em {PtBr.Number(highPass.FrequencyHz, 0)} Hz no " +
                $"canal '{channel.ChannelId}' do software do DSP."));
        }

        if (channel.LowPass is { } lowPass)
        {
            omitted.Add(new DspOmittedField(
                "lowPass",
                "O arquivo de EQ não carrega crossover: o low-pass é um ajuste do canal.",
                $"Digite o low-pass {FilterFamilies.Display(lowPass.Family)} de " +
                $"{PtBr.Number(lowPass.SlopeDbPerOctave, 0)} dB/oct em {PtBr.Number(lowPass.FrequencyHz, 0)} Hz no " +
                $"canal '{channel.ChannelId}' do software do DSP."));
        }

        if (channel.RotationDegrees is { } rotation && rotation != 0.0)
        {
            omitted.Add(new DspOmittedField(
                "phaseRotation",
                "O arquivo de EQ não carrega rotação de fase: é um ajuste do canal.",
                $"Digite a rotação de fase de {PtBr.Number(rotation, 0)} graus no canal '{channel.ChannelId}' do " +
                "software do DSP."));
        }

        // The channel's own all-pass: written as a band when the format realizes that order, and otherwise a manual
        // field. The file's band list is the authority on which happened.
        if (channel.AllPass is { } allPass)
        {
            PeqBandType type = allPass.Order == 1 ? PeqBandType.AllPassFirstOrder : PeqBandType.AllPassSecondOrder;
            bool written = bands.Any(band => band.Type == type &&
                                             Math.Abs(band.FrequencyHz - allPass.FrequencyHz) <= 1e-9);
            if (!written)
            {
                omitted.Add(new DspOmittedField(
                    "allPass",
                    $"O formato {format.Name} não realiza all-pass de {PtBr.Number(allPass.Order, 0)}ª ordem: o " +
                    "all-pass do canal foi omitido do arquivo.",
                    $"Digite o all-pass de {PtBr.Number(allPass.Order, 0)}ª ordem em " +
                    $"{PtBr.Number(allPass.FrequencyHz, 0)} Hz" +
                    (allPass.Order == 2 ? $" com Q {PtBr.Number(allPass.Q, 2)}" : string.Empty) +
                    $" no canal '{channel.ChannelId}' do software do DSP."));
            }
        }

        // Shelves and all-pass bands the format refuses: dropped from the file, reported, never written as another
        // filter — the interface's own rule. An all-pass SLOT is always manual: the control that travels is the
        // channel's own, and a slot the bank holds is dialled on the device, not in the file.
        foreach (DeclaredPeqSlot slot in bank.Slots)
        {
            if (slot.IsTransparent)
            {
                continue;
            }

            bool dropped = slot.Type.IsAllPass() ||
                (slot.Type.IsShelving() && !format.SupportsShelvingFilters);
            if (!dropped)
            {
                continue;
            }

            string shape = slot.Type switch
            {
                PeqBandType.LowShelf => "low shelf",
                PeqBandType.HighShelf => "high shelf",
                PeqBandType.AllPassFirstOrder => "all-pass de 1ª ordem",
                PeqBandType.AllPassSecondOrder => "all-pass de 2ª ordem",
                _ => slot.Type.ToString()
            };
            omitted.Add(new DspOmittedField(
                string.Create(CultureInfo.InvariantCulture, $"slot{slot.Slot}"),
                $"O formato {format.Name} não realiza {shape}: a banda do slot {slot.Slot} foi omitida do arquivo.",
                $"Digite a banda {shape} do slot {slot.Slot} em {PtBr.Number(slot.FrequencyHz, 1)} Hz" +
                (slot.Type.IsAllPass() ? string.Empty : $", ganho {PtBr.Number(slot.GainDb, 2)} dB") +
                $", Q {PtBr.Number(slot.Q, 3)}, no canal '{channel.ChannelId}' do software do DSP."));
        }

        return Array.AsReadOnly(omitted.ToArray());
    }

    /// <summary>The SHA-256 of <paramref name="text"/>, lowercase hexadecimal.</summary>
    public static string Sha256(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    /// <summary>
    /// The bands <paramref name="format"/> writes for <paramref name="channel"/> (T25.1): the bank's active slots in
    /// the profile's Q convention, plus the channel's own all-pass when the format realizes that order. Bypassed slots
    /// contribute nothing and are not written; a shelf or all-pass the format refuses is not written either, and
    /// <see cref="OmittedFields"/> reports it.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<PeqBand> BandsInFile(
        ChannelConfig channel, DeclaredPeqBank bank, IEqProfileFormat format, DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(profile);

        var bands = new List<PeqBand>(bank.Slots.Count + 1);
        foreach (DeclaredPeqSlot slot in bank.Slots)
        {
            if (slot.IsTransparent || slot.Type.IsAllPass())
            {
                continue;
            }

            if (slot.Type.IsShelving() && !format.SupportsShelvingFilters)
            {
                continue;
            }

            bands.Add(PeqQConventions.ToConvention(slot.ToBand(), profile.QConvention));
        }

        // The channel's own all-pass is the one that travels as a band, when the format realizes that order.
        if (channel.AllPass is { } allPass &&
            format.SupportsAllPass(allPass.Order == 1
                ? PeqBandType.AllPassFirstOrder
                : PeqBandType.AllPassSecondOrder))
        {
            bands.Add(new PeqBand(
                allPass.FrequencyHz,
                allPass.Order == 1 ? 1.0 : allPass.Q,
                0.0,
                allPass.Order == 1 ? PeqBandType.AllPassFirstOrder : PeqBandType.AllPassSecondOrder));
        }

        return Array.AsReadOnly(bands.ToArray());
    }

    // The revision the export is bound to: the one the caller named, or the version's own base.
    private static RefinementRevision BoundRevision(ConfigVersion version, RefinementRevision? revision)
    {
        if (revision is null)
        {
            return RefinementRevision.Base(version);
        }

        if (!string.Equals(revision.ConfigVersionId, version.Id, StringComparison.Ordinal))
        {
            throw new DspExportRefusal(
                DspExportCodes.NoRevisionCode,
                $"A revisão '{revision.RevisionId}' descreve a versão '{revision.ConfigVersionId}', não a versão " +
                $"'{version.Id}' que está sendo exportada.");
        }

        return revision;
    }

    private static ChannelSetup SetupOf(CarSetup car, string channelId)
    {
        foreach (ChannelSetup setup in car.Channels)
        {
            if (string.Equals(setup.ChannelId, channelId, StringComparison.Ordinal))
            {
                return setup;
            }
        }

        throw new DspExportRefusal(
            DspExportCodes.UnknownChannelCode,
            $"O canal '{channelId}' não é um canal do carro: o destino da exportação é desconhecido.");
    }

    private static DeclaredPeqBank BankOf(ChannelConfig channel)
    {
        if (channel.PeqBank is not { State: PeqDeclarationState.Known } bank)
        {
            throw new DspExportRefusal(
                DspExportCodes.UnknownBankCode,
                $"O banco de PEQ do canal '{channel.ChannelId}' não foi declarado: o arquivo carregaria um EQ que " +
                "ninguém declarou. Declare o banco antes de exportar.");
        }

        return bank;
    }

    // The channel's own parameters against the profile's grid, before a byte is written.
    private static void ValidateChannel(ChannelConfig channel, DeviceProfile profile, string channelId)
    {
        DeviceGrid grid = profile.Grid;
        GridResult<int> delay = grid.CheckDelayTicks(grid.ToDelayTicks(channel.DelayMs), channelId);
        if (!delay.IsAccepted)
        {
            throw new DspExportRefusal(DspExportCodes.OffGridCode, delay.Message!);
        }

        GridResult<double> gain = grid.CheckGainDb(channel.GainDb, channelId);
        if (!gain.IsAccepted)
        {
            throw new DspExportRefusal(DspExportCodes.OffGridCode, gain.Message!);
        }

        foreach (FilterSetting? filter in new[] { channel.HighPass, channel.LowPass })
        {
            if (filter is null)
            {
                continue;
            }

            GridResult<FilterSetting> checkedFilter = grid.CheckFilter(filter);
            if (!checkedFilter.IsAccepted)
            {
                throw new DspExportRefusal(DspExportCodes.OffGridCode, checkedFilter.Message!);
            }
        }
    }

    // The bank's slots against what the processor realizes: its slot count, its shapes, its band gain range and its
    // Nyquist.
    private static void ValidateBank(ChannelConfig channel, DeclaredPeqBank bank, ProductEqCapabilities capabilities)
    {
        string channelId = channel.ChannelId;
        foreach (DeclaredPeqSlot slot in bank.Slots)
        {
            if (slot.Slot < 1 || slot.Slot > capabilities.SlotCount)
            {
                throw new DspExportRefusal(
                    DspExportCodes.OffGridCode,
                    $"O slot {slot.Slot} do canal '{channelId}' está fora dos {capabilities.SlotCount} slots do perfil.");
            }

            // An all-pass slot is dialled as the channel's own all-pass control, not as a PEQ band the slots realize;
            // the other shapes must be ones the processor's EQ realizes.
            if (!slot.Type.IsAllPass() && !capabilities.Accepts(slot.Type))
            {
                throw new DspExportRefusal(
                    DspExportCodes.OffGridCode,
                    $"O perfil deste processador não realiza bandas do tipo {slot.Type} no canal '{channelId}'.");
            }

            if (!double.IsFinite(slot.FrequencyHz) || !(slot.FrequencyHz > 0.0) ||
                slot.FrequencyHz >= capabilities.NyquistHz)
            {
                throw new DspExportRefusal(
                    DspExportCodes.OffGridCode,
                    $"A frequência de {PtBr.Number(slot.FrequencyHz, 1)} Hz do slot {slot.Slot} do canal '{channelId}' " +
                    $"precisa ficar acima de 0 Hz e abaixo de {PtBr.Number(capabilities.NyquistHz, 0)} Hz.");
            }

            if (!double.IsFinite(slot.GainDb) ||
                slot.GainDb < capabilities.BandGainMinDb - 1e-9 ||
                slot.GainDb > capabilities.BandGainMaxDb + 1e-9)
            {
                throw new DspExportRefusal(
                    DspExportCodes.OffGridCode,
                    $"O ganho de {PtBr.Number(slot.GainDb, 2)} dB do slot {slot.Slot} do canal '{channelId}' precisa " +
                    $"ficar entre {PtBr.Number(capabilities.BandGainMinDb, 1)} dB e " +
                    $"{PtBr.Number(capabilities.BandGainMaxDb, 1)} dB.");
            }

            if (!double.IsFinite(slot.Q) || !(slot.Q > 0.0))
            {
                throw new DspExportRefusal(
                    DspExportCodes.OffGridCode,
                    $"O Q de {PtBr.Number(slot.Q, 3)} do slot {slot.Slot} do canal '{channelId}' precisa ser um número " +
                    "finito maior que zero.");
            }
        }
    }

    // The bands one file takes. The graph format is a magnitude curve sampled on a fixed grid; the others hold the
    // curve's own band list.
    private static int BandCapacity(IEqProfileFormat format) => format switch
    {
        AudiotecFischerFormat => AudiotecFischerFormat.SlotCount,
        _ => EqualizationCurve.MaxBandCount
    };

    private static string Write(IEqProfileFormat format, EqualizationCurve curve, string channelId)
    {
        try
        {
            return format.Export(curve);
        }
        catch (ArgumentException exception)
        {
            throw new DspExportRefusal(
                DspExportCodes.BankTooLargeCode,
                $"O canal '{channelId}' não pôde ser escrito no formato {format.Name}: {exception.Message}");
        }
    }

    private static DspExportSheetRow Row(
        DeviceProfile profile,
        CarSetup car,
        ChannelConfig channel,
        ChannelSetup setup,
        DeclaredPeqBank bank,
        double preampDb,
        bool allPassInFile,
        IEqProfileFormat format)
    {
        DeviceGrid grid = profile.Grid;
        int ticks = grid.ToDelayTicks(channel.DelayMs);

        var slots = new List<DspExportSlot>(bank.Slots.Count);
        foreach (DeclaredPeqSlot slot in bank.Slots)
        {
            bool inFile = SlotInFile(slot, format);
            slots.Add(new DspExportSlot(
                slot.Slot,
                slot.Type,
                slot.FrequencyHz,
                slot.GainDb,
                slot.Q,
                slot.Convention,
                slot.Bypassed,
                Locked: false,
                InFile: inFile));
        }

        return new DspExportSheetRow(
            channel.ChannelId,
            setup.DisplayName,
            setup.DspOutput,
            grid.DelayMs(ticks),
            grid.DelayCm(ticks),
            channel.Invert,
            channel.GainDb,
            channel.HighPass,
            channel.LowPass,
            channel.RotationDegrees,
            channel.AllPass,
            allPassInFile,
            preampDb,
            profile.QConvention,
            Array.AsReadOnly(slots.ToArray()));
    }

    // True when a slot of the bank travels in the file: active, of a shape the format realizes, and not an all-pass
    // slot — the all-pass that travels is the channel's own control, dialled on the channel.
    private static bool SlotInFile(DeclaredPeqSlot slot, IEqProfileFormat format) =>
        !slot.IsTransparent &&
        !slot.Type.IsAllPass() &&
        !(slot.Type.IsShelving() && !format.SupportsShelvingFilters);

    private static ChannelConfig[] Ordered(IReadOnlyList<ChannelConfig> channels)
    {
        var ordered = new ChannelConfig[channels.Count];
        for (int i = 0; i < channels.Count; i++)
        {
            ordered[i] = channels[i] ??
                throw new ArgumentException("Uma configuração de canal não pode ser nula.", nameof(channels));
        }

        Array.Sort(ordered, static (left, right) =>
            string.CompareOrdinal(left.ChannelId, right.ChannelId));
        return ordered;
    }

    private static string SuggestedFileName(ConfigVersion version, string channelId, IEqProfileFormat format) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{version.Id}-{channelId}-{FormatId(format)}.{format.Extension}");
}
