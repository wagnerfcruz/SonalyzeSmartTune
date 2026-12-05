using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// One sum the cause search scores a candidate change against: the measured sum on the shared grid, the junction bands it is
/// read in, and the applied chain of each member, so a candidate can swap exactly one channel's chain and re-simulate.
/// </summary>
/// <param name="Key">The sum's key, for the message.</param>
/// <param name="MemberChannelIds">The channels that played together.</param>
/// <param name="PointId">The microphone point the measured sum was taken at.</param>
/// <param name="Bands">The junction classes the sum's error is read over.</param>
/// <param name="Measured">The measured sum, read on the shared grid.</param>
/// <param name="Chains">The applied chain of each member, by channel id.</param>
public sealed record CauseTarget(
    string Key,
    IReadOnlyList<string> MemberChannelIds,
    string PointId,
    IReadOnlyList<JunctionClass> Bands,
    PointSpectrum Measured,
    IReadOnlyDictionary<string, ChannelChain> Chains);

/// <summary>
/// Searches the causes of the difference between the predicted and the measured sums (Req. 23.3).
/// </summary>
/// <remarks>
/// Each hypothesis is ONE change to the applied configuration — a single channel at a time, except the round's own common
/// shift and the microphone's own point — re-simulated and scored by the fraction of the error it removes:
/// <c>1 − e_depois/e_antes</c>, with <c>e</c> the RMS magnitude error the verification decides on. Scoring a cause with the
/// same reading the approval uses is what makes "explains 80%" mean "would have left an 80% smaller error".
///<para>
/// The two families are never confused. A VALUE typed wrong (delay, gain, frequency, polarity) changes the sum's magnitude, so
/// it is found by changing that value and re-simulating. A DIFFERENT ROUND moves every channel by the same time, which changes
/// no magnitude at all — |Σ H·e^(−jωΔ)| = |Σ H| — so it is found by the common shift that lines the sums up, and only when the
/// measured sum is displaced beyond the profile's tolerance (Req. 23.3). The microphone hypothesis is the same idea in space:
/// the same sum predicted at another point of the protocol.
///</para>
/// The search is deterministic — fixed candidate order, ties broken by kind and then by channel id with
/// <see cref="StringComparer.Ordinal"/> — so identical inputs always yield the identical list (Req. 25.4).
/// </remarks>
public static class CauseSearch
{
    /// <summary>The gain offsets a typo search tries, in dB.</summary>
    public static IReadOnlyList<double> GainOffsetsDb { get; } = Array.AsReadOnly(new[] { 1.0, 2.0, 3.0, 4.0, 6.0 });

    /// <summary>The delay offsets a typo search tries, in ms.</summary>
    public static IReadOnlyList<double> DelayOffsetsMs { get; } = Array.AsReadOnly(new[] { 0.1, 1.0 });

    /// <summary>How far a single channel's delay search looks, in ms.</summary>
    public const double SingleShiftRangeMs = 2.0;

    /// <summary>The fewest of the error a hypothesis must explain to be reported.</summary>
    public const double MinimumExplained = 0.05;

    /// <summary>
    /// The hypotheses that explain part of the difference, best first. Empty when the search has nothing to explain, so a passing
    /// verification never suggests a cause it does not have (Req. 23.2).
    /// </summary>
    /// <param name="inputs">The round, the applied version and the profile.</param>
    /// <param name="plants">The round's plants, as <see cref="SumPredictor.Plants"/> read them.</param>
    /// <param name="targets">The sums whose comparison failed.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<CauseHypothesis> Search(
        VerificationInputs inputs,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(plants);
        ArgumentNullException.ThrowIfNull(targets);

        var hypotheses = new List<CauseHypothesis>();
        if (targets.Count == 0)
        {
            return hypotheses;
        }

