using System.Collections.ObjectModel;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Profiles;

/// <summary>
/// The effective profile of one car's processor: a catalog preset overlaid with the car's <see cref="ProfileOverrides"/>.
/// Catalog values are <see cref="FactStatus.Unverified"/>; <see cref="WithUserValue"/> and <see cref="WithFingerprint"/>
/// return a new profile with one fact stated by the user or verified by the electrical fingerprint. Catalog models
/// without device facts keep the catalog's rate, Q convention and delay ceiling and get generic defaults for the rest.
/// </summary>
public sealed class DeviceProfile
{
    // Generic defaults for catalog models without device facts, all unverified: the STEG's cut-only gain in 0.5 dB steps
    // and 1 Hz crossover steps, filters as far as the simulator goes, polarity, no all-pass and unknown laws.
    private static readonly GainRange GenericGain = new(MinDb: -20.0, MaxDb: 0.0, StepDb: 0.5);
    private static readonly DspDeviceFacts GenericWithPhaseControl = GenericFacts(phaseControl: true);
    private static readonly DspDeviceFacts GenericWithoutPhaseControl = GenericFacts(phaseControl: false);

    private readonly DspProcessorPreset preset;

    private DeviceProfile(DspProcessorPreset preset, ProfileOverrides overrides)
    {
        this.preset = preset;
        Overrides = overrides;
        DspDeviceFacts catalog = preset.Facts
            ?? (preset.PhaseControl ? GenericWithPhaseControl : GenericWithoutPhaseControl);

        SampleRateHz = Resolve(DeviceFactKeys.SampleRateHz, Unverified(preset.SampleRateHz));
        DelayStepMs = Resolve(DeviceFactKeys.DelayStepMs, Unverified(preset.DelayStepMs));
        MaxDelayMs = Resolve(
            DeviceFactKeys.MaxDelayMs, Unverified(preset.MaxDelayMs ?? AutoAlignmentEngine.DefaultMaxDelayMs));
        FilterGrid = Resolve(DeviceFactKeys.FilterGrid, Unverified(CatalogFilterGrid(catalog)));
        CrossoverFrequencyStepHz = Resolve(DeviceFactKeys.CrossoverFrequencyStepHz, catalog.CrossoverFrequencyStepHz);
        Polarity = Resolve(DeviceFactKeys.Polarity, Unverified(catalog.Polarity));
        PhaseRotation = Resolve(DeviceFactKeys.PhaseRotation, Unverified(catalog.PhaseRotation));
        RotationStepDegrees = Resolve(DeviceFactKeys.RotationStepDegrees, catalog.RotationStepDegrees);
        RotationLaw = Resolve(DeviceFactKeys.RotationLaw, catalog.RotationLaw);
        AllPass = Resolve(DeviceFactKeys.AllPass, Unverified(catalog.AllPass));
        AllPassLaw = Resolve(DeviceFactKeys.AllPassLaw, catalog.AllPassLaw);
        OutputGain = Resolve(DeviceFactKeys.GainRange, catalog.OutputGain);
        BesselCornerScale = Resolve(
            DeviceFactKeys.BesselCornerScale, catalog.BesselCornerScale ?? Unverified(1.0));

        Facts = new ReadOnlyDictionary<string, DeviceFact<object?>>(
            new Dictionary<string, DeviceFact<object?>>(StringComparer.Ordinal)
            {
                [DeviceFactKeys.SampleRateHz] = Boxed(SampleRateHz),
                [DeviceFactKeys.DelayStepMs] = Boxed(DelayStepMs),
                [DeviceFactKeys.MaxDelayMs] = Boxed(MaxDelayMs),
                [DeviceFactKeys.FilterGrid] = Boxed(FilterGrid),
                [DeviceFactKeys.CrossoverFrequencyStepHz] = Boxed(CrossoverFrequencyStepHz),
                [DeviceFactKeys.Polarity] = Boxed(Polarity),
                [DeviceFactKeys.PhaseRotation] = Boxed(PhaseRotation),
                [DeviceFactKeys.RotationStepDegrees] = Boxed(RotationStepDegrees),
                [DeviceFactKeys.RotationLaw] = Boxed(RotationLaw),
                [DeviceFactKeys.AllPass] = Boxed(AllPass),
                [DeviceFactKeys.AllPassLaw] = Boxed(AllPassLaw),
                [DeviceFactKeys.GainRange] = Boxed(OutputGain),
                [DeviceFactKeys.BesselCornerScale] = Boxed(BesselCornerScale)
            });

        // Without a stated step the grid keeps the sample-period quantization the engine already uses (Req. 2.9).
        double delayStepMs = DelayStepMs.Value ?? 1000.0 / SampleRateHz.Value;
        if (StepMath.FloorIndex(MaxDelayMs.Value, delayStepMs) < 1)
        {
            throw new ArgumentException(
                $"O passo do delay de saída ({PtBr.Number(delayStepMs)} ms) passa do teto do delay " +
                $"({PtBr.Number(MaxDelayMs.Value)} ms).");
        }

        Grid = new DeviceGrid(
            delayStepMs,
            MaxDelayMs.Value,
            OutputGain.Value,
            CrossoverFrequencyStepHz.Value,
            FilterGrid.Value,
            SampleRateHz.Value);
    }

