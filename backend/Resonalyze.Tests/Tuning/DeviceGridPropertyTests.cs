using System.Globalization;
using FsCheck.Xunit;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Profiles;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>Property 1 over the profiles of <see cref="DeviceGridGenerators"/>: the STEG SS-DSP12 and the other catalog
/// models, with catalog or stated delay steps, ceilings, rates, gain ranges, crossover steps and filter grids. The
/// expected answers come from the generated facts in exact decimal arithmetic, not from the grid's own.</summary>
public class DeviceGridPropertyTests
{
    // Binary noise in a double quotient stays orders of magnitude below this; a value on the wrong step misses by far more.
    private const double NoiseSteps = 1e-6;

    // 343.2 m/s, shown to 0.01 cm (Req. 2.10).
    private const double CentimetersPerMillisecond = 34.32;
    private const double HalfShownCentimeter = 0.005;

    // Feature: car-audio-alignment-wizard, Property 1: Grade do dispositivo exata e idempotente
    // **Validates: Requirements 1.2, 2.1, 2.2, 2.3, 2.6, 2.7, 2.8**
    [Property(MaxTest = 200, Arbitrary = new[] { typeof(DeviceGridGenerators) })]
    public void Grid_PutsEachValueOnTheNearestDeviceStep_AndQuantizingAgainChangesNothing(DeviceGridCase sample)
    {
        DeviceGrid grid = sample.Spec.BuildProfile().Grid;

        AssertDelay(grid, sample.Spec, sample.DelayMs);
        AssertGain(grid, sample.Spec, sample.GainDb);
        AssertFrequency(grid, sample.Spec.FrequencyStepHz, sample.FrequencyHz, grid.QuantizeFrequencyHz(sample.FrequencyHz));
        AssertFilter(grid, sample.Spec, sample.Filter);
    }

    private static void AssertDelay(DeviceGrid grid, DeviceGridSpec spec, double requestedMs)
    {
        double step = spec.DelayStepAsDouble;
        Assert.Equal(step, grid.DelayStepMs);

        int ticks = grid.ToDelayTicks(requestedMs);
        double delayMs = grid.DelayMs(ticks);

        // A whole number of steps (Req. 2.2): exactly the decimal the device shows when the step has one.
        if (spec.DelayStepMs is decimal decimalStep)
        {
            Assert.Equal(DeviceGridGenerators.ToDouble(ticks * decimalStep), delayMs);
        }
        else
        {
            Assert.True(
                Math.Abs(delayMs - ticks * step) <= NoiseSteps * step,
                $"{ticks} ticks of {R(step)} ms became {R(delayMs)} ms.");
        }

        AssertNearest(requestedMs, delayMs, step, "delay");
        Assert.Equal(ticks, grid.ToDelayTicks(delayMs));

        double cm = grid.DelayCm(ticks);
        Assert.True(
            Math.Abs(cm - delayMs * CentimetersPerMillisecond) <= HalfShownCentimeter + 1e-9 * Math.Abs(cm),
            $"{R(delayMs)} ms is not {R(cm)} cm at 343.2 m/s.");

        // Infeasible exactly when the delay falls outside [0, ceiling], by the distance to the nearest delay the device
        // takes: 0 ms, or the last step at or below the ceiling (the ceiling itself when it is on the grid).
        decimal numeratorMs = spec.DelayStepNumeratorMs;
        int denominator = spec.DelayStepDenominator;
        decimal? excessSteps = null;
        if (ticks < 0)
        {
            excessSteps = -ticks;
        }
        else if (ticks * numeratorMs > spec.MaxDelayMs * denominator)
        {
            excessSteps = ticks - spec.LastDelayTick;
        }

        GridResult<int> check = grid.CheckDelayTicks(ticks);
        if (excessSteps is decimal steps)
        {
            Assert.Equal(GridStatus.Infeasible, check.Status);
            double expectedExcessMs = DeviceGridGenerators.ToDouble(steps * numeratorMs / denominator);
            Assert.True(
                check.ExcessMs is double excessMs && Math.Abs(excessMs - expectedExcessMs) <= NoiseSteps * step,
                $"The excess of {R(delayMs)} ms is {check.ExcessMs?.ToString("R", CultureInfo.InvariantCulture)} ms, " +
                $"not {R(expectedExcessMs)} ms.");
        }
        else
        {
            Assert.Equal(GridStatus.Accepted, check.Status);
        }
    }

