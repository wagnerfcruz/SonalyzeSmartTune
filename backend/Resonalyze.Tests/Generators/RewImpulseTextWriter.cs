using System.Globalization;
using System.Text;

namespace Resonalyze.Tests.Generators;

internal enum RewExportMutation
{
    WindowApplied,
    MinimumPhase,
    NoLoopback,
    DifferentRate,
    NoHeaders,
    Truncated,
    NormalisedWithoutPeak,
    TimeZeroOutsideBuffer,
    ArrivalBeforeReference
}

internal static class RewImpulseTextWriter
{
    private const string OriginalInterval = "Sample interval (seconds)";
    private const string Normalised = "* IR is normalised";
    private const string NotNormalised = "* IR is not normalised";
    private const string NotWindowed = "* IR window has not been applied";
    private const string NotMinimumPhase = "* IR is not min phase";
    private const string DataStart = "* Data start";
    private const string PeakValue = "Peak value before normalisation";

    /// <summary>The band header a plain fixture writes, in the form the REW uses: whole hertz, thousands grouped.</summary>
    internal const string DefaultBand = "10 Hz to 30,000 Hz";

    public static string Write(
        ReadOnlySpan<double> samples, int sampleRate, double startTimeSeconds, int peakIndex, double? normaliseBy = null,
        string band = DefaultBand)
    {
        var text = new StringBuilder();
        text.Append("* Impulse Response data saved by REW\n");
        text.Append("* Measurement: IR sintética\n");
        text.Append("* Source: Sweep measurement\n");
        text.Append("* Excitation: 512k Log Swept Sine, 1 sweep at -10.0 dBFS using a loopback as a timing reference\n");
        // Verbatim: the band is the exporting machine's text, and the reader's whole job is to interpret it.
        text.Append("* Response measured over: ").Append(band).Append('\n');
        text.Append(normaliseBy.HasValue ? Normalised : NotNormalised).Append('\n');
        text.Append(NotWindowed).Append('\n');
        text.Append(NotMinimumPhase).Append('\n');
        if (normaliseBy is double peak)
        {
            text.Append(CultureInfo.InvariantCulture, $"{peak:R} // {PeakValue}\n");
        }

        text.Append(CultureInfo.InvariantCulture, $"{1.0 / sampleRate:R} // {OriginalInterval}\n");
        text.Append(CultureInfo.InvariantCulture, $"{startTimeSeconds:R} // Start time (seconds)\n");
        text.Append(CultureInfo.InvariantCulture, $"{samples.Length} // Response length\n");
        text.Append(CultureInfo.InvariantCulture, $"{peakIndex} // Peak index\n");
        text.Append("0 // Data offset (dB)\n");
        text.Append(DataStart).Append('\n');
        foreach (double sample in samples)
        {
            text.Append(CultureInfo.InvariantCulture, $"{sample / (normaliseBy ?? 1):R}\n");
        }

        return text.ToString();
    }

    public static string Mutate(string text, RewExportMutation mutation, int differentRate) => mutation switch
    {
        RewExportMutation.WindowApplied =>
            text.Replace(NotWindowed, "* IR window has been applied", StringComparison.Ordinal),
        RewExportMutation.MinimumPhase =>
            text.Replace(NotMinimumPhase, "* IR is min phase", StringComparison.Ordinal),
        RewExportMutation.NoLoopback =>
            text.Replace("a loopback", "an acoustic timing reference speaker", StringComparison.Ordinal),
        RewExportMutation.DifferentRate =>
            SetNumber(text, OriginalInterval, 1.0 / differentRate),
        RewExportMutation.NoHeaders =>
            text[(text.IndexOf(DataStart, StringComparison.Ordinal) + DataStart.Length + 1)..],
        RewExportMutation.Truncated =>
            text[..(text.LastIndexOf('\n', text.Length - 2) + 1)],
        RewExportMutation.NormalisedWithoutPeak =>
            RemoveHeader(text.Replace(NotNormalised, Normalised, StringComparison.Ordinal), PeakValue),
        RewExportMutation.TimeZeroOutsideBuffer =>
            SetNumber(text, "Start time (seconds)", 1),
        RewExportMutation.ArrivalBeforeReference => text,
        _ => throw new ArgumentOutOfRangeException(nameof(mutation))
    };

    public static string SetNumber(string text, string label, double value)
    {
        int labelIndex = text.IndexOf($" // {label}\n", StringComparison.Ordinal);
        int start = text.LastIndexOf('\n', labelIndex) + 1;
        return text[..start] + value.ToString("R", CultureInfo.InvariantCulture) + text[labelIndex..];
    }

    public static string RemoveHeader(string text, string label)
    {
        string suffix = $" // {label}\n";
        int labelIndex = text.IndexOf(suffix, StringComparison.Ordinal);
        if (labelIndex < 0)
        {
            return text;
        }

        int start = text.LastIndexOf('\n', labelIndex) + 1;
        return text.Remove(start, labelIndex + suffix.Length - start);
    }

    public static double[] GaussianImpulse(int length, int peakIndex, double width, double amplitude)
    {
        var samples = new double[length];
        for (int i = 0; i < samples.Length; i++)
        {
            double distance = (i - peakIndex) / width;
            samples[i] = amplitude * Math.Exp(-0.5 * distance * distance);
        }

        return samples;
    }
}
