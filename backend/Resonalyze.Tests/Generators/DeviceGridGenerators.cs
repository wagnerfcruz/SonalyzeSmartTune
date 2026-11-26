using System.Globalization;
using FsCheck;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tests.Generators;

/// <summary>
/// The facts a generated profile holds, in exact decimals, so a test can work out the grid's answers without the grid's
/// arithmetic. <see cref="DelayStepMs"/> is null when nobody states a delay step and the catalog has none; the grid then
/// steps by the sample period, exactly 1000 / <see cref="SampleRateHz"/> ms. <see cref="StatedFacts"/> are the
/// <see cref="DeviceFactKeys"/> the user stated; every other fact is the catalog's.
/// </summary>
public sealed record DeviceGridSpec(
    string PresetId,
    IReadOnlyList<string> StatedFacts,
    int SampleRateHz,
    decimal? DelayStepMs,
    decimal MaxDelayMs,
    decimal GainMinDb,
    decimal GainMaxDb,
    decimal GainStepDb,
    decimal FrequencyStepHz,
    IReadOnlyList<FilterFamilySlopes> Filters)
{
    /// <summary>The delay step is exactly <see cref="DelayStepNumeratorMs"/> / <see cref="DelayStepDenominator"/> ms.</summary>
    public decimal DelayStepNumeratorMs => DelayStepMs ?? 1000m;

    public int DelayStepDenominator => DelayStepMs is null ? SampleRateHz : 1;

    /// <summary>The step as the profile hands it to the grid.</summary>
    public double DelayStepAsDouble => DelayStepMs is decimal step
        ? DeviceGridGenerators.ToDouble(step)
        : 1000.0 / SampleRateHz;

    /// <summary>The last whole step at or below the ceiling.</summary>
    public int LastDelayTick => (int)Math.Floor(MaxDelayMs * DelayStepDenominator / DelayStepNumeratorMs);

    /// <summary><paramref name="steps"/> delay steps in ms, as a decimal typed into the device would read.</summary>
    public double DelayAtSteps(decimal steps) =>
        DeviceGridGenerators.ToDouble(steps * DelayStepNumeratorMs / DelayStepDenominator);

    /// <summary>The catalog preset with the stated facts as user-provided values.</summary>
    public DeviceProfile BuildProfile()
    {
        ProfileOverrides overrides = ProfileOverrides.Empty;
        foreach (string factKey in StatedFacts)
        {
            object value = factKey switch
            {
                DeviceFactKeys.SampleRateHz => SampleRateHz,
                DeviceFactKeys.DelayStepMs => DeviceGridGenerators.ToDouble(
                    DelayStepMs ?? throw new InvalidOperationException("A stated delay step needs a value.")),
                DeviceFactKeys.MaxDelayMs => DeviceGridGenerators.ToDouble(MaxDelayMs),
                DeviceFactKeys.GainRange => new GainRange(
                    DeviceGridGenerators.ToDouble(GainMinDb),
                    DeviceGridGenerators.ToDouble(GainMaxDb),
                    DeviceGridGenerators.ToDouble(GainStepDb)),
                DeviceFactKeys.CrossoverFrequencyStepHz => DeviceGridGenerators.ToDouble(FrequencyStepHz),
                DeviceFactKeys.FilterGrid => Filters,
                _ => throw new InvalidOperationException($"The generator does not state '{factKey}'.")
            };
            overrides = overrides.With(factKey, value, FactStatus.UserProvided);
        }

        return DeviceProfile.FromPreset(PresetId, overrides);
    }

    public override string ToString()
    {
        string stated = StatedFacts.Count == 0 ? "catalog facts" : "stated " + string.Join(", ", StatedFacts);
        string step = DelayStepMs is decimal decimalStep
            ? Invariant($"{decimalStep} ms")
            : Invariant($"1000/{SampleRateHz} ms (sample period)");
        string filters = string.Join("; ", Filters.Select(entry => $"{entry.Family} {string.Join("/", entry.Slopes)}"));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{PresetId} ({stated}): {SampleRateHz} Hz, delay step {step}, ceiling {MaxDelayMs} ms, " +
            $"gain {GainMinDb}..{GainMaxDb} dB by {GainStepDb} dB, crossover step {FrequencyStepHz} Hz, filters {filters}");
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A generated profile with one delay, gain, crossover frequency and filter to put on its grid.</summary>
public sealed record DeviceGridCase(
    DeviceGridSpec Spec,
    double DelayMs,
    double GainDb,
    double FrequencyHz,
    FilterSetting Filter)
{
    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"{Spec} | delay {DelayMs:R} ms, gain {GainDb:R} dB, frequency {FrequencyHz:R} Hz, " +
        $"filter {Filter.Family} {Filter.SlopeDbPerOctave} dB/oct at {Filter.FrequencyHz:R} Hz");
}