    private static void AssertGain(DeviceGrid grid, DeviceGridSpec spec, double requestedDb)
    {
        decimal step = spec.GainStepDb;
        double stepDb = DeviceGridGenerators.ToDouble(step);
        // The range's first and last multiples of the step; a range that tops out at 0 dB is cut only (Req. 1.4).
        decimal lowest = Math.Ceiling(spec.GainMinDb / step) * step;
        decimal highest = Math.Floor(spec.GainMaxDb / step) * step;

        double gainDb = grid.QuantizeGainDb(requestedDb);

        // A whole number of steps within the range, nearest to the value limited to the range (Req. 2.6).
        decimal steps = Math.Round((decimal)(gainDb / stepDb));
        Assert.Equal(DeviceGridGenerators.ToDouble(steps * step), gainDb);
        Assert.InRange(steps * step, lowest, highest);
        double limitedDb = Math.Clamp(
            requestedDb, DeviceGridGenerators.ToDouble(lowest), DeviceGridGenerators.ToDouble(highest));
        AssertNearest(limitedDb, gainDb, stepDb, "gain");

        Assert.Equal(gainDb, grid.QuantizeGainDb(gainDb));
    }

    // Req. 2.7: the nearest whole number of crossover-frequency steps, unchanged by quantizing again.
    private static void AssertFrequency(DeviceGrid grid, decimal step, double requestedHz, double frequencyHz)
    {
        double stepHz = DeviceGridGenerators.ToDouble(step);
        decimal steps = Math.Round((decimal)(frequencyHz / stepHz));
        Assert.Equal(DeviceGridGenerators.ToDouble(steps * step), frequencyHz);
        AssertNearest(requestedHz, frequencyHz, stepHz, "crossover frequency");
        Assert.Equal(frequencyHz, grid.QuantizeFrequencyHz(frequencyHz));
    }

    // Req. 1.2 and 2.8: accepted exactly when the profile's filter grid offers the family with the slope.
    private static void AssertFilter(DeviceGrid grid, DeviceGridSpec spec, FilterSetting filter)
    {
        FilterFamilySlopes? offered = spec.Filters.FirstOrDefault(entry => entry.Family == filter.Family);
        GridResult<FilterSetting> check = grid.CheckFilter(filter);

        if (offered is not null && offered.Slopes.Contains(filter.SlopeDbPerOctave))
        {
            Assert.Equal(GridStatus.Accepted, check.Status);
            Assert.Equal((filter.Family, filter.SlopeDbPerOctave), (check.Value.Family, check.Value.SlopeDbPerOctave));
            AssertFrequency(grid, spec.FrequencyStepHz, filter.FrequencyHz, check.Value.FrequencyHz);
            Assert.Equal(check, grid.CheckFilter(check.Value));
            return;
        }

        // Refused with the reason in Portuguese, naming the family or the slope the profile does not offer.
        Assert.Equal(GridStatus.Rejected, check.Status);
        Assert.Equal(offered is null ? "FILTER_FAMILY_NOT_ON_DEVICE" : "FILTER_SLOPE_NOT_ON_DEVICE", check.Code);
        string message = Assert.IsType<string>(check.Message);
        Assert.Contains(" não ", message);
        Assert.Contains(DisplayName(filter.Family), message);
        if (offered is not null)
        {
            Assert.Contains($"{filter.SlopeDbPerOctave.ToString(CultureInfo.InvariantCulture)} dB/oct", message);
        }
    }

    private static void AssertNearest(double requested, double quantized, double step, string what) =>
        Assert.True(
            Math.Abs(requested - quantized) <= step * (0.5 + NoiseSteps),
            $"The {what} {R(requested)} became {R(quantized)}, more than half a step of {R(step)} away.");

    // The family as the user reads it on the DSP.
    private static string DisplayName(CrossoverFilterFamily family) => family switch
    {
        CrossoverFilterFamily.Butterworth => "Butterworth",
        CrossoverFilterFamily.LinkwitzRiley => "Linkwitz-Riley",
        CrossoverFilterFamily.Bessel => "Bessel",
        CrossoverFilterFamily.Chebyshev => "Chebyshev",
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, null)
    };

    private static string R(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
