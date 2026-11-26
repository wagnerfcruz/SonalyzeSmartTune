using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Resonalyze.Api.Endpoints;

/// <summary>One verified repetition the drift check compares against, as the request names it.</summary>
/// <param name="CaptureId">The id of an earlier capture in the session.</param>
public sealed record QualityRepetitionDto(string CaptureId);

/// <summary>Request body for <c>POST /api/quality/evaluate</c>.</summary>
/// <param name="CaptureId">The session capture to evaluate.</param>
/// <param name="Role">The channel's role, which picks the band the gates read; the project's channel when null.</param>
/// <param name="BandLowHz">Overrides the lower edge of the driver's band.</param>
/// <param name="BandHighHz">Overrides the upper edge of the driver's band.</param>
/// <param name="PreviousCaptureIds">Earlier captures to measure drift against; an earlier repetition of the same channel,
/// point and round when empty.</param>
/// <param name="CalibrationText">A microphone calibration in the two-column text format; when present, the check reports
/// the corrected levels (Req. 10.11).</param>
public sealed record EvaluateQualityRequest(
    string CaptureId,
    string? Role = null,
    double? BandLowHz = null,
    double? BandHighHz = null,
    IReadOnlyList<string>? PreviousCaptureIds = null,
    string? CalibrationText = null);

/// <summary>The gates' verdict on one capture, with the driver's band it was read in.</summary>
/// <param name="CaptureId">The capture evaluated.</param>
/// <param name="ChannelId">Its channel, when the project knows it.</param>
/// <param name="BandLowHz">Lower edge of the driver's band, in Hz.</param>
/// <param name="BandHighHz">Upper edge of the driver's band, in Hz.</param>
/// <param name="Verdict">The verdict: the worst check, and every check with its message.</param>
public sealed record QualityVerdictDto(
    string CaptureId,
    string? ChannelId,
    double BandLowHz,
    double BandHighHz,
    QualityVerdict Verdict);

/// <summary>One channel's progress through the capture protocol (Req. 11.8, 20.2).</summary>
public sealed record ChannelProgressDto(
    string ChannelId,
    ChannelRole Role,
    IReadOnlyList<string> RequiredPoints,
    IReadOnlyList<string> MissingPoints,
    int Completed,
    int Required,
    bool IsComplete);

/// <summary>The protocol's state for the open project (Req. 11.1–11.3, 11.8, 20.2).</summary>
/// <param name="ListeningPosition">The listening position the protocol reads.</param>
/// <param name="PassengerPointsOffered">pa1–pa3 are offered, and never required, with "Ambos" (Req. 3.3).</param>
/// <param name="Channels">Every channel's progress.</param>
/// <param name="Blocked">The solution step is blocked because some channel has a missing point (Req. 11.8).</param>
/// <param name="MissingPoints">The missing points as "canal/ponto", ready to show (Req. 11.8).</param>
/// <param name="RequiredCount">Points the protocol requires across every channel.</param>
/// <param name="CompletedCount">Required points already captured and accepted.</param>
/// <param name="SubwooferSweepStartHz">The sweep start the subwoofer needs (Req. 11.9).</param>
/// <param name="SubwooferConfirmationRequired">No high-pass is declared for the subwoofer, so the wizard must ask for the
/// explicit "nenhum subsônico ativo" confirmation (Req. 11.10).</param>
public sealed record ProtocolDto(
    ListeningPosition ListeningPosition,
    bool PassengerPointsOffered,
    IReadOnlyList<ChannelProgressDto> Channels,
    bool Blocked,
    IReadOnlyList<string> MissingPoints,
    int RequiredCount,
    int CompletedCount,
    double SubwooferSweepStartHz,
    bool SubwooferConfirmationRequired);

/// <summary>
/// The quality gate endpoints (Req. 10.1, 11.8): <c>POST /api/quality/evaluate</c> evaluates one session capture and
/// <c>GET /api/quality/protocol</c> reports the protocol's state for the open project. The handlers are static so tests
/// call them without a running server.
/// </summary>
public static class QualityEndpoints
{
    public const string UnknownCaptureCode = "UNKNOWN_CAPTURE";
    public const string InvalidRequestCode = "INVALID_REQUEST";

