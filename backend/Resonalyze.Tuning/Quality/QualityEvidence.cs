using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Quality;

/// <summary>The band a driver is read in, which the signal-to-noise ratio, the coherence and the drift of a capture are
/// measured inside (Req. 10.4, 10.6, 10.8). The edges are the arrival-read bands of the method: 30–100 Hz for the
/// subwoofer, 200–800 Hz for the midbass, 1–4 kHz for the midrange and the tweeter.</summary>
/// <param name="LowHz">Lower edge, in Hz; positive.</param>
/// <param name="HighHz">Upper edge, in Hz; above <paramref name="LowHz"/>.</param>
public sealed record DriverBand(double LowHz, double HighHz)
{
    /// <summary>Geometric centre of the band.</summary>
    public double CenterHz => Math.Sqrt(LowHz * HighHz);

    /// <summary>Width of the band in octaves.</summary>
    public double Octaves => Math.Log2(HighHz / LowHz);

    /// <summary>The subwoofer's band.</summary>
    public static DriverBand Subwoofer { get; } = new(30.0, 100.0);

    /// <summary>The midbass's band.</summary>
    public static DriverBand Midbass { get; } = new(200.0, 800.0);

    /// <summary>The midrange's and the tweeter's band.</summary>
    public static DriverBand Upper { get; } = new(1_000.0, 4_000.0);

    /// <summary>The band of <paramref name="role"/>; the midbass's band when the role is unknown, so the gate always
    /// reads something.</summary>
    public static DriverBand ForRole(ChannelRole role) => role switch
    {
        ChannelRole.Subwoofer => Subwoofer,
        ChannelRole.Tweeter or ChannelRole.Midrange => Upper,
        _ => Midbass
    };

    /// <summary>The band of a role as the API names it (the <see cref="ChannelRole"/> name, case-insensitively); the
    /// midbass's band when it names none.</summary>
    public static DriverBand ForRole(string? role) =>
        Enum.TryParse(role, ignoreCase: true, out ChannelRole parsed) && Enum.IsDefined(parsed)
            ? ForRole(parsed)
            : Midbass;
}

/// <summary>
/// What the quality gate reads from one capture (Req. 10.1): the impulse, its coherence when it has one, the levels the
/// audio backend reported and the flags it set. Every measurement is nullable because a REW import carries none of them
/// (Req. 9.8): a check whose measurement is missing is "não avaliada" rather than failed.
/// </summary>
/// <param name="ImpulseResponse">The transfer impulse, t = 0 at the loopback; never empty.</param>
/// <param name="SampleRateHz">The rate of the impulse.</param>
/// <param name="Coherence">γ² per FFT bin — the half spectrum 0…Nyquist or the whole symmetric transform — or null when
/// the capture has none (Req. 10.7).</param>
/// <param name="MicPeakDbfs">Peak of the microphone channel; null when unknown, as for a REW import.</param>
/// <param name="LoopbackPeakDbfs">Peak of the loopback channel; null when unknown or when there is no loopback.</param>
/// <param name="HasLoopbackReference">t = 0 is the loopback reference.</param>
/// <param name="Clipping">The audio backend reported clipping; null when it reported nothing.</param>
/// <param name="LowFrequencyHz">Lower edge of the measured band, in Hz.</param>
/// <param name="HighFrequencyHz">Upper edge of the measured band, in Hz.</param>
public sealed record CaptureEvidence(
    IReadOnlyList<double> ImpulseResponse,
    int SampleRateHz,
    double[]? Coherence,
    double? MicPeakDbfs,
    double? LoopbackPeakDbfs,
    bool HasLoopbackReference,
    bool? Clipping,
    double LowFrequencyHz,
    double HighFrequencyHz);

/// <summary>What the gate needs besides one capture: the band the driver is read in, the earlier repetition the drift is
/// measured against and whether the round declared the channel's filters (Req. 10.8, 11.5).</summary>
/// <param name="Band">The driver's band; the measured band's own centre when null.</param>
/// <param name="PreviousRepetition">The impulse of an earlier repetition of the same channel, point and round; null when
/// there is none, leaving the drift not evaluated.</param>
/// <param name="FiltersDeclared">Whether the round's configuration version declares this channel's active filters;
/// null when the project does not say, leaving the check not evaluated (Req. 11.4, 11.5).</param>
/// <param name="Thresholds">The signal-to-noise and coherence limits the capture is held against; the acoustic ones of
/// Req. 10.4–10.6 when null, and the electrical ones for an electrical capture (Req. 12.1).</param>
public sealed record GateContext(
    DriverBand? Band = null,
    IReadOnlyList<double>? PreviousRepetition = null,
    bool? FiltersDeclared = null,
    GateThresholds? Thresholds = null)
{
    /// <summary>Nothing but the band of <paramref name="role"/>: no repetition and no declared filters.</summary>
    public static GateContext ForRole(string? role) => new(Band: DriverBand.ForRole(role));

    /// <summary>Nothing but the band of <paramref name="role"/>.</summary>
    public static GateContext ForRole(ChannelRole role) => new(Band: DriverBand.ForRole(role));
}
