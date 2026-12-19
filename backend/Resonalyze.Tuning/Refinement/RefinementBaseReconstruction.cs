using System.Globalization;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Verification;

namespace Resonalyze.Tuning.Refinement;

/// <summary>
/// What the base reconstruction found (T23.1): whether the current preset's PREDICTION matches the round that measured
/// it, the sums that were compared, and — when it does not — what the user has to check before any candidate is
/// computed.
/// </summary>
/// <param name="Passed">True when every compared sum was readable, covered all its junctions, and stayed inside the
/// verification's tolerance.</param>
/// <param name="Sums">One comparison per sum the round carried, in the report's own order.</param>
/// <param name="WorstRmsErrorDb">The worst band error among the compared sums, in dB; null when none could be read.</param>
/// <param name="WorstArrivalDifferenceMs">The largest displacement between prediction and measurement, in ms; null when
/// none could be read.</param>
/// <param name="Missing">What the round still lacks for the reconstruction to mean anything, in Portuguese.</param>
/// <param name="Guidance">What to do next, in Portuguese: the reason the calculation of B is blocked, or the
/// confirmation that A is reproducible.</param>
public sealed record RefinementBaseCheck(
    bool Passed,
    IReadOnlyList<SumComparison> Sums,
    double? WorstRmsErrorDb,
    double? WorstArrivalDifferenceMs,
    IReadOnlyList<string> Missing,
    string Guidance)
{
    /// <summary>True when the candidate calculation must not run: A could not be reproduced.</summary>
    public bool BlocksCandidates => !Passed;
}

/// <summary>
/// Reconstructs the current preset — A — and confronts its prediction with what the microphone measured, before any
/// candidate B is computed (T23.1). The prediction is <see cref="VerificationService"/>'s own (T18): the raw round's
/// protected solos simulated through the applied chain, summed on the verification's shared grid and compared bin by bin
/// with the round's L, R, ALL and pair sums. Nothing here re-decides a metric; the gate reads the report the
/// verification already publishes.
/// </summary>
/// <remarks>
/// The gate is deliberately strict about what "reproduce A" means. A sum whose capture covers fewer junctions than it
/// claims is not evidence that A reproduces — it is missing evidence — and it blocks the calculation exactly as an
/// out-of-tolerance error does, with its own wording, because the two send the user to different places.
/// </remarks>
public static class RefinementBaseReconstruction
{
    /// <summary>
    /// Reconstructs A from <paramref name="inputs"/> and decides whether the candidates may be computed.
    /// </summary>
    /// <param name="inputs">The round's captures, the applied version, the profile and the context.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inputs"/> is null.</exception>
    public static RefinementBaseCheck Check(VerificationInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        IReadOnlyList<string> missing = MissingEvidence(inputs);
        if (missing.Count > 0)
        {
            return new RefinementBaseCheck(
                Passed: false,
                Sums: Array.Empty<SumComparison>(),
                WorstRmsErrorDb: null,
                WorstArrivalDifferenceMs: null,
                missing,
                Guidance(
                    "A configuração atual (A) não pode ser reconstruída porque faltam medições: " +
                    PtBr.List(missing.ToList()) + ". " +
                    "Confira o preset aplicado e a captura antes de calcular os candidatos."));
        }

        VerificationReport report = VerificationService.Verify(inputs);

        double? worstError = null;
        double? worstArrival = null;
        var unreadable = new List<string>();
        var divergent = new List<string>();
        foreach (SumComparison sum in report.Sums)
        {
            foreach (SumBand band in sum.Bands)
            {
                if (band.RmsErrorDb is { } error)
                {
                    worstError = worstError is { } previous ? Math.Max(previous, error) : error;
                }
                else
                {
                    unreadable.Add($"{sum.Key} ({band.Junction})");
                }

                if (band.ArrivalDifferenceMs is { } shift)
                {
                    double magnitude = Math.Abs(shift);
                    worstArrival = worstArrival is { } previousShift
                        ? Math.Max(previousShift, magnitude)
                        : magnitude;
                }
            }

            if (!sum.MagnitudePassed && sum.HasFullCoverage)
            {
                divergent.Add(sum.Key);
            }
        }

        if (unreadable.Count > 0)
        {
            return new RefinementBaseCheck(
                Passed: false,
                report.Sums,
                worstError,
                worstArrival,
                Array.AsReadOnly(unreadable.ToArray()),
                Guidance(
                    "A medição não cobre todas as junções das somas comparadas (" + PtBr.List(unreadable) + "). " +
                    "Refaça a captura dessas somas antes de calcular os candidatos."));
        }

        if (divergent.Count > 0)
        {
            string worst = worstError is { } value
                ? PtBr.Number(value, 2) + " dB"
                : "acima da tolerância";
            return new RefinementBaseCheck(
                Passed: false,
                report.Sums,
                worstError,
                worstArrival,
                Array.AsReadOnly(divergent.ToArray()),
                Guidance(
                    "A previsão do preset atual (A) divergiu da medição em " + PtBr.List(divergent) +
                    $", com erro de até {worst} contra a tolerância de " +
                    PtBr.Number(VerificationTolerances.ApprovalDb, 1) + " dB. " +
                    "Confira o preset aplicado no DSP e a captura antes de prosseguir: um delta calculado sobre uma base " +
                    "que não reproduz o que foi medido corrige o erro errado."));
        }

        return new RefinementBaseCheck(
            Passed: true,
            report.Sums,
            worstError,
            worstArrival,
            Array.Empty<string>(),
            "A configuração atual (A) foi reconstruída e confere com a medição: os candidatos podem ser calculados.");
    }

    /// <summary>
    /// What the round still lacks for A to be reproducible (T23.1): at least one verification sum, and — when the
    /// project has the individual captures — a raw solo of every channel the sums play. The messages are in Portuguese
    /// and name what to measure.
    /// </summary>
    /// <param name="inputs">The round's captures and the applied version.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inputs"/> is null.</exception>
    public static IReadOnlyList<string> MissingEvidence(VerificationInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        var missing = new List<string>();
        IReadOnlyList<CaptureDocument> sums = VerificationService.SumCaptures(inputs);
        if (sums.Count == 0)
        {
            missing.Add("nenhuma soma de verificação (L, R ou ALL) foi medida no preset atual");
            return Array.AsReadOnly(missing.ToArray());
        }

        // The prediction needs a raw solo of every channel the sums play; a sum missing a member's plant cannot be
        // predicted at all, and VerificationService would leave the whole sum out of the report.
        var members = new HashSet<string>(StringComparer.Ordinal);
        foreach (CaptureDocument sum in sums)
        {
            foreach (string channelId in sum.MemberChannelIds ?? Array.Empty<string>())
            {
                members.Add(channelId);
            }
        }

        foreach (string channelId in members.OrderBy(id => id, StringComparer.Ordinal))
        {
            bool hasSolo = inputs.Captures.Any(capture =>
                string.Equals(capture.ChannelId, channelId, StringComparison.Ordinal) &&
                capture.Kind == CaptureKind.Acoustic &&
                string.Equals(capture.RoundId, inputs.PlantRound, StringComparison.Ordinal));
            if (!hasSolo)
            {
                missing.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"o solo protegido do canal '{channelId}' na rodada bruta"));
            }
        }

        return Array.AsReadOnly(missing.ToArray());
    }

    private static string Guidance(string message) => message;
}
