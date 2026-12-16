using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Projects;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Resonalyze.Api.Endpoints;

/// <summary>One configuration of the electrical-fingerprint sheet, as the panel lists it (Req. 12.1).</summary>
/// <param name="Instruction">What to dial, in Portuguese.</param>
/// <param name="BaselineId">The entry whose capture this one is compared against.</param>
/// <param name="Edge">The edge a filter test dials; null for the other kinds.</param>
/// <param name="Degrees">The angle a rotation test dials; null for the other kinds.</param>
/// <param name="ReferenceHz">The crossover the angle is stated at; 0 when the test has none.</param>
public sealed record FingerprintStepDto(
    string Id,
    string Title,
    FingerprintTestKind Kind,
    string BaselineId,
    string FactKey,
    FilterSetting? Filter,
    FingerprintFilterEdge? Edge,
    double? Degrees,
    double ReferenceHz);

/// <summary>The electrical-fingerprint sheet for a profile (Req. 12.1).</summary>
/// <param name="PresetId">The profile the sheet was built for.</param>
/// <param name="Wiring">How to connect the DSP's output to the interface, in Portuguese.</param>
/// <param name="SweepLowHz">Lower edge of the electrical sweep.</param>
/// <param name="SweepHighHz">Upper edge of the electrical sweep.</param>
/// <param name="Steps">Every configuration to dial, in order, starting with the bypass.</param>
public sealed record FingerprintPlanDto(
    string PresetId,
    string Wiring,
    double SweepLowHz,
    double SweepHighHz,
    IReadOnlyList<FingerprintStepDto> Steps);

/// <summary>Request body for <c>POST /api/fingerprint/measure</c>.</summary>
/// <param name="StepId">The plan entry to measure.</param>
/// <param name="PresetId">The profile the sheet was built for; the open project's when null.</param>
/// <param name="InputDeviceId">Interface input; −1 for the system default.</param>
/// <param name="OutputDeviceId">Interface output; −1 for the system default.</param>
/// <param name="OutputChannel">Which DSP output the cable carries.</param>
/// <param name="MicChannel">The input channel the DSP's output is wired to.</param>
/// <param name="LoopbackChannel">The input channel carrying the loopback reference.</param>
public sealed record FingerprintMeasureRequest(
    string StepId,
    string? PresetId = null,
    int InputDeviceId = -1,
    int OutputDeviceId = -1,
    int OutputChannel = 0,
    int MicChannel = 0,
    int? LoopbackChannel = 1);

/// <summary>What one electrical capture produced (Req. 12.1): the capture's id, its level and the gates' verdict on it.</summary>
/// <param name="CaptureId">The session capture the impulse was saved under.</param>
/// <param name="StepId">The plan entry that was measured.</param>
/// <param name="SampleRateHz">The rate the capture ran at.</param>
/// <param name="PeakDbfs">Peak of the input channel, in dBFS.</param>
/// <param name="Quality">The gates' verdict, read against the electrical thresholds.</param>
public sealed record FingerprintMeasureDto(
    string CaptureId,
    string StepId,
    int SampleRateHz,
    double PeakDbfs,
    QualityVerdict Quality);

/// <summary>Request body for <c>POST /api/fingerprint/fit</c>: the captures to fit, by plan entry.</summary>
/// <param name="Captures">Each plan entry with the session capture id it was saved under.</param>
/// <param name="PresetId">The profile to verify; the open project's when null.</param>
public sealed record FingerprintFitCaptureRequest(string StepId, string CaptureId);

/// <summary>Request body for <c>POST /api/fingerprint/fit</c>.</summary>
/// <param name="Captures">The captures to fit, by plan entry.</param>
/// <param name="PresetId">The profile to verify; the open project's when null.</param>
public sealed record FingerprintFitRequest(
    IReadOnlyList<FingerprintFitCaptureRequest> Captures,
    string? PresetId = null);

/// <summary>One fit as the API shows it (Req. 12.2–12.6).</summary>
/// <param name="Hypothesis">The model that best explains the capture, in Portuguese.</param>
/// <param name="HighestErrorRmsDb">The magnitude error of the best hypothesis over the band.</param>
public sealed record FingerprintFitDto(
    string TestId,
    string FactKey,
    string Hypothesis,
    FitError Error,
    bool Verified,
    string Message);

