using System.Text.Json.Serialization;

namespace Resonalyze.Tuning;

/// <summary>The seats a tune is optimized for. <see cref="Driver"/> is the default of every new project and request
/// (Req. 3.1). Exchanged and stored as text ("Driver", "Both"); integer values are read too.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ListeningPosition>))]
public enum ListeningPosition
{
    /// <summary>Motorista: the driver's microphone points p1–p9.</summary>
    Driver = 0,

    /// <summary>Ambos: the worst case over the driver's points and the passenger's pa1–pa3, alongside the driver's own
    /// preset.</summary>
    Both = 1
}
