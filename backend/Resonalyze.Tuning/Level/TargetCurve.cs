using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Level;

/// <summary>
/// The target curve (Curva_Alvo, Req. 18.1–18.3, 18.10, 18.12) in one canonical form, whatever made it: its level at every
/// Grade_Log point it covers, at an imported file's own ends inside the Grade_Log, and at one exact point at
/// <see cref="AnchorHz"/> where it is 0 dB. Between those points the level is linear in ln f; outside them there is no
/// target (null), never an extrapolated or held end value.
/// </summary>
/// <remarks>
/// A parametric target is a second-order low shelf (RBJ analog prototype, S = 1, Q = 1/√2) plus a tilt in dB per decade,
/// normalised at 1 kHz. An imported REW curve is read through <see cref="FrequencyResponseTextFile"/>, interpolated in
/// ln f onto the Grade_Log and normalised by its own value at 1 kHz. The exact anchor point travels with the curve, so an
/// export read back needs no renormalisation and reproduces the grid values (Req. 18.12). Immutable: every property is
/// get-only, so <c>with</c> cannot change a curve.
/// </remarks>
public sealed record TargetCurve
{
    /// <summary>Where every target is 0 dB (Req. 18.3).</summary>
    public const double AnchorHz = 1_000.0;

    /// <summary>The bass shelf's corner when the user gives none ("abaixo de cerca de 100 Hz", Req. 18.3).</summary>
    public const double DefaultLfCornerHz = 100.0;

    /// <summary>The shelf's Q: shelf slope S = 1 gives Q = 1/√2 whatever the boost.</summary>
    public const double ShelfQ = 0.70710678118654752;

    /// <summary>An imported curve must cover at least this much of the Grade_Log.</summary>
    public const double MinCoverageOctaves = 1.0;

    public const double MinLfBoostDb = 0.0;
    public const double MaxLfBoostDb = 20.0;
    public const double MinTiltDbPerDecade = -12.0;
    public const double MaxTiltDbPerDecade = 12.0;
    public const double MinLfCornerHz = 40.0;
    public const double MaxLfCornerHz = 300.0;

    public const string DefaultParametricName = "Curva-alvo paramétrica";
    public const string DefaultImportedName = "Curva-alvo importada";

    // REW's reader refuses any file whose header carries this phrase, so a name must never write it back.
    private const string ImpulseResponseMarker = "Impulse Response data saved by REW";

    // The Grade_Log's ends are 20.000000000000004 and 20000.000000000004 Hz in binary: a frequency this close, relatively, to
    // either end of a span is that end. It absorbs representation only (2·10⁻⁵ Hz at 20 kHz); nothing is extrapolated.
    private const double EdgeTolerance = 1e-9;

    private static readonly Regex AscendAt = new(@"at (?<hz>[0-9.]+) Hz", RegexOptions.CultureInvariant);
    private static readonly Regex NotPositiveAt = new(@"the frequency (?<hz>-?[0-9.]+) Hz is not positive", RegexOptions.CultureInvariant);
    private static readonly Regex NonFiniteAt = new(@"the row at (?<hz>\S+) Hz", RegexOptions.CultureInvariant);
    private static readonly Regex QuotedLine = new("\"(?<line>.*)\"", RegexOptions.CultureInvariant);
    private static readonly char[] Separators = [' ', '\t', ';'];

    private readonly double[] frequencies;
    private readonly double[] levels;
    private readonly double[] logFrequencies;

    private TargetCurve(TargetKind kind, string name, ParametricTarget? parametric, double[] frequenciesHz, double[] levelsDb)
    {
        Kind = kind;
        Name = name;
        Parametric = parametric;
        frequencies = frequenciesHz;
        levels = levelsDb;
        logFrequencies = Array.ConvertAll(frequenciesHz, Math.Log);
        FrequenciesHz = Array.AsReadOnly(frequenciesHz);
        LevelsDb = Array.AsReadOnly(levelsDb);
    }

    /// <summary>How the target was made.</summary>
    public TargetKind Kind { get; }

    /// <summary>The name shown to the user, single-line.</summary>
    public string Name { get; }