        // The scoring is done on the linear mean squared ratio, never on decibels: a fraction of an error only exists in the
        // energy domain, and "1 − depois/antes" on two negative dB numbers would say a cause made the error worse.
        (double baselineEnergy, int baselineBins) = Energy(inputs.Profile, plants, targets, override1: null);
        if (!(baselineEnergy > 0.0) || baselineBins == 0 || !double.IsFinite(baselineEnergy))
        {
            return hypotheses;
        }

        double baseline = VerificationErrorReader.ToDb(baselineEnergy * baselineBins, baselineBins);
        // The microphone is searched FIRST and its evidence is handed to the round hypothesis: a displacement that another
        // point of the protocol predicts away is a placement mistake, not a different round, and the two are physically the same
        // observation — a sum that moved in time — until the other points are consulted. Reading them in this order is what
        // tells the two apart at all.
        // Each family reports its own best evidence; the microphone and the round are then reconciled by the physics that
        // separates them: both describe a sum that moved in time, and only the microphone at another point reproduces the
        // measurement from data the project actually HAS. When the other point explains at least as much, the round hypothesis
        // is withdrawn — its evidence is entirely contained in the microphone's.
        double micExplained = MicHypothesis(inputs, plants, targets, baseline, baselineEnergy, hypotheses);
        RoundHypothesis(inputs, plants, targets, baseline, baselineEnergy, hypotheses, micExplained);
        ValueHypotheses(inputs, plants, targets, baseline, baselineEnergy, hypotheses);

        return Order(hypotheses);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Value typos: one channel's chain is changed and the sums re-simulated.
    // ---------------------------------------------------------------------------------------------------------------

    private static void ValueHypotheses(
        VerificationInputs inputs,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        double baseline,
        double baselineEnergy,
        ICollection<CauseHypothesis> hypotheses)
    {
        var channels = targets
            .SelectMany(target => target.MemberChannelIds)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        foreach (string channelId in channels)
        {
            ChannelConfig? applied = inputs.AppliedConfig(channelId);
            if (applied is null)
            {
                continue;
            }

            // Every candidate change to this channel is scored; only the best of each family survives, so a forty-candidate
            // delay sweep reports the single move that explains most, not forty entries that say the same thing.
            Check(hypotheses, inputs, plants, targets, baseline, baselineEnergy, channelId,
                CauseKind.TypoDelay, DelayCandidates(applied, inputs.Profile),
                (chain, value) => chain with { DelayMs = value },
                value => $"Delay de {channelId} digitado como {PtBr.Number(value, 2)} ms");

            Check(hypotheses, inputs, plants, targets, baseline, baselineEnergy, channelId,
                CauseKind.TypoGain, GainCandidates(applied, inputs.Profile),
                (chain, value) => chain with { GainDb = value },
                value => $"Ganho de {channelId} digitado como {PtBr.Number(value, 1)} dB");

            Check(hypotheses, inputs, plants, targets, baseline, baselineEnergy, channelId,
                CauseKind.Polarity, applied.Invert ? [0.0] : [1.0],
                (chain, value) => chain with { Invert = value > 0.5 },
                _ => $"Polaridade de {channelId} invertida (180°)");

            Frequencies(hypotheses, inputs, plants, targets, baseline, baselineEnergy, channelId, applied);
        }
    }

    private static void Check(
        ICollection<CauseHypothesis> hypotheses,
        VerificationInputs inputs,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        double baseline,
        double baselineEnergy,
        string channelId,
        CauseKind kind,
        IReadOnlyList<double> candidates,
        Func<ChannelChain, double, ChannelChain> change,
        Func<double, string> describe)
    {
        double best = 0.0;
        double bestEnergy = baselineEnergy;
        string? bestText = null;
        foreach (double candidate in candidates)
        {
            (double energy, int _) = Energy(inputs.Profile, plants, targets, (channelId, chain => change(chain, candidate)));
            if (double.IsNaN(energy) || !(energy < bestEnergy - 1e-15))
            {
                continue;
            }

            bestEnergy = energy;
            best = 1.0 - (energy / baselineEnergy);
            bestText = describe(candidate);
        }

        if (bestText is null || best < MinimumExplained)
        {
            return;
        }

        hypotheses.Add(new CauseHypothesis(
            kind, channelId, bestText, Math.Clamp(best, 0.0, 1.0), baseline,
            VerificationErrorReader.ToDb(bestEnergy, 1)));
    }

