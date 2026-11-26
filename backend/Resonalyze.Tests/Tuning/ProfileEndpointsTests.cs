using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Resonalyze.Api.Endpoints;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>The <c>GET /api/profiles</c> and <c>GET /api/profiles/{id}</c> handlers, called without a server
/// (Req. 1.1, 1.3, 1.6).</summary>
public class ProfileEndpointsTests
{
    private const string StegId = "steg-ss-dsp12";

    [Fact]
    public void ListProfiles_ReturnsTheCatalogInOrderWithTheStegAndItsUnverifiedFacts()
    {
        JsonHttpResult<IReadOnlyList<ProfileDto>> result = ProfileEndpoints.ListProfiles();

        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.Same(ProfileEndpoints.JsonOptions, result.JsonSerializerOptions);
        IReadOnlyList<ProfileDto> profiles = Assert.IsAssignableFrom<IReadOnlyList<ProfileDto>>(result.Value);
        Assert.Equal(DspProcessorCatalog.Presets.Select(preset => preset.Id), profiles.Select(profile => profile.Id));

        ProfileDto steg = Assert.Single(profiles, profile => profile.Id == StegId);
        Assert.Equal("STEG SS-DSP12", steg.DisplayName);
        Assert.Equal("STEG", steg.Manufacturer);
        Assert.Equal("SS-DSP12", steg.ModelName);
        Assert.True(steg.HasDeviceFacts);
        Assert.False(steg.CanProposeRotation);
        Assert.False(steg.CanProposeAllPass);
        Assert.Equal(
            new ProfileGridDto(DelayStepMs: 0.01, DelayStepIsSamplePeriod: false, MaxDelayMs: 20.0, MaxDelayTicks: 2000),
            steg.Grid);
        Assert.Equal(DeviceFactKeys.All, steg.Facts.Select(fact => fact.Key));
        Assert.All(steg.Facts, fact =>
        {
            Assert.Equal(FactStatus.Unverified, fact.Status);
            Assert.Equal("não verificado", fact.StatusLabel);
            Assert.Null(fact.Error);
        });
        ProfileFactDto delayStep = Assert.Single(steg.Facts, fact => fact.Key == DeviceFactKeys.DelayStepMs);
        Assert.Equal("Passo do delay de saída", delayStep.Label);
        Assert.Equal("ms", delayStep.Unit);
        Assert.Equal(0.01, delayStep.Value);

        // A model without device facts states no delay step, so its grid steps by the sample period.
        ProfileDto helix = Assert.Single(profiles, profile => profile.Id == "helix-dsp-ultra-s");
        Assert.False(helix.HasDeviceFacts);
        Assert.True(helix.Grid.DelayStepIsSamplePeriod);
        Assert.Equal(1000.0 / 96_000, helix.Grid.DelayStepMs);
    }

    [Fact]
    public void GetProfile_ReturnsTheSteg()
    {
        var result = Assert.IsType<JsonHttpResult<ProfileDto>>(ProfileEndpoints.GetProfile(StegId).Result);

        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.Same(ProfileEndpoints.JsonOptions, result.JsonSerializerOptions);
        Assert.Equal(StegId, Assert.IsType<ProfileDto>(result.Value).Id);
    }

    [Theory]
    [InlineData("nao-existe", "O perfil de processador 'nao-existe' não está no catálogo.")]
    [InlineData("<script>alert(1)</script>", "O perfil de processador informado não está no catálogo.")]
    public async Task GetProfile_OfAnUnknownId_Returns404WithTheCodeAndTheReasonInPortuguese(string id, string message)
    {
        var problem = Assert.IsType<ProblemHttpResult>(ProfileEndpoints.GetProfile(id).Result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);

        // What the client reads: problem+json with the stable code and the reason at the top level.
        (int status, string? contentType, JsonElement body) = await ExecuteAsync(problem);

        Assert.Equal(StatusCodes.Status404NotFound, status);
        Assert.StartsWith("application/problem+json", contentType);
        Assert.Equal(StatusCodes.Status404NotFound, body.GetProperty("status").GetInt32());
        Assert.Equal("PROFILE_NOT_FOUND", body.GetProperty("codigo").GetString());
        Assert.Equal(message, body.GetProperty("mensagem").GetString());
        Assert.Equal(message, body.GetProperty("detail").GetString());
    }

    [Fact]
    public void StegFacts_AsTheEndpointWritesThem_GoBackUnchangedAsUserValues()
    {
        DeviceProfile steg = DeviceProfile.FromPreset(StegId);
        using JsonDocument written = JsonDocument.Parse(
            JsonSerializer.Serialize(ProfileEndpoints.ToDto(steg), ProfileEndpoints.JsonOptions));
        Assert.Equal("Rbj", written.RootElement.GetProperty("qConvention").GetString());

        foreach (JsonElement fact in written.RootElement.GetProperty("facts").EnumerateArray())
        {
            Assert.Equal("Unverified", fact.GetProperty("status").GetString());
            JsonElement value = fact.GetProperty("value");
            if (value.ValueKind == JsonValueKind.Null)
            {
                // The rotation and all-pass laws stay unknown until the user states them or the fingerprint fits them.
                continue;
            }

            string key = fact.GetProperty("key").GetString()!;
            DeviceProfile edited = steg.WithUserValue(key, value);

            ProfileFactDto shown = Assert.Single(ProfileEndpoints.ToDto(edited).Facts, item => item.Key == key);
            Assert.Equal(FactStatus.UserProvided, shown.Status);
            Assert.Equal("informado pelo usuário", shown.StatusLabel);
            Assert.Equal(value.GetRawText(), JsonSerializer.Serialize(shown.Value, ProfileEndpoints.JsonOptions));
        }
    }

    private static async Task<(int Status, string? ContentType, JsonElement Body)> ExecuteAsync(IResult result)
    {
        await using ServiceProvider services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        using var body = new MemoryStream();
        context.Response.Body = body;

        await result.ExecuteAsync(context);

        body.Position = 0;
        using JsonDocument document = await JsonDocument.ParseAsync(body);
        return (context.Response.StatusCode, context.Response.ContentType, document.RootElement.Clone());
    }
}
