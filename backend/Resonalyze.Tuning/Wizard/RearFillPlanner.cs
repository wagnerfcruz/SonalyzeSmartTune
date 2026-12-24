using Resonalyze.Dsp;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Wizard;

/// <summary>What one rear channel is asked to follow (Req. 17.2).</summary>
/// <param name="ChannelId">The rear channel's id.</param>
/// <param name="ArrivalMs">Its own acoustic arrival at the listening point, in ms.</param>
/// <param name="FsHz">Its driver's resonance, in Hz; null when nobody stated it, and then there is no floor.</param>
public sealed record RearArrival(string ChannelId, double ArrivalMs, double? FsHz = null);

/// <summary>The knobs of the rear fill, all of them the design's numbers (Req. 17.2).</summary>
/// <param name="OffsetMs">How far after the front the rear must arrive: 15 ms by default.</param>
/// <param name="GainDb">The rear's level relative to the front: −12 dB by default, inside [−15, −10].</param>
/// <param name="StageInvasionMs">Below this offset the rear may pull the stage back: 10 ms.</param>
/// <param name="HighPass">The protection high-pass; a Butterworth 12 dB/oct at 120 Hz by default, on the profile's own
/// frequency grid when it has one.</param>
public sealed record RearFillOptions(
    double OffsetMs = 15.0,
    double GainDb = -12.0,
    double StageInvasionMs = 10.0,
    FilterSetting? HighPass = null)
{
    /// <summary>The design's default protection high-pass: Butterworth 12 dB/oct at 120 Hz (Req. 17.2).</summary>
    public static FilterSetting DefaultHighPass { get; } =
        new(CrossoverFilterFamily.Butterworth, 12, 120.0);

    /// <summary>The lowest rear gain the design allows, in dB.</summary>
    public const double MinGainDb = -15.0;

    /// <summary>The highest rear gain the design allows, in dB.</summary>
    public const double MaxGainDb = -10.0;
}

/// <summary>
/// The rear fill (Req. 17): the trunk-free cabin's two rear doors are kept out of the front's junctions, its left/right
/// symmetry and its gain balance, and are only given a quiet level, a protection high-pass and a delay that lands them a
/// fixed offset after the front's aligned arrival. Every value it emits is on the device's own grid, and the report says
/// what the ceiling actually delivered (Req. 17.3) and warns when the rear can invade the stage (Req. 17.4).
/// </summary>
public static class RearFillPlanner
{
    /// <summary>The code of the stage-invasion warning (Req. 17.4).</summary>
    public const string InvadesStageCode = "REAR_INVADES_STAGE";

    /// <summary>The message of the stage-invasion warning (Req. 17.4), in Portuguese.</summary>
    public const string InvadesStageMessage =
        "O traseiro pode invadir o palco: reduza o nível ou desligue o preenchimento.";

    /// <summary>The code of a rear channel clamped by the device's delay ceiling (Req. 17.3).</summary>
    public const string CappedCode = "REAR_DELAY_CAPPED";

    /// <summary>
    /// Plans the rear channels (Req. 17.2–17.4). The front is passed in only as its aligned arrival and its level: nothing
    /// the rear does can change a front channel or the subwoofer (Req. 17.5), because the planner returns rear plans only.
    /// </summary>
    /// <param name="frontArrivalMs">The front's aligned arrival the rear follows, in ms.</param>
    /// <param name="frontLevelDb">The front's reference level, in dB, the rear gain is measured from.</param>
    /// <param name="rears">The rear channels' own arrivals, in ms.</param>
    /// <param name="profile">The device profile whose grid and ceiling every value lands on.</param>
    /// <param name="options">The design's knobs; null reads the defaults.</param>
    public static RearFillReport Plan(
        double frontArrivalMs,
        double frontLevelDb,
        IReadOnlyList<RearArrival> rears,
        DeviceProfile profile,
        RearFillOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(rears);
        ArgumentNullException.ThrowIfNull(profile);

        options ??= new RearFillOptions();
        DeviceGrid grid = profile.Grid;
        var highPass = grid.CheckFilter(options.HighPass ?? RearFillOptions.DefaultHighPass);
        if (!highPass.IsAccepted)
            return Unavailable("REAR_FILTER_UNAVAILABLE", highPass.Message ?? "O passa-altas traseiro está fora da grade.");
        double? gain = QuantizeRearGain(grid, frontLevelDb, options.GainDb);
        if (gain is null)
            return Unavailable("REAR_GAIN_UNAVAILABLE", "A grade de ganho não permite o nível relativo do traseiro.");

        // Stable order, so two identical inputs always produce the same report (Req. 16.6).
        var ordered = new List<RearArrival>(rears.Count);
        ordered.AddRange(rears);
        ordered.Sort((left, right) => string.CompareOrdinal(left.ChannelId, right.ChannelId));

        var channels = new List<RearChannelPlan>(ordered.Count);
        var warnings = new List<WizardMessage>();
        foreach (RearArrival rear in ordered)
        {
            if (SafeHighPass(highPass.Value, rear.FsHz, grid) is not { } safeHighPass)
                return Unavailable("REAR_FILTER_UNAVAILABLE",
                    $"A grade não oferece um passa-altas que proteja o traseiro '{rear.ChannelId}'.");
            RearChannelPlan plan = PlanOne(frontArrivalMs, rear, gain.Value - frontLevelDb, safeHighPass, grid, options)
                with { AbsoluteGainDb = gain.Value };
            channels.Add(plan);

            if (plan.Capped)
            {
                warnings.Add(new WizardMessage(
                    CappedCode,
                    WizardMessageSeverity.Warning,
                    $"O atraso do traseiro '{rear.ChannelId}' passou do teto de {PtBr.Number(grid.MaxDelayMs, 2)} ms e " +
                    $"ficou em {PtBr.Number(plan.DelayMs, 2)} ms: ele chega {PtBr.Number(plan.EffectiveOffsetMs, 2)} ms " +
                    "depois da frente."));
            }

            if (plan.InvadesStage)
            {
                warnings.Add(new WizardMessage(InvadesStageCode, WizardMessageSeverity.Warning, InvadesStageMessage));
            }
        }

        return new RearFillReport(Array.AsReadOnly(channels.ToArray()), Array.AsReadOnly(warnings.ToArray()));
    }