    /// <summary>Catalog id, e.g. <c>steg-ss-dsp12</c>.</summary>
    public string PresetId => preset.Id;

    public string DisplayName => preset.DisplayName;

    /// <summary>The catalog's; affects exported numbers only.</summary>
    public PeqQConvention QConvention => preset.QConvention;

    /// <summary>The car's layer: what this profile stores in the project.</summary>
    public ProfileOverrides Overrides { get; }

    public DeviceFact<int> SampleRateHz { get; }

    /// <summary>Null when the catalog does not know the step and nobody stated it; <see cref="Grid"/> then steps by the
    /// sample period.</summary>
    public DeviceFact<double?> DelayStepMs { get; }

    public DeviceFact<double> MaxDelayMs { get; }

    public DeviceFact<IReadOnlyList<FilterFamilySlopes>> FilterGrid { get; }

    public DeviceFact<double> CrossoverFrequencyStepHz { get; }

    public DeviceFact<bool> Polarity { get; }

    public DeviceFact<bool> PhaseRotation { get; }

    public DeviceFact<double> RotationStepDegrees { get; }

    public DeviceFact<RotationLawFact?> RotationLaw { get; }

    public DeviceFact<bool> AllPass { get; }

    public DeviceFact<AllPassLawFact?> AllPassLaw { get; }

    public DeviceFact<GainRange> OutputGain { get; }

    /// <summary>The corner a Bessel filter really runs at over the dialled one; 1 until the fingerprint says otherwise
    /// (Req. 12.2).</summary>
    public DeviceFact<double> BesselCornerScale { get; }

    /// <summary>Every fact by <see cref="DeviceFactKeys"/>, in <see cref="DeviceFactKeys.All"/> order, for display and
    /// storage.</summary>
    public IReadOnlyDictionary<string, DeviceFact<object?>> Facts { get; }

    /// <summary>The device states an output-delay step, so recommendations quantize to it rather than the sample period.</summary>
    public bool HasDelayStep => DelayStepMs.Value is not null;

    /// <summary>Phase rotation may be proposed: the device offers the control and its law is verified (Req. 12.7). A
    /// verified law on a device without the control is a contradiction, and a control without a verified law has no
    /// filter behind it.</summary>
    public bool CanProposeRotation =>
        PhaseRotation.Value && RotationLaw is { Status: FactStatus.Verified, Value: not null };

    /// <summary>An all-pass may be proposed: the device offers the control and its law is verified (Req. 12.7).</summary>
    public bool CanProposeAllPass =>
        AllPass.Value && AllPassLaw is { Status: FactStatus.Verified, Value: not null };

