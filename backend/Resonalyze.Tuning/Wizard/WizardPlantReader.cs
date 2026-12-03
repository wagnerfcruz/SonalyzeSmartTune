using System.Numerics;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Wizard;

/// <summary>One channel's plant per canonical point, the delay it starts from and the filters it runs (Req. 16.1).</summary>
/// <param name="ChannelId">The channel's id.</param>
/// <param name="Channel">The channel's setup.</param>
/// <param name="Config">Its configuration in the round's version; null when the version says nothing about it.</param>
/// <param name="PlantsByPoint">Its plant per canonical point, already de-chained.</param>
public sealed record WizardWay(
    string ChannelId,
    ChannelSetup Channel,
    ChannelConfig? Config,
    IReadOnlyDictionary<string, PointSpectrum> PlantsByPoint)
{
    /// <summary>The channel's own side.</summary>
    public ChannelSide Side => this.Channel.Side;

    /// <summary>The channel's role.</summary>
    public ChannelRole Role => this.Channel.Role;

    /// <summary>Its delay in the round's version, in ms.</summary>
    public double DelayMs => this.Config?.DelayMs ?? 0.0;

    /// <summary>The canonical points it was measured at, in protocol order.</summary>
    public IReadOnlyList<string> Points => this.PlantsByPoint.Keys.OrderBy(point => point, StringComparer.Ordinal).ToArray();
}

/// <summary>
/// Reads the round's plants (Req. 11.6, 13.15, 16.1): one <see cref="WizardWay"/> per front and subwoofer channel, the
/// plant divided by the residual chain, the same reading the junction endpoints perform. A capture that fails a gate, is
/// minimum-phase, is a statistical magnitude, has an unknown PEQ bank or a rotation without a verified law simply does not
/// belong to its way — the blockage list already told the user which captures to redo.
/// </summary>
public static class WizardPlantReader
{
    /// <summary>Reads every channel of the round <paramref name="roles"/> names.</summary>
    /// <param name="project">The project's record.</param>
    /// <param name="documents">The round's capture documents.</param>
    /// <param name="roundId">The round being solved.</param>
    /// <param name="configVersionId">The configuration version the round ran under.</param>
    /// <param name="profile">The device profile.</param>
    /// <param name="roles">The roles to read.</param>
    public static IReadOnlyList<WizardWay> Read(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        string? configVersionId,
        DeviceProfile profile,
        IReadOnlyList<ChannelRole> roles)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(roles);

        var ways = new List<WizardWay>();
        foreach (ChannelSetup channel in project.Car.Channels.OrderBy(channel => channel.ChannelId, StringComparer.Ordinal))
        {
            if (!roles.Contains(channel.Role))
            {
                continue;
            }

            var plants = new Dictionary<string, PointSpectrum>(StringComparer.Ordinal);
            foreach (CaptureDocument capture in documents)
            {
                if (!string.Equals(capture.RoundId, roundId, StringComparison.Ordinal) ||
                    !string.Equals(capture.ChannelId, channel.ChannelId, StringComparison.Ordinal) ||
                    capture.Kind != CaptureKind.Acoustic ||
                    !TryAdmissible(capture) ||
                    !WizardPoints.TryCanonical(capture.PointId, channel.ChannelId, out string point))
                {
                    continue;
                }

                PointSpectrum? plant = ReadDivided(project, documents, roundId, capture, profile, out _);
                if (plant is not null)
                {
                    plants[point] = plant;
                }
            }

            ChannelConfig? config = project.ChannelConfigFor(configVersionId, channel.ChannelId);
            ways.Add(new WizardWay(channel.ChannelId, channel, config, plants));
        }

        return Array.AsReadOnly(ways.ToArray());
    }

    // The capture's own admissibility, the same the junction endpoints apply: no failure, no minimum-phase IR and no
    // statistical magnitude (Req. 13.15).
    private static bool TryAdmissible(CaptureDocument capture)
    {
        if (capture.Quality?.Overall == CheckStatus.Failed || capture.IsMinimumPhase)
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(capture.Quantity) ||
               !capture.Quantity.Contains("MMM", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The plant of <paramref name="capture"/> on the bass decision grid, with its residual declared chain divided out
    /// before the 1/6-octave average, realized with the profile's verified law — the same reader the sub-candidates
    /// endpoint uses. Null when the chain makes the prediction indeterminate.
    /// </summary>
    public static PointSpectrum? ReadDivided(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        CaptureDocument capture,
        DeviceProfile profile,
        out string? reason)
    {
        reason = null;
        try
        {
            double[] impulse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
            var complex = new Complex[impulse.Length];
            for (int i = 0; i < impulse.Length; i++)
            {
                complex[i] = new Complex(impulse[i], 0.0);
            }

            DeclaredChain residual = project.ResidualChainFor(roundId, capture.ChannelId, capture.Id, documents);
            if (residual.ResolvedPeqBank.State == PeqDeclarationState.Unknown)
            {
                reason = $"O banco PEQ do canal '{capture.ChannelId}' não foi declarado.";
                return null;
            }

            double[] grid = JunctionReader.GridOf(JunctionClass.Bass);
            IPhaseRotationLaw law = ChainSimulator.LawFor(profile);
            double besselScale = ChainSimulator.BesselCornerScaleOf(profile);
            Complex[] divisor = residual.IsTransparent
                ? []
                : ChainDeembedder.ChainResponse(
                    grid, residual, profile.Grid.ProcessorSampleRateHz, besselScale, law);

            return JunctionReader.ReadDivided(complex, capture.SampleRateHz, JunctionClass.Bass, divisor);
        }
        catch (FormatException)
        {
            reason = $"A captura '{capture.Id}' não pôde ser lida.";
            return null;
        }
    }
}
