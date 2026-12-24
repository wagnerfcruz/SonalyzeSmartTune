using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Resonalyze.Api.Endpoints;

/// <summary>Request body for <c>POST /api/project/save</c>.</summary>
public sealed record SaveProjectRequest(string ProjectId, string? Name = null);

/// <summary>Request body for <c>POST /api/project/load</c>.</summary>
public sealed record LoadProjectRequest(string ProjectId);

/// <summary>Request body for <c>POST /api/project/config-versions</c>.</summary>
public sealed record AppendConfigVersionRequest(
    ConfigKind Kind,
    string? Note,
    string? SourceSolutionId,
    IReadOnlyList<ChannelConfig>? Channels);

/// <summary>Response returned by <c>POST /api/project/save</c>.</summary>
public sealed record SaveProjectResponse(
    string ProjectId,
    string Name,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string? CurrentConfigVersionId,
    int CaptureCount);

/// <summary>Capture count of one channel across microphone points (Req. 4.7).</summary>
public sealed record ChannelCaptureCountDto(
    string ChannelId,
    int Total,
    IReadOnlyDictionary<string, int> ByPoint);

/// <summary>Current in-memory wizard project state and session capture counts (Req. 4.7).</summary>
public sealed record CurrentProjectDto(
    string? ProjectId,
    string Name,
    DateTimeOffset? CreatedUtc,
    DateTimeOffset? UpdatedUtc,
    ListeningPosition ListeningPosition,
    SteeringSide Steering,
    string ProfileId,
    ConfigVersion? CurrentConfigVersion,
    IReadOnlyList<ConfigVersion> ConfigVersions,
    IReadOnlyList<RoundDocument> Rounds,
    IReadOnlyList<VariantDocument> Variants,
    int TotalCaptures,
    IReadOnlyList<ChannelCaptureCountDto> CapturesByChannel);

/// <summary>
/// Project persistence and version log endpoints:
/// <c>POST /api/project/save</c>, <c>POST /api/project/load</c>, <c>GET /api/project</c>,
/// <c>GET /api/project/current</c> and <c>POST /api/project/config-versions</c> (Req. 3.1, 4.2, 4.5–4.10).
/// The handlers are static so integration tests call them directly without starting a web server.
/// </summary>
public static class ProjectEndpoints
{
    public const string InvalidRequestCode = "INVALID_REQUEST";
    public const string InvalidConfigVersionCode = "INVALID_CONFIG_VERSION";

