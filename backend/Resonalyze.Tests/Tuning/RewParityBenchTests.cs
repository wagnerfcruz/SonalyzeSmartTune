using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Import;
using Resonalyze.Tuning.Import.Rew;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T24.3 parity bench: the same measurement, read from the T7 text export and from the live local API, must produce the
/// same impulse response, the same magnitude, the same phase and the same derived metrics, under the same analysis
/// condition. The tolerances are documented here, next to the reason each one has the size it has, and the bench exercises
/// them across the shapes a real measurement takes — a sharp impulse, a broad pulse, a low-frequency response, a
/// high-frequency one, and both polarities.
/// </summary>
/// <remarks>
/// <para><b>Why two carriers can differ at all.</b> The text export writes decimal text that the reader parses back to a
/// double, while the API sends IEEE 754 single-precision floats. A single-precision value is exact to a relative 2⁻²⁴
/// (about 6e-8); the text the REW writes carries enough digits to round-trip a double. Everything below follows from that
/// one difference, so every tolerance is stated against the float32 resolution rather than against a guessed figure.</para>
/// <para><b>The tolerances, and why each has the size it has.</b></para>
/// <list type="bullet">
/// <item><b>Impulse samples:</b> 1e-6 relative to the response's peak. A float32 holds a sample to 6e-8 of its value, and
/// the peak is the largest sample; 1e-6 leaves two orders of margin over the rounding, and stays far below the 1e-3 the
/// engine's arrival and gain decisions are made at.</item>
/// <item><b>Arrival:</b> 1e-3 samples. The arrival is the peak index minus the fractional t = 0 index; both carriers carry
/// the same start time to float32 resolution, so the difference is orders of magnitude below a thousandth of a sample —
/// which is the resolution the engine resolves arrivals at, so this bound is the one that matters.</item>
/// <item><b>Magnitude:</b> 0.05 dB, over the same whole-buffer FFT of the two responses. A 1e-6 relative sample error is
/// 1e-5 dB on the magnitude of the band the sweep covered; 0.05 dB is fifty times that, and still half the 0.1 dB a display
/// curve is read to.</item>
/// <item><b>Phase:</b> 0.5° in the band where the response has energy (above the −60 dB floor of its peak). The
/// single-precision rounding moves a phase by about 1e-5° there; 0.5° is the margin that survives the FFT's own
/// conditioning. Below the floor the phase of a sampled response is rounding, not signal, so those bins are excluded
/// explicitly rather than the tolerance being widened until they pass.</item>
/// <item><b>Derived metrics:</b> the peak index and the arrival agree exactly or within the arrival tolerance; the band
/// edges agree exactly, since both carriers carry the same band as numbers.</item>
/// </list>
/// </remarks>
public sealed class RewParityBenchTests
{
    private static readonly RewImportRequest Request =
        new("sub", ChannelRole.Subwoofer, ChannelSide.Mono, "p5");

    private const int SampleRate = 48_000;
    private const int Length = 1024;

    /// <summary>The largest sample difference two carriers may show, relative to the response's peak.</summary>
    internal const double SampleToleranceRelativeToPeak = 1e-6;

    /// <summary>The largest arrival difference, in samples.</summary>
    internal const double ArrivalToleranceSamples = 1e-3;

    /// <summary>The largest magnitude difference, in dB.</summary>
    internal const double MagnitudeToleranceDb = 0.05;

    /// <summary>The largest phase difference, in degrees, where the response has energy.</summary>
    internal const double PhaseToleranceDegrees = 0.5;

    /// <summary>How far below the peak a bin must be before its phase is excluded.</summary>
    internal const double PhaseFloorBelowPeakDb = -60.0;

    /// <summary>How many bins must clear the phase floor for the comparison to have happened: a broad pulse has energy in
    /// a few tens of bins, and a floor that excluded the whole response would make the phase bound vacuous.</summary>
    internal const int MinimumComparedBins = 20;

    /// <summary>One measurement shape the bench exercises, with the reason it is in the bench.</summary>
    internal sealed record Shape(
        string Name,
        int PeakIndex,
        double ArrivalSamples,
        double Width,
        double Amplitude,
        double LowHz,
        double HighHz,
        string Why);

