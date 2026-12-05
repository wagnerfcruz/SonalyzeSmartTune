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
public static partial class CauseSearch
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
}
