using System.Globalization;
using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Eq;

/// <summary>
/// One junction a PEQ change touches (T22.3): which two ways meet, the class that reads them, and the band the change
/// lands in. A junction is "touched" when the proposal's cascade moves the response inside the class's own reading
/// window, because a delay search that never sees the change cannot be required to re-run.
/// </summary>
/// <param name="Junction">The junction's class.</param>
/// <param name="LowerChannelId">The lower way's channel.</param>
/// <param name="UpperChannelId">The upper way's channel.</param>
/// <param name="LowestMovedHz">The lowest frequency the cascade moves by more than the threshold, in Hz.</param>
/// <param name="HighestMovedHz">The highest, in Hz.</param>
/// <param name="WorstMoveDb">The largest move the cascade makes inside the window, in dB.</param>
/// <param name="WorstPhaseDeg">The largest move of the phase between the two ways, in degrees; 0 when only the magnitude was
/// read.</param>
public sealed record ProductEqJunctionImpact(
    JunctionClass Junction,
    string LowerChannelId,
    string UpperChannelId,
    double LowestMovedHz,
    double HighestMovedHz,
    double WorstMoveDb,
    double WorstPhaseDeg = 0.0);

/// <summary>What a junction's re-run decided (T22.3).</summary>
/// <param name="Junction">The junction's class.</param>
/// <param name="Previous">The alignment the user already had.</param>
/// <param name="PreviousUnderNewEq">That same alignment, re-evaluated under the NEW EQ. This is the baseline the new
/// search is compared against: comparing a new candidate with the old alignment's OLD score would credit the EQ change
/// to the delay.</param>
/// <param name="Proposed">The best alignment the search found under the new EQ.</param>
/// <param name="KeptPrevious">True when the previous alignment was kept: either the search found nothing better, or the
/// difference is inside the repeatability and the previous values are preserved.</param>
/// <param name="TieBreak">True when the decision was made by the tie rule rather than by a strict improvement.</param>
/// <param name="Reason">Why the previous alignment was kept, in Portuguese; null when the proposal was accepted.</param>
public sealed record ProductEqJunctionRealignment(
    JunctionClass Junction,
    JunctionAlignment Previous,
    JunctionAlignment PreviousUnderNewEq,
    JunctionAlignment Proposed,
    bool KeptPrevious,
    bool TieBreak,
    string? Reason);

/// <summary>One junction's delay and polarity as the sheet dials them (T22.3).</summary>
/// <param name="FrontShiftTicks">The front block's whole delay, in device ticks.</param>
/// <param name="SubInvert">The subwoofer's polarity is at 180°.</param>
/// <param name="SubLevelDb">The subwoofer's level relative to the front, in dB.</param>
/// <param name="MarginOct">The Margin, in octaves.</param>
/// <param name="WorstWidthOct">The worst-case Largura_30, in octaves.</param>
/// <param name="MedianLossDb">The median Perda_de_Soma, in dB.</param>
/// <param name="MeetsDipLimit">The Vale passed its limit.</param>
/// <param name="CrossingHz">The measured acoustic crossing, in Hz.</param>
public sealed record JunctionAlignment(
    int FrontShiftTicks,
    bool SubInvert,
    double SubLevelDb,
    double MarginOct,
    double WorstWidthOct,
    double MedianLossDb,
    bool MeetsDipLimit,
    double CrossingHz,
    double? RotationDegrees = null,
    AllPassSetting? AllPass = null,
    double? WorstLossDb = null,
    double? PowerSumDb = null)
{
    /// <summary>A delay alone, with its score: the polarity, level and phase controls are already in the plants.</summary>
    public static JunctionAlignment Of(int shiftTicks, JunctionScore score) => new(
        shiftTicks, false, 0.0, score.MarginOct, score.WorstWidthOct, score.MedianLossDb, score.MeetsDipLimit,
        score.CrossingHz, WorstLossDb: score.WorstLossDb, PowerSumDb: score.PowerSumDb);

    /// <summary>The alignment of a candidate the solver ranked.</summary>
    public static JunctionAlignment Of(SubCandidate candidate) => new(
        candidate.FrontShiftTicks,
        candidate.SubInvert,
        candidate.SubLevelDb,
        candidate.MarginOct,
        candidate.WorstWidthOct,
        candidate.MedianLossDb,
        candidate.MeetsDipLimit,
        candidate.CrossingHz,
        candidate.RotationDegrees,
        candidate.AllPass,
        candidate.WorstLossDb,
        candidate.PowerSumDb);

    /// <summary>True when the two alignments dial the same delay, polarity, level and phase controls: the same
    /// configuration, whatever its score under a different EQ.</summary>
    public bool SameConfigurationAs(JunctionAlignment other) =>
        FrontShiftTicks == other.FrontShiftTicks &&
        SubInvert == other.SubInvert &&
        Math.Abs(SubLevelDb - other.SubLevelDb) < 1e-9 &&
        Math.Abs((RotationDegrees ?? 0.0) - (other.RotationDegrees ?? 0.0)) < 1e-6 &&
        Equals(AllPass, other.AllPass);
}

