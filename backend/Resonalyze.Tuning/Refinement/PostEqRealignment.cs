using System.Globalization;
using System.Numerics;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Refinement;

/// <summary>What the check after the final EQ decided for one junction, or for the whole candidate (N05).</summary>
public enum PostEqStatus
{
    /// <summary>The new filters do not move the junction.</summary>
    NotNeeded = 0,

    /// <summary>The junction was re-read under the new filters and the previous delay stays.</summary>
    Kept = 1,

    /// <summary>The junction was re-read and its delay moved.</summary>
    Moved = 2,

    /// <summary>The filters move the junction, but the round cannot prove an alignment for it.</summary>
    Pending = 3
}

/// <summary>One junction the new filters move, read before and after its delay decision on the SAME new chain (N05).</summary>
/// <param name="Junction">The junction class's name.</param>
/// <param name="LowerChannelId">The lower way's channel, on the side the filters move the most.</param>
/// <param name="UpperChannelId">The upper way's channel, on that side.</param>
/// <param name="WorstMoveDb">The largest magnitude move inside the crossing window, in dB.</param>
/// <param name="WorstPhaseDeg">The largest move of the phase BETWEEN the two ways inside the window, in degrees.</param>
/// <param name="Status">What was decided.</param>
/// <param name="ShiftMs">The delay added to the upper way and every way above it, in ms; negative is earlier.</param>
/// <param name="CrossingHz">The acoustic crossing under the new filters; null when it could not be read.</param>
/// <param name="LossBeforeDb">The median sum loss with the previous delay under the new filters, in dB.</param>
/// <param name="LossAfterDb">The median sum loss with the published delay, in dB.</param>
/// <param name="MarginBeforeOct">The Margin with the previous delay under the new filters, in octaves.</param>
/// <param name="MarginAfterOct">The Margin with the published delay, in octaves.</param>
/// <param name="Reason">Why the delay stayed or the check is pending, in Portuguese; null when nothing needs saying.</param>
public sealed record PostEqJunction(
    string Junction,
    string LowerChannelId,
    string UpperChannelId,
    double WorstMoveDb,
    double WorstPhaseDeg,
    PostEqStatus Status,
    double ShiftMs = 0.0,
    double? CrossingHz = null,
    double? LossBeforeDb = null,
    double? LossAfterDb = null,
    double? MarginBeforeOct = null,
    double? MarginAfterOct = null,
    string? Reason = null);

/// <summary>The check after the final EQ, as the candidate and the session carry it (N05).</summary>
/// <param name="Status">Pending when any junction is pending, else moved, kept or not needed.</param>
/// <param name="Junctions">The junctions the filters move, from the bass up.</param>
/// <param name="Warnings">What the user should know, in Portuguese.</param>
public sealed record PostEqReport(
    PostEqStatus Status,
    IReadOnlyList<PostEqJunction> Junctions,
    IReadOnlyList<string> Warnings);

/// <summary>
/// The alignment check after a candidate's filters are final (N05). A PEQ band or a moved crossover turns the phase of its
/// way, so a delay found before it no longer describes the junction. Every junction the change moves is read again on the
/// final, quantized chains, and only the delay may move: polarity, gain, filters, rotation and all-pass stay as dialled.
/// </summary>
/// <remarks>
/// One pass from the bass up, and the EQ is not fitted again: the work is bounded and the result deterministic. A shift
/// goes to the upper way AND every way above it, on both sides, so it changes that junction's relative delay and no other.
/// </remarks>
public static class PostEqRealignment
{
    /// <summary>The delay steps the search reads across one period of the crossing: about 1.4° each.</summary>
    private const int StepsPerPeriod = 256;

    private sealed record Junction(
        JunctionClass Class, ChannelRole Lower, ChannelRole Upper, IReadOnlyList<JunctionWays> Sides);

