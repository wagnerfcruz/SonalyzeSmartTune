using System.Globalization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning.Import;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Api.Endpoints;

public sealed record ImportRewResponse(
    string Id,
    string Name,
    string ChannelId,
    ChannelRole Role,
    ChannelSide Side,
    string PointId,
    string RoundId,
    int SampleRateHz,
    double ArrivalSamples,
    CaptureSource Source);

public static class ImportEndpoints
{
    public const long MaxBodyBytes = 64 * 1024 * 1024;

    public static IEndpointRouteBuilder MapImportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/measure/import-rew", ImportRew);
        return endpoints;
    }

    /// <summary>Imports a raw REW text body. The query supplies channelId, role, side, pointId, roundId,
    /// and optionally timingOffsetSeconds in REW's sign convention.</summary>
    public static async Task<Results<JsonHttpResult<ImportRewResponse>, ProblemHttpResult>> ImportRew(
        HttpRequest request, WizardSessionState state, CancellationToken cancellationToken = default)
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            return TooLarge();
        }

        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeLimit)
        {
            // Kestrel enforces this while reading, including uploads without Content-Length.
            sizeLimit.MaxRequestBodySize = MaxBodyBytes;
        }

        IQueryCollection query = request.Query;
        string channelId = query["channelId"].ToString();
        string pointId = query["pointId"].ToString();
        string roundId = query["roundId"].ToString();
        if (string.IsNullOrWhiteSpace(channelId) || string.IsNullOrWhiteSpace(roundId) || !IsMicrophonePoint(pointId) ||
            !Enum.TryParse(query["role"].ToString(), ignoreCase: true, out ChannelRole role) || !Enum.IsDefined(role) ||
            !Enum.TryParse(query["side"].ToString(), ignoreCase: true, out ChannelSide side) || !Enum.IsDefined(side))
        {
            return InvalidRequest("INVALID_REQUEST", "Informe canal, papel, lado, ponto de microfone e rodada válidos.");
        }

        double offsetSeconds = 0;
        if (query.TryGetValue("timingOffsetSeconds", out var offset) &&
            (!double.TryParse(offset.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out offsetSeconds) ||
                !double.IsFinite(offsetSeconds)))
        {
            return InvalidRequest("REW_INVALID_TIMING_OFFSET", "Informe um deslocamento de tempo finito em segundos.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        RoundDocument? round = snapshot.Rounds.FirstOrDefault(candidate => candidate.Id == roundId);
        if (round is null)
        {
            return InvalidRequest("UNKNOWN_ROUND", "Selecione uma rodada existente no projeto.");
        }

        ChannelSetup? channel = snapshot.Car.Channels.FirstOrDefault(candidate => candidate.ChannelId == channelId);
        if (channel is null)
        {
            return InvalidRequest("UNKNOWN_CHANNEL", "Selecione um canal existente no projeto.");
        }
        if (channel.Role != role || channel.Side != side)
        {
            return InvalidRequest("CHANNEL_METADATA_MISMATCH", "Informe o papel e o lado cadastrados para o canal.");
        }

        // A verification sum can also come from the REW (Req. 23.1): the query says which sum it is and which channels
        // played together, and the record is stored with that composition instead of as another channel's capture.
        CaptureKind kind = CaptureKind.Acoustic;
        SumKind? sum = null;
        string? groupId = null;
        IReadOnlyList<string>? members = null;
        if (string.Equals(query["kind"].ToString(), nameof(CaptureKind.VerificationSum), StringComparison.OrdinalIgnoreCase))
        {
            kind = CaptureKind.VerificationSum;
            string[] memberIds = query["members"].ToString()
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (Enum.TryParse(query["sum"].ToString(), ignoreCase: true, out SumKind parsed) && Enum.IsDefined(parsed))
            {
                sum = parsed;
            }

            groupId = string.IsNullOrWhiteSpace(query["group"]) ? null : query["group"].ToString();

            // The same composition rule the native capture applies (Req. 23.1): a named sum must carry exactly the
            // channels the topology gives it, so an imported [sub, mb-r] as the left bass sum is refused here too.
            if (!SumComposition.TryResolve(sum, groupId, memberIds, snapshot.Car, out IReadOnlyList<string> expected,
                    out string? compositionRefusal))
            {
                return InvalidRequest(
                    sum is null ? SumComposition.UnknownSumCode : SumComposition.MismatchCode, compositionRefusal!);
            }

            members = expected;
        }

        var importRequest = new RewImportRequest(channelId, role, side, pointId, offsetSeconds);
        var roundContext = new RoundContext(round.Id, round.SampleRateHz);
        RewImportResult result;
        try
        {
            result = await RewImportService.ImportAsync(request.Body, importRequest, roundContext, cancellationToken);
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return TooLarge();
        }

        if (result.Failure is { } failure)
        {
            return ApiProblems.Create(StatusCodes.Status422UnprocessableEntity,
                "Importação do REW recusada", failure.Code, failure.Message);
        }

        RewImportedCapture capture = result.Capture!;
        string name = string.IsNullOrWhiteSpace(capture.MeasurementName)
            ? $"{channel.DisplayName} ({pointId})"
            : capture.MeasurementName;
        // The gates run on the imported capture too (Req. 10.1). A REW export carries neither coherence nor levels
        // (Req. 9.8), so those checks come back not evaluated and never fail the import (Req. 10.7).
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
            channelId: channelId,
            pointId: pointId,
            roundId: round.Id,
            role: role.ToString(),
            previousImpulse: null);

        var record = new StoredMeasurementRecord(
            Id: Guid.NewGuid().ToString("N"),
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
            SuggestedRole: role.ToString(),
            SuggestedSide: side.ToString(),
            SuggestedZone: ProjectMapper.ZoneFor(role),
            ChannelId: channelId,
            PointId: pointId,
            RoundId: round.Id,
            Source: capture.Source,
            Distortion: capture.Distortion,
            CalibrationApplied: capture.CalibrationApplied,
            Kind: kind,
            Sum: sum,
            GroupId: groupId,
            MemberChannelIds: members,
            Quality: verdict);

        cancellationToken.ThrowIfCancellationRequested();
        if (!state.TryAddCapture(record, round, channel))
        {
            return ApiProblems.Create(StatusCodes.Status409Conflict, "Projeto alterado", "REW_DESTINATION_CHANGED",
                "O canal ou a rodada mudou durante a importação. Selecione o destino e importe novamente.");
        }

        return TypedResults.Json(new ImportRewResponse(record.Id, name, channelId, role, side, pointId, roundId,
            capture.SampleRateHz, capture.ArrivalSamples, capture.Source), ProjectEndpoints.JsonOptions);
    }

    private static bool IsMicrophonePoint(string point) =>
        point is ['p', >= '1' and <= '9'] or ['p', 'a', >= '1' and <= '3'];

    private static ProblemHttpResult InvalidRequest(string code, string message) =>
        ApiProblems.Create(StatusCodes.Status400BadRequest, "Requisição inválida", code, message);

    private static ProblemHttpResult TooLarge() =>
        ApiProblems.Create(StatusCodes.Status413PayloadTooLarge, "Exportação do REW muito grande",
            "REW_FILE_TOO_LARGE", "O arquivo excede o limite de 64 MB.");
}
