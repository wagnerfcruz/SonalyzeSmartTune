using System.Numerics;
using FsCheck.Xunit;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Import;
using Xunit;

namespace Resonalyze.Tests.Tuning;

public sealed class RewImportPropertyTests
{
    // Feature: car-audio-alignment-wizard, Property 14: Chegada recuperada na importação REW
    // **Validates: Requirements 9.1, 9.10**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(RewImportGenerators) })]
    public void ImportedWaveformPreservesFractionalArrival(RewImportCase sample)
    {
        RewImportResult result = RewImportService.Import(
            sample.Write(), RewImportExampleTests.Request, new RoundContext("r1", sample.SampleRate));
        Assert.Null(result.Failure);
        RewImportedCapture capture = Assert.IsType<RewImportedCapture>(result.Capture);
        Assert.True(capture.HasLoopbackReference);

        // The first bin of the symmetric pulse has zero phase at the peak. Read the imported delay
        // from the waveform itself, independently of the importer and its integer peak metadata.
        Complex bin = Complex.Zero;
        double[] impulse = capture.ImpulseResponse;
        for (int i = 0; i < impulse.Length; i++)
        {
            bin += impulse[i] * Complex.FromPolarCoordinates(1, -2 * Math.PI * i / impulse.Length);
        }

        double recovered = -(bin * Math.Sign(sample.Amplitude)).Phase * impulse.Length / (2 * Math.PI);
        Assert.InRange(Math.Abs(recovered - sample.ArrivalSamples), 0, 0.01);
        Assert.InRange(Math.Abs(capture.ArrivalSamples - sample.ArrivalSamples), 0, 0.01);
    }

    // Feature: car-audio-alignment-wizard, Property 15: Recusas da importação REW
    // **Validates: Requirements 9.2, 9.3, 9.4, 9.5, 9.6, 9.7**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(RewImportGenerators) })]
    public void EachSingleMutationIsRefusedAndTheOriginalIsAccepted(RewImportCase sample)
    {
        string text = sample.Write();
        var round = new RoundContext("r1", sample.SampleRate);
        RewImportRequest request = RewImportExampleTests.Request;
        RewImportResult original = RewImportService.Import(text, request, round);
        Assert.Null(original.Failure);
        RewImportedCapture capture = Assert.IsType<RewImportedCapture>(original.Capture);
        int differentRate = sample.SampleRate == 96_000 ? 44_100 : 96_000;

        foreach (RewExportMutation mutation in Enum.GetValues<RewExportMutation>())
        {
            string mutatedText = RewImpulseTextWriter.Mutate(text, mutation, differentRate);
            RewImportRequest mutatedRequest = mutation == RewExportMutation.ArrivalBeforeReference
                ? request with { TimingOffsetSeconds = -(sample.ArrivalSamples + 2) / sample.SampleRate }
                : request;
            RewImportResult result = RewImportService.Import(mutatedText, mutatedRequest, round);

            Assert.Null(result.Capture);
            Assert.Equal(RewImportExampleTests.ExpectedFailure(mutation, capture, differentRate), result.Failure);
        }
    }
}