    /// <summary>Response JSON options matching the other endpoint modules (camelCase, text enums).</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    public static IEndpointRouteBuilder MapQualityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/quality/evaluate", Evaluate);
        endpoints.MapGet("/api/quality/protocol", GetProtocol);
        return endpoints;
    }

    /// <summary><c>POST /api/quality/evaluate</c>: runs the gates on one session capture and records the verdict on it
    /// (Req. 10.1).</summary>
    public static Results<JsonHttpResult<QualityVerdictDto>, ProblemHttpResult> Evaluate(
        EvaluateQualityRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (request is null || string.IsNullOrWhiteSpace(request.CaptureId))
        {
            return Invalid("Informe a captura a avaliar.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        StoredMeasurementRecord? record = snapshot.Captures
            .FirstOrDefault(candidate => string.Equals(candidate.Id, request.CaptureId, StringComparison.Ordinal));
        if (record is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status404NotFound, "Captura não encontrada", UnknownCaptureCode,
                "A captura informada não está na sessão de medição.");
        }

        string? channelId = record.ChannelId;
        DriverBand band = ResolveBand(request, snapshot, channelId, record);
        if (band.HighHz <= band.LowHz)
        {
            return Invalid("A banda do driver precisa ter a frequência alta acima da baixa.");
        }

        IReadOnlyList<double>? previous = PreviousImpulse(request, snapshot, record);
        ProjectSnapshot project = ToSnapshot(snapshot);
        bool? filtersDeclared = project.FiltersDeclared(record.RoundId, record.ChannelId);

        var evidence = new CaptureEvidence(
            ImpulseResponse: record.ImpulseResponse,
            SampleRateHz: record.SampleRate,
            Coherence: record.Coherence,
            MicPeakDbfs: record.MicPeakDbfs,
            LoopbackPeakDbfs: record.LoopbackPeakDbfs,
            HasLoopbackReference: record.HasLoopbackReference,
            Clipping: record.ClippingDetected,
            LowFrequencyHz: record.LowFrequencyHz,
            HighFrequencyHz: record.HighFrequencyHz);

        QualityVerdict verdict = QualityGates.Evaluate(
            evidence, new GateContext(Band: band, PreviousRepetition: previous, FiltersDeclared: filtersDeclared));

        // A calibration is applied to the displayed magnitude and to the level reads once it is loaded (Req. 10.11);
        // the capture records that it was, so the project and the curves agree on what the user heard.
        bool calibrationLoaded = CalibrationApplication.Load(request.CalibrationText).IsLoaded;

        StoredMeasurementRecord updated = record with
        {
            Quality = verdict,
            QualityWarnings = Warnings(verdict),
            CalibrationApplied = record.CalibrationApplied || calibrationLoaded
        };
        state.UpdateCapture(updated);

        return TypedResults.Json(
            new QualityVerdictDto(record.Id, channelId, band.LowHz, band.HighHz, verdict), JsonOptions);
    }

    /// <summary><c>GET /api/quality/protocol</c>: the protocol's state for the open project (Req. 11.8).</summary>
    public static JsonHttpResult<ProtocolDto> GetProtocol(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProtocolStatus status = CaptureProtocol.Status(ToSnapshot(snapshot));

        var channels = new List<ChannelProgressDto>(status.Channels.Count);
        foreach (ChannelProtocolStatus channel in status.Channels)
        {
            channels.Add(new ChannelProgressDto(
                channel.ChannelId,
                channel.Role,
                channel.RequiredPoints,
                channel.MissingPoints,
                channel.CompletedCount,
                channel.RequiredCount,
                channel.IsComplete));
        }

        bool subwooferConfirmationRequired = RequiresSubwooferConfirmation(snapshot);

        return TypedResults.Json(
            new ProtocolDto(
                ListeningPosition: snapshot.Car.ListeningPosition,
                PassengerPointsOffered: status.PassengerPointsOffered,
                Channels: channels,
                Blocked: !status.IsComplete,
                MissingPoints: status.MissingPoints,
                RequiredCount: status.RequiredCount,
                CompletedCount: status.CompletedCount,
                SubwooferSweepStartHz: CaptureProtocol.SubwooferSweepStartHz,
                SubwooferConfirmationRequired: subwooferConfirmationRequired),
            JsonOptions);
    }

    /// <summary>The protocol's view of a session snapshot (Req. 11.8).</summary>
    public static ProjectSnapshot ToSnapshot(WizardSessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var captures = new List<ProtocolCapture>(snapshot.Captures.Count);
        foreach (StoredMeasurementRecord record in snapshot.Captures)
        {
            if (string.IsNullOrWhiteSpace(record.ChannelId) || string.IsNullOrWhiteSpace(record.PointId))
            {
                continue;
            }

            captures.Add(new ProtocolCapture(
                record.ChannelId,
                record.PointId,
                record.Quality?.Overall,
                record.Kind,
                record.RoundId));
        }

        return new ProjectSnapshot(snapshot.Car, snapshot.Rounds, snapshot.ConfigVersions, captures);
    }

    private static bool RequiresSubwooferConfirmation(WizardSessionSnapshot snapshot)
    {
        ChannelSetup? subwoofer = snapshot.Car.Channels.FirstOrDefault(channel => channel.Role == ChannelRole.Subwoofer);
        if (subwoofer is null)
        {
            return false;
        }

        foreach (ConfigVersion version in snapshot.ConfigVersions)
        {
            foreach (ChannelConfig config in version.Channels)
            {
                if (string.Equals(config.ChannelId, subwoofer.ChannelId, StringComparison.Ordinal) &&
                    config.HighPass is not null)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static DriverBand ResolveBand(
        EvaluateQualityRequest request, WizardSessionSnapshot snapshot, string? channelId, StoredMeasurementRecord record)
    {
        if (request.BandLowHz is { } low && request.BandHighHz is { } high &&
            double.IsFinite(low) && double.IsFinite(high) && low > 0.0)
        {
            return new DriverBand(low, high);
        }

        string? role = request.Role;
        if (string.IsNullOrWhiteSpace(role))
        {
            role = snapshot.Car.Channels
                .FirstOrDefault(channel => string.Equals(channel.ChannelId, channelId, StringComparison.Ordinal))
                ?.Role.ToString()
                ?? record.SuggestedRole;
        }

        return DriverBand.ForRole(role);
    }

    private static IReadOnlyList<double>? PreviousImpulse(
        EvaluateQualityRequest request, WizardSessionSnapshot snapshot, StoredMeasurementRecord record)
    {
        if (request.PreviousCaptureIds is { Count: > 0 } ids)
        {
            foreach (string id in ids)
            {
                StoredMeasurementRecord? earlier = snapshot.Captures
                    .FirstOrDefault(candidate => string.Equals(candidate.Id, id, StringComparison.Ordinal));
                if (earlier is not null && earlier.SampleRate == record.SampleRate && earlier.ImpulseResponse.Length > 0)
                {
                    return earlier.ImpulseResponse;
                }
            }

            return null;
        }

        if (string.IsNullOrWhiteSpace(record.RoundId) || string.IsNullOrWhiteSpace(record.ChannelId) ||
            string.IsNullOrWhiteSpace(record.PointId))
        {
            return null;
        }

        StoredMeasurementRecord? previous = null;
        foreach (StoredMeasurementRecord candidate in snapshot.Captures)
        {
            if (candidate.CreatedAtUtc <= record.CreatedAtUtc &&
                candidate.SampleRate == record.SampleRate &&
                candidate.Kind == CaptureKind.Acoustic &&
                string.Equals(candidate.RoundId, record.RoundId, StringComparison.Ordinal) &&
                string.Equals(candidate.ChannelId, record.ChannelId, StringComparison.Ordinal) &&
                string.Equals(candidate.PointId, record.PointId, StringComparison.Ordinal) &&
                candidate.ImpulseResponse.Length > 0)
            {
                previous = candidate;
            }
        }

        return previous?.ImpulseResponse;
    }

    private static string[]? Warnings(QualityVerdict verdict)
    {
        var messages = new List<string>();
        foreach (QualityCheck check in verdict.Checks)
        {
            if (check.Status is CheckStatus.Warning or CheckStatus.Failed)
            {
                messages.Add(check.Message);
            }
        }

        return messages.Count > 0 ? messages.ToArray() : null;
    }

    private static ProblemHttpResult Invalid(string message) =>
        ApiProblems.Create(StatusCodes.Status400BadRequest, "Requisição inválida", InvalidRequestCode, message);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }
}
