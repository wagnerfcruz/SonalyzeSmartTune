using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Wizard;

/// <summary>How one front role's pair sits on the device, as the refiner delivers it (Req. 15.6, 16.4).</summary>
/// <param name="Role">The role the settings belong to.</param>
/// <param name="ChannelId">The channel's id, so the sheet can address it.</param>
/// <param name="Side">Which side of the car, left or right.</param>
/// <param name="DelayMs">The output delay, in ms, on the device's grid.</param>
/// <param name="DelayTicks">The same delay in ticks.</param>
public sealed record FrontWayDelay(ChannelRole Role, string ChannelId, ChannelSide Side, double DelayMs, int DelayTicks);

/// <summary>The front refiner's answer: one delay per front channel, plus what had to be traded to keep the pair symmetric.</summary>
/// <param name="Ways">Every front channel's delay, ordered by channel id.</param>
/// <param name="LeftMinusRightTicks">Each role's delay_L − delay_R, in ticks; NaN roles are absent.</param>
/// <param name="Warnings">What the user should know, in Portuguese: a pair the ceiling could not keep inside the
/// window (Req. 15.6).</param>
public sealed record FrontRefinement(
    IReadOnlyList<FrontWayDelay> Ways,
    IReadOnlyDictionary<ChannelRole, int> LeftMinusRightTicks,
    IReadOnlyList<Junctions.WizardMessage> Warnings)
{
    /// <summary>The delay of the channel with <paramref name="channelId"/>, or null when the refinement has none.</summary>
    public FrontWayDelay? WayOf(string channelId) =>
        Ways.FirstOrDefault(way => string.Equals(way.ChannelId, channelId, StringComparison.Ordinal));
}

/// <summary>One front channel as the refiner reads it: its role, side, id, its plant per microphone point, and the delay it
/// starts from.</summary>
/// <param name="ChannelId">The channel's id.</param>
/// <param name="Role">Its role.</param>
/// <param name="Side">Its side.</param>
/// <param name="PlantsByPoint">Its plant per canonical microphone point, already de-chained.</param>
/// <param name="SeedDelayTicks">The delay the studio's alignment found, in ticks.</param>
public sealed record FrontWay(
    string ChannelId,
    ChannelRole Role,
    ChannelSide Side,
    IReadOnlyDictionary<string, PointSpectrum> PlantsByPoint,
    int SeedDelayTicks);

/// <summary>The knobs of the refiner, all of them the design's numbers (Req. 16.4).</summary>
/// <param name="MidReachMs">How far the mid's delay may move from the seed: ±0.5 ms.</param>
/// <param name="TweeterReachMs">How far the tweeter's delay may move: ±1.0 ms.</param>
/// <param name="LeftRightWindowMs">The left/right window the pair is forced inside: ±0.10 ms.</param>
public sealed record FrontRefineOptions(
    double MidReachMs = 0.5,
    double TweeterReachMs = 1.0,
    double LeftRightWindowMs = 0.10);

/// <summary>
/// The front refiner (Req. 16.4, design C4): it starts from the studio's own alignment at p5 and then, per side, moves the
/// mid's delay relative to the midbass within ±0.5 ms by the Margin of the Largura_30, and the tweeter's relative to the
/// mid within ±1.0 ms by the coherent power sum. Every delay stays on the device's grid, and each pair's left/right
/// difference is forced inside ±0.10 ms of the raw arrival difference (Req. 15.6). The refinement only ever reports front
/// channels; nothing here can move the subwoofer or a rear fill.
/// </summary>
public static class FrontJunctionRefiner
{
    /// <summary>The code of a pair the ceiling or the grid kept out of the left/right window (Req. 15.6).</summary>
    public const string OffsetsUnavailableCode = "FRONT_OFFSET_UNAVAILABLE";

