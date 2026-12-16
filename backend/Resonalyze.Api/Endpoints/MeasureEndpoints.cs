using Microsoft.AspNetCore.Http;
using Resonalyze.Api.Services;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Api.Endpoints;

/// <summary>
/// <c>POST /api/measure</c>: one native capture, from the request to the stored measurement (Req. 8.1, 8.2, 10.1).
/// </summary>
/// <remarks>
/// The handler is a plain static method so a test can call it without a server, exactly as the import and verification
/// handlers are called. Everything it refuses — a device, a channel, a wizard destination, a busy capture — is refused
/// with a stable code and a reason in Portuguese, and the client's own cancellation is answered as a cancellation rather
/// than as a hardware failure.
/// </remarks>
public static class MeasureEndpoints
{
    /// <summary>The stable code of a capture whose project destination changed while the sweep was running.</summary>
    public const string DestinationChangedCode = "CAPTURE_DESTINATION_CHANGED";

    public static IEndpointRouteBuilder MapMeasureEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/measure", Measure);
        return endpoints;
    }

    /// <summary>Captures one measurement and stores it, in the project when the request names a wizard destination.</summary>
    public static async Task<IResult> Measure(
        MeasureRequest req,
        CancellationToken ct,
        NativeCaptureService capture,
        WizardSessionState session)
    {
        // The wizard destination is resolved BEFORE the sweep (Req. 8.1): a channel, a point, a round or a rate the project
        // cannot serve is refused with a reason instead of spending a sweep on a capture that cannot be stored.
        WizardSessionSnapshot before = session.GetSnapshot();

        // A verification sum's composition is the protocol's, not the client's (Req. 23.1): [sub, mb-r] sent as the left
        // bass sum is refused here, before the sweep, instead of being stored and compared at the wrong side.
        IReadOnlyList<string>? members = null;
        if (req.Kind == CaptureKind.VerificationSum)
        {
            if (!SumComposition.TryResolve(req.Soma, req.Grupo, req.Membros, before.Car, out IReadOnlyList<string> expected,
                    out string? compositionRefusal))
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Composição da soma inválida",
                    req.Soma is null ? SumComposition.UnknownSumCode : SumComposition.MismatchCode,
                    compositionRefusal!);
            }

            members = expected;
        }

        if (!WizardCaptureDestinationResolver.TryResolve(
                before, req.Canal, req.Ponto, req.Rodada, req.SampleRate, out WizardCaptureDestination? destination,
                out string? destinationRefusal))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Destino da captura inválido", CaptureException.InvalidInputCode,
                destinationRefusal!);
        }

        var request = new NativeCaptureRequest(
            InputDeviceId: req.InputDeviceId,
            OutputDeviceId: req.OutputDeviceId,
            MicrophoneChannel: req.MicChannel,
            LoopbackChannel: req.LoopbackChannel,
            OutputChannel: req.OutputChannel,
            SampleRate: req.SampleRate,
            SweepLength: req.SweepLength,
            SweepCount: req.SweepCount,
            SweepLevelDbfs: req.SweepLevelDbfs,
            LowFrequencyHz: req.LowFrequencyHz,
            HighFrequencyHz: req.HighFrequencyHz,
            Name: req.Name,
            SuggestedRole: req.SuggestedRole,
            SuggestedSide: req.SuggestedSide,
            SuggestedZone: req.SuggestedZone,
            ChannelId: req.Canal,
            PointId: req.Ponto,
            RoundId: req.Rodada,
            ProtectiveHpfKind: req.ProtectiveHpfKind,
            ProtectiveHpfFreqHz: req.ProtectiveHpfFreqHz,
            ProtectiveHpfSlope: req.ProtectiveHpfSlope,
            // A verification sum is a capture of several channels playing together: the kind and the composition travel
            // with the request, so the stored record says what it measured instead of looking like another channel's
            // acoustic capture (Req. 23.1).
            Kind: req.Kind,
            ProfileRevision: $"preset:{before.Profile.PresetId}",
            RotationLawRevision: PhaseRotationLaws.RevisionOf(before.Profile));

        try
        {
            // The service owns the sweep, the runs and the deconvolution; the endpoint only resolves the devices and maps
            // the result onto the session (Req. 8.1, 26.1).
            NativeCaptureResult captured = await capture.CaptureAsync(request, ct);

            string measurementName = string.IsNullOrWhiteSpace(req.Name)
                ? $"Medição {DateTime.Now:HH:mm:ss}"
                : req.Name;

            // The gates run on every native capture and their verdict is stored with it (Req. 10.1, 11.5): no decision of
            // the engine later rests on a capture nobody evaluated.
            WizardSessionSnapshot snapshot = session.GetSnapshot();

            // The destination is re-checked AFTER the sweep, against the project as it is now: a project that changed while
            // the sweep ran must not receive the capture, and the rate the hardware really ran at must be the round's.
            if (destination is not null &&
                !WizardCaptureDestinationResolver.StillValid(snapshot, destination, captured.SampleRate, out string? changed))
            {
                return ApiProblems.Create(
                    StatusCodes.Status409Conflict, "Projeto alterado", DestinationChangedCode, changed!);
            }

            QualityVerdict verdict = QualityGateRunner.Evaluate(
                snapshot,
                impulse: captured.ImpulseResponse,
                sampleRateHz: captured.SampleRate,
                coherence: captured.Coherence,
                micPeakDbfs: captured.MicPeakDbfs,
                loopbackPeakDbfs: captured.LoopbackPeakDbfs,
                hasLoopbackReference: captured.HasLoopbackReference,
                clipping: captured.ClippingDetected,
                lowFrequencyHz: req.LowFrequencyHz,
                highFrequencyHz: req.HighFrequencyHz,
                channelId: req.Canal,
                pointId: req.Ponto,
                roundId: req.Rodada,
                role: req.SuggestedRole,
                previousImpulse: null);

            StoredMeasurementRecord stored = MeasurementSessionStore.Save(
                name: measurementName,
                sampleRate: captured.SampleRate,
                impulseResponse: captured.ImpulseResponse,
                peakIndex: captured.PeakIndex,
                coherence: captured.Coherence,
                hasLoopbackReference: captured.HasLoopbackReference,
                lowFrequencyHz: req.LowFrequencyHz,
                highFrequencyHz: req.HighFrequencyHz,
                suggestedRole: req.SuggestedRole,
                suggestedSide: req.SuggestedSide,
                suggestedZone: req.SuggestedZone,
                isSyntheticDemo: false,
                micPeakDbfs: captured.MicPeakDbfs,
                loopbackPeakDbfs: captured.LoopbackPeakDbfs,
                clippingDetected: captured.ClippingDetected,
                qualityWarnings: captured.Warnings.Count > 0 ? captured.Warnings.ToArray() : null,
                channelId: req.Canal,
                pointId: req.Ponto,
                roundId: req.Rodada,
                kind: req.Kind,
                sum: req.Soma,
                groupId: req.Grupo,
                memberChannelIds: members,
                distortion: captured.Distortion,
                quality: verdict,
                processing: captured.Processing,
                // A wizard capture is committed only while its round and channel still belong to the project, exactly as the
                // REW import does (Req. 8.1, 9.8). A standalone measurement is stored as it always was.
                storeInSession: destination is null);

            if (destination is not null && !session.TryAddCapture(stored, destination.Round, destination.Channel))
            {
                return ApiProblems.Create(
                    StatusCodes.Status409Conflict, "Projeto alterado", DestinationChangedCode,
                    "O canal ou a rodada mudou durante o sweep. Selecione o destino e meça novamente.");
            }

            MeasurementDisplayDto display = MeasurementSessionStore.BuildDisplayDto(
                stored,
                smoothingInverseOctaves: req.SmoothingInverseOctaves > 0 ? req.SmoothingInverseOctaves : 6,
                fdwCycles: req.FdwCycles > 0 ? req.FdwCycles : 15.0);

            Console.WriteLine($"Measurement Complete! ID={stored.Id}, Arrival={display.AcousticArrivalMs:0.00}ms ({display.AcousticDistanceMeters:0.00}m)");
            return Results.Ok(display);
        }
        catch (CaptureException ex)
        {
            return ApiProblems.Create(ex.StatusCode, ex.Title, ex.Code, ex.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The client's own cancellation is not an error of the capture: it is answered as such, and the capture gate was
            // already released by the service's finally, so the next capture can start.
            return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error: {ex}");
            return ApiProblems.Create(
                StatusCodes.Status502BadGateway, "Falha na captura de áudio", CaptureException.HardwareCode,
                $"A captura falhou: {ex.Message} Confira a interface, o cabo de loopback e as permissões do CoreAudio.");
        }
    }
}
