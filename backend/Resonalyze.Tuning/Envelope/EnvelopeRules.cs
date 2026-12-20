namespace Resonalyze.Tuning.Envelope;

/// <summary>
/// The rules that keep the envelope honest (T20): what a supervised test may certify and what it may not. The
/// acceptance rule is stated in code, not in a comment — a peak at the ADC or an acoustic THD reading alone never
/// certifies excursion, temperature or amplifier clipping, because none of them sees the amplifier's output.
/// </summary>
public static class EnvelopeRules
{
    /// <summary>
    /// True when the reading certifies the amplifier's electrical clipping: the trial must have observed clipping at a
    /// step whose instrument really sees the amplifier's output — an oscilloscope or an audio analyzer, or a multimeter
    /// that read a positive RMS voltage across a positive load. A DSP meter reads the digital level, never the load's
    /// voltage, and a step with no voltage reading certifies nothing; neither does an ADC peak or an acoustic THD
    /// reading, which fold the microphone's and the room's distortion into one number.
    /// </summary>
    public static bool CertifiesAmplifierClipping(StepTestTrial? trial)
    {
        if (trial is null)
        {
            return false;
        }

        foreach (StepTestStep step in trial.Steps)
        {
            if (step.ClippingObserved && SeesAmplifierOutput(step))
            {
                return true;
            }
        }

        // A trial that states its onset without listing the steps that produced it is not a reading this rule can
        // check, so it certifies nothing.
        return false;
    }

    /// <summary>
    /// True when the reading certifies the driver's excursion. Excursion is mechanical: neither an ADC peak nor an
    /// acoustic THD reading reaches it, and a compression observed on an electrical step is the amplifier's or the
    /// chain's, not the cone's travel. The method therefore always returns false — stated in code so a caller cannot
    /// pass a compression reading off as an excursion certificate.
    /// </summary>
    public static bool CertifiesExcursion(StepTestTrial? trial) => false;

    /// <summary>
    /// True when the reading certifies the driver's thermal limit: no reading this app takes does. The supervised test
    /// observes compression and clipping, and temperature is never certified by any of them, so the method always
    /// returns false — stated in code so a caller cannot pass a THD reading off as a thermal certificate.
    /// </summary>
    public static bool CertifiesThermalLimit(StepTestTrial? trial) => false;

    /// <summary>
    /// True when the step's instrument really sees the amplifier's output: an oscilloscope or an audio analyzer always
    /// does; a multimeter does when it read a positive RMS voltage across a positive load. A DSP meter reads the digital
    /// level, and a step with no voltage reading has nothing to certify.
    /// </summary>
    public static bool SeesAmplifierOutput(StepTestStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return step.Instrument switch
        {
            StepTestInstrument.Oscilloscope or StepTestInstrument.AudioAnalyzer => true,
            StepTestInstrument.Multimeter =>
                step.RmsVoltage is { } voltage && voltage > 0.0 && double.IsFinite(voltage) &&
                step.LoadOhms is { } load && load > 0.0 && double.IsFinite(load),
            _ => false
        };
    }

    /// <summary>
    /// The channel's envelope from one supervised test (T20): the reserves the test read, the compression and clipping
    /// onsets it observed and the range it covered. Every limit the test did not read stays unknown — a test that
    /// measured nothing certifies nothing.
    /// </summary>
    public static ChannelEnvelope EnvelopeOf(string channelId, StepTestTrial trial)
    {
        ArgumentNullException.ThrowIfNull(trial);

        return new ChannelEnvelope(
            channelId,
            DigitalHeadroomDb: StageLimit.Measured(trial.DigitalHeadroomDb),
            ElectricalHeadroomDb: StageLimit.Measured(trial.ElectricalHeadroomDb),
            MaxGainCeilingDb: StageLimit.Measured(trial.MaxGainCeilingDb),
            CompressionOnsetDb: StageLimit.Measured(trial.ObservedCompressionOnsetDb),
            ClippingOnsetDb: StageLimit.Measured(trial.ObservedClippingOnsetDb),
            TestedRangeDb: StageLimit.Measured(trial.TestedRangeDb));
    }

