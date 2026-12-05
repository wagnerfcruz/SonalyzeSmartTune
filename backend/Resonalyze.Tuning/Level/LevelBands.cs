using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Level;

/// <summary>A frequency band, in Hz, with <see cref="LowHz"/> below <see cref="HighHz"/>.</summary>
public readonly record struct LevelBand(double LowHz, double HighHz);

/// <summary>The band a channel's level is read on, and whether the guarded passband was too narrow and the corners were
/// used instead (LEVEL_BAND_NARROW).</summary>
public readonly record struct LevelBandChoice(LevelBand? Band, bool Fallback);

/// <summary>
/// The "banda de passagem filtrada" of a channel (design C5): the passband half an octave inside each electrical corner,
/// [HP·√2, LP/√2], within the Grade_Log and the target's coverage; for the subwoofer also within 30–80 Hz. A guarded band
/// narrower than a third of an octave falls back to the corners themselves, [HP, LP], and the subwoofer keeps 30–80 Hz
/// there too, so the fallback never reaches into the sub-bass below 30 Hz nor past the low-pass.
/// </summary>
public static class LevelBands
{
    /// <summary>The guard inside each corner, in octaves: an LR24 is still 1.9 dB down half an octave from its corner.</summary>
    public const double GuardOctaves = 0.5;

    /// <summary>A guarded band narrower than this falls back to the corners.</summary>
    public const double MinWidthOctaves = 1.0 / 3.0;

    /// <summary>Where the subwoofer's level is read (design C5).</summary>
    public static LevelBand SubWindow { get; } = new(30.0, 80.0);

    /// <summary>The level band of a channel of <paramref name="role"/> with these filters, inside the coverage of
    /// <paramref name="target"/>; a null band when nothing of it is left.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The guard is negative or not finite.</exception>
    public static LevelBandChoice For(
        ChannelRole role,
        FilterSetting? highPass,
        FilterSetting? lowPass,
        TargetCurve target,
        double guardOctaves = GuardOctaves)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!double.IsFinite(guardOctaves) || guardOctaves < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(guardOctaves), guardOctaves, "The guard must be zero or more octaves.");
        }

        double low = Math.Max(LogGrid.StartHz, target.CoverageLowHz);
        double high = Math.Min(LogGrid.StopHz, target.CoverageHighHz);
        double guard = Math.Pow(2.0, guardOctaves);
        bool sub = role == ChannelRole.Subwoofer;

        LevelBand? guarded = Intersect(low, high, highPass?.FrequencyHz * guard, lowPass?.FrequencyHz / guard, sub);
        if (guarded is { } band && Math.Log2(band.HighHz / band.LowHz) >= MinWidthOctaves - 1e-12)
        {
            return new LevelBandChoice(band, false);
        }

        return new LevelBandChoice(Intersect(low, high, highPass?.FrequencyHz, lowPass?.FrequencyHz, sub), true);
    }

    private static LevelBand? Intersect(double low, double high, double? highPassHz, double? lowPassHz, bool sub)
    {
        double lo = Math.Max(low, highPassHz ?? low);
        double hi = Math.Min(high, lowPassHz ?? high);
        if (sub)
        {
            lo = Math.Max(lo, SubWindow.LowHz);
            hi = Math.Min(hi, SubWindow.HighHz);
        }

        return hi > lo ? new LevelBand(lo, hi) : null;
    }
}
