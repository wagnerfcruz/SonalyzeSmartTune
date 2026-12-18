using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Import;
using Resonalyze.Tuning.Import.Rew;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tests.Generators;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The T7 text export and the T24 live API must import the same measurement identically. This fixture carries the tolerance
/// the two carriers are compared under, states why each figure has the size it has, and proves the parity on the same
/// measurement read both ways.
/// </summary>
/// <remarks>
/// <para><b>Tolerances and their reason.</b> The two carriers do not hold the same numbers: the text export writes decimal
/// text that the reader parses back to a double, while the API sends IEEE 754 single precision floats. A single-precision
/// value is exact to a relative 2⁻²⁴ (about 6e-8); a double read from text is exact to the last written digit, which the REW
/// writes with enough digits to round-trip. The comparison therefore allows:</para>
/// <list type="bullet">
/// <item><b>Samples:</b> 1e-6 relative to the response's peak. A float32 holds a sample to 6e-8 of its own value, and the
/// peak of a sweep response is the largest sample, so 1e-6 covers the rounding with two orders of margin.</item>
/// <item><b>Arrival:</b> 1e-3 samples. The arrival is the peak index minus the fractional t = 0 index; both carriers carry
/// the same start time to float32 precision, so the difference is far below a thousandth of a sample — the order the
/// engine resolves arrival times at, which is why this bound is the one that matters.</item>
/// <item><b>Magnitude:</b> 0.05 dB, computed from the same FFT of the two responses over the same gate. A relative sample
/// error of 1e-6 is 1e-5 dB on the magnitude of the band the sweep covered; 0.05 dB is fifty times that, and still far
/// below the 0.1 dB a display curve is read to.</item>
/// <item><b>Phase:</b> 0.5° in the band the sweep covered, away from the bins where the magnitude is so small that the phase
/// is numerically meaningless (below −60 dB of the peak). The single-precision rounding of the samples moves a phase by
/// about 1e-5° in the covered band; 0.5° is the margin that survives the FFT's own conditioning.</item>
/// </list>
/// <para>The phase bound is only meaningful where the response has energy. At a null the phase of a sampled response is
/// set by whatever rounding the carrier applied, so comparing it there would measure the float32 grid, not the import; the
/// fixture excludes those bins explicitly rather than widening the tolerance until they pass.</para>
/// </remarks>
public sealed class RewCarrierParityTests
{
    private const int SampleRate = 48_000;
    private const int Length = 512;
    private const int PeakIndex = 96;
    private const double ArrivalSamples = 48.375;
    private const double PulseWidth = 4.0;
    private const double Amplitude = -0.25;

    private static readonly RewImportRequest Request =
        new("sub", ChannelRole.Subwoofer, ChannelSide.Mono, "p5");

    private static readonly RoundContext Round = new("r1", SampleRate);

    /// <summary>The largest sample difference two carriers may show, relative to the response's peak.</summary>
    internal const double SampleToleranceRelativeToPeak = 1e-6;

    /// <summary>The largest arrival difference, in samples.</summary>
    internal const double ArrivalToleranceSamples = 1e-3;

    /// <summary>The largest magnitude difference, in dB.</summary>
    internal const double MagnitudeToleranceDb = 0.05;

    /// <summary>The largest phase difference, in degrees, in the band where the response has energy.</summary>
    internal const double PhaseToleranceDegrees = 0.5;

    /// <summary>How far below the response's peak magnitude a bin must be before its phase is excluded from the
    /// comparison.</summary>
    internal const double PhaseFloorBelowPeakDb = -60.0;

