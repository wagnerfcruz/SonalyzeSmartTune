using FsCheck.Xunit;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Sheets;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Property 45 (Req. 21.3, 25.3): for any candidate and any application request, the candidate is applied if and only if
/// it carries no Salto_de_Ciclo label or the request carries the explicit confirmation; and a refusal explains the skip
/// in Portuguese.
/// </summary>
/// <remarks>
/// The oracle is independent of the resolver: the expectation is computed here from the generated labels and the
/// request's own <c>ConfirmCycleSkip</c>, without asking the resolver what it decided. The skip's explanation is checked
/// against the label's own number of cycles and direction, so a refusal that merely says "confirme" — or that names the
/// wrong count — fails. An applied candidate must come back with the sheet; a refused one must not, so the caller can
/// never export a candidate it was told to confirm.
/// </remarks>
public sealed class CandidateApplicationPropertyTests
{
    // Feature: car-audio-alignment-wizard, Property 45: Confirmação de Salto_de_Ciclo
    // **Validates: Requirements 21.3, 25.3**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(CandidateApplicationGenerators) })]
    public void ACandidateIsAppliedExactlyWhenItHasNoSkipOrTheRequestConfirmsIt(CandidateApplicationCase sample)
    {
        CandidateApplication application = CandidateApplicationResolver.Resolve(
            sample.Solution, sample.Request, sample.Profile, "r1");

        // A candidate the solution does not have is never applied, with or without the confirmation. The generated case
        // says which it is, so the oracle is asserted rather than skipped: a case that stopped generating an unknown id
        // would fail here instead of passing silently. The unknown branch and the known one both assert, so every
        // generated case is checked; none is dropped on the floor.
        if (sample.ExpectedIndex < 0)
        {
            Assert.Null(CandidateApplicationResolver.Find(sample.Solution, sample.Request.CandidateId));
            Assert.False(application.IsApplied);
            Assert.Null(application.Sheet);
            Assert.Equal(CandidateApplicationStatus.CandidateUnavailable, application.Status);
            Assert.False(string.IsNullOrWhiteSpace(application.Message));
        }
        else
        {
            Assert.NotNull(CandidateApplicationResolver.Find(sample.Solution, sample.Request.CandidateId));

            var candidate = sample.Solution.SubCandidates[sample.ExpectedIndex];
            bool labelled = candidate.CycleSkips.Any(skip => skip.IsCycleSkip);
            bool expectedApplied = !labelled || sample.Request.ConfirmCycleSkip;

            Assert.Equal(expectedApplied, application.IsApplied);

            if (expectedApplied)
            {
                Assert.NotNull(application.Sheet);
                Assert.Equal(
                    labelled ? CandidateApplicationStatus.AppliedWithConfirmation : CandidateApplicationStatus.Applied,
                    application.Status);
            }
            else
            {
                Assert.Null(application.Sheet);
                Assert.Equal(CandidateApplicationStatus.ConfirmationRequired, application.Status);

                // The refusal explains the skip in Portuguese, with its own count and direction.
                var label = candidate.CycleSkips.First(skip => skip.IsCycleSkip);
                Assert.Equal(label.Cycles, application.Cycles);
                Assert.Equal(label.SubLate, application.SubLate);
                Assert.Contains("Salto de ciclo", application.Message, StringComparison.Ordinal);
                Assert.Contains(
                    label.Cycles.ToString(System.Globalization.CultureInfo.InvariantCulture), application.Message,
                    StringComparison.Ordinal);
                Assert.Contains(label.SubLate ? "atrasado" : "adiantado", application.Message, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>A candidate with the label is never applied by a request that does not confirm it, and one without the
    /// label never needs the confirmation — the two halves of the "if and only if". Its generator always names a real
    /// candidate; the unknown id is the first property's business.</summary>
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(KnownCandidateApplicationGenerators) })]
    public void TheConfirmationIsNeededExactlyForTheLabelledCandidates(CandidateApplicationCase sample)
    {
        Assert.InRange(sample.ExpectedIndex, 0, sample.Solution.SubCandidates.Count - 1);

        CandidateApplication unconfirmed = CandidateApplicationResolver.Resolve(
            sample.Solution, sample.Request with { ConfirmCycleSkip = false }, sample.Profile, "r1");
        CandidateApplication confirmed = CandidateApplicationResolver.Resolve(
            sample.Solution, sample.Request with { ConfirmCycleSkip = true }, sample.Profile, "r1");

        var candidate = sample.Solution.SubCandidates[sample.ExpectedIndex];
        bool labelled = candidate.CycleSkips.Any(skip => skip.IsCycleSkip);

        Assert.Equal(!labelled, unconfirmed.IsApplied);
        Assert.True(confirmed.IsApplied);
    }

    /// <summary>The resolver is deterministic: the same solution and the same request always give the same status, the
    /// same message and the same sheet, so a user who clicks twice sees the same answer.</summary>
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(CandidateApplicationGenerators) })]
    public void TheSameRequestAlwaysGivesTheSameAnswer(CandidateApplicationCase sample)
    {
        CandidateApplication first = CandidateApplicationResolver.Resolve(
            sample.Solution, sample.Request, sample.Profile, "r1");
        CandidateApplication second = CandidateApplicationResolver.Resolve(
            sample.Solution, sample.Request, sample.Profile, "r1");

        Assert.Equal(first.Status, second.Status);
        Assert.Equal(first.Message, second.Message);
        Assert.Equal(first.Cycles, second.Cycles);
        Assert.Equal(first.SubLate, second.SubLate);
        Assert.Equal(first.Sheet?.Rows, second.Sheet?.Rows);
        Assert.Equal(first.Sheet?.Context.CandidateId, second.Sheet?.Context.CandidateId);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Examples: the skip's own message, and the request naming a candidate by rank or by id.
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ASkipWithTwoCyclesNamesTheCountAndTheDirectionInPortuguese()
    {
        CycleSkip label = SubIntegrationSolver.LabelCycleSkipAt(-28.57, 70.0);

        Assert.True(label.IsCycleSkip);
        Assert.Equal(2, label.Cycles);
        Assert.True(label.SubLate);
        Assert.Contains("2 ciclo(s)", label.Message, StringComparison.Ordinal);
        Assert.Contains("sub atrasado", label.Message, StringComparison.Ordinal);
        Assert.Contains("Confirme", label.Message, StringComparison.Ordinal);
    }
}