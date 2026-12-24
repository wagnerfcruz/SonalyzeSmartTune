using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Envelope;

/// <summary>
/// Resolved mechanical resonance frequency for a channel across both <see cref="CarSetup"/> and
/// <see cref="GainStageMap"/>. When both sources state valid positive finite values and disagree,
/// the conservative (higher) Fs wins and <see cref="Warning"/> describes the divergence.
/// </summary>
public sealed record ResolvedDriverFs(
    double? EffectiveFsHz,
    double? CarFsHz,
    double? EnvelopeFsHz,
    bool SourcesDisagree,
    string? Warning);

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
    /// Resolves the effective mechanical resonance frequency for <paramref name="channelId"/> considering both
    /// <paramref name="car"/> and <paramref name="envelopeMap"/>. Non-finite or non-positive values are ignored.
    /// When both sources are valid and differ, the higher (conservative) Fs is applied and a warning is reported.
    /// Never invents an Fs when both sources are unknown.
    /// </summary>
    public static ResolvedDriverFs ResolveFs(string channelId, CarSetup? car, GainStageMap? envelopeMap)
    {
        ChannelSetup? carChannel = car?.Channels.FirstOrDefault(
            ch => string.Equals(ch.ChannelId, channelId, StringComparison.Ordinal));
        return ResolveFs(carChannel, envelopeMap, channelId);
    }

    /// <summary>
    /// Resolves the effective mechanical resonance frequency for <paramref name="carChannel"/> and
    /// <paramref name="envelopeMap"/>.
    /// </summary>
    public static ResolvedDriverFs ResolveFs(
        ChannelSetup? carChannel,
        GainStageMap? envelopeMap,
        string? channelId = null)
    {
        string? id = carChannel?.ChannelId ?? channelId;
        double? carFs = ValidFs(carChannel?.FsHz);
        double? envFs = id is null || envelopeMap is null
            ? null
            : ValidFs(envelopeMap.Drivers
                .FirstOrDefault(d => string.Equals(d.ChannelId, id, StringComparison.Ordinal))
                ?.FsHz);

        if (carFs is { } c && envFs is { } e)
        {
            double effective = Math.Max(c, e);
            bool disagree = Math.Abs(c - e) > 1e-6;
            string? warning = disagree
                ? $"Divergência de Fs no canal '{id}': carro informa {PtBr.Number(c, 1)} Hz e envelope informa " +
                  $"{PtBr.Number(e, 1)} Hz; aplicado o valor conservador de {PtBr.Number(effective, 1)} Hz."
                : null;
            return new ResolvedDriverFs(effective, c, e, disagree, warning);
        }

        return new ResolvedDriverFs(carFs ?? envFs, carFs, envFs, SourcesDisagree: false, Warning: null);
    }

    /// <summary>
    /// Effective Fs per non-subwoofer channel across <paramref name="car"/> and <paramref name="envelopeMap"/>.
    /// Subwoofers follow <see cref="SubsonicProtection"/> rather than tweeter/midbass Fs multiples.
    /// </summary>
    public static IReadOnlyDictionary<string, double> ResolveFsByChannel(CarSetup? car, GainStageMap? envelopeMap)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (car is not null)
        {
            foreach (ChannelSetup ch in car.Channels)
            {
                if (ch.Role != ChannelRole.Subwoofer)
                {
                    ids.Add(ch.ChannelId);
                }
            }
        }

        if (envelopeMap is not null)
        {
            foreach (DriverStage driver in envelopeMap.Drivers)
            {
                ChannelRole? role = car?.Channels
                    .FirstOrDefault(ch => string.Equals(ch.ChannelId, driver.ChannelId, StringComparison.Ordinal))
                    ?.Role;
                if (role != ChannelRole.Subwoofer)
                {
                    ids.Add(driver.ChannelId);
                }
            }
        }

        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string id in ids)
        {
            if (ResolveFs(id, car, envelopeMap).EffectiveFsHz is { } fs)
            {
                result[id] = fs;
            }
        }

        return result;
    }

    /// <summary>
    /// The lowest high-pass corner <paramref name="fsHz"/> allows at <paramref name="slopeDbPerOctave"/>, in Hz: 2×Fs at
    /// 24 dB/oct and steeper, 3×Fs at 12 dB/oct, 4×Fs at 6 dB/oct. A slope between two of them takes the shallower
    /// multiple, because the filter is closer to the shallower one. Null when Fs is unknown or not positive — a driver
    /// whose resonance nobody stated has no floor to enforce.
    /// </summary>
    public static double? MinSafeHighPassHz(double? fsHz, int slopeDbPerOctave)
    {
        if (ValidFs(fsHz) is not { } fs)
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
    public static bool IsSafeHighPass(FilterSetting? highPass, double? fsHz) =>
        IsSafeHighPass(highPass, fsHz, role: null);

    /// <summary>
    /// True when <paramref name="highPass"/> satisfies the mechanical protection policy for <paramref name="role"/>.
    /// Subwoofers follow <see cref="SubsonicProtection"/> rather than tweeter/midbass Fs multiples.
    /// </summary>
    public static bool IsSafeHighPass(FilterSetting? highPass, double? fsHz, ChannelRole? role)
    {
        if (role == ChannelRole.Subwoofer)
        {
            return true;
        }

        if (highPass is null || MinSafeHighPassHz(fsHz, highPass.SlopeDbPerOctave) is not { } floor)
        {
            return true;
        }

        return double.IsFinite(highPass.FrequencyHz) && highPass.FrequencyHz >= floor - 1e-9;
    }

    /// <summary>
    /// Validates <paramref name="highPass"/> against <paramref name="grid"/> and revalidates the post-quantization
    /// corner against <paramref name="fsHz"/> so quantization can never round a high-pass below the protection floor.
    /// </summary>
    public static bool IsSafeQuantizedHighPass(
        FilterSetting? highPass, DeviceGrid grid, double? fsHz, ChannelRole? role = null)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (highPass is null)
        {
            return true;
        }

        GridResult<FilterSetting> checkedFilter = grid.CheckFilter(highPass);
        return checkedFilter.IsAccepted && IsSafeHighPass(checkedFilter.Value, fsHz, role);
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

    private static double? ValidFs(double? fsHz) =>
        fsHz is { } fs && fs > 0.0 && double.IsFinite(fs) ? fs : null;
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
