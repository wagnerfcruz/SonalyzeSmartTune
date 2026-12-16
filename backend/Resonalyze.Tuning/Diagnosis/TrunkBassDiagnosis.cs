using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Diagnosis;

/// <summary>Why the bass localizes at the trunk, as the diagnosis reports it (Req. 19.14).</summary>
public enum DiagnosisLocation
{
    /// <summary>The junction's own metrics predict a robust null at the seat: the sum is in phase where it matters. This is
    /// a PREDICTION and is the most the engine may ever state.</summary>
    RobustJunctionPredicted = 0,

    /// <summary>The user's own listening report, tied to the configuration being evaluated, says the bass localizes in
    /// front. Only this evidence — never a prediction — may state a confirmed frontal localization.</summary>
    FrontalConfirmedByListening = 1,

    /// <summary>Neither the metrics nor a listening report decides it.</summary>
    Undetermined = 2
}

/// <summary>One measured harmonic component (Req. 19.14): its order, the fundamental it was measured at and the frequency
/// it irradiates, n·f, in Hz. THD aggregates orders and so cannot name either frequency; only a per-order reading can.</summary>
/// <param name="Order">The harmonic order n, from 2.</param>
/// <param name="FundamentalHz">The fundamental f the component was measured at, in Hz.</param>
/// <param name="IrradiatedHz">The frequency the component irradiates, n·f, in Hz.</param>
/// <param name="RatioPercent">The component's amplitude as a percentage of the fundamental.</param>
public sealed record HarmonicTone(int Order, double FundamentalHz, double IrradiatedHz, double RatioPercent);

/// <summary>The stable English codes of the diagnosis's causes (Req. 19). The text the user reads is in Portuguese.</summary>
public static class DiagnosisCause
{
    /// <summary>No check fired: the diagnosis lists the values it verified instead (Req. 19.13).</summary>
    public const string NoCauseFound = "NO_CAUSE_FOUND";

    /// <summary>Not one check could be read: the run verified nothing, so it may not claim that no cause was found
    /// (Req. 19.13). A missing reading is never a clean pass.</summary>
    public const string NotVerified = "NOT_VERIFIED";

    /// <summary>A subsonic filter is active and was never declared (Req. 19.10).</summary>
    public const string SubsonicUndeclared = "SUBSONIC_UNDECLARED";

    /// <summary>The current configuration sits a whole number of cycles from a better candidate (Req. 19.2).</summary>
    public const string CycleSkip = "CYCLE_SKIP";

    /// <summary>The worst-case Largura_30 is too narrow (Req. 19.3).</summary>
    public const string NarrowWidth = "NARROW_WIDTH";

    /// <summary>The subwoofer is too loud over the levelled target (Req. 19.4).</summary>
    public const string SubLevel = "SUB_LEVEL";

    /// <summary>The subwoofer leaks into the midbass's own band (Req. 19.5).</summary>
    public const string SubLeak = "SUB_LEAK";

    /// <summary>HD2 or THD passes the limit: localizable distortion content (Req. 19.6).</summary>
    public const string Distortion = "DISTORTION";

    /// <summary>HD4 + HD5 pass the limit: possible panel or trunk vibration (Req. 19.7).</summary>
    public const string Vibration = "VIBRATION";

    /// <summary>The raw midbass is too far below the target in some third-octave band (Req. 19.8).</summary>
    public const string MidbassSupport = "MIDBASS_SUPPORT";

    /// <summary>The midbass is cut too hard between 130 and 250 Hz (Req. 19.9).</summary>
    public const string MidbassCut = "MIDBASS_CUT";
}

/// <summary>One finding of the diagnosis (Req. 19.11, 19.12).</summary>
/// <param name="Cause">The stable English code of the cause.</param>
/// <param name="Priority">The cause's rank in the design's fixed order; lower is more urgent.</param>
/// <param name="Severity">How far past its limit the cause sits, on a 0–100 scale; higher is worse and decides ties inside
/// one priority.</param>
/// <param name="Title">The finding as the user reads it, in Portuguese.</param>
/// <param name="Detail">The measured values behind the finding, in Portuguese.</param>
/// <param name="Action">The concrete action to take, with the numbers to dial, in Portuguese; never empty.</param>
/// <param name="Harmonics">The measured harmonic components behind a distortion or vibration finding, each with its
/// fundamental and the frequency it irradiates; empty for every other cause.</param>
public sealed record DiagnosisFinding(
    string Cause,
    int Priority,
    double Severity,
    string Title,
    string Detail,
    string Action,
    IReadOnlyList<HarmonicTone> Harmonics)
{
    /// <summary>A finding that carries no harmonic annotation.</summary>
    public static DiagnosisFinding WithoutHarmonics(
        string cause, int priority, double severity, string title, string detail, string action) =>
        new(cause, priority, severity, title, detail, action, Array.Empty<HarmonicTone>());
}

/// <summary>The three numbers the diagnosis reads from a junction candidate (Req. 19.2, 19.3): its front's delay, its
/// worst-case Largura_30 and the crossing the cycle skip is counted at. A slim view on purpose, so the diagnosis can be
/// fed by the solver, by the fine-tune evaluator or by a test without either.</summary>
/// <param name="FrontShiftMs">The front's delay relative to the sub, in ms; the sub sits at 0.</param>
/// <param name="WorstWidthOct">The worst-case Largura_30, in octaves; NaN when it was not read.</param>
/// <param name="CrossingHz">The measured acoustic crossing, in Hz; NaN when the ways do not cross.</param>
/// <param name="SubInvert">The polarity the subwoofer is dialled with on this configuration. Two configurations of
/// OPPOSITE polarity are not one cycle apart: their sums differ by 180°, and a delay that closes a whole period between
/// them says nothing about the car (Req. 14.5). A caller that does not state it is read as non-inverted, which is the
/// sheet's own default.</param>
public sealed record DiagnosisCandidate(
    double FrontShiftMs, double WorstWidthOct, double CrossingHz, bool SubInvert = false)
{
    /// <summary>The view of a solved candidate.</summary>
    public static DiagnosisCandidate From(SubCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return new DiagnosisCandidate(
            candidate.FrontShiftMs, candidate.WorstWidthOct, candidate.CrossingHz, candidate.SubInvert);
    }
}

