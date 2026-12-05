using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Level;

/// <summary>One channel's level relative to the target curve, in dB: the median over the mic points of the 1/f-weighted
/// energy mean of response ÷ target in the channel's level band.</summary>
public readonly record struct ChannelLevel(string ChannelId, ChannelRole Role, ChannelSide Side, double LevelOverTargetDb);

/// <summary>The gain the planner gives one channel.</summary>
/// <param name="ChannelId">The channel.</param>
/// <param name="DesiredGainDb">The cut that puts the channel on the anchored target, before the range and the step.</param>
/// <param name="GainDb">The dialable gain: on the profile's step, inside its range, never above 0 dB.</param>
/// <param name="PostGainOffsetDb">Where the channel lands, after the gain, relative to the anchored target (its own target
/// for the subwoofer, which includes the user's adjustment).</param>
/// <param name="Clamped">The cut needed was beyond the profile's range: the gain is the range's floor.</param>
/// <param name="Excluded">The channel was left out of the levelling (no signal against the others) and kept at 0 dB.</param>
public readonly record struct GainDecision(
    string ChannelId, double DesiredGainDb, double GainDb, double? PostGainOffsetDb, bool Clamped, bool Excluded);

/// <summary>The per-channel gains (Req. 18.4–18.6, 18.11).</summary>
/// <param name="Decisions">One decision per channel, ordered by channel id.</param>
/// <param name="ReferenceLevelDb">R, the level the target is anchored at: the lowest level over the target among the live
/// channels, after the subwoofer's adjustment. The channel that sets it stays at 0 dB.</param>
/// <param name="SubAdjustAppliedDb">The user's subwoofer adjustment after the ±6 dB limit.</param>
/// <param name="SubLevelOverTargetDb">Where the subwoofer lands over the anchored target; null without a live subwoofer.</param>
/// <param name="Messages">What the user must know, in Portuguese.</param>
public sealed record GainPlan(
    IReadOnlyList<GainDecision> Decisions,
    double ReferenceLevelDb,
    double SubAdjustAppliedDb,
    double? SubLevelOverTargetDb,
    IReadOnlyList<WizardMessage> Messages);

/// <summary>
/// The level planner (Planejador_de_Nivel, Req. 18.4–18.9, design C5): cut-only gains that put every channel on the target
/// curve anchored at the system's own level, the left and right of each pair balanced at the listening seat, the subwoofer
/// on the target plus the user's adjustment, and nothing ever clamped in silence.
/// </summary>
public static class LevelPlanner
{
    /// <summary>The user's subwoofer adjustment is limited to ±6 dB over the target (Req. 18.6).</summary>
    public const double MaxSubAdjustDb = 6.0;

    private static readonly ChannelRole[] PairedRoles = [ChannelRole.Tweeter, ChannelRole.Midrange, ChannelRole.Midbass];

    /// <summary>
    /// Cut-only gains for <paramref name="levels"/>. The target is anchored at R, the lowest (level − adjustment) among the
    /// live channels; every live channel is cut to land on it, the subwoofer <paramref name="subAdjustDb"/> above it. A pair
    /// is quantized together — the quieter side first, then the difference — so its two sides end within half a gain step of
    /// each other. When the range's floor takes part of the difference while the louder side's own cut is still dialable,
    /// the quieter side is raised by what the floor took: the pair stays balanced, each side within a step of its target.
    /// A channel more than <paramref name="deadBelowLoudestDb"/> below the loudest is left out at 0 dB: it would drag every
    /// other channel to the range's floor. A cut beyond the range stays at the floor and is reported.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">No level, a duplicate or empty id, a level that is not finite, a rear channel, or a
    /// gain range without 0 dB.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The adjustment or the dead-channel threshold is not usable.</exception>
    public static GainPlan PlanGains(
        IReadOnlyList<ChannelLevel> levels,
        double subAdjustDb,
        DeviceGrid grid,
        double deadBelowLoudestDb = GainBalanceEngine.MaxLevelBelowLoudestDb)
    {
        ArgumentNullException.ThrowIfNull(levels);
        ArgumentNullException.ThrowIfNull(grid);
        if (!double.IsFinite(subAdjustDb))
        {
            throw new ArgumentOutOfRangeException(nameof(subAdjustDb), subAdjustDb, "The subwoofer adjustment must be finite.");
        }

        if (!double.IsFinite(deadBelowLoudestDb) || deadBelowLoudestDb <= 0.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(deadBelowLoudestDb), deadBelowLoudestDb, "The dead-channel threshold must be a positive number of decibels.");
        }

        if (grid.QuantizeGainDb(0.0) != 0.0)
        {
            throw new ArgumentException("The profile's gain range must hold 0 dB.", nameof(grid));
        }

        ChannelLevel[] ordered = Validate(levels);
        var messages = new List<WizardMessage>();