/// <summary>
/// The whole re-alignment's result (T22.3): every junction the change touches, what the search decided for each, and the
/// shared way whose other junctions were checked too.
/// </summary>
/// <param name="Impacts">The junctions the cascade touches.</param>
/// <param name="Realignments">One decision per touched junction, in the order the impacts were given.</param>
/// <param name="SharedWayChannelId">The way whose change touches more than one junction, e.g. a midbass that sits between
/// the sub and the midrange; null when no way is shared.</param>
/// <param name="AllAccepted">True when every touched junction accepted its new alignment; false when at least one kept the
/// previous values, so the set cannot be applied as a whole.</param>
/// <param name="Warnings">What the user should know, in Portuguese.</param>
public sealed record ProductEqRealignmentResult(
    IReadOnlyList<ProductEqJunctionImpact> Impacts,
    IReadOnlyList<ProductEqJunctionRealignment> Realignments,
    string? SharedWayChannelId,
    bool AllAccepted,
    IReadOnlyList<string> Warnings)
{
    /// <summary>The junctions whose previous alignment was preserved.</summary>
    public IReadOnlyList<ProductEqJunctionRealignment> Kept =>
        Realignments.Where(realignment => realignment.KeptPrevious).ToList();

    /// <summary>The junctions whose alignment moved.</summary>
    public IReadOnlyList<ProductEqJunctionRealignment> Moved =>
        Realignments.Where(realignment => !realignment.KeptPrevious).ToList();
}

/// <summary>
/// The final alignment after the EQ (T22.3): for every junction a PEQ proposal or a manual edit moves, the delay and
/// polarity search runs again on the effective filters and gains of the candidate, in the device's own steps, using the
/// captures with a common time reference and the criteria of T10–T12. The comparison is made against the previous
/// alignment RE-EVALUATED under the new EQ, and the previous values are preserved when the difference is inside the
/// repeatability. When a shared way changes, its other junctions are checked before the set is accepted.
/// </summary>
public static class ProductEqRealignment
{
    /// <summary>The move a cascade must make inside a junction's window for the junction to count as touched, in dB.</summary>
    public const double TouchThresholdDb = 0.1;

    /// <summary>The move of the phase BETWEEN the ways that touches a junction, in degrees. 5° costs 0.01 dB of sum when the
    /// ways are aligned, and far more when they are already apart.</summary>
    public const double TouchThresholdDeg = 5.0;

