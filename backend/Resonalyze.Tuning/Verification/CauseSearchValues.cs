using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The value-typo half of <see cref="CauseSearch"/> (Req. 23.3): one channel at a time, its delay, its gain, its polarity
/// and its crossover frequencies are re-dialled on the profile's own grid and the sums re-simulated, so the candidate that
/// is offered is one the DSP could actually be set to.
/// </summary>
public static partial class CauseSearch
{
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
}