/// <summary>
/// FsCheck generators for device grids. Profiles are the STEG SS-DSP12 or another catalog model, each fact either the
/// catalog's or stated by the user within the bounds the profile accepts. Values mix uniform draws around each range with
/// exact steps, decimal ties halfway between steps, binary noise just off the range ends and values far outside, so the
/// edges of every grid come up in a few hundred runs. Delays stay within what an int tick count holds (±10⁶ ms here).
/// </summary>
public static class DeviceGridGenerators
{
    private const int UniformResolution = 1 << 30;

    // Req. 1.1, 1.2, 1.4 and 1.5: the STEG SS-DSP12 as the catalog ships it.
    private static readonly DeviceGridSpec Steg = new(
        PresetId: "steg-ss-dsp12",
        StatedFacts: [],
        SampleRateHz: 192_000,
        DelayStepMs: 0.01m,
        MaxDelayMs: 20m,
        GainMinDb: -20m,
        GainMaxDb: 0m,
        GainStepDb: 0.5m,
        FrequencyStepHz: 1m,
        Filters:
        [
            new FilterFamilySlopes(CrossoverFilterFamily.Butterworth, [6, 12, 18, 24, 30, 36, 42, 48]),
            new FilterFamilySlopes(CrossoverFilterFamily.LinkwitzRiley, [12, 24, 36, 48]),
            new FilterFamilySlopes(CrossoverFilterFamily.Bessel, [6, 12, 18, 24, 36, 48])
        ]);

    // Models without device facts keep their rate and ceiling and step by the sample period (Req. 1.9, 2.9); their other
    // facts are whatever the catalog resolves.
    private static readonly DeviceGridSpec[] OtherModels = DspProcessorCatalog.Presets
        .Where(preset => preset.Facts is null)
        .Select(preset => CatalogFacts(DeviceProfile.FromPreset(preset.Id)))
        .ToArray();

    private static readonly CrossoverFilterFamily[] SettableFamilies =
        [CrossoverFilterFamily.Butterworth, CrossoverFilterFamily.LinkwitzRiley, CrossoverFilterFamily.Bessel];

    // Steps as a user would type them, within the bounds the profile accepts.
    private static readonly decimal[] DelaySteps = [0.001m, 0.005m, 0.01m, 0.02m, 0.025m, 0.05m, 0.1m, 0.125m, 0.25m, 0.5m, 1m, 2.5m];
    private static readonly decimal[] GainSteps = [0.01m, 0.05m, 0.1m, 0.25m, 0.5m, 1m, 1.5m, 2m, 3m, 6m];
    private static readonly decimal[] FrequencySteps = [0.01m, 0.1m, 0.5m, 1m, 2m, 5m, 10m, 50m, 100m];
    private static readonly decimal[] RoundCeilingsMs = [1m, 5m, 8m, 10m, 12.5m, 20m, 25m, 40m, 50m, 100m, 1000m];

    public static Arbitrary<DeviceGridCase> Cases() =>
        (from spec in Specs()
         from delayMs in Delays(spec)
         from gainDb in Gains(spec)
         from frequencyHz in Frequencies(spec.FrequencyStepHz)
         from filter in Filters(spec)
         select new DeviceGridCase(spec, delayMs, gainDb, frequencyHz, filter))
        .ToArbitrary();

