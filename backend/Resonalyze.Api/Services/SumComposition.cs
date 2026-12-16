using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Verification;

namespace Resonalyze.Api.Services;

/// <summary>
/// What a verification sum's composition must be (Req. 23.1): the members the protocol's own topology gives the four named
/// sums, checked before a sweep or an import spends anything on a capture the verification cannot read.
/// </summary>
/// <remarks>
/// The composition used to be whatever the client sent: a <c>SubMidbassLeft</c> sum declaring <c>[sub, mb-r]</c> was
/// stored, and the verification then compared a bass junction whose members the engine never had. The members are derived
/// here from <see cref="SumTarget.MembersOf"/>, the same function the verification reads, so the capture and the report
/// can never disagree about what a sum is.
/// </remarks>
public static class SumComposition
{
    /// <summary>The stable code of a sum whose members are not the ones its kind plays.</summary>
    public const string MismatchCode = "INVALID_SUM_MEMBERS";

    /// <summary>The stable code of a sum that names neither one of the four kinds nor a group.</summary>
    public const string UnknownSumCode = "INVALID_SUM";

    /// <summary>
    /// The composition a verification sum may be recorded with, or the reason it cannot be. For one of the four named
    /// sums the members must be exactly the ones the topology gives it — no duplicate, no unknown channel, nothing
    /// missing — and the rear fill is never one of them. A sum by group keeps the members the caller named, as long as
    /// they are channels of the project and there are at least two of them.
    /// </summary>
    /// <param name="sum">The named sum; null for a sum by group.</param>
    /// <param name="groupId">The group a sum by id belongs to; null for a named sum.</param>
    /// <param name="members">The channels the capture declares.</param>
    /// <param name="car">The project's topology.</param>
    /// <param name="expected">The composition the record is stored with.</param>
    /// <param name="refusal">Why the composition cannot be recorded, in Portuguese; null when it can.</param>
    public static bool TryResolve(
        SumKind? sum,
        string? groupId,
        IReadOnlyList<string>? members,
        CarSetup car,
        out IReadOnlyList<string> expected,
        out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(car);
        expected = Array.Empty<string>();
        refusal = null;

        if (sum is { } kind)
        {
            IReadOnlyList<string> required = SumTarget.MembersOf(kind, car);
            if (required.Count < 2)
            {
                refusal = $"O projeto não tem os canais que a soma {kind} toca. Declare a topologia antes de medir a soma.";
                return false;
            }

            if (members is not { Count: > 0 })
            {
                refusal =
                    $"A soma {kind} toca {string.Join(" + ", required)}: informe esses canais na captura.";
                return false;
            }

            var declared = new HashSet<string>(StringComparer.Ordinal);
            foreach (string member in members)
            {
                if (string.IsNullOrWhiteSpace(member))
                {
                    refusal = $"A soma {kind} tem um canal em branco na composição.";
                    return false;
                }

                if (car.Channels.All(channel => !string.Equals(channel.ChannelId, member, StringComparison.Ordinal)))
                {
                    refusal = $"O canal '{member}' da soma {kind} não existe no projeto.";
                    return false;
                }

                // A channel named twice would play twice in the capture and once in the prediction.
                if (!declared.Add(member))
                {
                    refusal = $"O canal '{member}' aparece mais de uma vez na soma {kind}.";
                    return false;
                }
            }

            // The order does not matter — a sum is a set of channels playing together — but the SET must be the one the
            // protocol plays. [sub, mb-r] sent as the left bass sum is refused rather than compared at the wrong side.
            if (!declared.SetEquals(required))
            {
                refusal =
                    $"A soma {kind} toca {string.Join(" + ", required)}, e a captura declarou " +
                    $"{string.Join(" + ", members)}. Use a composição do protocolo.";
                return false;
            }

            expected = required;
            return true;
        }

        if (string.IsNullOrWhiteSpace(groupId))
        {
            refusal = "Informe a soma verificada: uma das quatro do protocolo, ou o grupo a que ela pertence.";
            return false;
        }

        if (members is not { Count: >= 2 })
        {
            refusal = "Informe ao menos dois canais do projeto que tocaram juntos nesta soma.";
            return false;
        }

        // A set, so a member named twice is refused for a group sum exactly as it is for a named one: the channel would
        // play once in the capture and twice in the report.
        var resolved = new HashSet<string>(members.Count, StringComparer.Ordinal);
        var order = new List<string>(members.Count);
        foreach (string member in members)
        {
            if (string.IsNullOrWhiteSpace(member) ||
                car.Channels.All(channel => !string.Equals(channel.ChannelId, member, StringComparison.Ordinal)))
            {
                refusal = $"O canal '{member}' da soma '{groupId}' não existe no projeto.";
                return false;
            }

            if (!resolved.Add(member))
            {
                refusal = $"O canal '{member}' aparece mais de uma vez na soma '{groupId}'.";
                return false;
            }

            order.Add(member);
        }

        expected = Array.AsReadOnly(order.ToArray());
        return true;
    }
}
