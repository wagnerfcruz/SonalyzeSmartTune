using System.Numerics;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The plant of one channel at one microphone point: the cabin's own transfer function, read from the round's raw capture with
/// the declared chain divided out, on the verification's one shared grid. The prediction multiplies it by the applied
/// configuration's chain, so the only thing that moves the predicted sum is a change typed on the DSP (Req. 23.1).
/// </summary>
/// <param name="ChannelId">The channel the plant belongs to.</param>
/// <param name="PointId">The microphone point it was captured at.</param>
/// <param name="Spectrum">The plant on <see cref="TransferReader.Grid"/>; null where the capture has no reading.</param>
public sealed record ChannelPlant(string ChannelId, string PointId, PointSpectrum Spectrum);

/// <summary>
/// The predicted sum of a set of channels under the applied configuration, at one microphone point (Req. 23.1). It carries one
/// spectrum on the verification's shared grid, so a sum of any composition is compared with any measurement bin by bin.
/// </summary>
/// <param name="Spectrum">The sum on <see cref="TransferReader.Grid"/>.</param>
public sealed record PredictedSum(PointSpectrum Spectrum);

/// <summary>
/// Builds the predicted sums the verification compares against (Req. 23.1): each channel's raw plant from the round's own
/// capture, simulated through the chain the applied version dials on the DSP, summed on one shared grid. Nothing here reads a
/// display curve or a junction's window; the prediction and the measurement are read by the same
/// <see cref="TransferReader"/>, so a difference between them is the DSP's and not the reader's.
/// </summary>
public static class SumPredictor
{
    /// <summary>
    /// Reads the plant of every channel the verification needs, at every microphone point the round has a raw capture for. A
    /// capture whose impulse cannot be read is left out and reported in <paramref name="refusals"/>, so a missing plant is
    /// never a zero.
    /// </summary>
    /// <param name="inputs">The round's captures, car and applied version.</param>
    /// <param name="refusals">The reasons the captures that could not be read were left out, in Portuguese.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inputs"/> is null.</exception>
    public static IReadOnlyList<ChannelPlant> Plants(VerificationInputs inputs, ICollection<CaptureIssue>? refusals)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        IReadOnlyList<double> grid = TransferReader.Grid;
        var plants = new List<ChannelPlant>();
        foreach (CaptureDocument capture in inputs.Captures
            .Where(capture => string.Equals(capture.RoundId, inputs.Context.RoundId, StringComparison.Ordinal))
            .Where(capture => capture.Kind == CaptureKind.Acoustic)
            .OrderBy(capture => capture.ChannelId, StringComparer.Ordinal)
            .ThenBy(capture => capture.Id, StringComparer.Ordinal))
        {
            if (!WizardPoints.TryCanonical(capture.PointId, capture.ChannelId, out string pointId) ||
                inputs.RoleOf(capture.ChannelId) is null)
            {
                continue;
            }

            double[] impulse;
            try
            {
                impulse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
            }
            catch (FormatException)
            {
                refusals?.Add(new CaptureIssue(capture.ChannelId, pointId,
                    "O impulso da captura não pôde ser lido.", "INVALID_IMPULSE"));
                continue;
            }

            // The plant is divided by the RAW chain the round was measured under, never the applied one: the capture already
            // carries whatever the DSP played, and dividing that out is what leaves a cabin with no chain in it (Req. 11.6).
            var measured = TransferReader.Read(impulse, capture.SampleRateHz, grid);
            DeclaredChain residual = inputs.Project.ResidualChainFor(
                inputs.Context.RoundId, capture.ChannelId, capture.Id, inputs.Captures);

            PointSpectrum plant = residual.IsTransparent
                ? measured
                : Divide(measured, residual, inputs.Profile);

            plants.Add(new ChannelPlant(capture.ChannelId, pointId, plant));
        }

