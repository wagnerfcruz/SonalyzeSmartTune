using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning.Import;
using Resonalyze.Tuning.Import.Rew;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Resonalyze.Api.Endpoints;

/// <summary>How the bridge is configured and whether the REW is answering (T24.2).</summary>
/// <param name="Reachable">Whether the REW answered at all on the configured port.</param>
/// <param name="Host">The host the bridge talks to.</param>
/// <param name="Port">The port the bridge talks to.</param>
/// <param name="ApiVersion">The REW's API version, as its own specification states it; null when it publishes none.</param>
/// <param name="ApplicationVersion">The REW's application version; null when it states none.</param>
/// <param name="HasMeasurements">Whether the REW can list its measurements.</param>
/// <param name="HasImpulseResponse">Whether the REW can hand over an impulse response.</param>
/// <param name="CanImport">Whether this REW can feed the bridge: it is reachable and can both list measurements and hand
/// over impulse responses.</param>
/// <param name="Message">What the user should do next, in Portuguese; null when everything is ready.</param>
public sealed record RewStatusDto(
    bool Reachable,
    string Host,
    int Port,
    string? ApiVersion,
    string? ApplicationVersion,
    bool HasMeasurements,
    bool HasImpulseResponse,
    bool CanImport,
    string? Message);

/// <summary>One measurement open in the REW, as the wizard lists it.</summary>
/// <param name="Uuid">The measurement's identity in the REW; what an import is addressed to.</param>
/// <param name="Index">The measurement's position in the REW's list, for display only: it changes when measurements are
/// added or removed.</param>
/// <param name="Name">The measurement's name, as the user named it in the REW.</param>
/// <param name="Notes">The measurement's notes; null when it has none.</param>
/// <param name="Kind">What the measurement is: "ImpulseResponse" for a sweep or an IR, "StatisticalMagnitude" for an RTA,
/// a spectrum or an average, "Unknown" when the REW did not say.</param>
/// <param name="HasImpulseResponse">Whether the measurement can feed the alignment, which needs a complex response.</param>
/// <param name="IsStatisticalMagnitudeOnly">True for a magnitude that is not a response (the T21 rule): it may not be
/// treated as an impulse response anywhere.</param>
/// <param name="SampleRateHz">The rate the measurement was captured at, in Hz; null when the REW omits it.</param>
/// <param name="StartFrequencyHz">The bottom of the measured band, in Hz; null when the REW omits it.</param>
/// <param name="EndFrequencyHz">The top of the measured band, in Hz; null when the REW omits it.</param>
/// <param name="TimingReference">The timing reference the measurement used, verbatim; null when it used none.</param>
/// <param name="LoopbackDelaySeconds">The loopback delay / t = 0 offset, in seconds; null when the REW omits it.</param>
/// <param name="SignalToNoiseDb">The measurement's signal-to-noise ratio, in dB; null when the REW omits it.</param>
/// <param name="CreatedUtc">When the measurement was taken, in UTC; null when the REW omits or misstates it.</param>
/// <param name="GroupId">The group the measurement belongs to, by UUID; null when it is in none.</param>
/// <param name="GroupName">The group's name; null when it is in none.</param>
/// <param name="RawKind">The REW's own word for the measurement's type, verbatim; null when it states none.</param>
public sealed record RewMeasurementDto(
    string Uuid,
    int? Index,
    string? Name,
    string? Notes,
    string Kind,
    bool HasImpulseResponse,
    bool IsStatisticalMagnitudeOnly,
    int? SampleRateHz,
    double? StartFrequencyHz,
    double? EndFrequencyHz,
    string? TimingReference,
    double? LoopbackDelaySeconds,
    double? SignalToNoiseDb,
    DateTimeOffset? CreatedUtc,
    string? GroupId,
    string? GroupName,
    string? RawKind);

/// <summary>The measurements open in the REW, or why they cannot be listed.</summary>
/// <param name="Measurements">The measurements, in the REW's own order; empty when the list could not be read.</param>
public sealed record RewMeasurementsDto(IReadOnlyList<RewMeasurementDto> Measurements);

