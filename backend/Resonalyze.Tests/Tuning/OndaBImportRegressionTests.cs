using System.Globalization;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Import;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests of the Onda B audit, block 1 (REW import and culture-bound messages): each one reproduces a
/// counterexample the audit found, so the bug it pins cannot come back.
/// </summary>
public sealed class OndaBImportRegressionTests
{
    private static readonly RewImportRequest Request = new("sub", ChannelRole.Subwoofer, ChannelSide.Mono, "p5");
    private static readonly RoundContext Round = new("r1", 48_000);

    // A valid, loopback-referenced export: 96 samples, peak at 48, arrival 4 samples after t = 0.
    private static string Export() =>
        RewImpulseTextWriter.Write(RewImpulseTextWriter.GaussianImpulse(96, 48, 4, -0.25), 48_000, -44.0 / 48_000, 48);

    private static string WithBand(string band) =>
        Export().Replace("10 Hz to 30,000 Hz", band, StringComparison.Ordinal);

    // ---------------------------------------------------------------------------------------------------------------
    // 1 — the band header: "20.000 to 200.000 Hz" is 20 Hz to 200 Hz, not 20000 Hz to 200000 Hz
    // ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("20.000 to 200.000 Hz", 20.0, 200.0)]
    [InlineData("20,000 to 200,000 Hz", 20.0, 200.0)]
    [InlineData("10 Hz to 30,000 Hz", 10.0, 30_000.0)]
    [InlineData("19,999.9 to 20,000.1 Hz", 19_999.9, 20_000.1)]
    [InlineData("19.999,9 to 20.000,1 Hz", 19_999.9, 20_000.1)]
    [InlineData("20 to 200 Hz", 20.0, 200.0)]
    // An unambiguous decimal (one or two digits after a lone separator) reads as one whatever the other end says.
    [InlineData("20.5 to 200 Hz", 20.5, 200.0)]
    [InlineData("20 to 200.5 Hz", 20.0, 200.5)]
    [InlineData("20,5 to 200 Hz", 20.5, 200.0)]
    [InlineData("20 to 200,5 Hz", 20.0, 200.5)]
    [InlineData("20,5 to 200,5 Hz", 20.5, 200.5)]
    [InlineData("20.5 to 200.5 Hz", 20.5, 200.5)]
    [InlineData("20.5 to 30,000 Hz", 20.5, 30_000.0)]
    [InlineData("10 to 30,000.5 Hz", 10.0, 30_000.5)]
    // Only a tail of exactly three digits needs the thousands heuristic: any other tail is a decimal.
    [InlineData("20 to 200.1250 Hz", 20.0, 200.125)]
    [InlineData("20.50 Hz to 30,000 Hz", 20.5, 30_000.0)]
    public void TheBandHeaderReadsEachNumberByItsOwnSeparators(string band, double low, double high)
    {
        Assert.True(RewImpulseResponseTextFile.TryParse(WithBand(band), out var file, out string? problem), problem);
        Assert.Equal(low, file!.LowFrequencyHz);
        Assert.Equal(high, file.HighFrequencyHz);
    }