    /// <summary>
    /// Refines the front pair's delays. The seed is applied as it is; only the mid and the tweeter move, and only by the
    /// margin the junction's own ruler prefers.
    /// </summary>
    /// <param name="ways">The front channels to refine: midbass, midrange and tweeter, each side.</param>
    /// <param name="profile">The device profile every delay lands on.</param>
    /// <param name="options">The design's knobs; null reads the defaults.</param>
    /// <param name="targetOffsets">Each role's required delay_L − delay_R in ticks, from the planner's arrivals
    /// (Req. 15.6); null leaves each pair where the seeds and the refinement put it.</param>
    public static FrontRefinement Refine(
        IReadOnlyList<FrontWay> ways, DeviceProfile profile,
        IReadOnlyDictionary<ChannelRole, int>? targetOffsets = null,
        FrontRefineOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(ways);
        ArgumentNullException.ThrowIfNull(profile);

        options ??= new FrontRefineOptions();
        DeviceGrid grid = profile.Grid;
        var ordered = new List<FrontWay>(ways);
        ordered.Sort((left, right) => string.CompareOrdinal(left.ChannelId, right.ChannelId));

        // The seed delays, as delivered. The midbass pair does not move: the studio already centred the front on it.
        var delays = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (FrontWay way in ordered)
        {
            delays[way.ChannelId] = Math.Clamp(way.SeedDelayTicks, 0, grid.MaxDelayTicks);
        }

        // The mid follows the midbass, the tweeter follows the mid: each move is judged against the way BELOW it, over
        // every microphone point of the pair, by that junction's own ruler.
        foreach ((ChannelRole lower, ChannelRole upper, double reachMs) in Steps(options))
        {
            foreach (ChannelSide side in new[] { ChannelSide.Left, ChannelSide.Right })
            {
                FrontWay? upperWay = ordered.FirstOrDefault(way => way.Role == upper && way.Side == side);
                FrontWay? lowerWay = ordered.FirstOrDefault(way => way.Role == lower && way.Side == side);
                if (upperWay is null || lowerWay is null)
                {
                    continue;
                }

                int best = BestDelay(upperWay, lowerWay, delays[lowerWay.ChannelId], delays[upperWay.ChannelId],
                    reachMs, grid);
                delays[upperWay.ChannelId] = best;
            }
        }

        // Force each pair's left/right difference inside the window around the raw arrival difference (Req. 15.6). The
        // offset is taken out of the RIGHT way's delay, so the pair keeps its average and the stage stays centred.
        var warnings = new List<Junctions.WizardMessage>();
        var offsets = new Dictionary<ChannelRole, int>();
        foreach (ChannelRole role in new[] { ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter })
        {
            FrontWay? left = ordered.FirstOrDefault(way => way.Role == role && way.Side == ChannelSide.Left);
            FrontWay? right = ordered.FirstOrDefault(way => way.Role == role && way.Side == ChannelSide.Right);
            if (left is null || right is null)
            {
                continue;
            }

            int offset = delays[left.ChannelId] - delays[right.ChannelId];

            // Force the pair inside the window the planner's arrivals dictate (Req. 15.6). The adjustment comes out of the
            // right way's delay, so the pair's average — where the stage sits — does not move.
            int windowTicks = Math.Max(1, (int)Math.Ceiling(options.LeftRightWindowMs / grid.DelayStepMs));
            int target = targetOffsets is not null && targetOffsets.TryGetValue(role, out int wanted)
                ? wanted
                : Math.Clamp(offset, -windowTicks, windowTicks);
            if (Math.Abs(offset - target) > windowTicks)
            {
                int adjusted = Math.Clamp(
                    delays[left.ChannelId] - target, 0, grid.MaxDelayTicks);
                delays[right.ChannelId] = adjusted;
                offset = delays[left.ChannelId] - delays[right.ChannelId];
            }

            offsets[role] = offset;
            if (Math.Abs(offset - target) <= windowTicks)
            {
                continue;
            }

            warnings.Add(new Junctions.WizardMessage(
                OffsetsUnavailableCode,
                Junctions.WizardMessageSeverity.Warning,
                $"O par de {RoleName(role)} ficou com {PtBr.Number(grid.DelayMs(Math.Abs(offset)), 2)} ms de diferença " +
                $"entre esquerdo e direito, acima da janela de {PtBr.Number(options.LeftRightWindowMs, 2)} ms: ajuste os " +
                "delays do par na mão."));
        }

        var result = new List<FrontWayDelay>(ordered.Count);
        foreach (FrontWay way in ordered)
        {
            int ticks = delays[way.ChannelId];
            result.Add(new FrontWayDelay(way.Role, way.ChannelId, way.Side, grid.DelayMs(ticks), ticks));
        }

        return new FrontRefinement(
            Array.AsReadOnly(result.ToArray()),
            new Dictionary<ChannelRole, int>(offsets),
            Array.AsReadOnly(warnings.ToArray()));
    }

    // The best delay for the upper way against the lower one, within the reach: the one that maximizes the junction's own
    // ruler — the Margin of the Largura_30 below 1 kHz, the coarser summed response above — over every point of the pair.
    private static int BestDelay(
        FrontWay upperWay, FrontWay lowerWay, int lowerTicks, int seedTicks, double reachMs, DeviceGrid grid)
    {
        int reachTicks = Math.Max(1, (int)Math.Round(reachMs / grid.DelayStepMs, MidpointRounding.AwayFromZero));
        int lowTicks = Math.Max(0, seedTicks - reachTicks);
        int highTicks = Math.Min(grid.MaxDelayTicks, seedTicks + reachTicks);

        bool powerSum = upperWay.Role == ChannelRole.Tweeter;
        double bestScore = double.NegativeInfinity;
        int bestTicks = seedTicks;

        // The seed first, so a tie keeps the studio's own answer and the refinement never moves for nothing.
        var candidates = new List<int> { seedTicks };
        for (int ticks = lowTicks; ticks <= highTicks; ticks++)
        {
            if (ticks != seedTicks)
            {
                candidates.Add(ticks);
            }
        }

        foreach (int ticks in candidates)
        {
            double score = Score(upperWay, lowerWay, lowerTicks, ticks, grid, powerSum);
            if (score > bestScore + 1e-12)
            {
                bestScore = score;
                bestTicks = ticks;
            }
        }

        return bestTicks;
    }

