using System.Numerics;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The different-round half of <see cref="CauseSearch"/> (Req. 23.3): a loopback that ran late moves every channel by the
/// same time and leaves every magnitude bit-identical, so the hypothesis is read from the displacement of the sums and
/// credited by the COMPLEX error it removes. It is withdrawn when the microphone's own point explains as much.
/// </summary>
public static partial class CauseSearch
{
    /// <summary>
    /// The fraction of the complex error a common shift must remove for the different-round hypothesis to be offered. A pure
    /// round delay under agreeing magnitudes removes nearly all of it (the measurement is the prediction times e^(−jωΔt)), so
    /// a genuine round reads at 1; a constant 180° inversion leaves a residual no linear phase can subtract, and a value typed
    /// wrong leaves more still. The bar sits between the two, so the round is named only when the displacement really is the
    /// whole story.
    /// </summary>
    public const double RoundExplainedFloor = 0.70;

    // ---------------------------------------------------------------------------------------------------------------
    // The round's common shift: no magnitude changes, so it is read from the displacement of the sums.
    // ---------------------------------------------------------------------------------------------------------------

    private static void RoundHypothesis(
        VerificationInputs inputs,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        double baselineMagnitudeDb,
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
                ErrorReading reading = VerificationErrorReader.Read(sum.Spectrum, target.Measured, low, high, inputs.FrameworkDb);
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

        // A displacement alone is not a different round: a value typed wrong on the DSP also bends the phase, and the shift
        // search will happily find some displacement that lines the two up better. The round's own signature is that the
        // MAGNITUDES already agree — nothing was dialled wrong — and only the time is off. The reading of that magnitude
        // agreement is the baseline's own RMS magnitude error over the same bands; above the bar, the difference is a value,
        // not a round. At the floor (0,0 dB) it agrees perfectly, which is the strongest form of this signature and exactly
        // the case this comparison must NOT short-circuit.
        if (!(baselineMagnitudeDb <= VerificationTolerances.ApprovalDb))
        {
            return;
        }

        // The credit is the fraction of the COMPLEX error the displacement actually removes, measured here and never assumed:
        // a phantom shift that only lined the magnitudes up would leave the complex error where it was, and a polarity
        // inversion in the bass turns the phase by a CONSTANT π — which no −ωτ can subtract — so it must not be credited as a
        // round either. The shift is compared over the same bins and on the same per-bin relative scale the search uses, once
        // with and once without it, so the fraction means "how much of the complex disagreement this shift took away".
        if (!TryShiftCredit(inputs.Profile, plants, targets, median, inputs.FrameworkDb, out double explained))
        {
            return;
        }

        // A pure common delay under agreeing magnitudes collapses almost ALL of the complex error — the measured sum is the
        // predicted one times e^(−jωΔt) — so a genuine round reads near 1. A constant 180° inversion, by contrast, leaves a
        // residual the linear phase cannot take away (measured: about a third), and a value typed wrong leaves more. The bar
        // is therefore the ROUND's own signature, not the generic "explains something": below it the displacement is a
        // by-product of another mistake, and offering it as a different round would name the wrong cause.
        if (!(explained >= RoundExplainedFloor))
        {
            return;
        }

        // The microphone's own point already reproduces the measurement at least as well: the displacement is a placement,
        // not a round, and the round's hypothesis is withdrawn rather than offered beside a better one.
        if (micExplained >= explained - 1e-9 && micExplained >= MinimumExplained)
        {
            return;
        }

        // The displacement is the LOOPBACK's, not the channels': another round's interface ran late, so the whole sum moves in
        // time while every channel keeps the delay the sheet dialled. Reading it is why it is never applied as an extra channel
        // delay, which would clamp at 0 ms for a subwoofer already at the floor and lose the shift exactly when it matters most.
        hypotheses.Add(new CauseHypothesis(
            CauseKind.DifferentRound,
            ChannelId: null,
            Description: $"As somas estão deslocadas em {PtBr.Number(Math.Abs(median), 2)} ms " +
                         $"({(median > 0 ? "a medição chega depois" : "a medição chega antes")}): a captura parece " +
                         "ser de outra rodada, com outra latência de loopback.",
            ExplainedFraction: Math.Clamp(explained, 0.0, 1.0),
            ErrorBeforeDb: baselineMagnitudeDb,
            ErrorAfterDb: baselineMagnitudeDb));
    }