    /// <summary>The parameters of a parametric target; null for an imported one.</summary>
    public ParametricTarget? Parametric { get; }

    /// <summary>The canonical breakpoints, ascending: the Grade_Log points the target covers, an imported file's own ends inside
    /// the Grade_Log, and <see cref="AnchorHz"/>.</summary>
    public IReadOnlyList<double> FrequenciesHz { get; }

    /// <summary>The level at each breakpoint, in dB; exactly 0 at <see cref="AnchorHz"/>.</summary>
    public IReadOnlyList<double> LevelsDb { get; }

    /// <summary>The lowest frequency the target covers.</summary>
    public double CoverageLowHz => frequencies[0];

    /// <summary>The highest frequency the target covers.</summary>
    public double CoverageHighHz => frequencies[^1];

    /// <summary>The target at <paramref name="frequencyHz"/>, linear in ln f between breakpoints; null outside the coverage or
    /// for a frequency that is not a positive finite number. A frequency within 10⁻⁹, relatively, of an end of the coverage
    /// is that end, so the nominal 20 Hz and 20 kHz read the Grade_Log's binary ends.</summary>
    public double? LevelAt(double frequencyHz) =>
        double.IsFinite(frequencyHz) && frequencyHz > 0.0
            ? Interpolate(frequencies, logFrequencies, levels, frequencyHz)
            : null;

    /// <summary>The target at each of <paramref name="frequenciesHz"/>, null where it has no value.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="frequenciesHz"/> is null.</exception>
    public IReadOnlyList<double?> Sample(IReadOnlyList<double> frequenciesHz)
    {
        ArgumentNullException.ThrowIfNull(frequenciesHz);
        var values = new double?[frequenciesHz.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = LevelAt(frequenciesHz[i]);
        }

        return Array.AsReadOnly(values);
    }

    /// <summary>The target on the Grade_Log, with null points outside its coverage (Req. 5.7).</summary>
    public IReadOnlyList<CurveValue> OnLogGrid()
    {
        IReadOnlyList<double> grid = LogGrid.Default;
        var values = new CurveValue[grid.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = new CurveValue(grid[i], LevelAt(grid[i]));
        }

        return Array.AsReadOnly(values);
    }