    /// <summary>Response JSON options matching <see cref="ProfileEndpoints.JsonOptions"/> (camelCase + text enums).</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    public static IEndpointRouteBuilder MapProjectEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/project/save", SaveProject);
        endpoints.MapPost("/api/project/load", LoadProject);
        endpoints.MapGet("/api/project", ListProjects);
        endpoints.MapWizardSetup();
        endpoints.MapGet("/api/project/current", GetCurrentProject);
        endpoints.MapPost("/api/project/config-versions", AppendConfigVersion);
        return endpoints;
    }

    /// <summary><c>POST /api/project/save</c>: saves the current wizard state and captures atomically.</summary>
    public static Results<JsonHttpResult<SaveProjectResponse>, ProblemHttpResult> SaveProject(
        SaveProjectRequest? request,
        WizardSessionState state,
        ProjectRepository repository)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(repository);

        if (request is null || request.ProjectId is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Requisição inválida",
                InvalidRequestCode,
                "Informe o identificador do projeto para salvar.");
        }

        ProjectSaveOutcome outcome = state.Save(repository, request.ProjectId, request.Name);
        if (!outcome.Result.IsSaved || outcome.Document is null)
        {
            (int status, string title) = outcome.Result.Status switch
            {
                ProjectSaveStatus.InvalidId => (StatusCodes.Status400BadRequest, "Identificador de projeto inválido"),
                ProjectSaveStatus.InvalidContent => (StatusCodes.Status422UnprocessableEntity, "Projeto inválido"),
                _ => (StatusCodes.Status500InternalServerError, "Falha ao gravar o projeto")
            };

            return ApiProblems.Create(
                status,
                title,
                outcome.Result.Code ?? ProjectRepository.WriteFailedCode,
                outcome.Result.Message ?? "Não foi possível gravar o projeto.");
        }

        ProjectDocument document = outcome.Document;
        string? currentVersionId = document.ConfigVersions.Count > 0 ? document.ConfigVersions[^1].Id : null;
        var response = new SaveProjectResponse(
            document.ProjectId,
            document.Name,
            document.CreatedUtc,
            document.UpdatedUtc,
            currentVersionId,
            document.Captures.Count);

        return TypedResults.Json(response, JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary><c>POST /api/project/load</c>: loads a saved project into the wizard state and measurement session;
    /// any refusal leaves the current session completely intact (Req. 4.2, 4.8).</summary>
    public static Results<JsonHttpResult<CurrentProjectDto>, ProblemHttpResult> LoadProject(
        LoadProjectRequest? request,
        WizardSessionState state,
        ProjectRepository repository)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(repository);

        if (request is null || request.ProjectId is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Requisição inválida",
                InvalidRequestCode,
                "Informe o identificador do projeto para carregar.");
        }

        ProjectLoadResult result = state.Load(repository, request.ProjectId);
        if (!result.IsLoaded)
        {
            (int status, string title) = result.Status switch
            {
                ProjectLoadStatus.InvalidId => (StatusCodes.Status400BadRequest, "Identificador de projeto inválido"),
                ProjectLoadStatus.NotFound => (StatusCodes.Status404NotFound, "Projeto não encontrado"),
                ProjectLoadStatus.Corrupt => (StatusCodes.Status422UnprocessableEntity, "Projeto corrompido"),
                ProjectLoadStatus.UnknownFormatVersion =>
                    (StatusCodes.Status422UnprocessableEntity, "Versão de projeto desconhecida"),
                _ => (StatusCodes.Status500InternalServerError, "Falha ao ler o projeto")
            };

            return ApiProblems.Create(
                status,
                title,
                result.Code ?? ProjectRepository.ReadFailedCode,
                result.Message ?? "Não foi possível abrir o projeto.");
        }

        return TypedResults.Json(ToCurrentDto(state.GetSnapshot()), JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary><c>GET /api/project</c>: lists projects stored in the projects root directory (Req. 4.7).</summary>
    public static Results<JsonHttpResult<IReadOnlyList<ProjectListing>>, ProblemHttpResult> ListProjects(
        ProjectRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);

        try
        {
            IReadOnlyList<ProjectListing> projects = repository.List();
            return TypedResults.Json(projects, JsonOptions, statusCode: StatusCodes.Status200OK);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ApiProblems.Create(
                StatusCodes.Status500InternalServerError,
                "Falha ao listar os projetos",
                ProjectRepository.ReadFailedCode,
                "Não foi possível listar a pasta de projetos.");
        }
    }

    /// <summary><c>GET /api/project/current</c>: returns the open project, current config version and capture counts
    /// per channel and microphone point (Req. 4.7).</summary>
    public static JsonHttpResult<CurrentProjectDto> GetCurrentProject(WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return TypedResults.Json(ToCurrentDto(state.GetSnapshot()), JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary><c>POST /api/project/config-versions</c>: appends an immutable <c>v{n}</c> configuration version to the
    /// open session without altering prior versions (Req. 4.5, 4.6, 4.7).</summary>
    public static Results<JsonHttpResult<ConfigVersion>, ProblemHttpResult> AppendConfigVersion(
        AppendConfigVersionRequest? request,
        WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        string? validationError = ValidateConfigVersionRequest(request);
        if (validationError is not null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Versão de configuração inválida",
                InvalidConfigVersionCode,
                validationError);
        }

        // Only a proposed solution is held to the driver's floor: the other kinds record what the DSP already plays, and
        // refusing them would leave the project describing a car that was never measured. The export refuses them all.
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        if (request!.Kind == ConfigKind.Solution &&
            request.Channels!.FirstOrDefault(channel => !HighPassIsSafe(channel, snapshot)) is { } unsafeChannel)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Versão de configuração inválida",
                InvalidConfigVersionCode,
                $"O passa-altas do canal '{unsafeChannel.ChannelId}' está abaixo do piso de proteção mecânica do alto-falante.");
        }

        var draft = new ConfigVersion(
            Id: string.Empty,
            Sequence: 0,
            Kind: request!.Kind,
            CreatedUtc: DateTimeOffset.UtcNow,
            Note: request.Note,
            SourceSolutionId: request.SourceSolutionId,
            Channels: request.Channels!);

        ConfigVersion appended = state.AppendConfigVersion(draft);
        return TypedResults.Json(appended, JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    private static bool HighPassIsSafe(ChannelConfig channel, WizardSessionSnapshot snapshot) =>
        DriverProtection.IsSafeHighPass(
            channel.HighPass,
            DriverProtection.ResolveFs(channel.ChannelId, snapshot.Car, snapshot.EnvelopeMap).EffectiveFsHz,
            snapshot.Car.Channels.FirstOrDefault(c => string.Equals(c.ChannelId, channel.ChannelId, StringComparison.Ordinal))?.Role);

    /// <summary>Builds the API DTO from an immutable <see cref="WizardSessionSnapshot"/>.</summary>
    public static CurrentProjectDto ToCurrentDto(WizardSessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        IReadOnlyList<StoredMeasurementRecord> projectCaptures = snapshot.Captures
            .Where(ProjectMapper.HasProjectMetadata)
            .ToArray();

        IReadOnlyList<ChannelCaptureCountDto> capturesByChannel = projectCaptures
            .Where(capture => !string.IsNullOrWhiteSpace(capture.ChannelId))
            .GroupBy(capture => capture.ChannelId!, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                var byPoint = new SortedDictionary<string, int>(StringComparer.Ordinal);
                foreach (StoredMeasurementRecord capture in group)
                {
                    if (string.IsNullOrWhiteSpace(capture.PointId))
                    {
                        continue;
                    }

                    byPoint[capture.PointId] = byPoint.GetValueOrDefault(capture.PointId) + 1;
                }

                return new ChannelCaptureCountDto(
                    group.Key,
                    group.Count(),
                    new Dictionary<string, int>(byPoint, StringComparer.Ordinal));
            })
            .ToArray();

        return new CurrentProjectDto(
            ProjectId: snapshot.ProjectId,
            Name: snapshot.ProjectName,
            CreatedUtc: snapshot.CreatedUtc,
            UpdatedUtc: snapshot.UpdatedUtc,
            ListeningPosition: snapshot.Car.ListeningPosition,
            Steering: snapshot.Car.Steering,
            ProfileId: snapshot.Profile.PresetId,
            CurrentConfigVersion: snapshot.CurrentConfigVersion,
            ConfigVersions: snapshot.ConfigVersions,
            Rounds: snapshot.Rounds,
            Variants: snapshot.Variants,
            TotalCaptures: projectCaptures.Count,
            CapturesByChannel: capturesByChannel);
    }

    internal static string? ValidateConfigVersionRequest(AppendConfigVersionRequest? request)
    {
        if (request is null)
        {
            return "Informe os dados da versão de configuração.";
        }
        if (!Enum.IsDefined(request.Kind))
        {
            return "A origem da versão de configuração não é válida.";
        }
        if (request.Channels is null)
        {
            return "Informe a lista de configurações por canal.";
        }

        var seenChannels = new HashSet<string>(StringComparer.Ordinal);
        foreach (ChannelConfig? channel in request.Channels)
        {
            if (channel is null || string.IsNullOrWhiteSpace(channel.ChannelId))
            {
                return "Todo canal da versão precisa ter um identificador.";
            }
            if (!seenChannels.Add(channel.ChannelId))
            {
                return $"O canal '{channel.ChannelId}' aparece mais de uma vez na versão de configuração.";
            }
            if (!double.IsFinite(channel.DelayMs) || !double.IsFinite(channel.GainDb))
            {
                return $"O canal '{channel.ChannelId}' possui delay ou ganho inválido.";
            }
            if (channel.RotationDegrees is double rotation && !double.IsFinite(rotation))
            {
                return $"O canal '{channel.ChannelId}' possui rotação de fase inválida.";
            }
            if (ValidateFilter(channel.HighPass, channel.ChannelId, "passa-altas") is { } hpError)
            {
                return hpError;
            }
            if (ValidateFilter(channel.LowPass, channel.ChannelId, "passa-baixas") is { } lpError)
            {
                return lpError;
            }
            if (channel.AllPass is { } allPass)
            {
                if (allPass.Order is not (1 or 2) ||
                    !double.IsFinite(allPass.FrequencyHz) || allPass.FrequencyHz <= 0 ||
                    !double.IsFinite(allPass.Q) || allPass.Q <= 0)
                {
                    return $"O filtro all-pass do canal '{channel.ChannelId}' não é válido.";
                }
            }
        }

        return null;
    }

    private static string? ValidateFilter(FilterSetting? filter, string channelId, string label)
    {
        if (filter is null)
        {
            return null;
        }
        if (!Enum.IsDefined(filter.Family))
        {
            return $"A família do {label} do canal '{channelId}' não é válida.";
        }
        if (!double.IsFinite(filter.FrequencyHz) || filter.FrequencyHz <= 0 || filter.SlopeDbPerOctave <= 0)
        {
            return $"O {label} do canal '{channelId}' possui frequência ou inclinação inválida.";
        }

        return null;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        JsonSerializerOptions options = new HttpJsonOptions().SerializerOptions;
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