    /// <summary>
    /// The fraction of the COMPLEX error the common shift <paramref name="shiftMs"/> removes, measured over the same failing
    /// bands and bins as the magnitude reading. The per-bin relative ratio is the one the time-shift search itself minimises,
    /// so the test is "did the displacement this discovery found really make the summed difference smaller" — the only evidence
    /// a magnitude-blind mistake can leave. False when no band carried enough bins to judge, or when the shift did not reduce
    /// the error at all: a constant π (an inverted channel in the bass) is not a delay and must never pass here.
    /// </summary>
    private static bool TryShiftCredit(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        double shiftMs,
        double frameworkDb,
        out double explained)
    {
        explained = 0.0;
        double before = 0.0;
        double after = 0.0;
        int bins = 0;
        foreach (CauseTarget target in targets)
        {
            PredictedSum? sum = SumPredictor.Sum(profile, plants, target.Chains, target.MemberChannelIds, target.PointId);
            if (sum is null)
            {
                continue;
            }

            foreach (JunctionClass junction in target.Bands)
            {
                (double low, double high) = VerificationTolerances.BandOf(junction);
                if (!TryShiftedComplexRatio(
                        sum.Spectrum, target.Measured, low, high, shiftMs, frameworkDb,
                        out double bandBefore, out double bandAfter, out int bandBins))
                {
                    continue;
                }

                before += bandBefore;
                after += bandAfter;
                bins += bandBins;
            }
        }

        if (bins < VerificationTolerances.MinimumBins || !(before > 0.0))
        {
            return false;
        }

        double fraction = 1.0 - (after / before);
        if (!double.IsFinite(fraction))
        {
            return false;
        }

        explained = fraction;
        return true;
    }

    /// <summary>
    /// <see cref="VerificationErrorReader.ComplexRatios"/> with and without the measurement delayed by
    /// <paramref name="shiftMs"/>: the per-bin <c>|a − b·e^{+jωΔt}|² / (|a|·|b|)</c>, summed, and the bins that entered it.
    /// The sign of the factor is the one <c>BestDisplacement</c> minimises (<see cref="VerificationErrorReader"/>), so a
    /// genuine round shift subtracts the phase it carries and a CONSTANT phase offset — a polarity inversion's π in the
    /// bass — does not.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    internal static bool TryShiftedComplexRatioForTest(
        PointSpectrum predicted,
        PointSpectrum measured,
        double lowHz,
        double highHz,
        double shiftMs,
        double frameworkDb,
        out double unshifted,
        out double shifted,
        out int bins) =>
        TryShiftedComplexRatio(predicted, measured, lowHz, highHz, shiftMs, frameworkDb,
            out unshifted, out shifted, out bins);

    private static bool TryShiftedComplexRatio(
        PointSpectrum predicted,
        PointSpectrum measured,
        double lowHz,
        double highHz,
        double shiftMs,
        double frameworkDb,
        out double unshifted,
        out double shifted,
        out int bins)
    {
        unshifted = 0.0;
        shifted = 0.0;
        bins = 0;

        // The SAME floor the magnitude reading and the displacement search use: relative to the predicted peak in the band.
        // An absolute floor let a −200 dB noise bin enter both sums, and a floor above a legitimately quiet band's peak threw
        // away every bin of it — either way the credit was read over bins the band is not made of.
        double floorDb = VerificationErrorReader.FloorDb(predicted, lowHz, highHz, frameworkDb);
        int count = Math.Min(predicted.Count, measured.Count);
        for (int i = 0; i < count; i++)
        {
            double hz = predicted.FrequenciesHz[i];
            if (hz < lowHz || hz > highHz)
            {
                continue;
            }

            if (predicted.Values[i] is not { } a || measured.Values[i] is not { } b)
            {
                continue;
            }

            double product = a.Magnitude * b.Magnitude;
            if (!(product > 0.0) || !double.IsFinite(product))
            {
                continue;
            }

            if (!Readable(a.Magnitude, floorDb) || !Readable(b.Magnitude, floorDb))
            {
                continue;
            }

            Complex delayed = b * Complex.FromPolarCoordinates(1.0, Math.Tau * hz * shiftMs / 1000.0);
            Complex plainDifference = a - b;
            Complex shiftedDifference = a - delayed;
            unshifted += plainDifference.Magnitude * plainDifference.Magnitude / product;
            shifted += shiftedDifference.Magnitude * shiftedDifference.Magnitude / product;
            bins++;
        }

        return bins >= VerificationTolerances.MinimumBins;
    }

    // The reader's own readability test, restated here because the reader keeps it private: a magnitude the reading may use
    // is positive, finite and at or above the band's floor.
    private static bool Readable(double magnitude, double floorDb) =>
        magnitude > 0.0 && double.IsFinite(magnitude) && 20.0 * Math.Log10(magnitude) >= floorDb;
}