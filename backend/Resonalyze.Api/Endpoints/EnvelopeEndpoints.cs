using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Api.Endpoints;

/// <summary>One limit of a channel's envelope as the API shows it (T20).</summary>
/// <param name="Value">The limit in its unit; null when nobody stated it.</param>
/// <param name="Origin">How far the value is trusted: <c>Measured</c>, <c>Nominal</c> or <c>Unknown</c>.</param>
/// <param name="OriginLabel">The origin in Portuguese, for display.</param>
public sealed record EnvelopeLimitDto(double? Value, string Origin, string OriginLabel)
{
    /// <summary>The limit as the API writes it.</summary>
    public static EnvelopeLimitDto Of(StageLimit limit) =>
        new(limit.Value, limit.Origin.ToString(), OriginLabelOf(limit.Origin));

    private static string OriginLabelOf(LimitOrigin origin) => origin switch
    {
        LimitOrigin.Measured => "medido",
        LimitOrigin.Nominal => "nominal",
        LimitOrigin.Unknown => "desconhecido",
        _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, "Origem de limite desconhecida.")
    };
}

/// <summary>The operational envelope of one channel as the API shows it (T20).</summary>
/// <param name="DigitalHeadroomDb">The digital reserve of the DSP's output, in dB below full scale.</param>
/// <param name="ElectricalHeadroomDb">The electrical reserve of the amplification stage, in dB below clipping.</param>
/// <param name="MaxGainCeilingDb">How much gain the chain still accepts before the electrical reserve runs out, in dB —
/// the ceiling the future Auto-EQ (T22) must respect.</param>
/// <param name="CompressionOnsetDb">The output level where compression was first observed, in dB.</param>
/// <param name="ClippingOnsetDb">The output level where clipping was first observed, in dB.</param>
/// <param name="TestedRangeDb">The output range the supervised test covered, in dB.</param>
/// <param name="CertifiesExcursion">True when the trial certifies the driver's excursion.</param>
/// <param name="CertifiesAmplifierClipping">True when the trial certifies the amplifier's clipping.</param>
/// <param name="CertifiesThermalLimit">Always false: no reading this app takes certifies the thermal limit.</param>
public sealed record ChannelEnvelopeDto(
    string ChannelId,
    EnvelopeLimitDto DigitalHeadroomDb,
    EnvelopeLimitDto ElectricalHeadroomDb,
    EnvelopeLimitDto MaxGainCeilingDb,
    EnvelopeLimitDto CompressionOnsetDb,
    EnvelopeLimitDto ClippingOnsetDb,
    EnvelopeLimitDto TestedRangeDb,
    bool CertifiesExcursion,
    bool CertifiesAmplifierClipping,
    bool CertifiesThermalLimit);

/// <summary>The presets a change of one shared physical gain control invalidates (T20).</summary>
public sealed record SharedControlInvalidationDto(
    string ControlId,
    IReadOnlyList<string> Channels,
    IReadOnlyList<string> InvalidatedConfigVersionIds,
    IReadOnlyList<string> InvalidatedVariantIds);

/// <summary>The gain stage map as the API shows it (T20).</summary>
public sealed record GainStageMapDto(
    string SourceName,
    IReadOnlyList<DspInputStageDto> DspInputs,
    IReadOnlyList<DspOutputStageDto> DspOutputs,
    IReadOnlyList<AmplifierStageDto> Amplifiers,
    IReadOnlyList<DriverStageDto> Drivers,
    IReadOnlyList<GainControlDto> Controls,
    string? MapRevision = null);

public sealed record DspInputStageDto(int InputNumber, string Name, double? SensitivityDbu);

public sealed record DspOutputStageDto(int OutputNumber, string ChannelId);

public sealed record AmplifierStageDto(
    string AmplifierId,
    string Name,
    string ChannelId,
    bool Bridged,
    double? NominalPowerW,
    double? NominalLoadOhms,
    double? MinGainDb,
    double? MaxGainDb);

public sealed record DriverStageDto(
    string ChannelId,
    string Name,
    double? NominalPowerW,
    double? ImpedanceOhms,
    double? FsHz);

public sealed record GainControlDto(
    string ControlId,
    string DisplayName,
    string Kind,
    bool Shared,
    IReadOnlyList<string>? Channels = null);

/// <summary>The operational envelope of the whole car (T20).</summary>
public sealed record OperationalEnvelopeDto(IReadOnlyList<ChannelEnvelopeDto> Channels, string? MapRevision = null);