/// <summary>What the diagnosis reads (design C6). Every reading is taken by the caller from the project's own captures and
/// the engine's own services, so the diagnosis never re-derives a metric another view already published.</summary>
/// <param name="Current">The candidate the configuration being evaluated produces; null when the round cannot be solved.</param>
/// <param name="Best">The solver's best candidate for the same junction; null when it could not solve.</param>
/// <param name="Leak">The subwoofer's leak into the midbass's band, read for the current configuration.</param>
/// <param name="SubLevelOverTargetDb">The subwoofer's level over the LEVELLED target in 30–80 Hz, in dB; null without data.</param>
/// <param name="Distortion">The subwoofer's measured harmonics; null when it was not analysed.</param>
/// <param name="SubsonicWarning">The forgotten-subsonic detector's finding, in Portuguese; null when it did not fire.</param>
/// <param name="SubsonicSlopeDbPerOctave">The slope the detector measured between 12 and 20 Hz, in dB/oct; null when unread.</param>
/// <param name="ResidualGroupDelayMs">The residual group delay of the worst side, in ms; NaN when unavailable (Req. 19.14).</param>
/// <param name="ResidualGroupDelayReason">Why the residual group delay is unavailable, in Portuguese; null when it is.</param>
/// <param name="MaxDelayMs">The profile's delay ceiling, in ms; null when the caller has no profile. With
/// <paramref name="FrontDelayMs"/> it gives the DSP's spare delay — the budget a delay action spends, which is a different
/// number from the junction's residual group delay.</param>
/// <param name="FrontDelayMs">The delay the front's channels already dial, in ms; null when unknown.</param>
/// <param name="MidbassRawDb">The midbass's RAW response, before its own filters, on the bass grid, in dB.</param>
/// <param name="TargetDb">The target curve on the same grid, in dB; null where it has no value.</param>
/// <param name="MidbassFilteredDb">The midbass's response through the chain the configuration dials, on the same grid, in
/// dB; null where it has no value. The 130–250 Hz check reads this, never the raw response.</param>
/// <param name="Location">Whether the frontal localization is a prediction or is confirmed by listening (Req. 19.14).</param>
/// <param name="MidbassHighPassOnlyDb">The midbass's response through its HIGH-PASS alone, without the candidate's low-pass,
/// on the same grid. The 130–250 Hz check reads this when it is supplied: the low-pass's own skirt is the crossover doing
/// its job, not a cut, and charging it to the warning made a valid LR24 at 250 Hz look like a gutted midbass. Null falls back
/// to <paramref name="MidbassFilteredDb"/>, which is the old behaviour for a caller that has only the full chain.</param>
public sealed record DiagnosisInputs(
    DiagnosisCandidate? Current,
    DiagnosisCandidate? Best,
    LeakReading? Leak,
    double? SubLevelOverTargetDb,
    DistortionRecord? Distortion,
    string? SubsonicWarning,
    double? SubsonicSlopeDbPerOctave,
    double ResidualGroupDelayMs,
    string? ResidualGroupDelayReason,
    IReadOnlyList<CurveValue> MidbassRawDb,
    IReadOnlyList<double?> TargetDb,
    IReadOnlyList<CurveValue> MidbassFilteredDb,
    DiagnosisLocation Location = DiagnosisLocation.Undetermined,
    double? MaxDelayMs = null,
    double? FrontDelayMs = null,
    IReadOnlyList<CurveValue>? MidbassHighPassOnlyDb = null);

/// <summary>
/// The trunk-bass diagnosis (Diagnóstico_Grave_Traseiro, Req. 19, design C6): it runs the nine checks of Req. 19.1 over the
/// readings the caller took from the project, orders the findings by the design's fixed priority and then by severity
/// (Req. 19.12), and gives each one a concrete action carrying the numbers to dial (Req. 19.11). When nothing fires it says
/// so and lists the values it verified (Req. 19.13). A frontal localization is only ever CONFIRMED by a listening report
/// tied to the evaluated configuration; the metrics alone can predict a robust junction and no more (Req. 19.14).
/// </summary>
public static class TrunkBassDiagnosis
{
    /// <summary>The Largura_30 below which the junction is too narrow, in octaves (Req. 19.3).</summary>
    public const double NarrowWidthOct = 1.0;

    /// <summary>How far above the levelled target the subwoofer may sit in 30–80 Hz, in dB (Req. 19.4).</summary>
    public const double SubLevelLimitDb = 3.0;

    /// <summary>How far below the levelled target the raw midbass may fall in a third-octave band, in dB (Req. 19.8).</summary>
    public const double MidbassSupportLimitDb = 6.0;

    /// <summary>How far below the levelled target the filtered midbass may fall between 130 and 250 Hz, in dB (Req. 19.9).</summary>
    public const double MidbassCutLimitDb = 3.0;

    /// <summary>How many checks Req. 19.1 defines, and therefore how many a complete run could read. The terminal states
    /// name it, so "0 de 9" and "9 de 9" are factual counts and never a bare reassurance.</summary>
    public const int CheckCount = 9;

    /// <summary>The HD2 or THD above which the distortion is localizable content, in percent (Req. 19.6).</summary>
    public const double DistortionLimitPercent = 10.0;

    /// <summary>The HD4 + HD5 above which the diagnosis suspects vibration, in percent (Req. 19.7).</summary>
    public const double VibrationLimitPercent = 1.0;

    /// <summary>The band the subwoofer's level is read in, in Hz (Req. 19.4).</summary>
    public static (double Lo, double Hi) SubLevelBand => (30.0, 80.0);

    /// <summary>The band the target is levelled on, in Hz (Req. 19.4, 19.8, 19.9).</summary>
    public static (double Lo, double Hi) LevellingBand => (300.0, 3_000.0);

    /// <summary>The band the distortion is read in, in Hz (Req. 19.6).</summary>
    public static (double Lo, double Hi) DistortionBand => (40.0, 100.0);

    /// <summary>The band the vibration is read in, in Hz (Req. 19.7).</summary>
    public static (double Lo, double Hi) VibrationBand => (30.0, 100.0);

    /// <summary>How far a bin of the levelling band may sit below the response's own plateau and still count as flat, in
    /// dB. Below it the band is a ramp, and the plateau — not the ramp's median — is the level reference (Req. 19.4, 19.8,
    /// 19.9). The same 3 dB the planner's 130–250 Hz warning uses (Req. 15.9).</summary>
    public const double PlateauToleranceDb = 3.0;

    /// <summary>The band the midbass's raw support is read in, in Hz (Req. 19.8).</summary>
    public static (double Lo, double Hi) MidbassSupportBand => (60.0, 250.0);

    /// <summary>The band the excessive cut is read in, in Hz (Req. 19.9).</summary>
    public static (double Lo, double Hi) MidbassCutBand => (130.0, 250.0);

    /// <summary>The design's fixed priority of each cause (Req. 19.12). <see cref="DiagnosisCause.NoCauseFound"/> sorts
    /// last, so a clean run never displaces a real finding.</summary>
    public static IReadOnlyDictionary<string, int> Priorities { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        [DiagnosisCause.SubsonicUndeclared] = 1,
        [DiagnosisCause.CycleSkip] = 2,
        [DiagnosisCause.NarrowWidth] = 3,
        [DiagnosisCause.SubLevel] = 4,
        [DiagnosisCause.SubLeak] = 5,
        [DiagnosisCause.Distortion] = 6,
        [DiagnosisCause.Vibration] = 7,
        [DiagnosisCause.MidbassSupport] = 8,
        [DiagnosisCause.MidbassCut] = 9,
        [DiagnosisCause.NotVerified] = 10,
        [DiagnosisCause.NoCauseFound] = 11
    };