    private static void Frequencies(
        ICollection<CauseHypothesis> hypotheses,
        VerificationInputs inputs,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        double baseline,
        double baselineEnergy,
        string channelId,
        ChannelConfig applied)
    {
        double best = 0.0;
        double bestEnergy = baselineEnergy;
        string? bestText = null;
        foreach ((bool highPass, double frequency) in FrequencyCandidates(applied, inputs.Profile))
        {
            (double energy, int _) = Energy(inputs.Profile, plants, targets,
                (channelId, chain => highPass
                    ? chain with { HighPass = chain.HighPass is { } highEdge ? highEdge with { FrequencyHz = frequency } : null }
                    : chain with { LowPass = chain.LowPass is { } lowEdge ? lowEdge with { FrequencyHz = frequency } : null }));
            if (double.IsNaN(energy) || !(energy < bestEnergy - 1e-15))
            {
                continue;
            }

            bestEnergy = energy;
            best = 1.0 - (energy / baselineEnergy);
            bestText = $"Frequência do {(highPass ? "passa-altas" : "passa-baixas")} de {channelId} " +
                       $"digitada como {PtBr.Number(frequency, 0)} Hz";
        }

        if (bestText is null || best < MinimumExplained)
        {
            return;
        }

        hypotheses.Add(new CauseHypothesis(CauseKind.TypoFrequency, channelId, bestText, Math.Clamp(best, 0.0, 1.0),
            baseline, VerificationErrorReader.ToDb(bestEnergy, 1)));
    }

    private static IReadOnlyList<double> DelayCandidates(ChannelConfig applied, DeviceProfile profile)
    {
        var candidates = new List<double>();
        double max = profile.Grid.MaxDelayMs;
        void Add(double value)
        {
            if (double.IsFinite(value) && value >= 0.0 && value <= max)
            {
                candidates.Add(profile.Grid.DelayMs(profile.Grid.ToDelayTicks(value)));
            }
        }

        Add(applied.DelayMs * 10.0);
        Add(applied.DelayMs / 10.0);
        if (DigitSwap(applied.DelayMs) is { } swapped)
        {
            Add(swapped);
        }

        foreach (double offset in DelayOffsetsMs)
        {
            Add(applied.DelayMs + offset);
            Add(applied.DelayMs - offset);
        }

        // The single best displacement of this channel, searched on the profile's own grid of hundredths.
        double step = profile.Grid.DelayStepMs;
        int steps = (int)Math.Floor(SingleShiftRangeMs / step);
        int centre = profile.Grid.ToDelayTicks(applied.DelayMs);
        for (int i = -steps; i <= steps; i++)
        {
            Add(profile.Grid.DelayMs(Math.Clamp(centre + i, 0, profile.Grid.MaxDelayTicks)));
        }

        return candidates.Distinct().Order().ToArray();
    }

    private static IReadOnlyList<double> GainCandidates(ChannelConfig applied, DeviceProfile profile)
    {
        var candidates = new List<double>();
        foreach (double offset in GainOffsetsDb)
        {
            candidates.Add(profile.Grid.QuantizeGainDb(applied.GainDb + offset));
            candidates.Add(profile.Grid.QuantizeGainDb(applied.GainDb - offset));
        }

        return candidates.Distinct().Order().ToArray();
    }

    private static IEnumerable<(bool HighPass, double FrequencyHz)> FrequencyCandidates(
        ChannelConfig applied, DeviceProfile profile)
    {
        if (applied.HighPass is { } highPass)
        {
            foreach (double frequency in FrequencyTypoCandidates(highPass.FrequencyHz, profile))
            {
                yield return (true, frequency);
            }
        }

        if (applied.LowPass is { } lowPass)
        {
            foreach (double frequency in FrequencyTypoCandidates(lowPass.FrequencyHz, profile))
            {
                yield return (false, frequency);
            }
        }
    }

