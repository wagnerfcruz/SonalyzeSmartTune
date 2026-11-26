using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;

namespace Resonalyze.Tuning.Quality;

/// <summary>
/// The loaded microphone calibration (Req. 10.11): once a calibration file is loaded, the displayed magnitude curves and
/// the level reads are corrected by it. The correction is a decibel offset per frequency, interpolated in log frequency
/// by <see cref="CalibrationFile.GetDecibelCorrection"/>, and it never touches the impulse or any engine decision.
/// </summary>
/// <param name="File">The loaded calibration; null when none is loaded, which leaves every curve untouched.</param>
public sealed record CalibrationApplication(CalibrationFile? File)
{
    /// <summary>No calibration loaded.</summary>
    public static CalibrationApplication None { get; } = new((CalibrationFile?)null);

    /// <summary>The calibration in <paramref name="text"/> (the two-column format of
    /// <see cref="CalibrationFile.Parse"/>); none when the text is blank or unreadable.</summary>
    public static CalibrationApplication Load(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return None;
        }

        CalibrationFile parsed = CalibrationFile.Parse(text, "requisição");
        return new CalibrationApplication(parsed);
    }

    /// <summary>True when a calibration is loaded and its points are usable.</summary>
    public bool IsLoaded => File is { LoadError: null } calibration && calibration.Points.Count > 0;

    /// <summary>The decibel correction at <paramref name="frequencyHz"/>; 0 when no calibration is loaded or the
    /// frequency is not a number.</summary>
    public double CorrectionDb(double frequencyHz) =>
        IsLoaded && double.IsFinite(frequencyHz) && frequencyHz > 0.0 ? File!.GetDecibelCorrection(frequencyHz) : 0.0;

    /// <summary>A measured level at <paramref name="frequencyHz"/>, in dB, corrected by the calibration; unchanged when no
    /// calibration is loaded.</summary>
    public double CorrectedLevelDb(double levelDb, double frequencyHz) => levelDb + CorrectionDb(frequencyHz);

    /// <summary>
    /// <paramref name="magnitude"/> with the calibration added to every point that carries a value; null values stay null
    /// and the frequencies are untouched (Req. 5.16). Returns the same instance when no calibration is loaded, so an
    /// uncalibrated curve costs nothing.
    /// </summary>
    public IReadOnlyList<CurveValue> ApplyToMagnitude(IReadOnlyList<CurveValue> magnitude)
    {
        ArgumentNullException.ThrowIfNull(magnitude);
        if (!IsLoaded)
        {
            return magnitude;
        }

        var corrected = new CurveValue[magnitude.Count];
        for (int i = 0; i < magnitude.Count; i++)
        {
            CurveValue point = magnitude[i];
            corrected[i] = point.Y is { } value && double.IsFinite(value)
                ? new CurveValue(point.X, value + File!.GetDecibelCorrection(point.X))
                : point;
        }

        return Array.AsReadOnly(corrected);
    }
}
