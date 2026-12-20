using System.Globalization;

namespace Resonalyze.Tuning.Review;

/// <summary>
/// One retained case's contribution to the benchmark (T30): the decision, its verdict, whether a remeasurement was
/// needed, and how long the trial took. It is derived from the record alone, so the benchmark never needs the captures.
/// </summary>
/// <param name="DecisionId">The decision's id.</param>
/// <param name="Verdict">The verdict it carries.</param>
/// <param name="Divergence">"Calculation", "Criterion" or null when the engines agreed.</param>
/// <param name="ErringEngine">The engine the trial refuted; null when none.</param>
/// <param name="ChangedDecision">True when the verdict recommends a candidate other than the one under trial.</param>
/// <param name="BenefitConfirmed">True when the change was confirmed by the measurement or the levelled listening.</param>
/// <param name="Remeasurements">How many steps were measured more than once.</param>
/// <param name="DurationMinutes">How long the trial took, from opening to verdict, in minutes; null while open.</param>
public sealed record GuidedDecisionCase(
    string DecisionId,
    GuidedVerdict Verdict,
    string? Divergence,
    GuidedEngine? ErringEngine,
    bool ChangedDecision,
    bool BenefitConfirmed,
    int Remeasurements,
    double? DurationMinutes);

/// <summary>
/// The retained cases' aggregate (T30): the numbers the roadmap asks for before deciding whether to extend the reviewer
/// to other junctions or to the EQ — how many divergences revealed an engine error, how many decisions changed with a
/// confirmed benefit, how many tied, how many were inconclusive, the total time and the remeasurements.
/// </summary>
/// <param name="Cases">One entry per retained case, in the order they were given.</param>
/// <param name="EngineErrorsRevealed">How many trials showed one engine's prediction failing the measured sum.</param>
/// <param name="ChangesConfirmed">How many decisions changed with the benefit confirmed.</param>
/// <param name="Kept">How many kept the original candidate with the evidence behind it.</param>
/// <param name="Ties">How many ended in a tie.</param>
/// <param name="Inconclusive">How many lacked the evidence to decide.</param>
/// <param name="Pending">How many are still open.</param>
/// <param name="TrialsNeeded">How many cases needed a discriminating trial at all.</param>
/// <param name="Remeasurements">The total number of steps measured more than once.</param>
/// <param name="TotalMinutes">The total time of the finalized cases, in minutes.</param>
/// <param name="MeanMinutes">The mean time of the finalized cases, in minutes; null when none is finalized.</param>
public sealed record GuidedDecisionSummary(
    IReadOnlyList<GuidedDecisionCase> Cases,
    int EngineErrorsRevealed,
    int ChangesConfirmed,
    int Kept,
    int Ties,
    int Inconclusive,
    int Pending,
    int TrialsNeeded,
    int Remeasurements,
    double TotalMinutes,
    double? MeanMinutes)
{
    /// <summary>
    /// True when the reviewer earned its place on the retained cases: at least one engine error was revealed OR at least
    /// one change was confirmed with a benefit, AND the decided cases outnumber the inconclusive ones. A reviewer that
    /// only produces ties and inconclusive verdicts has not shown that it changes the operator's answer.
    /// </summary>
    public bool WorthExtending =>
        (EngineErrorsRevealed > 0 || ChangesConfirmed > 0) && Cases.Count > 0 && Inconclusive * 2 < Cases.Count;

    /// <summary>The summary in Portuguese, as the operator reads it.</summary>
    public string Conclusion
    {
        get
        {
            if (Cases.Count == 0)
            {
                return "Nenhum caso reservado foi registrado ainda: não há como decidir se vale estender o revisor.";
            }

            string verdict = WorthExtending
                ? "O revisor mudou a resposta em casos reais com benefício confirmado: vale estendê-lo a outras junções."
                : "O revisor ainda não mudou a resposta em casos reais o bastante para justificar estendê-lo.";
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Em {Cases.Count} caso(s) reservado(s): {EngineErrorsRevealed} divergência(s) revelaram erro de um motor, " +
                $"{ChangesConfirmed} mudança(s) confirmada(s) com benefício, {Kept} candidato(s) atual(is) mantido(s), " +
                $"{Ties} empate(s), {Inconclusive} inconclusivo(s) e {Pending} em aberto. O tempo total foi de " +
                $"{PtBr.Number(TotalMinutes, 1)} min e houve {Remeasurements} remedição(ões). {verdict}");
        }
    }
}