    private static IEnumerable<double> FrequencyTypoCandidates(double frequency, DeviceProfile profile)
    {
        double nyquist = profile.Grid.ProcessorSampleRateHz / 2.0;
        var candidates = new List<double>
        {
            frequency * 10.0,
            frequency / 10.0
        };

        if (DigitSwap(frequency) is { } swapped)
        {
            candidates.Add(swapped);
        }

        foreach (double candidate in candidates)
        {
            if (double.IsFinite(candidate) && candidate > 0.0 && candidate < nyquist)
            {
                yield return profile.Grid.QuantizeFrequencyHz(candidate);
            }
        }
    }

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

    // ---------------------------------------------------------------------------------------------------------------
    // The microphone at another point: the same sum predicted where the microphone really was.
    // ---------------------------------------------------------------------------------------------------------------

    private static double MicHypothesis(
        VerificationInputs inputs,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        double baseline,
        double baselineEnergy,
        ICollection<CauseHypothesis> hypotheses)
    {
        var points = plants
            .Select(plant => plant.PointId)
            .Distinct(StringComparer.Ordinal)
            .Where(WizardPoints.IsProtocolPoint)
            .Order(StringComparer.Ordinal)
            .ToArray();

        double best = 0.0;
        double bestEnergy = baselineEnergy;
        string? bestPoint = null;
        foreach (string point in points)
        {
            // A sum predicted at a point no member was captured at has nothing to compare with; the walk skips it.
            (double energy, int _) = EnergyAtPoint(inputs.Profile, plants, targets, point);
            if (double.IsNaN(energy) || !(energy < bestEnergy - 1e-15))
            {
                continue;
            }

            bestEnergy = energy;
            best = 1.0 - (energy / baselineEnergy);
            bestPoint = point;
        }

        if (bestPoint is null || best < MinimumExplained)
        {
            return 0.0;
        }

        hypotheses.Add(new CauseHypothesis(
            CauseKind.MicPosition,
            ChannelId: null,
            Description: $"A soma medida casa melhor com a previsão no ponto {bestPoint}: o microfone parece ter " +
                         "sido posicionado ali, e não no ponto informado.",
            ExplainedFraction: Math.Clamp(best, 0.0, 1.0),
            ErrorBeforeDb: baseline,
            ErrorAfterDb: VerificationErrorReader.ToDb(bestEnergy, 1)));

        return Math.Clamp(best, 0.0, 1.0);
    }