/// <summary>The outcome of a fingerprint run (Req. 12.2–12.6).</summary>
/// <param name="Profile">The effective profile after the run, with the facts the fits verified.</param>
/// <param name="Fits">One entry per fitted setting, in plan order.</param>
/// <param name="Messages">Warnings in Portuguese: settings not measured, facts left unverified.</param>
/// <param name="MissingStepIds">Plan entries with no capture.</param>
public sealed record FingerprintFitDtoResult(
    ProfileDto Profile,
    IReadOnlyList<FingerprintFitDto> Fits,
    IReadOnlyList<string> Messages,
    IReadOnlyList<string> MissingStepIds);

/// <summary>
/// The electrical-fingerprint endpoints of Req. 12.1, 12.2 and 12.6: <c>POST /api/fingerprint/plan</c> lists the settings
/// to dial, <c>POST /api/fingerprint/measure</c> captures one of them with the electrical thresholds, and
/// <c>POST /api/fingerprint/fit</c> fits the captures and verifies the facts within the limits. The handlers are static so
/// tests call them without a server.
/// </summary>
public static class FingerprintEndpoints
{
    /// <summary>Problem code of a request that cannot be served as sent.</summary>
    public const string InvalidRequestCode = "INVALID_REQUEST";

    /// <summary>Problem code of a plan entry the profile's sheet does not have.</summary>
    public const string UnknownStepCode = "UNKNOWN_FINGERPRINT_STEP";

    /// <summary>Problem code of a capture that is not in the session.</summary>
    public const string UnknownCaptureCode = "UNKNOWN_CAPTURE";

    /// <summary>Problem code of an acoustic capture offered to the electrical fit.</summary>
    public const string NotElectricalCaptureCode = "NOT_ELECTRICAL_CAPTURE";

    /// <summary>Problem code of a capture the quality gates refused.</summary>
    public const string RejectedCaptureCode = "REJECTED_CAPTURE";

    /// <summary>Problem code of a capture taken at another plan entry than the one the fit names.</summary>
    public const string StepMismatchCode = "FINGERPRINT_STEP_MISMATCH";

    /// <summary>The wiring instruction the panel shows (Req. 12.1).</summary>
    public const string Wiring =
        "Ligue a saída do DSP diretamente à entrada 1 da interface de áudio, com um cabo, e a referência de loopback na " +
        "entrada 2. Nada de microfone e nada de alto-falante nesta medição: o que se mede é o que o DSP faz, não a sala.";

