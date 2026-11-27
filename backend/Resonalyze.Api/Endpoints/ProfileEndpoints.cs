using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Resonalyze.Api.Endpoints;

/// <summary>One fact of a profile as the API shows it: the value in its type (as <see cref="DeviceFactValues"/> reads it
/// back), how far it is trusted and, for a verified fact, the error of the fit. <see cref="Label"/>,
/// <see cref="Unit"/> and <see cref="StatusLabel"/> are display text in Portuguese.</summary>
/// <param name="Key">A <see cref="DeviceFactKeys"/> key, e.g. <c>delayStepMs</c>.</param>
/// <param name="Unit">The unit of <paramref name="Value"/>; null for flags and laws.</param>
/// <param name="Value">Null for an unknown fact, such as a law nobody stated or fitted yet.</param>
public sealed record ProfileFactDto(
    string Key,
    string Label,
    string? Unit,
    object? Value,
    FactStatus Status,
    string StatusLabel,
    FitError? Error);

/// <summary>The output-delay grid the engine quantizes to.</summary>
/// <param name="DelayStepMs">The stated step, or the sample period of the internal rate when the device states none.</param>
/// <param name="DelayStepIsSamplePeriod">True when the device states no delay step (Req. 2.9).</param>
/// <param name="MaxDelayMs">The largest delay on the grid: the ceiling, or the last step below it.</param>
/// <param name="MaxDelayTicks">Steps from 0 to <paramref name="MaxDelayMs"/>; 2000 on the STEG SS-DSP12.</param>
public sealed record ProfileGridDto(
    double DelayStepMs,
    bool DelayStepIsSamplePeriod,
    double MaxDelayMs,
    int MaxDelayTicks);

/// <summary>An effective processor profile: the catalog entry with every fact in <see cref="DeviceFactKeys.All"/> order.</summary>
/// <param name="Id">Catalog id, e.g. <c>steg-ss-dsp12</c>.</param>
/// <param name="HasDeviceFacts">False when the catalog has no device facts for the model and generic defaults apply.</param>
/// <param name="CanProposeRotation">Phase rotation may be proposed: its law is verified (Req. 12.7).</param>
/// <param name="CanProposeAllPass">An all-pass may be proposed: its law is verified (Req. 12.7).</param>
public sealed record ProfileDto(
    string Id,
    string DisplayName,
    string Manufacturer,
    string ModelName,
    PeqQConvention QConvention,
    bool HasDeviceFacts,
    bool CanProposeRotation,
    bool CanProposeAllPass,
    ProfileGridDto Grid,
    IReadOnlyList<ProfileFactDto> Facts);

/// <summary>
/// <c>GET /api/profiles</c> and <c>GET /api/profiles/{id}</c>: the processor catalog as effective device profiles, each
/// fact with its value and status (Req. 1.1, 1.3). Catalog values are unverified; a car's stated and verified facts live
/// in its project. The handlers are static so tests call them without a server.
/// </summary>
public static class ProfileEndpoints
{
    /// <summary>Problem code of an id outside the catalog.</summary>
    public const string ProfileNotFoundCode = "PROFILE_NOT_FOUND";

    // Catalog ids are short; longer text is not echoed back in a message.
    private const int MaxEchoedIdLength = 64;