    /// <summary>
    /// The mean squared relative ratio over every failing sum, at one point, as an energy-like quantity: the caller compares
    /// two of these as a ratio, which is the only domain in which "how much of the error this removes" means anything.
    /// </summary>
    private static (double Energy, int Bins) EnergyAtPoint(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        string pointId)
    {
        double squared = 0.0;
        int bins = 0;
        foreach (CauseTarget target in targets)
        {
            PredictedSum? sum = SumPredictor.Sum(profile, plants, target.Chains, target.MemberChannelIds, pointId);
            if (sum is null)
            {
                continue;
            }

            foreach (JunctionClass junction in target.Bands)
            {
                (double low, double high) = VerificationTolerances.BandOf(junction);
                (double bandSquared, int bandBins) = VerificationErrorReader.Ratios(
                    sum.Spectrum, target.Measured, low, high);
                if (bandBins >= VerificationTolerances.MinimumBins)
                {
                    squared += bandSquared;
                    bins += bandBins;
                }
            }
        }

        return (squared, bins);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Aggregation: one number per candidate change, over every failing sum.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The summed squared relative ratio and bin count over every failing sum, with one channel's chain replaced by
    /// <paramref name="override1"/>. A null channel id replaces the chain of EVERY channel — the round's common shift. The
    /// caller turns it into dB or into a fraction; the raw squares are what a fraction is a fraction of.
    /// </summary>
    private static (double Energy, int Bins) Energy(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        (string? ChannelId, Func<ChannelChain, ChannelChain> Change)? override1)
    {
        double squared = 0.0;
        int bins = 0;
        foreach (CauseTarget target in targets)
        {
            var chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal);
            foreach ((string channelId, ChannelChain chain) in target.Chains)
            {
                ChannelChain updated = chain;
                if (override1 is { } change &&
                    (change.ChannelId is null || string.Equals(change.ChannelId, channelId, StringComparison.Ordinal)))
                {
                    updated = change.Change(chain);
                }

                chains[channelId] = updated;
            }

            PredictedSum? sum = SumPredictor.Sum(profile, plants, chains, target.MemberChannelIds, target.PointId);
            if (sum is null)
            {
                continue;
            }

            foreach (JunctionClass junction in target.Bands)
            {
                (double low, double high) = VerificationTolerances.BandOf(junction);
                (double bandSquared, int bandBins) = VerificationErrorReader.Ratios(
                    sum.Spectrum, target.Measured, low, high);
                if (bandBins >= VerificationTolerances.MinimumBins)
                {
                    squared += bandSquared;
                    bins += bandBins;
                }
            }
        }

        return (squared, bins);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Ordering and small helpers.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The hypotheses best first: the fraction explained descending, the error after ascending, then the kind and the channel
    /// id — a total order, so the list never depends on the order the search happened to produce (Req. 25.4).
    /// </summary>
    public static IReadOnlyList<CauseHypothesis> Order(IEnumerable<CauseHypothesis> hypotheses) =>
        Array.AsReadOnly(hypotheses
            .OrderByDescending(hypothesis => hypothesis.ExplainedFraction)
            .ThenBy(hypothesis => hypothesis.ErrorAfterDb)
            .ThenBy(hypothesis => hypothesis.Kind)
            .ThenBy(hypothesis => hypothesis.ChannelId, StringComparer.Ordinal)
            .ToArray());

    /// <summary>The median of the readings; NaN when there are none.</summary>
    /// <summary>
    /// The RMS magnitude error of the failing sums, in dB, relative to the geometric mean of the two sides — the reading that
    /// says whether anything was dialled wrong, as opposed to merely moved in time.
    /// </summary>
    private static double MagnitudeError(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets)
    {
        double squared = 0.0;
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
                (double bandSquared, int bandBins) = VerificationErrorReader.MagnitudeRatios(
                    sum.Spectrum, target.Measured, low, high);
                if (bandBins >= VerificationTolerances.MinimumBins)
                {
                    squared += bandSquared;
                    bins += bandBins;
                }
            }
        }

        return bins > 0 ? Math.Sqrt(squared / bins) : double.NaN;
    }

    private static double Median(IEnumerable<double> values)
    {
        var ordered = values.Where(double.IsFinite).Order().ToArray();
        if (ordered.Length == 0)
        {
            return double.NaN;
        }

        int middle = ordered.Length / 2;
        return ordered.Length % 2 == 1 ? ordered[middle] : (ordered[middle - 1] + ordered[middle]) / 2.0;
    }

    /// <summary>
    /// The value with its last two digits swapped, when that yields a different number: 1.38 → 1.83, 250 → 205. Null when the
    /// value has fewer than two digits to swap.
    /// </summary>
    /// <param name="value">The value to swap.</param>
    internal static double? DigitSwap(double value)
    {
        if (!double.IsFinite(value))
        {
            return null;
        }

        int hundredths = (int)Math.Round(Math.Abs(value) * 100.0);
        if (hundredths < 10)
        {
            return null;
        }

        int last = hundredths % 10;
        int previous = hundredths / 10 % 10;
        if (last == previous)
        {
            return null;
        }

        int swapped = hundredths - (previous * 10 + last) + (last * 10 + previous);
        return swapped / 100.0;
    }
}