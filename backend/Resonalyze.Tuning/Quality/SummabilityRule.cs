using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Quality;

/// <summary>Which condition of the <see cref="SummabilityRule"/> refused a sum (Req. 10.10).</summary>
public enum SumCondition
{
    /// <summary>Both captures belong to the same measurement round.</summary>
    Round = 0,

    /// <summary>Both captures were taken under the same configuration version.</summary>
    ConfigVersion = 1,

    /// <summary>Both captures ran at the same sample rate.</summary>
    SampleRate = 2,

    /// <summary>Both captures carry phase: a loopback time reference and a phase that is not minimum-phase.</summary>
    Phase = 3
}

/// <summary>The outcome of the summability rule: whether the two captures may be summed and, when they may not, which
/// condition failed first, with the reason in Portuguese.</summary>
/// <param name="Allowed">The two captures may be summed.</param>
/// <param name="FailedCondition">The first condition that failed, in <see cref="SummabilityRule"/>'s order; null when
/// the sum is allowed.</param>
/// <param name="Message">The reason in Portuguese; empty when the sum is allowed.</param>
public sealed record SummabilityResult(bool Allowed, SumCondition? FailedCondition, string Message)
{
    /// <summary>The sum is allowed.</summary>
    public static SummabilityResult Permitted { get; } = new(true, null, string.Empty);

    /// <summary>The sum is refused at <paramref name="condition"/>.</summary>
    public static SummabilityResult Refused(SumCondition condition, string message) =>
        new(false, condition, message);
}

/// <summary>
/// The metadata one capture contributes to the summability rule: its round, its configuration version, its sample rate
/// and whether it carries phase. A sum over two captures with different metadata is refused, because the sample-wise sum
/// of two impulse responses only means what the microphone would have captured when both share a time origin, a rate and
/// a DSP configuration.
/// </summary>
/// <param name="RoundId">The <see cref="RoundDocument.Id"/> of the capture's round.</param>
/// <param name="ConfigVersionId">The configuration version the round ran under.</param>
/// <param name="SampleRateHz">The rate of the impulse.</param>
/// <param name="HasLoopbackReference">t = 0 is the loopback reference.</param>
/// <param name="IsMinimumPhase">The impulse is a minimum-phase version without its arrival time.</param>
public sealed record CaptureMeta(
    string? RoundId,
    string? ConfigVersionId,
    int SampleRateHz,
    bool HasLoopbackReference,
    bool IsMinimumPhase);

/// <summary>
/// The Regra_de_Somabilidade (Req. 10.10): two captures may be summed when, and only when, they come from the same round,
/// under the same configuration version, at the same sample rate, and both carry phase. The refusal names the first
/// condition that fails, checked in that order, so a capture that differs in more than one way reports the outermost
/// difference. Ideas taken from the summability rule of the autosound-tcc project (Apache-2.0), credited in
/// <c>THIRD-PARTY-NOTICES.md</c>.
/// </summary>
public static class SummabilityRule
{
    /// <summary>The four conditions, in the order they are checked.</summary>
    public static IReadOnlyList<SumCondition> Conditions { get; } = Array.AsReadOnly(new[]
    {
        SumCondition.Round,
        SumCondition.ConfigVersion,
        SumCondition.SampleRate,
        SumCondition.Phase
    });

    /// <summary>Checks whether <paramref name="first"/> and <paramref name="second"/> may be summed.</summary>
    /// <exception cref="ArgumentNullException">Either capture's metadata is null.</exception>
    public static SummabilityResult Check(CaptureMeta first, CaptureMeta second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        if (!Same(first.RoundId, second.RoundId))
        {
            return SummabilityResult.Refused(
                SumCondition.Round,
                $"As capturas vêm de rodadas diferentes ({Describe(first.RoundId)} e {Describe(second.RoundId)}): " +
                "só dá para somar capturas da mesma rodada.");
        }

        if (!Same(first.ConfigVersionId, second.ConfigVersionId))
        {
            return SummabilityResult.Refused(
                SumCondition.ConfigVersion,
                $"As capturas foram feitas em versões de configuração diferentes " +
                $"({Describe(first.ConfigVersionId)} e {Describe(second.ConfigVersionId)}): " +
                "só dá para somar capturas da mesma versão.");
        }

        if (first.SampleRateHz != second.SampleRateHz)
        {
            return SummabilityResult.Refused(
                SumCondition.SampleRate,
                $"As capturas foram feitas em taxas diferentes ({Fr(first.SampleRateHz)} Hz e " +
                $"{Fr(second.SampleRateHz)} Hz): só dá para somar capturas da mesma taxa.");
        }

        if (!first.HasLoopbackReference || !second.HasLoopbackReference)
        {
            return SummabilityResult.Refused(
                SumCondition.Phase,
                "Uma das capturas não tem referência de Loopback, então não tem fase absoluta: " +
                "só dá para somar capturas com fase.");
        }

        if (first.IsMinimumPhase || second.IsMinimumPhase)
        {
            return SummabilityResult.Refused(
                SumCondition.Phase,
                "Uma das capturas é de fase mínima, sem o tempo de chegada: só dá para somar capturas com fase.");
        }

        return SummabilityResult.Permitted;
    }

    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.Ordinal);

    private static string Describe(string? id) => string.IsNullOrWhiteSpace(id) ? "sem identificador" : $"'{id}'";

    private static string Fr(int value) => PtBr.Number(value, 0);
}