/// <summary>The safe limits of one junction (T20), for the Paredes Visuais de Crossover Seguro (Inovação #4).</summary>
/// <param name="Junction">The junction's id, e.g. <c>sub-midbass</c>.</param>
/// <param name="Name">The junction as the user reads it.</param>
/// <param name="LowPassBoundsHz">Where the lower way's low-pass may sit, in Hz.</param>
/// <param name="HighPassBoundsHz">Where the upper way's high-pass may sit, in Hz.</param>
/// <param name="ThdWarnPercent">The THD above which a candidate of this junction is demoted, in percent.</param>
/// <param name="MinSafeHighPassHzByChannel">The lowest high-pass each channel's Fs allows, in Hz, by channel id — only
/// the channels of this junction.</param>
/// <param name="FsHzByChannel">Each channel's Fs, in Hz, by channel id — only the channels of this junction.</param>
/// <param name="ThdCrossingHzByChannel">The frequency where each channel's measured THD crosses this junction's limit, in
/// Hz, by channel id; empty when the round has no distortion measurement for the junction's channels.</param>
public sealed record JunctionSafeLimitsDto(
    string Junction,
    string Name,
    IReadOnlyList<double> LowPassBoundsHz,
    IReadOnlyList<double> HighPassBoundsHz,
    double ThdWarnPercent,
    IReadOnlyDictionary<string, double> MinSafeHighPassHzByChannel,
    IReadOnlyDictionary<string, double> FsHzByChannel,
    IReadOnlyDictionary<string, double> ThdCrossingHzByChannel);

/// <summary>The body of <c>PUT /api/envelope/map</c>: the chain's gain stage map (T20).</summary>
public sealed record GainStageMapRequest(
    SourceStageDto? Source,
    IReadOnlyList<DspInputStageDto>? DspInputs,
    IReadOnlyList<DspOutputStageDto>? DspOutputs,
    IReadOnlyList<AmplifierStageDto>? Amplifiers,
    IReadOnlyList<DriverStageDto>? Drivers,
    IReadOnlyList<GainControlDto>? Controls);

public sealed record SourceStageDto(string? Name, double? MaxOutputLevelDbu, string? VolumeControlId);

/// <summary>The body of <c>POST /api/envelope/trials</c>: one supervised step test (T20).</summary>
public sealed record StepTestTrialRequest(
    string? ChannelId,
    IReadOnlyList<StepTestStepDto>? Steps,
    double? DigitalHeadroomDb,
    double? ElectricalHeadroomDb,
    double? MaxGainCeilingDb,
    double? TestedRangeDb,
    string? MapRevision = null);

public sealed record StepTestStepDto(
    double OutputLevelDb,
    double? RmsVoltage,
    double? LoadOhms,
    bool Bridged,
    double FrequencyHz,
    string? Instrument,
    double? NoiseFloorDbfs,
    double? ReferenceLevelDbfs,
    bool CompressionObserved,
    bool ClippingObserved);

/// <summary>
/// The T20 routes: the chain's gain stage map, the supervised step tests and the envelope they produce, the presets a
/// shared-control change invalidates and the safe limits of every junction. The handlers are static so tests call them
/// without a server.
/// </summary>
public static class EnvelopeEndpoints
{
    /// <summary>Problem code of a map or trial the API refuses.</summary>
    public const string InvalidEnvelopeCode = "INVALID_ENVELOPE";

    /// <summary>Problem code of an unknown gain control.</summary>
    public const string UnknownControlCode = "ENVELOPE_CONTROL_UNKNOWN";

    /// <summary>Problem code of a trial submitted against a stale gain stage map revision.</summary>
    public const string StaleMapCode = "ENVELOPE_MAP_STALE";

    private static readonly JsonSerializerOptions JsonOptions = ProjectEndpoints.JsonOptions;

