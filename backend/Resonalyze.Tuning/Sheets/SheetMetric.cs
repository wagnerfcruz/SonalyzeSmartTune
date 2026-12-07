using System.Globalization;

namespace Resonalyze.Tuning.Sheets;

/// <summary>
/// One reading of the structured result the sheet, the fine-tune, the verification and the audit share (Req. 21.10): a
/// quantity with its unit and either a finite value or the reason it is unavailable. A metric never carries a made-up
/// number: when the value is null, <see cref="Reason"/> says, in Portuguese, why it could not be read.
/// </summary>
/// <param name="Key">The stable key of the quantity, e.g. <c>marginOct</c>.</param>
/// <param name="Label">The quantity as the user reads it, in Portuguese.</param>
/// <param name="Unit">The unit, or null for a dimensionless quantity.</param>
/// <param name="Value">The reading; null when unavailable.</param>
/// <param name="Reason">Why the reading is unavailable, in Portuguese; null when <paramref name="Value"/> is present.</param>
public sealed record SheetMetric(string Key, string Label, string? Unit, double? Value, string? Reason)
{
    /// <summary>True when the metric has a finite reading.</summary>
    public bool IsAvailable => Value is { } value && double.IsFinite(value);

    /// <summary>A metric with a reading.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a finite number.</exception>
    public static SheetMetric Read(string key, string label, string? unit, double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "A available metric needs a finite value.");
        }

        return new SheetMetric(key, label, unit, value, null);
    }

    /// <summary>A metric without a reading, with the reason it is unavailable.</summary>
    /// <exception cref="ArgumentException">The reason is blank.</exception>
    public static SheetMetric Unavailable(string key, string label, string? unit, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("An unavailable metric needs a reason.", nameof(reason));
        }

        return new SheetMetric(key, label, unit, null, reason);
    }

    /// <summary>The value with its unit for the user, in Brazilian Portuguese: "0,02 oct", "-3,5 dB", "95 Hz"; the
    /// unavailable marker when there is no reading.</summary>
    public string Display()
    {
        if (!IsAvailable)
        {
            return UnavailableMarker;
        }

        string number = PtBr.Number(Value!.Value, Decimals);
        return Unit is null ? number : $"{number} {Unit}";
    }

    /// <summary>What the sheet shows for a metric that has no reading.</summary>
    public const string UnavailableMarker = "indisponível";

    // Two decimals for the quantities that live on a fine grid (ms, dB, oct), none for whole-hertz readings.
    private int Decimals => Unit switch
    {
        "Hz" => 0,
        "graus" => 0,
        "°" => 0,
        _ => 2
    };

    /// <summary>The invariant text of the value, for the CSV: a decimal point and no unit, or an empty field when the
    /// reading is unavailable. A reader rebuilds the metric from this text and <see cref="Reason"/>.</summary>
    public string InvariantValue() =>
        IsAvailable ? Value!.Value.ToString("R", CultureInfo.InvariantCulture) : string.Empty;
}