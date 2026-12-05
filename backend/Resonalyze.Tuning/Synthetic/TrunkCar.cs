using System.Collections.ObjectModel;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Synthetic;

/// <summary>Which driver set <see cref="MeasurementSuiteVariants"/> hands out. The default is the demonstration's own
/// ten-channel suite, unchanged.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<SyntheticSuiteVariant>))]
public enum SyntheticSuiteVariant
{
    /// <summary>The demonstration's ten-channel suite, byte for byte what it always was (Req. 16.7).</summary>
    Default = 0,

    /// <summary>The user's own car: tweeters, mids and midbasses left and right, a realistic trunk subwoofer and the two
    /// rear-door fills (Req. 16.7).</summary>
    StegTrunkCar = 1
}

/// <summary>One channel of the user's synthetic car: a band-limited driver whose arrival to each microphone point is the
/// geometry's own flight path. One capture per channel and point is what a wizard round reads.</summary>
/// <param name="ChannelId">The channel's id in the project.</param>
/// <param name="Name">Display name, in Portuguese.</param>
/// <param name="Role">The channel's role.</param>
/// <param name="Side">The channel's side; <see cref="ChannelSide.Mono"/> for the trunk subwoofer.</param>
/// <param name="Zone">Suggested zone.</param>
/// <param name="GainDb">Level of the fundamental, dB.</param>
/// <param name="LowCutHz">Acoustic high-pass corner.</param>
/// <param name="HighCutHz">Acoustic low-pass corner.</param>
/// <param name="Hd2Db">Second harmonic, dB below the fundamental; null for a driver with no known harmonics.</param>
/// <param name="Hd3Db">Third harmonic, dB below the fundamental; null for a driver with no known harmonics.</param>
/// <param name="ArrivalMetersByPoint">Flight path to each microphone point, in metres.</param>
public sealed record TrunkCarChannel(
    string ChannelId,
    string Name,
    ChannelRole Role,
    ChannelSide Side,
    string Zone,
    double GainDb,
    double LowCutHz,
    double HighCutHz,
    double? Hd2Db,
    double? Hd3Db,
    IReadOnlyDictionary<string, double> ArrivalMetersByPoint)
{
    /// <summary>The driver as the existing synthetic cabin reads it at <paramref name="pointId"/>'s arrival. A channel
    /// with no known harmonics carries none, so the distortion view distinguishes "not analysed" from "clean".</param>
    public SyntheticDriver DriverAt(string pointId) => new(
        Name,
        ArrivalMetersByPoint[pointId] / StegTrunkCarFactory.SpeedOfSoundMetersPerSecond * 1000.0,
        LowCutHz,
        HighCutHz,
        GainDb,
        Hd2Db ?? -120.0,
        Hd3Db ?? -120.0,
        Role.ToString(),
        Side.ToString(),
        Zone);
}

/// <summary>The user's synthetic car (Req. 16.7): nine channels — tweeters, mids and midbasses left and right, a realistic
/// trunk subwoofer and the two rear-door fills — measured at p1–p9 and, when the listening position is "Ambos", at the
/// passenger's pa1–pa3. Each microphone point carries a seeded ±1 cm position jitter, so a test can repeat the same car
/// with a different draw and assert on what the engine keeps stable.</summary>
/// <param name="Channels">The car's channels, in a stable order.</param>
/// <param name="DriverPoints">The driver's microphone points, p1–p9.</param>
/// <param name="PassengerPoints">The passenger's points, pa1–pa3; empty when the car was built without them.</param>
/// <param name="MicPositionMeters">Where each microphone point actually sits, in the car's own coordinates (x forward, y to
/// the left, z up), AFTER the seeded jitter — so a test can bound the displacement the car really emitted instead of
/// re-running the generator's draw to guess at it.</param>
/// <param name="NominalMicPositionMeters">Where each microphone point sits BEFORE the jitter, as the factory placed it. The
/// pair lets a test read the jitter's own norm straight off the geometry the generator emitted.</param>
public sealed record TrunkCar(
    IReadOnlyList<TrunkCarChannel> Channels,
    IReadOnlyList<string> DriverPoints,
    IReadOnlyList<string> PassengerPoints,
    IReadOnlyDictionary<string, (double X, double Y, double Z)>? MicPositionMeters = null,
    IReadOnlyDictionary<string, (double X, double Y, double Z)>? NominalMicPositionMeters = null)
{
    /// <summary>The channel with <paramref name="channelId"/>, or null when the car has none.</summary>
    public TrunkCarChannel? Channel(string channelId) =>
        Channels.FirstOrDefault(channel => string.Equals(channel.ChannelId, channelId, StringComparison.Ordinal));

    /// <summary>Every microphone point the car was measured at, driver's first then the passenger's.</summary>
    public IReadOnlyList<string> AllPoints
    {
        get
        {
            var points = new List<string>(DriverPoints.Count + PassengerPoints.Count);
            points.AddRange(DriverPoints);
            points.AddRange(PassengerPoints);
            return Array.AsReadOnly(points.ToArray());
        }
    }
}

