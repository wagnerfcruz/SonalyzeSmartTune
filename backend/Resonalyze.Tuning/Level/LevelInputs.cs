using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Level;

/// <summary>A complex spectrum on uniform linear bins: bin k is at k·<see cref="BinWidthHz"/>. A null bin has no trustworthy
/// value (masked by the de-embedding floor, or not measured); it is never read as silence.</summary>
public sealed record LevelSpectrum(double BinWidthHz, IReadOnlyList<Complex?> Bins);

/// <summary>One channel at one mic point: the capture through the candidate chain with the gain stage at 0 dB, keeping the
/// polarity and the delay, on the point's common absolute time base.</summary>
public sealed record LevelPointResponse(string PointId, LevelSpectrum Spectrum);

/// <summary>One channel as the level planner reads it.</summary>
/// <param name="ChannelId">The channel.</param>
/// <param name="Role">What it plays.</param>
/// <param name="Side">Where it plays from.</param>
/// <param name="HighPass">The candidate's high-pass; it bounds the level band.</param>
/// <param name="LowPass">The candidate's low-pass; it bounds the level band.</param>
/// <param name="CurrentGainDb">The gain the solution had before the level plan, for the junction recheck's "before".</param>
/// <param name="Points">One response per mic point.</param>
public sealed record LevelChannelInput(
    string ChannelId,
    ChannelRole Role,
    ChannelSide Side,
    FilterSetting? HighPass,
    FilterSetting? LowPass,
    double CurrentGainDb,
    IReadOnlyList<LevelPointResponse> Points);

/// <summary>The level planner's options (design C5).</summary>
/// <param name="SubAdjustDb">The user's subwoofer level over the target, limited to ±6 dB (Req. 18.6).</param>
/// <param name="GuardOctaves">The guard inside each electrical corner of the level band.</param>
/// <param name="MinWeightCoverage">The share of a band's 1/f weight that must carry data for the band to count.</param>
/// <param name="DeadBelowLoudestDb">A channel this far or farther below the loudest is left out of the anchor.</param>
/// <param name="PeakBiasInfoDb">An energy level this far above the median level is reported as peak-dominated.</param>
/// <param name="SystemLevelingLowHz">The low edge of the band the system residual is levelled on.</param>
/// <param name="SystemLevelingHighHz">The high edge of the band the system residual is levelled on.</param>
public sealed record LevelPlanOptions(
    double SubAdjustDb = 0.0,
    double GuardOctaves = LevelBands.GuardOctaves,
    double MinWeightCoverage = 0.5,
    double DeadBelowLoudestDb = GainBalanceEngine.MaxLevelBelowLoudestDb,
    double PeakBiasInfoDb = 1.5,
    double SystemLevelingLowHz = 300.0,
    double SystemLevelingHighHz = 3_000.0)
{
    internal void Validate()
    {
        if (!double.IsFinite(SubAdjustDb))
        {
            throw new ArgumentOutOfRangeException(nameof(SubAdjustDb), SubAdjustDb, "The subwoofer adjustment must be finite.");
        }

        if (!double.IsFinite(GuardOctaves) || GuardOctaves < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(GuardOctaves), GuardOctaves, "The guard must be zero or more octaves.");
        }

        if (!(MinWeightCoverage > 0.0 && MinWeightCoverage <= 1.0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(MinWeightCoverage), MinWeightCoverage, "The coverage must be a share in (0, 1].");
        }

        if (!double.IsFinite(DeadBelowLoudestDb) || DeadBelowLoudestDb <= 0.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(DeadBelowLoudestDb), DeadBelowLoudestDb, "The dead-channel threshold must be positive.");
        }

        if (!double.IsFinite(PeakBiasInfoDb) || PeakBiasInfoDb < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(PeakBiasInfoDb), PeakBiasInfoDb, "The peak-bias threshold must be zero or more.");
        }

        if (!(SystemLevelingLowHz > 0.0 && SystemLevelingHighHz > SystemLevelingLowHz && double.IsFinite(SystemLevelingHighHz)))
        {
            throw new ArgumentOutOfRangeException(nameof(SystemLevelingLowHz), "The system levelling band must be a positive band.");
        }
    }
}

