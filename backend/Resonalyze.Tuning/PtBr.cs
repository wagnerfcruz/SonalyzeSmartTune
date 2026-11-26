using System.Globalization;

namespace Resonalyze.Tuning;

/// <summary>Numbers and lists for user-facing Brazilian Portuguese messages: decimal comma and "a, b e c". Built on an
/// invariant-derived format, so it does not depend on the machine's culture data.</summary>
internal static class PtBr
{
    private static readonly NumberFormatInfo NumberFormat = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = "."
    };

    /// <summary>Fixed decimals: 21 with 2 → "21,00".</summary>
    public static string Number(double value, int decimals) =>
        PositiveZero(value).ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), NumberFormat);

    /// <summary>Up to 10 decimals, trailing zeros dropped: 0.5 → "0,5", 48 → "48".</summary>
    public static string Number(double value) =>
        PositiveZero(value).ToString("0.##########", NumberFormat);

    /// <summary>"a", "a e b", "a, b e c"; <paramref name="conjunction"/> is "e" or "ou".</summary>
    public static string List(IReadOnlyList<string> items, string conjunction = "e") => items.Count switch
    {
        0 => string.Empty,
        1 => items[0],
        _ => $"{string.Join(", ", items.Take(items.Count - 1))} {conjunction} {items[^1]}"
    };

    // .NET writes −0.0 as "-0".
    private static double PositiveZero(double value) => value == 0 ? 0 : value;
}