    // One rear channel, on the grid: the delay wants (front + offset − rear), the ceiling clamps it, and the delivered
    // offset is what remains after the clamp (Req. 17.2, 17.3).
    private static RearChannelPlan PlanOne(
        double frontArrivalMs,
        RearArrival rear,
        double gainDb,
        FilterSetting highPass,
        DeviceGrid grid,
        RearFillOptions options)
    {
        double wantedMs = frontArrivalMs + options.OffsetMs - rear.ArrivalMs;
        int wantedTicks = grid.ToDelayTicks(wantedMs);

        // The delay lives in [0, ceiling] (Property 32). Only the CEILING is what Req. 17.3 reports: a rear that already
        // arrives late enough wants no delay at all, and clamping it to zero is the grid's own floor, not a cap.
        int ticks = Math.Clamp(wantedTicks, 0, grid.MaxDelayTicks);
        bool capped = wantedTicks > grid.MaxDelayTicks;

        double delayMs = grid.DelayMs(ticks);

        // The rear's delayed arrival relative to the front's own arrival. The delay is what the device adds on top of the
        // channel's acoustic path, so the offset the user hears is the delay plus the rear's path minus the front's path.
        double effectiveOffsetMs = rear.ArrivalMs + delayMs - frontArrivalMs;
        bool invades = effectiveOffsetMs < options.StageInvasionMs;

        return new RearChannelPlan(
            rear.ChannelId,
            delayMs,
            ticks,
            gainDb,
            highPass,
            frontArrivalMs,
            rear.ArrivalMs,
            effectiveOffsetMs,
            capped,
            invades);
    }

    // The design's high-pass, its corner raised to the first grid step at or above the driver's own floor.
    private static FilterSetting? SafeHighPass(FilterSetting highPass, double? fsHz, DeviceGrid grid)
    {
        if (DriverProtection.IsSafeHighPass(highPass, fsHz)) return highPass;
        double floor = DriverProtection.MinSafeHighPassHz(fsHz, highPass.SlopeDbPerOctave)!.Value;
        double corner = grid.QuantizeFrequencyHz(floor);
        if (corner < floor - 1e-9) corner += grid.CrossoverFrequencyStepHz;
        var raised = highPass with { FrequencyHz = corner };
        return DriverProtection.IsSafeQuantizedHighPass(raised, grid, fsHz) ? grid.CheckFilter(raised).Value : null;
    }

    private static RearFillReport Unavailable(string code, string reason) =>
        new([], [new WizardMessage(code, WizardMessageSeverity.Warning, reason)]);

    private static double? QuantizeRearGain(DeviceGrid grid, double frontLevelDb, double relativeDb)
    {
        double low = Math.Max(grid.Gain.MinDb, frontLevelDb + RearFillOptions.MinGainDb);
        double high = Math.Min(grid.Gain.MaxDb, frontLevelDb + RearFillOptions.MaxGainDb);
        if (low > high) return null;
        double first = Math.Ceiling(low / grid.Gain.StepDb - 1e-9);
        double last = Math.Floor(high / grid.Gain.StepDb + 1e-9);
        if (first > last) return null;
        double wanted = Math.Clamp(frontLevelDb + relativeDb, first * grid.Gain.StepDb, last * grid.Gain.StepDb);
        double absolute = grid.QuantizeGainDb(wanted);
        double relative = absolute - frontLevelDb;
        return relative >= RearFillOptions.MinGainDb && relative <= RearFillOptions.MaxGainDb ? absolute : null;
    }
}