    /// <summary>The junctions the change from <paramref name="before"/> to <paramref name="after"/> moves, without
    /// deciding anything: what a manual edit reports as needing a new check.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<ProductEqJunctionImpact> Impacts(
        DeviceProfile profile, CarSetup car,
        IReadOnlyList<ChannelConfig> before, IReadOnlyList<ChannelConfig> after)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(car);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        return JunctionsOf(car)
            .Select(junction => ImpactOf(junction, profile, car, before, after))
            .OfType<ProductEqJunctionImpact>()
            .ToArray();
    }

    /// <summary>Checks every junction the final filters move and returns the channels to publish with the report.</summary>
    /// <param name="aligned">The configuration whose delays were chosen, before the new filters.</param>
    /// <param name="final">The same configuration with the final, quantized filters.</param>
    /// <param name="car">The car.</param>
    /// <param name="profile">The profile whose grid and limits the delays obey.</param>
    /// <param name="ways">The round's plants, read only when a junction is moved.</param>
    /// <param name="accepts">Whether the caller can publish a set of channels; null accepts every dialable one.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    public static (IReadOnlyList<ChannelConfig> Channels, PostEqReport Report) Apply(
        IReadOnlyList<ChannelConfig> aligned,
        IReadOnlyList<ChannelConfig> final,
        CarSetup car,
        DeviceProfile profile,
        Func<IReadOnlyList<WizardWay>> ways,
        Func<IReadOnlyList<ChannelConfig>, bool>? accepts = null)
    {
        ArgumentNullException.ThrowIfNull(ways);

        IReadOnlyList<ProductEqJunctionImpact> impacts = Impacts(profile, car, aligned, final);
        if (impacts.Count == 0)
        {
            return (final, new PostEqReport(PostEqStatus.NotNeeded, [], []));
        }

        IReadOnlyList<Junction> junctions = JunctionsOf(car);
        IReadOnlyList<WizardWay> plants = ways();
        IReadOnlyList<ChannelConfig> channels = final;
        var rows = new List<PostEqJunction>(impacts.Count);
        var warnings = new List<string>();
        var decidedImpacts = new List<ProductEqJunctionImpact>();
        var decisions = new List<ProductEqJunctionRealignment>();
        foreach (ProductEqJunctionImpact impact in impacts)
        {
            Junction junction = junctions.Single(entry => ReferenceEquals(entry.Class, impact.Junction));
            var row = new PostEqJunction(
                impact.Junction.Name, impact.LowerChannelId, impact.UpperChannelId,
                impact.WorstMoveDb, impact.WorstPhaseDeg, PostEqStatus.Pending);

            string? problem = Request(junction, channels, car, profile, plants, out SubSolveRequest? request);
            ProductEqJunctionRealignment? decision = problem is null
                ? Search(request!, junction, channels, car, profile, out problem)
                : null;
            if (decision is null)
            {
                rows.Add(row with { Reason = problem });
                warnings.Add($"Junção {impact.Junction.Name}: realinhamento pendente. {problem}");
                continue;
            }

            JunctionAlignment before = decision.PreviousUnderNewEq;
            JunctionAlignment after = before;
            PostEqStatus status = PostEqStatus.Kept;
            string? reason = decision.Reason;
            if (!decision.KeptPrevious)
            {
                IReadOnlyList<ChannelConfig> moved =
                    Shifted(channels, car, junction.Upper, decision.Proposed.FrontShiftTicks, profile.Grid)!;
                if (accepts is null || accepts(moved))
                {
                    channels = moved;
                    after = decision.Proposed;
                    status = PostEqStatus.Moved;
                }
                else
                {
                    status = PostEqStatus.Pending;
                    reason = "Há um delay melhor, mas aplicá-lo passaria do limite de mudanças deste candidato.";
                    warnings.Add($"Junção {impact.Junction.Name}: realinhamento pendente. {reason}");
                }
            }

            if (status != PostEqStatus.Pending)
            {
                decidedImpacts.Add(impact);
                decisions.Add(decision);
            }

            rows.Add(row with
            {
                Status = status,
                ShiftMs = profile.Grid.DelayMs(after.FrontShiftTicks),
                CrossingHz = Finite(before.CrossingHz),
                LossBeforeDb = Finite(before.MedianLossDb),
                LossAfterDb = Finite(after.MedianLossDb),
                MarginBeforeOct = Finite(before.MarginOct),
                MarginAfterOct = Finite(after.MarginOct),
                Reason = reason
            });
        }

        // A way between two decided junctions is reported as shared; the block shift already keeps one from paying for the
        // other.
        string? shared = decidedImpacts
            .SelectMany(impact => new[] { impact.LowerChannelId, impact.UpperChannelId })
            .GroupBy(id => id, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1)?.Key;
        warnings.AddRange(ProductEqRealignment.Combine(decidedImpacts, decisions, shared).Warnings);

        PostEqStatus overall = rows.Max(row => row.Status);
        return (channels, new PostEqReport(
            overall, Array.AsReadOnly(rows.ToArray()), Array.AsReadOnly(warnings.ToArray())));
    }

    // The previous delay against every delay less than half a period away. Half a period and beyond is another cycle of the
    // same phase: a jump the filters cannot justify.
    private static ProductEqJunctionRealignment? Search(
        SubSolveRequest request, Junction junction, IReadOnlyList<ChannelConfig> channels, CarSetup car,
        DeviceProfile profile, out string? problem)
    {
        problem = null;
        JunctionScore previousScore = SubIntegrationSolver.ScoreDelays(request, [0], 1)[0];
        if (!double.IsFinite(previousScore.CrossingHz) || previousScore.CrossingHz <= 0.0)
        {
            problem = "As duas vias não se cruzam na janela da junção com os filtros novos.";
            return null;
        }

        double halfTicks = 500.0 / previousScore.CrossingHz / profile.Grid.DelayStepMs;
        int stride = Math.Max(1, (int)Math.Ceiling(2.0 * halfTicks / StepsPerPeriod));
        var shifts = new List<int>();
        for (int k = -(int)(halfTicks / stride); k * stride < halfTicks; k++)
        {
            int shift = k * stride;
            if (Math.Abs(shift) < halfTicks && StaysInCycle(shift) && Shifted(channels, car, junction.Upper, shift, profile.Grid) is not null)
            {
                shifts.Add(shift);
            }
        }

        IReadOnlyList<JunctionScore> scores = SubIntegrationSolver.ScoreDelays(request, shifts, stride);
        var ranked = new List<RankedCandidate>(shifts.Count);
        for (int i = 0; i < shifts.Count; i++)
        {
            JunctionScore score = scores[i];
            ranked.Add(new RankedCandidate(
                shifts[i].ToString("D7", CultureInfo.InvariantCulture), shifts[i], Invert: false,
                score.MarginOct, score.WorstWidthOct, score.MedianWidthOct, score.MedianLossDb, score.MedianDipDb,
                score.MeetsDipLimit, score.PowerSumDb));
        }

        int best = CandidateRanking.Rank(ranked)[0].Candidate.DelayTicks;
        JunctionAlignment previous = JunctionAlignment.Of(0, previousScore);
        return ProductEqRealignment.Choose(
            junction.Class, previous, previous,
            JunctionAlignment.Of(best, SubIntegrationSolver.ScoreDelays(request, [best], 1)[0]));

        // A preset that is already near half a period off reads a neighbouring cycle as the shorter way out. The arrivals
        // tell which way is home: no shift may carry the ways further apart in time than half a period.
        bool StaysInCycle(int shift)
        {
            double shiftMs = shift * profile.Grid.DelayStepMs;
            double halfMs = halfTicks * profile.Grid.DelayStepMs;
            foreach (JunctionSide side in new[] { request.Left, request.Right })
            {
                foreach (JunctionPoint point in side.Points)
                {
                    double apart = point.Midbass.TimeOfFlightMs + side.SideDelayMs - point.Sub.TimeOfFlightMs;
                    double moved = Math.Abs(apart + shiftMs);
                    if (moved > halfMs && moved > Math.Abs(apart))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    // The junction's request on the plants, each way through its WHOLE final chain except the delay. The solver's own
    // filters, level, polarity and rotation stay neutral, so nothing the DSP dials is applied twice.
    private static string? Request(
        Junction junction, IReadOnlyList<ChannelConfig> channels, CarSetup car, DeviceProfile profile,
        IReadOnlyList<WizardWay> plants, out SubSolveRequest? request)
    {
        request = null;
        if (car.Channels.Count(channel => channel.Role == ChannelRole.Subwoofer) > 1 &&
            junction.Lower == ChannelRole.Subwoofer)
        {
            return "Há mais de um subwoofer, e a junção do grave só é avaliada com um.";
        }

        var sides = new List<JunctionSide>(2);
        foreach (JunctionWays pair in junction.Sides)
        {
            ChannelConfig? lower = ConfigOf(channels, pair.LowerChannelId);
            ChannelConfig? upper = ConfigOf(channels, pair.UpperChannelId);
            WizardWay? lowerWay = plants.FirstOrDefault(way => way.ChannelId == pair.LowerChannelId);
            WizardWay? upperWay = plants.FirstOrDefault(way => way.ChannelId == pair.UpperChannelId);
            if (lower is null || upper is null || lowerWay is null || upperWay is null)
            {
                return $"Falta a configuração ou a medição de '{pair.LowerChannelId}' ou '{pair.UpperChannelId}'.";
            }

            ChannelChain lowerChain = SumPredictor.ChainOf(lower, profile, junction.Lower) with { DelayMs = 0.0 };
            ChannelChain upperChain = SumPredictor.ChainOf(upper, profile, junction.Upper) with { DelayMs = 0.0 };
            if (ChainSimulator.VerifiedLawFor(profile) is null &&
                (ChainSimulator.DialsRotation(lowerChain) || ChainSimulator.DialsRotation(upperChain)))
            {
                return "O perfil não tem uma lei de rotação verificada para prever a rotação gravada.";
            }

            JunctionPoint[] points = lowerWay.Measurements.Keys
                .Where(upperWay.Measurements.ContainsKey)
                .Order(StringComparer.Ordinal)
                .Select(point => new JunctionPoint(
                    point,
                    PlantOf(lowerWay, point, junction.Class, lowerChain, profile),
                    PlantOf(upperWay, point, junction.Class, upperChain, profile)))
                .ToArray();
            if (points.Length == 0)
            {
                return $"'{pair.LowerChannelId}' e '{pair.UpperChannelId}' não têm uma captura com fase válida no mesmo ponto.";
            }

            sides.Add(new JunctionSide(points, SideDelayMs: upper.DelayMs - lower.DelayMs));
        }

        request = new SubSolveRequest(
            sides[0], sides.Count > 1 ? sides[1] : JunctionSide.Empty,
            new SubFilters(null, null, null, null), profile, new FrontBlock(0.0), junction.Class);
        return null;
    }

    private static WayPlant PlantOf(
        WizardWay way, string point, JunctionClass junction, ChannelChain chain, DeviceProfile profile) =>
        new(point, way.ArrivalAt(point),
            WizardChains.Simulate(way.Measurements[point].Spectra[junction], chain, profile));

    // The upper way and everything above it, both sides, by the same whole ticks. A delay that would go below zero moves
    // every channel by the same offset instead, which changes no relative delay. Null when the device cannot dial it.
    private static IReadOnlyList<ChannelConfig>? Shifted(
        IReadOnlyList<ChannelConfig> channels, CarSetup car, ChannelRole upper, int shiftTicks, DeviceGrid grid)
    {
        if (shiftTicks == 0)
        {
            return channels;
        }

        var ticks = new int[channels.Count];
        for (int i = 0; i < ticks.Length; i++)
        {
            ChannelRole? role = RoleOf(car, channels[i].ChannelId);
            bool moves = role is ChannelRole.Midbass or ChannelRole.Midrange or ChannelRole.Tweeter && role <= upper;
            ticks[i] = grid.ToDelayTicks(channels[i].DelayMs) + (moves ? shiftTicks : 0);
        }

        int offset = Math.Max(0, -ticks.Min());
        var result = new ChannelConfig[ticks.Length];
        for (int i = 0; i < ticks.Length; i++)
        {
            if (!grid.CheckDelayTicks(ticks[i] + offset, channels[i].ChannelId).IsAccepted)
            {
                return null;
            }

            result[i] = channels[i] with { DelayMs = grid.DelayMs(ticks[i] + offset) };
        }

        return Array.AsReadOnly(result);
    }

    private static ProductEqJunctionImpact? ImpactOf(
        Junction junction, DeviceProfile profile, CarSetup car,
        IReadOnlyList<ChannelConfig> before, IReadOnlyList<ChannelConfig> after)
    {
        ProductEqJunctionImpact? worst = null;
        foreach (JunctionWays pair in junction.Sides)
        {
            ProductEqJunctionImpact? side = ProductEqRealignment.Impact(
                pair,
                ChangeOf(pair.LowerChannelId, junction.Lower, profile, before, after),
                ChangeOf(pair.UpperChannelId, junction.Upper, profile, before, after));
            if (side is not null && (worst is null || side.WorstPhaseDeg > worst.WorstPhaseDeg))
            {
                worst = side;
            }
        }

        return worst;
    }

    // How one way's chain changed, as a complex ratio: the new filters over the old ones, delay excluded.
    private static Func<double, Complex> ChangeOf(
        string channelId, ChannelRole role, DeviceProfile profile,
        IReadOnlyList<ChannelConfig> before, IReadOnlyList<ChannelConfig> after)
    {
        if (ConfigOf(before, channelId) is not { } old || ConfigOf(after, channelId) is not { } updated)
        {
            return _ => Complex.One;
        }

        Func<double, Complex> from = ResponseOf(old, role, profile);
        Func<double, Complex> to = ResponseOf(updated, role, profile);
        return hz => to(hz) / from(hz);
    }

    private static Func<double, Complex> ResponseOf(ChannelConfig config, ChannelRole role, DeviceProfile profile)
    {
        ChannelChain chain = SumPredictor.ChainOf(config, profile, role) with { DelayMs = 0.0 };
        IPhaseRotationLaw? law = ChainSimulator.VerifiedLawFor(profile);

        // Without a verified law the angle is unknown. The same dial on both sides of the ratio cancels, and the decision
        // itself refuses the junction.
        return ChainSimulator.Response(
            law is null ? chain with { RotationDegrees = null } : chain,
            profile.Grid.ProcessorSampleRateHz, law, ChainSimulator.BesselCornerScaleOf(profile));
    }

    private static IReadOnlyList<Junction> JunctionsOf(CarSetup car)
    {
        bool hasMidrange = car.Channels.Any(channel => channel.Role == ChannelRole.Midrange);
        var result = new List<Junction>(3);
        Add(JunctionClass.Bass, ChannelRole.Subwoofer, ChannelRole.Midbass);
        if (hasMidrange)
        {
            Add(JunctionClass.MidbassMid, ChannelRole.Midbass, ChannelRole.Midrange);
            Add(JunctionClass.MidTweeter, ChannelRole.Midrange, ChannelRole.Tweeter);
        }
        else
        {
            Add(JunctionClass.MidTweeter, ChannelRole.Midbass, ChannelRole.Tweeter);
        }

        return result;

        void Add(JunctionClass junction, ChannelRole lower, ChannelRole upper)
        {
            var sides = new List<JunctionWays>(2);
            foreach (ChannelSide side in new[] { ChannelSide.Left, ChannelSide.Right })
            {
                // One subwoofer serves both sides whichever side it was declared on.
                ChannelSetup? low = car.Channels.FirstOrDefault(channel =>
                    channel.Role == lower && (lower == ChannelRole.Subwoofer || channel.Side == side));
                ChannelSetup? high = car.Channels.FirstOrDefault(channel =>
                    channel.Role == upper && channel.Side == side);
                if (low is not null && high is not null)
                {
                    sides.Add(new JunctionWays(junction, low.ChannelId, high.ChannelId));
                }
            }

            if (sides.Count > 0)
            {
                result.Add(new Junction(junction, lower, upper, sides));
            }
        }
    }

    private static ChannelConfig? ConfigOf(IReadOnlyList<ChannelConfig> channels, string channelId) =>
        channels.FirstOrDefault(config => string.Equals(config.ChannelId, channelId, StringComparison.Ordinal));

    private static ChannelRole? RoleOf(CarSetup car, string channelId) =>
        car.Channels.FirstOrDefault(channel =>
            string.Equals(channel.ChannelId, channelId, StringComparison.Ordinal))?.Role;

    private static double? Finite(double value) => double.IsFinite(value) ? value : null;
}
