using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Api.Endpoints;

/// <summary>Request body for <c>POST /api/verify/round</c> (Req. 23.1).</summary>
/// <param name="ConfigVersionId">The configuration version the verification round belongs to; the applied version when
/// null.</param>
public sealed record StartVerificationRoundRequest(string? ConfigVersionId = null);

/// <summary>The round a verification runs in, as the API answers it (Req. 23.1).</summary>
/// <param name="Round">The round itself.</param>
/// <param name="ConfigVersionId">The version it belongs to.</param>
/// <param name="Created">True when this call created it; false when an existing round was reused.</param>
public sealed record VerificationRoundDto(RoundDocument Round, string ConfigVersionId, bool Created);

/// <summary>
/// <c>POST /api/verify/round</c>: the round the verification sums of an applied version are recorded in (Req. 23.1).
/// </summary>
/// <remarks>
/// A sheet is exported as a new configuration version, and its verification sums cannot be recorded in the raw round: that
/// round measured the car BEFORE the sheet, so its captures describe a different configuration. This route creates the
/// round the applied version needs — or reuses the one it already has, so pressing the action twice never opens a second
/// round for the same version. The initial capture keeps its own raw round untouched.
/// </remarks>
public static class VerificationRoundEndpoints
{
    /// <summary>Problem code of a request naming a version the project does not have.</summary>
    public const string UnknownVersionCode = "VERIFY_UNKNOWN_VERSION";

    /// <summary>Problem code of a project that has no configuration version to verify at all.</summary>
    public const string NoVersionCode = "VERIFY_NO_VERSION";

    /// <summary>Maps the route.</summary>
    public static IEndpointRouteBuilder MapVerificationRoundEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost(
            "/api/verify/round",
            (StartVerificationRoundRequest? request, WizardSessionState state) => Start(request, state));
        return endpoints;
    }

    /// <summary>Creates or reuses the round of the version the verification compares against.</summary>
    public static Results<JsonHttpResult<VerificationRoundDto>, ProblemHttpResult> Start(
        StartVerificationRoundRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new StartVerificationRoundRequest();

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        string? versionId = request.ConfigVersionId ?? snapshot.CurrentConfigVersion?.Id;
        if (string.IsNullOrWhiteSpace(versionId))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem versão", NoVersionCode,
                "O projeto ainda não tem uma versão de configuração aplicada. Exporte a folha antes de iniciar a verificação.");
        }

        ConfigVersion? version = snapshot.ConfigVersions
            .FirstOrDefault(candidate => string.Equals(candidate.Id, versionId, StringComparison.Ordinal));
        if (version is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Versão desconhecida", UnknownVersionCode,
                $"O projeto não tem a versão de configuração '{versionId}'.");
        }

        // Reusing the round is what makes the action idempotent: pressing "Iniciar verificação" again must not open a
        // second round for the same version and split the sums between two of them.
        RoundDocument? existing = snapshot.Rounds
            .LastOrDefault(round => string.Equals(round.ConfigVersionId, version.Id, StringComparison.Ordinal));
        if (existing is not null)
        {
            return TypedResults.Json(
                new VerificationRoundDto(existing, version.Id, Created: false),
                ProjectEndpoints.JsonOptions,
                statusCode: StatusCodes.Status200OK);
        }

        // The round's rate is the processor's own, the rate the verification's sums are read at.
        int rate = snapshot.Profile.Grid.ProcessorSampleRateHz;
        var created = new RoundDocument(
            Guid.NewGuid().ToString("N"), version.Id, rate, CaptureSource.Native, DateTimeOffset.UtcNow);
        try
        {
            state.AddRound(created);
        }
        catch (ArgumentException exception)
        {
            return ApiProblems.Create(
                StatusCodes.Status409Conflict, "Projeto alterado", UnknownVersionCode, exception.Message);
        }

        return TypedResults.Json(
            new VerificationRoundDto(created, version.Id, Created: true),
            ProjectEndpoints.JsonOptions,
            statusCode: StatusCodes.Status201Created);
    }
}
