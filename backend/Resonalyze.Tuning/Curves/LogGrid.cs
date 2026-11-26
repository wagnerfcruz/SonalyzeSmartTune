using System.Text.Json;
using System.Text.Json.Serialization;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Curves;

/// <summary>The Grade_Log every frequency curve is delivered on: the app-wide spatial-average grid, 20 Hz to 20 kHz in
/// 1024 points (about 102 points per octave, so at least 48 above 20 Hz as Req. 5.14 requires). The frequencies are
/// handed out exactly as computed, without rounding (Req. 1.8).</summary>
public static class LogGrid
{
    public const double StartHz = SpatialAverage.GridStartHz;

    public const double StopHz = SpatialAverage.GridStopHz;

    public const int Count = SpatialAverage.GridBandCount;

    private static readonly IReadOnlyList<double> Grid = SpatialAverage.BuildGrid();

    /// <summary>Strictly increasing; the same instance on every call, so callers can compare grids by reference.</summary>
    public static IReadOnlyList<double> Default => Grid;
}

/// <summary>One point of a curve: the frequency (or time) and its value, or null where nothing was measured (Req. 5.7).
/// The value is never dropped from the curve, only marked null, so the point count and positions are preserved from the
/// builder to the serialized object (Req. 5.16). Serialized as the <c>[x, y]</c> pair the frontend reads, with JSON
/// <c>null</c> for a missing value.</summary>
[JsonConverter(typeof(CurveValueJsonConverter))]
public readonly record struct CurveValue(double X, double? Y)
{
    /// <summary>True when the point carries a finite value: a null and a NaN both read as "no data".</summary>
    public bool HasValue => Y is { } y && double.IsFinite(y);

    /// <summary>The point of a DSP curve; a non-finite DSP value becomes a null point rather than a removed one.</summary>
    public static CurveValue From(double x, double y) =>
        new(x, double.IsFinite(y) ? y : null);

    /// <summary>Curve points as the <c>[x, y]</c> pairs of the JSON contract; the X values are kept unrounded.</summary>
    public static List<double?[]> ToPairs(IReadOnlyList<CurveValue> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        var pairs = new List<double?[]>(points.Count);
        foreach (CurveValue point in points)
        {
            pairs.Add([point.X, point.Y is { } y && double.IsFinite(y) ? y : null]);
        }

        return pairs;
    }
}

/// <summary>Writes a <see cref="CurveValue"/> as <c>[x, y]</c>, with <c>null</c> where the curve has no data.</summary>
public sealed class CurveValueJsonConverter : JsonConverter<CurveValue>
{
    public override CurveValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("Um ponto de curva é um par [f, y].");
        }

        reader.Read();
        double x = reader.GetDouble();
        reader.Read();
        double? y = reader.TokenType == JsonTokenType.Null ? null : reader.GetDouble();
        reader.Read();
        if (reader.TokenType != JsonTokenType.EndArray)
        {
            throw new JsonException("Um ponto de curva é um par [f, y].");
        }

        return new CurveValue(x, y);
    }

    public override void Write(Utf8JsonWriter writer, CurveValue value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        if (value.Y is { } y && double.IsFinite(y))
        {
            writer.WriteNumberValue(y);
        }
        else
        {
            writer.WriteNullValue();
        }

        writer.WriteEndArray();
    }
}