    /// <summary>
    /// The design's own ordering of the findings (Req. 19.12, Property 37): by priority ascending, then by severity
    /// descending, then by the cause's ordinal code so the answer never depends on the order the checks ran in. Exposed so
    /// the property test exercises the diagnosis's own rule rather than a copy of it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="findings"/> is null.</exception>
    public static IReadOnlyList<DiagnosisFinding> Sort(IEnumerable<DiagnosisFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var ordered = findings.ToArray();
        Array.Sort(ordered, Compare);
        return Array.AsReadOnly(ordered);
    }

    /// <summary>The design's comparison of two findings (Req. 19.12): priority, then the worse severity, then the code.</summary>
    public static int Compare(DiagnosisFinding left, DiagnosisFinding right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        int byPriority = left.Priority.CompareTo(right.Priority);
        if (byPriority != 0)
        {
            return byPriority;
        }

        int bySeverity = right.Severity.CompareTo(left.Severity);
        return bySeverity != 0 ? bySeverity : string.CompareOrdinal(left.Cause, right.Cause);
    }

    /// <summary>
    /// Runs every check of Req. 19.1 and returns the findings, ordered (Req. 19.12). A check whose reading is missing is
    /// skipped, never reported as a pass; the clean case lists only the values that were actually verified (Req. 19.13).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="inputs"/> is null.</exception>
    public static IReadOnlyList<DiagnosisFinding> Run(DiagnosisInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        var findings = new List<DiagnosisFinding>(9);
        var log = new CheckLog();

        // Req. 19.14: the residual group delay of the junction, reported whatever the checks find. It is a MEASUREMENT of
        // the phase at the crossing — not the DSP's spare delay — so it is never printed as a budget the front could spend.
        // An unavailable reading is stated as such; a NaN never reaches the text as "NaN ms".
        string residual = double.IsFinite(inputs.ResidualGroupDelayMs)
            ? $"atraso de grupo residual da junção de {PtBr.Number(inputs.ResidualGroupDelayMs, 2)} ms"
            : inputs.ResidualGroupDelayReason is { Length: > 0 } reason
                ? $"atraso de grupo residual da junção indisponível ({reason})"
                : "atraso de grupo residual da junção indisponível";
        log.Verified.Add(residual);

        // The DSP's own spare delay is a DIFFERENT number — the ceiling minus the front's current delay — and it is the one
        // a delay action spends. It is reported separately, and only when the caller supplied both halves.
        if (inputs.MaxDelayMs is { } ceiling && inputs.FrontDelayMs is { } front)
        {
            double slack = ceiling - front;
            log.Verified.Add(double.IsFinite(slack)
                ? $"folga de delay no DSP de {PtBr.Number(Math.Max(0.0, slack), 2)} ms " +
                  $"(teto de {PtBr.Number(ceiling, 2)} ms menos {PtBr.Number(front, 2)} ms já usados pela frente)"
                : "folga de delay no DSP indisponível");
        }

        CheckSubsonic(inputs, findings, log);
        CheckCycleSkip(inputs, findings, log);
        CheckWidth(inputs, findings, log);
        CheckSubLevel(inputs, findings, log);
        CheckLeak(inputs, findings, log);
        CheckDistortion(inputs, findings, log);
        CheckVibration(inputs, findings, log);
        CheckMidbassSupport(inputs, findings, log);
        CheckMidbassCut(inputs, findings, log);

        if (findings.Count == 0)
        {
            // Req. 19.13: a run that could not read a single check has verified nothing, so it may not claim that no cause
            // was found — the absence of a reading is reported as such, never as a clean pass.
            if (log.Read == 0)
            {
                findings.Add(DiagnosisFinding.WithoutHarmonics(
                    DiagnosisCause.NotVerified,
                    Priorities[DiagnosisCause.NotVerified],
                    0.0,
                    "Não foi possível verificar o diagnóstico do grave.",
                    "Nenhuma das verificações do diagnóstico pôde ser lida para esta configuração: " +
                    string.Join("; ", log.Verified) + ". " + LocationStatement(inputs),
                    $"0 de {PtBr.Number(CheckCount)} verificações concluídas: sem leitura não há como afirmar que o grave " +
                    "está correto. Refaça as capturas com referência de loopback."));
            }
            else
            {
                // Req. 19.11: even the clean case carries a number to act on — the number of checks that really ran, and
                // the DSP's spare delay, which is the budget every delay action would spend from. The junction's residual
                // group delay is a measurement of the phase, not a budget, so it is never offered as one.
                string budget = inputs.MaxDelayMs is { } maxDelay && inputs.FrontDelayMs is { } frontDelay &&
                                double.IsFinite(maxDelay - frontDelay)
                    ? $"com {PtBr.Number(Math.Max(0.0, maxDelay - frontDelay), 2)} ms de folga de delay no DSP para a frente"
                    : "sem folga de delay medida no DSP para a frente";
                findings.Add(DiagnosisFinding.WithoutHarmonics(
                    DiagnosisCause.NoCauseFound,
                    Priorities[DiagnosisCause.NoCauseFound],
                    0.0,
                    "Nenhuma causa encontrada para o grave localizar no porta-malas.",
                    "Valores verificados: " + string.Join("; ", log.Verified) + ". " + LocationStatement(inputs),
                    $"{PtBr.Number(log.Read)} de {PtBr.Number(CheckCount)} verificações concluídas sem causa, {budget}: " +
                    "confirme o resultado com uma escuta na configuração avaliada."));
            }
        }

        return Sort(findings);
    }

    // What the run read: the values it verified, in Portuguese, and how many CHECKS it could actually evaluate. The
    // residual delay is always listed but is not a check, so a run with no junction, no leak, no distortion and no
    // midbass curves has Read == 0 and cannot claim a clean pass (Req. 19.13).
    private sealed class CheckLog
    {
        public List<string> Verified { get; } = new(9);

        public int Read { get; set; }
    }

    /// <summary>
    /// The localization state of the evaluated configuration, in Portuguese (Req. 19.14). A frontal localization is only
    /// ever CONFIRMED by a listening report tied to the configuration being evaluated; the metrics alone can predict a
    /// robust junction and no more, so a prediction never claims the ear's evidence.
    /// </summary>
    public static string LocationStatement(DiagnosisInputs inputs) => inputs.Location switch
    {
        DiagnosisLocation.FrontalConfirmedByListening =>
            "Localização frontal confirmada por escuta nesta configuração.",
        DiagnosisLocation.RobustJunctionPredicted =>
            "A junção prevista é robusta no ponto de escuta; isto é uma previsão, não uma confirmação por escuta.",
        _ => "Nem a junção prevista nem um relato de escuta decide onde o grave localiza."
    };

    // ---------------------------------------------------------------------------------------------------------------
    // The nine checks of Req. 19.1, in the design's own priority order
    // ---------------------------------------------------------------------------------------------------------------