/// <summary>One measurement to import, and where it goes.</summary>
/// <param name="MeasurementUuid">The REW measurement's UUID.</param>
/// <param name="ChannelId">The project channel it was taken of.</param>
/// <param name="PointId">The microphone point, e.g. "p5".</param>
/// <param name="RoundId">The round it belongs to; the round's sample rate must match the measurement's.</param>
/// <param name="TimingOffsetSeconds">A REW timing offset to take back out, in seconds and in REW's sign; 0 when
/// none.</param>
public sealed record RewImportRequestDto(
    string? MeasurementUuid,
    string? ChannelId,
    string? PointId,
    string? RoundId,
    double TimingOffsetSeconds = 0);

/// <summary>A batch of measurements to import in one request.</summary>
/// <param name="Items">What to import, in the order the user asked for it.</param>
public sealed record RewImportBatchRequestDto(IReadOnlyList<RewImportRequestDto?>? Items);

/// <summary>The outcome of importing one measurement.</summary>
/// <param name="MeasurementUuid">The measurement asked for.</param>
/// <param name="CaptureId">The capture the measurement was stored as; null when it was refused. Re-importing the same
/// measurement at the same destination yields this same id.</param>
/// <param name="Name">The capture's name.</param>
/// <param name="ChannelId">The project channel it was imported to.</param>
/// <param name="PointId">The microphone point.</param>
/// <param name="RoundId">The round it joined.</param>
/// <param name="SampleRateHz">The rate of the imported response, in Hz.</param>
/// <param name="ArrivalSamples">The arrival the import recovered, in samples.</param>
/// <param name="IsUpdate">True when this import replaced a capture already in the project, which is what makes a
/// re-import idempotent.</param>
/// <param name="FailureCode">The stable code of the refusal; null when the import succeeded.</param>
/// <param name="FailureMessage">The refusal in Portuguese; null when the import succeeded.</param>
public sealed record RewImportedItemDto(
    string MeasurementUuid,
    string? CaptureId,
    string? Name,
    string? ChannelId,
    string? PointId,
    string? RoundId,
    int? SampleRateHz,
    double? ArrivalSamples,
    bool IsUpdate,
    string? FailureCode,
    string? FailureMessage)
{
    /// <summary>True when the measurement was imported.</summary>
    public bool Succeeded => FailureCode is null;
}

/// <summary>The outcome of a batch import.</summary>
/// <param name="Items">One outcome per measurement asked for, in the order they were asked for.</param>
/// <param name="ImportedCount">How many were imported.</param>
/// <param name="UpdatedCount">How many of the imported ones replaced a capture already in the project.</param>
/// <param name="RefusedCount">How many were refused.</param>
/// <param name="RewUnreachable">True when the REW went away during the batch: everything before that point was imported
/// and stands, and the session can be finished through the native capture path.</param>
/// <param name="Message">What happened, in Portuguese, when the REW went away; null otherwise.</param>
public sealed record RewImportBatchDto(
    IReadOnlyList<RewImportedItemDto> Items,
    int ImportedCount,
    int UpdatedCount,
    int RefusedCount,
    bool RewUnreachable,
    string? Message);

/// <summary>
/// The REW bridge's HTTP surface (T24.2): status, the measurements open in the REW, and importing one or many of them into
/// the open project.
/// </summary>
/// <remarks>
/// <para>The routes feed the project document and the session with the <em>same</em> impulse response: the capture the
/// import produces is stored in the session exactly as the T7 file import stores it, so the project file, the analysis
/// curves and the alignment engine all read one response, not three copies of one.</para>
/// <para>Every number in every response is finite. A value the REW did not state is null, never NaN or an infinity: a
/// JSON body that carried one would fail to serialize in <c>System.Text.Json</c> and take the whole response down with
/// it, so the DTOs are built from values already filtered at the adapter.</para>
/// </remarks>
public static class RewEndpoints
{
    /// <summary>The response JSON options: camelCase and text enums, as every other endpoint module uses.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    /// <summary>The configuration key that overrides the REW's API port.</summary>
    public const string PortConfigurationKey = "Rew:Port";

