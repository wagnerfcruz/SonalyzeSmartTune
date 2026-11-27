using Resonalyze.Api.Endpoints;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Api.Services;

/// <summary>
/// Runs the quality gate on a capture the moment it is created — natively or imported (Req. 10.1, 11.5) — so the verdict
/// is stored with the capture and the protocol and the engine read it later without re-evaluating. The driver's band
/// comes from the project's channel; the drift from the earlier repetition of the same channel, point and round; the
/// declared-filters check from the round's configuration version.
/// </summary>
public static class QualityGateRunner
{
    /// <summary>
    /// Evaluates one capture. A REW import carries neither coherence nor levels (Req. 9.8), so those checks come back not
    /// evaluated and never fail it (Req. 10.7).
    /// </summary>
    public static QualityVerdict Evaluate(
        WizardSessionSnapshot snapshot,
        IReadOnlyList<double> impulse,
        int sampleRateHz,
        double[]? coherence,
        double? micPeakDbfs,
        double? loopbackPeakDbfs,
        bool hasLoopbackReference,
        bool? clipping,
        double lowFrequencyHz,
        double highFrequencyHz,
        string? channelId,
        string? pointId,
        string? roundId,
        string? role,
        IReadOnlyList<double>? previousImpulse,
        string? captureId = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(impulse);

        DriverBand band = ResolveBand(snapshot, channelId, role);
        bool? filtersDeclared = snapshot.ConfigVersions
            .FirstOrDefault(version => string.Equals(version.Id, VersionOfRound(snapshot, roundId), StringComparison.Ordinal))
            ?.Channels
            .FirstOrDefault(channel => string.Equals(channel.ChannelId, channelId, StringComparison.Ordinal))
            ?.FiltersDeclared;

        IReadOnlyList<double>? previous = previousImpulse
            ?? FindPreviousImpulse(snapshot, channelId, pointId, roundId, sampleRateHz);

        var evidence = new CaptureEvidence(
            ImpulseResponse: impulse,
            SampleRateHz: sampleRateHz,
            Coherence: coherence,
            MicPeakDbfs: micPeakDbfs,
            LoopbackPeakDbfs: loopbackPeakDbfs,
            HasLoopbackReference: hasLoopbackReference,
            Clipping: clipping,
            LowFrequencyHz: lowFrequencyHz,
            HighFrequencyHz: highFrequencyHz);

        QualityVerdict verdict = QualityGates.Evaluate(
            evidence, new GateContext(Band: band, PreviousRepetition: previous, FiltersDeclared: filtersDeclared));

        // The pair warning is the app's own: it needs both sides of a pair, which the project's channels supply
        // (Req. 10.13). The absolute polarity of each capture is already among the gates' checks (Req. 10.12).
        verdict = AppendPairPolarity(snapshot, verdict, channelId, impulse);

        // A subwoofer capture also answers the forgotten-subsonic question (Req. 11.7), read on the decision magnitude with
        // the chain its round declared already removed.
        return AppendSubsonic(snapshot, verdict, impulse, sampleRateHz, channelId, roundId, lowFrequencyHz, captureId);
    }

    /// <summary>
    /// Adds the left/right polarity warning to a channel's verdict: comparing this channel with the other side of its
    /// pair, as the project's channels and the session's captures of the same round show them (Req. 10.13).
    /// </summary>
    public static QualityVerdict AppendPairPolarity(
        WizardSessionSnapshot snapshot, QualityVerdict verdict, string? channelId, IReadOnlyList<double> impulse)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(verdict);
        ArgumentNullException.ThrowIfNull(impulse);

        ChannelSetup? channel = snapshot.Car.Channels
            .FirstOrDefault(candidate => string.Equals(candidate.ChannelId, channelId, StringComparison.Ordinal));
        if (channel is null || channel.Side == ChannelSide.Mono)
        {
            return verdict;
        }

        ChannelSide otherSide = channel.Side == ChannelSide.Left ? ChannelSide.Right : ChannelSide.Left;
        ChannelSetup? other = snapshot.Car.Channels.FirstOrDefault(candidate =>
            candidate.Role == channel.Role && candidate.Side == otherSide);
        if (other is null)
        {
            return verdict;
        }

        StoredMeasurementRecord? otherCapture = snapshot.Captures
            .Where(candidate => string.Equals(candidate.ChannelId, other.ChannelId, StringComparison.Ordinal))
            .Where(candidate => candidate.Kind == CaptureKind.Acoustic)
            .OrderBy(candidate => candidate.CreatedAtUtc)
            .LastOrDefault();
        if (otherCapture is null)
        {
            return verdict;
        }