    // The junction's own reading of one delay: the worst-case width of the phase band below 1 kHz, the worst-coherent
    // group's summed response above it. The lower way's plant is already at its own delay; the upper's is shifted by the
    // difference between the two delays, which is what the device will dial.
    private static double Score(
        FrontWay upperWay, FrontWay lowerWay, int lowerTicks, int upperTicks, DeviceGrid grid, bool powerSum)
    {
        double shiftMs = grid.DelayMs(upperTicks) - grid.DelayMs(lowerTicks);
        double worst = double.PositiveInfinity;
        bool any = false;

        foreach ((string pointId, PointSpectrum upperPlant) in upperWay.PlantsByPoint)
        {
            if (!lowerWay.PlantsByPoint.TryGetValue(pointId, out PointSpectrum? lowerPlant))
            {
                continue;
            }

            if (powerSum)
            {
                double value = PowerSumOf(lowerPlant, upperPlant, shiftMs);
                if (double.IsFinite(value))
                {
                    any = true;
                    worst = Math.Min(worst, value);
                }
            }
            else
            {
                int crossing = JunctionMetrics.CrossingIndex(
                    lowerPlant.MagnitudeDb(), upperPlant.MagnitudeDb(), 0, Math.Min(lowerPlant.Count, upperPlant.Count) - 1)
                    ?? -1;
                if (crossing < 0)
                {
                    continue;
                }

                Complex[] shifted = Shifted(upperPlant, shiftMs);
                double width = JunctionMetrics.Width30Oct(
                    ValuesOf(lowerPlant), shifted, crossing);
                if (double.IsFinite(width))
                {
                    any = true;
                    worst = Math.Min(worst, width);
                }
            }
        }

        return any ? worst : double.NegativeInfinity;
    }

    // The coherent power sum of one point above 1 kHz, read as the junction's own metric does: one group, the point's
    // own two ways, on the point's grid.
    private static double PowerSumOf(PointSpectrum lower, PointSpectrum upper, double shiftMs)
    {
        var group = new PowerSumGroup(
            "ponto",
            new[] { NullableValuesOf(lower) },
            new[] { NullableValuesOf(upper) });
        double crossing = CrossingOf(lower, upper);
        return JunctionMetrics.PowerSumDb(group, lower.FrequenciesHz, shiftMs, crossing);
    }

    // The acoustic crossing read from the two ways' magnitudes on the point's own grid: the first downward zero of
    // (lower − upper) in dB. NaN when they do not cross, which makes the point unusable rather than scored as zero.
    private static double CrossingOf(PointSpectrum lower, PointSpectrum upper)
    {
        int count = Math.Min(lower.Count, upper.Count);
        int? index = JunctionMetrics.CrossingIndex(lower.MagnitudeDb(), upper.MagnitudeDb(), 0, count - 1);
        return index is { } at && at >= 0 && at < lower.Count ? lower.FrequenciesHz[at] : double.NaN;
    }

    private static Complex[] Shifted(PointSpectrum spectrum, double delayMs)
    {
        var values = new Complex[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i] is { } value
                ? value * Complex.FromPolarCoordinates(1.0, -Math.Tau * spectrum.FrequenciesHz[i] * delayMs / 1000.0)
                : Complex.Zero;
        }

        return values;
    }

    // The spectrum as a concrete array, a bin that carries nothing written as zero: the null-aware metrics read a zero
    // magnitude as "no phase here", which is exactly the walk-stopping behaviour the width needs.
    private static Complex[] ValuesOf(PointSpectrum spectrum)
    {
        var values = new Complex[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i] ?? Complex.Zero;
        }

        return values;
    }

    // The spectrum as the power sum reads it: a bin with no sample stays null, so it never counts as a cancellation.
    private static Complex?[] NullableValuesOf(PointSpectrum spectrum)
    {
        var values = new Complex?[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i];
        }

        return values;
    }

    private static IEnumerable<(ChannelRole Lower, ChannelRole Upper, double ReachMs)> Steps(FrontRefineOptions options)
    {
        yield return (ChannelRole.Midbass, ChannelRole.Midrange, options.MidReachMs);
        yield return (ChannelRole.Midrange, ChannelRole.Tweeter, options.TweeterReachMs);
    }

    private static string RoleName(ChannelRole role) => role switch
    {
        ChannelRole.Midbass => "midbass",
        ChannelRole.Midrange => "midrange",
        ChannelRole.Tweeter => "tweeter",
        ChannelRole.Subwoofer => "subwoofer",
        _ => "traseiro"
    };
}