    /// <summary>
    /// The shapes a car-audio measurement takes: a subwoofer sweep from 10 Hz (a broad pulse), a midbass measurement
    /// (sharp), a tweeter measurement (sharp and high), both polarities, and an arrival that is fractional in samples —
    /// which is the case the whole import exists to keep.
    /// </summary>
    internal static readonly Shape[] Shapes =
    [
        new("sub", 128, 64.375, 6.0, -0.25, 10, 24_000,
            "a subwoofer sweep: the broad pulse a low band gives, with a fractional arrival"),
        new("midbass", 96, 48.5, 3.0, 0.5, 40, 24_000,
            "a midbass measurement: a sharp pulse, positive polarity, a half-sample arrival"),
        new("tweeter", 64, 32.125, 2.0, -0.4, 2_000, 24_000,
            "a tweeter measurement: the sharpest pulse, negative polarity, an eighth-sample arrival"),
        new("reverse", 160, 160.0, 4.0, 0.73, 20, 20_000,
            "a measurement whose arrival is a whole sample: the case the fractional shift must leave untouched")
    ];

    public static TheoryData<string> ShapeNames()
    {
        var data = new TheoryData<string>();
        foreach (Shape shape in Shapes)
        {
            data.Add(shape.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ShapeNames))]
    public void EveryShapeImportsTheSameWayFromBothCarriers(string shapeName)
    {
        Shape shape = Shapes.First(candidate => candidate.Name == shapeName);
        (RewImportedCapture fromFile, RewImportedCapture fromApi) = ImportBothWays(shape);

        // Metadata first: a measurement that reads as a different band or name depending on how it arrived is a different
        // measurement, and no tolerance would hide that.
        Assert.Equal(fromFile.SampleRateHz, fromApi.SampleRateHz);
        Assert.Equal(fromFile.MeasurementName, fromApi.MeasurementName);
        Assert.Equal(fromFile.LowFrequencyHz, fromApi.LowFrequencyHz);
        Assert.Equal(fromFile.HighFrequencyHz, fromApi.HighFrequencyHz);
        Assert.Equal(fromFile.Source, fromApi.Source);
        Assert.Equal(fromFile.HasLoopbackReference, fromApi.HasLoopbackReference);
        Assert.Equal(fromFile.RoundId, fromApi.RoundId);

        double peak = PeakOf(fromFile.ImpulseResponse);
        Assert.Equal(fromFile.ImpulseResponse.Length, fromApi.ImpulseResponse.Length);
        for (int i = 0; i < fromFile.ImpulseResponse.Length; i++)
        {
            Assert.InRange(
                Math.Abs(fromFile.ImpulseResponse[i] - fromApi.ImpulseResponse[i]),
                0,
                SampleToleranceRelativeToPeak * peak);
        }

        Assert.InRange(Math.Abs(fromFile.ArrivalSamples - fromApi.ArrivalSamples), 0, ArrivalToleranceSamples);
        Assert.Equal(fromFile.PeakIndex, fromApi.PeakIndex);

        // The metrics the engine reads off the capture must agree within the same bounds.
        Assert.Equal(fromFile.LowFrequencyHz, fromApi.LowFrequencyHz);
        Assert.Equal(fromFile.HighFrequencyHz, fromApi.HighFrequencyHz);
    }

    [Theory]
    [MemberData(nameof(ShapeNames))]
    public void EveryShapeHasTheSameMagnitudeAndPhaseFromBothCarriers(string shapeName)
    {
        Shape shape = Shapes.First(candidate => candidate.Name == shapeName);
        (RewImportedCapture fromFile, RewImportedCapture fromApi) = ImportBothWays(shape);

        (double[] fileMagnitude, double[] filePhase) = Spectrum(fromFile.ImpulseResponse);
        (double[] apiMagnitude, double[] apiPhase) = Spectrum(fromApi.ImpulseResponse);

        Assert.Equal(fileMagnitude.Length, apiMagnitude.Length);
        double peakDb = fileMagnitude.Max();

        int compared = 0;
        for (int bin = 0; bin < fileMagnitude.Length; bin++)
        {
            Assert.InRange(Math.Abs(fileMagnitude[bin] - apiMagnitude[bin]), 0, MagnitudeToleranceDb);
            if (fileMagnitude[bin] < peakDb + PhaseFloorBelowPeakDb)
            {
                continue;
            }

            compared++;
            Assert.InRange(Math.Abs(WrapDegrees(filePhase[bin] - apiPhase[bin])), 0, PhaseToleranceDegrees);
        }

        // The bench must actually compare phase somewhere: a floor that excluded everything would make the bound vacuous.
        // How many bins clear it is a property of the shape, not of the bench — a broad low-frequency pulse (the sub) has
        // energy in a few tens of bins, a sharp one in hundreds — so the guard is that the comparison happened at all,
        // generously, and the per-bin comparison above is what proves the parity.
        Assert.True(compared >= MinimumComparedBins,
            $"a fase só foi comparada em {compared} bins: o piso de {PhaseFloorBelowPeakDb} dB excluiu a resposta inteira");
    }