    private static void CheckSubsonic(DiagnosisInputs inputs, List<DiagnosisFinding> findings, CheckLog log)
    {
        // Req. 19.10: a subsonic nobody declared is a precondition and outranks every other cause.
        if (string.IsNullOrWhiteSpace(inputs.SubsonicWarning))
        {
            if (inputs.SubsonicSlopeDbPerOctave is { } slope && double.IsFinite(slope))
            {
                log.Read++;
                log.Verified.Add($"inclinação do sub entre 12 e 20 Hz de {PtBr.Number(slope, 1)} dB/oct");
            }

            return;
        }

        log.Read++;

        string slopeText = inputs.SubsonicSlopeDbPerOctave is { } value && double.IsFinite(value)
            ? $" A inclinação medida entre 12 e 20 Hz é de {PtBr.Number(value, 1)} dB/oct."
            : string.Empty;
        findings.Add(DiagnosisFinding.WithoutHarmonics(
            DiagnosisCause.SubsonicUndeclared,
            Priorities[DiagnosisCause.SubsonicUndeclared],
            Severity(20.0, 0.0),
            "Subsônico ativo e não declarado.",
            "O detector de subsônico disparou para o canal do subwoofer." + slopeText,
            "Corrija a pré-condição antes dos demais achados: confira o passa-altas do sub no DSP e declare o filtro " +
            $"na configuração. O detector trata como subsônico não declarado uma inclinação acima de " +
            $"{PtBr.Number(ForgottenSubsonicDetector.WarningSlopeDbPerOctave, 0)} dB/oct entre " +
            $"{PtBr.Number(ForgottenSubsonicDetector.LowHz, 0)} e {PtBr.Number(ForgottenSubsonicDetector.HighHz, 0)} Hz."));
    }

    private static void CheckCycleSkip(DiagnosisInputs inputs, List<DiagnosisFinding> findings, CheckLog log)
    {
        if (inputs.Current is not { } current || inputs.Best is not { } best)
        {
            return;
        }

        // The period a cycle is counted in is the LEADER's own measured crossing — the candidate the label is stated
        // against — never the current configuration's. The two configurations cross at different frequencies, and dividing
        // the same delay by the current one's period labels a car that is not the one being compared: a leader crossing at
        // 80 Hz (12.5 ms per cycle) against a current one at 50 Hz turns a whole cycle into 0.63 of one and the finding
        // disappears.
        if (!double.IsFinite(current.FrontShiftMs) || !double.IsFinite(best.FrontShiftMs) ||
            !double.IsFinite(best.CrossingHz))
        {
            return;
        }

        log.Read++;

        // Two configurations of OPPOSITE polarity are not one cycle apart: their sums differ by 180°, and a delay that
        // closes a whole period between them is a comparison of two different junctions. There is no label at all in that
        // case, not even "no cycle skip" — the check was not applicable.
        if (current.SubInvert != best.SubInvert)
        {
            log.Verified.Add(
                "a polaridade do subwoofer difere entre a configuração atual e o melhor candidato, então o salto de ciclo " +
                "não é comparável");
            return;
        }

        // Δτ = τ_atual − τ_melhor, in the design's own sense: a NEGATIVE difference means the current front is EARLIER than
        // the best one, so its sub is LATE (Req. 14.5).
        double deltaMs = current.FrontShiftMs - best.FrontShiftMs;
        CycleSkip skip = SubIntegrationSolver.LabelCycleSkipAt(deltaMs, best.CrossingHz);
        if (!skip.IsCycleSkip)
        {
            log.Verified.Add($"o atraso da frente atual difere do melhor candidato em {PtBr.Number(deltaMs, 2)} ms, " +
                             "fora de um salto de ciclo inteiro");
            return;
        }

        // Req. 19.2, 19.11: the number of cycles and the delay to APPLY on the front, which is the correction — the
        // distance from the current shift to the better candidate's, never the candidate's absolute shift (that one is
        // stated on top of the front channels' own delays and would be a number the user cannot dial as-is). When the
        // better candidate's front is EARLIER than the current one the action is a REDUCTION: telling the user to "delay"
        // would send them the wrong way by a whole cycle.
        double correctionMs = best.FrontShiftMs - current.FrontShiftMs;
        double pathCm = Math.Abs(correctionMs) * DeviceGrid.SpeedOfSoundMetersPerSecond / 10.0;
        string direction = skip.SubLate ? "o sub está atrasado" : "o sub está adiantado";
        string action = correctionMs < 0.0
            ? $"Reduza o atraso de toda a frente em {PtBr.Number(Math.Abs(correctionMs), 2)} ms " +
              $"({PtBr.Number(pathCm, 1)} cm de caminho a menos), " +
              $"corrigindo o salto de {PtBr.Number(skip.Cycles)} ciclo(s)."
            : $"Atrase toda a frente em {PtBr.Number(correctionMs, 2)} ms " +
              $"({PtBr.Number(pathCm, 1)} cm de caminho), " +
              $"corrigindo o salto de {PtBr.Number(skip.Cycles)} ciclo(s).";
        findings.Add(DiagnosisFinding.WithoutHarmonics(
            DiagnosisCause.CycleSkip,
            Priorities[DiagnosisCause.CycleSkip],
            Severity(Math.Abs(deltaMs), 1.0),
            $"A configuração atual está a {PtBr.Number(skip.Cycles)} ciclo(s) do melhor candidato.",
            $"Na frequência de cruzamento do melhor candidato, de {PtBr.Number(best.CrossingHz)} Hz, o período de um ciclo " +
            $"é de {PtBr.Number(1000.0 / best.CrossingHz, 2)} ms e a diferença de atraso é de {PtBr.Number(deltaMs, 2)} ms: " +
            $"{direction} em relação ao melhor candidato.",
            action));
    }

    private static void CheckWidth(DiagnosisInputs inputs, List<DiagnosisFinding> findings, CheckLog log)
    {
        if (inputs.Current is not { } current)
        {
            return;
        }

        double width = current.WorstWidthOct;
        if (!double.IsFinite(width))
        {
            return;
        }

        log.Read++;

        if (!(width < NarrowWidthOct))
        {
            log.Verified.Add($"Largura_30 de pior caso de {PtBr.Number(width, 3)} oitava (limite de " +
                             $"{PtBr.Number(NarrowWidthOct, 1)} oitava)");
            return;
        }

        // Req. 19.3: the current width and the best candidate's, so the user sees what the junction is worth.
        string bestText = inputs.Best is { } best && double.IsFinite(best.WorstWidthOct)
            ? $" O melhor candidato entrega {PtBr.Number(best.WorstWidthOct, 3)} oitava."
            : string.Empty;
        double deficit = NarrowWidthOct - width;
        findings.Add(DiagnosisFinding.WithoutHarmonics(
            DiagnosisCause.NarrowWidth,
            Priorities[DiagnosisCause.NarrowWidth],
            Severity(deficit, 0.2),
            "A Largura_30 da junção do grave está estreita.",
            $"A Largura_30 de pior caso da configuração atual é de {PtBr.Number(width, 3)} oitava, abaixo de " +
            $"{PtBr.Number(NarrowWidthOct, 1)} oitava." + bestText,
            $"Reveja o crossover do grave para recuperar {PtBr.Number(deficit, 3)} oitava de Largura_30 e volte a " +
            "avaliar a junção."));
    }

