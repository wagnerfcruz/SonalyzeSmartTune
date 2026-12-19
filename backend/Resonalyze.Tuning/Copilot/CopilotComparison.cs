using System.Globalization;

namespace Resonalyze.Tuning.Copilot;

/// <summary>
/// One retained case measured in one mode (T27): the session it came from, the mode, how many hypotheses were confirmed by
/// trial, how many re-measurements it needed, how long it took and what it cost. A case is "resolved" when the trial that
/// followed confirmed its hypothesis; a case nobody confirmed is kept, so a mode that merely talks more never looks better.
/// </summary>
/// <param name="CaseId">The retained case, e.g. a session revision or a fixture name.</param>
/// <param name="Mode">The mode the case was run in.</param>
/// <param name="SessionRevisionId">The session revision the case was run against.</param>
/// <param name="HypothesesStated">How many hypotheses the case produced, the engine's included.</param>
/// <param name="HypothesesConfirmed">How many were confirmed by the trial that followed.</param>
/// <param name="Remeasurements">How many re-measurements the case needed before it was resolved.</param>
/// <param name="ElapsedSeconds">How long the case took, from the context to the accepted opinion, in seconds.</param>
/// <param name="CostUsd">What the case cost in US dollars; 0 for a mode that calls no provider.</param>
/// <param name="Resolved">True when the case ended with a confirmed hypothesis and an accepted adjustment.</param>
public sealed record CopilotComparisonCase(
    string CaseId,
    CopilotMode Mode,
    string SessionRevisionId,
    int HypothesesStated,
    int HypothesesConfirmed,
    int Remeasurements,
    double ElapsedSeconds,
    double CostUsd,
    bool Resolved);

/// <summary>
/// The aggregate of one mode over a set of retained cases (T27): how many cases it resolved, how many hypotheses were
/// confirmed, how many re-measurements and how much time and money each resolved case took. The per-case figures are the
/// ones the roadmap asks for before a second review is adopted; the aggregate is a plain sum and ratio, with no weight.
/// </summary>
/// <param name="Mode">The mode aggregated.</param>
/// <param name="Cases">How many cases the mode ran.</param>
/// <param name="ResolvedCases">How many of them were resolved.</param>
/// <param name="HypothesesStated">How many hypotheses were stated.</param>
/// <param name="HypothesesConfirmed">How many were confirmed.</param>
/// <param name="Remeasurements">How many re-measurements the cases needed, in total.</param>
/// <param name="TotalElapsedSeconds">The total time, in seconds.</param>
/// <param name="TotalCostUsd">The total cost, in US dollars.</param>
public sealed record CopilotModeComparison(
    CopilotMode Mode,
    int Cases,
    int ResolvedCases,
    int HypothesesStated,
    int HypothesesConfirmed,
    int Remeasurements,
    double TotalElapsedSeconds,
    double TotalCostUsd)
{
    /// <summary>The share of stated hypotheses that the trials confirmed, 0 to 1; null when none was stated.</summary>
    public double? ConfirmationRate => HypothesesStated == 0 ? null : (double)HypothesesConfirmed / HypothesesStated;

    /// <summary>The re-measurements per resolved case; null when none was resolved.</summary>
    public double? RemeasurementsPerResolvedCase => ResolvedCases == 0 ? null : (double)Remeasurements / ResolvedCases;

    /// <summary>The time per resolved case, in seconds; null when none was resolved.</summary>
    public double? SecondsPerResolvedCase => ResolvedCases == 0 ? null : TotalElapsedSeconds / ResolvedCases;

    /// <summary>The cost per resolved case, in US dollars; null when none was resolved.</summary>
    public double? CostPerResolvedCaseUsd => ResolvedCases == 0 ? null : TotalCostUsd / ResolvedCases;
}

/// <summary>
/// The comparison of the three modes over the retained cases (T27): the engine alone, the engine with one model and the
/// engine with a reviewer, side by side on confirmed hypotheses, re-measurements, time and cost per resolved case. It is
/// what the roadmap asks to be measured before adopting the second review, and it carries no recommendation of its own.
/// </summary>
/// <param name="Cases">The cases compared, in the order they were recorded.</param>
/// <param name="Modes">The aggregate of each mode, in the modes' own order.</param>
/// <param name="Messages">What the user needs to know about the comparison, in Portuguese.</param>
public sealed record CopilotComparison(
    IReadOnlyList<CopilotComparisonCase> Cases,
    IReadOnlyList<CopilotModeComparison> Modes,
    IReadOnlyList<string> Messages)
{
    /// <summary>The aggregate of <paramref name="mode"/>; null when no case of it was recorded.</summary>
    public CopilotModeComparison? Mode(CopilotMode mode) =>
        Modes.FirstOrDefault(entry => entry.Mode == mode);
}