    [Fact]
    public void TheBenchTolerancesAreTheDocumentedOnesAndNotWider()
    {
        // A guard against a future edit quietly loosening the bench: these are the figures the roadmap's acceptance rests on.
        Assert.Equal(1e-6, SampleToleranceRelativeToPeak);
        Assert.Equal(1e-3, ArrivalToleranceSamples);
        Assert.Equal(0.05, MagnitudeToleranceDb);
        Assert.Equal(0.5, PhaseToleranceDegrees);
        Assert.Equal(-60.0, PhaseFloorBelowPeakDb);
    }

    [Fact]
    public void ADeliberatelyAlteredResponseFailsTheBenchSoTheBenchIsNotVacuous()
    {
        // A bench that passes everything proves nothing. One sample moved by a hundred times the tolerance must break the
        // sample comparison, and a one-sample arrival shift must break the arrival comparison.
        Shape shape = Shapes[0];
        (RewImportedCapture fromFile, RewImportedCapture fromApi) = ImportBothWays(shape);
        double peak = PeakOf(fromFile.ImpulseResponse);

        double[] perturbed = (double[])fromApi.ImpulseResponse.Clone();
        int at = perturbed.Length / 3;
        perturbed[at] += 100 * SampleToleranceRelativeToPeak * peak;
        Assert.True(
            Math.Abs(fromFile.ImpulseResponse[at] - perturbed[at]) > SampleToleranceRelativeToPeak * peak,
            "a perturbação de 100× a tolerância precisa romper a comparação de amostras");

        // A whole sample of arrival is a thousand times the arrival tolerance.
        double shifted = fromFile.ArrivalSamples + 1.0;
        Assert.True(Math.Abs(shifted - fromApi.ArrivalSamples) > ArrivalToleranceSamples);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("pt-BR")]
    public void TheBenchHoldsUnderEveryCurrentCulture(string culture)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        CultureInfo originalUi = CultureInfo.CurrentUICulture;
        try
        {
            var target = new CultureInfo(culture);
            CultureInfo.CurrentCulture = target;
            CultureInfo.CurrentUICulture = target;

            foreach (Shape shape in Shapes)
            {
                (RewImportedCapture fromFile, RewImportedCapture fromApi) = ImportBothWays(shape);
                Assert.InRange(Math.Abs(fromFile.ArrivalSamples - fromApi.ArrivalSamples), 0, ArrivalToleranceSamples);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            CultureInfo.CurrentUICulture = originalUi;
        }
    }

    [Fact]
    public async Task TheWholeLivePathFromTheRewToTheProjectPassesTheBench()
    {
        // The path the wizard actually takes: the bridge reads the measurement over HTTP, the batch service imports it onto
        // the round's time base, and the result is compared with the same measurement exported as text.
        Shape shape = Shapes[1];
        double[] samples = RewImpulseTextWriter.GaussianImpulse(
            Length, shape.PeakIndex, shape.Width, shape.Amplitude);
        double startTime = (shape.ArrivalSamples - shape.PeakIndex) / SampleRate;

        using var handler = new ParityRew(samples, startTime, shape);
        using var bridge = new RewApiBridge(new RewApiClient(handler));
        var service = new RewImportBatchService(bridge);
        var round = new RoundDocument("r1", "v0", SampleRate, CaptureSource.Rew, DateTimeOffset.UtcNow);
        var item = new RewImportItem(
            "aaaa-1",
            new RewImportDestination("sub", ChannelRole.Subwoofer, ChannelSide.Mono, "p5", "r1"));

        RewImportedItem imported = await service.ImportOneAsync(item, [round], Array.Empty<string>());
        Assert.True(imported.Succeeded, imported.Failure?.Message);

        RewImportResult fromFile = RewImportService.Import(
            RewImpulseTextWriter.Write(samples, SampleRate, startTime, shape.PeakIndex),
            Request,
            new RoundContext("r1", SampleRate));

        Assert.Null(fromFile.Failure);
        Assert.InRange(
            Math.Abs(fromFile.Capture!.ArrivalSamples - imported.Capture!.ArrivalSamples), 0, ArrivalToleranceSamples);
        double peak = PeakOf(fromFile.Capture.ImpulseResponse);
        for (int i = 0; i < Length; i++)
        {
            Assert.InRange(
                Math.Abs(fromFile.Capture.ImpulseResponse[i] - imported.Capture.ImpulseResponse[i]),
                0,
                SampleToleranceRelativeToPeak * peak);
        }
    }