    private static void CheckSubLevel(DiagnosisInputs inputs, List<DiagnosisFinding> findings, CheckLog log)
    {
        if (inputs.SubLevelOverTargetDb is not { } excess || !double.IsFinite(excess))
        {
            return;
        }

        log.Read++;

        if (!(excess > SubLevelLimitDb))
        {
            log.Verified.Add($"nível do sub entre 30 e 80 Hz de {PtBr.Number(excess, 1)} dB sobre a curva-alvo nivelada " +
                             $"(limite de {PtBr.Number(SubLevelLimitDb, 1)} dB)");
            return;
        }

        // Req. 19.4: the excess and the cut that puts the sub back on the target. The device is cut-only, so the cut is
        // what the sub's own channel dials.
        double cut = excess;
        findings.Add(DiagnosisFinding.WithoutHarmonics(
            DiagnosisCause.SubLevel,
            Priorities[DiagnosisCause.SubLevel],
            Severity(excess - SubLevelLimitDb, 1.0),
            "O subwoofer está alto demais entre 30 e 80 Hz.",
            $"O nível do sub fica {PtBr.Number(excess, 1)} dB acima da curva-alvo nivelada entre 300 Hz e 3 kHz, " +
            $"acima do limite de {PtBr.Number(SubLevelLimitDb, 1)} dB.",
            $"Corte o ganho do sub em {PtBr.Number(cut, 1)} dB para devolvê-lo à curva-alvo."));
    }

    private static void CheckLeak(DiagnosisInputs inputs, List<DiagnosisFinding> findings, CheckLog log)
    {
        if (inputs.Leak is not { } leak)
        {
            return;
        }

        // A reading the solver could not take carries no verdict: it is not a pass, and it is not a check that was read.
        if (!double.IsFinite(leak.PointDb))
        {
            return;
        }

        log.Read++;

        if (!leak.Leaks)
        {
            log.Verified.Add($"vazamento do sub uma oitava acima do corte de {PtBr.Number(leak.PointDb, 1)} dB " +
                             $"(limite de {PtBr.Number(JunctionConstants.LeakDb, 1)} dB)");
            return;
        }

        // Req. 19.5: the measured leak and the low-pass that would hold the sub below the midbass's band. The anchor is
        // the frequency the reading was actually taken at, in Hz — never the dimensionless factor k.
        double anchor = double.IsFinite(leak.AnchorHz) ? leak.AnchorHz : 100.0;
        double suggestedHz = Math.Max(40.0, Math.Round(anchor / 2.0));
        string worst = double.IsFinite(leak.WorstBandDb)
            ? $" e de {PtBr.Number(leak.WorstBandDb, 1)} dB no pior bin em {PtBr.Number(anchor)} Hz"
            : string.Empty;
        findings.Add(DiagnosisFinding.WithoutHarmonics(
            DiagnosisCause.SubLeak,
            Priorities[DiagnosisCause.SubLeak],
            Severity(double.IsFinite(leak.PointDb) ? leak.PointDb - JunctionConstants.LeakDb : 6.0, 1.0),
            "O subwoofer vaza para a banda do midbass.",
            $"O sub fica a {PtBr.Number(leak.PointDb, 1)} dB uma oitava acima do corte" + worst +
            $", acima do limite de {PtBr.Number(JunctionConstants.LeakDb, 1)} dB.",
            $"Adianta o passa-baixas do sub para cerca de {PtBr.Number(suggestedHz)} Hz e confira o vazamento de novo."));
    }

    private static IReadOnlyList<HarmonicTone> CheckDistortion(
        DiagnosisInputs inputs, List<DiagnosisFinding> findings, CheckLog log)
    {
        if (inputs.Distortion is not { } distortion)
        {
            return Array.Empty<HarmonicTone>();
        }

        // Req. 19.6: HD2 or THD above 10 % between 40 and 100 Hz is content the ear can localize, because a harmonic at
        // n·f lands where the sub has no fundamental to hide it.
        IReadOnlyList<HarmonicTone> hd2 = HarmonicsOf(distortion, 2, DistortionBand);
        double worstHd2 = WorstRatio(hd2);
        double? worstThd = WorstThd(distortion, DistortionBand);
        if (hd2.Count == 0 && worstThd is null)
        {
            return Array.Empty<HarmonicTone>();
        }

        log.Read++;

        if (!(worstHd2 > DistortionLimitPercent) && !(worstThd > DistortionLimitPercent))
        {
            if (worstThd is { } thd && double.IsFinite(thd))
            {
                log.Verified.Add($"THD do sub entre 40 e 100 Hz de {PtBr.Number(thd, 1)} % " +
                                 $"(limite de {PtBr.Number(DistortionLimitPercent, 0)} %)");
            }

            return hd2;
        }

        double thdValue = worstThd ?? 0.0;
        double severity = Math.Max(worstHd2, thdValue) - DistortionLimitPercent;

        // Req. 19.14: THD aggregates orders and names no frequency, so a THD that passes the limit WITHOUT HD2 passing it
        // still has to report the orders that were actually measured — each with its fundamental f and the frequency it
        // irradiates, n·f. Reporting nothing there would leave the user with a percentage and no way to act on it.
        IReadOnlyList<HarmonicTone> reported = worstHd2 > DistortionLimitPercent
            ? hd2
            : MeasuredHarmonics(distortion, DistortionBand);
        string detail = $"Entre 40 e 100 Hz o sub mede HD2 de {PtBr.Number(worstHd2, 1)} % e THD de " +
                        $"{PtBr.Number(thdValue, 1)} %, acima do limite de " +
                        $"{PtBr.Number(DistortionLimitPercent, 0)} %.";
        if (reported.Count > 0)
        {
            HarmonicTone tone = Loudest(reported);
            detail += $" O harmônico de ordem {tone.Order} medido em {PtBr.Number(tone.FundamentalHz)} Hz irradia em " +
                      $"{PtBr.Number(tone.IrradiatedHz)} Hz, uma frequência que o ouvido localiza na frente.";
            if (reported.Count > 1)
            {
                detail += " Ordens medidas: " + DescribeHarmonics(reported) + ".";
            }
        }

        findings.Add(new DiagnosisFinding(
            DiagnosisCause.Distortion,
            Priorities[DiagnosisCause.Distortion],
            Severity(severity, 1.0),
            "O subwoofer distorce na banda do grave.",
            detail,
            "Reduza o nível do sub até a distorção cair abaixo de " +
            $"{PtBr.Number(DistortionLimitPercent, 0)} % e confira o recorte do grave antes de ouvir de novo.",
            reported));

        return hd2;
    }