    /// <summary>The app's response defaults (camelCase, accents written as is) with enums as text: the shape
    /// <see cref="DeviceFactValues"/> reads, so a known fact value from these endpoints goes back unchanged as an
    /// override.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    public static IEndpointRouteBuilder MapProfileEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/profiles", ListProfiles);
        endpoints.MapGet("/api/profiles/{id}", GetProfile);
        return endpoints;
    }

    /// <summary>Every catalog profile, in the catalog's selector order.</summary>
    public static JsonHttpResult<IReadOnlyList<ProfileDto>> ListProfiles()
    {
        IReadOnlyList<ProfileDto> profiles = DspProcessorCatalog.Presets
            .Select(preset => ToDto(DeviceProfile.FromPreset(preset.Id)))
            .ToArray();
        return TypedResults.Json(profiles, JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>One catalog profile, or 404 with the reason in Portuguese when <paramref name="id"/> is not in the
    /// catalog.</summary>
    public static Results<JsonHttpResult<ProfileDto>, ProblemHttpResult> GetProfile(string id)
    {
        if (DspProcessorCatalog.Preset(id) is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status404NotFound,
                "Perfil de processador não encontrado",
                ProfileNotFoundCode,
                NotFoundMessage(id));
        }

        return TypedResults.Json(ToDto(DeviceProfile.FromPreset(id)), JsonOptions, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>The response shape of an effective profile, overrides included.</summary>
    public static ProfileDto ToDto(DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        DspProcessorPreset preset = DspProcessorCatalog.Preset(profile.PresetId)
            ?? throw new InvalidOperationException($"Profile '{profile.PresetId}' is not in the catalog.");

        IReadOnlyList<ProfileFactDto> facts = DeviceFactKeys.All
            .Select(key => ToFactDto(key, profile.Facts[key]))
            .ToArray();
        DeviceGrid grid = profile.Grid;

        return new ProfileDto(
            profile.PresetId,
            profile.DisplayName,
            preset.Manufacturer,
            preset.ModelName,
            profile.QConvention,
            HasDeviceFacts: preset.Facts is not null,
            profile.CanProposeRotation,
            profile.CanProposeAllPass,
            new ProfileGridDto(grid.DelayStepMs, !profile.HasDelayStep, grid.MaxDelayMs, grid.MaxDelayTicks),
            facts);
    }

    // A fresh copy of ASP.NET Core's defaults for minimal API responses, so these read like the other endpoints'.
    private static JsonSerializerOptions CreateJsonOptions()
    {
        JsonSerializerOptions options = new HttpJsonOptions().SerializerOptions;
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private static ProfileFactDto ToFactDto(string key, DeviceFact<object?> fact)
    {
        (string label, string? unit) = Presentation(key);
        return new ProfileFactDto(key, label, unit, fact.Value, fact.Status, StatusLabel(fact.Status), fact.Error);
    }

    private static (string Label, string? Unit) Presentation(string factKey) => factKey switch
    {
        DeviceFactKeys.SampleRateHz => ("Taxa interna", "Hz"),
        DeviceFactKeys.DelayStepMs => ("Passo do delay de saída", "ms"),
        DeviceFactKeys.MaxDelayMs => ("Teto do delay de saída", "ms"),
        DeviceFactKeys.FilterGrid => ("Famílias e inclinações de filtro", "dB/oct"),
        DeviceFactKeys.CrossoverFrequencyStepHz => ("Passo de frequência de crossover", "Hz"),
        DeviceFactKeys.Polarity => ("Polaridade 0/180°", null),
        DeviceFactKeys.PhaseRotation => ("Rotação de fase", null),
        DeviceFactKeys.RotationStepDegrees => ("Passo de rotação de fase", "°"),
        DeviceFactKeys.RotationLaw => ("Lei de rotação de fase", null),
        DeviceFactKeys.AllPass => ("All-pass", null),
        DeviceFactKeys.AllPassLaw => ("Lei do all-pass", null),
        DeviceFactKeys.GainRange => ("Faixa e passo de ganho de saída", "dB"),
        DeviceFactKeys.BesselCornerScale => ("Fator de canto do filtro Bessel", null),
        _ => throw new UnreachableException($"No presentation for fact '{factKey}'.")
    };

    private static string StatusLabel(FactStatus status) => status switch
    {
        FactStatus.Unverified => "não verificado",
        FactStatus.UserProvided => "informado pelo usuário",
        FactStatus.Verified => "verificado",
        _ => throw new UnreachableException($"No label for fact status {status}.")
    };

    // Only short text in the catalog's alphabet (lowercase ASCII letters, digits and hyphens) is echoed back.
    private static string NotFoundMessage(string? id) =>
        !string.IsNullOrEmpty(id) &&
        id.Length <= MaxEchoedIdLength &&
        id.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-')
            ? $"O perfil de processador '{id}' não está no catálogo."
            : "O perfil de processador informado não está no catálogo.";
}
