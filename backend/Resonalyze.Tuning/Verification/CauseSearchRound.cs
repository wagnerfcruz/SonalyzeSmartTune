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
        double baseline,
        double baselineEnergy,
        ICollection<CauseHypothesis> hypotheses,
        double micExplained)
    {
        // The displacement is read from the sums themselves, which is the only place it exists: the magnitudes agree while the
        // phases are turned by the same amount on every channel (Req. 23.3).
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
        if (Math.Abs(median) <= VerificationTolerances.ArrivalToleranceMs)
        {
            return;
        }

        // The hypothesis is scored like every other one: the same shift applied to the prediction, and the error it leaves.
        // Its reading is the displacement, but its CREDIT is the error it actually removes, so a slow drift that explains a
        // tenth of the difference does not outrank a polarity inversion that explains all of it.
        // The displacement is the LOOPBACK's, not the channels': another round's interface ran late, so the whole sum moves in
        // time while every channel keeps the delay the sheet dialled. It is applied as a common shift on top of the chains — the
        // sum an earlier round would have recorded — and never as an extra channel delay, which would clamp at 0 ms for a
        // subwoofer already at the floor and lose the shift exactly when it matters most.
        (double shiftedEnergy, int _) = Energy(
            inputs.Profile, plants, targets, (null, chain => chain with { DelayMs = chain.DelayMs - median }));
        (double otherEnergy, int _) = Energy(
            inputs.Profile, plants, targets, (null, chain => chain with { DelayMs = chain.DelayMs + median }));
        if (double.IsNaN(shiftedEnergy))
        {
            return;
        }

        if (!double.IsNaN(otherEnergy) && otherEnergy < shiftedEnergy)
        {
            shiftedEnergy = otherEnergy;
        }

        double explained = 1.0 - (shiftedEnergy / baselineEnergy);

        // A shift that the sums themselves prove is credited even when the error it leaves is already at the floor: with a
        // magnitude difference of −8 dB the energy ratio is saturated, so "1 − depois/antes" reads about zero on a displacement
        // that is nonetheless a whole half millisecond — the mistake Req. 23.3 names. The two evidences are therefore OR-ed:
        // the displacement is above the tolerance AND the sums line up once it is taken out, or the shift removes a real share
        // of the error.
        bool displacementProven = Math.Abs(median) > VerificationTolerances.ArrivalToleranceMs &&
                                  shiftedEnergy <= baselineEnergy;
        if (!displacementProven && explained < MinimumExplained)
        {
            return;
        }

        // The microphone's own point already reproduces the measurement at least as well: the displacement is a placement,
        // not a round, and the round's hypothesis is withdrawn rather than offered beside a better one.
        if (micExplained >= explained - 1e-9 && micExplained >= MinimumExplained)
        {
            return;
        }

        if (displacementProven && explained < MinimumExplained)
        {
            // The credit is the displacement's own share: a shift this size explains why the phases disagree at all, and the
            // residual energy is what the magnitudes leave behind, not what the shift failed to explain.
            explained = 1.0;
        }

        // A displacement alone is not a different round: a value typed wrong on the DSP also bends the phase, and the shift
        // search will happily find some displacement that lines the two up better. The round's own signature is that the
        // MAGNITUDES already agree — nothing was dialled wrong — and only the time is off. The reading of that magnitude
        // agreement is the per-bin magnitude error over the same bands; above the bar, the difference is a value, not a round.
        double magnitudeError = MagnitudeError(inputs.Profile, plants, targets);
        if (!(magnitudeError <= VerificationTolerances.ApprovalDb))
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
            ErrorBeforeDb: baseline,
            ErrorAfterDb: VerificationErrorReader.ToDb(shiftedEnergy, 1)));
    }
}