    // Every harmonic order the record actually measured inside the band, each with its fundamental and the frequency it
    // irradiates (Req. 19.14). THD alone names neither, so this is what a THD-only finding reports.
    private static IReadOnlyList<HarmonicTone> MeasuredHarmonics(DistortionRecord distortion, (double Lo, double Hi) band)
    {
        var tones = new List<HarmonicTone>();
        foreach (int order in distortion.HarmonicRatio.Keys.OrderBy(order => order))
        {
            tones.AddRange(HarmonicsOf(distortion, order, band));
        }

        return Array.AsReadOnly(tones.ToArray());
    }

    // "ordem 3 em 50 Hz irradia 150 Hz; ordem 4 em 50 Hz irradia 200 Hz", in Portuguese.
    private static string DescribeHarmonics(IReadOnlyList<HarmonicTone> tones)
    {
        var parts = new List<string>(tones.Count);
        foreach (HarmonicTone tone in tones)
        {
            parts.Add($"ordem {tone.Order} em {PtBr.Number(tone.FundamentalHz)} Hz irradia " +
                      $"{PtBr.Number(tone.IrradiatedHz)} Hz ({PtBr.Number(tone.RatioPercent, 1)} %)");
        }

        return string.Join("; ", parts);
    }

    private static IReadOnlyList<HarmonicTone> CheckVibration(
        DiagnosisInputs inputs, List<DiagnosisFinding> findings, CheckLog log)
    {
        if (inputs.Distortion is not { } distortion)
        {
            return Array.Empty<HarmonicTone>();
        }

        // Req. 19.7: the ENERGY of the 4th and 5th harmonics, as a percentage of the fundamental, above 1 % between 30 and
        // 100 Hz. High orders at those fundamentals irradiate at 120–500 Hz, right where a panel or the trunk lid sings.
        //
        // The sum is taken PER FUNDAMENTAL, never across the band: HD4 at 40 Hz and HD4 at 80 Hz are two different drive
        // frequencies, and adding their percentages would invent an energy no single tone ever produced. The worst
        // fundamental is the one the finding reports, and the one the action's numbers refer to.
        IReadOnlyList<HarmonicTone> orders = HarmonicsOf(distortion, 4, VibrationBand)
            .Concat(HarmonicsOf(distortion, 5, VibrationBand))
            .ToArray();
        if (orders.Count == 0)
        {
            return Array.Empty<HarmonicTone>();
        }

        log.Read++;

        (double Total, IReadOnlyList<HarmonicTone> Tones) worst = WorstPerFundamental(orders);
        double total = worst.Total;
        if (!(total > VibrationLimitPercent))
        {
            log.Verified.Add($"HD4 + HD5 do sub entre 30 e 100 Hz de {PtBr.Number(total, 2)} % " +
                             $"(limite de {PtBr.Number(VibrationLimitPercent, 0)} %)");
            return orders;
        }

        var harmonics = worst.Tones.ToArray();
        Array.Sort(harmonics, (left, right) => right.RatioPercent.CompareTo(left.RatioPercent));
        HarmonicTone loudest = harmonics[0];
        findings.Add(new DiagnosisFinding(
            DiagnosisCause.Vibration,
            Priorities[DiagnosisCause.Vibration],
            Severity(total - VibrationLimitPercent, 1.0),
            "Harmônicos altos do sub indicam possível vibração.",
            $"Entre 30 e 100 Hz a energia de HD4 e HD5 do sub soma {PtBr.Number(total, 2)} % da fundamental de " +
            $"{PtBr.Number(loudest.FundamentalHz)} Hz, acima de {PtBr.Number(VibrationLimitPercent, 0)} %. " +
            $"O componente mais forte é o de ordem {loudest.Order}, medido em {PtBr.Number(loudest.FundamentalHz)} Hz " +
            $"e irradiando em {PtBr.Number(loudest.IrradiatedHz)} Hz.",
            "Inspecione o porta-malas: painéis, tampa e sobrapiso soltos. Harmônicos de ordem alta nessa banda são " +
            $"vibração de carroceria, não distorção do alto-falante. A energia de HD4 + HD5 precisa cair " +
            $"{PtBr.Number(total - VibrationLimitPercent, 2)} % para voltar ao limite de " +
            $"{PtBr.Number(VibrationLimitPercent, 0)} %.",
            harmonics));

        return orders;
    }

    // The fundamental whose HD4 + HD5 is the largest, with the tones that make it up. Ties keep the lower fundamental, so
    // the answer never depends on the order the record lists its bins in.
    private static (double Total, IReadOnlyList<HarmonicTone> Tones) WorstPerFundamental(
        IReadOnlyList<HarmonicTone> tones)
    {
        var byFundamental = new SortedDictionary<double, List<HarmonicTone>>();
        foreach (HarmonicTone tone in tones)
        {
            if (!byFundamental.TryGetValue(tone.FundamentalHz, out List<HarmonicTone>? group))
            {
                group = new List<HarmonicTone>(2);
                byFundamental[tone.FundamentalHz] = group;
            }

            group.Add(tone);
        }

        double worstTotal = 0.0;
        IReadOnlyList<HarmonicTone> worstTones = Array.Empty<HarmonicTone>();
        foreach (List<HarmonicTone> group in byFundamental.Values)
        {
            double total = TotalRatio(group);
            if (total > worstTotal)
            {
                worstTotal = total;
                worstTones = Array.AsReadOnly(group.ToArray());
            }
        }

        return (worstTotal, worstTones);
    }

    private static void CheckMidbassSupport(DiagnosisInputs inputs, List<DiagnosisFinding> findings, CheckLog log)
    {
        // Req. 19.8: the RAW midbass, before its own filters, more than 6 dB below the levelled target in some
        // third-octave band between 60 and 250 Hz. A midbass that never had the energy cannot support the sub's handover.
        ThirdOctaveReading reading = WorstThirdOctaveDeficit(
            inputs.MidbassRawDb, inputs.TargetDb, MidbassSupportBand, LevellingBand, MidbassSupportLimitDb);

        // A response that is finite but whose target has no value in the band compares NOTHING, and a check that compared
        // nothing is not a check that passed: it is not counted as read and it claims no coverage (Req. 19.13).
        if (reading.BandsCompared == 0)
        {
            return;
        }

        log.Read++;

        if (!reading.HasDeficit)
        {
            log.Verified.Add("o midbass bruto cobre a curva-alvo nivelada entre 60 e 250 Hz dentro de " +
                             $"{PtBr.Number(MidbassSupportLimitDb, 1)} dB");
            return;
        }

        findings.Add(DiagnosisFinding.WithoutHarmonics(
            DiagnosisCause.MidbassSupport,
            Priorities[DiagnosisCause.MidbassSupport],
            Severity(reading.Deficit - MidbassSupportLimitDb, 1.0),
            "O midbass não sustenta o grave entre 60 e 250 Hz.",
            $"Na banda de {PtBr.Number(reading.Band)} Hz o midbass bruto fica {PtBr.Number(reading.Deficit, 1)} dB " +
            $"abaixo da curva-alvo nivelada, acima do limite de {PtBr.Number(MidbassSupportLimitDb, 1)} dB.",
            $"Levante o suporte do midbass na banda de {PtBr.Number(reading.Band)} Hz em " +
            $"{PtBr.Number(reading.Deficit - MidbassSupportLimitDb, 1)} dB antes de adiantar o corte do sub."));
    }

