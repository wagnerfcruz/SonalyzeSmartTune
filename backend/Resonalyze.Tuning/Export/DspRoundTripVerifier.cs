using Resonalyze.Dsp;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tuning.Export;

/// <summary>
/// What a round-trip read found in the file (T25.2): the preamp it carries, and the bands it holds, restated in the
/// RBJ convention the simulator computes in.
/// </summary>
/// <param name="PreampDb">The preamp the file carries, in dB; 0 when it carries none.</param>
/// <param name="CarriesPreamp">True when the format has a preamp slot.</param>
/// <param name="Bands">The bands read back, in the RBJ convention, in file order.</param>
public sealed record DspRoundTripRead(
    double PreampDb,
    bool CarriesPreamp,
    IReadOnlyList<PeqBand> Bands);

/// <summary>
/// The round-trip conference (T25.2): reads an exported or device-saved file back and compares it with the revision it
/// was exported from, in three dimensions — the destination channel, the parameter bank inside the device's
/// resolution, and the cascade's magnitude — and attests equivalence only when all three hold.
/// </summary>
/// <remarks>
/// The reading proves the CONTENT of the file. It never proves the result in the car: that is the control measurement
/// of T18, and every equivalent verdict says so. A format without a reader is declared unsupported and nothing is
/// attested; a file whose channel, preamp, all-pass, shelf, band or Q was lost or changed is divergent, with every
/// difference listed.
/// <para>No format in <see cref="EqProfileFormats"/> writes the destination channel into the file's text: the channel
/// is the one the operator assigned to the file when it was exported, and the conference compares that assignment with
/// the channel the file is being conferred for. A file assigned to another channel is a swapped destination and blocks
/// equivalence.</para>
/// </remarks>
public static class DspRoundTripVerifier
{
    /// <summary>
    /// The frequency resolution a band's corner is compared at, in octaves: a tenth of a semitone, far below any
    /// device's own step, so a corner that moved by a rounding of the file's text is not a divergence.
    /// </summary>
    public const double FrequencyToleranceOctaves = 1.0 / 120.0;

    /// <summary>The gain resolution a band's gain is compared at, in dB: a hundredth, below every device's step.</summary>
    public const double GainToleranceDb = 0.01;

    /// <summary>The Q resolution a band's Q is compared at, as a fraction of the Q itself.</summary>
    public const double QToleranceFraction = 0.01;

    /// <summary>The preamp resolution, in dB.</summary>
    public const double PreampToleranceDb = 0.05;

    /// <summary>
    /// The magnitude tolerance of the cascade, in dB, derived from the device's resolution: twice the band gain step,
    /// with a floor of 0.5 dB for the file's own rounding, so a bank that agrees inside the resolution cannot fail the
    /// response check and a bank that does not cannot pass it.
    /// </summary>
    /// <param name="capabilities">What the processor accepts.</param>
    /// <exception cref="ArgumentNullException"><paramref name="capabilities"/> is null.</exception>
    public static double ResponseToleranceDb(ProductEqCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        return Math.Max(0.5, capabilities.BandGainStepDb * 2.0);
    }

    /// <summary>
    /// Reads <paramref name="content"/> back as <paramref name="format"/> and confers it against
    /// <paramref name="exported"/>. A format without a reader answers <see cref="DspRoundTripVerdict.Unsupported"/>; a
    /// text the format does not recognise is refused with <see cref="DspExportCodes.ReadUnrecognizedCode"/>.
    /// </summary>
    /// <param name="exported">The export the file belongs to.</param>
    /// <param name="format">The format the file claims.</param>
    /// <param name="content">The file's text, as saved or as the device wrote it.</param>
    /// <param name="channelId">The channel the file is being conferred for: the destination the operator assigned.</param>
    /// <param name="profile">The active profile: its Q convention and its grid.</param>
    /// <param name="capabilities">What the processor accepts, for the resolution and the rate.</param>
    /// <param name="readDspOutput">The DSP output the operator says the file was loaded into; null when not stated. When
    /// it differs from the channel's own output, the destination was swapped.</param>
    /// <param name="readChannelId">The channel the operator says the file was loaded into; null when not stated. When it
    /// differs from the channel being conferred, the destination was swapped.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="DspExportRefusal">The text is not a file of the format, or the export has no such channel.</exception>
    public static DspRoundTripResult Verify(
        DspExportPackage exported,
        IEqProfileFormat format,
        string content,
        string channelId,
        DeviceProfile profile,
        ProductEqCapabilities capabilities,
        int? readDspOutput = null,
        string? readChannelId = null)
    {
        ArgumentNullException.ThrowIfNull(exported);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(capabilities);

        if (!format.CanImport)
        {
            return DspRoundTripResult.Unsupported();
        }

        DspExportSheetRow? row = exported.Sheet.Rows.FirstOrDefault(candidate =>
            string.Equals(candidate.ChannelId, channelId, StringComparison.Ordinal));
        if (row is null)
        {
            throw new DspExportRefusal(
                DspExportCodes.UnknownChannelCode,
                $"A exportação da versão '{exported.ConfigVersionId}' não tem o canal '{channelId}'.");
        }

        // A file whose text is another channel's — the operator loaded the midbass file into the tweeter's channel — is
        // a swapped destination, named by the channel the text belongs to.
        string? swappedWith = SwappedWith(exported, content, channelId);
        DspRoundTripRead read = Read(format, content, profile, capabilities);
        return Compare(row, read, capabilities, readDspOutput, readChannelId, swappedWith);
    }

