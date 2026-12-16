using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Api.Services;

/// <summary>
/// The destination a wizard capture is bound to, resolved BEFORE the sweep (Req. 8.1, 9.8): the channel, the microphone
/// point, the round and the rate the round was declared at. A capture that names a destination the project cannot serve is
/// refused before the hardware plays anything, so a sweep is never spent on a capture that cannot be stored.
/// </summary>
/// <param name="Round">The round the capture belongs to.</param>
/// <param name="Channel">The channel the capture belongs to.</param>
/// <param name="PointId">The canonical microphone point.</param>
/// <param name="SampleRateHz">The rate the round was declared at; the capture must run at it.</param>
public sealed record WizardCaptureDestination(
    RoundDocument Round,
    ChannelSetup Channel,
    string PointId,
    int SampleRateHz);

/// <summary>
/// Resolves and re-checks a wizard capture's destination against the project (Req. 8.1). The resolution happens before the
/// sweep and the re-check after it, against the SAME round and channel instances: a project that changed while the sweep
/// was running must not receive the capture, and the check is by reference so a reloaded project — which builds new
/// instances — is refused rather than silently accepted.
/// </summary>
public static class WizardCaptureDestinationResolver
{
    /// <summary>
    /// Resolves the destination a capture names, or the refusal to answer with. A capture with no channel, point or round
    /// is a standalone measurement and is not bound to the wizard: it resolves to null with no refusal.
    /// </summary>
    /// <param name="snapshot">The project as it is now.</param>
    /// <param name="channelId">The channel the capture names; null for a standalone measurement.</param>
    /// <param name="pointId">The microphone point; null for a standalone measurement.</param>
    /// <param name="roundId">The round; null for a standalone measurement.</param>
    /// <param name="sampleRateHz">The rate the capture will run at.</param>
    /// <param name="destination">The resolved destination, or null for a standalone measurement.</param>
    /// <param name="refusal">The reason in Portuguese when the destination cannot be served.</param>
    public static bool TryResolve(
        WizardSessionSnapshot snapshot,
        string? channelId,
        string? pointId,
        string? roundId,
        int sampleRateHz,
        out WizardCaptureDestination? destination,
        out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        destination = null;
        refusal = null;

        bool standalone = string.IsNullOrWhiteSpace(channelId) &&
                          string.IsNullOrWhiteSpace(pointId) &&
                          string.IsNullOrWhiteSpace(roundId);
        if (standalone)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(channelId) || string.IsNullOrWhiteSpace(pointId) ||
            string.IsNullOrWhiteSpace(roundId))
        {
            refusal = "Uma captura do assistente precisa do canal, do ponto de microfone e da rodada. " +
                      "Informe os três, ou nenhum deles para uma medição avulsa.";
            return false;
        }

        RoundDocument? round = snapshot.Rounds
            .FirstOrDefault(candidate => string.Equals(candidate.Id, roundId, StringComparison.Ordinal));
        if (round is null)
        {
            refusal = $"A rodada '{roundId}' não existe no projeto. Escolha uma rodada existente antes de medir.";
            return false;
        }

        ChannelSetup? channel = snapshot.Car.Channels
            .FirstOrDefault(candidate => string.Equals(candidate.ChannelId, channelId, StringComparison.Ordinal));
        if (channel is null)
        {
            refusal = $"O canal '{channelId}' não existe no projeto. Escolha um canal existente antes de medir.";
            return false;
        }

        if (!WizardPoints.TryCanonical(pointId, channelId, out string canonical))
        {
            refusal = $"O ponto '{pointId}' não é um ponto de microfone do protocolo para o canal '{channelId}'.";
            return false;
        }

        // The rate is checked BEFORE the sweep: a round declared at 48 kHz cannot receive a capture taken at 44,1 kHz,
        // because every delay and every filter of the round is stated at the round's own rate.
        if (sampleRateHz > 0 && round.SampleRateHz > 0 && sampleRateHz != round.SampleRateHz)
        {
            refusal = $"A rodada '{round.Id}' foi declarada a {PtBr.Number(round.SampleRateHz, 0)} Hz e a captura vai " +
                      $"rodar a {PtBr.Number(sampleRateHz, 0)} Hz. Ajuste a taxa da captura para a da rodada.";
            return false;
        }

        destination = new WizardCaptureDestination(round, channel, canonical, round.SampleRateHz);
        return true;
    }

    /// <summary>
    /// Re-checks the destination AFTER the sweep, against the project as it is now: the round and the channel must still be
    /// the very instances the capture was resolved against, and the rate the hardware really ran at must be the round's.
    /// </summary>
    /// <param name="snapshot">The project as it is now.</param>
    /// <param name="destination">The destination resolved before the sweep.</param>
    /// <param name="effectiveSampleRateHz">The rate the capture really ran at.</param>
    /// <param name="refusal">The reason in Portuguese when the capture must not be stored.</param>
    public static bool StillValid(
        WizardSessionSnapshot snapshot,
        WizardCaptureDestination destination,
        int effectiveSampleRateHz,
        out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(destination);
        refusal = null;

        if (!snapshot.Rounds.Any(round => ReferenceEquals(round, destination.Round)) ||
            !snapshot.Car.Channels.Any(channel => ReferenceEquals(channel, destination.Channel)))
        {
            refusal = "O projeto mudou durante o sweep: a rodada ou o canal desta captura não existe mais. " +
                      "Confira o destino e meça novamente.";
            return false;
        }

        if (effectiveSampleRateHz > 0 && destination.SampleRateHz > 0 &&
            effectiveSampleRateHz != destination.SampleRateHz)
        {
            refusal = $"A captura rodou a {PtBr.Number(effectiveSampleRateHz, 0)} Hz e a rodada " +
                      $"'{destination.Round.Id}' foi declarada a {PtBr.Number(destination.SampleRateHz, 0)} Hz. " +
                      "A captura não foi gravada: ajuste a taxa da interface para a da rodada e repita a medição.";
            return false;
        }

        return true;
    }
}