/// <summary>Builds the user's synthetic car (Req. 16.7, design C4). The geometry is deterministic: the same seed, steering
/// side and passenger flag always produce the same car, and only the seeded ±1 cm microphone jitter changes between two
/// draws, which is what the repeatability property varies.</summary>
public static class StegTrunkCarFactory
{
    /// <summary>The speed of sound at 20 °C, in m/s; the same constant the device grid converts delays with.</summary>
    public const double SpeedOfSoundMetersPerSecond = 343.2;

    /// <summary>The default seed of the user's car (Req. 16.7).</summary>
    public const int DefaultSeed = 20261203;

    /// <summary>How far the microphone may stray from its nominal position, in metres: ±1 cm (Req. 16.7, 25.1).</summary>
    public const double MicJitterMetres = 0.01;

    /// <summary>The car's driver points, p1–p9, in the protocol's own order.</summary>
    public static IReadOnlyList<string> DriverPoints { get; } = Array.AsReadOnly(new[]
    {
        "p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9"
    });

    /// <summary>The passenger's points, pa1–pa3.</summary>
    public static IReadOnlyList<string> PassengerPoints { get; } = Array.AsReadOnly(new[] { "pa1", "pa2", "pa3" });

    // Nominal microphone positions around ONE head, in metres: x forward, y to the car's left, z up, with the origin at
    // that head's rest point. The driver's points are p1–p9; the passenger's pa1–pa3 sit at the same ring about the other
    // seat, mirrored across the centre line.
    private static readonly (double X, double Y, double Z)[] DriverRing =
    {
        (0.00, 0.00, 0.02), // p1  centre, slightly up
        (0.10, 0.24, 0.00), // p2  front-left
        (0.00, 0.28, 0.00), // p3  left
        (-0.12, 0.24, 0.00), // p4  rear-left
        (0.00, 0.00, 0.00), // p5  centre of the head
        (-0.12, -0.24, 0.00), // p6  rear-right
        (0.00, -0.28, 0.00), // p7  right
        (0.10, -0.24, 0.00), // p8  front-right
        (-0.30, 0.00, 0.00) // p9  centre, behind
    };

    /// <summary>Builds the car. <paramref name="includePassenger"/> adds the passenger's pa1–pa3; without them the car is
    /// measured at the driver's points only.</summary>
    /// <param name="seed">Seed of the microphone jitter; the same seed gives the same car.</param>
    /// <param name="rhd">Right-hand drive: the driver sits on the right and the passenger on the left.</param>
    /// <param name="includePassenger">Whether the passenger's points pa1–pa3 are measured.</param>
    public static TrunkCar Build(int seed = DefaultSeed, bool rhd = false, bool includePassenger = false)
    {
        var jitter = new MicJitter(seed);

        // Each seat's centre line, in metres from the car's centre: the driver on the left (y = +0.37) in a LHD car, on
        // the right in a RHD one.
        double driverY = rhd ? -0.37 : 0.37;
        double passengerY = -driverY;

        var nominal = new Dictionary<string, (double X, double Y, double Z)>(StringComparer.Ordinal);
        Dictionary<string, (double X, double Y, double Z)> driverMics =
            MicPoints(DriverPoints, driverY, jitter, nominal);
        Dictionary<string, (double X, double Y, double Z)> passengerMics = includePassenger
            ? MicPoints(PassengerPoints, passengerY, jitter, nominal)
            : new Dictionary<string, (double X, double Y, double Z)>(0, StringComparer.Ordinal);

        var channels = new List<TrunkCarChannel>(9);
        foreach (TrunkDriverSpec spec in Specs(rhd))
        {
            var arrivals = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, (double X, double Y, double Z)> mic in driverMics)
            {
                arrivals[mic.Key] = spec.PathTo(mic.Value);
            }

            foreach (KeyValuePair<string, (double X, double Y, double Z)> mic in passengerMics)
            {
                arrivals[mic.Key] = spec.PathTo(mic.Value);
            }

            channels.Add(spec.ToChannel(arrivals));
        }

