using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>The T20.3 DTOs the future UI reads: the origin of every limit, the gain ceiling, the presets a shared-control
/// change invalidates and the safe limits per junction — serialized under both cultures.</summary>
public class EnvelopeEndpointsTests
{
    private const string StegId = "steg-ss-dsp12";

    [Fact]
    public void TheJunctionLimits_StateEachJunctionsOwnThdLimitAndWindow()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());

        JsonHttpResult<IReadOnlyList<JunctionSafeLimitsDto>> result = EnvelopeEndpoints.GetJunctionLimits(state);

        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        IReadOnlyList<JunctionSafeLimitsDto> junctions =
            Assert.IsAssignableFrom<IReadOnlyList<JunctionSafeLimitsDto>>(result.Value);

        JunctionSafeLimitsDto bass = Assert.Single(junctions, junction => junction.Junction == "sub-midbass");
        Assert.Equal(new[] { 40.0, 200.0 }, bass.LowPassBoundsHz);
        Assert.Equal(new[] { 40.0, 125.0 }, bass.HighPassBoundsHz);
        Assert.Equal(10.0, bass.ThdWarnPercent);

        JunctionSafeLimitsDto midbassMid = Assert.Single(junctions, junction => junction.Junction == "midbass-midrange");
        Assert.Equal(3.0, midbassMid.ThdWarnPercent);

        JunctionSafeLimitsDto midTweeter = Assert.Single(junctions, junction => junction.Junction == "midrange-tweeter");
        Assert.Equal(2.0, midTweeter.ThdWarnPercent);
    }

    [Fact]
    public void TheJunctionLimits_CarryTheFsFloorOfEveryChannelThatStatesOne()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        state.SetCarSetup(new CarSetup(
            ListeningPosition.Driver,
            SteeringSide.Lhd,
            new[]
            {
                new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null, FsHz: 28.0),
                new ChannelSetup("midbass-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, null, FsHz: 70.0),
                new ChannelSetup("tweeter-l", "Tweeter L", 3, ChannelRole.Tweeter, ChannelSide.Left, null)
            }));

        JsonHttpResult<IReadOnlyList<JunctionSafeLimitsDto>> result = EnvelopeEndpoints.GetJunctionLimits(state);
        JunctionSafeLimitsDto bass = Assert.Single(
            Assert.IsAssignableFrom<IReadOnlyList<JunctionSafeLimitsDto>>(result.Value),
            junction => junction.Junction == "sub-midbass");

        // The two channels that state an Fs carry their own floor and their Fs; the tweeter states none and is left out.
        Assert.Equal(2, bass.FsHzByChannel.Count);
        Assert.Equal(28.0, bass.FsHzByChannel["sub"]);
        Assert.Equal(70.0, bass.FsHzByChannel["midbass-l"]);
        Assert.False(bass.FsHzByChannel.ContainsKey("tweeter-l"));

        // The floor is read at the steepest slope the profile offers: 2×Fs on the STEG's 48 dB/oct grid.
        Assert.Equal(2, bass.MinSafeHighPassHzByChannel.Count);
        Assert.Equal(56.0, bass.MinSafeHighPassHzByChannel["sub"]);
        Assert.Equal(140.0, bass.MinSafeHighPassHzByChannel["midbass-l"]);
    }

    [Fact]
    public void TheEnvelope_StatesTheOriginOfEveryLimitAndWhatItCertifies()
    {
        GainStageMap map = EnvelopeDomainTests.Map();
        var trials = new[]
        {
            new StepTestTrial(
                "sub",
                Array.Empty<StepTestStep>(),
                DigitalHeadroomDb: 6.0,
                ElectricalHeadroomDb: 3.0,
                MaxGainCeilingDb: 3.0,
                ObservedCompressionOnsetDb: -6.0,
                ObservedClippingOnsetDb: -3.0,
                TestedRangeDb: 9.0)
        };

        OperationalEnvelopeDto dto = EnvelopeEndpoints.ToEnvelopeDto(map, trials);

        ChannelEnvelopeDto sub = Assert.Single(dto.Channels, channel => channel.ChannelId == "sub");
        Assert.Equal(3.0, sub.MaxGainCeilingDb.Value);
        Assert.Equal("Measured", sub.MaxGainCeilingDb.Origin);
        Assert.Equal("medido", sub.MaxGainCeilingDb.OriginLabel);

        // The trial lists no step whose instrument sees the amplifier's output, so clipping is not certified; excursion
        // is never certified by any reading this app takes.
        Assert.False(sub.CertifiesExcursion);
        Assert.False(sub.CertifiesAmplifierClipping);

        // No reading this app takes certifies the thermal limit.
        Assert.False(sub.CertifiesThermalLimit);

        // A channel with no trial states nothing measured and certifies nothing; the map's nominal gain range still
        // reaches it, reported as Nominal and never promoted to Measured.
        ChannelEnvelopeDto midbass = Assert.Single(dto.Channels, channel => channel.ChannelId == "midbass-l");
        Assert.Equal(6.0, midbass.MaxGainCeilingDb.Value);
        Assert.Equal("Nominal", midbass.MaxGainCeilingDb.Origin);
        Assert.Equal("nominal", midbass.MaxGainCeilingDb.OriginLabel);
        Assert.Null(midbass.CompressionOnsetDb.Value);
        Assert.Equal("Unknown", midbass.CompressionOnsetDb.Origin);
        Assert.False(midbass.CertifiesExcursion);
        Assert.False(midbass.CertifiesAmplifierClipping);
        Assert.False(midbass.CertifiesThermalLimit);
    }

    [Fact]
    public void TheInvalidation_ListsThePresetsASharedControlChangeInvalidates()
    {
        GainStageMap map = EnvelopeDomainTests.Map();
        var versions = new[]
        {
            Version("v0", "sub", "midbass-l", "midbass-r"),
            Version("v1", "sub")
        };
        var variants = new[] { Variant("variante-a", "midbass-r") };

        SharedControlInvalidationDto dto = EnvelopeEndpoints.ToInvalidationDto(map, "amp-front", versions, variants);

        Assert.Equal("amp-front", dto.ControlId);
        Assert.Equal(new[] { "midbass-l", "midbass-r" }, dto.Channels);
        Assert.Equal(new[] { "v0" }, dto.InvalidatedConfigVersionIds);
        Assert.Equal(new[] { "variante-a" }, dto.InvalidatedVariantIds);
    }

    [Fact]
    public void TheMap_StatesWhichControlsAreShared()
    {
        GainStageMapDto dto = EnvelopeEndpoints.ToMapDto(EnvelopeDomainTests.Map());

        Assert.Equal("Pioneer DMH-1770NEX", dto.SourceName);
        Assert.Equal(3, dto.DspOutputs.Count);
        Assert.Equal(2, dto.Amplifiers.Count);
        Assert.True(Assert.Single(dto.Amplifiers, amplifier => amplifier.AmplifierId == "amp-sub").Bridged);

        Assert.True(Assert.Single(dto.Controls, control => control.ControlId == "amp-front").Shared);
        Assert.False(Assert.Single(dto.Controls, control => control.ControlId == "amp-sub").Shared);
        Assert.Equal("Amplifier", Assert.Single(dto.Controls, control => control.ControlId == "amp-front").Kind);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("pt-BR")]
    public void TheEnvelopeWireShape_IsTheSameUnderBothCultures(string cultureName)
    {
        // The DTOs carry data, so the numbers are written in invariant form whatever the machine's culture is; the labels
        // are Portuguese in both.
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            GainStageMap map = EnvelopeDomainTests.Map();
            var trials = new[]
            {
                new StepTestTrial("sub", Array.Empty<StepTestStep>(), MaxGainCeilingDb: 3.5, TestedRangeDb: 9.25)
            };

            OperationalEnvelopeDto dto = EnvelopeEndpoints.ToEnvelopeDto(map, trials);
            string json = JsonSerializer.Serialize(dto, ProjectEndpoints.JsonOptions);

            // Invariant decimal point, never a comma: 3.5 and 9.25 reach the UI as JSON numbers.
            Assert.Contains("\"value\":3.5", json, StringComparison.Ordinal);
            Assert.Contains("\"value\":9.25", json, StringComparison.Ordinal);
            Assert.DoesNotContain("3,5", json, StringComparison.Ordinal);
            Assert.Contains("\"origin\":\"Measured\"", json, StringComparison.Ordinal);
            Assert.Contains("\"originLabel\":\"medido\"", json, StringComparison.Ordinal);
            Assert.Contains("\"certifiesThermalLimit\":false", json, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("pt-BR")]
    public void TheJunctionLimitsWireShape_IsTheSameUnderBothCultures(string cultureName)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var state = new WizardSessionState(new InMemoryCaptureSession());
            state.SetCarSetup(new CarSetup(
                ListeningPosition.Driver,
                SteeringSide.Lhd,
                new[] { new ChannelSetup("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null, FsHz: 28.0) }));

            IReadOnlyList<JunctionSafeLimitsDto> junctions = EnvelopeEndpoints.ToJunctionLimits(state.GetSnapshot());
            string json = JsonSerializer.Serialize(junctions, ProjectEndpoints.JsonOptions);

            // The 40–200 Hz window and the 56 Hz floor reach the UI with an invariant decimal point.
            Assert.Contains("200", json, StringComparison.Ordinal);
            Assert.Contains("\"sub\":56", json, StringComparison.Ordinal);
            Assert.Contains("\"thdWarnPercent\":10", json, StringComparison.Ordinal);
            Assert.DoesNotContain("56,", json, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void ProductionCode_UsesNoCurrentCulture()
    {
        // The project's rule: no CultureInfo.CurrentCulture in production code. Numbers in data, JSON and files are
        // invariant; user-facing text is Portuguese. The tests may switch the culture, production may not read it.
        string root = RepositoryRoot();
        foreach (string project in new[] { "Resonalyze.Dsp", "Resonalyze.Tuning", "Resonalyze.Api" })
        {
            foreach (string file in Directory.EnumerateFiles(
                Path.Combine(root, "backend", project), "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                    file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                Assert.DoesNotContain("CultureInfo.CurrentCulture", text, StringComparison.Ordinal);
            }
        }
    }

    private static ConfigVersion Version(string id, params string[] channels) => new(
        id,
        int.Parse(id[1..], CultureInfo.InvariantCulture),
        ConfigKind.Raw,
        DateTimeOffset.UnixEpoch,
        null,
        null,
        channels.Select(channel => new ChannelConfig(
            channel, 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true)).ToArray());

    private static VariantDocument Variant(string id, params string[] channels) => new(
        id,
        id,
        "v0",
        channels.Select(channel => new ChannelConfig(
            channel, 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true)).ToArray(),
        "teste");

    // The checkout root, found by walking up from the test binary until the solution's own marker appears.
    private static string RepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory, "backend", "Resonalyze.Tests")))
            {
                return directory;
            }

            directory = Path.GetDirectoryName(directory);
        }

        throw new InvalidOperationException("A raiz do repositório não foi encontrada.");
    }
}