    [Fact]
    public void TheSameMeasurementImportsIdenticallyFromTheTextExportAndFromTheLiveApi()
    {
        double[] samples = RewImpulseTextWriter.GaussianImpulse(Length, PeakIndex, PulseWidth, Amplitude);
        double startTime = (ArrivalSamples - PeakIndex) / SampleRate;
        string export = RewImpulseTextWriter.Write(samples, SampleRate, startTime, PeakIndex);

        RewImportResult fromFile = RewImportService.Import(export, Request, Round);
        RewImportResult fromApi = RewImportService.Import(
            ApiCarrier(samples, startTime, PeakIndex, "IR sintética"), Request, Round);

        Assert.Null(fromFile.Failure);
        Assert.Null(fromApi.Failure);

        RewImportedCapture fileCapture = fromFile.Capture!;
        RewImportedCapture apiCapture = fromApi.Capture!;

        // The metadata the two carriers both carry must agree exactly: a measurement that reads as a different rate, band
        // or name depending on how it was read would be a different measurement.
        Assert.Equal(fileCapture.SampleRateHz, apiCapture.SampleRateHz);
        Assert.Equal(fileCapture.RoundId, apiCapture.RoundId);
        Assert.Equal(fileCapture.LowFrequencyHz, apiCapture.LowFrequencyHz);
        Assert.Equal(fileCapture.HighFrequencyHz, apiCapture.HighFrequencyHz);
        Assert.Equal(fileCapture.MeasurementName, apiCapture.MeasurementName);
        Assert.Equal(fileCapture.HasLoopbackReference, apiCapture.HasLoopbackReference);
        Assert.Equal(fileCapture.Source, apiCapture.Source);

        double peak = 0;
        foreach (double sample in fileCapture.ImpulseResponse)
        {
            peak = Math.Max(peak, Math.Abs(sample));
        }

        Assert.Equal(fileCapture.ImpulseResponse.Length, apiCapture.ImpulseResponse.Length);
        for (int i = 0; i < fileCapture.ImpulseResponse.Length; i++)
        {
            Assert.InRange(
                Math.Abs(fileCapture.ImpulseResponse[i] - apiCapture.ImpulseResponse[i]),
                0,
                SampleToleranceRelativeToPeak * peak);
        }

        Assert.InRange(
            Math.Abs(fileCapture.ArrivalSamples - apiCapture.ArrivalSamples), 0, ArrivalToleranceSamples);
        Assert.Equal(fileCapture.PeakIndex, apiCapture.PeakIndex);
    }

    [Fact]
    public void TheSameMeasurementHasTheSameMagnitudeAndPhaseWhicheverCarrierItCameFrom()
    {
        double[] samples = RewImpulseTextWriter.GaussianImpulse(Length, PeakIndex, PulseWidth, Amplitude);
        double startTime = (ArrivalSamples - PeakIndex) / SampleRate;
        string export = RewImpulseTextWriter.Write(samples, SampleRate, startTime, PeakIndex);

        RewImportedCapture fromFile = RewImportService.Import(export, Request, Round).Capture!;
        RewImportedCapture fromApi = RewImportService.Import(
            ApiCarrier(samples, startTime, PeakIndex, "IR sintética"), Request, Round).Capture!;

        (double[] fileMagnitude, double[] filePhase) = Spectrum(fromFile.ImpulseResponse);
        (double[] apiMagnitude, double[] apiPhase) = Spectrum(fromApi.ImpulseResponse);

        Assert.Equal(fileMagnitude.Length, apiMagnitude.Length);

        double peakDb = double.NegativeInfinity;
        foreach (double magnitude in fileMagnitude)
        {
            peakDb = Math.Max(peakDb, magnitude);
        }

        for (int bin = 0; bin < fileMagnitude.Length; bin++)
        {
            Assert.InRange(Math.Abs(fileMagnitude[bin] - apiMagnitude[bin]), 0, MagnitudeToleranceDb);

            // Phase is only a property of the response where the response has energy; at a null the sampled value is
            // rounding, not signal, and comparing it would measure the float32 grid instead of the import.
            if (fileMagnitude[bin] < peakDb + PhaseFloorBelowPeakDb)
            {
                continue;
            }

            Assert.InRange(
                Math.Abs(WrapDegrees(filePhase[bin] - apiPhase[bin])), 0, PhaseToleranceDegrees);
        }
    }

    [Fact]
    public void TheParityHoldsForEveryCarrierIndependentlyOfTheScaleTheRewWrote()
    {
        // A normalised export writes its samples divided by the peak and states the peak; the API sends them whole. The
        // importer must restore the same scale, or the two carriers would differ by a constant factor that no tolerance
        // would hide.
        foreach (double amplitude in new[] { -0.83, -0.12, 0.25, 0.73 })
        {
            double[] samples = RewImpulseTextWriter.GaussianImpulse(Length, PeakIndex, PulseWidth, amplitude);
            double startTime = (ArrivalSamples - PeakIndex) / SampleRate;
            string normalised = RewImpulseTextWriter.Write(
                samples, SampleRate, startTime, PeakIndex, normaliseBy: Math.Abs(amplitude));
            string plain = RewImpulseTextWriter.Write(samples, SampleRate, startTime, PeakIndex);

            RewImportedCapture fromNormalised = RewImportService.Import(normalised, Request, Round).Capture!;
            RewImportedCapture fromPlain = RewImportService.Import(plain, Request, Round).Capture!;
            RewImportedCapture fromApi = RewImportService.Import(
                ApiCarrier(samples, startTime, PeakIndex, "IR sintética"), Request, Round).Capture!;

            for (int i = 0; i < Length; i++)
            {
                Assert.Equal(fromPlain.ImpulseResponse[i], fromNormalised.ImpulseResponse[i], precision: 12);
                Assert.InRange(
                    Math.Abs(fromPlain.ImpulseResponse[i] - fromApi.ImpulseResponse[i]),
                    0,
                    SampleToleranceRelativeToPeak * Math.Abs(amplitude));
            }
        }
    }

