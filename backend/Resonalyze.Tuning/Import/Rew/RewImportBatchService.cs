using Resonalyze.Dsp;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Import.Rew;

/// <summary>One measurement the caller asked to import, and where it goes.</summary>
/// <param name="MeasurementUuid">The REW measurement's UUID.</param>
/// <param name="Destination">The channel, point and round it belongs to.</param>
public sealed record RewImportItem(string MeasurementUuid, RewImportDestination Destination);

/// <summary>The outcome of importing one measurement.</summary>
/// <param name="Item">What was asked for.</param>
/// <param name="Identity">The identity the capture earns; null when the measurement could not be read.</param>
/// <param name="Capture">The imported capture, on the round's time base; null when it was refused.</param>
/// <param name="Failure">The refusal, with its stable code and Portuguese reason; null when the import succeeded.</param>
/// <param name="IsUpdate">True when a capture with this identity is already in the project, so this import replaces it
/// rather than adding another.</param>
public sealed record RewImportedItem(
    RewImportItem Item,
    RewMeasurementIdentity? Identity,
    RewImportedCapture? Capture,
    RewApiFailure? Failure,
    bool IsUpdate)
{
    /// <summary>True when the measurement was read and imported.</summary>
    public bool Succeeded => Capture is not null;
}

/// <summary>The outcome of a batch: what was imported, what was refused, and what was already there.</summary>
/// <param name="Items">One outcome per item asked for, in the order they were asked for.</param>
/// <param name="RewUnreachable">True when the REW went away during the batch; the items after that point were not
/// attempted, and the ones before it stand.</param>
public sealed record RewImportBatch(IReadOnlyList<RewImportedItem> Items, bool RewUnreachable)
{
    /// <summary>How many items were imported.</summary>
    public int ImportedCount => Items.Count(item => item.Succeeded);

    /// <summary>How many of the imported items replaced an existing capture.</summary>
    public int UpdatedCount => Items.Count(item => item.Succeeded && item.IsUpdate);

    /// <summary>How many items were refused.</summary>
    public int RefusedCount => Items.Count(item => !item.Succeeded);
}

/// <summary>
/// Imports REW measurements into a project, one measurement at a time, in a way that survives the REW going away (T24.2).
/// </summary>
/// <remarks>
/// <para><b>Idempotency.</b> Each imported capture's id is derived from the measurement's UUID, a fingerprint of its
/// content and its destination (<see cref="RewMeasurementIdentity"/>). Importing the same measurement twice therefore
/// targets the same capture the second time and the caller updates it in place instead of adding a duplicate; the
/// metadata — quality verdict, notes, name — is recomputed on every import, so a re-import cannot lose it either. A
/// measurement the REW changed between imports has a new revision and therefore a new identity: the old capture stays as
/// the record of what was measured then, and the new one joins it.</para>
/// <para><b>Resilience.</b> The batch reads each measurement on its own. When the REW disappears — closed, crashed, or its
/// API server stopped — the item in flight is refused as unreachable and the remaining items are not attempted; everything
/// imported before it stays in the project, and the caller can finish the session through the native path. Nothing is
/// half-written: the caller applies each successful item to the project as it arrives, and the identity makes the retry
/// safe.</para>
/// </remarks>
public sealed class RewImportBatchService
{
    private readonly RewApiBridge bridge;

    /// <summary>A service over <paramref name="bridge"/>, which the caller keeps ownership of.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="bridge"/> is null.</exception>
    public RewImportBatchService(RewApiBridge bridge)
    {
        this.bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
    }

    /// <summary>
    /// Imports <paramref name="items"/> in order, stopping when the REW goes away. Each successful item carries the capture
    /// and the identity the caller stores it under; a refused item carries the reason and does not stop the batch unless
    /// the REW itself is gone.
    /// </summary>
    /// <param name="items">What to import, in the order the user asked for it.</param>
    /// <param name="rounds">The project's rounds, so a destination round's sample rate is known before the read.</param>
    /// <param name="existingCaptureIds">The captures already in the project, so an import knows whether it replaces
    /// one.</param>
    /// <param name="cancellationToken">Cancels the batch; the item in flight is abandoned and the rest is not attempted.</param>
    public async Task<RewImportBatch> ImportAsync(
        IReadOnlyList<RewImportItem> items,
        IReadOnlyList<RoundDocument> rounds,
        IReadOnlyCollection<string> existingCaptureIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(rounds);
        ArgumentNullException.ThrowIfNull(existingCaptureIds);

        var outcomes = new List<RewImportedItem>(items.Count);

        // The captures the batch has already imported count as existing for the items after them: the same measurement at
        // the same destination twice in one batch is an update of the first, exactly as it would be across two requests.
        var knownCaptureIds = new HashSet<string>(existingCaptureIds, StringComparer.Ordinal);
        bool rewGone = false;
        foreach (RewImportItem item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();

            RewImportedItem outcome = await ImportOneAsync(item, rounds, knownCaptureIds, cancellationToken)
                .ConfigureAwait(false);
            outcomes.Add(outcome);

            if (outcome is { Succeeded: true, Identity: { } identity })
            {
                knownCaptureIds.Add(identity.CaptureId);
            }

            if (outcome.Failure?.Code == RewApiCodes.Unreachable)
            {
                // The REW is gone: every further item would fail the same way, and each attempt would wait out a connect
                // timeout. Stop here; what was imported stands.
                rewGone = true;
                break;
            }
        }

        return new RewImportBatch(Array.AsReadOnly(outcomes.ToArray()), rewGone);
    }

    /// <summary>Imports one measurement, or states why it cannot be.</summary>
    public async Task<RewImportedItem> ImportOneAsync(
        RewImportItem item,
        IReadOnlyList<RoundDocument> rounds,
        IReadOnlyCollection<string> existingCaptureIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(rounds);
        ArgumentNullException.ThrowIfNull(existingCaptureIds);

        RoundDocument? round = rounds.FirstOrDefault(
            candidate => string.Equals(candidate.Id, item.Destination.RoundId, StringComparison.Ordinal));
        if (round is null)
        {
            return Refused(item, new RewApiFailure("UNKNOWN_ROUND", "Selecione uma rodada existente no projeto."));
        }

        RewApiResult<RewImpulseResponseData> read = await bridge
            .GetImpulseResponseAsync(item.MeasurementUuid, cancellationToken).ConfigureAwait(false);
        if (read.Failure is { } readFailure)
        {
            return Refused(item, readFailure);
        }

        RewImpulseResponseData data = read.Value!;

        // The identity is taken from the measurement as read, before any destination-dependent refusal, so a caller that
        // fixes a rate mismatch and retries lands on the same identity as the first attempt.
        RewMeasurementIdentity identity = RewMeasurementIdentity.For(item.MeasurementUuid, data, item.Destination);

        RewImportResult imported = RewImportService.Import(
            data, item.Destination.ToRequest(), new RoundContext(round.Id, round.SampleRateHz));
        if (imported.Failure is { } importFailure)
        {
            return new RewImportedItem(
                item, identity, null, new RewApiFailure(importFailure.Code, importFailure.Message), IsUpdate: false);
        }

        bool isUpdate = existingCaptureIds.Contains(identity.CaptureId, StringComparer.Ordinal);
        return new RewImportedItem(item, identity, imported.Capture, null, isUpdate);
    }

    private static RewImportedItem Refused(RewImportItem item, RewApiFailure failure) =>
        new(item, Identity: null, Capture: null, failure, IsUpdate: false);
}