    public DeviceGrid Grid { get; }

    /// <param name="presetId">A <see cref="DspProcessorCatalog"/> id, e.g. <c>steg-ss-dsp12</c>.</param>
    /// <param name="overrides">The car's stated and verified facts; none by default.</param>
    /// <exception cref="ArgumentException">An id outside the catalog, or overrides that contradict each other, with the
    /// reason in Portuguese.</exception>
    public static DeviceProfile FromPreset(string presetId, ProfileOverrides? overrides = null)
    {
        DspProcessorPreset preset = DspProcessorCatalog.Preset(presetId)
            ?? throw new ArgumentException(string.IsNullOrWhiteSpace(presetId)
                ? "Escolha um perfil de processador do catálogo."
                : $"O perfil de processador '{presetId}' não está no catálogo.");
        return new DeviceProfile(preset, overrides ?? ProfileOverrides.Empty);
    }

    /// <summary>This profile with <paramref name="factKey"/> set to the value the user read on the device, now
    /// <see cref="FactStatus.UserProvided"/> (Req. 1.6).</summary>
    /// <exception cref="ArgumentException">An unknown key or a value the fact cannot take, with the reason in
    /// Portuguese.</exception>
    public DeviceProfile WithUserValue(string factKey, object value) =>
        new(preset, Overrides.With(factKey, value, FactStatus.UserProvided));

    /// <summary>This profile with <paramref name="factKey"/> set to the value the electrical fingerprint fitted, now
    /// <see cref="FactStatus.Verified"/> with the error of the fit (Req. 1.7).</summary>
    /// <exception cref="ArgumentException">An unknown key, a value the fact cannot take or an invalid fit error, with the
    /// reason in Portuguese.</exception>
    public DeviceProfile WithFingerprint(string factKey, object value, FitError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(preset, Overrides.With(factKey, value, FactStatus.Verified, error));
    }

    private DeviceFact<T> Resolve<T>(string factKey, FactDefault<T> catalog) =>
        Overrides.Facts.TryGetValue(factKey, out DeviceFact<object>? fact)
            ? new DeviceFact<T>((T)fact.Value, fact.Status, fact.Error)
            : new DeviceFact<T>(catalog.Value, catalog.Status);

    private static FactDefault<T> Unverified<T>(T value) => new(value, FactStatus.Unverified);

    private static DeviceFact<object?> Boxed<T>(DeviceFact<T> fact) => new(fact.Value, fact.Status, fact.Error);

    private static IReadOnlyList<FilterFamilySlopes> CatalogFilterGrid(DspDeviceFacts catalog)
    {
        var entries = catalog.FilterGrid
            .Select(entry => new FilterFamilySlopes(entry.Family, entry.Slopes))
            .ToList();
        GridResult<object?> grid = DeviceFactValues.NormalizeFilterGrid(entries, entries);
        return grid.IsAccepted
            ? (IReadOnlyList<FilterFamilySlopes>)grid.Value!
            : throw new InvalidOperationException($"The catalog filter grid is invalid: {grid.Message}");
    }

    // The rotation step is that of the Audiotec-Fischer phase control the app already models for catalog models with
    // phase control. It stays unverified like every generic default and only spaces candidate angles once a rotation
    // law is verified.
    private static DspDeviceFacts GenericFacts(bool phaseControl) => new(
        FilterGrid: FilterFamilies.Settable
            .Select(family => (family, CrossoverFilter.SupportedSlopes(family)))
            .ToArray(),
        Polarity: true,
        PhaseRotation: phaseControl,
        AllPass: false,
        RotationStepDegrees: Unverified(PhaseRotationControl.StepDegrees),
        CrossoverFrequencyStepHz: Unverified(1.0),
        OutputGain: Unverified(GenericGain),
        RotationLaw: Unverified<RotationLawFact?>(null),
        AllPassLaw: Unverified<AllPassLawFact?>(null),
        BesselCornerScale: Unverified(1.0));
}
