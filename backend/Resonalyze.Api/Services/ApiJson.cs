using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;

namespace Resonalyze.Api.Services;

/// <summary>How the API reads HTTP bodies.</summary>
public static class ApiJson
{
    /// <summary>
    /// Accepts enum values as text ("Copilot", "ConfigVersion"), which is how the clients name them. Without this a body
    /// carrying an enum with no converter of its own is refused with an empty 400 before the endpoint runs.
    /// </summary>
    public static IServiceCollection AddApiJson(this IServiceCollection services) =>
        services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
}