    // The channel whose exported file's text is exactly this text, when it is not the channel being conferred: proof the
    // operator loaded another channel's file. The comparison is by SHA-256, so it holds both when the export carries
    // the texts and when a stored record carries only their hashes. Null when the text is this channel's own or
    // nobody's, or when two channels exported the same text (the destination cannot then be told apart by content).
    private static string? SwappedWith(DspExportPackage exported, string content, string channelId)
    {
        string readHash = DspExporter.Sha256(content);
        DspChannelFile? own = null;
        foreach (DspChannelFile file in exported.Files)
        {
            if (string.Equals(file.ChannelId, channelId, StringComparison.Ordinal))
            {
                own = file;
                break;
            }
        }

        if (own is null || string.Equals(own.ContentSha256, readHash, StringComparison.Ordinal))
        {
            return null;
        }

        foreach (DspChannelFile file in exported.Files)
        {
            if (string.Equals(file.ChannelId, channelId, StringComparison.Ordinal) ||
                !string.Equals(file.ContentSha256, readHash, StringComparison.Ordinal))
            {
                continue;
            }

            return file.ChannelId;
        }

        return null;
    }

    /// <summary>
    /// Reads <paramref name="content"/> as <paramref name="format"/> (T25.2): the preamp and the bands, restated in
    /// RBJ. A format without a reader is refused with <see cref="DspExportCodes.ReadUnsupportedCode"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="DspExportRefusal">The format has no reader, or the text is not a file of it.</exception>
    public static DspRoundTripRead Read(
        IEqProfileFormat format,
        string content,
        DeviceProfile profile,
        ProductEqCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(capabilities);

        if (!format.CanImport)
        {
            throw new DspExportRefusal(
                DspExportCodes.ReadUnsupportedCode,
                $"Leitura não suportada para o formato {format.Name}: não existe leitor compatível.");
        }

        if (!format.TryImport(content, capabilities.ProcessorSampleRateHz, out EqualizationCurve curve))
        {
            throw new DspExportRefusal(
                DspExportCodes.ReadUnrecognizedCode,
                $"O texto não é um arquivo reconhecível do formato {format.Name}.");
        }

        // The file's numbers are in the profile's convention; the simulator computes in RBJ, so they are converted back
        // here. A convention swapped at export shows up as a Q divergence, which is exactly what it is.
        var bands = new PeqBand[curve.Bands.Count];
        for (int i = 0; i < bands.Length; i++)
        {
            bands[i] = PeqQConventions.ToRbj(curve.Bands[i], profile.QConvention);
        }

        return new DspRoundTripRead(curve.PreampDb, format.CarriesPreamp, Array.AsReadOnly(bands));
    }

    /// <summary>
    /// Compares <paramref name="read"/> with the sheet row it was exported from (T25.2): the destination channel, the
    /// preamp, the bank inside the device's resolution, and the cascade's magnitude. Every difference is listed;
    /// equivalence is attested only when the list is empty.
    /// </summary>
    /// <param name="row">The sheet row of the channel the file is being conferred for.</param>
    /// <param name="read">The file read back.</param>
    /// <param name="capabilities">What the processor accepts, for the resolution and the rate.</param>
    /// <param name="readDspOutput">The DSP output the operator says the file was loaded into; null when not stated.</param>
    /// <param name="readChannelId">The channel the operator says the file was loaded into; null when not stated.</param>
    /// <param name="swappedWith">The channel whose exported file's text this is, when it is another channel's; null
    /// otherwise.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static DspRoundTripResult Compare(
        DspExportSheetRow row,
        DspRoundTripRead read,
        ProductEqCapabilities capabilities,
        int? readDspOutput = null,
        string? readChannelId = null,
        string? swappedWith = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(capabilities);

