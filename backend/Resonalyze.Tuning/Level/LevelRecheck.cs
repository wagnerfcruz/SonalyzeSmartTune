using Resonalyze.Tuning.Junctions;

namespace Resonalyze.Tuning.Level;

/// <summary>One junction as an evaluator scored it under a set of channel gains.</summary>
/// <param name="Junction">The junction's stable id.</param>
/// <param name="Name">The junction as the user reads it.</param>
/// <param name="Score">Its score; null when it could not be evaluated with these gains.</param>
public sealed record JunctionGainReading(string Junction, string Name, JunctionScore? Score);

/// <summary>Scores every junction of a solution under the given channel gains (Req. 18.7). The wizard implements it over
/// the same functions its solvers rank with, so the recheck cannot disagree with the ranking.</summary>
public interface IJunctionGainEvaluator
{
    /// <summary>One reading per junction, with <paramref name="gainsDbByChannel"/> dialled on the channels.</summary>
    IReadOnlyList<JunctionGainReading> Evaluate(IReadOnlyDictionary<string, double> gainsDbByChannel);
}

/// <summary>One junction before and after the level planner's gains (Req. 18.7, 18.8).</summary>
/// <param name="Junction">The junction's stable id.</param>
/// <param name="Name">The junction as the user reads it.</param>
/// <param name="MarginBeforeOct">The Margin with the gains of before, in octaves; null when it was not read.</param>
/// <param name="MarginAfterOct">The Margin with the new gains, in octaves; null when it was not read.</param>
/// <param name="MedianDipBeforeDb">The median Vale with the gains of before, in dB; null when it was not read.</param>
/// <param name="MedianDipAfterDb">The median Vale with the new gains, in dB; null when it was not read.</param>
/// <param name="MarginDropExceeded">The new gains take more than 0.1 octave off the Margin.</param>
/// <param name="DipBelowLimit">The new gains take the median Vale below −3.5 dB, or make a Vale that was already below
/// the limit worse; false when it was below before and did not get worse. Without a reading of before, the new Vale is
/// below the limit.</param>
public sealed record JunctionRecheck(
    string Junction,
    string Name,
    double? MarginBeforeOct,
    double? MarginAfterOct,
    double? MedianDipBeforeDb,
    double? MedianDipAfterDb,
    bool MarginDropExceeded,
    bool DipBelowLimit);

/// <summary>
/// The junctions rechecked after the gains change (Req. 18.7, 18.8): every junction scored with the gains of before and
/// with the new ones, a Warning with the junction and both values when the Margin drops by more than 0.1 octave or the
/// median Vale is taken below −3.5 dB, and nothing left unsaid when a junction cannot be scored.
/// </summary>
public static class LevelRecheck
{
    /// <summary>The Margin a junction may lose to the new gains (Req. 18.8): the same 0.1 octave the bass junction may
    /// lose to an upper candidate.</summary>
    public const double MarginDropLimitOct = JunctionConstants.BassDropOct;

    /// <summary>The median Vale's limit (Req. 13.8, 18.8).</summary>
    public const double DipLimitDb = JunctionConstants.DipLimitDb;

    /// <summary>A Vale already below the limit gets worse when it falls by more than the method's near tie, 0.1 dB; a fall of
    /// exactly 0.1 dB, up to 1e-9 dB of binary representation, is not worse.</summary>
    public const double DipWorseningDb = JunctionConstants.NearTieLossDb;

    /// <summary>Scores every junction with <paramref name="before"/> and with <paramref name="after"/> dialled and compares
    /// them (<see cref="Compare"/>).</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="InvalidOperationException">The evaluator returned no list.</exception>
    public static IReadOnlyList<JunctionRecheck> Run(
        IJunctionGainEvaluator evaluator,
        IReadOnlyDictionary<string, double> before,
        IReadOnlyDictionary<string, double> after,
        ICollection<WizardMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(messages);
        IReadOnlyList<JunctionGainReading> scoredBefore = evaluator.Evaluate(before) ??
            throw new InvalidOperationException("The junction evaluator returned no readings for the gains of before.");
        IReadOnlyList<JunctionGainReading> scoredAfter = evaluator.Evaluate(after) ??
            throw new InvalidOperationException("The junction evaluator returned no readings for the new gains.");
        return Compare(scoredBefore, scoredAfter, messages);
    }