    /// <summary>
    /// The target as a REW frequency-response text file (Req. 18.10): '*' header lines, a "Freq(Hz) SPL(dB)" column line and
    /// one "frequency level" row per breakpoint. Numbers are always written with the invariant culture: frequencies in
    /// round-trip form, so the coverage edges come back exactly, and levels to 0.0001 dB.
    /// </summary>
    public string ToRewText()
    {
        var builder = new StringBuilder();
        builder.Append("* Curva-alvo exportada pelo Sonalyze SmartTune\n");
        builder.Append("* Measurement: ").Append(Name).Append('\n');
        builder.Append("* Freq(Hz) SPL(dB)\n");
        for (int i = 0; i < frequencies.Length; i++)
        {
            builder.Append(frequencies[i].ToString("R", CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(levels[i].ToString("0.0000", CultureInfo.InvariantCulture))
                .Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>The target as the project stores it (Req. 4.1): the parameters of a parametric target, or the canonical
    /// breakpoints of an imported one.</summary>
    public TargetSpec ToSpec()
    {
        if (Kind == TargetKind.Parametric && Parametric is { } parameters)
        {
            return new TargetSpec(TargetKind.Parametric, Name, parameters, Array.Empty<TargetPoint>());
        }

        var points = new TargetPoint[frequencies.Length];
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = new TargetPoint(frequencies[i], levels[i]);
        }

        return new TargetSpec(TargetKind.Imported, Name, null, Array.AsReadOnly(points));
    }

    /// <summary>
    /// The parametric target (Req. 18.3): flat, plus a second-order bass shelf of <paramref name="lfBoostDb"/> at
    /// <paramref name="lfCornerHz"/>, plus <paramref name="tiltDbPerDecade"/>, at 0 dB at 1 kHz. Parameters outside
    /// [0, 20] dB, [−12, +12] dB/decade and [40, 300] Hz, or not finite, are refused with the reason in Portuguese.
    /// </summary>
    public static TargetCurveResult CreateParametric(
        double lfBoostDb, double tiltDbPerDecade, double lfCornerHz = DefaultLfCornerHz, string? name = null)
    {
        if (!double.IsFinite(lfBoostDb) || lfBoostDb < MinLfBoostDb || lfBoostDb > MaxLfBoostDb)
        {
            return TargetCurveResult.Refused(
                TargetCurveCodes.ParameterOutOfRange,
                $"O reforço de graves precisa ficar entre {PtBr.Number(MinLfBoostDb)} e {PtBr.Number(MaxLfBoostDb)} dB.");
        }

        if (!double.IsFinite(tiltDbPerDecade) || tiltDbPerDecade < MinTiltDbPerDecade || tiltDbPerDecade > MaxTiltDbPerDecade)
        {
            return TargetCurveResult.Refused(
                TargetCurveCodes.ParameterOutOfRange,
                $"A inclinação precisa ficar entre {PtBr.Number(MinTiltDbPerDecade)} e +{PtBr.Number(MaxTiltDbPerDecade)} dB por década.");
        }

        if (!double.IsFinite(lfCornerHz) || lfCornerHz < MinLfCornerHz || lfCornerHz > MaxLfCornerHz)
        {
            return TargetCurveResult.Refused(
                TargetCurveCodes.ParameterOutOfRange,
                $"A frequência do reforço de graves precisa ficar entre {PtBr.Number(MinLfCornerHz)} e {PtBr.Number(MaxLfCornerHz)} Hz.");
        }

        var parameters = new ParametricTarget(lfBoostDb, lfCornerHz, tiltDbPerDecade);
        double anchor = RawParametricDb(AnchorHz, parameters);
        TargetCurve curve = Canonical(
            TargetKind.Parametric,
            CleanName(name, DefaultParametricName),
            parameters,
            hz => RawParametricDb(hz, parameters) - anchor);
        return TargetCurveResult.Success(curve);
    }

    /// <summary>
    /// A target read from a REW frequency-response text file (Req. 18.1, 18.2). Refusals carry a stable code and the reason
    /// in Portuguese: an empty file, a row with NaN or infinity (REW's reader would drop it silently), REW's
    /// impulse-response export, a column that is not in dB, a frequency that is not positive, frequencies that do not
    /// ascend, an unexpected line, fewer than two rows, a curve that does not cover 1 kHz, or one that covers less than an
    /// octave of the Grade_Log.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static TargetCurveResult FromRewText(string text, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrWhiteSpace(text))
        {
            return TargetCurveResult.Refused(TargetCurveCodes.Empty, "O arquivo da curva-alvo está vazio.");
        }

        if (NonFiniteLine(text) is { } line)
        {
            return TargetCurveResult.Refused(
                TargetCurveCodes.NonFinite,
                $"A linha {line.ToString(CultureInfo.InvariantCulture)} do arquivo tem um valor que não é número (NaN ou infinito).");
        }

        if (!FrequencyResponseTextFile.TryParse(text, out FrequencyResponseTextFile? file, out string? problem) || file is null)
        {
            return ParseRefusal(problem);
        }

        return FromPoints(file.FrequenciesHz, file.LevelsDb, name ?? file.MeasurementName, DefaultImportedName);
    }

    /// <summary>The target a project stores (Req. 4.1): a parametric one is rebuilt from its parameters, an imported one is
    /// resampled and normalised again, which leaves a canonical curve unchanged and normalises a legacy list of raw
    /// points.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="spec"/> is null.</exception>
    public static TargetCurveResult FromSpec(TargetSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        switch (spec.Kind)
        {
            case TargetKind.Parametric:
                return spec.Parametric is { } parameters
                    ? CreateParametric(parameters.LfBoostDb, parameters.TiltDbPerDecade, parameters.LfCornerHz, spec.Name)
                    : TargetCurveResult.Refused(
                        TargetCurveCodes.ParameterOutOfRange,
                        "A curva-alvo paramétrica não tem os parâmetros de reforço, inclinação e frequência.");
            case TargetKind.Imported:
                return FromSpecPoints(spec);
            default:
                return TargetCurveResult.Refused(TargetCurveCodes.Unreadable, "O tipo da curva-alvo não é conhecido.");
        }
    }

    private static TargetCurveResult FromSpecPoints(TargetSpec spec)
    {
        IReadOnlyList<TargetPoint> points = spec.Points ?? Array.Empty<TargetPoint>();
        if (points.Count < 2)
        {
            return TargetCurveResult.Refused(
                TargetCurveCodes.TooFewPoints, "A curva-alvo precisa ter pelo menos dois pontos de frequência e nível.");
        }

        var hz = new double[points.Count];
        var db = new double[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            TargetPoint? point = points[i];
            if (point is null || !double.IsFinite(point.FrequencyHz) || !double.IsFinite(point.LevelDb))
            {
                return TargetCurveResult.Refused(
                    TargetCurveCodes.NonFinite, "A curva-alvo do projeto tem um ponto que não é número (NaN ou infinito).");
            }

            if (!(point.FrequencyHz > 0.0) || (i > 0 && !(point.FrequencyHz > hz[i - 1])))
            {
                return TargetCurveResult.Refused(
                    TargetCurveCodes.NotAscending, "As frequências da curva-alvo precisam ser positivas e crescentes.");
            }

            hz[i] = point.FrequencyHz;
            db[i] = point.LevelDb;
        }

        return FromPoints(hz, db, spec.Name, DefaultImportedName);
    }

    // The imported curve: resampled in ln f onto the Grade_Log inside its own span, normalised by its value at 1 kHz.
    private static TargetCurveResult FromPoints(double[] hz, double[] db, string? name, string fallbackName)
    {
        if (!(hz[0] <= AnchorHz && hz[^1] >= AnchorHz))
        {
            return TargetCurveResult.Refused(
                TargetCurveCodes.NoAnchor,
                $"A curva-alvo precisa cobrir 1 kHz, a frequência em que ela vale 0 dB; este arquivo vai de {Hz(hz[0])} Hz a {Hz(hz[^1])} Hz.");
        }

        double[] logHz = Array.ConvertAll(hz, Math.Log);
        double anchor = Interpolate(hz, logHz, db, AnchorHz)!.Value;
        TargetCurve curve = Canonical(
            TargetKind.Imported,
            CleanName(name, fallbackName),
            null,
            frequency => Interpolate(hz, logHz, db, frequency) is { } level ? level - anchor : null,
            hz[0],
            hz[^1]);
        if (curve.frequencies.Length < 2 ||
            Math.Log2(curve.CoverageHighHz / curve.CoverageLowHz) < MinCoverageOctaves - 1e-12)
        {
            return TargetCurveResult.Refused(
                TargetCurveCodes.TooNarrow, "A curva-alvo precisa cobrir pelo menos uma oitava entre 20 Hz e 20 kHz.");
        }

        return TargetCurveResult.Success(curve);
    }

    // The canonical breakpoints: every Grade_Log point the normalised level has a value at, the extra frequencies (an imported
    // file's own ends) that fall strictly inside the Grade_Log, and the exact anchor at 0 dB.
    private static TargetCurve Canonical(
        TargetKind kind,
        string name,
        ParametricTarget? parameters,
        Func<double, double?> normalisedLevel,
        params double[] extraFrequencies)
    {
        var points = new SortedDictionary<double, double>();
        foreach (double frequency in LogGrid.Default)
        {
            if (normalisedLevel(frequency) is { } level)
            {
                points[frequency] = level;
            }
        }

        IReadOnlyList<double> grid = LogGrid.Default;
        foreach (double frequency in extraFrequencies)
        {
            bool inside = frequency > grid[0] * (1.0 + EdgeTolerance) && frequency < grid[^1] * (1.0 - EdgeTolerance);
            if (inside && !points.Keys.Any(key => Same(key, frequency)) && normalisedLevel(frequency) is { } level)
            {
                points[frequency] = level;
            }
        }

        foreach (double key in points.Keys.Where(key => Same(key, AnchorHz)).ToArray())
        {
            points.Remove(key);
        }

        points[AnchorHz] = 0.0;
        return new TargetCurve(kind, name, parameters, points.Keys.ToArray(), points.Values.ToArray());
    }

    // The analog RBJ low shelf with S = 1, |H(jΩ)|² = A²·[(A − Ω²)² + 2AΩ²] / [(1 − AΩ²)² + 2AΩ²], plus the tilt.
    private static double RawParametricDb(double frequencyHz, ParametricTarget parameters) =>
        ShelfDb(frequencyHz, parameters.LfBoostDb, parameters.LfCornerHz) +
        parameters.TiltDbPerDecade * Math.Log10(frequencyHz / AnchorHz);

    private static double ShelfDb(double frequencyHz, double boostDb, double cornerHz)
    {
        if (boostDb == 0.0)
        {
            return 0.0;
        }

        double a = Math.Pow(10.0, boostDb / 40.0);
        double ratio = frequencyHz / cornerHz;
        double w2 = ratio * ratio;
        double k = 1.0 / (ShelfQ * ShelfQ);
        double numerator = a * a * (((a - w2) * (a - w2)) + (k * a * w2));
        double denominator = ((1.0 - (a * w2)) * (1.0 - (a * w2))) + (k * a * w2);
        return 10.0 * Math.Log10(numerator / denominator);
    }

    private static double? Interpolate(double[] hz, double[] logHz, double[] db, double at)
    {
        if (!(at >= hz[0] * (1.0 - EdgeTolerance)) || !(at <= hz[^1] * (1.0 + EdgeTolerance)))
        {
            return null;
        }

        if (at <= hz[0])
        {
            return db[0];
        }

        if (at >= hz[^1])
        {
            return db[^1];
        }

        int index = Array.BinarySearch(hz, at);
        if (index >= 0)
        {
            return db[index];
        }

        int upper = ~index;
        int lower = upper - 1;
        double position = (Math.Log(at) - logHz[lower]) / (logHz[upper] - logHz[lower]);
        return db[lower] + ((db[upper] - db[lower]) * position);
    }

    // REW's reader skips a row whose level is NaN or infinite without a word; a target with such a row is refused instead.
    private static int? NonFiniteLine(string text)
    {
        string[] lines = text.TrimStart('\uFEFF').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line[0] is '*' or '#')
            {
                continue;
            }

            string[] tokens = line.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 1)
            {
                tokens = line.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }

            foreach (string raw in tokens)
            {
                string token = raw.Trim(',');
                if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) &&
                    !double.IsFinite(value))
                {
                    return i + 1;
                }
            }
        }

        return null;
    }

    // The reader's reasons are English free text; each kind it can give is mapped to a code and a Portuguese reason.
    private static TargetCurveResult ParseRefusal(string? problem)
    {
        string reason = problem ?? string.Empty;
        if (reason.Contains("impulse-response export", StringComparison.OrdinalIgnoreCase))
        {
            return TargetCurveResult.Refused(
                TargetCurveCodes.IsImpulse,
                "Este arquivo é a resposta ao impulso exportada pelo REW, não uma resposta em frequência. Exporte a medição como texto (Export measurement as text).");
        }

        if (reason.Contains("do not ascend", StringComparison.OrdinalIgnoreCase))
        {
            Match match = AscendAt.Match(reason);
            string at = match.Success &&
                        double.TryParse(match.Groups["hz"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double hz)
                ? $"; a ordem quebra em {Hz(hz)} Hz"
                : string.Empty;
            return TargetCurveResult.Refused(
                TargetCurveCodes.NotAscending, $"As frequências do arquivo precisam crescer linha a linha{at}.");
        }

        if (reason.Contains("unexpected line", StringComparison.OrdinalIgnoreCase))
        {
            Match match = QuotedLine.Match(reason);
            string excerpt = match.Success ? $": \"{match.Groups["line"].Value}\"" : string.Empty;
            return TargetCurveResult.Refused(
                TargetCurveCodes.BadLine, $"O arquivo tem uma linha que não é \"frequência nível\" no meio dos dados{excerpt}.");
        }

        if (NotPositiveAt.Match(reason) is { Success: true } notPositive &&
            double.TryParse(notPositive.Groups["hz"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double zeroHz))
        {
            return TargetCurveResult.Refused(
                TargetCurveCodes.NotPositive,
                $"A frequência {Hz(zeroHz)} Hz do arquivo não é positiva: as frequências precisam ser maiores que zero.");
        }

        if (NonFiniteAt.Match(reason) is { Success: true } nonFinite &&
            double.TryParse(nonFinite.Groups["hz"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double badHz))
        {
            return TargetCurveResult.Refused(
                TargetCurveCodes.NonFinite,
                $"A linha de {Hz(badHz)} Hz do arquivo tem um valor que não é número (NaN ou infinito).");
        }

        if (reason.Contains("not a level in dB", StringComparison.OrdinalIgnoreCase))
        {
            return TargetCurveResult.Refused(
                TargetCurveCodes.NotDb,
                "A segunda coluna do arquivo não é um nível em dB. Exporte a resposta em frequência, não impedância, atraso de grupo ou distorção.");
        }

        if (reason.Contains("fewer than two", StringComparison.OrdinalIgnoreCase))
        {
            return TargetCurveResult.Refused(
                TargetCurveCodes.TooFewPoints, "O arquivo precisa ter pelo menos duas linhas de frequência e nível.");
        }

        return TargetCurveResult.Refused(
            TargetCurveCodes.Unreadable, "O arquivo da curva-alvo não pôde ser lido como resposta em frequência do REW.");
    }

    // One line, no control characters, never the phrase that makes REW's reader refuse the file it is written into.
    private static string CleanName(string? name, string fallback)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return fallback;
        }

        var characters = name.ToCharArray();
        for (int i = 0; i < characters.Length; i++)
        {
            if (char.IsControl(characters[i]))
            {
                characters[i] = ' ';
            }
        }

        string cleaned = new(characters);
        int marker;
        while ((marker = cleaned.IndexOf(ImpulseResponseMarker, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            cleaned = cleaned.Remove(marker, ImpulseResponseMarker.Length);
        }

        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
        return cleaned.Length == 0 ? fallback : cleaned;
    }

    private static bool Same(double a, double b) => Math.Abs(a - b) <= EdgeTolerance * Math.Max(Math.Abs(a), Math.Abs(b));

    private static string Hz(double value) => PtBr.Number(Math.Round(value, 1));
}

/// <summary>A target curve, or the reason it was refused: a stable <see cref="Code"/> and a Portuguese <see cref="Message"/>.</summary>
public sealed record TargetCurveResult(TargetCurve? Curve, string? Code, string? Message)
{
    /// <summary>True when <see cref="Curve"/> holds the target.</summary>
    public bool IsSuccess => Curve is not null;

    internal static TargetCurveResult Success(TargetCurve curve) => new(curve, null, null);

    internal static TargetCurveResult Refused(string code, string message) => new(null, code, message);
}

/// <summary>The stable codes of a refused target curve (Req. 18.2).</summary>
public static class TargetCurveCodes
{
    public const string Empty = "TARGET_EMPTY";
    public const string NonFinite = "TARGET_NON_FINITE";
    public const string IsImpulse = "TARGET_IS_IMPULSE";
    public const string NotDb = "TARGET_NOT_DB";
    public const string NotAscending = "TARGET_NOT_ASCENDING";
    public const string NotPositive = "TARGET_NOT_POSITIVE";
    public const string BadLine = "TARGET_BAD_LINE";
    public const string TooFewPoints = "TARGET_TOO_FEW_POINTS";
    public const string NoAnchor = "TARGET_NO_ANCHOR";
    public const string TooNarrow = "TARGET_TOO_NARROW";
    public const string ParameterOutOfRange = "TARGET_PARAMETER_OUT_OF_RANGE";
    public const string Unreadable = "TARGET_UNREADABLE";
}