/// <summary>What the level planner is asked (design C5).</summary>
public sealed record LevelPlanRequest(
    IReadOnlyList<LevelChannelInput> Channels,
    TargetCurve Target,
    DeviceProfile Profile,
    LevelPlanOptions Options);

/// <summary>A channel's level reading.</summary>
/// <param name="ChannelId">The channel.</param>
/// <param name="Band">The band the level was read on; null when nothing of the passband is left.</param>
/// <param name="EnergyLevelDb">The median over points of the 1/f-weighted energy mean of response ÷ target; null without data.</param>
/// <param name="MedianLevelDb">The median over points of the 1/f-weighted median of response ÷ target in dB.</param>
/// <param name="PointsUsed">How many points had enough data in the band.</param>
/// <param name="ExclusionCode">Why the channel has no level (<see cref="LevelCodes.NoData"/>, <see cref="LevelCodes.NoSignal"/>).</param>
/// <param name="BandFallback">The guarded band was too narrow and the corners were used (<see cref="LevelCodes.BandNarrow"/>).</param>
public sealed record ChannelLevelReading(
    string ChannelId,
    LevelBand? Band,
    double? EnergyLevelDb,
    double? MedianLevelDb,
    int PointsUsed,
    string? ExclusionCode,
    bool BandFallback = false);

/// <summary>The energy of one spectrum over one band, relative to the target.</summary>
internal readonly record struct BandEnergy(double? EnergyDb, double? MedianDb, bool Silent);

/// <summary>
/// The energy reading every level decision shares: the 1/f-weighted power mean of |H|² ÷ target over a band, the formula of
/// <see cref="GainBalanceEngine.WeightedBandLevelDb"/> (every octave weighs the same, a narrow dip barely moves it), with the
/// bins that carry no value left out instead of read as silence. A band needs at least the given share of its 1/f weight
/// with data; a band whose data is all zero is silent.
/// </summary>
internal static class LevelEnergy
{
    public static BandEnergy Read(
        LevelSpectrum spectrum, TargetCurve target, double lowHz, double highHz, double minWeightCoverage, double gainDb = 0.0)
    {
        double width = spectrum.BinWidthHz;
        int first = Math.Max(1, (int)Math.Ceiling(lowHz / width));
        int last = Math.Min(spectrum.Bins.Count - 1, (int)Math.Floor(highHz / width));
        double gain = Math.Pow(10.0, gainDb / 10.0);
        double total = 0.0;
        double covered = 0.0;
        double weighted = 0.0;
        var decibels = new List<(double Db, double Weight)>();
        for (int bin = first; bin <= last; bin++)
        {
            double hz = bin * width;
            double weight = 1.0 / hz;
            total += weight;
            if (spectrum.Bins[bin] is not { } value || !double.IsFinite(value.Real) || !double.IsFinite(value.Imaginary) ||
                target.LevelAt(hz) is not { } targetDb)
            {
                continue;
            }

            double power = ((value.Real * value.Real) + (value.Imaginary * value.Imaginary)) * gain *
                           Math.Pow(10.0, -targetDb / 10.0);
            if (!double.IsFinite(power))
            {
                continue;
            }

            covered += weight;
            weighted += weight * power;
            if (power > 0.0)
            {
                decibels.Add((10.0 * Math.Log10(power), weight));
            }
        }

        if (!(total > 0.0) || covered < minWeightCoverage * total)
        {
            return new BandEnergy(null, null, false);
        }

        if (!(weighted > 0.0))
        {
            return new BandEnergy(null, null, true);
        }

        return new BandEnergy(10.0 * Math.Log10(weighted / covered), WeightedMedian(decibels), false);
    }

    private static double? WeightedMedian(List<(double Db, double Weight)> values)
    {
        if (values.Count == 0)
        {
            return null;
        }

        values.Sort((a, b) => a.Db.CompareTo(b.Db));
        double half = values.Sum(v => v.Weight) / 2.0;
        double cumulative = 0.0;
        foreach ((double db, double weight) in values)
        {
            cumulative += weight;
            if (cumulative >= half)
            {
                return db;
            }
        }

        return values[^1].Db;
    }
}
