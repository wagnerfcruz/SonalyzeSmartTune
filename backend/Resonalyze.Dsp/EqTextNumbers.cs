using System.Globalization;

namespace Resonalyze.Dsp;

// Parsing takes a point, or a lone comma, as the decimal separator under any culture; formatting is invariant so files are portable.
internal static class EqTextNumbers
{
    private static readonly NumberFormatInfo DecimalComma = new() { NumberDecimalSeparator = "," };

    // A tenth is 20 % of a wide Q 0.5; three decimals keep a fitted Q within 0.2 % and a round one short (Q 4.0).
    public const string QFormat = "0.0##";

    public static bool TryParse(string? token, out double value) => TryParse(token.AsSpan(), out value);

    public static bool TryParse(ReadOnlySpan<char> token, out double value)
    {
        // PEQ writers group no thousands, so a comma is a decimal comma; beside a point it is ambiguous and refused.
        NumberFormatInfo format = token.Contains(',') ? DecimalComma : NumberFormatInfo.InvariantInfo;
        return double.TryParse(token.Trim(), NumberStyles.Float, format, out value);
    }

    public static string Format(double value, string format) =>
        value.ToString(format, CultureInfo.InvariantCulture);
}