        // The positions the car was actually built from, driver's first then the passenger's: what a test needs to bound the
        // jitter is here, emitted by the same call that computed the paths, not re-derived from the seed afterwards.
        var positions = new Dictionary<string, (double X, double Y, double Z)>(
            driverMics.Count + passengerMics.Count, StringComparer.Ordinal);
        foreach (KeyValuePair<string, (double X, double Y, double Z)> mic in driverMics)
        {
            positions[mic.Key] = mic.Value;
        }

        foreach (KeyValuePair<string, (double X, double Y, double Z)> mic in passengerMics)
        {
            positions[mic.Key] = mic.Value;
        }

        return new TrunkCar(
            Array.AsReadOnly(channels.ToArray()),
            DriverPoints,
            includePassenger ? PassengerPoints : Array.Empty<string>(),
            new ReadOnlyDictionary<string, (double X, double Y, double Z)>(positions),
            new ReadOnlyDictionary<string, (double X, double Y, double Z)>(nominal));
    }

    // The microphone points about one seat's centre line, each with the seeded ±1 cm jitter.
    private static Dictionary<string, (double X, double Y, double Z)> MicPoints(
        IReadOnlyList<string> points, double seatY, MicJitter jitter,
        Dictionary<string, (double X, double Y, double Z)> nominal)
    {
        var result = new Dictionary<string, (double X, double Y, double Z)>(points.Count, StringComparer.Ordinal);
        for (int i = 0; i < points.Count && i < DriverRing.Length; i++)
        {
            (double x, double y, double z) = DriverRing[i];
            (double dx, double dy, double dz) = jitter.Next();
            result[points[i]] = (x + dx, seatY + y + dy, z + dz);
            nominal[points[i]] = (x, seatY + y, z);
        }

        return result;
    }

    private static IReadOnlyList<TrunkDriverSpec> Specs(bool rhd) => new[]
    {
        // The trunk subwoofer: a long acoustic path (about 2.6 m of folded trunk behind the seat), a second-order acoustic
        // low-pass at 90 Hz that both band-limits it and adds group delay, cabin gain, HD2 at −30 dB and little energy
        // above the low-pass, which is the leak the planner reads above 100 Hz (Req. 16.7, 15.7).
        new TrunkDriverSpec(
            "sub", "Subwoofer 12\" (Porta-Malas)", ChannelRole.Subwoofer, ChannelSide.Mono, "Sub",
            GainDb: 3.5, LowCutHz: 24.0, HighCutHz: 90.0, Hd2Db: -30.0, Hd3Db: -38.0,
            X: -2.45, Y: 0.00, Z: 0.30),
        new TrunkDriverSpec(
            "mb-l", "Midbass 6.5\" FL (Porta)", ChannelRole.Midbass, ChannelSide.Left, "Front",
            GainDb: 0.5, LowCutHz: 55.0, HighCutHz: 650.0, Hd2Db: -36.0, Hd3Db: -42.0,
            X: 0.25, Y: 0.82, Z: 0.30),
        new TrunkDriverSpec(
            "mb-r", "Midbass 6.5\" FR (Porta)", ChannelRole.Midbass, ChannelSide.Right, "Front",
            GainDb: -1.0, LowCutHz: 55.0, HighCutHz: 650.0, Hd2Db: -36.0, Hd3Db: -42.0,
            X: 0.25, Y: -0.82, Z: 0.30),
        new TrunkDriverSpec(
            "mid-l", "Midrange 3\" FL (Coluna)", ChannelRole.Midrange, ChannelSide.Left, "Front",
            GainDb: 1.2, LowCutHz: 220.0, HighCutHz: 5200.0, Hd2Db: null, Hd3Db: null,
            X: 0.42, Y: 0.80, Z: 0.72),
        new TrunkDriverSpec(
            "mid-r", "Midrange 3\" FR (Coluna)", ChannelRole.Midrange, ChannelSide.Right, "Front",
            GainDb: -0.4, LowCutHz: 220.0, HighCutHz: 5200.0, Hd2Db: null, Hd3Db: null,
            X: 0.42, Y: -0.80, Z: 0.72),
        new TrunkDriverSpec(
            "tw-l", "Tweeter 1\" FL (Coluna)", ChannelRole.Tweeter, ChannelSide.Left, "Front",
            GainDb: 1.8, LowCutHz: 1800.0, HighCutHz: 19500.0, Hd2Db: null, Hd3Db: null,
            X: 0.45, Y: 0.78, Z: 0.78),
        new TrunkDriverSpec(
            "tw-r", "Tweeter 1\" FR (Coluna)", ChannelRole.Tweeter, ChannelSide.Right, "Front",
            GainDb: 0.2, LowCutHz: 1800.0, HighCutHz: 19500.0, Hd2Db: null, Hd3Db: null,
            X: 0.45, Y: -0.78, Z: 0.78),
        new TrunkDriverSpec(
            "rear-l", "Rear Fill L (Porta Tras)", ChannelRole.Rear, ChannelSide.Left, "Rear",
            GainDb: -3.5, LowCutHz: 130.0, HighCutHz: 4200.0, Hd2Db: null, Hd3Db: null,
            X: -1.40, Y: 0.78, Z: 0.30),
        new TrunkDriverSpec(
            "rear-r", "Rear Fill R (Porta Tras)", ChannelRole.Rear, ChannelSide.Right, "Rear",
            GainDb: -4.2, LowCutHz: 130.0, HighCutHz: 4200.0, Hd2Db: null, Hd3Db: null,
            X: -1.40, Y: -0.78, Z: 0.30)
    };

    /// <summary>One channel's geometry and response before it is tied to the microphone points.</summary>
    private sealed record TrunkDriverSpec(
        string ChannelId,
        string Name,
        ChannelRole Role,
        ChannelSide Side,
        string Zone,
        double GainDb,
        double LowCutHz,
        double HighCutHz,
        double? Hd2Db,
        double? Hd3Db,
        double X,
        double Y,
        double Z)
    {
        /// <summary>The straight-line path from this driver to a microphone point, in metres. A driver keeps its own side
        /// in car coordinates, so the steering side changes which seat is nearer, not where the driver sits.</summary>
        public double PathTo((double X, double Y, double Z) mic)
        {
            double dx = mic.X - X;
            double dy = mic.Y - Y;
            double dz = mic.Z - Z;
            return Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
        }

        public TrunkCarChannel ToChannel(IReadOnlyDictionary<string, double> arrivals) => new(
            ChannelId, Name, Role, Side, Zone, GainDb, LowCutHz, HighCutHz, Hd2Db, Hd3Db, arrivals);
    }

    /// <summary>A seeded ±1 cm jitter, one draw per microphone point. A linear congruential generator keeps the whole car
    /// reproducible from its seed with no source of unseeded randomness (Req. 16.6).</summary>
    private sealed class MicJitter
    {
        private uint state;

        public MicJitter(int seed)
        {
            this.state = (uint)(seed == 0 ? 1 : seed);
        }

        public (double Dx, double Dy, double Dz) Next()
        {
            double x = ((NextUnit() * 2.0) - 1.0) * MicJitterMetres;
            double y = ((NextUnit() * 2.0) - 1.0) * MicJitterMetres;
            double z = ((NextUnit() * 2.0) - 1.0) * MicJitterMetres;
            double length = Math.Sqrt(x * x + y * y + z * z);
            double scale = length > MicJitterMetres ? MicJitterMetres / length : 1;
            return (x * scale, y * scale, z * scale);
        }

        private double NextUnit()
        {
            this.state = (this.state * 1_664_525u) + 1_013_904_223u;
            return this.state / 4_294_967_296.0;
        }
    }
}
