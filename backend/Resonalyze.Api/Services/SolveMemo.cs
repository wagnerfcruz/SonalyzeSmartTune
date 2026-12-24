using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Api.Services;

/// <summary>What a solve was asked besides the project itself.</summary>
public sealed record SolveQuestion(
    string RoundId,
    PresetIntent Intent,
    string? PresetConfigVersionId,
    bool IncludeRearFill,
    double SubAdjustDb,
    string? VariantId = null,
    object? Engine = null);

/// <summary>
/// The last solution of the open project. Applying a candidate and exporting the sheet name a candidate of the solution
/// the user is LOOKING at; searching again would cost minutes and could number the candidates differently.
/// </summary>
public sealed class SolveMemo
{
    private readonly object gate = new();
    private (WizardSessionSnapshot Snapshot, SolveQuestion Question, PlannerOptions Options, WizardSolution Solution)? last;

    /// <summary>Returns the remembered solution when nothing it was read from has changed, or runs the search.</summary>
    /// <param name="snapshot">The project the question is asked of.</param>
    /// <param name="question">The question.</param>
    /// <param name="options">The search budget; null accepts a solution found under any budget and searches with the
    /// default one.</param>
    /// <param name="solve">The search.</param>
    public WizardSolution GetOrSolve(
        WizardSessionSnapshot snapshot, SolveQuestion question, PlannerOptions? options, Func<PlannerOptions, WizardSolution> solve)
    {
        lock (gate)
        {
            if (last is { } known && known.Question == question && (options is null || options == known.Options) &&
                SameInputs(known.Snapshot, snapshot))
            {
                return known.Solution;
            }
        }

        PlannerOptions used = options ?? new PlannerOptions();
        WizardSolution solution = solve(used);
        if (solution.Status == SolveStatus.Solved)
        {
            lock (gate)
            {
                last = (snapshot, question, used, solution);
            }
        }

        return solution;
    }

    // The session replaces its values instead of editing them, so identity is enough. Versions and rounds are append-only
    // and the solve names the ones it reads: one appended later, such as the exported sheet's own, changes nothing.
    private static bool SameInputs(WizardSessionSnapshot known, WizardSessionSnapshot now) =>
        ReferenceEquals(known.Car, now.Car) &&
        ReferenceEquals(known.Profile, now.Profile) &&
        ReferenceEquals(known.Target, now.Target) &&
        ReferenceEquals(known.EnvelopeMap, now.EnvelopeMap) &&
        StartsWith(now.ConfigVersions, known.ConfigVersions) &&
        StartsWith(now.Rounds, known.Rounds) &&
        now.Variants.SequenceEqual(known.Variants, ReferenceEqualityComparer.Instance) &&
        now.Captures.SequenceEqual(known.Captures, ReferenceEqualityComparer.Instance);

    private static bool StartsWith(IReadOnlyList<object> now, IReadOnlyList<object> known) =>
        now.Count >= known.Count && now.Take(known.Count).SequenceEqual(known, ReferenceEqualityComparer.Instance);
}
