using System.Globalization;

namespace Resonalyze.Dsp;

/// <summary>REW's "Impulse response as text" export: the only REW format carrying the absolute time base (time of sample 0).</summary>
/// <remarks>Normalised exports are multiplied back by their stated peak; windowed and minimum-phase exports (not the IR) are refused.
/// Samples are fractions of full scale.</remarks>
public sealed class RewImpulseResponseTextFile
{
    private const string FileMarker = "Impulse Response data saved by REW";
    private const string DataStartMarker = "* Data start";
    private const string SampleIntervalLabel = "Sample interval (seconds)";
    private const string StartTimeLabel = "Start time (seconds)";
    private const string ResponseLengthLabel = "Response length";
    private const string PeakValueLabel = "Peak value before normalisation";
    private const string PeakIndexLabel = "Peak index";
    private const string OffsetLabel = "Data offset (dB)";

    private static readonly string[] NumericLabels =
        [SampleIntervalLabel, StartTimeLabel, ResponseLengthLabel, PeakValueLabel, PeakIndexLabel, OffsetLabel];

    private const string NoHeaders =
        "not a REW impulse-response text export, or one written without its headers " +
        "(the headers carry the time base, so a file without them cannot be placed in time)";

    private RewImpulseResponseTextFile(double[] samples)
    {
        Samples = samples;
    }

    public double[] Samples { get; }

    public int SampleRate { get; private init; }

    public double SampleIntervalSeconds { get; private init; }

    /// <summary>Negative for loopback measurements: REW anchors the buffer on the microphone peak.</summary>
    public double StartTimeSeconds { get; private init; }

    /// <summary>Loopback arrival (t = 0) in samples; fractional in general.</summary>
    public double TimeZeroIndex => -StartTimeSeconds * SampleRate;

    public int PeakIndex { get; private init; }

    /// <summary>Peak minus reference before any timing offset; a negative value implies a REW timing offset larger than the arrival.</summary>
    public double ImpliedArrivalSamples => PeakIndex - TimeZeroIndex;

    /// <summary>The divisor REW normalised by; <see cref="Samples"/> of a normalised export are already multiplied back.</summary>
    public double PeakValueBeforeNormalisation { get; private init; }

    public bool WasNormalised { get; private init; }

    public double DataOffsetDb { get; private init; }

    public string? MeasurementName { get; private init; }

    public string? Source { get; private init; }

    /// <summary>The excitation line verbatim — sweep length, count, level and reference.</summary>
    public string? Excitation { get; private init; }

    /// <summary>Best effort: written in the exporting machine's number format; null rather than a parse failure.</summary>
    public double? LowFrequencyHz { get; private init; }

    public double? HighFrequencyHz { get; private init; }

    /// <summary>From the <c>512k</c> / <c>1M</c> label; the IR is often shorter than the sweep. Null when unfamiliar.</summary>
    public int? SweepLengthSamples { get; private init; }

    public int? SweepCount { get; private init; }

    /// <summary>The sweep's level from the excitation line (<c>at -12.0 dBFS</c>); null when the line states none.</summary>
    public double? SweepLevelDbfs { get; private init; }

    /// <summary>Re-referenced so sample 0 is the loopback arrival; REW's pre-roll wraps to the tail.</summary>
    public double[] ToLoopbackReferencedImpulseResponse() =>
        ToLoopbackReferencedImpulseResponse(0);

    /// <summary>Same, with a REW timing offset (seconds, REW's sign) taken back out: subtracted from the reference index, so the arrival moves later; samples untouched.</summary>
    public double[] ToLoopbackReferencedImpulseResponse(double timingOffsetSeconds) =>
        FractionalSampleShift.AdvanceCircular(
            Samples,
            ReferenceIndexWithOffset(timingOffsetSeconds));

    public double ReferenceIndexWithOffset(double timingOffsetSeconds) =>
        TimeZeroIndex - (timingOffsetSeconds * SampleRate);

    public double ArrivalSamplesWithOffset(double timingOffsetSeconds) =>
        PeakIndex - ReferenceIndexWithOffset(timingOffsetSeconds);

