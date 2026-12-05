using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The different-round half of <see cref="CauseSearch"/> (Req. 23.3): a loopback that ran late moves every channel by the
/// same time and leaves every magnitude bit-identical, so the hypothesis is read from the displacement of the sums and
/// credited by the error it removes. It is withdrawn when the microphone's own point explains as much.
/// </summary>
public static partial class CauseSearch
{
    // ---------------------------------------------------------------------------------------------------------------
    // The round's common shift: no magnitude changes, so it is read from the displacement of the sums.
    // ---------------------------------------------------------------------------------------------------------------

    private static void RoundHypothesis(
        VerificationInputs inputs,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        Score baseline,
        ICollection<CauseHypothesis> hypotheses,
        double micExplained)
    {
        // The displacement is read from the sums themselves, which is the only place it exists: the magnitudes agree while the
        // phases are turned by the same amount on every channel (Req. 23.3).
        double baselineMagnitude = VerificationErrorReader.ToDb(baseline.SquaredDb, baseline.Bins);
        var shifts = new List<double>();
        foreach (CauseTarget target in targets)
        {
            PredictedSum? sum = SumPredictor.Sum(inputs.Profile, plants, target.Chains, target.MemberChannelIds, target.PointId);
            if (sum is null)
            {
                continue;
            }

            foreach (JunctionClass junction in target.Bands)
            {
                (double low, double high) = VerificationTolerances.BandOf(junction);
                ErrorReading reading = VerificationErrorReader.Read(sum.Spectrum, target.Measured, low, high);
                if (reading.ArrivalDisplaced && reading.ArrivalDifferenceMs is { } shift)
                {
                    shifts.Add(shift);
                }
            }
        }

        if (shifts.Count == 0)
        {
            return;
        }

        double median = Median(shifts);
        bool displacementProven = Math.Abs(median) > VerificationTolerances.ArrivalToleranceMs;
        if (!displacementProven)
        {
            return;
        }

        // The hypothesis is scored like every other one — by the fraction of the error it removes — but the error it removes
        // is not a magnitude one: a common shift leaves every magnitude bit-identical (|Σ H·e^(−jωΔ)| = |Σ H|), which is the
        // whole reason the round is found from the sums' displacement instead. The fraction the discovery proves is therefore
        // the displacement's own: the phase disagreement this shift explains is exactly the one that made the sums fail, and the
        // residual is what the magnitudes leave behind — which the guard below already holds at the bar.
        //
        // The displacement is the LOOPBACK's, not the channels': another round's interface ran late, so the whole sum moves in
        // time while every channel keeps the delay the sheet dialled. Reading it is why it is never applied as an extra channel
        // delay, which would clamp at 0 ms for a subwoofer already at the floor and lose the shift exactly when it matters most.
        double explained = 1.0;

        // The microphone's own point already reproduces the measurement at least as well: the displacement is a placement,
        // not a round, and the round's hypothesis is withdrawn rather than offered beside a better one.
        if (micExplained >= explained - 1e-9 && micExplained >= MinimumExplained)
        {
            return;
        }

        // A displacement alone is not a different round: a value typed wrong on the DSP also bends the phase, and the shift
        // search will happily find some displacement that lines the two up better. The round's own signature is that the
        // MAGNITUDES already agree — nothing was dialled wrong — and only the time is off. The reading of that magnitude
        // agreement is the baseline's own RMS magnitude error over the same bands; above the bar, the difference is a value,
        // not a round.
        if (!(baselineMagnitude <= VerificationTolerances.ApprovalDb))
        {
            return;
        }

        hypotheses.Add(new CauseHypothesis(
            CauseKind.DifferentRound,
            ChannelId: null,
            Description: $"As somas estão deslocadas em {PtBr.Number(Math.Abs(median), 2)} ms " +
                         $"({(median > 0 ? "a medição chega depois" : "a medição chega antes")}): a captura parece " +
                         "ser de outra rodada, com outra latência de loopback.",
            ExplainedFraction: Math.Clamp(explained, 0.0, 1.0),
            ErrorBeforeDb: baseline.Db,
            ErrorAfterDb: baseline.Db));
    }
}
