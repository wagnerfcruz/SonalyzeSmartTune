using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tuning.Envelope;

/// <summary>
/// The mechanical protection of a way (T20): the lowest high-pass a driver may take, from its free-air resonance and the
/// slope of the filter. A driver driven below its resonance with a shallow filter is driven past its excursion limit, so
/// the floor rises as the slope falls — 2×Fs at 24 dB/oct and steeper, 3×Fs at 12 dB/oct and 4×Fs at 6 dB/oct.
/// </summary>
public static class DriverProtection
{
    /// <summary>The multiple of Fs a 24 dB/oct (or steeper) high-pass needs.</summary>
    public const double SteepMultiple = 2.0;

    /// <summary>The multiple of Fs a 12 dB/oct high-pass needs.</summary>
    public const double MediumMultiple = 3.0;

    /// <summary>The multiple of Fs a 6 dB/oct high-pass needs.</summary>
    public const double ShallowMultiple = 4.0;

    /// <summary>
    /// The lowest high-pass corner <paramref name="fsHz"/> allows at <paramref name="slopeDbPerOctave"/>, in Hz: 2×Fs at
    /// 24 dB/oct and steeper, 3×Fs at 12 dB/oct, 4×Fs at 6 dB/oct. A slope between two of them takes the shallower
    /// multiple, because the filter is closer to the shallower one. Null when Fs is unknown or not positive — a driver
    /// whose resonance nobody stated has no floor to enforce.
    /// </summary>
    public static double? MinSafeHighPassHz(double? fsHz, int slopeDbPerOctave)
    {
        if (fsHz is not { } fs || !(fs > 0.0) || !double.IsFinite(fs))
        {
            return null;
        }

        return fs * MultipleFor(slopeDbPerOctave);
    }

    /// <summary>The multiple of Fs a high-pass of <paramref name="slopeDbPerOctave"/> needs.</summary>
    public static double MultipleFor(int slopeDbPerOctave) => slopeDbPerOctave switch
    {
        >= 24 => SteepMultiple,
        >= 12 => MediumMultiple,
        _ => ShallowMultiple
    };

    /// <summary>
    /// True when <paramref name="highPass"/> sits at or above the floor <paramref name="fsHz"/> allows. A driver whose Fs
    /// is unknown, or a high-pass with no corner, is not refused: the floor only applies where it is known.
    /// </summary>
    public static bool IsSafeHighPass(FilterSetting? highPass, double? fsHz)
    {
        if (highPass is null || MinSafeHighPassHz(fsHz, highPass.SlopeDbPerOctave) is not { } floor)
        {
            return true;
        }

        return highPass.FrequencyHz >= floor - 1e-9;
    }

    /// <summary>
    /// The floor of every way the map states an Fs for, by channel id, at the steepest slope the device offers — the
    /// floor a candidate must respect whatever slope it dials. A channel whose Fs is unknown is left out.
    /// </summary>
    public static IReadOnlyDictionary<string, double> FloorsOf(GainStageMap map, int steepestSlopeDbPerOctave)
    {
        ArgumentNullException.ThrowIfNull(map);

        var floors = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (DriverStage driver in map.Drivers)
        {
            if (MinSafeHighPassHz(driver.FsHz, steepestSlopeDbPerOctave) is { } floor)
            {
                floors[driver.ChannelId] = floor;
            }
        }

        return floors;
    }
}

/// <summary>
/// The subsonic high-pass of a vented subwoofer (T20): a box tuned to a duct frequency unloads the driver below it, so a
/// high-pass near or below the tuning keeps the cone from bottoming out. The filter is optional — a sealed box needs
/// none — and when it is stated it enters the bass junction's simulation, because its phase rotation moves the crossing.
/// </summary>
/// <param name="Filter">The high-pass dialled on the subwoofer; null when the box needs none.</param>
/// <param name="BoxKind">The box the subwoofer sits in.</param>
/// <param name="TuningHz">The duct's tuning frequency, in Hz; null for a sealed box or when unknown.</param>
public sealed record SubsonicProtection(FilterSetting? Filter, SubBoxKind BoxKind, double? TuningHz = null)
{
    /// <summary>No subsonic filter: a sealed box, or a vented one whose protection nobody stated.</summary>
    public static SubsonicProtection None { get; } = new(null, SubBoxKind.Sealed);

    /// <summary>True when a filter is dialled.</summary>
    public bool IsActive => Filter is not null;

    /// <summary>
    /// True when the filter sits at or below the duct's tuning, which is where it protects the driver: above the tuning
    /// it would cut the band the box is tuned to reinforce. A sealed box, or one whose tuning is unknown, is not
    /// refused — there is no duct to unload.
    /// </summary>
    public bool IsAtOrBelowTuning =>
        Filter is not { } filter ||
        BoxKind != SubBoxKind.Vented ||
        TuningHz is not { } tuning ||
        filter.FrequencyHz <= tuning + 1e-9;
}

/// <summary>The box a subwoofer sits in.</summary>
public enum SubBoxKind
{
    /// <summary>A sealed box: the air spring holds the cone at every frequency.</summary>
    Sealed = 0,

    /// <summary>A vented (ported) box: below the duct's tuning the driver unloads.</summary>
    Vented = 1
}