    /// <summary>
    /// The same response in the carrier-independent terms the import works on, so this text export and the live local API of
    /// the T24 share one normalization and one set of refusals.
    /// </summary>
    public RewImpulseResponseData ToData() => new(
        Samples,
        SampleRate,
        StartTimeSeconds,
        PeakIndex,
        LowFrequencyHz,
        HighFrequencyHz,
        MeasurementName,
        IsLoopbackReferenced,
        isWindowed: false,
        isMinimumPhase: false,
        Excitation);

    public static bool TryParse(string text, out RewImpulseResponseTextFile? file, out string? problem) =>
        TryParse(text, out file, out problem, out _);

    public static bool TryParse(
        string text,
        out RewImpulseResponseTextFile? file,
        out string? problem,
        out RewImportProblem code)
    {
        ArgumentNullException.ThrowIfNull(text);
        var parser = new Parser();
        parser.ReadLines(text.AsSpan().TrimStart('\uFEFF'), endOfInput: true);
        RewImpulseParseResult result = parser.Finish();
        file = result.File;
        problem = result.Problem;
        code = result.Code;
        return file is not null;
    }

    /// <summary>Reads an export incrementally without taking ownership of the input stream.</summary>
    public static async ValueTask<RewImpulseParseResult> ParseAsync(
        Stream stream, CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var parser = new Parser();
        var buffer = new char[16 * 1024];
        int pending = 0;
        while (parser.Error is null)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(pending), cancellationToken).ConfigureAwait(false);
            int available = pending + read;
            int consumed = parser.ReadLines(buffer.AsSpan(0, available), endOfInput: read == 0);
            if (read == 0)
            {
                break;
            }

            pending = available - consumed;
            if (pending == buffer.Length && parser.Error is null)
            {
                return Failure(RewImportProblem.Unreadable, "a line is too long for a REW impulse-response export");
            }