    /// <summary>
    /// The envelope of every driver the map lists, one per channel id, in the map's order. A channel with a trial takes
    /// the last one, which is the most recent reading. A channel with no trial keeps every limit unknown — except where
    /// the map states a nominal specification, which is reported as <see cref="LimitOrigin.Nominal"/> and never promoted
    /// to measured.
    /// </summary>
    public static OperationalEnvelope EnvelopeOf(GainStageMap map, IReadOnlyList<StepTestTrial> trials)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(trials);

        var byChannel = new Dictionary<string, StepTestTrial>(StringComparer.Ordinal);
        foreach (StepTestTrial trial in trials)
        {
            byChannel[trial.ChannelId] = trial;
        }

        var channels = new List<ChannelEnvelope>(map.Drivers.Count);
        foreach (DriverStage driver in map.Drivers)
        {
            channels.Add(byChannel.TryGetValue(driver.ChannelId, out StepTestTrial? trial)
                ? EnvelopeOf(driver.ChannelId, trial)
                : NominalEnvelopeOf(map, driver));
        }

        return new OperationalEnvelope(Array.AsReadOnly(channels.ToArray()));
    }

    /// <summary>
    /// The envelope of a channel no trial covered, from what the map states about it: the amplifier's gain range gives a
    /// nominal gain ceiling (its highest setting, which is how much gain the chain accepts before the dial runs out).
    /// The driver's nominal power does not give an electrical reserve, because power alone does not state one in dB, so
    /// that limit stays unknown. Every limit the map does not state stays unknown, and nothing here is ever measured.
    /// </summary>
    public static ChannelEnvelope NominalEnvelopeOf(GainStageMap map, DriverStage driver)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(driver);

        // The amplifier that feeds this driver, when the map states one.
        AmplifierStage? amplifier = null;
        foreach (AmplifierStage candidate in map.Amplifiers)
        {
            if (string.Equals(candidate.ChannelId, driver.ChannelId, StringComparison.Ordinal))
            {
                amplifier = candidate;
                break;
            }
        }

        return new ChannelEnvelope(
            driver.ChannelId,
            DigitalHeadroomDb: StageLimit.Unknown,
            ElectricalHeadroomDb: StageLimit.Unknown,
            // The dial's highest setting is the most gain the chain accepts; a nominal figure, never a measured one.
            MaxGainCeilingDb: StageLimit.Nominal(amplifier?.MaxGainDb),
            CompressionOnsetDb: StageLimit.Unknown,
            ClippingOnsetDb: StageLimit.Unknown,
            TestedRangeDb: StageLimit.Unknown);
    }

    /// <summary>
    /// The channels whose supervised trials are invalidated when the gain stage map changes from
    /// <paramref name="previous"/> to <paramref name="next"/> (T20). Purely cosmetic name edits invalidate nothing;
    /// physical changes to a stage invalidate the affected channel and propagate to every channel sharing the
    /// affected physical control or amplifier.
    /// </summary>
    public static IReadOnlySet<string> AffectedChannels(GainStageMap previous, GainStageMap next)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);

        var allChannels = new HashSet<string>(StringComparer.Ordinal);
        foreach (DriverStage driver in previous.Drivers)
        {
            allChannels.Add(driver.ChannelId);
        }

        foreach (DriverStage driver in next.Drivers)
        {
            allChannels.Add(driver.ChannelId);
        }

        if (!SourcePhysicallyEqual(previous.Source, next.Source) ||
            !DspInputsPhysicallyEqual(previous.DspInputs, next.DspInputs))
        {
            return allChannels;
        }

        var affected = new HashSet<string>(StringComparer.Ordinal);

        // Controls added, removed, or physically altered invalidate every channel wired to them in either map.
        var prevControls = previous.Controls.ToDictionary(control => control.ControlId, StringComparer.Ordinal);
        var nextControls = next.Controls.ToDictionary(control => control.ControlId, StringComparer.Ordinal);
        var allControlIds = new HashSet<string>(prevControls.Keys, StringComparer.Ordinal);
        allControlIds.UnionWith(nextControls.Keys);

        foreach (string controlId in allControlIds)
        {
            bool hasPrev = prevControls.TryGetValue(controlId, out GainControl? prevControl);
            bool hasNext = nextControls.TryGetValue(controlId, out GainControl? nextControl);
            if (!hasPrev || !hasNext || !ControlPhysicallyEqual(prevControl!, nextControl!))
            {
                if (prevControl is not null)
                {
                    foreach (string ch in prevControl.ChannelIds)
                    {
                        affected.Add(ch);
                    }
                }

                if (nextControl is not null)
                {
                    foreach (string ch in nextControl.ChannelIds)
                    {
                        affected.Add(ch);
                    }
                }
            }
        }

        var prevDrivers = previous.Drivers.ToDictionary(driver => driver.ChannelId, StringComparer.Ordinal);
        var nextDrivers = next.Drivers.ToDictionary(driver => driver.ChannelId, StringComparer.Ordinal);

        var ampChangedChannels = new HashSet<string>(StringComparer.Ordinal);
        var dspOutChangedChannels = new HashSet<string>(StringComparer.Ordinal);

        foreach (string channelId in allChannels)
        {
            bool hasPrevDriver = prevDrivers.TryGetValue(channelId, out DriverStage? prevDriver);
            bool hasNextDriver = nextDrivers.TryGetValue(channelId, out DriverStage? nextDriver);
            if (!hasPrevDriver || !hasNextDriver || !DriverPhysicallyEqual(prevDriver!, nextDriver!))
            {
                affected.Add(channelId);
            }

            if (!DspOutputsEqualForChannel(previous.DspOutputs, next.DspOutputs, channelId))
            {
                affected.Add(channelId);
                dspOutChangedChannels.Add(channelId);
            }

            if (!AmplifiersEqualForChannel(previous.Amplifiers, next.Amplifiers, channelId))
            {
                affected.Add(channelId);
                ampChangedChannels.Add(channelId);
            }
        }

        // Propagate amplifier changes across shared amplifier controls and shared AmplifierId stages.
        if (ampChangedChannels.Count > 0)
        {
            var changedAmpIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (AmplifierStage amp in previous.Amplifiers)
            {
                if (ampChangedChannels.Contains(amp.ChannelId))
                {
                    changedAmpIds.Add(amp.AmplifierId);
                }
            }

            foreach (AmplifierStage amp in next.Amplifiers)
            {
                if (ampChangedChannels.Contains(amp.ChannelId))
                {
                    changedAmpIds.Add(amp.AmplifierId);
                }
            }

            foreach (AmplifierStage amp in previous.Amplifiers.Concat(next.Amplifiers))
            {
                if (changedAmpIds.Contains(amp.AmplifierId))
                {
                    affected.Add(amp.ChannelId);
                }
            }

            PropagateThroughControls(previous.Controls, ampChangedChannels, GainControlKind.Amplifier, affected);
            PropagateThroughControls(next.Controls, ampChangedChannels, GainControlKind.Amplifier, affected);
        }

        if (dspOutChangedChannels.Count > 0)
        {
            PropagateThroughControls(previous.Controls, dspOutChangedChannels, GainControlKind.DspOutput, affected);
            PropagateThroughControls(next.Controls, dspOutChangedChannels, GainControlKind.DspOutput, affected);
        }

        return affected;
    }

    /// <summary>
    /// Filters <paramref name="trials"/> when the gain stage map changes from <paramref name="previous"/> to
    /// <paramref name="next"/>, dropping trials for removed or physically affected channels while preserving trials
    /// for provably unchanged channels.
    /// </summary>
    public static IReadOnlyList<StepTestTrial> RetainValidTrials(
        GainStageMap? previous,
        GainStageMap? next,
        IReadOnlyList<StepTestTrial> trials)
    {
        ArgumentNullException.ThrowIfNull(trials);
        if (next is null || trials.Count == 0)
        {
            return Array.Empty<StepTestTrial>();
        }

        var nextChannels = new HashSet<string>(
            next.Drivers.Select(driver => driver.ChannelId), StringComparer.Ordinal);
        IReadOnlySet<string> affected = previous is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : AffectedChannels(previous, next);

        var kept = new List<StepTestTrial>(trials.Count);
        foreach (StepTestTrial trial in trials)
        {
            if (nextChannels.Contains(trial.ChannelId) && !affected.Contains(trial.ChannelId))
            {
                kept.Add(trial);
            }
        }

        return Array.AsReadOnly(kept.ToArray());
    }

    /// <summary>
    /// Deterministic SHA-256 fingerprint of the physical parameters of <paramref name="map"/> (ignoring cosmetic
    /// display names and collection order).
    /// </summary>
    public static string MapFingerprint(GainStageMap map)
    {
        ArgumentNullException.ThrowIfNull(map);

        var sb = new System.Text.StringBuilder();
        sb.Append("src:");
        AppendNullableDouble(sb, map.Source.MaxOutputLevelDbu);
        sb.Append('|').Append(map.Source.VolumeControlId ?? string.Empty).Append('\n');

        foreach (DspInputStage input in map.DspInputs
                     .OrderBy(item => item.InputNumber)
                     .ThenBy(item => item.SensitivityDbu ?? double.NegativeInfinity))
        {
            sb.Append("in:").Append(input.InputNumber.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append('|');
            AppendNullableDouble(sb, input.SensitivityDbu);
            sb.Append('\n');
        }

        foreach (DspOutputStage output in map.DspOutputs
                     .OrderBy(item => item.ChannelId, StringComparer.Ordinal)
                     .ThenBy(item => item.OutputNumber))
        {
            sb.Append("out:").Append(output.ChannelId).Append('|')
                .Append(output.OutputNumber.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append('\n');
        }

        foreach (AmplifierStage amp in map.Amplifiers
                     .OrderBy(item => item.ChannelId, StringComparer.Ordinal)
                     .ThenBy(item => item.AmplifierId, StringComparer.Ordinal)
                     .ThenBy(item => item.Bridged)
                     .ThenBy(item => item.NominalPowerW ?? double.NegativeInfinity)
                     .ThenBy(item => item.NominalLoadOhms ?? double.NegativeInfinity)
                     .ThenBy(item => item.MinGainDb ?? double.NegativeInfinity)
                     .ThenBy(item => item.MaxGainDb ?? double.NegativeInfinity))
        {
            sb.Append("amp:").Append(amp.ChannelId).Append('|').Append(amp.AmplifierId).Append('|')
                .Append(amp.Bridged ? '1' : '0').Append('|');
            AppendNullableDouble(sb, amp.NominalPowerW);
            sb.Append('|');
            AppendNullableDouble(sb, amp.NominalLoadOhms);
            sb.Append('|');
            AppendNullableDouble(sb, amp.MinGainDb);
            sb.Append('|');
            AppendNullableDouble(sb, amp.MaxGainDb);
            sb.Append('\n');
        }

        foreach (DriverStage driver in map.Drivers.OrderBy(item => item.ChannelId, StringComparer.Ordinal))
        {
            sb.Append("drv:").Append(driver.ChannelId).Append('|');
            AppendNullableDouble(sb, driver.NominalPowerW);
            sb.Append('|');
            AppendNullableDouble(sb, driver.ImpedanceOhms);
            sb.Append('|');
            AppendNullableDouble(sb, driver.FsHz);
            sb.Append('\n');
        }

        foreach (GainControl control in map.Controls.OrderBy(item => item.ControlId, StringComparer.Ordinal))
        {
            sb.Append("ctl:").Append(control.ControlId).Append('|')
                .Append(((int)control.Kind).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('|');
            foreach (string ch in control.ChannelIds.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal))
            {
                sb.Append(ch).Append(',');
            }

            sb.Append('\n');
        }

        byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void PropagateThroughControls(
        IReadOnlyList<GainControl> controls,
        IReadOnlySet<string> seedChannels,
        GainControlKind kind,
        HashSet<string> affected)
    {
        foreach (GainControl control in controls)
        {
            if (control.Kind != kind)
            {
                continue;
            }

            if (control.ChannelIds.Any(seedChannels.Contains))
            {
                foreach (string ch in control.ChannelIds)
                {
                    affected.Add(ch);
                }
            }
        }
    }

    private static bool SourcePhysicallyEqual(SourceStage a, SourceStage b) =>
        NullableDoubleEqual(a.MaxOutputLevelDbu, b.MaxOutputLevelDbu) &&
        string.Equals(a.VolumeControlId, b.VolumeControlId, StringComparison.Ordinal);

    private static bool DspInputsPhysicallyEqual(IReadOnlyList<DspInputStage> a, IReadOnlyList<DspInputStage> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        DspInputStage[] left = a.OrderBy(item => item.InputNumber)
            .ThenBy(item => item.SensitivityDbu ?? double.NegativeInfinity).ToArray();
        DspInputStage[] right = b.OrderBy(item => item.InputNumber)
            .ThenBy(item => item.SensitivityDbu ?? double.NegativeInfinity).ToArray();

        for (int i = 0; i < left.Length; i++)
        {
            if (left[i].InputNumber != right[i].InputNumber ||
                !NullableDoubleEqual(left[i].SensitivityDbu, right[i].SensitivityDbu))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ControlPhysicallyEqual(GainControl a, GainControl b)
    {
        if (a.Kind != b.Kind)
        {
            return false;
        }

        var left = new HashSet<string>(a.ChannelIds, StringComparer.Ordinal);
        var right = new HashSet<string>(b.ChannelIds, StringComparer.Ordinal);
        return left.SetEquals(right);
    }

    private static bool DriverPhysicallyEqual(DriverStage a, DriverStage b) =>
        NullableDoubleEqual(a.NominalPowerW, b.NominalPowerW) &&
        NullableDoubleEqual(a.ImpedanceOhms, b.ImpedanceOhms) &&
        NullableDoubleEqual(a.FsHz, b.FsHz);

    private static bool DspOutputsEqualForChannel(
        IReadOnlyList<DspOutputStage> a, IReadOnlyList<DspOutputStage> b, string channelId)
    {
        int[] left = a.Where(item => string.Equals(item.ChannelId, channelId, StringComparison.Ordinal))
            .Select(item => item.OutputNumber).OrderBy(n => n).ToArray();
        int[] right = b.Where(item => string.Equals(item.ChannelId, channelId, StringComparison.Ordinal))
            .Select(item => item.OutputNumber).OrderBy(n => n).ToArray();
        return left.SequenceEqual(right);
    }

    private static bool AmplifiersEqualForChannel(
        IReadOnlyList<AmplifierStage> a, IReadOnlyList<AmplifierStage> b, string channelId)
    {
        AmplifierStage[] left = a.Where(item => string.Equals(item.ChannelId, channelId, StringComparison.Ordinal))
            .OrderBy(item => item.AmplifierId, StringComparer.Ordinal)
            .ThenBy(item => item.Bridged)
            .ThenBy(item => item.NominalPowerW ?? double.NegativeInfinity)
            .ThenBy(item => item.NominalLoadOhms ?? double.NegativeInfinity)
            .ThenBy(item => item.MinGainDb ?? double.NegativeInfinity)
            .ThenBy(item => item.MaxGainDb ?? double.NegativeInfinity)
            .ToArray();
        AmplifierStage[] right = b.Where(item => string.Equals(item.ChannelId, channelId, StringComparison.Ordinal))
            .OrderBy(item => item.AmplifierId, StringComparer.Ordinal)
            .ThenBy(item => item.Bridged)
            .ThenBy(item => item.NominalPowerW ?? double.NegativeInfinity)
            .ThenBy(item => item.NominalLoadOhms ?? double.NegativeInfinity)
            .ThenBy(item => item.MinGainDb ?? double.NegativeInfinity)
            .ThenBy(item => item.MaxGainDb ?? double.NegativeInfinity)
            .ToArray();

        if (left.Length != right.Length)
        {
            return false;
        }

        for (int i = 0; i < left.Length; i++)
        {
            if (!string.Equals(left[i].AmplifierId, right[i].AmplifierId, StringComparison.Ordinal) ||
                left[i].Bridged != right[i].Bridged ||
                !NullableDoubleEqual(left[i].NominalPowerW, right[i].NominalPowerW) ||
                !NullableDoubleEqual(left[i].NominalLoadOhms, right[i].NominalLoadOhms) ||
                !NullableDoubleEqual(left[i].MinGainDb, right[i].MinGainDb) ||
                !NullableDoubleEqual(left[i].MaxGainDb, right[i].MaxGainDb))
            {
                return false;
            }
        }

        return true;
    }

    private static bool NullableDoubleEqual(double? a, double? b)
    {
        if (a is null && b is null)
        {
            return true;
        }

        if (a is null || b is null || !double.IsFinite(a.Value) || !double.IsFinite(b.Value))
        {
            return false;
        }

        return Math.Abs(a.Value - b.Value) <= 1e-9;
    }

    private static void AppendNullableDouble(System.Text.StringBuilder sb, double? value)
    {
        if (value is { } number && double.IsFinite(number))
        {
            double normalized = Math.Abs(number) < 1e-12 ? 0.0 : number;
            sb.Append(normalized.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }
        else
        {
            sb.Append("null");
        }
    }
}
