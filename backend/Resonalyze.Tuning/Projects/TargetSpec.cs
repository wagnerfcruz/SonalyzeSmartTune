using System.Text.Json.Serialization;

namespace Resonalyze.Tuning.Projects;

/// <summary>The project's target curve (Curva_Alvo, Req. 4.1, 18): the parameters of a parametric target, or the points
/// of a curve imported from a REW frequency-response file.</summary>
/// <param name="Kind">How the target was made.</param>
/// <param name="Name">The name shown to the user: the imported file's name, or a label for the parametric target.</param>
/// <param name="Parametric">The parameters of a <see cref="TargetKind.Parametric"/> target; null for an imported one.</param>
/// <param name="Points">The curve of an <see cref="TargetKind.Imported"/> target, in ascending frequency; empty for a
/// parametric target, whose curve follows from its parameters.</param>
public sealed record TargetSpec(
    TargetKind Kind,
    string Name,
    ParametricTarget? Parametric,
    IReadOnlyList<TargetPoint> Points);

/// <summary>How a target curve was made. Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TargetKind>))]
public enum TargetKind
{
    /// <summary>Flat, plus a bass boost and a tilt, at 0 dB at 1 kHz (Req. 18.3).</summary>
    Parametric = 0,

    /// <summary>Read from a REW frequency-response .txt file (Req. 18.1).</summary>
    Imported = 1
}

/// <summary>The parameters of the parametric target (Req. 18.3): flat, plus a bass boost below
/// <see cref="LfCornerHz"/>, plus a tilt over the whole band, at 0 dB at 1 kHz.</summary>
/// <param name="LfBoostDb">The bass boost, in dB.</param>
/// <param name="LfCornerHz">The corner of the bass boost, about 100 Hz.</param>
/// <param name="TiltDbPerDecade">The tilt in dB per decade; a negative tilt falls toward high frequencies.</param>
public sealed record ParametricTarget(double LfBoostDb, double LfCornerHz, double TiltDbPerDecade);

/// <summary>One point of a target curve: the level in dB at a frequency in Hz.</summary>
public sealed record TargetPoint(double FrequencyHz, double LevelDb);