    [Theory]
    [InlineData("20.000 to 200.000 Hz", 20.0, 200.0)]
    [InlineData("20.5 to 200 Hz", 20.5, 200.0)]
    [InlineData("20 to 200.5 Hz", 20.0, 200.5)]
    [InlineData("20,5 to 200 Hz", 20.5, 200.0)]
    [InlineData("20 to 200,5 Hz", 20.0, 200.5)]
    // The capture's high edge is clamped to the round's Nyquist (24 kHz at 48 kHz), an existing contract.
    [InlineData("10 Hz to 30,000 Hz", 10.0, 24_000.0)]
    [InlineData("20 to 200.1250 Hz", 20.0, 200.125)]
    [InlineData("20.50 Hz to 30,000 Hz", 20.5, 24_000.0)]
    public void TheImportedCaptureKeepsTheBandOfTheExport(string band, double low, double high)
    {
        RewImportResult result = RewImportService.Import(WithBand(band), Request, Round);

        Assert.Null(result.Failure);
        RewImportedCapture capture = Assert.IsType<RewImportedCapture>(result.Capture);
        Assert.Equal(low, capture.LowFrequencyHz);
        Assert.Equal(high, capture.HighFrequencyHz);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 2 — a non-finite number in a recognised numeric header is a typed refusal, not a silent value
    // ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("NaN", "Data offset (dB)", RewImportProblem.Unreadable)]
    [InlineData("Infinity", "Data offset (dB)", RewImportProblem.Unreadable)]
    [InlineData("-Infinity", "Data offset (dB)", RewImportProblem.Unreadable)]
    [InlineData("NaN", "Start time (seconds)", RewImportProblem.NoStartTime)]
    [InlineData("Infinity", "Start time (seconds)", RewImportProblem.NoStartTime)]
    [InlineData("NaN", "Sample interval (seconds)", RewImportProblem.NoSampleInterval)]
    [InlineData("Infinity", "Sample interval (seconds)", RewImportProblem.NoSampleInterval)]
    [InlineData("NaN", "Response length", RewImportProblem.Unreadable)]
    [InlineData("Infinity", "Response length", RewImportProblem.Unreadable)]
    [InlineData("NaN", "Peak index", RewImportProblem.Unreadable)]
    [InlineData("Infinity", "Peak index", RewImportProblem.Unreadable)]
    public void ANonFiniteNumericHeaderIsRefusedWithATypedProblem(string value, string label, RewImportProblem code)
    {
        string text = SetHeaderValue(Export(), value, label);

        Assert.False(RewImpulseResponseTextFile.TryParse(text, out var file, out string? problem, out RewImportProblem actual));
        Assert.Null(file);
        Assert.Equal(code, actual);
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    [Theory]
    [InlineData("NaN", "Data offset (dB)", RewImportProblem.Unreadable)]
    [InlineData("Infinity", "Data offset (dB)", RewImportProblem.Unreadable)]
    [InlineData("NaN", "Start time (seconds)", RewImportProblem.NoStartTime)]
    [InlineData("NaN", "Sample interval (seconds)", RewImportProblem.NoSampleInterval)]
    [InlineData("NaN", "Response length", RewImportProblem.Unreadable)]
    [InlineData("NaN", "Peak index", RewImportProblem.Unreadable)]
    public void ANonFiniteHeaderIsRefusedBeforeALaterLineCanOverwriteIt(string value, string label, RewImportProblem code)
    {
        // The bad line comes first and a good one repeats the same header: the first value must still refuse the file.
        string text = InsertBeforeData(Export(), $"{value} // {label}\n0 // {label}\n");

        Assert.False(RewImpulseResponseTextFile.TryParse(text, out var file, out string? problem, out RewImportProblem actual));
        Assert.Null(file);
        Assert.Equal(code, actual);
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    public void ANonFiniteDeclaredPeakOfANonNormalisedExportIsRefused(string peak)
    {
        // The export is not normalised, so the peak header is not needed to restore the level: a non-finite one is
        // still a corrupt header, refused with the typed problem rather than carried into the capture.
        string text = SetHeaderValue(Export(), peak, "Peak value before normalisation");

        Assert.False(RewImpulseResponseTextFile.TryParse(text, out var file, out _, out RewImportProblem code));
        Assert.Null(file);
        Assert.Equal(RewImportProblem.Unreadable, code);
    }

    [Fact]
    public void TheFractionalImportAndTheExistingRefusalsStillHold()
    {
        RewImportResult imported = RewImportService.Import(Export(), Request, Round);
        Assert.Null(imported.Failure);
        Assert.Equal(4.0, imported.Capture!.ArrivalSamples, precision: 10);

        foreach (RewExportMutation mutation in Enum.GetValues<RewExportMutation>())
        {
            if (mutation == RewExportMutation.ArrivalBeforeReference)
            {
                continue;
            }

            string text = RewImpulseTextWriter.Mutate(Export(), mutation, 96_000);
            Assert.NotNull(RewImportService.Import(text, Request, Round).Failure);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 3 — the frequency-response reader: headers and comments pass, a bad data row is refused
    // ---------------------------------------------------------------------------------------------------------------

    private const string ValidRows = "20 1\n500 0\n1000 0\n2000 0\n20000 -1\n";

    [Theory]
    [InlineData("* Freq(Hz) SPL(dB)\n" + ValidRows)]
    [InlineData("# Freq(Hz) SPL(dB)\n" + ValidRows)]
    [InlineData("Freq(Hz) SPL(dB)\n" + ValidRows)]
    [InlineData("* Measurement: alvo\n* Freq(Hz) SPL(dB)\n" + ValidRows)]
    [InlineData("* Measurement: alvo\nFreq(Hz) SPL(dB)\n" + ValidRows)]
    [InlineData(ValidRows)]
    public void RecognisedHeadersAndTheUnmarkedColumnLineAreAccepted(string text)
    {
        Assert.True(FrequencyResponseTextFile.TryParse(text, out var file, out string? problem), problem);
        Assert.Equal(5, file!.FrequenciesHz.Length);
        Assert.Equal(1000.0, file.FrequenciesHz[2]);
        Assert.True(TargetCurve.FromRewText(text).IsSuccess);
    }

    [Theory]
    [InlineData("lixo\n" + ValidRows)]
    [InlineData("20 1\n500 0\n1000 0\n2000 0\nlixo\n20000 -1\n")]
    [InlineData("20 1\n500 0\n1000 0\n2000 0\nabc def\n20000 -1\n")]
    [InlineData("20 1\n500 0\n750 1,5e500\n1000 0\n2000 0\n20000 -1\n")]
    [InlineData("20 1\n500 0\n1000 0\n2000 0\n0 0\n20000 -1\n")]
    [InlineData("20 1\n500 0\n1000 0\n2000 0\n-100 0\n20000 -1\n")]
    [InlineData("20 1\n500 0\n1000 0\n2000 0\n1000 0\n20000 -1\n")]
    [InlineData("20 1\n500 0\n1000 0\n2000 0\n1500 0\n20000 -1\n")]
    [InlineData("20 1\n500 0\n1000 0\n2000 0\nNaN 0\n20000 -1\n")]
    [InlineData("20 1\n500 0\n1000 0\n2000 0\n3000 Infinity\n20000 -1\n")]
    public void ABadLineInAnOtherwiseValidFileIsRefused(string text)
    {
        Assert.False(FrequencyResponseTextFile.TryParse(text, out var file, out string? problem));
        Assert.Null(file);
        Assert.False(string.IsNullOrWhiteSpace(problem));

        TargetCurveResult target = TargetCurve.FromRewText(text);
        Assert.False(target.IsSuccess);
        Assert.Null(target.Curve);
        Assert.False(string.IsNullOrWhiteSpace(target.Code));
        Assert.False(string.IsNullOrWhiteSpace(target.Message));
    }

    [Fact]
    public void AnOverflowingLevelBetweenTwoGoodRowsIsRefusedAsNonFinite()
    {
        // "1,5e500" is a decimal comma and an exponent past double's range: the row is refused, not skipped.
        const string text = "20 1\n500 0\n750 1,5e500\n1000 0\n2000 0\n20000 -1\n";

        Assert.False(FrequencyResponseTextFile.TryParse(text, out var file, out string? problem));
        Assert.Null(file);
        Assert.False(string.IsNullOrWhiteSpace(problem));

        TargetCurveResult target = TargetCurve.FromRewText(text);
        Assert.False(target.IsSuccess);
        Assert.Null(target.Curve);
        Assert.Equal(TargetCurveCodes.NonFinite, target.Code);
        Assert.False(string.IsNullOrWhiteSpace(target.Message));
    }

    [Fact]
    public void TheSameRowWithAFiniteLevelIsAccepted()
    {
        // The control: the same file with "750 1,5" is a valid target, so the refusal above is the row's doing.
        const string text = "20 1\n500 0\n750 1,5\n1000 0\n2000 0\n20000 -1\n";

        Assert.True(FrequencyResponseTextFile.TryParse(text, out var file, out string? problem), problem);
        Assert.Equal(6, file!.FrequenciesHz.Length);
        Assert.Equal(750.0, file.FrequenciesHz[2]);
        Assert.Equal(1.5, file.LevelsDb[2]);

        TargetCurveResult target = TargetCurve.FromRewText(text);
        Assert.True(target.IsSuccess, target.Message);
    }

    [Theory]
    [InlineData("20,5 1\n500 0\n1000 0\n2000 0\n20000 -1\n")]
    [InlineData("20,5;1\n500;0\n1000;0\n2000;0\n20000;-1\n")]
    [InlineData("20,5\t1\n500\t0\n1000\t0\n2000\t0\n20000\t-1\n")]
    public void TheAcceptedDecimalCommaAndColumnSeparatorsStillRead(string text)
    {
        Assert.True(FrequencyResponseTextFile.TryParse(text, out var file, out string? problem), problem);
        Assert.Equal(20.5, file!.FrequenciesHz[0]);
        Assert.True(TargetCurve.FromRewText(text).IsSuccess);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 4 — the numeric refusals of the impulse-response reader name their format provider
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheFractionalRateMessageIsTheSameUnderEnUsAndPtBr()
    {
        string text = RewImpulseTextWriter.SetNumber(Export(), "Sample interval (seconds)", 1.0 / 48_000.5);

        string underEnUs = RunUnder(CultureInfo.GetCultureInfo("en-US"), text);
        string underPtBr = RunUnder(CultureInfo.GetCultureInfo("pt-BR"), text);

        Assert.Equal(underEnUs, underPtBr);
        Assert.Contains("48000.5", underEnUs, StringComparison.Ordinal);
        Assert.DoesNotContain("48000,5", underEnUs, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFractionalPeakIndexMessageIsTheSameUnderEnUsAndPtBr()
    {
        // 96.5 rounds to 97, outside the 96-sample buffer: the refusal names the fractional index it read.
        string text = RewImpulseTextWriter.SetNumber(Export(), "Peak index", 96.5);

        string underEnUs = RunUnder(CultureInfo.GetCultureInfo("en-US"), text);
        string underPtBr = RunUnder(CultureInfo.GetCultureInfo("pt-BR"), text);

        Assert.Equal(underEnUs, underPtBr);
        Assert.Contains("96.5", underEnUs, StringComparison.Ordinal);
        Assert.DoesNotContain("96,5", underEnUs, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFractionalTimeZeroMessageIsTheSameUnderEnUsAndPtBr()
    {
        // A fractional start time puts t = 0 at a fractional sample outside the buffer: the refusal prints it.
        string text = RewImpulseTextWriter.SetNumber(Export(), "Start time (seconds)", 96.5 / 48_000);

        string underEnUs = RunUnder(CultureInfo.GetCultureInfo("en-US"), text);
        string underPtBr = RunUnder(CultureInfo.GetCultureInfo("pt-BR"), text);

        Assert.Equal(underEnUs, underPtBr);
        Assert.Contains("96.5", underEnUs, StringComparison.Ordinal);
        Assert.DoesNotContain("96,5", underEnUs, StringComparison.Ordinal);
    }

    private static string RunUnder(CultureInfo culture, string text)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try
        {
            Assert.False(RewImpulseResponseTextFile.TryParse(text, out _, out string? problem));
            return problem!;
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    // Inserts header lines just before the data block.
    private static string InsertBeforeData(string text, string lines)
    {
        int dataStart = text.IndexOf("* Data start", StringComparison.Ordinal);
        Assert.True(dataStart >= 0);
        return text[..dataStart] + lines + text[dataStart..];
    }

    // Replaces the value of the header line that ends with "// label"; inserts the line before the data when absent.
    private static string SetHeaderValue(string text, string value, string label)
    {
        string suffix = $" // {label}\n";
        int labelIndex = text.IndexOf(suffix, StringComparison.Ordinal);
        if (labelIndex < 0)
        {
            int dataStart = text.IndexOf("* Data start", StringComparison.Ordinal);
            Assert.True(dataStart >= 0, label);
            return text[..dataStart] + value + suffix + text[dataStart..];
        }

        int start = text.LastIndexOf('\n', labelIndex) + 1;
        return text[..start] + value + text[labelIndex..];
    }
}