        double applied = Math.Clamp(subAdjustDb, -MaxSubAdjustDb, MaxSubAdjustDb);
        if (applied != subAdjustDb)
        {
            messages.Add(new WizardMessage(
                LevelCodes.SubAdjustClamped,
                WizardMessageSeverity.Warning,
                $"O ajuste do sub de {SignedDb(subAdjustDb)} dB passa do limite de ±6 dB; foi usado {SignedDb(applied)} dB."));
        }

        double loudest = ordered.Max(level => level.LevelOverTargetDb);
        var dead = new HashSet<string>(StringComparer.Ordinal);
        foreach (ChannelLevel level in ordered)
        {
            if (level.LevelOverTargetDb < loudest - deadBelowLoudestDb)
            {
                dead.Add(level.ChannelId);
                messages.Add(new WizardMessage(
                    LevelCodes.ChannelDead,
                    WizardMessageSeverity.Warning,
                    $"O canal {level.ChannelId} está {Db(loudest - level.LevelOverTargetDb)} dB abaixo do canal mais alto em relação ao alvo; " +
                    "confira a ligação e a captura. Ele ficou fora do nivelamento, em 0 dB."));
            }
        }

        double Offset(ChannelLevel level) => level.Role == ChannelRole.Subwoofer ? applied : 0.0;
        double reference = ordered.Where(level => !dead.Contains(level.ChannelId))
            .Min(level => level.LevelOverTargetDb - Offset(level));

        // −((L − off) − R): exactly 0 for the channel that sets R, never above 0 for any other.
        var desired = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (ChannelLevel level in ordered)
        {
            desired[level.ChannelId] = dead.Contains(level.ChannelId)
                ? 0.0
                : -((level.LevelOverTargetDb - Offset(level)) - reference);
        }

        double floor = Quantize(grid, grid.Gain.MinDb);
        double halfStep = grid.Gain.StepDb / 2.0;
        var gains = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (ChannelRole role in PairedRoles)
        {
            ChannelLevel[] live = ordered.Where(level => level.Role == role && !dead.Contains(level.ChannelId)).ToArray();
            ChannelLevel[] lefts = live.Where(level => level.Side == ChannelSide.Left).ToArray();
            ChannelLevel[] rights = live.Where(level => level.Side == ChannelSide.Right).ToArray();
            if (lefts.Length == 1 && rights.Length == 1)
            {
                bool leftIsQuieter = desired[lefts[0].ChannelId] >= desired[rights[0].ChannelId];
                ChannelLevel quiet = leftIsQuieter ? lefts[0] : rights[0];
                ChannelLevel loud = leftIsQuieter ? rights[0] : lefts[0];
                double quietGain = Quantize(grid, desired[quiet.ChannelId]);
                double difference = Quantize(grid, desired[loud.ChannelId] - desired[quiet.ChannelId]);
                double loudGain = Quantize(grid, quietGain + difference);
                if (loudGain - quietGain > difference + 1e-9 && desired[loud.ChannelId] >= floor - halfStep - 1e-9)
                {
                    // The floor took part of the difference, yet the louder side's own cut is dialable: no needed cut
                    // passes the range, so the pair must stay balanced. The quieter side gives back what the floor took.
                    quietGain = Quantize(grid, loudGain - difference);
                }

                gains[quiet.ChannelId] = quietGain;
                gains[loud.ChannelId] = loudGain;
            }
            else if (lefts.Length > 1 || rights.Length > 1)
            {
                messages.Add(new WizardMessage(
                    LevelCodes.Unpaired,
                    WizardMessageSeverity.Info,
                    $"Os canais de {RoleName(role)} não formam um único par esquerdo/direito; cada um foi nivelado sozinho."));
            }
        }

        foreach (ChannelLevel level in ordered)
        {
            if (!gains.ContainsKey(level.ChannelId))
            {
                gains[level.ChannelId] = dead.Contains(level.ChannelId) ? 0.0 : Quantize(grid, desired[level.ChannelId]);
            }
        }

        var decisions = new GainDecision[ordered.Length];
        var subLandings = new List<double>();
        for (int i = 0; i < ordered.Length; i++)
        {
            ChannelLevel level = ordered[i];
            bool excluded = dead.Contains(level.ChannelId);
            double want = desired[level.ChannelId];
            double gain = gains[level.ChannelId];
            bool clamped = !excluded && want < floor - halfStep - 1e-9;
            if (clamped)
            {
                messages.Add(new WizardMessage(
                    LevelCodes.CutBeyondRange,
                    WizardMessageSeverity.Warning,
                    $"O canal {level.ChannelId} precisa de {Db(want)} dB, mas o perfil só corta até {Db(floor)} dB; " +
                    $"ele fica {Db(floor - want)} dB acima do alvo."));
            }

            double offset = level.LevelOverTargetDb + gain - (reference + Offset(level));
            decisions[i] = new GainDecision(level.ChannelId, want, gain, offset, clamped, excluded);
            if (level.Role == ChannelRole.Subwoofer && !excluded)
            {
                subLandings.Add(level.LevelOverTargetDb + gain - reference);
            }
        }