/// <summary>
/// Builds the mode comparison of the retained cases (T27). It only adds and divides: no weighting, no ranking and no
/// recommendation, so a mode is never favoured by the arithmetic itself. A mode with no case appears with zeros and a
/// message, and its ratios stay null instead of reading as a perfect zero cost.
/// </summary>
public static class CopilotComparisonBuilder
{
    /// <summary>The comparison of <paramref name="cases"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="cases"/> is null.</exception>
    public static CopilotComparison Build(IReadOnlyList<CopilotComparisonCase>? cases)
    {
        var copy = new List<CopilotComparisonCase>(cases?.Count ?? 0);
        if (cases is not null)
        {
            foreach (CopilotComparisonCase item in cases)
            {
                if (item is not null)
                {
                    copy.Add(item);
                }
            }
        }

        var modes = new List<CopilotModeComparison>(3);
        var messages = new List<string>(3);
        foreach (CopilotMode mode in Enum.GetValues<CopilotMode>())
        {
            modes.Add(Aggregate(mode, copy));
            if (copy.All(item => item.Mode != mode))
            {
                messages.Add($"Nenhum caso retido foi medido no modo {CopilotLabels.Mode(mode)}.");
            }
        }

        if (copy.Count == 0)
        {
            messages.Add("Ainda não há casos retidos: registre um caso por modo antes de comparar.");
        }

        return new CopilotComparison(
            Array.AsReadOnly(copy.ToArray()),
            Array.AsReadOnly(modes.ToArray()),
            Array.AsReadOnly(messages.ToArray()));
    }

    private static CopilotModeComparison Aggregate(CopilotMode mode, IReadOnlyList<CopilotComparisonCase> cases)
    {
        int count = 0;
        int resolved = 0;
        int stated = 0;
        int confirmed = 0;
        int remeasurements = 0;
        double seconds = 0.0;
        double cost = 0.0;

        foreach (CopilotComparisonCase item in cases)
        {
            if (item.Mode != mode)
            {
                continue;
            }

            count++;
            resolved += item.Resolved ? 1 : 0;
            stated += Math.Max(0, item.HypothesesStated);
            confirmed += Math.Max(0, item.HypothesesConfirmed);
            remeasurements += Math.Max(0, item.Remeasurements);
            seconds += double.IsFinite(item.ElapsedSeconds) && item.ElapsedSeconds > 0 ? item.ElapsedSeconds : 0.0;
            cost += double.IsFinite(item.CostUsd) && item.CostUsd > 0 ? item.CostUsd : 0.0;
        }

        return new CopilotModeComparison(mode, count, resolved, stated, confirmed, remeasurements, seconds, cost);
    }

    /// <summary>The comparison as a table, one row per mode, for a CLI or a screen; numbers are invariant and the labels
    /// are Portuguese.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="comparison"/> is null.</exception>
    public static string Render(CopilotComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(comparison);

        var text = new System.Text.StringBuilder(512);
        text.AppendLine("Modo | Casos | Resolvidos | Hipóteses confirmadas | Remedições por caso | Tempo por caso (s) | Custo por caso (US$)");
        foreach (CopilotModeComparison mode in comparison.Modes)
        {
            text.Append(CopilotLabels.Mode(mode.Mode)).Append(" | ")
                .Append(Invariant(mode.Cases)).Append(" | ")
                .Append(Invariant(mode.ResolvedCases)).Append(" | ")
                .Append(Invariant(mode.HypothesesConfirmed)).Append('/').Append(Invariant(mode.HypothesesStated)).Append(" | ")
                .Append(Number(mode.RemeasurementsPerResolvedCase)).Append(" | ")
                .Append(Number(mode.SecondsPerResolvedCase)).Append(" | ")
                .Append(Number(mode.CostPerResolvedCaseUsd))
                .AppendLine();
        }

        return text.ToString();
    }

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Number(double? value) =>
        value is { } number && double.IsFinite(number) ? PtBr.Number(number, 2) : "—";
}
