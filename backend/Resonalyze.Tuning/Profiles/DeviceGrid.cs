using System.Globalization;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Profiles;

/// <summary>
/// The values a device accepts: delays as whole ticks of <see cref="DelayStepMs"/> within [0, <see cref="MaxDelayTicks"/>],
/// gains as multiples of the gain step within the gain range, crossover frequencies as multiples of the frequency step,
/// and filters from the device's family and slope list. A delay held as an integer tick count is an exact multiple of
/// the step, so the value shown at the step's precision is the value recommended and quantizing again changes nothing.
/// </summary>
public sealed class DeviceGrid
{
    /// <summary>One millisecond of delay is 34.32 cm of path at this speed.</summary>
    public const double SpeedOfSoundMetersPerSecond = 343.2;

    private const double CentimetersPerMillisecond = 34.32;
    private const int CentimeterDecimals = 2;

    private readonly int? delayDecimals;
    private readonly int? gainDecimals;
    private readonly int? frequencyDecimals;
    private readonly double minGainIndex;
    private readonly double maxGainIndex;

    /// <param name="delayStepMs">Output-delay resolution.</param>
    /// <param name="maxDelayMs">Output-delay ceiling; the largest tick at or below it is <see cref="MaxDelayTicks"/>.</param>
    /// <param name="gain">Output gains; the range must hold at least one multiple of the step.</param>
    /// <param name="crossoverFrequencyStepHz">Crossover-frequency resolution.</param>
    /// <param name="filters">Families with the slopes the device offers, each realizable by <see cref="CrossoverFilter"/>.</param>
    /// <param name="processorSampleRateHz">The device's filter rate; filter corners stay below half of it.</param>
    public DeviceGrid(
        double delayStepMs,
        double maxDelayMs,
        GainRange gain,
        double crossoverFrequencyStepHz,
        IReadOnlyList<FilterFamilySlopes> filters,
        int processorSampleRateHz)
    {
        ArgumentNullException.ThrowIfNull(gain);
        ArgumentNullException.ThrowIfNull(filters);
        if (!(double.IsFinite(delayStepMs) && delayStepMs > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(delayStepMs), delayStepMs, "The delay step must be positive.");
        }
        if (!(double.IsFinite(maxDelayMs) && maxDelayMs >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(maxDelayMs), maxDelayMs, "The delay ceiling must be zero or more.");
        }
        double maxTicks = StepMath.FloorIndex(maxDelayMs, delayStepMs);
        if (maxTicks > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(delayStepMs), delayStepMs, "The delay ceiling holds more ticks than an int can count.");
        }
        if (!(double.IsFinite(gain.MinDb) && double.IsFinite(gain.MaxDb) && double.IsFinite(gain.StepDb) && gain.StepDb > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(gain), gain, "The gain range needs finite bounds and a positive step.");
        }
        double minIndex = StepMath.CeilingIndex(gain.MinDb, gain.StepDb);
        double maxIndex = StepMath.FloorIndex(gain.MaxDb, gain.StepDb);
        if (minIndex > maxIndex)
        {
            throw new ArgumentOutOfRangeException(nameof(gain), gain, "The gain range holds no multiple of its step.");
        }
        if (!(double.IsFinite(crossoverFrequencyStepHz) && crossoverFrequencyStepHz > 0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(crossoverFrequencyStepHz), crossoverFrequencyStepHz, "The crossover frequency step must be positive.");
        }
        if (processorSampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(processorSampleRateHz), processorSampleRateHz, "The processor sample rate must be positive.");
        }

        DelayStepMs = delayStepMs;
        delayDecimals = StepMath.DecimalPlaces(delayStepMs);
        MaxDelayTicks = (int)maxTicks;
        MaxDelayMs = DelayMs(MaxDelayTicks);
        Gain = gain;
        gainDecimals = StepMath.DecimalPlaces(gain.StepDb);
        minGainIndex = minIndex;
        maxGainIndex = maxIndex;
        CrossoverFrequencyStepHz = crossoverFrequencyStepHz;
        frequencyDecimals = StepMath.DecimalPlaces(crossoverFrequencyStepHz);
        Filters = CopyFilters(filters);
        ProcessorSampleRateHz = processorSampleRateHz;
    }

    /// <summary>0.01 ms on the STEG SS-DSP12.</summary>
    public double DelayStepMs { get; }

    /// <summary>2000 on the STEG SS-DSP12 (20 ms).</summary>
    public int MaxDelayTicks { get; }

    /// <summary>The largest delay on the grid: the ceiling, or the last tick below it.</summary>
    public double MaxDelayMs { get; }

    public GainRange Gain { get; }

    public double CrossoverFrequencyStepHz { get; }

    public IReadOnlyList<FilterFamilySlopes> Filters { get; }

    public int ProcessorSampleRateHz { get; }

    /// <summary>The processor's own Nyquist, in Hz: the highest frequency a filter of this device can be dialled at.</summary>
    public double NyquistHz => ProcessorSampleRateHz / 2.0;

    /// <summary>The tick nearest to <paramref name="ms"/>, ties away from zero (1.379 ms → 138 ticks of 0.01 ms). Not
    /// limited to [0, <see cref="MaxDelayTicks"/>]: <see cref="CheckDelayTicks"/> says whether the device can take it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A delay that is not finite or does not fit an int tick count.</exception>
    public int ToDelayTicks(double ms)
    {
        if (!double.IsFinite(ms))
        {
            throw new ArgumentOutOfRangeException(nameof(ms), ms, "The delay must be a finite number of milliseconds.");
        }

        double ticks = StepMath.NearestIndex(ms, DelayStepMs);
        if (ticks < int.MinValue || ticks > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(ms), ms, "The delay is too far off the grid to count in ticks.");
        }

        return (int)ticks;
    }

    /// <summary>The delay of <paramref name="ticks"/> ticks: the double nearest to the decimal the device shows
    /// (138 → 1.38 ms), or ticks × step for a step with no short decimal form, such as a sample period.</summary>
    public double DelayMs(int ticks) => TicksToMs(ticks);

    /// <summary>The path length of <paramref name="ticks"/> ticks at <see cref="SpeedOfSoundMetersPerSecond"/>, to 0.01 cm
    /// (138 ticks of 0.01 ms → 47.36 cm).</summary>
    public double DelayCm(int ticks)
    {
        double cm = Math.Round(
            DelayMs(ticks) * CentimetersPerMillisecond, CentimeterDecimals, MidpointRounding.AwayFromZero);
        return cm == 0 ? 0 : cm;
    }

    /// <summary>Accepted within [0, <see cref="MaxDelayTicks"/>]; otherwise infeasible, with
    /// <see cref="GridResult{T}.ExcessMs"/> the distance in ms to the nearest delay the device takes (0 or
    /// <see cref="MaxDelayMs"/>) and the reason naming <paramref name="channel"/> when given.</summary>
    public GridResult<int> CheckDelayTicks(int ticks, string? channel = null)
    {
        string ofChannel = string.IsNullOrWhiteSpace(channel) ? string.Empty : $" do canal {channel}";
        if (ticks > MaxDelayTicks)
        {
            double excessMs = TicksToMs((long)ticks - MaxDelayTicks);
            return GridResult.Infeasible(
                ticks,
                "DELAY_ABOVE_CEILING",
                $"O delay de {FormatMs(DelayMs(ticks))} ms{ofChannel} passa do teto de {FormatMs(MaxDelayMs)} ms " +
                $"em {FormatMs(excessMs)} ms.",
                excessMs);
        }
        if (ticks < 0)
        {
            double excessMs = TicksToMs(-(long)ticks);
            return GridResult.Infeasible(
                ticks,
                "DELAY_BELOW_ZERO",
                $"O delay de {FormatMs(DelayMs(ticks))} ms{ofChannel} fica abaixo de 0 ms em {FormatMs(excessMs)} ms.",
                excessMs);
        }

        return GridResult.Accepted(ticks);
    }

    /// <summary>The multiple of the gain step nearest to <paramref name="db"/> within the gain range (−12.3 dB → −12.5 dB
    /// with 0.5 dB steps; −30 dB → −20 dB on a −20…0 dB range).</summary>
    public double QuantizeGainDb(double db)
    {
        if (double.IsNaN(db))
        {
            throw new ArgumentOutOfRangeException(nameof(db), db, "The gain must be a number of decibels.");
        }

        double index = Math.Clamp(StepMath.NearestIndex(db, Gain.StepDb), minGainIndex, maxGainIndex);
        return StepMath.Value(index, Gain.StepDb, gainDecimals);
    }

    /// <summary>
    /// Accepted when <paramref name="db"/> sits inside the gain range and on the gain step; rejected with the reason when
    /// it does not, so a caller that builds a configuration out of a sum can refuse a gain the device cannot dial instead
    /// of silently clamping it to a different level.
    /// </summary>
    /// <param name="db">The gain to check, in dB.</param>
    /// <param name="channel">The channel the gain belongs to, named in the reason when given.</param>
    public GridResult<double> CheckGainDb(double db, string? channel = null)
    {
        string ofChannel = string.IsNullOrWhiteSpace(channel) ? string.Empty : $" do canal {channel}";
        if (!double.IsFinite(db))
        {
            return GridResult.Rejected(
                db,
                "GAIN_NOT_FINITE",
                $"O ganho{ofChannel} precisa ser um número finito de decibéis.");
        }

        if (db < Gain.MinDb - 1e-9 || db > Gain.MaxDb + 1e-9)
        {
            return GridResult.Rejected(
                db,
                "GAIN_OUT_OF_RANGE",
                $"O ganho de {PtBr.Number(db, 2)} dB{ofChannel} fica fora da faixa de " +
                $"{PtBr.Number(Gain.MinDb, 1)} dB a {PtBr.Number(Gain.MaxDb, 1)} dB deste perfil.");
        }

        // A gain that is not a multiple of the step is refused rather than snapped: the caller asked for a level the
        // device cannot dial, and quantizing it would hand back a different configuration under the same name.
        double quantized = QuantizeGainDb(db);
        if (Math.Abs(quantized - db) > 1e-8)
        {
            return GridResult.Rejected(
                db,
                "GAIN_OFF_GRID",
                $"O ganho de {PtBr.Number(db, 3)} dB{ofChannel} não é múltiplo do passo de " +
                $"{PtBr.Number(Gain.StepDb, 3)} dB deste perfil.");
        }

        return GridResult.Accepted(quantized);
    }

    /// <summary>The multiple of the crossover-frequency step nearest to <paramref name="hz"/>, ties away from zero.</summary>
    public double QuantizeFrequencyHz(double hz)
    {
        if (!double.IsFinite(hz))
        {
            throw new ArgumentOutOfRangeException(nameof(hz), hz, "The frequency must be a finite number of hertz.");
        }

        return StepMath.Nearest(hz, CrossoverFrequencyStepHz, frequencyDecimals);
    }

    /// <summary>Accepted with the frequency on the grid when the family and slope are on the device's list and the
    /// corner lands above 0 Hz and where the processor can realize it; rejected with the reason otherwise.</summary>
    public GridResult<FilterSetting> CheckFilter(FilterSetting filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        string family = FilterFamilies.Display(filter.Family);
        FilterFamilySlopes? offered = Filters.FirstOrDefault(entry => entry.Family == filter.Family);
        if (offered is null)
        {
            string families = PtBr.List(Filters.Select(entry => FilterFamilies.Display(entry.Family)).ToList(), "ou");
            return GridResult.Rejected(
                filter,
                "FILTER_FAMILY_NOT_ON_DEVICE",
                $"A família {family} não está na grade de filtros deste perfil; use {families}.");
        }
        if (!offered.Slopes.Contains(filter.SlopeDbPerOctave))
        {
            string slopes = PtBr.List(
                offered.Slopes.Select(slope => slope.ToString(CultureInfo.InvariantCulture)).ToList(), "ou");
            return GridResult.Rejected(
                filter,
                "FILTER_SLOPE_NOT_ON_DEVICE",
                $"A inclinação de {filter.SlopeDbPerOctave.ToString(CultureInfo.InvariantCulture)} dB/oct não está " +
                $"disponível para {family} neste perfil; use {slopes} dB/oct.");
        }

        double frequencyHz = double.IsFinite(filter.FrequencyHz) ? QuantizeFrequencyHz(filter.FrequencyHz) : double.NaN;
        double maximumHz = CrossoverFilter.MaximumRealizableHz(
            filter.Family, filter.SlopeDbPerOctave, ProcessorSampleRateHz);
        if (!(frequencyHz > 0 && frequencyHz <= maximumHz))
        {
            return GridResult.Rejected(
                filter,
                "FILTER_FREQUENCY_OUT_OF_RANGE",
                $"A frequência do filtro precisa ficar acima de 0 Hz e até {PtBr.Number(maximumHz)} Hz, " +
                "o maior corte que este filtro realiza na taxa interna do DSP.");
        }

        return GridResult.Accepted(filter with { FrequencyHz = frequencyHz });
    }

    private double TicksToMs(long ticks) => StepMath.Value(ticks, DelayStepMs, delayDecimals);

    private string FormatMs(double ms) => PtBr.Number(ms, Math.Max(2, delayDecimals ?? 3));

    private static IReadOnlyList<FilterFamilySlopes> CopyFilters(IReadOnlyList<FilterFamilySlopes> filters)
    {
        if (filters.Count == 0)
        {
            throw new ArgumentException("The device grid needs at least one filter family.", nameof(filters));
        }

        var copy = new FilterFamilySlopes[filters.Count];
        for (int i = 0; i < filters.Count; i++)
        {
            FilterFamilySlopes entry = filters[i] ?? throw new ArgumentException("A filter family is null.", nameof(filters));
            if (!FilterFamilies.Settable.Contains(entry.Family))
            {
                throw new ArgumentException($"A {entry.Family} filter cannot be set on a device grid.", nameof(filters));
            }
            if (copy.Take(i).Any(previous => previous.Family == entry.Family))
            {
                throw new ArgumentException($"The {entry.Family} family is listed twice.", nameof(filters));
            }

            int[] slopes = entry.Slopes.Distinct().Order().ToArray();
            if (slopes.Length == 0 || slopes.Any(slope => !CrossoverFilter.SupportedSlopes(entry.Family).Contains(slope)))
            {
                throw new ArgumentException(
                    $"The {entry.Family} slopes must be a non-empty subset of what the simulator realizes.", nameof(filters));
            }

            copy[i] = new FilterFamilySlopes(entry.Family, Array.AsReadOnly(slopes));
        }

        return Array.AsReadOnly(copy);
    }
}