            if (consumed > 0 && pending > 0)
            {
                buffer.AsSpan(consumed, pending).CopyTo(buffer);
            }
        }

        return parser.Finish();
    }

    private static RewImpulseParseResult Failure(RewImportProblem code, string problem) => new(null, code, problem);

    private sealed class Parser
    {
        private const int SamplesPerBlock = 8192;

        private readonly Dictionary<string, double> values = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<double[]> sampleBlocks = [];
        private int sampleCount;
        private bool markerSeen;
        private bool dataStarted;
        private bool normalised;
        private double[] currentBlock = [];
        private int blockIndex;
        private string? measurement;
        private string? source;
        private string? excitation;
        private string? band;

        public RewImpulseParseResult? Error { get; private set; }

        public int ReadLines(ReadOnlySpan<char> text, bool endOfInput)
        {
            int consumed = 0;
            while (!text.IsEmpty && Error is null)
            {
                if (dataStarted && blockIndex == currentBlock.Length)
                {
                    currentBlock = new double[SamplesPerBlock];
                    sampleBlocks.Add(currentBlock);
                    blockIndex = 0;
                }

                // Fill the current sample block without allocating per line or per sample.
                do
                {
                    int newline = text.IndexOf('\n');
                    if (newline < 0)
                    {
                        if (endOfInput)
                        {
                            ReadLine(text);
                        }

                        return consumed;
                    }

                    ReadLine(text[..newline]);
                    consumed += newline + 1;
                    text = text[(newline + 1)..];
                }
                while (!text.IsEmpty && Error is null && (!dataStarted || blockIndex < currentBlock.Length));
            }

            return consumed;
        }

        private void ReadLine(ReadOnlySpan<char> line)
        {
            line = line.Trim();
            if (line.IsEmpty)
            {
                return;
            }

            if (dataStarted)
            {
                ReadSample(line);
                return;
            }

            if (line.StartsWith(DataStartMarker, StringComparison.OrdinalIgnoreCase))
            {
                dataStarted = true;
                return;
            }

            if (line.StartsWith("*", StringComparison.Ordinal))
            {
                ReadNote(line.TrimStart('*').Trim());
                return;
            }

            int comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment < 0)
            {
                Error = markerSeen
                    ? Failure(RewImportProblem.Unreadable, $"unexpected line before the data: \"{Excerpt(line)}\"")
                    : Failure(RewImportProblem.NoHeaders, NoHeaders);
                return;
            }

            ReadOnlySpan<char> label = line[(comment + 2)..].Trim();
            if (!EqTextNumbers.TryParse(line[..comment], out double value))
            {
                Error = Failure(RewImportProblem.Unreadable, $"the header's \"{Excerpt(label)}\" is not a number");
                return;
            }

            foreach (string knownLabel in NumericLabels)
            {
                if (label.Equals(knownLabel, StringComparison.OrdinalIgnoreCase))
                {
                    // A recognised header that holds NaN or infinity is a corrupt file, never a value to carry on with:
                    // refused here, before it reaches the dictionary, so a later line cannot overwrite it.
                    if (!double.IsFinite(value))
                    {
                        Error = Failure(HeaderProblem(knownLabel),
                            $"the header \"{knownLabel}\" holds a value that is not a finite number");
                        return;
                    }

                    values[knownLabel] = value;
                    break;
                }
            }
        }

        private void ReadSample(ReadOnlySpan<char> line)
        {
            if (!EqTextNumbers.TryParse(line, out double sample) || !double.IsFinite(sample))
            {
                Error = Failure(RewImportProblem.Unreadable,
                    $"the data holds a value this reader cannot read: \"{Excerpt(line)}\"");
                return;
            }

            currentBlock[blockIndex++] = sample;
            sampleCount++;
        }

        private void ReadNote(ReadOnlySpan<char> note)
        {
            bool negated = note.Contains(" not ", StringComparison.OrdinalIgnoreCase);
            if (note.Contains(FileMarker, StringComparison.OrdinalIgnoreCase))
            {
                markerSeen = true;
            }
            else if (Says(note, "IR is", "normalised") || Says(note, "IR is", "normalized"))
            {
                normalised = !negated;
            }
            else if (Says(note, "IR window", "applied") && !negated)
            {
                Error = Failure(RewImportProblem.WindowApplied,
                    "the IR window has been applied: this is a windowed view of the " +
                    "impulse response, not the response (export again with the window off)");
            }
            else if (!negated && (Says(note, "IR is", "min phase") || Says(note, "IR is", "minimum phase") ||
                Says(note, "IR is", "minimum-phase")))
            {
                Error = Failure(RewImportProblem.MinimumPhase,
                    "the export is the minimum-phase version: its excess phase — the " +
                    "arrival time and everything derived from it — has been removed");
            }
            else if (note.StartsWith("Measurement:", StringComparison.OrdinalIgnoreCase))
            {
                measurement = note["Measurement:".Length..].Trim().ToString();
            }
            else if (note.StartsWith("Source:", StringComparison.OrdinalIgnoreCase))
            {
                source = note["Source:".Length..].Trim().ToString();
            }
            else if (note.StartsWith("Excitation:", StringComparison.OrdinalIgnoreCase))
            {
                excitation = note["Excitation:".Length..].Trim().ToString();
            }
            else if (note.StartsWith("Response measured over:", StringComparison.OrdinalIgnoreCase))
            {
                // Read in Finish, where the sample rate the band must fit inside is known.
                band = note["Response measured over:".Length..].Trim().ToString();
            }
        }

        public RewImpulseParseResult Finish()
        {
            if (Error is { } error)
            {
                return error;
            }

            if (!markerSeen || !dataStarted)
            {
                return Failure(RewImportProblem.NoHeaders, NoHeaders);
            }

            if (sampleCount == 0)
            {
                return Failure(RewImportProblem.Empty, "the export holds no samples");
            }

            if (!values.TryGetValue(SampleIntervalLabel, out double interval) ||
                !double.IsFinite(interval) || interval <= 0)
            {
                return Failure(RewImportProblem.NoSampleInterval, "the header states no usable sample interval");
            }

            double rate = 1.0 / interval;
            double roundedRate = Math.Round(rate);
            if (roundedRate < 1 || roundedRate > int.MaxValue ||
                Math.Abs(rate - roundedRate) > 1e-6 * Math.Max(1.0, rate))
            {
                return Failure(RewImportProblem.FractionalRate,
                    string.Create(CultureInfo.InvariantCulture,
                        $"the sample interval states a rate of {rate:0.####} Hz, which is not a whole number of samples per second"));
            }

            int sampleRate = (int)roundedRate;
            if (!values.TryGetValue(StartTimeLabel, out double startTime))
            {
                return Failure(RewImportProblem.NoStartTime,
                    "the header states no start time, so the samples cannot be placed in time " +
                    "(this is the field the whole import rests on)");
            }

            if (values.TryGetValue(ResponseLengthLabel, out double declaredLength) &&
                Math.Round(declaredLength) != sampleCount)
            {
                return Failure(RewImportProblem.Truncated,
                    string.Create(CultureInfo.InvariantCulture,
                        $"the header declares {Math.Round(declaredLength)} samples and the file holds {sampleCount}: the export is truncated or was edited"));
            }

            double timeZero = -startTime * sampleRate;
            if (!(timeZero >= 0) || timeZero >= sampleCount)
            {
                return Failure(RewImportProblem.TimeZeroOutsideBuffer,
                    string.Create(CultureInfo.InvariantCulture,
                        $"t = 0 falls at sample {timeZero:0.###} of {sampleCount}, outside the buffer: these samples do not contain the reference arrival"));
            }

            bool statesPeak = values.TryGetValue(PeakValueLabel, out double peak);
            if (normalised && (!statesPeak || !double.IsFinite(peak) || peak <= 0))
            {
                return Failure(RewImportProblem.NormalisedWithoutPeak,
                    "the export is normalised and states no peak value before normalisation, so its " +
                    "level cannot be restored (export again with normalisation off)");
            }

            bool declaresPeakIndex = values.TryGetValue(PeakIndexLabel, out double peakIndex);
            double roundedPeakIndex = Math.Round(peakIndex);
            if (declaresPeakIndex && (!(roundedPeakIndex >= 0) || roundedPeakIndex >= sampleCount))
            {
                return Failure(RewImportProblem.Unreadable,
                    string.Create(CultureInfo.InvariantCulture,
                        $"the header states a peak index of {peakIndex:0.###} in a buffer of {sampleCount} samples"));
            }

            // Restore the REW scale while copying the sample blocks into the final contiguous buffer.
            var samples = new double[sampleCount];
            double scale = normalised ? peak : 1.0;
            int actualPeakIndex = 0;
            double maxMagnitude = 0;
            int offset = 0;
            foreach (double[] block in sampleBlocks)
            {
                int length = Math.Min(block.Length, sampleCount - offset);
                for (int i = 0; i < length; i++)
                {
                    double sample = block[i] * scale;
                    if (!double.IsFinite(sample))
                    {
                        return Failure(RewImportProblem.Unreadable, "restoring the original scale produced a non-finite sample");
                    }

                    samples[offset + i] = sample;
                    double magnitude = Math.Abs(sample);
                    if (magnitude > maxMagnitude)
                    {
                        maxMagnitude = magnitude;
                        actualPeakIndex = offset + i;
                    }
                }

                offset += length;
            }

            sampleBlocks.Clear();
            currentBlock = [];

            (int? sweepLength, int? sweepCount, double? sweepLevel) = ReadExcitation(excitation);
            ReadBand(band, out double? low, out double? high);
            var file = new RewImpulseResponseTextFile(samples)
            {
                SampleRate = sampleRate,
                SampleIntervalSeconds = interval,
                StartTimeSeconds = startTime,
                PeakIndex = declaresPeakIndex ? (int)roundedPeakIndex : actualPeakIndex,
                WasNormalised = normalised,
                PeakValueBeforeNormalisation = statesPeak ? peak : 0.0,
                DataOffsetDb = values.TryGetValue(OffsetLabel, out double offsetDb) ? offsetDb : 0.0,
                MeasurementName = measurement,
                Source = source,
                Excitation = excitation,
                LowFrequencyHz = low,
                HighFrequencyHz = high,
                SweepLengthSamples = sweepLength,
                SweepCount = sweepCount,
                SweepLevelDbfs = sweepLevel
            };

            return new RewImpulseParseResult(file, RewImportProblem.None, null);
        }
    }

    public static RewImpulseResponseTextFile Parse(string text)
    {
        if (!TryParse(text, out RewImpulseResponseTextFile? file, out string? problem) || file == null)
        {
            throw new FormatException(
                $"This REW impulse-response export cannot be imported — {problem}.");
        }

        return file;
    }

    /// <summary>Only a loopback reference gives REW's t = 0 the meaning of a synchronized-loopback capture.</summary>
    public bool IsLoopbackReferenced =>
        Excitation != null &&
        Excitation.Contains("loopback", StringComparison.OrdinalIgnoreCase) &&
        Excitation.Contains("timing reference", StringComparison.OrdinalIgnoreCase);

    private static bool Says(ReadOnlySpan<char> note, string head, string tail) =>
        note.StartsWith(head, StringComparison.OrdinalIgnoreCase) &&
        note.Contains(tail, StringComparison.OrdinalIgnoreCase);

    // "20.000 to 200.000 Hz" is 20 Hz to 200 Hz: REW writes both ends of the band in the exporting machine's number
    // format, so when both ends carry a separator, a lone separator is the decimal point and not a thousands group.
    // "10 Hz to 30,000 Hz" keeps its established reading (10 Hz to 30 kHz): only one end carries a separator there.
    // An unambiguous decimal on either end ("20.5", "200.1250") fixes the file's decimal separator: the same character
    // on the other end is a decimal point, the other one a thousands group.
    private static void ReadBand(string? text, out double? low, out double? high)
    {
        low = null;
        high = null;
        if (text is null)
        {
            return;
        }

        string trimmed = text.Replace("Hz", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        int to = trimmed.IndexOf(" to ", StringComparison.OrdinalIgnoreCase);
        if (to < 0)
        {
            return;
        }

        ReadOnlySpan<char> lowToken = trimmed.AsSpan(0, to).Trim();
        ReadOnlySpan<char> highToken = trimmed.AsSpan(to + 4).Trim();
        char? fixedSeparator = UnambiguousDecimalSeparator(lowToken) ?? UnambiguousDecimalSeparator(highToken);
        bool bothEndsCarry = HasSeparator(lowToken) && HasSeparator(highToken);
        if (TryReadGrouped(lowToken, fixedSeparator, bothEndsCarry, out double parsedLow) &&
            TryReadGrouped(highToken, fixedSeparator, bothEndsCarry, out double parsedHigh) &&
            parsedLow > 0 && parsedHigh > parsedLow && double.IsFinite(parsedHigh))
        {
            low = parsedLow;
            high = parsedHigh;
        }
    }

    private static bool HasSeparator(ReadOnlySpan<char> token) =>
        token.Contains('.') || token.Contains(',');

    // The separator of a token that can only be a decimal ("20.5", "200,5", "19,999.9"); null when it does not decide.
    private static char? UnambiguousDecimalSeparator(ReadOnlySpan<char> token)
    {
        ReadOnlySpan<char> trimmed = token.Trim();
        int lastDot = trimmed.LastIndexOf('.');
        int lastComma = trimmed.LastIndexOf(',');
        if (lastDot >= 0 && lastComma >= 0)
        {
            return lastDot > lastComma ? '.' : ',';
        }

        if (lastDot < 0 && lastComma < 0)
        {
            return null;
        }

        char only = lastDot >= 0 ? '.' : ',';
        if (trimmed.Count(only) > 1)
        {
            return null;
        }

        int at = lastDot >= 0 ? lastDot : lastComma;
        return LoneSeparatorIsDecimal(trimmed, at) ? only : null;
    }

    // A lone separator is a decimal point unless its tail is exactly three digits: that is the one shape that can also
    // be a thousands group ("30,000"), and the only one the band's format heuristic has to decide. A tail that is not
    // all digits ("1,5e500") is a decimal too. Shared by the inference and the reading of each end, so both agree.
    private static bool LoneSeparatorIsDecimal(ReadOnlySpan<char> token, int at)
    {
        ReadOnlySpan<char> tail = token[(at + 1)..];
        foreach (char character in tail)
        {
            if (!char.IsAsciiDigit(character))
            {
                return true;
            }
        }

        return tail.Length != 3;
    }

    /// <summary>Reads "19,999.9" or "19.999,9": the token decides the decimal point (rightmost of two). With a lone
    /// separator, <see cref="LoneSeparatorIsDecimal"/> decides on its own unless the tail is exactly three digits;
    /// then <paramref name="fixedSeparator"/> — the separator the other end of the band fixed — decides, and without
    /// one, <paramref name="bothEndsCarry"/> does ("20.000 to 200.000" is 20–200 Hz, "10 Hz to 30,000" is 10 Hz to
    /// 30 kHz). A repeated separator always groups thousands. No culture is the right authority for a foreign file.</summary>
    private static bool TryReadGrouped(ReadOnlySpan<char> token, char? fixedSeparator, bool bothEndsCarry, out double value)
    {
        value = 0;
        ReadOnlySpan<char> trimmed = token.Trim();
        if (trimmed.IsEmpty)
        {
            return false;
        }

        int lastDot = trimmed.LastIndexOf('.');
        int lastComma = trimmed.LastIndexOf(',');
        char? decimalSeparator;
        if (lastDot >= 0 && lastComma >= 0)
        {
            decimalSeparator = lastDot > lastComma ? '.' : ',';
        }
        else if (lastDot >= 0 || lastComma >= 0)
        {
            char only = lastDot >= 0 ? '.' : ',';
            int occurrences = trimmed.Count(only);
            int at = lastDot >= 0 ? lastDot : lastComma;
            bool decimalPoint = LoneSeparatorIsDecimal(trimmed, at) || fixedSeparator == only ||
                (fixedSeparator is null && bothEndsCarry);
            decimalSeparator = occurrences > 1 || !decimalPoint ? null : only;
        }
        else
        {
            decimalSeparator = null;
        }

        string normalized = decimalSeparator is char separator
            ? trimmed.ToString()
                .Replace(separator == '.' ? "," : ".", string.Empty, StringComparison.Ordinal)
                .Replace(separator, '.')
            : trimmed.ToString()
                .Replace(".", string.Empty, StringComparison.Ordinal)
                .Replace(",", string.Empty, StringComparison.Ordinal);

        return double.TryParse(
            normalized,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out value);
    }

    // The refusal a non-finite header earns: the one the same header earns when it is missing.
    private static RewImportProblem HeaderProblem(string label) => label switch
    {
        SampleIntervalLabel => RewImportProblem.NoSampleInterval,
        StartTimeLabel => RewImportProblem.NoStartTime,
        _ => RewImportProblem.Unreadable
    };

    // e.g. "512k Log Swept Sine, 1 sweep at -10.0 dBFS using a loopback as a timing reference"
    private static (int? Length, int? Count, double? LevelDbfs) ReadExcitation(string? excitation)
    {
        if (string.IsNullOrWhiteSpace(excitation))
        {
            return (null, null, null);
        }

        int? length = null;
        int? count = null;
        double? level = null;
        foreach (string token in excitation.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            if (length == null && token.Length > 1 &&
                (token.EndsWith('k') || token.EndsWith('K') || token.EndsWith('M')) &&
                int.TryParse(token[..^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int scaled))
            {
                length = scaled * (token.EndsWith('M') ? 1024 * 1024 : 1024);
            }
        }

        int sweeps = excitation.IndexOf(" sweep", StringComparison.OrdinalIgnoreCase);
        int dbfs = excitation.IndexOf(" dBFS", StringComparison.OrdinalIgnoreCase);
        if (dbfs > 0)
        {
            string before = excitation[..dbfs].Trim();
            string token = before[(before.LastIndexOf(' ') + 1)..];
            if (TryReadGrouped(token.TrimStart('-', '+'), fixedSeparator: null, bothEndsCarry: true, out double magnitude) &&
                double.IsFinite(magnitude))
            {
                level = token.StartsWith('-') ? -magnitude : magnitude;
            }
        }

        if (sweeps > 0)
        {
            string before = excitation[..sweeps].Trim();
            int space = before.LastIndexOf(' ');
            string token = space < 0 ? before : before[(space + 1)..];
            if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) &&
                parsed > 0)
            {
                count = parsed;
            }
        }

        return (length, count, level);
    }

    private static string Excerpt(ReadOnlySpan<char> line) =>
        line.Length <= 40 ? line.ToString() : string.Concat(line[..40], "…");
}