        return plants;
    }

    /// <summary>
    /// The sum the applied configuration predicts for <paramref name="memberChannelIds"/> at <paramref name="pointId"/>:
    /// every member's plant simulated through its own applied chain and summed bin by bin. Null when no member has a plant at
    /// that point — a sum with no channel in it would be a prediction of nothing.
    /// </summary>
    /// <param name="inputs">The applied channels and the profile the simulation runs at.</param>
    /// <param name="plants">The round's plants, as <see cref="Plants"/> read them.</param>
    /// <param name="memberChannelIds">The channels that play together.</param>
    /// <param name="pointId">The microphone point the sum is predicted at.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PredictedSum? Sum(
        VerificationInputs inputs,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<string> memberChannelIds,
        string pointId)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(plants);
        ArgumentNullException.ThrowIfNull(memberChannelIds);
        ArgumentNullException.ThrowIfNull(pointId);

        // Every applied chain is built once per channel and reused; the simulator itself builds its biquads once per chain.
        var chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal);
        foreach (string channelId in memberChannelIds)
        {
            if (inputs.AppliedConfig(channelId) is { } applied)
            {
                chains[channelId] = ChainOf(applied, inputs.Profile);
            }
        }

        return Sum(inputs.Profile, plants, chains, memberChannelIds, pointId);
    }

    /// <summary>
    /// The same sum, with the chains already built, so a cause search or the A/B leveller can swap one channel's chain and pay
    /// nothing for the others. Every member must have BOTH a chain and a plant at the point; null otherwise. A sum missing one
    /// of its channels is not the sum the microphone recorded — the sub alone is not "sub + MB L" — so it is refused rather than
    /// predicted partially.
    /// </summary>
    /// <param name="profile">The active profile, whose rate and verified laws the simulation runs with.</param>
    /// <param name="plants">The round's plants.</param>
    /// <param name="chains">The chain each member dials, by channel id.</param>
    /// <param name="memberChannelIds">The channels that play together.</param>
    /// <param name="pointId">The microphone point the sum is predicted at.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PredictedSum? Sum(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyDictionary<string, ChannelChain> chains,
        IReadOnlyList<string> memberChannelIds,
        string pointId)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(plants);
        ArgumentNullException.ThrowIfNull(chains);
        ArgumentNullException.ThrowIfNull(memberChannelIds);
        ArgumentNullException.ThrowIfNull(pointId);

        if (memberChannelIds.Count == 0)
        {
            return null;
        }

        PointSpectrum? reference = null;
        Complex?[]? total = null;
        foreach (string channelId in memberChannelIds)
        {
            // Every member must be dialled AND captured at this point. Skipping a missing one would silently predict a
            // different sum — the common mistake the search then "explains" with a phantom cause.
            if (!chains.TryGetValue(channelId, out ChannelChain? maybeChain) || maybeChain is null)
            {
                return null;
            }

            ChannelPlant? plant = plants.FirstOrDefault(candidate =>
                string.Equals(candidate.ChannelId, channelId, StringComparison.Ordinal) &&
                string.Equals(candidate.PointId, pointId, StringComparison.Ordinal));
            if (plant is null)
            {
                return null;
            }

            PointSpectrum simulated = ChainSimulator.Simulate(
                plant.Spectrum, maybeChain, profile.Grid.ProcessorSampleRateHz,
                ChainSimulator.LawFor(profile), ChainSimulator.BesselCornerScaleOf(profile));

            reference ??= simulated;
            total ??= new Complex?[reference.Count];
            for (int i = 0; i < reference.Count; i++)
            {
                if (simulated.Values[i] is not { } value)
                {
                    // A bin any member cannot read makes the sum null there: a prediction the capture has nothing at is never
                    // a zero.
                    total[i] = null;
                    continue;
                }

                total[i] = total[i] is { } running ? running + value : value;
            }
        }

        if (reference is null || total is null)
        {
            return null;
        }

        return new PredictedSum(new PointSpectrum(reference.FrequenciesHz, Array.AsReadOnly(total), reference.SampleRateHz));
    }

    /// <summary>The chain the applied version dials for one channel, with the rotation's reference at its own crossover.</summary>
    /// <param name="config">The channel's applied settings.</param>
    /// <param name="profile">The active profile, whose law the rotation is realized with.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ChannelChain ChainOf(ChannelConfig config, DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(profile);

        // The rotation is stated at the channel's own crossover, the corner it is listed next to on the DSP: a high-pass when
        // the channel has one, otherwise its low-pass (Req. 12.7).
        double referenceHz = config.HighPass?.FrequencyHz ?? config.LowPass?.FrequencyHz ?? 0.0;
        return new ChannelChain(
            HighPass: config.HighPass,
            LowPass: config.LowPass,
            PeqBank: config.PeqBank,
            Invert: config.Invert,
            GainDb: config.GainDb,
            DelayMs: config.DelayMs,
            RotationDegrees: config.RotationDegrees,
            RotationReferenceHz: referenceHz,
            AllPass: config.AllPass);
    }

    /// <summary>
    /// Divides the measured response by the residual chain's own response on the same grid. A bin where the chain is below the
    /// deembedder's floor carries no information and is null, never a ratio of noise (Req. 11.6).
    /// </summary>
    private static PointSpectrum Divide(PointSpectrum measured, DeclaredChain residual, DeviceProfile profile)
    {
        Complex[] chain = ChainDeembedder.ChainResponse(
            measured.FrequenciesHz, residual, profile.Grid.ProcessorSampleRateHz,
            ChainSimulator.BesselCornerScaleOf(profile), ChainSimulator.LawFor(profile));
        double floor = Math.Pow(10.0, ChainDeembedder.FloorDb / 20.0);

        var values = new Complex?[measured.Count];
        for (int i = 0; i < measured.Count; i++)
        {
            if (measured.Values[i] is not { } value || !(chain[i].Magnitude >= floor) || !(chain[i].Magnitude > 0.0))
            {
                continue;
            }

            Complex ratio = value / chain[i];
            values[i] = double.IsFinite(ratio.Real) && double.IsFinite(ratio.Imaginary) ? ratio : null;
        }

        return new PointSpectrum(measured.FrequenciesHz, Array.AsReadOnly(values), measured.SampleRateHz);
    }
}