        var divergences = new List<DspRoundTripDivergence>();

        // 1. The destination channel. A row that names no destination output cannot attest where the settings landed; a
        //    stated destination that differs from the channel's own — another output, another channel, or a file whose
        //    text is another channel's — is a swapped destination, and equivalence is never attested.
        if (row.DspOutput < 1)
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.ChannelMissing,
                $"O canal '{row.ChannelId}' não tem saída de DSP declarada: o destino do arquivo é desconhecido."));
        }

        if (readDspOutput is { } output && output != row.DspOutput)
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.ChannelSwapped,
                $"O arquivo foi carregado na saída {output} do DSP, mas a exportação do canal '{row.ChannelId}' é para " +
                $"a saída {row.DspOutput}: o destino foi trocado."));
        }

        if (!string.IsNullOrWhiteSpace(readChannelId) &&
            !string.Equals(readChannelId.Trim(), row.ChannelId, StringComparison.Ordinal))
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.ChannelSwapped,
                $"O arquivo foi carregado no canal '{readChannelId.Trim()}', mas a exportação é do canal " +
                $"'{row.ChannelId}': o destino foi trocado."));
        }

        if (swappedWith is not null)
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.ChannelSwapped,
                $"O arquivo lido é o exportado para o canal '{swappedWith}', não o do canal '{row.ChannelId}': o " +
                "destino foi trocado."));
        }

        // 2. The preamp. A format that carries one and lost it is a divergence. A format that carries none while the
        //    channel has an output gain is a LOST preamp: the sheet lists it as a manual field, but the file alone can
        //    never prove the gain landed, so equivalence is not attested automatically.
        if (read.CarriesPreamp && Math.Abs(read.PreampDb - row.PreampDb) > PreampToleranceDb)
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.PreampDivergent,
                $"O preamp do canal '{row.ChannelId}' é {PtBr.Number(row.PreampDb, 2)} dB na exportação e " +
                $"{PtBr.Number(read.PreampDb, 2)} dB no arquivo."));
        }
        else if (!read.CarriesPreamp && Math.Abs(row.GainDb) > PreampToleranceDb)
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.PreampLost,
                $"O canal '{row.ChannelId}' tem ganho de saída de {PtBr.Number(row.GainDb, 2)} dB e o formato não " +
                "carrega preamp: o ganho ficou só na folha, como campo manual, e o arquivo sozinho não comprova que " +
                "ele foi aplicado."));
        }

        // 2b. The all-pass and the slots the file does not carry. The sheet lists them as manual fields, but a file
        //     that omits what the revision dials cannot attest equivalence by itself: the reading proves only what the
        //     file carries.
        if (row.AllPass is not null && !row.AllPassInFile)
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.AllPassOmitted,
                $"O all-pass do canal '{row.ChannelId}' não viaja no arquivo: é um campo manual da folha, e o arquivo " +
                "sozinho não comprova que ele foi aplicado."));
        }

        foreach (DspExportSlot slot in row.Slots)
        {
            if (slot.IsTransparent || slot.InFile)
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
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.FilterOmitted,
                $"A banda {shape} do slot {slot.Slot} do canal '{row.ChannelId}' não viaja no arquivo: é um campo " +
                "manual da folha, e o arquivo sozinho não comprova que ela foi aplicada."));
        }

        // 2c. Active channel-level controls (delay, polarity, crossovers, phase rotation) do not travel in PEQ files:
        //     the file alone cannot attest full channel equivalence while protection or polarity settings are absent.
        if (Math.Abs(row.DelayMs) > 1e-4)
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.ChannelControlOmitted,
                $"O delay de {PtBr.Number(row.DelayMs, 2)} ms do canal '{row.ChannelId}' não viaja no arquivo de EQ: " +
                "é um campo manual da folha, e o arquivo sozinho não comprova que ele foi aplicado."));
        }

        if (row.Invert)
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.ChannelControlOmitted,
                $"A inversão de polaridade (180°) do canal '{row.ChannelId}' não viaja no arquivo de EQ: é um campo " +
                "manual da folha, e o arquivo sozinho não comprova que ela foi aplicada."));
        }

        if (row.HighPass is not null)
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.ChannelControlOmitted,
                $"O high-pass de proteção do canal '{row.ChannelId}' não viaja no arquivo de EQ: é um campo manual " +
                "da folha, e o arquivo sozinho não comprova que ele foi aplicado."));
        }

        if (row.LowPass is not null)
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.ChannelControlOmitted,
                $"O low-pass do canal '{row.ChannelId}' não viaja no arquivo de EQ: é um campo manual da folha, e o " +
                "arquivo sozinho não comprova que ele foi aplicado."));
        }

        if (row.RotationDegrees is { } rotation && Math.Abs(rotation) > 1e-4)
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.ChannelControlOmitted,
                $"A rotação de fase de {PtBr.Number(rotation, 0)}° do canal '{row.ChannelId}' não viaja no arquivo " +
                "de EQ: é um campo manual da folha, e o arquivo sozinho não comprova que ela foi aplicada."));
        }

        // 3. The bank, band by band, inside the device's resolution.
        CompareBands(row, read, divergences);

        // 4. The cascade's magnitude, recomputed from both sides at the processor's rate.
        double tolerance = ResponseToleranceDb(capabilities);
        double worst = WorstMagnitudeDifference(row, read, capabilities.ProcessorSampleRateHz);
        if (worst > tolerance)
        {
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.ResponseDivergent,
                $"A resposta da cascata do canal '{row.ChannelId}' difere em até {PtBr.Number(worst, 2)} dB, acima da " +
                $"tolerância de {PtBr.Number(tolerance, 2)} dB que a resolução do dispositivo permite."));
        }

        return divergences.Count == 0
            ? DspRoundTripResult.Equivalent()
            : DspRoundTripResult.Divergent(Array.AsReadOnly(divergences.ToArray()));
    }

    /// <summary>
    /// The worst magnitude difference between the exported bank and the bank read back, in dB, over the app's own
    /// frequency grid, at the processor's rate. Both sides are RBJ bands, so the comparison is of the settings, not of
    /// a convention.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static double WorstMagnitudeDifference(
        DspExportSheetRow row, DspRoundTripRead read, int processorSampleRateHz)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(read);

        PeqBand[] exported = ExportedBands(row);
        IReadOnlyList<double> grid = SpatialAverage.BuildGrid();
        double worst = 0.0;
        for (int i = 0; i < grid.Count; i++)
        {
            double hz = grid[i];
            double difference = Math.Abs(
                MagnitudeDb(exported, row.PreampDb, hz, processorSampleRateHz) -
                MagnitudeDb(read.Bands, read.PreampDb, hz, processorSampleRateHz));
            if (double.IsFinite(difference) && difference > worst)
            {
                worst = difference;
            }
        }

        return worst;
    }

    /// <summary>The bands the sheet row says travel in the file, in RBJ: the active slots the file carries, plus the
    /// channel's own all-pass when it was written.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="row"/> is null.</exception>
    public static PeqBand[] ExportedBands(DspExportSheetRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        var bands = new List<PeqBand>(row.Slots.Count + 1);
        foreach (DspExportSlot slot in row.Slots)
        {
            if (!slot.InFile)
            {
                continue;
            }

            bands.Add(PeqQConventions.ToRbj(
                new PeqBand(slot.FrequencyHz, slot.Q, slot.GainDb, slot.Type), slot.Convention));
        }

        if (row.AllPass is { } allPass && row.AllPassInFile)
        {
            bands.Add(new PeqBand(
                allPass.FrequencyHz,
                allPass.Order == 1 ? 1.0 : allPass.Q,
                0.0,
                allPass.Order == 1 ? PeqBandType.AllPassFirstOrder : PeqBandType.AllPassSecondOrder));
        }

        return bands.ToArray();
    }

    private static void CompareBands(
        DspExportSheetRow row, DspRoundTripRead read, List<DspRoundTripDivergence> divergences)
    {
        PeqBand[] exported = ExportedBands(row);
        var matched = new bool[read.Bands.Count];

        foreach (PeqBand expected in exported)
        {
            int index = FindMatch(expected, read.Bands, matched);
            if (index < 0)
            {
                divergences.Add(new DspRoundTripDivergence(
                    expected.Type.IsAllPass() ? DspDivergenceCodes.AllPassMissing : DspDivergenceCodes.BandMissing,
                    expected.Type.IsAllPass()
                        ? $"O all-pass de {PtBr.Number(expected.FrequencyHz, 1)} Hz do canal '{row.ChannelId}' não está " +
                          "no arquivo."
                        : $"A banda de {PtBr.Number(expected.FrequencyHz, 1)} Hz ({PtBr.Number(expected.GainDb, 2)} dB) " +
                          $"do canal '{row.ChannelId}' não está no arquivo."));
                continue;
            }

            matched[index] = true;
            PeqBand actual = read.Bands[index];
            if (actual.Type != expected.Type)
            {
                divergences.Add(new DspRoundTripDivergence(
                    DspDivergenceCodes.BandTypeChanged,
                    $"A banda de {PtBr.Number(expected.FrequencyHz, 1)} Hz do canal '{row.ChannelId}' é " +
                    $"{expected.Type} na exportação e {actual.Type} no arquivo."));
            }

            if (OctavesBetween(expected.FrequencyHz, actual.FrequencyHz) > FrequencyToleranceOctaves)
            {
                divergences.Add(new DspRoundTripDivergence(
                    DspDivergenceCodes.FrequencyDivergent,
                    $"A banda de {PtBr.Number(expected.FrequencyHz, 1)} Hz do canal '{row.ChannelId}' voltou em " +
                    $"{PtBr.Number(actual.FrequencyHz, 1)} Hz."));
            }

            if (Math.Abs(expected.GainDb - actual.GainDb) > GainToleranceDb)
            {
                divergences.Add(new DspRoundTripDivergence(
                    DspDivergenceCodes.GainDivergent,
                    $"A banda de {PtBr.Number(expected.FrequencyHz, 1)} Hz do canal '{row.ChannelId}' tem " +
                    $"{PtBr.Number(expected.GainDb, 2)} dB na exportação e {PtBr.Number(actual.GainDb, 2)} dB no arquivo."));
            }

            // A shelf's Q is a knee and an all-pass's Q is the phase turn; both are compared like a bell's, because a
            // convention swapped at export moves them too.
            double qTolerance = Math.Max(expected.Q * QToleranceFraction, 1e-6);
            if (Math.Abs(expected.Q - actual.Q) > qTolerance)
            {
                divergences.Add(new DspRoundTripDivergence(
                    DspDivergenceCodes.QDivergent,
                    $"A banda de {PtBr.Number(expected.FrequencyHz, 1)} Hz do canal '{row.ChannelId}' tem Q " +
                    $"{PtBr.Number(expected.Q, 3)} na exportação e {PtBr.Number(actual.Q, 3)} no arquivo."));
            }
        }

        for (int i = 0; i < read.Bands.Count; i++)
        {
            if (matched[i])
            {
                continue;
            }

            PeqBand extra = read.Bands[i];
            divergences.Add(new DspRoundTripDivergence(
                DspDivergenceCodes.BandExtra,
                $"O arquivo traz uma banda de {PtBr.Number(extra.FrequencyHz, 1)} Hz ({PtBr.Number(extra.GainDb, 2)} dB) " +
                $"que a exportação do canal '{row.ChannelId}' não tem."));
        }
    }

    // The first unmatched band of the same shape whose corner is inside the resolution; a band that moved further is
    // reported as missing plus extra, which is the honest reading of a file that no longer holds it.
    private static int FindMatch(PeqBand expected, IReadOnlyList<PeqBand> actual, bool[] matched)
    {
        for (int i = 0; i < actual.Count; i++)
        {
            if (matched[i] || actual[i].Type != expected.Type)
            {
                continue;
            }

            if (OctavesBetween(expected.FrequencyHz, actual[i].FrequencyHz) <= FrequencyToleranceOctaves)
            {
                return i;
            }
        }

        return -1;
    }

    private static double OctavesBetween(double left, double right)
    {
        if (!(left > 0.0) || !(right > 0.0))
        {
            return double.PositiveInfinity;
        }

        return Math.Abs(Math.Log2(right / left));
    }

    private static double MagnitudeDb(
        IReadOnlyList<PeqBand> bands, double preampDb, double frequencyHz, int processorSampleRateHz)
    {
        double total = preampDb;
        for (int i = 0; i < bands.Count; i++)
        {
            total += DigitalEqualizationResponse.MagnitudeDbAt(bands[i], frequencyHz, processorSampleRateHz);
        }

        return total;
    }
}