        return new GainPlan(
            Array.AsReadOnly(decisions),
            reference,
            applied,
            subLandings.Count == 0 ? null : Median(subLandings),
            Array.AsReadOnly(messages.ToArray()));
    }

    /// <summary>
    /// The level of <paramref name="channel"/> over <paramref name="target"/> (design C5): per point, the 1/f-weighted energy
    /// mean of response ÷ target in the channel's level band (<see cref="LevelBands.For"/>); then the median over the points
    /// that have enough data. The 1/f-weighted median in dB is read alongside, so a level pulled up by a peak can be told.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The channel's points are malformed.</exception>
    public static ChannelLevelReading MeasureLevel(LevelChannelInput channel, TargetCurve target, LevelPlanOptions options)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        LevelPointResponse[] points = ValidatePoints(channel);

        LevelBandChoice choice = LevelBands.For(channel.Role, channel.HighPass, channel.LowPass, target, options.GuardOctaves);
        if (choice.Band is not { } band)
        {
            return new ChannelLevelReading(channel.ChannelId, null, null, null, 0, LevelCodes.NoData, choice.Fallback);
        }

        var energies = new List<double>();
        var medians = new List<double>();
        bool silent = false;
        foreach (LevelPointResponse point in points)
        {
            BandEnergy reading = LevelEnergy.Read(point.Spectrum, target, band.LowHz, band.HighHz, options.MinWeightCoverage);
            if (reading.EnergyDb is { } energy)
            {
                energies.Add(energy);
                medians.Add(reading.MedianDb ?? energy);
            }
            else
            {
                silent |= reading.Silent;
            }
        }

        return energies.Count == 0
            ? new ChannelLevelReading(
                channel.ChannelId, band, null, null, 0, silent ? LevelCodes.NoSignal : LevelCodes.NoData, choice.Fallback)
            : new ChannelLevelReading(
                channel.ChannelId, band, Median(energies), Median(medians), energies.Count, null, choice.Fallback);
    }

    internal static LevelPointResponse[] ValidatePoints(LevelChannelInput channel)
    {
        if (string.IsNullOrWhiteSpace(channel.ChannelId) || channel.Points is null)
        {
            throw new ArgumentException("A channel needs an id and a list of points.", nameof(channel));
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (LevelPointResponse? point in channel.Points)
        {
            if (point is null || string.IsNullOrWhiteSpace(point.PointId) || !ids.Add(point.PointId) ||
                point.Spectrum?.Bins is null || !double.IsFinite(point.Spectrum.BinWidthHz) || !(point.Spectrum.BinWidthHz > 0.0))
            {
                throw new ArgumentException(
                    $"Channel '{channel.ChannelId}' has a point without its own id or without a usable spectrum.", nameof(channel));
            }
        }

        return channel.Points.OrderBy(point => point.PointId, StringComparer.Ordinal).ToArray();
    }

    private static ChannelLevel[] Validate(IReadOnlyList<ChannelLevel> levels)
    {
        if (levels.Count == 0)
        {
            throw new ArgumentException("At least one channel level is needed.", nameof(levels));
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (ChannelLevel level in levels)
        {
            if (string.IsNullOrWhiteSpace(level.ChannelId) || !ids.Add(level.ChannelId))
            {
                throw new ArgumentException("Every channel needs its own non-empty id.", nameof(levels));
            }

            if (!double.IsFinite(level.LevelOverTargetDb))
            {
                throw new ArgumentException($"The level of channel '{level.ChannelId}' is not finite.", nameof(levels));
            }

            if (!Enum.IsDefined(level.Role) || !Enum.IsDefined(level.Side) || level.Role == ChannelRole.Rear)
            {
                throw new ArgumentException(
                    $"Channel '{level.ChannelId}' has a role the level planner does not level (rear fill is the rear planner's).",
                    nameof(levels));
            }
        }

        return levels.OrderBy(level => level.ChannelId, StringComparer.Ordinal).ToArray();
    }

    internal static double Quantize(DeviceGrid grid, double gainDb)
    {
        double quantized = grid.QuantizeGainDb(gainDb);
        return quantized == 0.0 ? 0.0 : quantized;
    }

    internal static double Median(IReadOnlyList<double> values)
    {
        double[] sorted = values.ToArray();
        Array.Sort(sorted);
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2.0;
    }

    internal static string Db(double value) => PtBr.Number(Math.Round(value, 2));

    internal static string SignedDb(double value) => (value > 0.0 ? "+" : string.Empty) + Db(value);

    internal static string RoleName(ChannelRole role) => role switch
    {
        ChannelRole.Tweeter => "tweeter",
        ChannelRole.Midrange => "médio",
        ChannelRole.Midbass => "midbass",
        ChannelRole.Subwoofer => "subwoofer",
        _ => "traseiro"
    };
}
