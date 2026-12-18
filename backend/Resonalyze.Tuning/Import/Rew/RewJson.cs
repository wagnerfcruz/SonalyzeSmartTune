using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Resonalyze.Tuning.Import.Rew;

/// <summary>
/// Reads the REW's JSON by meaning rather than by exact member name, so a release that renames or adds a field does not
/// silently turn a real measurement into a wrong one.
/// </summary>
/// <remarks>
/// Two rules hold everywhere here. A member is found by a set of accepted spellings, compared without case; a value is
/// read from whatever JSON type it arrives in (a number, a numeric string, a boolean), because the REW writes numbers as
/// numbers in some endpoints and as strings in others. Nothing is parsed with the machine's culture: a value that is not
/// written in a form this reader recognises is refused, never guessed at.
/// </remarks>
public static class RewJson
{
    private const NumberStyles NumberStyle = NumberStyles.Float;

    /// <summary>The first member of <paramref name="element"/> named by any of <paramref name="names"/>, or null.</summary>
    /// <param name="element">The object to read.</param>
    /// <param name="names">The accepted spellings, in preference order.</param>
    public static JsonElement? Member(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (string name in names)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return property.Value;
                }
            }
        }

        return null;
    }

    /// <summary>The member's text, or null when it is absent, null or empty.</summary>
    public static string? Text(JsonElement element, params string[] names)
    {
        if (Member(element, names) is not { } value)
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => NullIfBlank(value.GetString()),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => bool.TrueString,
            JsonValueKind.False => bool.FalseString,
            _ => null
        };
    }

    /// <summary>
    /// The member as a finite double, or null when it is absent, not a number, or not finite. A value the REW writes as
    /// <c>"NaN"</c>, <c>"Infinity"</c> or an empty string — the summary of a measurement that has no such figure — reads
    /// as null rather than as a number that would poison a later calculation.
    /// </summary>
    public static double? Number(JsonElement element, params string[] names)
    {
        if (Member(element, names) is not { } value)
        {
            return null;
        }

        return AsNumber(value);
    }

    /// <summary>One JSON value as a finite double, or null when it cannot be read as one.</summary>
    public static double? AsNumber(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number => value.TryGetDouble(out double number) && double.IsFinite(number) ? number : null,
        JsonValueKind.String => ParseInvariant(value.GetString()),
        _ => null
    };

    /// <summary>One JSON value as an integer, or null when it is not a whole number that fits.</summary>
    public static int? AsInteger(JsonElement value)
    {
        double? number = AsNumber(value);
        if (number is not { } finite || finite < int.MinValue || finite > int.MaxValue)
        {
            return null;
        }

        double rounded = Math.Round(finite);
        return Math.Abs(finite - rounded) < 1e-9 ? (int)rounded : null;
    }

    /// <summary>One JSON value as a boolean, or null when it is not one.</summary>
    public static bool? AsBoolean(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => bool.TryParse(value.GetString(), out bool parsed) ? parsed : null,
        JsonValueKind.Number => AsNumber(value) is { } number ? Math.Abs(number) > 1e-12 : null,
        _ => null
    };

    /// <summary>
    /// One JSON value as an instant in UTC, or null when it is not a date this reader recognises. The REW writes dates as
    /// ISO 8601 in the machine's own offset, which <see cref="DateTimeOffset.TryParse(string, IFormatProvider,
    /// DateTimeStyles, out DateTimeOffset)"/> reads with the invariant culture and any offset; a value without an offset is
    /// taken as UTC, which is what the REW means by it.
    /// </summary>
    public static DateTimeOffset? AsInstant(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 } text)
        {
            return null;
        }

        if (DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset parsed))
        {
            return parsed.ToUniversalTime();
        }

        return null;
    }

    /// <summary>
    /// A REW array as doubles: the API sends 32-bit floats big-endian, base64-encoded (the REW documents the byte order and
    /// gives a worked example). A body that is not base64 of a whole number of float32 values reads as null rather than as
    /// a shorter array silently.
    /// </summary>
    /// <param name="value">The member that carries the array.</param>
    public static double[]? Array(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 } base64)
        {
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }

        if (bytes.Length % sizeof(float) != 0)
        {
            return null;
        }

        var samples = new double[bytes.Length / sizeof(float)];
        for (int i = 0; i < samples.Length; i++)
        {
            // Big-endian, as the REW documents: the high byte comes first.
            int offset = i * sizeof(float);
            uint bits = ((uint)bytes[offset] << 24) | ((uint)bytes[offset + 1] << 16) |
                        ((uint)bytes[offset + 2] << 8) | bytes[offset + 3];
            samples[i] = BitConverter.UInt32BitsToSingle(bits);
        }

        return samples;
    }

    /// <summary>Writes a command body in the shape every REW command endpoint takes.</summary>
    /// <param name="command">The command's name, as the REW lists it.</param>
    /// <param name="parameters">The command's parameters; null for a command that takes none.</param>
    public static string WriteCommand(string command, IReadOnlyDictionary<string, string>? parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("command", command);
            if (parameters is { Count: > 0 })
            {
                writer.WriteStartObject("parameters");
                foreach (KeyValuePair<string, string> parameter in parameters)
                {
                    writer.WriteString(parameter.Key, parameter.Value);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Writes a boolean body, as the flag endpoints of the REW take.</summary>
    public static string WriteBoolean(bool value) => value ? "true" : "false";

    private static double? ParseInvariant(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        // The REW's own spellings for "no such figure"; reading them as a number would be a lie.
        string trimmed = text.Trim();
        if (trimmed.Equals("NaN", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Infinity", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("-Infinity", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("null", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return double.TryParse(trimmed, NumberStyle, CultureInfo.InvariantCulture, out double parsed) &&
               double.IsFinite(parsed)
            ? parsed
            : null;
    }

    private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