    /// <summary>The double that <paramref name="value"/>, typed as a decimal, reads as.</summary>
    public static double ToDouble(decimal value) =>
        double.Parse(value.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static Gen<DeviceGridSpec> Specs() =>
        from model in Weighted((3, Gen.Constant(Steg)), (1, Gen.Elements(OtherModels)))
        from sampleRate in Stated(Gen.Elements(DspProcessorCatalog.SelectableSampleRatesHz.ToArray()))
        from delayStep in Stated(Gen.Elements(DelaySteps))
        from gain in Stated(GainRanges())
        from frequencyStep in Stated(Gen.Elements(FrequencySteps))
        from filters in Stated(FilterGrids())
        let facts = State(model, sampleRate, delayStep, gain, frequencyStep, filters)
        from ceiling in Stated(Ceilings(facts))
        select ceiling.Stated
            ? facts with { MaxDelayMs = ceiling.Value, StatedFacts = [.. facts.StatedFacts, DeviceFactKeys.MaxDelayMs] }
            : facts;

    private static DeviceGridSpec State(
        DeviceGridSpec model,
        (bool Stated, int Value) sampleRate,
        (bool Stated, decimal Value) delayStep,
        (bool Stated, (decimal MinDb, decimal MaxDb, decimal StepDb) Value) gain,
        (bool Stated, decimal Value) frequencyStep,
        (bool Stated, IReadOnlyList<FilterFamilySlopes> Value) filters)
    {
        var stated = new List<string>();
        DeviceGridSpec spec = model;
        if (sampleRate.Stated)
        {
            spec = spec with { SampleRateHz = sampleRate.Value };
            stated.Add(DeviceFactKeys.SampleRateHz);
        }
        if (delayStep.Stated)
        {
            spec = spec with { DelayStepMs = delayStep.Value };
            stated.Add(DeviceFactKeys.DelayStepMs);
        }
        if (filters.Stated)
        {
            spec = spec with { Filters = filters.Value };
            stated.Add(DeviceFactKeys.FilterGrid);
        }
        if (frequencyStep.Stated)
        {
            spec = spec with { FrequencyStepHz = frequencyStep.Value };
            stated.Add(DeviceFactKeys.CrossoverFrequencyStepHz);
        }
        if (gain.Stated)
        {
            spec = spec with { GainMinDb = gain.Value.MinDb, GainMaxDb = gain.Value.MaxDb, GainStepDb = gain.Value.StepDb };
            stated.Add(DeviceFactKeys.GainRange);
        }

        return spec with { StatedFacts = stated };
    }

    // Cut-only ranges are the common case; the minimum lies on the step or anywhere in [−120, −step] dB.
    private static Gen<(decimal MinDb, decimal MaxDb, decimal StepDb)> GainRanges() =>
        from step in Gen.Elements(GainSteps)
        from max in Weighted((3, Gen.Constant(0m)), (1, Gen.Choose(1, 240).Select(tenths => tenths / 10m)))
        from min in Weighted(
            (2, Gen.Choose(1, (int)Math.Floor(120m / step)).Select(steps => -steps * step)),
            (1, Gen.Choose((int)Math.Ceiling(step * 100m), 12_000).Select(hundredths => -hundredths / 100m)))
        select (min, max, step);

    // A non-empty subset of the settable families, each with a non-empty subset of the slopes the simulator realizes.
    private static Gen<IReadOnlyList<FilterFamilySlopes>> FilterGrids() =>
        from families in Gen.SubListOf(SettableFamilies).Select(list => list.ToArray()).Where(list => list.Length > 0)
        from entries in Gen.Sequence(families.Select(family =>
            Gen.SubListOf(CrossoverFilter.SupportedSlopes(family).ToArray())
                .Select(slopes => slopes.ToArray())
                .Where(slopes => slopes.Length > 0)
                .Select(slopes => new FilterFamilySlopes(family, slopes))))
        select (IReadOnlyList<FilterFamilySlopes>)entries.ToArray();

    // On the grid, typed anywhere to 0.001 ms or a round figure; never below one step.
    private static Gen<decimal> Ceilings(DeviceGridSpec facts)
    {
        var options = new List<(int Weight, Gen<decimal> Values)>
        {
            (1, Gen.Choose(100, 100_000).Select(thousandths => thousandths / 1000m)),
            (1, Gen.Elements(RoundCeilingsMs))
        };
        if (facts.DelayStepMs is decimal step)
        {
            int maxSteps = (int)Math.Min(4000m, Math.Floor(1000m / step));
            options.Add((2, Gen.Choose(1, maxSteps).Select(steps => steps * step)));
        }

        return Weighted(options.ToArray()).Select(ceiling => Math.Max(ceiling, facts.DelayStepMs ?? 0m));
    }

    private static Gen<double> Delays(DeviceGridSpec spec)
    {
        int lastTick = spec.LastDelayTick;
        double step = spec.DelayStepAsDouble;
        double ceiling = ToDouble(spec.MaxDelayMs);
        Gen<int> ticks = Gen.OneOf(Gen.Choose(-3, lastTick + 3), Gen.Choose(-3, 3), Gen.Choose(lastTick - 3, lastTick + 3));

        return Weighted(
            (3, Uniform(-ceiling, 2 * ceiling)),
            (2, ticks.Select(tick => spec.DelayAtSteps(tick))),
            (2, ticks.Select(tick => spec.DelayAtSteps(tick + 0.5m))),
            (2, from end in Gen.Elements(0.0, ceiling)
                from offset in Gen.Elements(-step, -step / 2, -1e-9, 1e-9, step / 2, step)
                select end + offset),
            (1, from thousands in Gen.Choose(-1000, 1000)
                from rest in Uniform(0, 1000)
                select thousands * 1000.0 + rest),
            (1, Gen.Elements(0.0, -0.0, double.Epsilon, -double.Epsilon)));
    }

    private static Gen<double> Gains(DeviceGridSpec spec)
    {
        decimal step = spec.GainStepDb;
        int lowestStep = (int)Math.Ceiling(spec.GainMinDb / step);
        int highestStep = (int)Math.Floor(spec.GainMaxDb / step);
        double min = ToDouble(spec.GainMinDb);
        double max = ToDouble(spec.GainMaxDb);
        double stepDb = ToDouble(step);
        Gen<int> steps = Gen.Choose(lowestStep - 3, highestStep + 3);

        return Weighted(
            (3, Uniform(min - 30, max + 30)),
            (2, steps.Select(k => ToDouble(k * step))),
            (2, steps.Select(k => ToDouble((k + 0.5m) * step))),
            (1, from end in Gen.Elements(min, max)
                from offset in Gen.Elements(-stepDb / 2, -1e-9, 1e-9, stepDb / 2)
                select end + offset),
            (1, from thousands in Gen.Choose(-1000, 1000)
                from rest in Uniform(0, 1000)
                select thousands * 1000.0 + rest),
            (1, Gen.Elements(double.MaxValue, -double.MaxValue, 1e300, -1e300, 0.0, -0.0)));
    }

    private static Gen<double> Frequencies(decimal step)
    {
        Gen<int> steps = Gen.Choose(-100, 100_000);
        return Weighted(
            (3, Uniform(-100, 30_000)),
            (2, steps.Select(k => ToDouble(k * step))),
            (2, steps.Select(k => ToDouble((k + 0.5m) * step))),
            (1, from thousands in Gen.Choose(-1000, 1000)
                from rest in Uniform(0, 1000)
                select thousands * 1000.0 + rest),
            (1, Gen.Elements(0.0, -0.0)));
    }

    // Any family, slopes on and off the simulator's lists, and corners from 20 Hz to 20 kHz that stay on the frequency grid
    // inside (0, Nyquist) at every selectable rate, so only the family and slope decide.
    private static Gen<FilterSetting> Filters(DeviceGridSpec spec) =>
        from family in Gen.Elements(Enum.GetValues<CrossoverFilterFamily>())
        from slope in Weighted((3, Gen.Elements(6, 12, 18, 24, 30, 36, 42, 48)), (1, Gen.Choose(-12, 72)))
        from hundredths in Gen.Choose(2_000, 2_000_000)
        select new FilterSetting(family, slope, ToDouble(Math.Max(hundredths / 100m, spec.FrequencyStepHz)));

    private static DeviceGridSpec CatalogFacts(DeviceProfile catalog) => new(
        PresetId: catalog.PresetId,
        StatedFacts: [],
        SampleRateHz: catalog.SampleRateHz.Value,
        DelayStepMs: catalog.DelayStepMs.Value is double step ? (decimal)step : null,
        MaxDelayMs: (decimal)catalog.MaxDelayMs.Value,
        GainMinDb: (decimal)catalog.OutputGain.Value.MinDb,
        GainMaxDb: (decimal)catalog.OutputGain.Value.MaxDb,
        GainStepDb: (decimal)catalog.OutputGain.Value.StepDb,
        FrequencyStepHz: (decimal)catalog.CrossoverFrequencyStepHz.Value,
        Filters: catalog.FilterGrid.Value);

    private static Gen<(bool Stated, T Value)> Stated<T>(Gen<T> values) =>
        from stated in Gen.Elements(false, true)
        from value in values
        select (stated, value);

    private static Gen<double> Uniform(double low, double high) =>
        Gen.Choose(0, UniformResolution).Select(n => low + (high - low) * n / UniformResolution);

    private static Gen<T> Weighted<T>(params (int Weight, Gen<T> Values)[] options) =>
        Gen.Frequency(options.Select(option => Tuple.Create(option.Weight, option.Values)));
}