    private static void CheckMidbassCut(DiagnosisInputs inputs, List<DiagnosisFinding> findings, CheckLog log)
    {
        // Req. 19.9: the FILTERED midbass, through the chain the configuration dials, more than 3 dB below the levelled target
        // between 130 and 250 Hz. This is the cut the DSP itself applies, not a driver that cannot reach the band.
        //
        // The reading is taken WITHOUT the candidate's low-pass when the caller supplied that response: the low-pass's own
        // skirt (an LR24 at 250 Hz is −3 dB at 250 Hz and −12 dB at 183 Hz by design) is the crossover doing its job, and
        // charging it to this check made a perfectly valid crossover read as a gutted midbass. The full filtered response is
        // still what the other readings use.
        IReadOnlyList<CurveValue> cutResponse = inputs.MidbassHighPassOnlyDb ?? inputs.MidbassFilteredDb;
        ThirdOctaveReading reading = WorstThirdOctaveDeficit(
            cutResponse, inputs.TargetDb, MidbassCutBand, LevellingBand, MidbassCutLimitDb);

        // Same rule as the raw check: a comparison that never happened is neither a pass nor a read (Req. 19.13).
        if (reading.BandsCompared == 0)
        {
            return;
        }

        log.Read++;

        if (!reading.HasDeficit)
        {
            log.Verified.Add("o midbass filtrado cobre a curva-alvo nivelada entre 130 e 250 Hz dentro de " +
                             $"{PtBr.Number(MidbassCutLimitDb, 1)} dB");
            return;
        }

        // The high-pass that gives the band back: below the band's own lower edge, on the device's frequency step.
        double suggestedHz = Math.Max(40.0, Math.Round(reading.Band / 2.0));
        findings.Add(DiagnosisFinding.WithoutHarmonics(
            DiagnosisCause.MidbassCut,
            Priorities[DiagnosisCause.MidbassCut],
            Severity(reading.Deficit - MidbassCutLimitDb, 1.0),
            "O midbass está cortado demais entre 130 e 250 Hz.",
            $"Na banda de {PtBr.Number(reading.Band)} Hz o midbass filtrado fica {PtBr.Number(reading.Deficit, 1)} dB " +
            $"abaixo da curva-alvo nivelada, acima do limite de {PtBr.Number(MidbassCutLimitDb, 1)} dB.",
            $"Adianta o passa-altas do midbass para cerca de {PtBr.Number(suggestedHz)} Hz para devolver a banda de " +
            $"{PtBr.Number(reading.Band)} Hz."));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Readings
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The levelled target: the target curve shifted by the median offset the midbass's own passband sits at over
    /// the levelling band, so a uniformly loud or quiet car is not read as a shape (Req. 19.8, 19.9).</summary>
    public static double? LevelledTargetAt(IReadOnlyList<CurveValue> response, IReadOnlyList<double?> target, double hz)
    {
        double? raw = ValueAt(response, hz);
        if (raw is null)
        {
            return null;
        }

        double? targetDb = TargetAt(response, target, hz);
        if (targetDb is null)
        {
            return null;
        }

        double offset = LevellingOffsetDb(response, target, LevellingBand);
        return double.IsFinite(offset) ? targetDb.Value + offset : null;
    }

    /// <summary>
    /// The offset between the response and the target over the levelling band, in dB; NaN when the band carries no finite
    /// reading — an unmeasured level is never a 0 dB one. The band's own median
    /// is the reference UNLESS the band sits entirely on a ramp — a midbass low-passed at 250 Hz has nothing flat between
    /// 300 Hz and 3 kHz, and levelling on that ramp's median reads the ramp itself as a cut. When no bin of the band comes
    /// within <see cref="PlateauToleranceDb"/> of the response's own plateau, the plateau is the passband the driver really
    /// has. This is the same guard <see cref="CrossoverPlanner.MidbassTooCut"/> applies (Req. 15.9), so the diagnosis and
    /// the planner cannot disagree about what "levelled" means.
    /// </summary>
    public static double LevellingOffsetDb(
        IReadOnlyList<CurveValue> response, IReadOnlyList<double?> target, (double Lo, double Hi) band)
    {
        var offsets = new List<double>();
        var whole = new List<double>();
        for (int i = 0; i < response.Count && i < target.Count; i++)
        {
            if (!response[i].HasValue || target[i] is not { } value)
            {
                continue;
            }

            double offset = response[i].Y!.Value - value;
            if (!double.IsFinite(offset))
            {
                continue;
            }

            whole.Add(offset);
            double hz = response[i].X;
            if (hz >= band.Lo && hz <= band.Hi)
            {
                offsets.Add(offset);
            }
        }

        // Not a single bin of the levelling band carries a finite reading: the offset was not measured, and returning 0 dB
        // would level the whole comparison against a level the capture never had. NaN says "unavailable", and it reaches
        // the sub-level reading as such — the excess is then null instead of a number levelled against nothing (Req. 19.4).
        if (offsets.Count == 0 || whole.Count == 0)
        {
            return double.NaN;
        }

        // The plateau: the response's own passband level, read as a high percentile so a single peak does not set it.
        var sorted = whole.ToArray();
        Array.Sort(sorted);
        double plateau = sorted[(int)Math.Min(sorted.Length - 1, Math.Floor(sorted.Length * 0.9))];

        // The band's own level is used only when some bin of it really reaches the plateau. The MAXIMUM is what tests that,
        // not the median: a narrow PEQ cut inside the band drags the median down while the rest of the band is untouched, and
        // reading that as "the band is on a ramp" would level the whole comparison against the cut and hide it — the sub-level
        // check would then stop seeing a cut the user dialled. A band that really sits on a low-pass's ramp has no bin near
        // the plateau at all, which is the case this guard exists for.
        double bandMax = double.NegativeInfinity;
        foreach (double offset in offsets)
        {
            if (offset > bandMax)
            {
                bandMax = offset;
            }
        }

        return bandMax >= plateau - PlateauToleranceDb ? Median(offsets) : plateau;
    }

    /// <summary>The response's value at <paramref name="hz"/>, interpolated linearly in log frequency; null in a gap.</summary>
    public static double? ValueAt(IReadOnlyList<CurveValue> response, double hz)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (!(hz > 0.0))
        {
            return null;
        }

        int above = -1;
        for (int i = 0; i < response.Count; i++)
        {
            if (!response[i].HasValue)
            {
                continue;
            }

            if (response[i].X == hz)
            {
                return response[i].Y;
            }

            if (response[i].X > hz)
            {
                above = i;
                break;
            }
        }

        if (above <= 0)
        {
            return null;
        }

        CurveValue lower = response[above - 1];
        CurveValue upper = response[above];
        if (!lower.HasValue || !upper.HasValue || !(lower.X > 0.0) || !(upper.X > lower.X))
        {
            return null;
        }

        double span = Math.Log(upper.X) - Math.Log(lower.X);
        if (!(span > 0.0))
        {
            return null;
        }

        return lower.Y!.Value + (Math.Log(hz) - Math.Log(lower.X)) / span * (upper.Y!.Value - lower.Y!.Value);
    }