        (PolarityEstimate mine, double mineConfidence) =
            QualityGates.EstimatePolarityWithConfidence(impulse);
        (PolarityEstimate theirs, double theirsConfidence) =
            QualityGates.EstimatePolarityWithConfidence(otherCapture.ImpulseResponse);

        QualityCheck pair = PolarityCheck.PairCheck(mine, theirs, mineConfidence, theirsConfidence);

        var checks = new List<QualityCheck>(verdict.Checks.Count + 1);
        checks.AddRange(verdict.Checks);
        checks.Add(pair);

        return new QualityVerdict(QualityGates.Overall(checks), checks);
    }

    /// <summary>
    /// Adds the subsonic check to a subwoofer capture's verdict. A capture of another role, or one whose measured band
    /// yields no magnitude, keeps its verdict as the gates returned it.
    /// </summary>
    public static QualityVerdict AppendSubsonic(
        WizardSessionSnapshot snapshot,
        QualityVerdict verdict,
        IReadOnlyList<double> impulse,
        int sampleRateHz,
        string? channelId,
        string? roundId,
        double lowFrequencyHz,
        string? captureId = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(verdict);
        ArgumentNullException.ThrowIfNull(impulse);

        ChannelSetup? channel = snapshot.Car.Channels
            .FirstOrDefault(candidate => string.Equals(candidate.ChannelId, channelId, StringComparison.Ordinal));
        if (channel?.Role != ChannelRole.Subwoofer)
        {
            return verdict;
        }

        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);

        // Only the RESIDUAL chain is divided out: a stage the capture already compensated (the protective high-pass of the
        // capture path, say) must not be removed a second time (Req. 11.12). The division uses the profile's verified
        // rotation law and Bessel corner scale, so the magnitude is the driver's, not the DSP's (Req. 12.2, 12.7).
        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);
        DeclaredChain declared = string.IsNullOrWhiteSpace(captureId)
            ? project.DeclaredChainFor(roundId, channelId)
            : project.ResidualChainFor(roundId, channelId, captureId, documents);
        Resonalyze.Tuning.Fingerprint.IPhaseRotationLaw? law =
            snapshot.Profile.CanProposeRotation ? ChainSimulator.LawFor(snapshot.Profile) : null;
        double besselScale = ChainSimulator.BesselCornerScaleOf(snapshot.Profile);

        IReadOnlyList<CurveValue> magnitude = SubsonicMagnitude.FromCapture(
            impulse,
            sampleRateHz,
            declared,
            snapshot.Profile.Grid.ProcessorSampleRateHz,
            besselCornerScale: besselScale,
            rotationLaw: law);

        QualityCheck check = ForgottenSubsonicDetector.Check(magnitude, declared, lowFrequencyHz);

        var checks = new List<QualityCheck>(verdict.Checks.Count + 1);
        checks.AddRange(verdict.Checks);
        checks.Add(check);

        return new QualityVerdict(QualityGates.Overall(checks), checks);
    }

    private static DriverBand ResolveBand(WizardSessionSnapshot snapshot, string? channelId, string? role)
    {
        ChannelSetup? channel = snapshot.Car.Channels
            .FirstOrDefault(candidate => string.Equals(candidate.ChannelId, channelId, StringComparison.Ordinal));
        return DriverBand.ForRole(channel?.Role.ToString() ?? role);
    }

    private static string? VersionOfRound(WizardSessionSnapshot snapshot, string? roundId) =>
        snapshot.Rounds
            .FirstOrDefault(round => string.Equals(round.Id, roundId, StringComparison.Ordinal))
            ?.ConfigVersionId;

    private static IReadOnlyList<double>? FindPreviousImpulse(
        WizardSessionSnapshot snapshot, string? channelId, string? pointId, string? roundId, int sampleRateHz)
    {
        if (string.IsNullOrWhiteSpace(channelId) || string.IsNullOrWhiteSpace(pointId) ||
            string.IsNullOrWhiteSpace(roundId))
        {
            return null;
        }

        StoredMeasurementRecord? previous = null;
        foreach (StoredMeasurementRecord candidate in snapshot.Captures)
        {
            if (candidate.SampleRate == sampleRateHz &&
                candidate.Kind == CaptureKind.Acoustic &&
                string.Equals(candidate.RoundId, roundId, StringComparison.Ordinal) &&
                string.Equals(candidate.ChannelId, channelId, StringComparison.Ordinal) &&
                string.Equals(candidate.PointId, pointId, StringComparison.Ordinal) &&
                candidate.ImpulseResponse.Length > 0)
            {
                previous = candidate;
            }
        }

        return previous?.ImpulseResponse;
    }
}