    public static IEndpointRouteBuilder MapEnvelopeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/envelope", (WizardSessionState state) => GetEnvelope(state));
        endpoints.MapGet("/api/envelope/map", (WizardSessionState state) => GetMap(state));
        endpoints.MapPut("/api/envelope/map", (GainStageMapRequest? body, WizardSessionState state) => PutMap(body, state));
        endpoints.MapPost("/api/envelope/trials", (StepTestTrialRequest? body, WizardSessionState state) =>
            PostTrial(body, state));
        endpoints.MapPost("/api/envelope/controls/{controlId}/invalidate", (string controlId, WizardSessionState state) =>
            Invalidate(controlId, state));
        endpoints.MapGet("/api/envelope/junctions", (WizardSessionState state) => GetJunctionLimits(state));
        return endpoints;
    }

    /// <summary><c>GET /api/envelope</c>: the operational envelope of every channel of the map.</summary>
    public static Results<JsonHttpResult<OperationalEnvelopeDto>, ProblemHttpResult> GetEnvelope(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        if (snapshot.EnvelopeMap is not { } map)
        {
            return ApiProblems.Create(
                StatusCodes.Status409Conflict,
                "Mapa de ganho não declarado",
                "ENVELOPE_MAP_MISSING",
                "Declare o mapa de estágios de ganho antes de consultar o envelope.");
        }

        return TypedResults.Json(
            ToEnvelopeDto(map, snapshot.EnvelopeTrials ?? Array.Empty<StepTestTrial>(), snapshot.EnvelopeMapRevision),
            JsonOptions,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary><c>GET /api/envelope/map</c>: the chain's map, or 404 when the project has none.</summary>
    public static Results<JsonHttpResult<GainStageMapDto>, ProblemHttpResult> GetMap(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        return snapshot.EnvelopeMap is { } map
            ? TypedResults.Json(ToMapDto(map, snapshot.EnvelopeMapRevision), JsonOptions, statusCode: StatusCodes.Status200OK)
            : ApiProblems.Create(
                StatusCodes.Status404NotFound,
                "Mapa de ganho não declarado",
                "ENVELOPE_MAP_MISSING",
                "O projeto ainda não declara o mapa de estágios de ganho.");
    }

    /// <summary><c>PUT /api/envelope/map</c>: declares the chain's map.</summary>
    public static Results<JsonHttpResult<GainStageMapDto>, ProblemHttpResult> PutMap(
        GainStageMapRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (request?.Controls is not { Count: > 0 } || request.Drivers is not { Count: > 0 })
        {
            return Invalid("Informe os drivers e os controles de ganho do mapa.");
        }

        GainStageMap map;
        try
        {
            map = ToMap(request);
        }
        catch (ArgumentException error)
        {
            return Invalid(error.Message);
        }

        string? mapRevision = state.SetEnvelopeMap(map);
        return TypedResults.Json(ToMapDto(map, mapRevision), JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary><c>POST /api/envelope/trials</c>: records one supervised step test and returns the resulting envelope.
    /// </summary>
    public static Results<JsonHttpResult<OperationalEnvelopeDto>, ProblemHttpResult> PostTrial(
        StepTestTrialRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (request is null || string.IsNullOrWhiteSpace(request.ChannelId))
        {
            return Invalid("Informe o canal ensaiado.");
        }

        StepTestTrial trial;
        try
        {
            trial = ToTrial(request);
        }
        catch (ArgumentException error)
        {
            return Invalid(error.Message);
        }

        EnvelopeTrialCommitResult commit = state.TryAddEnvelopeTrial(trial, request.MapRevision);
        return commit.Status switch
        {
            EnvelopeTrialCommitStatus.Recorded => TypedResults.Json(
                ToEnvelopeDto(commit.Map!, commit.Trials, commit.MapRevision),
                JsonOptions,
                statusCode: StatusCodes.Status200OK),
            EnvelopeTrialCommitStatus.MapMissing => ApiProblems.Create(
                StatusCodes.Status409Conflict,
                "Mapa de ganho não declarado",
                "ENVELOPE_MAP_MISSING",
                commit.Message ?? "Declare o mapa de estágios de ganho antes de registrar um ensaio."),
            EnvelopeTrialCommitStatus.StaleMap => ApiProblems.Create(
                StatusCodes.Status409Conflict,
                "Mapa de ganho obsoleto",
                StaleMapCode,
                commit.Message ?? "O mapa de estágios de ganho mudou desde a preparação do ensaio."),
            EnvelopeTrialCommitStatus.UnknownChannel => Invalid(
                commit.Message ?? "O canal ensaiado não pertence ao mapa de estágios de ganho atual."),
            _ => Invalid("Não foi possível registrar o ensaio.")
        };
    }

    /// <summary><c>POST /api/envelope/controls/{controlId}/invalidate</c>: the presets a change of the control
    /// invalidates, read from the open project's real versions and variants.</summary>
    public static Results<JsonHttpResult<SharedControlInvalidationDto>, ProblemHttpResult> Invalidate(
        string controlId, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        if (snapshot.EnvelopeMap is not { } map)
        {
            return ApiProblems.Create(
                StatusCodes.Status409Conflict,
                "Mapa de ganho não declarado",
                "ENVELOPE_MAP_MISSING",
                "Declare o mapa de estágios de ganho antes de invalidar um controle.");
        }

        if (map.Control(controlId) is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status404NotFound,
                "Controle de ganho não encontrado",
                UnknownControlCode,
                "O controle de ganho informado não está no mapa do projeto.");
        }

        return TypedResults.Json(
            ToInvalidationDto(map, controlId, snapshot.ConfigVersions, snapshot.Variants),
            JsonOptions,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary><c>GET /api/envelope/junctions</c>: the safe limits of every junction.</summary>
    public static JsonHttpResult<IReadOnlyList<JunctionSafeLimitsDto>> GetJunctionLimits(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return TypedResults.Json(
            ToJunctionLimits(state.GetSnapshot()),
            JsonOptions,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary>The safe limits of every junction for the project in <paramref name="snapshot"/>.</summary>
    public static IReadOnlyList<JunctionSafeLimitsDto> ToJunctionLimits(WizardSessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        IReadOnlyDictionary<string, double> fs = FsOf(snapshot);
        int steepest = SteepestSlopeOf(snapshot.Profile);
        IReadOnlyList<ChannelThd> thd = ThdOf(snapshot);

        var junctions = new List<JunctionSafeLimitsDto>(JunctionClass.All.Count);
        foreach (JunctionClass junction in JunctionClass.All)
        {
            // Only the channels that take part in this junction: the safe wall of the bass junction is about the
            // subwoofer and the midbasses, not about the tweeter.
            IReadOnlyList<string> channels = ChannelsOf(junction, snapshot.Car);

            junctions.Add(new JunctionSafeLimitsDto(
                JunctionIdOf(junction),
                junction.Name,
                new[] { junction.LowPassBounds.Lo, junction.LowPassBounds.Hi },
                new[] { junction.HighPassBounds.Lo, junction.HighPassBounds.Hi },
                junction.ThdWarnPercent,
                // A subwoofer follows its subsonic policy, so it has no Fs floor to show.
                FloorsOf(DriverProtection.ResolveFsByChannel(snapshot.Car, snapshot.EnvelopeMap), steepest, channels),
                Restrict(fs, channels),
                ThdCrossings(thd, channels, junction)));
        }

        return Array.AsReadOnly(junctions.ToArray());
    }

    /// <summary>The envelope of every channel in <paramref name="map"/>, from the trials the project states.</summary>
    public static OperationalEnvelopeDto ToEnvelopeDto(
        GainStageMap map, IReadOnlyList<StepTestTrial> trials, string? mapRevision = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(trials);

        OperationalEnvelope envelope = EnvelopeRules.EnvelopeOf(map, trials);
        var channels = new List<ChannelEnvelopeDto>(envelope.Channels.Count);
        foreach (ChannelEnvelope channel in envelope.Channels)
        {
            StepTestTrial? trial = trials.LastOrDefault(candidate =>
                string.Equals(candidate.ChannelId, channel.ChannelId, StringComparison.Ordinal));

            channels.Add(new ChannelEnvelopeDto(
                channel.ChannelId,
                EnvelopeLimitDto.Of(channel.DigitalHeadroomDb),
                EnvelopeLimitDto.Of(channel.ElectricalHeadroomDb),
                EnvelopeLimitDto.Of(channel.MaxGainCeilingDb),
                EnvelopeLimitDto.Of(channel.CompressionOnsetDb),
                EnvelopeLimitDto.Of(channel.ClippingOnsetDb),
                EnvelopeLimitDto.Of(channel.TestedRangeDb),
                EnvelopeRules.CertifiesExcursion(trial),
                EnvelopeRules.CertifiesAmplifierClipping(trial),
                EnvelopeRules.CertifiesThermalLimit(trial)));
        }

        return new OperationalEnvelopeDto(Array.AsReadOnly(channels.ToArray()), mapRevision);
    }

    /// <summary>The gain stage map as the API shows it.</summary>
    public static GainStageMapDto ToMapDto(GainStageMap map, string? mapRevision = null)
    {
        ArgumentNullException.ThrowIfNull(map);

        return new GainStageMapDto(
            map.Source.Name,
            map.DspInputs.Select(input => new DspInputStageDto(input.InputNumber, input.Name, input.SensitivityDbu)).ToArray(),
            map.DspOutputs.Select(output => new DspOutputStageDto(output.OutputNumber, output.ChannelId)).ToArray(),
            map.Amplifiers.Select(amplifier => new AmplifierStageDto(
                amplifier.AmplifierId, amplifier.Name, amplifier.ChannelId, amplifier.Bridged,
                amplifier.NominalPowerW, amplifier.NominalLoadOhms, amplifier.MinGainDb, amplifier.MaxGainDb)).ToArray(),
            map.Drivers.Select(driver => new DriverStageDto(
                driver.ChannelId, driver.Name, driver.NominalPowerW, driver.ImpedanceOhms, driver.FsHz)).ToArray(),
            map.Controls.Select(control => new GainControlDto(
                control.ControlId, control.DisplayName, control.Kind.ToString(), map.IsShared(control.ControlId),
                control.ChannelIds)).ToArray(),
            mapRevision);
    }

    /// <summary>The invalidation a change of <paramref name="controlId"/> produces, as the API shows it.</summary>
    public static SharedControlInvalidationDto ToInvalidationDto(
        GainStageMap map, string controlId, IReadOnlyList<ConfigVersion> versions, IReadOnlyList<VariantDocument> variants)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(variants);

        SharedControlInvalidationResult result = SharedControlInvalidation.Of(
            map,
            controlId,
            versions.Select(version => new ConfigVersionRef(
                version.Id, version.Channels.Select(channel => channel.ChannelId).ToArray())).ToArray(),
            variants.Select(variant => new VariantRef(
                variant.Id, variant.Channels.Select(channel => channel.ChannelId).ToArray())).ToArray());

        return new SharedControlInvalidationDto(
            result.ControlId, result.Channels, result.InvalidatedConfigVersionIds, result.InvalidatedVariantIds);
    }

    /// <summary>The junction id of a class, as the planner names it.</summary>
    public static string JunctionIdOf(JunctionClass junction) => junction.Name switch
    {
        "grave" => "sub-midbass",
        "midbass-mid" => "midbass-midrange",
        "mid-tweeter" => "midrange-tweeter",
        _ => junction.Name
    };

    /// <summary>The channels that take part in <paramref name="junction"/>: the lower way and the upper way.</summary>
    public static IReadOnlyList<string> ChannelsOf(JunctionClass junction, CarSetup car)
    {
        ArgumentNullException.ThrowIfNull(junction);
        ArgumentNullException.ThrowIfNull(car);

        (ChannelRole lower, ChannelRole upper) = junction.Name switch
        {
            "grave" => (ChannelRole.Subwoofer, ChannelRole.Midbass),
            "midbass-mid" => (ChannelRole.Midbass, ChannelRole.Midrange),
            _ => (ChannelRole.Midrange, ChannelRole.Tweeter)
        };

        var channels = new List<string>();
        foreach (ChannelSetup channel in car.Channels)
        {
            if (channel.Role == lower || channel.Role == upper)
            {
                channels.Add(channel.ChannelId);
            }
        }

        return Array.AsReadOnly(channels.ToArray());
    }

    private static GainStageMap ToMap(GainStageMapRequest request)
    {
        var controls = new List<GainControl>(request.Controls!.Count);
        foreach (GainControlDto control in request.Controls)
        {
            if (control is null || string.IsNullOrWhiteSpace(control.ControlId) ||
                !Enum.TryParse(control.Kind, ignoreCase: false, out GainControlKind kind) || !Enum.IsDefined(kind))
            {
                throw new ArgumentException("Cada controle de ganho precisa de um identificador e de um tipo válido.");
            }

            controls.Add(new GainControl(
                control.ControlId,
                string.IsNullOrWhiteSpace(control.DisplayName) ? control.ControlId : control.DisplayName,
                kind,
                Array.AsReadOnly((control.Channels ?? Array.Empty<string>()).Where(channel => !string.IsNullOrWhiteSpace(channel)).ToArray())));
        }

        var drivers = new List<DriverStage>(request.Drivers!.Count);
        foreach (DriverStageDto driver in request.Drivers)
        {
            if (driver is null || string.IsNullOrWhiteSpace(driver.ChannelId))
            {
                throw new ArgumentException("Cada driver precisa do canal que ele atende.");
            }

            drivers.Add(new DriverStage(
                driver.ChannelId,
                string.IsNullOrWhiteSpace(driver.Name) ? driver.ChannelId : driver.Name,
                driver.NominalPowerW,
                driver.ImpedanceOhms,
                driver.FsHz));
        }

        var inputs = new List<DspInputStage>();
        foreach (DspInputStageDto input in request.DspInputs ?? Array.Empty<DspInputStageDto>())
        {
            if (input is not null && input.InputNumber >= 1)
            {
                inputs.Add(new DspInputStage(input.InputNumber, input.Name ?? string.Empty, input.SensitivityDbu));
            }
        }

        var outputs = new List<DspOutputStage>();
        foreach (DspOutputStageDto output in request.DspOutputs ?? Array.Empty<DspOutputStageDto>())
        {
            if (output is not null && output.OutputNumber >= 1 && !string.IsNullOrWhiteSpace(output.ChannelId))
            {
                outputs.Add(new DspOutputStage(output.OutputNumber, output.ChannelId));
            }
        }

        var amplifiers = new List<AmplifierStage>();
        foreach (AmplifierStageDto amplifier in request.Amplifiers ?? Array.Empty<AmplifierStageDto>())
        {
            if (amplifier is not null && !string.IsNullOrWhiteSpace(amplifier.AmplifierId) &&
                !string.IsNullOrWhiteSpace(amplifier.ChannelId))
            {
                amplifiers.Add(new AmplifierStage(
                    amplifier.AmplifierId,
                    string.IsNullOrWhiteSpace(amplifier.Name) ? amplifier.AmplifierId : amplifier.Name,
                    amplifier.ChannelId,
                    amplifier.Bridged,
                    amplifier.NominalPowerW,
                    amplifier.NominalLoadOhms,
                    amplifier.MinGainDb,
                    amplifier.MaxGainDb));
            }
        }

        return new GainStageMap(
            new SourceStage(
                request.Source?.Name ?? string.Empty,
                request.Source?.MaxOutputLevelDbu,
                request.Source?.VolumeControlId),
            Array.AsReadOnly(inputs.ToArray()),
            Array.AsReadOnly(outputs.ToArray()),
            Array.AsReadOnly(amplifiers.ToArray()),
            Array.AsReadOnly(drivers.ToArray()),
            Array.AsReadOnly(controls.ToArray()));
    }

    private static StepTestTrial ToTrial(StepTestTrialRequest request)
    {
        var steps = new List<StepTestStep>();
        foreach (StepTestStepDto step in request.Steps ?? Array.Empty<StepTestStepDto>())
        {
            if (step is null || !double.IsFinite(step.OutputLevelDb) || !(step.FrequencyHz > 0.0))
            {
                throw new ArgumentException("Cada degrau precisa de um nível e de uma frequência válidos.");
            }

            if (!Enum.TryParse(step.Instrument, ignoreCase: false, out StepTestInstrument instrument) ||
                !Enum.IsDefined(instrument))
            {
                throw new ArgumentException("Informe o instrumento de cada degrau: Multimeter, Oscilloscope, AudioAnalyzer ou DspMeter.");
            }

            steps.Add(new StepTestStep(
                step.OutputLevelDb,
                step.RmsVoltage,
                step.LoadOhms,
                step.Bridged,
                step.FrequencyHz,
                instrument,
                step.NoiseFloorDbfs,
                step.ReferenceLevelDbfs,
                step.CompressionObserved,
                step.ClippingObserved));
        }

        return new StepTestTrial(
            request.ChannelId!,
            Array.AsReadOnly(steps.ToArray()),
            request.DigitalHeadroomDb,
            request.ElectricalHeadroomDb,
            request.MaxGainCeilingDb,
            ObservedCompressionOnsetDb: null,
            ObservedClippingOnsetDb: null,
            request.TestedRangeDb).WithOnsetsFromSteps();
    }

    // Each channel's effective Fs, from the car setup and the gain stage map (N01); a channel neither states is left out.
    private static IReadOnlyDictionary<string, double> FsOf(WizardSessionSnapshot snapshot)
    {
        var fs = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (ChannelSetup channel in snapshot.Car.Channels)
        {
            if (DriverProtection.ResolveFs(channel, snapshot.EnvelopeMap).EffectiveFsHz is { } value)
            {
                fs[channel.ChannelId] = value;
            }
        }

        return fs;
    }

    // The steepest slope the profile offers, which is the floor the lattice's own steepest candidate meets.
    private static int SteepestSlopeOf(DeviceProfile profile)
    {
        int steepest = 0;
        foreach (FilterFamilySlopes entry in profile.Grid.Filters)
        {
            foreach (int slope in entry.Slopes)
            {
                if (slope > steepest)
                {
                    steepest = slope;
                }
            }
        }

        return steepest == 0 ? 24 : steepest;
    }

    private static IReadOnlyDictionary<string, double> FloorsOf(
        IReadOnlyDictionary<string, double> fs, int steepestSlopeDbPerOctave, IReadOnlyList<string> channels)
    {
        var floors = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string channelId in channels)
        {
            if (fs.TryGetValue(channelId, out double value) &&
                DriverProtection.MinSafeHighPassHz(value, steepestSlopeDbPerOctave) is { } floor)
            {
                floors[channelId] = floor;
            }
        }

        return floors;
    }

    // The subset of the map that belongs to the junction's channels.
    private static IReadOnlyDictionary<string, double> Restrict(
        IReadOnlyDictionary<string, double> values, IReadOnlyList<string> channels)
    {
        var restricted = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string channelId in channels)
        {
            if (values.TryGetValue(channelId, out double value))
            {
                restricted[channelId] = value;
            }
        }

        return restricted;
    }

    // Each channel's THD in percent over frequency, from the captures of the round the project is measuring.
    private static IReadOnlyList<ChannelThd> ThdOf(WizardSessionSnapshot snapshot)
    {
        IReadOnlyList<RoundDocument> rounds = snapshot.Rounds;
        if (rounds.Count == 0)
        {
            return Array.Empty<ChannelThd>();
        }

        string roundId = rounds[^1].Id;
        var byChannel = new Dictionary<string, List<SignalPoint>>(StringComparer.Ordinal);
        foreach (StoredMeasurementRecord record in snapshot.Captures)
        {
            if (!string.Equals(record.RoundId, roundId, StringComparison.Ordinal) ||
                record.ChannelId is not { } channelId ||
                record.Distortion is not { } distortion)
            {
                continue;
            }

            if (!byChannel.TryGetValue(channelId, out List<SignalPoint>? points))
            {
                points = [];
                byChannel[channelId] = points;
            }

            int count = Math.Min(distortion.FrequenciesHz.Length, distortion.ThdRatio.Length);
            for (int i = 0; i < count; i++)
            {
                if (distortion.ThdRatio[i] is { } ratio && double.IsFinite(ratio))
                {
                    points.Add(new SignalPoint(distortion.FrequenciesHz[i], ratio * 100.0));
                }
            }
        }

        var result = new List<ChannelThd>(byChannel.Count);
        foreach ((string channelId, List<SignalPoint> points) in byChannel)
        {
            points.Sort((left, right) => left.X.CompareTo(right.X));
            result.Add(new ChannelThd(channelId, Array.AsReadOnly(points.ToArray())));
        }

        return Array.AsReadOnly(result.ToArray());
    }

    // The frequency where each channel's measured THD first rises above the junction's limit, read upward through the
    // measured points. A channel whose THD never crosses it is left out: an absent entry means "not measured or never
    // crossed", never "zero".
    private static IReadOnlyDictionary<string, double> ThdCrossings(
        IReadOnlyList<ChannelThd> thd, IReadOnlyList<string> channels, JunctionClass junction)
    {
        var crossings = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (ChannelThd channel in thd)
        {
            bool inJunction = false;
            foreach (string channelId in channels)
            {
                if (string.Equals(channelId, channel.ChannelId, StringComparison.Ordinal))
                {
                    inJunction = true;
                    break;
                }
            }

            if (!inJunction)
            {
                continue;
            }

            foreach (SignalPoint point in channel.PercentOnHz)
            {
                if (point.Y > junction.ThdWarnPercent)
                {
                    crossings[channel.ChannelId] = point.X;
                    break;
                }
            }
        }

        return crossings;
    }

    private static ProblemHttpResult Invalid(string message) =>
        ApiProblems.Create(StatusCodes.Status400BadRequest, "Envelope inválido", InvalidEnvelopeCode, message);
}