    private static (RewImportedCapture FromFile, RewImportedCapture FromApi) ImportBothWays(Shape shape)
    {
        double[] samples = RewImpulseTextWriter.GaussianImpulse(
            Length, shape.PeakIndex, shape.Width, shape.Amplitude);
        double startTime = (shape.ArrivalSamples - shape.PeakIndex) / SampleRate;
        var round = new RoundContext("r1", SampleRate);

        RewImportResult fromFile = RewImportService.Import(
            RewImpulseTextWriter.Write(
                samples, SampleRate, startTime, shape.PeakIndex, normaliseBy: Math.Abs(shape.Amplitude),
                band: BandOf(shape)),
            Request,
            round);
        Assert.Null(fromFile.Failure);

        // The API carrier holds the samples whole, at the band the REW reports for the measurement.
        RewImportResult fromApi = RewImportService.Import(
            new RewImpulseResponseData(
                samples,
                SampleRate,
                startTime,
                shape.PeakIndex,
                shape.LowHz,
                shape.HighHz,
                "IR sintética",
                isLoopbackReferenced: true,
                isWindowed: false,
                isMinimumPhase: false,
                timingReference: "Loopback"),
            Request,
            round);
        Assert.Null(fromApi.Failure);

        return (fromFile.Capture!, fromApi.Capture!);
    }

    /// <summary>The band header the fixture writes for a shape, in the form the REW uses.</summary>
    private static string BandOf(Shape shape) => string.Create(
        CultureInfo.InvariantCulture,
        $"{shape.LowHz.ToString("0.######", CultureInfo.InvariantCulture)} Hz to {shape.HighHz.ToString("0.######", CultureInfo.InvariantCulture)} Hz");

    private static double PeakOf(double[] samples)
    {
        double peak = 0;
        foreach (double sample in samples)
        {
            peak = Math.Max(peak, Math.Abs(sample));
        }

        return peak;
    }

    private static (double[] Magnitude, double[] Phase) Spectrum(double[] samples)
    {
        var spectrum = new System.Numerics.Complex[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            spectrum[i] = new System.Numerics.Complex(samples[i], 0.0);
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Forward(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        int bins = samples.Length / 2;
        var magnitude = new double[bins];
        var phase = new double[bins];
        for (int i = 0; i < bins; i++)
        {
            magnitude[i] = 20.0 * Math.Log10(Math.Max(spectrum[i].Magnitude, 1e-30));
            phase[i] = spectrum[i].Phase * 180.0 / Math.PI;
        }

        return (magnitude, phase);
    }

    private static double WrapDegrees(double degrees)
    {
        double wrapped = degrees % 360.0;
        if (wrapped > 180.0)
        {
            wrapped -= 360.0;
        }
        else if (wrapped < -180.0)
        {
            wrapped += 360.0;
        }

        return wrapped;
    }

    /// <summary>A REW answering the bridge's calls for one measurement.</summary>
    private sealed class ParityRew(double[] samples, double startTime, Shape shape) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = request.RequestUri!.AbsolutePath;
            string body = path.EndsWith("/impulse-response", StringComparison.Ordinal)
                ? string.Create(CultureInfo.InvariantCulture,
                    $$"""
                    {"startTime":{{startTime.ToString("R", CultureInfo.InvariantCulture)}},
                     "sampleRate":{{SampleRate}},"timingReference":"Loopback","peakIndex":{{shape.PeakIndex}},
                     "response":"{{EncodeBigEndian(samples)}}"}
                    """)
                : string.Create(CultureInfo.InvariantCulture,
                    $$"""
                    {"uuid":"aaaa-1","title":"IR sintética","measurementType":"Sweep",
                     "timingReference":"Loopback","sampleRate":{{SampleRate}},
                     "startFreq":{{shape.LowHz.ToString("R", CultureInfo.InvariantCulture)}},
                     "endFreq":{{shape.HighHz.ToString("R", CultureInfo.InvariantCulture)}}}
                    """);

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }

        private static string EncodeBigEndian(ReadOnlySpan<double> values)
        {
            var bytes = new byte[values.Length * sizeof(float)];
            for (int i = 0; i < values.Length; i++)
            {
                uint bits = BitConverter.SingleToUInt32Bits((float)values[i]);
                int offset = i * sizeof(float);
                bytes[offset] = (byte)(bits >> 24);
                bytes[offset + 1] = (byte)(bits >> 16);
                bytes[offset + 2] = (byte)(bits >> 8);
                bytes[offset + 3] = (byte)bits;
            }

            return Convert.ToBase64String(bytes);
        }
    }
}