    /// <summary>The configuration key that overrides the REW's API host.</summary>
    public const string HostConfigurationKey = "Rew:Host";

    public static IEndpointRouteBuilder MapRewEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/rew/status", GetStatus);
        endpoints.MapGet("/api/rew/measurements", ListMeasurements);
        endpoints.MapPost("/api/rew/import", Import);
        return endpoints;
    }

    /// <summary><c>GET /api/rew/status</c>: whether the REW is answering and what it can do.</summary>
    public static async Task<JsonHttpResult<RewStatusDto>> GetStatus(
        IConfiguration configuration,
        IRewBridgeFactory bridges,
        CancellationToken cancellationToken = default)
    {
        RewApiEndpoint endpoint = EndpointFrom(configuration);
        using RewApiBridge bridge = bridges.Create(endpoint);
        RewCapabilities capabilities = await bridge.DiscoverAsync(cancellationToken).ConfigureAwait(false);

        bool canImport = capabilities.Reachable && capabilities.HasMeasurements && capabilities.HasImpulseResponse;
        return TypedResults.Json(
            new RewStatusDto(
                Reachable: capabilities.Reachable,
                Host: endpoint.Host,
                Port: endpoint.Port,
                ApiVersion: capabilities.ApiVersion,
                ApplicationVersion: capabilities.ApplicationVersion,
                HasMeasurements: capabilities.HasMeasurements,
                HasImpulseResponse: capabilities.HasImpulseResponse,
                CanImport: canImport,
                Message: StatusMessage(capabilities, canImport, endpoint)),
            JsonOptions);
    }

    /// <summary>
    /// <c>GET /api/rew/measurements</c>: the measurements open in the REW. A REW that is closed answers 503 with the
    /// reason, not an empty list, so the wizard can tell "nothing measured" from "nothing to measure with".
    /// </summary>
    public static async Task<Results<JsonHttpResult<RewMeasurementsDto>, ProblemHttpResult>> ListMeasurements(
        IConfiguration configuration,
        IRewBridgeFactory bridges,
        CancellationToken cancellationToken = default)
    {
        using RewApiBridge bridge = bridges.Create(EndpointFrom(configuration));
        RewApiResult<IReadOnlyList<RewMeasurementSummary>> listing = await bridge
            .ListMeasurementsAsync(cancellationToken).ConfigureAwait(false);

        if (listing.Failure is { } failure)
        {
            return ApiProblems.Create(StatusFor(failure.Code), "Ponte com o REW", failure.Code, failure.Message);
        }

        var measurements = new List<RewMeasurementDto>(listing.Value!.Count);
        foreach (RewMeasurementSummary summary in listing.Value)
        {
            measurements.Add(ToDto(summary));
        }

        return TypedResults.Json(new RewMeasurementsDto(measurements), JsonOptions);
    }

    /// <summary>
    /// <c>POST /api/rew/import</c>: imports one or many REW measurements into the open project. A single measurement is a
    /// batch of one, so the wizard has one contract to handle.
    /// </summary>
    /// <remarks>
    /// A refused measurement is reported in the item, not as the request's status: in a batch of eight, six imports and two
    /// refusals is a successful request whose answer says which two failed and why. The request itself fails only when it
    /// is malformed — no items, or a project that is not open.
    /// </remarks>
    public static async Task<Results<JsonHttpResult<RewImportBatchDto>, ProblemHttpResult>> Import(
        RewImportBatchRequestDto? request,
        WizardSessionState state,
        IConfiguration configuration,
        IRewBridgeFactory bridges,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (request?.Items is not { Count: > 0 } items)
        {
            return ApiProblems.Create(StatusCodes.Status400BadRequest, "Requisição inválida",
                "REW_IMPORT_EMPTY", "Informe ao menos uma medição do REW para importar.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        if (snapshot.Rounds.Count == 0)
        {
            return ApiProblems.Create(StatusCodes.Status409Conflict, "Projeto sem rodada", "REW_NO_ROUND",
                "Abra uma rodada no projeto antes de importar medições do REW.");
        }

        var destinations = new List<RewImportItem>(items.Count);
        foreach (RewImportRequestDto? item in items)
        {
            if (ResolveDestination(item, snapshot, out RewImportItem? resolved, out string? code, out string? message))
            {
                destinations.Add(resolved!);
            }
            else
            {
                return ApiProblems.Create(StatusCodes.Status400BadRequest, "Requisição inválida", code!, message!);
            }
        }

        using RewApiBridge bridge = bridges.Create(EndpointFrom(configuration));
        var service = new RewImportBatchService(bridge);
        var existing = new HashSet<string>(
            snapshot.Captures.Select(capture => capture.Id), StringComparer.Ordinal);

        RewImportBatch batch = await service
            .ImportAsync(destinations, snapshot.Rounds, existing, cancellationToken).ConfigureAwait(false);

        // Applying each successful item as it arrives is what keeps a REW that goes away mid-batch from leaving the project
        // inconsistent: what was imported is committed, what was not is reported, and the identity makes the retry safe.
        var results = new List<RewImportedItemDto>(batch.Items.Count);
        foreach (RewImportedItem outcome in batch.Items)
        {
            if (!outcome.Succeeded)
            {
                results.Add(Refused(outcome));
                continue;
            }

            RewImportedCapture capture = outcome.Capture!;
            StoredMeasurementRecord? stored = Store(state, snapshot, outcome, capture, out bool isUpdate);
            if (stored is null)
            {
                results.Add(new RewImportedItemDto(
                    outcome.Item.MeasurementUuid, null, null, outcome.Item.Destination.ChannelId,
                    outcome.Item.Destination.PointId, outcome.Item.Destination.RoundId, null, null, false,
                    "REW_DESTINATION_CHANGED",
                    "O canal ou a rodada mudou durante a importação. Selecione o destino e importe novamente."));
                continue;
            }

            results.Add(new RewImportedItemDto(
                outcome.Item.MeasurementUuid,
                stored.Id,
                stored.Name,
                stored.ChannelId,
                stored.PointId,
                stored.RoundId,
                stored.SampleRate,
                capture.ArrivalSamples,
                isUpdate,
                FailureCode: null,
                FailureMessage: null));
        }

        int imported = results.Count(item => item.Succeeded);
        return TypedResults.Json(
            new RewImportBatchDto(
                Array.AsReadOnly(results.ToArray()),
                imported,
                results.Count(item => item.Succeeded && item.IsUpdate),
                results.Count - imported,
                batch.RewUnreachable,
                batch.RewUnreachable ? UnreachableMessage(imported) : null),
            JsonOptions);
    }

    /// <summary>
    /// Stores one imported capture in the session, exactly as the T7 file import does, and returns the record the session
    /// holds — or null when the destination stopped belonging to the project while the REW was being read.
    /// </summary>
    private static StoredMeasurementRecord? Store(
        WizardSessionState state,
        WizardSessionSnapshot snapshot,
        RewImportedItem outcome,
        RewImportedCapture capture,
        out bool isUpdate)
    {
        isUpdate = false;
        RoundDocument? round = snapshot.Rounds.FirstOrDefault(
            candidate => string.Equals(candidate.Id, outcome.Item.Destination.RoundId, StringComparison.Ordinal));
        ChannelSetup? channel = snapshot.Car.Channels.FirstOrDefault(
            candidate => string.Equals(candidate.ChannelId, outcome.Item.Destination.ChannelId, StringComparison.Ordinal));
        if (round is null || channel is null)
        {
            return null;
        }

        // The capture's id is derived from the measurement and its destination, so a re-import lands on the same record:
        // the session's store is keyed by id, so this is an update rather than a duplicate.
        string id = outcome.Identity!.CaptureId;
        string name = string.IsNullOrWhiteSpace(capture.MeasurementName)
            ? $"{channel.DisplayName} ({outcome.Item.Destination.PointId})"
            : capture.MeasurementName;

        // The gates run on the imported capture too, as on the T7 path: a REW export carries neither coherence nor levels,
        // so those checks come back not evaluated and never fail the import.
        QualityVerdict verdict = QualityGateRunner.Evaluate(
            snapshot,
            impulse: capture.ImpulseResponse,
            sampleRateHz: capture.SampleRateHz,
            coherence: capture.Coherence,
            micPeakDbfs: null,
            loopbackPeakDbfs: null,
            hasLoopbackReference: capture.HasLoopbackReference,
            clipping: null,
            lowFrequencyHz: capture.LowFrequencyHz,
            highFrequencyHz: capture.HighFrequencyHz,
            channelId: channel.ChannelId,
            pointId: outcome.Item.Destination.PointId,
            roundId: round.Id,
            role: outcome.Item.Destination.Role.ToString(),
            previousImpulse: null);

        var record = new StoredMeasurementRecord(
            Id: id,
            Name: name,
            SampleRate: capture.SampleRateHz,
            PeakIndex: capture.PeakIndex,
            ImpulseResponse: capture.ImpulseResponse,
            ComplexImpulseResponse: MeasurementSessionStore.ToComplexImpulseResponse(capture.ImpulseResponse),
            Coherence: capture.Coherence,
            HasLoopbackReference: capture.HasLoopbackReference,
            LowFrequencyHz: capture.LowFrequencyHz,
            HighFrequencyHz: capture.HighFrequencyHz,
            CreatedAtUtc: DateTime.UtcNow,
            SuggestedRole: outcome.Item.Destination.Role.ToString(),
            SuggestedSide: outcome.Item.Destination.Side.ToString(),
            SuggestedZone: ProjectMapper.ZoneFor(outcome.Item.Destination.Role),
            ChannelId: channel.ChannelId,
            PointId: outcome.Item.Destination.PointId,
            RoundId: round.Id,
            Source: capture.Source,
            Distortion: capture.Distortion,
            CalibrationApplied: capture.CalibrationApplied,
            Quality: verdict);

        return state.TryAddCapture(record, round, channel, out isUpdate) ? record : null;
    }

    /// <summary>
    /// Resolves one requested item against the open project: the channel must exist with the role and side it declares,
    /// the point must be a microphone point, and the round must exist. A destination that does not resolve is refused
    /// before the REW is read at all.
    /// </summary>
    private static bool ResolveDestination(
        RewImportRequestDto? item,
        WizardSessionSnapshot snapshot,
        out RewImportItem? resolved,
        out string? code,
        out string? message)
    {
        resolved = null;
        code = null;
        message = null;

        if (item is null || string.IsNullOrWhiteSpace(item.MeasurementUuid))
        {
            code = "REW_MEASUREMENT_UUID_REQUIRED";
            message = "Informe o UUID da medição do REW em cada item.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(item.ChannelId) || string.IsNullOrWhiteSpace(item.RoundId) ||
            !IsMicrophonePoint(item.PointId))
        {
            code = "INVALID_REQUEST";
            message = "Informe canal, ponto de microfone e rodada válidos para cada medição.";
            return false;
        }

        if (!double.IsFinite(item.TimingOffsetSeconds))
        {
            code = "REW_INVALID_TIMING_OFFSET";
            message = "Informe um deslocamento de tempo finito em segundos.";
            return false;
        }

        ChannelSetup? channel = snapshot.Car.Channels.FirstOrDefault(
            candidate => string.Equals(candidate.ChannelId, item.ChannelId, StringComparison.Ordinal));
        if (channel is null)
        {
            code = "UNKNOWN_CHANNEL";
            message = "Selecione um canal existente no projeto.";
            return false;
        }

        if (snapshot.Rounds.All(candidate => !string.Equals(candidate.Id, item.RoundId, StringComparison.Ordinal)))
        {
            code = "UNKNOWN_ROUND";
            message = "Selecione uma rodada existente no projeto.";
            return false;
        }

        resolved = new RewImportItem(
            item.MeasurementUuid,
            new RewImportDestination(
                channel.ChannelId,
                channel.Role,
                channel.Side,
                item.PointId!,
                item.RoundId!,
                item.TimingOffsetSeconds));
        return true;
    }

    private static RewImportedItemDto Refused(RewImportedItem outcome) => new(
        outcome.Item.MeasurementUuid,
        CaptureId: null,
        Name: null,
        outcome.Item.Destination.ChannelId,
        outcome.Item.Destination.PointId,
        outcome.Item.Destination.RoundId,
        SampleRateHz: null,
        ArrivalSamples: null,
        IsUpdate: false,
        outcome.Failure?.Code ?? "REW_IMPORT_REFUSED",
        outcome.Failure?.Message ?? "A medição do REW não pôde ser importada.");

    private static RewMeasurementDto ToDto(RewMeasurementSummary summary) => new(
        Uuid: summary.Uuid,
        Index: summary.Index,
        Name: summary.Name,
        Notes: summary.Notes,
        Kind: summary.Kind.ToString(),
        HasImpulseResponse: summary.HasImpulseResponse,
        IsStatisticalMagnitudeOnly: summary.IsStatisticalMagnitudeOnly,
        SampleRateHz: summary.SampleRateHz,
        StartFrequencyHz: Finite(summary.StartFrequencyHz),
        EndFrequencyHz: Finite(summary.EndFrequencyHz),
        TimingReference: summary.TimingReference,
        LoopbackDelaySeconds: Finite(summary.LoopbackDelaySeconds),
        SignalToNoiseDb: Finite(summary.SignalToNoiseDb),
        CreatedUtc: summary.CreatedUtc,
        GroupId: summary.GroupId,
        GroupName: summary.GroupName,
        RawKind: summary.RawKind);

    // A value the REW stated as NaN or an infinity is not a value: it is absence, and the JSON carries null.
    private static double? Finite(double? value) => value is { } number && double.IsFinite(number) ? number : null;

    private static string? StatusMessage(RewCapabilities capabilities, bool canImport, RewApiEndpoint endpoint)
    {
        if (!capabilities.Reachable)
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"O REW não está acessível em {endpoint.Host}:{endpoint.Port}. Abra o REW e ative a API nas preferências dele, ou confira a porta configurada.");
        }

        if (!canImport)
        {
            return "O REW responde, mas não oferece as leituras de que a ponte precisa (lista de medições e resposta ao impulso). " +
                   "Atualize o REW ou use a importação por arquivo.";
        }

        return null;
    }

    private static string UnreachableMessage(int imported) => imported > 0
        ? $"O REW deixou de responder durante a importação. As {imported} medições já importadas estão no projeto; " +
          "reabra o REW e importe as restantes, ou conclua a sessão pela captura nativa."
        : "O REW deixou de responder durante a importação. Reabra o REW e importe de novo, ou conclua a sessão pela captura nativa.";

    private static int StatusFor(string code) => code switch
    {
        RewApiCodes.Unreachable => StatusCodes.Status503ServiceUnavailable,
        RewApiCodes.Timeout => StatusCodes.Status504GatewayTimeout,
        _ => StatusCodes.Status502BadGateway
    };

    /// <summary>The endpoint the request is served under: the configured host and port, or the REW's own.</summary>
    internal static RewApiEndpoint EndpointFrom(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string? host = configuration[HostConfigurationKey];
        int? port = int.TryParse(
            configuration[PortConfigurationKey], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : null;
        return RewApiEndpoint.From(host, port);
    }

    private static bool IsMicrophonePoint(string? point) =>
        point is ['p', >= '1' and <= '9'] or ['p', 'a', >= '1' and <= '3'];

    private static JsonSerializerOptions CreateJsonOptions()
    {
        JsonSerializerOptions options = new HttpJsonOptions().SerializerOptions;
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