    private static double? TargetAt(IReadOnlyList<CurveValue> response, IReadOnlyList<double?> target, double hz)
    {
        for (int i = 0; i < response.Count && i < target.Count; i++)
        {
            if (response[i].X == hz)
            {
                return target[i] is { } value && double.IsFinite(value) ? value : null;
            }
        }

        return null;
    }

    // The outcome of a third-octave comparison. It distinguishes the three cases the caller must not conflate: the
    // comparison never happened (no band had a finite response AND target pair), it happened and every band was inside the
    // limit, or it happened and some band fell past it. Reporting the first as the second is how a curve nobody could
    // compare turns into a claim of coverage (Req. 19.13).
    private readonly record struct ThirdOctaveReading(int BandsCompared, bool HasDeficit, double Band, double Deficit);

    // The worst third-octave deficit of a response against the levelled target inside the band. The bands are the design's
    // own ladder: centres a third of an octave apart from the band's lower edge, plus one closing band centred on its upper
    // edge, each read as the 2^(±1/6) window around its centre. A band counts as COMPARED only when it holds at least one
    // finite deviation; a band with no pair contributes neither a deficit nor a coverage claim.
    private static ThirdOctaveReading WorstThirdOctaveDeficit(
        IReadOnlyList<CurveValue> response, IReadOnlyList<double?> target, (double Lo, double Hi) band,
        (double Lo, double Hi) levelling, double limitDb)
    {
        if (response.Count == 0)
        {
            return default;
        }

        double offset = LevellingOffsetDb(response, target, levelling);
        if (!double.IsFinite(offset))
        {
            // The levelling band carries no reading, so nothing in this band can be compared against a level: the check was
            // not performed, and it says so instead of reporting every band as inside the limit.
            return default;
        }

        int compared = 0;
        bool hasDeficit = false;
        double worst = 0.0;
        double worstBand = double.NaN;
        foreach ((double low, double high) in ThirdOctaveBands(band.Lo, band.Hi))
        {
            var deviations = new List<double>();
            double centre = Math.Sqrt(low * high);
            for (int i = 0; i < response.Count && i < target.Count; i++)
            {
                double hz = response[i].X;
                if (hz < low || hz > high || !response[i].HasValue || target[i] is not { } value)
                {
                    continue;
                }

                double deviation = response[i].Y!.Value - (value + offset);
                if (double.IsFinite(deviation))
                {
                    deviations.Add(deviation);
                }
            }

            if (deviations.Count == 0)
            {
                continue;
            }

            compared++;
            double median = Median(deviations);
            double deficit = -median;
            if (deficit > limitDb && (!hasDeficit || deficit > worst))
            {
                hasDeficit = true;
                worst = deficit;
                worstBand = centre;
            }
        }

        return new ThirdOctaveReading(compared, hasDeficit, worstBand, hasDeficit ? worst : 0.0);
    }

    private static IEnumerable<(double Low, double High)> ThirdOctaveBands(double lowHz, double highHz)
    {
        if (!(highHz > lowHz) || !(lowHz > 0.0))
        {
            yield break;
        }

        double ratio = Math.Pow(2.0, 1.0 / 3.0);
        double sixth = Math.Pow(2.0, 1.0 / 6.0);
        double center = lowHz;
        int guard = 0;
        while (center < highHz - 1e-9 && guard++ < 64)
        {
            double low = Math.Max(center / sixth, lowHz);
            double high = center * sixth;
            if (high > low)
            {
                yield return (low, high);
            }

            center *= ratio;
        }

        double closingLow = highHz / sixth;
        if (closingLow < highHz)
        {
            yield return (closingLow, highHz * sixth);
        }
    }

    // The measured harmonics of ONE order inside a band, each annotated with its fundamental and the frequency it
    // irradiates, n·f, in Hz (Req. 19.14). A bin without a reliable reading is skipped, never read as silence.
    private static IReadOnlyList<HarmonicTone> HarmonicsOf(DistortionRecord distortion, int order, (double Lo, double Hi) band)
    {
        if (!distortion.HarmonicRatio.TryGetValue(order, out double?[]? ratios) || ratios is null)
        {
            return Array.Empty<HarmonicTone>();
        }

        var tones = new List<HarmonicTone>();
        for (int i = 0; i < distortion.FrequenciesHz.Length && i < ratios.Length; i++)
        {
            double fundamental = distortion.FrequenciesHz[i];
            double? ratio = ratios[i];
            if (fundamental < band.Lo || fundamental > band.Hi || ratio is not { } value || !double.IsFinite(value))
            {
                continue;
            }

            tones.Add(new HarmonicTone(
                order,
                fundamental,
                order * fundamental,
                100.0 * value));
        }

        return Array.AsReadOnly(tones.ToArray());
    }

    private static double WorstRatio(IReadOnlyList<HarmonicTone> tones)
    {
        double worst = 0.0;
        foreach (HarmonicTone tone in tones)
        {
            if (tone.RatioPercent > worst)
            {
                worst = tone.RatioPercent;
            }
        }

        return worst;
    }

    private static double TotalRatio(IReadOnlyList<HarmonicTone> tones)
    {
        double total = 0.0;
        foreach (HarmonicTone tone in tones)
        {
            total += tone.RatioPercent;
        }

        return total;
    }

    private static HarmonicTone Loudest(IReadOnlyList<HarmonicTone> tones)
    {
        HarmonicTone loudest = tones[0];
        foreach (HarmonicTone tone in tones)
        {
            if (tone.RatioPercent > loudest.RatioPercent)
            {
                loudest = tone;
            }
        }

        return loudest;
    }

    private static double? WorstThd(DistortionRecord distortion, (double Lo, double Hi) band)
    {
        double worst = double.NaN;
        for (int i = 0; i < distortion.FrequenciesHz.Length && i < distortion.ThdRatio.Length; i++)
        {
            double hz = distortion.FrequenciesHz[i];
            if (hz < band.Lo || hz > band.Hi || distortion.ThdRatio[i] is not { } value || !double.IsFinite(value))
            {
                continue;
            }

            double percent = 100.0 * value;
            worst = double.IsNaN(worst) ? percent : Math.Max(worst, percent);
        }

        return double.IsNaN(worst) ? null : worst;
    }

    // A severity on a 0–100 scale: how far past its own limit the cause sits, saturating at 100. A cause at its limit is
    // 0 and a cause far past it never outranks a higher priority, so the tie-break stays inside one priority only.
    private static double Severity(double excess, double scale) =>
        Math.Max(0.0, Math.Min(100.0, excess / Math.Max(1e-9, scale) * 10.0));

    private static double Median(List<double> values)
    {
        var sorted = values.ToArray();
        Array.Sort(sorted);
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : 0.5 * (sorted[middle - 1] + sorted[middle]);
    }
}