    /// <summary>
    /// The impact of a change known as a complex ratio per way (N05): the junction is touched when either way's magnitude or
    /// the phase between them moves. Magnitude alone misses an all-pass, and the skirts of a filter whose corner sits
    /// outside the window. Null when the change does not reach the junction.
    /// </summary>
    /// <param name="ways">The junction and its two channels.</param>
    /// <param name="lowerChange">The lower way's new response over its old one.</param>
    /// <param name="upperChange">The upper way's new response over its old one.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ProductEqJunctionImpact? Impact(
        JunctionWays ways, Func<double, Complex> lowerChange, Func<double, Complex> upperChange)
    {
        ArgumentNullException.ThrowIfNull(ways);
        ArgumentNullException.ThrowIfNull(lowerChange);
        ArgumentNullException.ThrowIfNull(upperChange);

        double lowest = double.PositiveInfinity;
        double highest = double.NegativeInfinity;
        double worstDb = 0.0;
        double worstDeg = 0.0;
        foreach (double hz in JunctionReader.GridOf(ways.Junction))
        {
            if (hz < ways.Junction.CrossingWindow.Lo || hz > ways.Junction.CrossingWindow.Hi)
            {
                continue;
            }

            Complex lower = lowerChange(hz);
            Complex upper = upperChange(hz);
            double moveDb = Math.Max(
                Math.Abs(20.0 * Math.Log10(lower.Magnitude)), Math.Abs(20.0 * Math.Log10(upper.Magnitude)));
            double moveDeg = Math.Abs((upper * Complex.Conjugate(lower)).Phase) * 180.0 / Math.PI;
            if (!double.IsFinite(moveDb) || !double.IsFinite(moveDeg) ||
                (moveDb <= TouchThresholdDb && moveDeg <= TouchThresholdDeg))
            {
                continue;
            }

            lowest = Math.Min(lowest, hz);
            highest = Math.Max(highest, hz);
            worstDb = Math.Max(worstDb, moveDb);
            worstDeg = Math.Max(worstDeg, moveDeg);
        }

        return double.IsFinite(lowest)
            ? new ProductEqJunctionImpact(
                ways.Junction, ways.LowerChannelId, ways.UpperChannelId, lowest, highest, worstDb, worstDeg)
            : null;
    }

    /// <summary>
    /// The junctions <paramref name="cascade"/> touches (T22.3): every junction whose reading window the change moves by
    /// more than <see cref="TouchThresholdDb"/>. The cascade is the proposal's own total response, so a cut at 60 Hz that
    /// never reaches the mid-tweeter's window does not re-run that junction.
    /// </summary>
    /// <param name="cascade">The proposal's total EQ, as (Hz, dB) points.</param>
    /// <param name="junctions">The junction classes to test, with the channel ids of their two ways.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<ProductEqJunctionImpact> Impacts(
        IReadOnlyList<SignalPoint> cascade,
        IReadOnlyList<JunctionWays> junctions)
    {
        ArgumentNullException.ThrowIfNull(cascade);
        ArgumentNullException.ThrowIfNull(junctions);

        var impacts = new List<ProductEqJunctionImpact>(junctions.Count);
        foreach (JunctionWays ways in junctions)
        {
            double lowest = double.PositiveInfinity;
            double highest = double.NegativeInfinity;
            double worst = 0.0;
            foreach (SignalPoint point in cascade)
            {
                // A cut moves the junction as surely as a boost: the impact is the SIZE of the move, not its sign.
                double move = double.IsFinite(point.Y) ? Math.Abs(point.Y) : 0.0;
                if (move <= TouchThresholdDb)
                {
                    continue;
                }

                if (point.X < ways.Junction.CrossingWindow.Lo || point.X > ways.Junction.CrossingWindow.Hi)
                {
                    continue;
                }

                lowest = Math.Min(lowest, point.X);
                highest = Math.Max(highest, point.X);
                worst = Math.Max(worst, move);
            }

            if (double.IsFinite(lowest))
            {
                impacts.Add(new ProductEqJunctionImpact(
                    ways.Junction, ways.LowerChannelId, ways.UpperChannelId, lowest, highest, worst));
            }
        }

        return impacts;
    }

    /// <summary>
    /// Re-runs one junction's search under the new EQ (T22.3) and decides between the previous alignment and the new one.
    /// Both are scored with the SAME request — the candidate's effective filters and gains — so the comparison is of
    /// delays and not of EQ revisions.
    /// </summary>
    /// <param name="request">The junction's request, carrying the candidate's filters, gains and profile.</param>
    /// <param name="previous">The alignment the user already had.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The request's junction has no points, with the reason in Portuguese.</exception>
    public static ProductEqJunctionRealignment Decide(SubSolveRequest request, JunctionAlignment previous)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(previous);

        JunctionClass junction = request.JunctionClass ?? JunctionClass.Bass;

        // The baseline: the previous alignment's delay, polarity, level and realized phase controls (rotation and
        // all-pass), re-scored under the new EQ. Without this the change the EQ made would be credited to whatever
        // delay the old search happened to leave behind, and omitting rotation/all-pass would score a different chain.
        RotationChoice? previousRotation = previous.RotationDegrees is { } deg && deg > 0.0
            ? RotationChoice.Of(deg)
            : null;
        AllPassChoice? previousAllPass = null;
        if (previous.AllPass is { } apSetting)
        {
            var spec = new AllPassSpec(
                apSetting.Order == 1 ? AllPassType.FirstOrder : AllPassType.SecondOrder,
                apSetting.FrequencyHz,
                apSetting.Order == 1 ? 1.0 : apSetting.Q);
            previousAllPass = new AllPassChoice(
                apSetting, spec, PhaseControlPolicy.CostMs(spec, request.Profile.Grid.ProcessorSampleRateHz));
        }

        JunctionScore previousScore = SubIntegrationSolver.EvaluateAt(
            request, previous.FrontShiftTicks, previous.SubInvert, previous.SubLevelDb,
            previousRotation, previousAllPass);

        var previousUnderNewEq = new JunctionAlignment(
            previous.FrontShiftTicks,
            previous.SubInvert,
            previous.SubLevelDb,
            previousScore.MarginOct,
            previousScore.WorstWidthOct,
            previousScore.MedianLossDb,
            previousScore.MeetsDipLimit,
            previousScore.CrossingHz,
            previous.RotationDegrees,
            previous.AllPass,
            previousScore.WorstLossDb,
            previousScore.PowerSumDb);

        // The search itself, on the candidate's own filters and gains.
        SubSolveResult solved = SubIntegrationSolver.Solve(request);
        if (solved.Top.Count == 0)
        {
            return new ProductEqJunctionRealignment(
                junction,
                previous,
                previousUnderNewEq,
                previousUnderNewEq,
                KeptPrevious: true,
                TieBreak: false,
                "A busca de delay não encontrou nenhum candidato sob o novo EQ, então o alinhamento anterior foi mantido.");
        }

        return Choose(junction, previous, previousUnderNewEq, JunctionAlignment.Of(solved.Top[0]));
    }

    /// <summary>
    /// Decides between the previous alignment and <paramref name="best"/>, both scored on the SAME new chain (T22.3, N05).
    /// The previous one stays on a tie, and whenever the new one is not measurably better or costs the worst point.
    /// </summary>
    /// <param name="junction">The junction's class.</param>
    /// <param name="previous">The alignment the user already had.</param>
    /// <param name="previousUnderNewEq">That alignment scored under the new filters.</param>
    /// <param name="best">The best alignment the search found under the new filters.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ProductEqJunctionRealignment Choose(
        JunctionClass junction, JunctionAlignment previous, JunctionAlignment previousUnderNewEq, JunctionAlignment best)
    {
        ArgumentNullException.ThrowIfNull(junction);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(previousUnderNewEq);
        ArgumentNullException.ThrowIfNull(best);

        double marginGain = best.MarginOct - previousUnderNewEq.MarginOct;
        double lossGain = best.MedianLossDb - previousUnderNewEq.MedianLossDb;

        // NaN below 1 kHz, where the power sum is not read: every comparison with it is then false.
        double powerGain = (best.PowerSumDb ?? double.NaN) - (previousUnderNewEq.PowerSumDb ?? double.NaN);
        double worstLossGain = (best.WorstLossDb ?? double.NaN) - (previousUnderNewEq.WorstLossDb ?? double.NaN);

        // The repeatability the design already states: two candidates within the near-tie margin and the near-tie loss are
        // the same alignment for the purpose of the decision (Req. 13.5).
        bool withinMargin = Math.Abs(marginGain) <= JunctionConstants.NearTieMarginOct;
        bool withinLoss = Math.Abs(lossGain) <= JunctionConstants.NearTieLossDb &&
                          !(Math.Abs(powerGain) > JunctionConstants.NearTieLossDb);

        if (best.SameConfigurationAs(previous))
        {
            return new ProductEqJunctionRealignment(
                junction, previous, previousUnderNewEq, previousUnderNewEq,
                KeptPrevious: true, TieBreak: false, Reason: null);
        }

        if (withinMargin && withinLoss)
        {
            // Inside the repeatability the previous values are preserved: the same alignment measured twice is the same
            // alignment, and moving the delay for a difference the microphone cannot resolve would churn the sheet.
            return new ProductEqJunctionRealignment(
                junction,
                previous,
                previousUnderNewEq,
                best,
                KeptPrevious: true,
                TieBreak: true,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"O novo alinhamento fica dentro da repetibilidade (Margem a {PtBr.Number(Math.Abs(marginGain), 3)} oct e perda a {PtBr.Number(Math.Abs(lossGain), 2)} dB do anterior), então os valores anteriores foram preservados."));
        }

        // A candidate that fails the dip limit while the previous one passes is not an improvement, whatever its margin.
        if (previousUnderNewEq.MeetsDipLimit && !best.MeetsDipLimit)
        {
            return new ProductEqJunctionRealignment(
                junction,
                previous,
                previousUnderNewEq,
                best,
                KeptPrevious: true,
                TieBreak: false,
                "O novo alinhamento estoura o limite do Vale, então o alinhamento anterior foi mantido.");
        }

        bool improves = marginGain > JunctionConstants.NearTieMarginOct ||
                        lossGain > JunctionConstants.NearTieLossDb ||
                        powerGain > JunctionConstants.NearTieLossDb ||
                        (best.MeetsDipLimit && !previousUnderNewEq.MeetsDipLimit);
        if (!improves || worstLossGain < -JunctionConstants.NearTieLossDb)
        {
            return new ProductEqJunctionRealignment(
                junction,
                previous,
                previousUnderNewEq,
                best,
                KeptPrevious: true,
                TieBreak: false,
                improves
                    ? "O novo alinhamento piora a soma no pior ponto, então o alinhamento anterior foi mantido."
                    : "Nenhum delay testado melhora a junção sob o novo EQ, então o alinhamento anterior foi mantido.");
        }

        return new ProductEqJunctionRealignment(
            junction, previous, previousUnderNewEq, best, KeptPrevious: false, TieBreak: false, Reason: null);
    }

    /// <summary>
    /// The whole set (T22.3): every touched junction decided against its own previous alignment, and the shared way's
    /// other junctions checked before the set is accepted. A set is accepted as a whole only when every junction accepted
    /// its new alignment; one junction that keeps its previous values makes the set unapplicable as a unit, and the
    /// warning says which.
    /// </summary>
    /// <param name="impacts">The junctions the cascade touches, as <see cref="Impacts"/> read them.</param>
    /// <param name="decisions">The decisions, one per touched junction, each already computed by
    /// <see cref="Decide"/>.</param>
    /// <param name="sharedWayChannelId">The way whose change touches more than one junction; null when none is shared.</param>
    /// <exception cref="ArgumentNullException">An argument is null or holds a null.</exception>
    /// <exception cref="ArgumentException">The decisions do not match the impacts one for one.</exception>
    public static ProductEqRealignmentResult Combine(
        IReadOnlyList<ProductEqJunctionImpact> impacts,
        IReadOnlyList<ProductEqJunctionRealignment> decisions,
        string? sharedWayChannelId = null)
    {
        ArgumentNullException.ThrowIfNull(impacts);
        ArgumentNullException.ThrowIfNull(decisions);
        foreach (ProductEqJunctionRealignment decision in decisions)
        {
            ArgumentNullException.ThrowIfNull(decision);
        }

        if (impacts.Count != decisions.Count)
        {
            throw new ArgumentException(
                "Cada junção afetada precisa de exatamente uma decisão de alinhamento.", nameof(decisions));
        }

        var warnings = new List<string>();
        bool allAccepted = decisions.Count > 0;
        for (int i = 0; i < decisions.Count; i++)
        {
            if (!string.Equals(
                    impacts[i].Junction.Name, decisions[i].Junction.Name, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "As decisões precisam estar na mesma ordem das junções afetadas.", nameof(decisions));
            }

            if (decisions[i].KeptPrevious)
            {
                allAccepted = false;
                if (decisions[i].Reason is { } reason && decisions[i].TieBreak)
                {
                    warnings.Add($"{decisions[i].Junction.Name}: {reason}");
                }
            }
        }

        if (sharedWayChannelId is not null && decisions.Count > 1)
        {
            // A shared way sits between two junctions: a delay that helps one and hurts the other is not an improvement,
            // so the set is only accepted when no junction on that way lost its alignment.
            warnings.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"A via '{sharedWayChannelId}' participa de {decisions.Count} junções; todas foram conferidas antes de aceitar o conjunto."));
        }

        return new ProductEqRealignmentResult(
            impacts,
            Array.AsReadOnly(decisions.ToArray()),
            sharedWayChannelId,
            allAccepted,
            Array.AsReadOnly(warnings.ToArray()));
    }
}

/// <summary>One junction's two ways, as the impact test names them (T22.3).</summary>
/// <param name="Junction">The junction's class.</param>
/// <param name="LowerChannelId">The lower way's channel.</param>
/// <param name="UpperChannelId">The upper way's channel.</param>
public sealed record JunctionWays(
    JunctionClass Junction,
    string LowerChannelId,
    string UpperChannelId);
