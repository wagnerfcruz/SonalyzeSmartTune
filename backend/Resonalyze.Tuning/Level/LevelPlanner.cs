using System.Collections.ObjectModel;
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
    /// Reads <paramref name="captures"/> through the proposed <paramref name="chains"/> (<see cref="LevelReader.Read"/>)
    /// and plans the levels on what was read (<see cref="Plan(LevelPlanRequest, IJunctionGainEvaluator?)"/>). The reader's
    /// refusals come first in the messages.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The channels or the captures are malformed.</exception>
    public static LevelPlanResult Plan(
        IReadOnlyList<ChannelSetup> channels,
        IReadOnlyList<LevelCapture> captures,
        IReadOnlyDictionary<string, ChannelChain> chains,
        TargetCurve target,
        DeviceProfile profile,
        LevelPlanOptions options,
        IJunctionGainEvaluator? recheck = null)
    {
        var messages = new List<WizardMessage>();
        IReadOnlyList<LevelChannelInput> inputs = LevelReader.Read(channels, captures, chains, profile, messages);
        LevelPlanResult planned = Plan(new LevelPlanRequest(inputs, target, profile, options), recheck);
        return planned with { Messages = Array.AsReadOnly(messages.Concat(planned.Messages).ToArray()) };
    }

    /// <summary>
    /// Plans the levels (Req. 18.4–18.9, design C5). Rear fill is left out and said so: its level is the rear planner's.
    /// Every other channel's level over the target is read (<see cref="MeasureLevel"/>); a narrow band and a level pulled
    /// up by peaks are an Info, a channel without data a Warning, and it stays at 0 dB, out of the levelling and of the
    /// system's sum. The gains are cut-only and anchored (<see cref="PlanGains"/>). The residual table is read per channel
    /// on its own bands and for the system on the sum of the levelled channels with their new gains. With an evaluator,
    /// every junction is rechecked between the channels' current gains and the new ones (<see cref="LevelRecheck"/>);
    /// without one the recheck is a Warning that it was not done. Everything comes out in ordinal channel order, so the
    /// order of the input changes nothing.
    /// </summary>
    /// <exception cref="ArgumentNullException">The request or one of its parts is null.</exception>
    /// <exception cref="ArgumentException">A channel is null, its id is empty or repeated, or its points are malformed.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is not usable.</exception>
    public static LevelPlanResult Plan(LevelPlanRequest request, IJunctionGainEvaluator? recheck = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Channels);
        ArgumentNullException.ThrowIfNull(request.Target);
        ArgumentNullException.ThrowIfNull(request.Profile);
        ArgumentNullException.ThrowIfNull(request.Options);
        LevelPlanOptions options = request.Options;
        options.Validate();
        LevelChannelInput[] ordered = ValidateChannels(request.Channels);
        var messages = new List<WizardMessage>();
        var log = new List<string> { $"Curva-alvo: {request.Target.Name}." };

        foreach (LevelChannelInput rear in ordered.Where(channel => channel.Role == ChannelRole.Rear))
        {
            messages.Add(new WizardMessage(
                LevelCodes.RearExcluded,
                WizardMessageSeverity.Info,
                $"O canal {rear.ChannelId} é preenchimento traseiro: o nível dele vem do planejador do traseiro, fora do " +
                "nivelamento da frente e do sub."));
        }

        LevelChannelInput[] front = ordered.Where(channel => channel.Role != ChannelRole.Rear).ToArray();
        var readings = new Dictionary<string, ChannelLevelReading>(StringComparer.Ordinal);
        foreach (LevelChannelInput channel in front)
        {
            ChannelLevelReading reading = MeasureLevel(channel, request.Target, options);
            readings[channel.ChannelId] = reading;
            ReportReading(channel, reading, options, messages);
        }

        ChannelLevel[] levels = front
            .Where(channel => readings[channel.ChannelId].EnergyLevelDb is not null)
            .Select(channel => new ChannelLevel(
                channel.ChannelId, channel.Role, channel.Side, readings[channel.ChannelId].EnergyLevelDb!.Value))
            .ToArray();
        if (levels.Length == 0)
        {
            messages.Add(new WizardMessage(
                LevelCodes.NoData,
                WizardMessageSeverity.Warning,
                "Nenhum canal da frente ou do sub tem dado na banda de nível; os ganhos não foram calculados."));
            log.Add("Sem dado para nivelar: nada foi planejado.");
            return new LevelPlanResult(
                LevelPlanStatus.NoData, null, null, Array.AsReadOnly(messages.ToArray()), string.Join('\n', log));
        }

        GainPlan plan = PlanGains(levels, options.SubAdjustDb, request.Profile.Grid, options.DeadBelowLoudestDb);
        messages.AddRange(plan.Messages);
        var decisions = plan.Decisions.ToDictionary(decision => decision.ChannelId, StringComparer.Ordinal);

        var gains = new List<ChannelGain>(front.Length);
        var byChannel = new SortedDictionary<string, IReadOnlyList<double?>>(StringComparer.Ordinal);
        foreach (LevelChannelInput channel in front)
        {
            ChannelLevelReading reading = readings[channel.ChannelId];
            double? bias = reading.EnergyLevelDb is { } energy && reading.MedianLevelDb is { } median ? energy - median : null;
            if (decisions.TryGetValue(channel.ChannelId, out GainDecision decision))
            {
                gains.Add(new ChannelGain(
                    channel.ChannelId, channel.Role, channel.Side, reading.Band, reading.EnergyLevelDb, bias,
                    decision.DesiredGainDb, decision.GainDb, decision.PostGainOffsetDb, decision.Clamped, decision.Excluded,
                    decision.Excluded ? LevelCodes.ChannelDead : null, reading.PointsUsed));
            }
            else
            {
                gains.Add(new ChannelGain(
                    channel.ChannelId, channel.Role, channel.Side, reading.Band, null, null, 0.0, 0.0, null, false, true,
                    reading.ExclusionCode, reading.PointsUsed));
            }

            byChannel[channel.ChannelId] = reading.EnergyLevelDb is not null && reading.Band is { } band
                ? ResidualDeviation.ChannelBands(channel, band, request.Target, options.MinWeightCoverage)
                : Array.AsReadOnly(new double?[ThirdOctaveBands.Count]);
        }

        LevelChannelInput[] members = front.Where(channel => decisions.ContainsKey(channel.ChannelId)).ToArray();
        var memberGains = members.ToDictionary(
            channel => channel.ChannelId, channel => decisions[channel.ChannelId].GainDb, StringComparer.Ordinal);
        IReadOnlyList<double?> system = ResidualDeviation.SystemBands(members, memberGains, request.Target, options, messages);
        SubSuggestion? suggestion = SuggestSubAdjust(gains, system, plan.SubAdjustAppliedDb, request.Profile.Grid.Gain.StepDb);
        if (suggestion is { } advice && Math.Abs(advice.SuggestedDb - plan.SubAdjustAppliedDb) > 1e-9)
        {
            string side = advice.SubBelowFrontDb >= 0.0 ? "abaixo" : "acima";
            string limit = advice.Limited
                ? $" A diferença pediria {SignedDb(advice.UnlimitedDb)} dB; a sugestão fica no limite de ±{Db(MaxSubAdjustDb)} dB."
                : string.Empty;
            messages.Add(new WizardMessage(
                LevelCodes.SubAdjustSuggested,
                WizardMessageSeverity.Info,
                $"Na soma do sistema, as bandas do sub ficam {Db(Math.Abs(advice.SubBelowFrontDb))} dB {side} das bandas da " +
                "frente (mediana por banda de 1/3 de oitava): cada canal sozinho está no alvo, mas no ponto de escuta a frente " +
                $"soma os dois lados e o sub é um só. Sugestão: ajuste do sub em {SignedDb(advice.SuggestedDb)} dB (o plano usou " +
                $"{SignedDb(plan.SubAdjustAppliedDb)} dB).{limit}"));
        }

        IReadOnlyList<JunctionRecheck> rechecks;
        if (recheck is null)
        {
            messages.Add(new WizardMessage(
                LevelCodes.RecheckUnavailable,
                WizardMessageSeverity.Warning,
                "As junções não foram reavaliadas com os novos ganhos (não há avaliador); confira a Margem e o Vale delas no " +
                "ajuste fino antes de gravar."));
            rechecks = Array.Empty<JunctionRecheck>();
        }
        else
        {
            var before = new SortedDictionary<string, double>(StringComparer.Ordinal);
            var after = new SortedDictionary<string, double>(StringComparer.Ordinal);
            foreach (LevelChannelInput channel in front)
            {
                before[channel.ChannelId] = channel.CurrentGainDb;
            }

            foreach (ChannelGain gain in gains)
            {
                after[gain.ChannelId] = gain.GainDb;
            }

            rechecks = LevelRecheck.Run(recheck, before, after, messages);
        }

        var report = new LevelReport(
            Array.AsReadOnly(gains.ToArray()),
            plan.SubLevelOverTargetDb,
            suggestion?.SuggestedDb,
            rechecks,
            new ResidualTable(ThirdOctaveBands.NominalCentersHz, new ReadOnlyDictionary<string, IReadOnlyList<double?>>(byChannel), system));
        WriteLog(log, plan, gains, rechecks, recheck is not null, suggestion);
        return new LevelPlanResult(
            LevelPlanStatus.Planned, report, plan.ReferenceLevelDb, Array.AsReadOnly(messages.ToArray()), string.Join('\n', log));
    }

    /// <summary>
    /// Cut-only gains for <paramref name="levels"/>. The target is anchored at R, the lowest (level − adjustment) among the
    /// live channels; every live channel is cut to land on it, the subwoofer <paramref name="subAdjustDb"/> above it. A pair
    /// is quantized together — the quieter side first, then the difference — so its two sides end within half a gain step of
    /// each other. When the range's floor takes part of the difference while the louder side's own cut is still dialable,
    /// the quieter side is raised by what the floor took: the pair stays balanced, each side within a step of its target.
    /// A channel <paramref name="deadBelowLoudestDb"/> or more below the loudest (within 1e-9 dB, so a level that sits on the
    /// threshold only up to its binary representation counts) is left out at 0 dB: it would drag every other channel to the
    /// range's floor. A cut beyond the range stays at the floor and is reported.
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
            if (level.LevelOverTargetDb <= loudest - deadBelowLoudestDb + 1e-9)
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

    private static void ReportReading(
        LevelChannelInput channel, ChannelLevelReading reading, LevelPlanOptions options, ICollection<WizardMessage> messages)
    {
        if (reading.BandFallback && reading.Band is { } narrow)
        {
            messages.Add(new WizardMessage(
                LevelCodes.BandNarrow,
                WizardMessageSeverity.Info,
                $"A banda de passagem do canal {channel.ChannelId} é estreita demais para a guarda de " +
                $"{PtBr.Number(options.GuardOctaves)} oitava em cada corte; o nível foi lido entre os próprios cortes, de " +
                $"{Hz(narrow.LowHz)} a {Hz(narrow.HighHz)} Hz."));
        }

        if (reading.EnergyLevelDb is { } energy && reading.MedianLevelDb is { } median && energy - median > options.PeakBiasInfoDb)
        {
            messages.Add(new WizardMessage(
                LevelCodes.PeakDominated,
                WizardMessageSeverity.Info,
                $"O nível do canal {channel.ChannelId} é puxado por picos: a média de energia fica {Db(energy - median)} dB " +
                "acima da mediana na banda de nível. Confira modos e ressonâncias antes de confiar no ganho."));
        }

        if (reading.ExclusionCode is { } code)
        {
            string why = code == LevelCodes.NoSignal ? "não tem sinal" : "não tem dado suficiente";
            string where = reading.Band is { } band
                ? $" na banda de {Hz(band.LowHz)} a {Hz(band.HighHz)} Hz"
                : " porque não sobra banda de passagem dentro da curva-alvo";
            messages.Add(new WizardMessage(
                code,
                WizardMessageSeverity.Warning,
                $"O canal {channel.ChannelId} {why}{where}; ele ficou fora do nivelamento e da soma do sistema, em 0 dB."));
        }
    }

    // The subwoofer adjustment the summed system asks for (see LevelReport.SuggestedSubAdjustDb).
    private readonly record struct SubSuggestion(double SuggestedDb, double UnlimitedDb, double SubBelowFrontDb, bool Limited);

    private static SubSuggestion? SuggestSubAdjust(
        IReadOnlyList<ChannelGain> gains, IReadOnlyList<double?> system, double appliedDb, double stepDb)
    {
        static HashSet<int> Own(IEnumerable<ChannelGain> channels) => channels
            .Where(gain => !gain.Excluded && gain.Band is not null)
            .SelectMany(gain => ResidualDeviation.OwnBands(gain.Band!.Value).Select(own => own.Band.Index))
            .ToHashSet();

        HashSet<int> sub = Own(gains.Where(gain => gain.Role == ChannelRole.Subwoofer));
        HashSet<int> front = Own(gains.Where(gain => gain.Role != ChannelRole.Subwoofer));
        front.ExceptWith(sub);
        double[] subValues = sub.Where(i => system[i] is not null).Select(i => system[i]!.Value).ToArray();
        double[] frontValues = front.Where(i => system[i] is not null).Select(i => system[i]!.Value).ToArray();
        if (subValues.Length == 0 || frontValues.Length == 0)
        {
            return null;
        }

        double below = Median(frontValues) - Median(subValues);
        double unlimited = appliedDb + below;
        double limit = StepMath.FloorIndex(MaxSubAdjustDb, stepDb);
        double nearest = StepMath.NearestIndex(unlimited, stepDb);
        double index = Math.Clamp(nearest, -limit, limit);
        double suggested = StepMath.Value(index, stepDb, StepMath.DecimalPlaces(stepDb));
        return new SubSuggestion(suggested, unlimited, below, index != nearest);
    }

    private static void WriteLog(
        List<string> log,
        GainPlan plan,
        IReadOnlyList<ChannelGain> gains,
        IReadOnlyList<JunctionRecheck> rechecks,
        bool rechecked,
        SubSuggestion? suggestion)
    {
        string anchors = PtBr.List(gains
            .Where(gain => !gain.Excluded && gain.GainDb == 0.0 && gain.PostGainOffsetDb is { } offset && Math.Abs(offset) < 1e-9)
            .Select(gain => gain.ChannelId)
            .ToArray());
        log.Add($"Referência: {Db(plan.ReferenceLevelDb)} dB sobre o alvo" + (anchors.Length > 0 ? $", pelo canal {anchors}." : "."));
        log.Add($"Ajuste do sub sobre o alvo: {SignedDb(plan.SubAdjustAppliedDb)} dB.");
        foreach (ChannelGain gain in gains)
        {
            if (gain.LevelOverTargetDb is not { } level || gain.Band is not { } band)
            {
                log.Add($"{gain.ChannelId}: sem dado ({gain.ExclusionCode}), fora do nivelamento, em 0 dB.");
                continue;
            }

            string points = gain.PointsUsed == 1 ? "1 ponto" : $"{PtBr.Number(gain.PointsUsed)} pontos";
            string state = gain.Excluded ? $" fora do nivelamento ({gain.ExclusionCode}), em 0 dB."
                : gain.Clamped ? $" ganho {Db(gain.GainDb)} dB, no limite do perfil (pedido {Db(gain.DesiredGainDb)} dB)."
                : $" ganho {Db(gain.GainDb)} dB (pedido {Db(gain.DesiredGainDb)} dB); fica {SignedDb(gain.PostGainOffsetDb ?? 0.0)} dB do alvo.";
            log.Add($"{gain.ChannelId}: nível {SignedDb(level)} dB sobre o alvo de {Hz(band.LowHz)} a {Hz(band.HighHz)} Hz ({points});{state}");
        }

        log.Add(suggestion is { } advice
            ? $"Sugestão de ajuste do sub: {SignedDb(advice.SuggestedDb)} dB (na soma, o sub fica {Db(advice.SubBelowFrontDb)} dB " +
              "abaixo da frente pela mediana das bandas)."
            : "Sugestão de ajuste do sub: sem dado do sub ou da frente na soma do sistema.");
        log.Add(rechecked
            ? $"Junções reavaliadas: {PtBr.Number(rechecks.Count)}; " +
              $"{PtBr.Number(rechecks.Count(r => r.MarginDropExceeded || r.DipBelowLimit))} com aviso."
            : "Junções não reavaliadas: não há avaliador.");
    }

    private static LevelChannelInput[] ValidateChannels(IReadOnlyList<LevelChannelInput> channels)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (LevelChannelInput? channel in channels)
        {
            if (channel is null || string.IsNullOrWhiteSpace(channel.ChannelId) || !ids.Add(channel.ChannelId))
            {
                throw new ArgumentException("Every channel needs its own non-empty id.", nameof(channels));
            }

            if (!Enum.IsDefined(channel.Role) || !Enum.IsDefined(channel.Side) || !double.IsFinite(channel.CurrentGainDb))
            {
                throw new ArgumentException(
                    $"Channel '{channel.ChannelId}' has an unknown role or side, or a current gain that is not finite.",
                    nameof(channels));
            }
        }

        return channels.OrderBy(channel => channel.ChannelId, StringComparer.Ordinal).ToArray();
    }

    private static string Hz(double value) => PtBr.Number(Math.Round(value, 1));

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