    [Fact]
    public void BothCarriersRefuseTheSameMeasurementInTheSameTerms()
    {
        double[] samples = RewImpulseTextWriter.GaussianImpulse(Length, PeakIndex, PulseWidth, Amplitude);
        double startTime = (ArrivalSamples - PeakIndex) / SampleRate;

        // A rate that differs from the round's: the refusal must read the same whichever way the response arrived.
        RewImportResult fileRefusal = RewImportService.Import(
            RewImpulseTextWriter.Write(samples, SampleRate, startTime, PeakIndex), Request, new RoundContext("r1", 96_000));
        RewImportResult apiRefusal = RewImportService.Import(
            ApiCarrier(samples, startTime, PeakIndex, "IR sintética"), Request, new RoundContext("r1", 96_000));

        Assert.Equal(fileRefusal.Failure, apiRefusal.Failure);
    }

    [Fact]
    public async Task TheLiveApiCarrierProducesTheSameImportAsTheTextExportOverAStubRew()
    {
        // The whole path the wizard takes: read the measurement from the REW over HTTP, then import it onto the round's
        // time base — compared with the same measurement exported as text and imported by the T7 path.
        double[] samples = RewImpulseTextWriter.GaussianImpulse(Length, PeakIndex, PulseWidth, Amplitude);
        double startTime = (ArrivalSamples - PeakIndex) / SampleRate;

        using var handler = new StubRew(samples, startTime, PeakIndex);
        using var bridge = new RewApiBridge(new RewApiClient(handler));
        RewApiResult<RewImpulseResponseData> read = await bridge.GetImpulseResponseAsync("aaaa-1");
        Assert.True(read.Succeeded, read.Failure?.Message);

        RewImportResult fromApi = RewImportService.Import(read.Value!, Request, Round);
        RewImportResult fromFile = RewImportService.Import(
            RewImpulseTextWriter.Write(samples, SampleRate, startTime, PeakIndex), Request, Round);

        Assert.Null(fromApi.Failure);
        Assert.Null(fromFile.Failure);
        Assert.InRange(
            Math.Abs(fromFile.Capture!.ArrivalSamples - fromApi.Capture!.ArrivalSamples),
            0,
            ArrivalToleranceSamples);
        Assert.Equal(fromFile.Capture.ImpulseResponse.Length, fromApi.Capture.ImpulseResponse.Length);
        for (int i = 0; i < Length; i++)
        {
            Assert.InRange(
                Math.Abs(fromFile.Capture.ImpulseResponse[i] - fromApi.Capture.ImpulseResponse[i]),
                0,
                SampleToleranceRelativeToPeak * Math.Abs(Amplitude));
        }
    }

    /// <summary>The measurement as the live API carrier holds it: the samples whole, with their time base.</summary>
    private static RewImpulseResponseData ApiCarrier(
        double[] samples, double startTime, int peakIndex, string name) => new(
        samples,
        SampleRate,
        startTime,
        peakIndex,
        lowFrequencyHz: 10,
        highFrequencyHz: 24_000,
        measurementName: name,
        isLoopbackReferenced: true,
        isWindowed: false,
        isMinimumPhase: false,
        timingReference: "Loopback");

    /// <summary>Magnitude in dB and phase in degrees of a real response, over one whole-buffer FFT.</summary>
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

    /// <summary>A REW answering the two calls the bridge makes, over the measurement given.</summary>
    private sealed class StubRew(double[] samples, double startTime, int peakIndex) : HttpMessageHandler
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
                     "sampleRate":{{SampleRate}},"timingReference":"Loopback","peakIndex":{{peakIndex}},
                     "response":"{{EncodeBigEndian(samples)}}"}
                    """)
                : """
                  {"uuid":"aaaa-1","title":"IR sintética","measurementType":"Sweep",
                   "timingReference":"Loopback","sampleRate":48000,"startFreq":10,"endFreq":24000}
                  """;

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
