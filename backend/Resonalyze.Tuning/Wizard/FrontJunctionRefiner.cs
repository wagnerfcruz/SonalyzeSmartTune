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
    IReadOnlyList<WizardMessage> Warnings)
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
    int SeedDelayTicks, IReadOnlyDictionary<string, PointSpectrum>? TweeterJunctionPlants = null);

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
        FrontRefineOptions? options = null, IReadOnlyDictionary<ChannelRole, double>? measuredOffsetsMs = null)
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
            var verdict = grid.CheckDelayTicks(way.SeedDelayTicks);
            if (!verdict.IsAccepted)
                return new FrontRefinement([], new Dictionary<ChannelRole, int>(),
                    [new("P5_ALIGNMENT_INFEASIBLE", WizardMessageSeverity.Warning, verdict.Message!)]);
            delays[way.ChannelId] = way.SeedDelayTicks;
        }

        // The mid follows the midbass, the tweeter follows the mid: each move is judged against the way BELOW it, over
        // every microphone point of the pair, by that junction's own ruler.
        var warnings = new List<WizardMessage>();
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

                int? best = BestDelay(upperWay, lowerWay, delays[lowerWay.ChannelId], delays[upperWay.ChannelId],
                    reachMs, grid);
                if (best is { } tick) delays[upperWay.ChannelId] = tick;
                else warnings.Add(new("JUNCTION_UNREADABLE", WizardMessageSeverity.Warning,
                    $"Sem cruzamento utilizável para refinar '{upperWay.ChannelId}'.",
                    upper == ChannelRole.Tweeter ? CrossoverPlanner.MidrangeTweeter : CrossoverPlanner.MidbassMidrange));
            }
        }

        // Project the pair onto the feasible signed offset, allowing either output to move.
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

            if (targetOffsets is null || !targetOffsets.TryGetValue(role, out int target))
            {
                offsets[role] = offset;
                continue;
            }

            double targetMs = measuredOffsetsMs?.GetValueOrDefault(role, grid.DelayMs(target)) ?? grid.DelayMs(target);
            if (Math.Abs(grid.DelayMs(offset) - targetMs) > options.LeftRightWindowMs + 1e-9)
            {
                int feasible = Math.Clamp(target, -grid.MaxDelayTicks, grid.MaxDelayTicks);
                int leftTick = Math.Clamp(delays[left.ChannelId], Math.Max(0, feasible),
                    Math.Min(grid.MaxDelayTicks, grid.MaxDelayTicks + feasible));
                delays[left.ChannelId] = leftTick;
                delays[right.ChannelId] = leftTick - feasible;
                offset = feasible;
            }
            offsets[role] = offset;
            if (Math.Abs(grid.DelayMs(offset) - targetMs) <= options.LeftRightWindowMs + 1e-9) continue;

            warnings.Add(new WizardMessage(
                OffsetsUnavailableCode,
                WizardMessageSeverity.Warning,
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
    private static int? BestDelay(FrontWay upper, FrontWay lower, int lowerTicks, int seedTicks,
        double reachMs, DeviceGrid grid)
    {
        var junction = upper.Role == ChannelRole.Tweeter ? JunctionClass.MidTweeter : JunctionClass.MidbassMid;
        var lowerPlants = junction.PowerSum ? lower.TweeterJunctionPlants ?? lower.PlantsByPoint : lower.PlantsByPoint;
        var readings = new List<RefinementPoint>();
        foreach (var (id, high) in upper.PlantsByPoint)
        {
            if (lowerPlants.TryGetValue(id, out var low) && RefinementPoint.Read(id, low, high, junction) is { } point)
                readings.Add(point);
        }
        if (readings.Count == 0) return null;
        var powerAt = junction.PowerSum ? RefinementPoint.GroupPower(readings) : null;
        int reach = (int)Math.Floor(reachMs / grid.DelayStepMs + 1e-9);
        int radius = CrossoverPlanner.ReachTicks(junction.ReachMs, grid.DelayStepMs);

        // ABOVE 1 kHz the junction's ruler is periodic: the coherent power sum repeats every period of the crossing, so a
        // window wider than half a period holds more than one lobe with the SAME kind of optimum. Searching the whole
        // ±reach for the global maximum then lets the answer jump a whole cycle when the geometry nudges the seed — the
        // cycle-slip that turns 1 cm of microphone jitter into a 0.31 ms move at a 3.2 kHz crossing (Req. 16.4, 25.1).
        // The studio's alignment already resolves that ambiguity: the seed names WHICH lobe the pair belongs to, so the
        // search is confined to the seed's own lobe, ±half a period at the crossing. The reach still bounds the move; it is
        // the period, not the reach, that must not be crossed.
        //
        // On a COARSE grid half a period can be FEWER THAN ONE TICK: a 4 kHz crossing is a 0.125 ms half period, which a
        // 0.20 ms step cannot express (500/4000/0.2 = 0.625 → 0 ticks). Dropping the confinement there would reopen the
        // whole ±reach and let the search jump a cycle, which is exactly the failure the confinement exists to prevent. So
        // the half period is applied on the CONTINUOUS axis, in ms, and the candidate ticks are filtered by it — never by a
        // tick count that rounding can zero out. The seed's own tick always qualifies, so the search never becomes empty.
        bool confined = false;
        double halfPeriodMs = double.PositiveInfinity;
        if (junction.PowerSum)
        {
            double crossingHz = readings.Select(point => point.CrossingHz).Order().ElementAt(readings.Count / 2);
            if (crossingHz > 0.0)
            {
                halfPeriodMs = 500.0 / crossingHz;
                reach = Math.Min(reach, (int)Math.Floor(halfPeriodMs / grid.DelayStepMs + 1e-9));
                confined = true;
            }
        }
        var scores = new Dictionary<int, double>();
        double ScoreAt(int tick)
        {
            if (scores.TryGetValue(tick, out double score)) return score;
            double shift = grid.DelayMs(tick - lowerTicks);
            score = powerAt is not null
                ? powerAt(shift)
                : readings.Min(p => p.Width(shift));
            scores.Add(tick, score);
            return score;
        }

        int? best = null;
        double bestScore = double.NegativeInfinity;
        for (int tick = Math.Max(0, seedTicks - reach); tick <= Math.Min(grid.MaxDelayTicks, seedTicks + reach); tick++)
        {
            // The seed's lobe, judged in ms so a coarse grid cannot silently switch the confinement off. The seed itself is
            // always admissible: its distance from the seed is zero.
            if (confined && tick != seedTicks &&
                Math.Abs(grid.DelayMs(tick) - grid.DelayMs(seedTicks)) > halfPeriodMs + 1e-12)
            {
                continue;
            }
            double score = double.PositiveInfinity;
            for (int n = Math.Max(0, tick - radius); n <= Math.Min(grid.MaxDelayTicks, tick + radius); n++)
                score = Math.Min(score, ScoreAt(n));
            if (double.IsFinite(score) && (score > bestScore + 1e-12 ||
                (Math.Abs(score - bestScore) <= 1e-12 && Math.Abs(tick - seedTicks) < Math.Abs(best!.Value - seedTicks))))
            {
                bestScore = score;
                best = tick;
            }
        }
        return best;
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
