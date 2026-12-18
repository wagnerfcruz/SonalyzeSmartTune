using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Import.Rew;

/// <summary>Where one REW measurement goes in the project, and how a re-import of it is recognised.</summary>
/// <param name="ChannelId">The project channel the measurement was taken of.</param>
/// <param name="Role">The channel's role, as the project declares it.</param>
/// <param name="Side">The channel's side, as the project declares it.</param>
/// <param name="PointId">The microphone point, e.g. "p5".</param>
/// <param name="RoundId">The round the capture belongs to; its sample rate must match the measurement's.</param>
/// <param name="TimingOffsetSeconds">A REW timing offset to take back out, in seconds and in REW's sign; 0 when none.</param>
public sealed record RewImportDestination(
    string ChannelId,
    ChannelRole Role,
    ChannelSide Side,
    string PointId,
    string RoundId,
    double TimingOffsetSeconds = 0)
{
    /// <summary>The <see cref="RewImportRequest"/> the import service takes.</summary>
    public RewImportRequest ToRequest() => new(ChannelId, Role, Side, PointId, TimingOffsetSeconds);
}

/// <summary>
/// The identity of one imported measurement: which REW measurement it is, which revision of that measurement, and where it
/// went. This is what makes a re-import idempotent — the same measurement, unchanged, at the same destination yields the
/// same identity and therefore the same capture, so the project gains no duplicate and loses no metadata.
/// </summary>
/// <param name="MeasurementUuid">The REW measurement's UUID, which survives reordering and reloading.</param>
/// <param name="Revision">A fingerprint of the measurement's content: the samples, the rate, the time base, the peak and the
/// band. A measurement that was re-windowed, re-referenced or otherwise changed in the REW has a different revision, and is
/// a different capture rather than an overwrite of the old one.</param>
/// <param name="DestinationKey">The destination the capture was imported to, so the same measurement of two channels or two
/// points is two captures.</param>
public sealed record RewMeasurementIdentity(string MeasurementUuid, string Revision, string DestinationKey)
{
    /// <summary>
    /// The capture id this identity earns. Derived, never random: a second import of the same measurement at the same
    /// destination produces the same id, which is what turns the import into an update of the existing capture instead of a
    /// duplicate. The prefix keeps an imported capture recognisable next to the native and synthetic ones.
    /// </summary>
    public string CaptureId => "rew-" + Hash($"{MeasurementUuid}\n{Revision}\n{DestinationKey}", 32);

    /// <summary>The identity of <paramref name="data"/> imported to <paramref name="destination"/>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static RewMeasurementIdentity For(
        string measurementUuid, RewImpulseResponseData data, RewImportDestination destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(measurementUuid);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(destination);

        string destinationKey = string.Join(
            "\n",
            destination.ChannelId,
            destination.PointId,
            destination.RoundId,
            Invariant(destination.TimingOffsetSeconds));

        return new RewMeasurementIdentity(measurementUuid, RevisionOf(data), destinationKey);
    }

    /// <summary>
    /// A fingerprint of the measurement's content, in the terms the import uses. The samples are hashed in their float32
    /// form — the precision a project file keeps them at and the precision the REW's API sends them at — so the same
    /// measurement read as text and read over the API hashes the same, and a sample the REW changed by more than float32
    /// resolution hashes differently.
    /// </summary>
    public static string RevisionOf(RewImpulseResponseData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var text = new StringBuilder(data.Samples.Length * 2 + 128);
        text.Append(Invariant(data.SampleRateHz)).Append('\n');
        text.Append(Invariant(data.StartTimeSeconds)).Append('\n');
        text.Append(Invariant(data.PeakIndex)).Append('\n');
        text.Append(data.LowFrequencyHz is { } low ? Invariant(low) : "-").Append('\n');
        text.Append(data.HighFrequencyHz is { } high ? Invariant(high) : "-").Append('\n');
        text.Append(Float32Base64.Encode(data.Samples));
        return Hash(text.ToString(), 24);
    }

    private static string Hash(string text, int length)
    {
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(digest)[..length].ToLowerInvariant();
    }

    private static string Invariant(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