    /// <summary>
    /// Pairs the readings by junction id and compares them, in ordinal id order. A Margin that drops by more than
    /// <see cref="MarginDropLimitOct"/> is a Warning. A median Vale below <see cref="DipLimitDb"/> is a Warning when it
    /// was above the limit before or fell by more than <see cref="DipWorseningDb"/>, and an Info when it was already below
    /// and did not get worse. A junction without a usable score on either side is a Warning and keeps what was read; when
    /// only the new score is usable, a Vale below the limit is still a Warning.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">A reading is null, has no id, or repeats an id of its own list.</exception>
    public static IReadOnlyList<JunctionRecheck> Compare(
        IReadOnlyList<JunctionGainReading> before,
        IReadOnlyList<JunctionGainReading> after,
        ICollection<WizardMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        Dictionary<string, JunctionGainReading> then = ById(before, nameof(before));
        Dictionary<string, JunctionGainReading> now = ById(after, nameof(after));
        string[] ids = then.Keys.Union(now.Keys, StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();

        var rechecks = new List<JunctionRecheck>(ids.Length);
        foreach (string id in ids)
        {
            then.TryGetValue(id, out JunctionGainReading? old);
            now.TryGetValue(id, out JunctionGainReading? fresh);
            string name = NameOf(fresh) ?? NameOf(old) ?? id;
            (double Margin, double Dip)? x = Usable(old);
            (double Margin, double Dip)? y = Usable(fresh);
            if (x is not { } b || y is not { } a)
            {
                string text = (x, y) switch
                {
                    (null, null) => $"A junção {name} não pôde ser avaliada nem com os ganhos de antes nem com os novos; " +
                                    "confira a Margem e o Vale dela no ajuste fino antes de gravar.",
                    (_, null) => $"A junção {name} não pôde ser reavaliada com os novos ganhos; confira a Margem e o Vale dela " +
                                 "no ajuste fino antes de gravar.",
                    _ => $"A junção {name} não tinha leitura com os ganhos de antes; a mudança da Margem e do Vale não pôde ser medida."
                };
                messages.Add(new WizardMessage(LevelCodes.RecheckUnavailable, WizardMessageSeverity.Warning, text, id));

                // Without a reading of before nothing can be compared, but a Vale below the limit now is still said.
                bool belowNow = y is { } only && only.Dip < DipLimitDb;
                if (belowNow)
                {
                    messages.Add(new WizardMessage(
                        LevelCodes.RecheckDip,
                        WizardMessageSeverity.Warning,
                        $"Com os novos ganhos, o Vale mediano da junção {name} é {LevelPlanner.Db(y!.Value.Dip)} dB, abaixo do " +
                        $"limite de {LevelPlanner.Db(DipLimitDb)} dB.",
                        id));
                }

                rechecks.Add(new JunctionRecheck(id, name, x?.Margin, y?.Margin, x?.Dip, y?.Dip, false, belowNow));
                continue;
            }

            double drop = b.Margin - a.Margin;
            bool marginDrop = drop > MarginDropLimitOct + 1e-9;
            if (marginDrop)
            {
                messages.Add(new WizardMessage(
                    LevelCodes.RecheckMargin,
                    WizardMessageSeverity.Warning,
                    $"Com os novos ganhos, a Margem da junção {name} cai de {Oct(b.Margin)} para {Oct(a.Margin)} oitava, " +
                    $"uma perda de {Oct(drop)} (o limite é {Oct(MarginDropLimitOct)}).",
                    id));
            }

            bool below = a.Dip < DipLimitDb;
            bool crossed = below && b.Dip >= DipLimitDb;
            bool worse = below && a.Dip < b.Dip - DipWorseningDb - 1e-9;
            if (crossed || worse)
            {
                string how = crossed ? "passa de" : "piora de";
                messages.Add(new WizardMessage(
                    LevelCodes.RecheckDip,
                    WizardMessageSeverity.Warning,
                    $"Com os novos ganhos, o Vale mediano da junção {name} {how} {LevelPlanner.Db(b.Dip)} dB para " +
                    $"{LevelPlanner.Db(a.Dip)} dB, abaixo do limite de {LevelPlanner.Db(DipLimitDb)} dB.",
                    id));
            }
            else if (below)
            {
                messages.Add(new WizardMessage(
                    LevelCodes.RecheckDipAlreadyBelow,
                    WizardMessageSeverity.Info,
                    $"O Vale mediano da junção {name} já estava abaixo de {LevelPlanner.Db(DipLimitDb)} dB antes dos novos " +
                    $"ganhos ({LevelPlanner.Db(b.Dip)} dB) e não piorou ({LevelPlanner.Db(a.Dip)} dB).",
                    id));
            }

            rechecks.Add(new JunctionRecheck(id, name, b.Margin, a.Margin, b.Dip, a.Dip, marginDrop, crossed || worse));
        }

        return Array.AsReadOnly(rechecks.ToArray());
    }

    private static Dictionary<string, JunctionGainReading> ById(IReadOnlyList<JunctionGainReading> readings, string name)
    {
        ArgumentNullException.ThrowIfNull(readings, name);
        var byId = new Dictionary<string, JunctionGainReading>(StringComparer.Ordinal);
        foreach (JunctionGainReading? reading in readings)
        {
            if (reading is null || string.IsNullOrWhiteSpace(reading.Junction) || !byId.TryAdd(reading.Junction, reading))
            {
                throw new ArgumentException("Every junction reading needs its own non-empty id.", name);
            }
        }

        return byId;
    }

    private static (double Margin, double Dip)? Usable(JunctionGainReading? reading) =>
        reading?.Score is { } score && double.IsFinite(score.MarginOct) && double.IsFinite(score.MedianDipDb)
            ? (score.MarginOct, score.MedianDipDb)
            : null;

    private static string? NameOf(JunctionGainReading? reading) =>
        string.IsNullOrWhiteSpace(reading?.Name) ? null : reading.Name.Trim();

    private static string Oct(double value) => PtBr.Number(Math.Round(value, 2));
}