/// <summary>
/// The retained cases' aggregator (T30): it counts, over the decisions reserved for validation, what the trial
/// produced. It reads only the records, so the same project always yields the same summary.
/// </summary>
public static class GuidedDecisionBenchmark
{
    /// <summary>Aggregates <paramref name="records"/>.</summary>
    /// <param name="records">The retained decisions; an empty list is a valid, empty benchmark.</param>
    /// <exception cref="ArgumentNullException"><paramref name="records"/> is null.</exception>
    public static GuidedDecisionSummary Summarize(IEnumerable<GuidedDecisionRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        var cases = new List<GuidedDecisionCase>();
        int engineErrors = 0;
        int changes = 0;
        int kept = 0;
        int ties = 0;
        int inconclusive = 0;
        int pending = 0;
        int trials = 0;
        int remeasurements = 0;
        double totalMinutes = 0.0;
        int finalized = 0;

        foreach (GuidedDecisionRecord record in records)
        {
            ArgumentNullException.ThrowIfNull(record);

            int redone = RemeasurementsOf(record);
            remeasurements += redone;

            GuidedVerdict verdict = record.Verdict;
            GuidedEngine? erring = record.Outcome?.ErringEngine;
            bool changed = verdict is GuidedVerdict.ConfirmedChange or GuidedVerdict.RevealedEngineError &&
                           record.Outcome?.RecommendedCandidateKey is { } recommended &&
                           !string.Equals(recommended, record.CandidateKey, StringComparison.Ordinal);
            bool benefit = verdict == GuidedVerdict.ConfirmedChange;
            double? duration = record.FinalizedUtc is { } finalizedUtc
                ? Math.Max(0.0, (finalizedUtc - record.CreatedUtc).TotalMinutes)
                : null;

            if (duration is { } minutes)
            {
                totalMinutes += minutes;
                finalized++;
            }

            if (record.Plan.TrialNeeded)
            {
                trials++;
            }

            switch (verdict)
            {
                case GuidedVerdict.Pending:
                    pending++;
                    break;
                case GuidedVerdict.RevealedEngineError:
                    engineErrors++;
                    break;
                case GuidedVerdict.ConfirmedChange:
                    changes++;
                    break;
                case GuidedVerdict.KeptOriginal:
                    kept++;
                    break;
                case GuidedVerdict.Tie:
                    ties++;
                    break;
                case GuidedVerdict.Inconclusive:
                    inconclusive++;
                    break;
            }

            cases.Add(new GuidedDecisionCase(
                record.Id,
                verdict,
                record.Predictions.Divergence,
                erring,
                changed,
                benefit,
                redone,
                duration));
        }

        return new GuidedDecisionSummary(
            Array.AsReadOnly(cases.ToArray()),
            engineErrors,
            changes,
            kept,
            ties,
            inconclusive,
            pending,
            trials,
            remeasurements,
            totalMinutes,
            finalized > 0 ? totalMinutes / finalized : null);
    }

    /// <summary>How many of the decision's steps carry more than one measurement.</summary>
    /// <param name="record">The decision.</param>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is null.</exception>
    public static int RemeasurementsOf(GuidedDecisionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (GuidedMeasurement measurement in record.Measurements)
        {
            counts[measurement.StepId] = counts.TryGetValue(measurement.StepId, out int count) ? count + 1 : 1;
        }

        int redone = 0;
        foreach (int count in counts.Values)
        {
            if (count > 1)
            {
                redone++;
            }
        }

        return redone;
    }
}