using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Import;
using Resonalyze.Tuning.Import.Rew;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The bridge reads and writes numbers in the invariant culture only, and the identity it derives does not depend on the
/// machine's culture. A pt-BR machine whose current culture writes "0,0025" must reach the same import as an en-US one.
/// </summary>
public sealed class RewCultureIndependenceTests
{
    private const int SampleRate = 48_000;

    [Theory]
    [InlineData("en-US")]
    [InlineData("pt-BR")]
    [InlineData("de-DE")]
    [InlineData("tr-TR")]
    public void TheImportedCaptureAndItsIdentityAreTheSameUnderEveryCurrentCulture(string culture)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        CultureInfo originalUi = CultureInfo.CurrentUICulture;
        try
        {
            var target = new CultureInfo(culture);
            CultureInfo.CurrentCulture = target;
            CultureInfo.CurrentUICulture = target;

            double[] samples = RewImpulseTextWriter.GaussianImpulse(512, 96, 4, -0.25);
            double startTime = (48.375 - 96) / SampleRate;
            string export = RewImpulseTextWriter.Write(samples, SampleRate, startTime, 96);
            var request = new RewImportRequest("sub", ChannelRole.Subwoofer, ChannelSide.Mono, "p5");
            var round = new RoundContext("r1", SampleRate);

            RewImportResult fromFile = RewImportService.Import(export, request, round);
            RewImportResult fromApi = RewImportService.Import(
                new RewImpulseResponseData(
                    samples, SampleRate, startTime, 96, 10, 24_000, "IR", true, false, false, "Loopback"),
                request, round);

            Assert.Null(fromFile.Failure);
            Assert.Null(fromApi.Failure);
            Assert.Equal(48.375, fromFile.Capture!.ArrivalSamples, precision: 9);
            Assert.Equal(48.375, fromApi.Capture!.ArrivalSamples, precision: 9);

            // The identity is derived from numbers and a hash: the machine's culture cannot change it, or a project saved
            // on one machine would not recognise its own captures on another.
            var destination = new RewImportDestination("sub", ChannelRole.Subwoofer, ChannelSide.Mono, "p5", "r1");
            RewMeasurementIdentity identity = RewMeasurementIdentity.For(
                "aaaa-1",
                new RewImpulseResponseData(
                    samples, SampleRate, startTime, 96, 10, 24_000, "IR", true, false, false, "Loopback"),
                destination);

            Assert.Equal("rew-", identity.CaptureId[..4]);
            Assert.Equal(32, identity.CaptureId.Length - 4);
            Assert.Matches("^[0-9a-f]{24}$", identity.Revision);
            Assert.Equal(identity.CaptureId, RewMeasurementIdentity.For(
                "aaaa-1",
                new RewImpulseResponseData(
                    samples, SampleRate, startTime, 96, 10, 24_000, "IR", true, false, false, "Loopback"),
                destination).CaptureId);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            CultureInfo.CurrentUICulture = originalUi;
        }
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("pt-BR")]
    public void TheBridgeReadsTheSamePayloadUnderEveryCurrentCulture(string culture)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        CultureInfo originalUi = CultureInfo.CurrentUICulture;
        try
        {
            var target = new CultureInfo(culture);
            CultureInfo.CurrentCulture = target;
            CultureInfo.CurrentUICulture = target;

            using JsonDocument document = JsonDocument.Parse("""
                {"startTime":-0.001,"sampleRate":48000.5,"delay":0.0025,"title":"IR"}
                """);
            JsonElement root = document.RootElement;

            // A decimal point is a decimal point in JSON, whatever the machine writes for a decimal comma.
            Assert.Equal(-0.001, RewJson.Number(root, "startTime"));
            Assert.Equal(0.0025, RewJson.Number(root, "delay"));
            Assert.Equal(48_000.5, RewJson.Number(root, "sampleRate"));
            Assert.Null(RewJson.AsInteger(RewJson.Member(root, "sampleRate")!.Value));
            Assert.Equal("IR", RewJson.Text(root, "title"));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            CultureInfo.CurrentUICulture = originalUi;
        }
    }

    [Fact]
    public void TheSameMeasurementReadAsTextAndAsApiHasTheSameRevision()
    {
        double[] samples = RewImpulseTextWriter.GaussianImpulse(512, 96, 4, -0.25);
        double startTime = (48.375 - 96) / SampleRate;

        RewImpulseResponseTextFile file = RewImpulseResponseTextFile.Parse(
            RewImpulseTextWriter.Write(samples, SampleRate, startTime, 96));
        var api = new RewImpulseResponseData(
            samples, SampleRate, startTime, 96, 10, 30_000, "IR", true, false, false, "Loopback");

        // The file states its band as "10 Hz to 30,000 Hz", the API states 10 and 30000; the revision hashes the same
        // band, so the same measurement read either way is the same revision.
        Assert.Equal(RewMeasurementIdentity.RevisionOf(file.ToData()), RewMeasurementIdentity.RevisionOf(api));
    }
}