    /// <summary>Response JSON options matching the other endpoint modules (camelCase, text enums).</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    public static IEndpointRouteBuilder MapFingerprintEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/fingerprint/plan", PostPlan);
        endpoints.MapPost("/api/fingerprint/measure", Measure);
        endpoints.MapPost("/api/fingerprint/fit", Fit);
        return endpoints;
    }

    /// <summary><c>POST /api/fingerprint/plan</c>: the settings to dial for <paramref name="presetId"/>, the open
    /// project's profile when null (Req. 12.1).</summary>
    public static Results<JsonHttpResult<FingerprintPlanDto>, ProblemHttpResult> PostPlan(
        string? presetId, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        DeviceProfile profile;
        if (string.IsNullOrWhiteSpace(presetId))
        {
            profile = state.GetSnapshot().Profile;
        }
        else if (DspProcessorCatalog.Preset(presetId) is null)
        {
            return Invalid($"O perfil de processador '{presetId}' não está no catálogo.");
        }
        else
        {
            profile = DeviceProfile.FromPreset(presetId);
        }

        return TypedResults.Json(ToPlanDto(profile), JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>The sheet of <paramref name="profile"/> as the API shows it.</summary>
    public static FingerprintPlanDto ToPlanDto(DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        IReadOnlyList<FingerprintStep> steps = FingerprintPlan.Default(profile);
        var dtos = new List<FingerprintStepDto>(steps.Count);
        foreach (FingerprintStep step in steps)
        {
            dtos.Add(new FingerprintStepDto(
                step.Id,
                step.Title,
                step.Kind,
                step.BaselineId,
                step.FactKey,
                step.NominalFilter,
                step.Edge,
                step.Degrees,
                step.ReferenceHz));
        }

        return new FingerprintPlanDto(
            profile.PresetId,
            Wiring,
            ElectricalCaptureDefaults.LowFrequencyHz,
            ElectricalCaptureDefaults.HighFrequencyHz,
            Array.AsReadOnly(dtos.ToArray()));
    }

    /// <summary>
    /// <c>POST /api/fingerprint/measure</c>: captures one plan entry through <paramref name="capture"/>, saves the impulse
    /// in the session as an electrical capture and runs the gates with the electrical thresholds (Req. 12.1).
    /// </summary>
    public static async Task<Results<JsonHttpResult<FingerprintMeasureDto>, ProblemHttpResult>> Measure(
        FingerprintMeasureRequest? request,
        WizardSessionState state,
        NativeCaptureService capture,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(capture);

        if (request is null || string.IsNullOrWhiteSpace(request.StepId))
        {
            return Invalid("Informe a configuração da impressão elétrica a medir.");
        }

        DeviceProfile profile = string.IsNullOrWhiteSpace(request.PresetId)
            ? state.GetSnapshot().Profile
            : DeviceProfile.FromPreset(request.PresetId);

        FingerprintStep? step = FingerprintPlan.Find(FingerprintPlan.Default(profile), request.StepId);
        if (step is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Configuração desconhecida",
                UnknownStepCode,
                $"A configuração '{request.StepId}' não faz parte do plano de impressão elétrica deste perfil.");
        }

        if (request.MicChannel < 0 || request.LoopbackChannel is < 0)
        {
            return Invalid("Os canais de entrada não podem ser negativos; use nulo para não ter loopback.");
        }

        var captureRequest = new NativeCaptureRequest(
            InputDeviceId: request.InputDeviceId,
            OutputDeviceId: request.OutputDeviceId,
            MicrophoneChannel: request.MicChannel,
            LoopbackChannel: request.LoopbackChannel,
            OutputChannel: request.OutputChannel,
            SampleRate: profile.Grid.ProcessorSampleRateHz,
            SweepLength: 262_144,
            SweepCount: 2,
            SweepLevelDbfs: -12.0,
            LowFrequencyHz: ElectricalCaptureDefaults.LowFrequencyHz,
            HighFrequencyHz: Math.Min(ElectricalCaptureDefaults.HighFrequencyHz, profile.Grid.ProcessorSampleRateHz / 2.0),
            Name: $"Impressão elétrica — {step.Title}",
            ChannelId: "fingerprint",
            PointId: step.Id,
            RoundId: null,
            ProtectiveHpfKind: "Off",
            Kind: CaptureKind.Electrical,
            ProfileRevision: $"preset:{profile.PresetId}",
            RotationLawRevision: PhaseRotationLaws.RevisionOf(profile));

        NativeCaptureResult captured;
        try
        {
            captured = await capture.CaptureAsync(captureRequest, cancellationToken).ConfigureAwait(false);
        }
        catch (CaptureException refusal)
        {
            // The capture's own contract, mapped exactly as /api/measure maps it: the busy gate is a 409 with its code, an
            // invalid channel a 400, and the hardware a 502. The old route caught the audio layer's bare
            // InvalidOperationException("CAPTURE_BUSY"), which the service has not thrown since it started refusing with
            // CaptureException — so a fingerprint measured during another sweep was reported as a hardware failure.
            return ApiProblems.FromCapture(refusal);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The client's own cancellation is not a refusal of the capture: it propagates untouched, and the gate was
            // already released by the service's finally, so the next capture can start.
            throw;
        }

        QualityVerdict verdict = QualityGates.Evaluate(
            new CaptureEvidence(
                ImpulseResponse: captured.ImpulseResponse,
                SampleRateHz: captured.SampleRate,
                Coherence: captured.Coherence,
                MicPeakDbfs: captured.MicPeakDbfs,
                LoopbackPeakDbfs: captured.LoopbackPeakDbfs,
                HasLoopbackReference: captured.HasLoopbackReference,
                Clipping: captured.ClippingDetected,
                LowFrequencyHz: captureRequest.LowFrequencyHz,
                HighFrequencyHz: captureRequest.HighFrequencyHz),
            new GateContext(Band: DriverBand.Upper, Thresholds: GateThresholds.Electrical));

        StoredMeasurementRecord stored = MeasurementSessionStore.Save(
            name: captureRequest.Name!,
            sampleRate: captured.SampleRate,
            impulseResponse: captured.ImpulseResponse,
            peakIndex: captured.PeakIndex,
            coherence: captured.Coherence,
            hasLoopbackReference: captured.HasLoopbackReference,
            lowFrequencyHz: captureRequest.LowFrequencyHz,
            highFrequencyHz: captureRequest.HighFrequencyHz,
            suggestedRole: null,
            isSyntheticDemo: false,
            micPeakDbfs: captured.MicPeakDbfs,
            loopbackPeakDbfs: captured.LoopbackPeakDbfs,
            clippingDetected: captured.ClippingDetected,
            qualityWarnings: captured.Warnings.Count > 0 ? captured.Warnings.ToArray() : null,
            channelId: "fingerprint",
            pointId: step.Id,
            kind: CaptureKind.Electrical,
            quality: verdict,
            processing: captured.Processing,
            quantity: "Complex");

        return TypedResults.Json(
            new FingerprintMeasureDto(stored.Id, step.Id, captured.SampleRate, captured.MicPeakDbfs, verdict),
            JsonOptions,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary>
    /// <c>POST /api/fingerprint/fit</c>: fits the named session captures against the sheet, verifies the facts within the
    /// limits and stores the report with the project (Req. 12.2–12.6). A fit beyond the limits leaves the fact as it was.
    /// </summary>
    public static Results<JsonHttpResult<FingerprintFitDtoResult>, ProblemHttpResult> Fit(
        FingerprintFitRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (request is null || request.Captures is not { Count: > 0 })
        {
            return Invalid("Informe ao menos uma captura da impressão elétrica para ajustar.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        DeviceProfile profile = string.IsNullOrWhiteSpace(request.PresetId)
            ? snapshot.Profile
            : DeviceProfile.FromPreset(request.PresetId);

        IReadOnlyList<FingerprintStep> plan = FingerprintPlan.Default(profile);
        var captures = new List<FingerprintCapture>(request.Captures.Count);
        foreach (FingerprintFitCaptureRequest entry in request.Captures)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.StepId))
            {
                return Invalid("Cada captura da impressão elétrica precisa informar a configuração a que pertence.");
            }

            if (FingerprintPlan.Find(plan, entry.StepId) is null)
            {
                return Invalid($"A configuração '{entry.StepId}' não faz parte do plano de impressão elétrica deste perfil.");
            }

            StoredMeasurementRecord? record = snapshot.Captures
                .FirstOrDefault(candidate => string.Equals(candidate.Id, entry.CaptureId, StringComparison.Ordinal));
            if (record is null)
            {
                return ApiProblems.Create(
                    StatusCodes.Status404NotFound,
                    "Captura não encontrada",
                    UnknownCaptureCode,
                    "A captura informada não está na sessão de medição.");
            }

            // The fingerprint fits an ELECTRICAL capture. An acoustic one would fit the cabin's response, not the unit's,
            // and a capture the gates refused carries no measurement to approve a fact with (Req. 12.1, 12.5).
            if (record.Kind != CaptureKind.Electrical)
            {
                return ApiProblems.Create(
                    StatusCodes.Status422UnprocessableEntity,
                    "Captura não é elétrica",
                    NotElectricalCaptureCode,
                    $"A captura '{record.Id}' não é uma captura elétrica: use 'POST /api/fingerprint/measure' para medir " +
                    "cada configuração com a saída do DSP ligada à entrada da interface.");
            }

            if (record.Quality?.Overall == CheckStatus.Failed)
            {
                string reason = record.Quality.Checks
                    .FirstOrDefault(check => check.Status == CheckStatus.Failed)?.Message
                    ?? "a captura foi reprovada pelos portões de qualidade.";
                return ApiProblems.Create(
                    StatusCodes.Status422UnprocessableEntity,
                    "Captura reprovada",
                    RejectedCaptureCode,
                    $"A captura '{record.Id}' foi reprovada e não pode verificar um fato: {reason}");
            }

            // The capture records the plan entry it was taken at, and the fit must name THAT entry: a 90° capture sent as
            // the 180° step would verify the rotation law with the wrong measurement and approve a fact the device does
            // not have. The mismatch is refused before the profile is touched.
            if (!string.Equals(record.PointId, entry.StepId, StringComparison.Ordinal))
            {
                return ApiProblems.Create(
                    StatusCodes.Status422UnprocessableEntity,
                    "Captura de outra configuração",
                    StepMismatchCode,
                    $"A captura '{record.Id}' foi medida na configuração '{record.PointId}' e não pode verificar a " +
                    $"configuração '{entry.StepId}'. Envie cada captura com a configuração em que ela foi medida.");
            }

            captures.Add(new FingerprintCapture(
                entry.StepId, new ElectricalCapture(record.ImpulseResponse, record.SampleRate)));
        }

        FingerprintOutcome outcome = ElectricalFingerprintSession.Run(
            profile, plan, Array.AsReadOnly(captures.ToArray()));

        state.SetProfile(outcome.Profile, outcome.Report);

        var fits = new List<FingerprintFitDto>(outcome.Report.Fits.Count);
        foreach (FingerprintFit fit in outcome.Report.Fits)
        {
            fits.Add(new FingerprintFitDto(
                fit.TestId,
                fit.FactKey,
                HypothesisLabel(fit.BestHypothesis),
                fit.Error,
                fit.Verified,
                fit.Message));
        }

        return TypedResults.Json(
            new FingerprintFitDtoResult(
                ProfileEndpoints.ToDto(outcome.Profile),
                Array.AsReadOnly(fits.ToArray()),
                outcome.Messages,
                outcome.MissingStepIds),
            JsonOptions,
            statusCode: StatusCodes.Status200OK);
    }

    private static string HypothesisLabel(JsonElement hypothesis)
    {
        if (hypothesis.ValueKind != JsonValueKind.Object)
        {
            return hypothesis.ValueKind == JsonValueKind.Number
                ? $"{PtBrPublic.Number(hypothesis.GetDouble(), 2)}"
                : hypothesis.ToString();
        }

        if (hypothesis.TryGetProperty("family", out JsonElement family) &&
            hypothesis.TryGetProperty("slopeDbPerOctave", out JsonElement slope))
        {
            string familyName = family.ValueKind == JsonValueKind.String
                ? family.GetString() ?? string.Empty
                : family.ToString();
            string edge = hypothesis.TryGetProperty("edge", out JsonElement edgeElement) &&
                          edgeElement.ValueKind == JsonValueKind.String &&
                          string.Equals(edgeElement.GetString(), nameof(FingerprintFilterEdge.LowPass), StringComparison.Ordinal)
                ? "Passa-baixas"
                : "Passa-altas";
            string frequency = hypothesis.TryGetProperty("frequencyHz", out JsonElement frequencyElement) &&
                               frequencyElement.ValueKind == JsonValueKind.Number
                ? $" em {PtBrPublic.Number(frequencyElement.GetDouble(), 0)} Hz"
                : string.Empty;
            return $"{edge} {familyName} de {slope.GetInt32()} dB/oct{frequency}";
        }

        if (hypothesis.TryGetProperty("kind", out JsonElement kind) && hypothesis.TryGetProperty("allPassOrder", out JsonElement order))
        {
            string kindName = kind.ValueKind == JsonValueKind.String ? kind.GetString() ?? string.Empty : kind.ToString();
            string q = hypothesis.TryGetProperty("q", out JsonElement qElement) && qElement.ValueKind == JsonValueKind.Number
                ? $", Q {PtBrPublic.Number(qElement.GetDouble(), 3)}"
                : string.Empty;
            return $"Lei de rotação {kindName} com all-pass de {order.GetInt32()}ª ordem{q}";
        }

        return hypothesis.ToString();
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

/// <summary>Numbers in Brazilian Portuguese for the endpoint layer, which cannot see the tuning library's internal
/// formatter.</summary>
internal static class PtBrPublic
{
    private static readonly System.Globalization.NumberFormatInfo Format = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = "."
    };

    public static string Number(double value, int decimals) =>
        value.ToString("F" + decimals.ToString(System.Globalization.CultureInfo.InvariantCulture), Format);
}
