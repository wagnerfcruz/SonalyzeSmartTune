using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Api.Services;

public sealed class VirtualChannelDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? MeasurementId { get; set; }
    internal double[]? FullImpulse { get; set; }
    public List<double[]>? Impulse { get; set; }
    public List<double[]>? Coherence { get; set; }
    public int SampleRate { get; set; } = 48000;
    public int ProcessorSampleRate { get; set; } = 48000;

    /// <summary>"Front", "Subwoofer", "Rear", or "Center"</summary>
    public string Zone { get; set; } = "Front";

    /// <summary>"Left", "Right", or "Mono"</summary>
    public string Side { get; set; } = "Left";

    /// <summary>"Subwoofer", "Woofer", "Midbass", "Midrange", "Tweeter"</summary>
    public string Role { get; set; } = "Midbass";

    /// <summary>Optional logical pair key linking Left and Right peers (e.g., "Tweeter", "Midrange", "Midbass", "RearFill").</summary>
    public string? PairKey { get; set; }

    public bool Enabled { get; set; } = true;
    public double DelayMs { get; set; }
    public bool InvertPolarity { get; set; }
    public double GainDb { get; set; }
    public bool DelayLocked { get; set; }
    public bool PolarityLocked { get; set; }

    public double? HighPassHz { get; set; }
    public string HighPassFamily { get; set; } = "LinkwitzRiley";
    public int HighPassSlopeDbOct { get; set; } = 24;
    public double HighPassQ { get; set; } = 0.7071;

    public double? LowPassHz { get; set; }
    public string LowPassFamily { get; set; } = "LinkwitzRiley";
    public int LowPassSlopeDbOct { get; set; } = 24;
    public double LowPassQ { get; set; } = 0.7071;

    public bool AllPassEnabled { get; set; }
    public int AllPassOrder { get; set; } = 2;
    public double AllPassFrequencyHz { get; set; } = 1000;
    public double AllPassQ { get; set; } = 0.7071;

    public double PhaseRotationDegrees { get; set; }
}

public sealed class AutoAlignStudioRequest
{
    public List<VirtualChannelDto> Channels { get; set; } = new();
    public bool TuneBothSides { get; set; } = true;
    public bool RightHandDrive { get; set; } = false;
    public double SceneOffsetMs { get; set; } = 0.0;
    public bool BalanceGains { get; set; } = true;
    public double NearSideCutDb { get; set; } = 0.0;
    public double RearFillOffsetMs { get; set; } = 15.0;
    public double MaxDelayMs { get; set; } = AutoAlignmentEngine.DefaultMaxDelayMs;
    public int SmoothingInverseOctaves { get; set; } = 6;
    public int ProcessorSampleRate { get; set; } = 0;
    public bool QuantizeToDspClock { get; set; } = false;
    public double PhaseStepDegrees { get; set; } = 0;

    /// <summary>Catalog id of the car's processor, e.g. <c>steg-ss-dsp12</c>. With it, the profile's internal rate replaces
    /// <see cref="ProcessorSampleRate"/>, its output-delay ceiling replaces <see cref="MaxDelayMs"/>, delays land on its
    /// delay step when it has one (otherwise <see cref="QuantizeToDspClock"/> applies as before) and delays outside its
    /// range mark the result infeasible. Null or blank keeps the request-driven path unchanged.</summary>
    public string? ProfileId { get; set; }

    /// <summary>The car's stated or verified facts over the preset, keyed by <see cref="DeviceFactKeys"/>; values may be
    /// JSON and unverified entries are ignored. Requires <see cref="ProfileId"/>.</summary>
    public Dictionary<string, DeviceFact<object?>>? ProfileOverrides { get; set; }

    /// <summary>Seats the tune is for; Motorista by default. Recorded in the log and echoed in the response.</summary>
    public ListeningPosition ListeningPosition { get; set; } = ListeningPosition.Driver;
}

public sealed class ChannelAlignmentResultDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Zone { get; set; } = string.Empty;
    public string Side { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string PairKey { get; set; } = string.Empty;

    public double OldDelayMs { get; set; }
    public double NewDelayMs { get; set; }
    public double DelayDeltaMs { get; set; }
    public double NewDelayCm { get; set; }
    public double NewDelaySamples { get; set; }

    public bool OldInvertPolarity { get; set; }
    public bool NewInvertPolarity { get; set; }
    public bool PolarityFlipped { get; set; }

    public double OldGainDb { get; set; }
    public double NewGainDb { get; set; }
    public double? MeasuredBandLevelDb { get; set; }
    public double? GainSpreadDb { get; set; }
    public string? GainConfidence { get; set; }
    public string? GainDetail { get; set; }

    public string DecisionKind { get; set; } = "Search";
    public string? Confidence { get; set; }
    public string DecisionDetail { get; set; } = string.Empty;

    public double BandLowHz { get; set; }
    public double BandHighHz { get; set; }
    public string DetectedPolarity { get; set; } = "Unknown";
}

public sealed class JunctionAnalysisDto
{
    public string Side { get; set; } = string.Empty;
    public string LowerChannelId { get; set; } = string.Empty;
    public string LowerChannelName { get; set; } = string.Empty;
    public string UpperChannelId { get; set; } = string.Empty;
    public string UpperChannelName { get; set; } = string.Empty;
    public double CrossoverHz { get; set; }
    public double BandLowHz { get; set; }
    public double BandHighHz { get; set; }

    // JunctionPhaseAlignment metrics
    public double? PhaseScore { get; set; }
    public double? PhaseAtCrossoverDeg { get; set; }
    public double? PhaseConsistency { get; set; }
    public double? BestExtraDelayMs { get; set; }
    public bool? BestInvert { get; set; }
    public double? BestScore { get; set; }
    public double? OppositePolarityScore { get; set; }
    public double? FitDelayMs { get; set; }
    public double? FitRmsDeg { get; set; }
    public List<double[]> PhaseSweepCurve { get; set; } = new();

    // Coherent sum spectrum metrics
    public double? LossDb { get; set; }
    public double? DipDb { get; set; }
    public double? RippleDb { get; set; }
}

public sealed class ProcessedChannelCurveDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Side { get; set; } = string.Empty;
    public string Zone { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public List<double?[]> Magnitude { get; set; } = new();
    public List<double?[]> Phase { get; set; } = new();
    public List<double?[]> GroupDelay { get; set; } = new();
}

public sealed class AutoAlignStudioResponse
{
    public bool Success { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string EngineLog { get; set; } = string.Empty;

    public List<ChannelAlignmentResultDto> Channels { get; set; } = new();
    public List<JunctionAnalysisDto> JunctionsBefore { get; set; } = new();
    public List<JunctionAnalysisDto> JunctionsAfter { get; set; } = new();

    public double? AverageSumLossBeforeDb { get; set; }
    public double? AverageSumLossAfterDb { get; set; }
    public double? DeepestDipBeforeDb { get; set; }
    public double? DeepestDipAfterDb { get; set; }

    public List<double?[]> SumMagnitudeBefore { get; set; } = new();
    public List<double?[]> SumMagnitudeAfter { get; set; } = new();
    public List<double?[]> SumPhaseBefore { get; set; } = new();
    public List<double?[]> SumPhaseAfter { get; set; } = new();
    public List<double?[]> SumLossCurveBefore { get; set; } = new();
    public List<double?[]> SumLossCurveAfter { get; set; } = new();
    public List<double?[]> LeftSumMagnitudeAfter { get; set; } = new();
    public List<double?[]> RightSumMagnitudeAfter { get; set; } = new();

    public List<ProcessedChannelCurveDto> ChannelCurvesAfter { get; set; } = new();

    /// <summary>The catalog profile the run used; null without one.</summary>
    public string? ProfileId { get; set; }

    public ListeningPosition ListeningPosition { get; set; } = ListeningPosition.Driver;

    /// <summary>False when a delay falls outside the profile's output-delay range (see <see cref="InfeasibleChannels"/>).
    /// Only a profile has a range to check, so this stays true without one.</summary>
    public bool Feasible { get; set; } = true;

    /// <summary>Each channel whose delay the profile's device cannot take, with the excess in ms. When the measured
    /// spread itself is wider than the range, the engine proposes nothing: <see cref="Success"/> is false, the channels
    /// are empty and this names the channel that would need the most delay.</summary>
    public List<DelayInfeasibilityDto> InfeasibleChannels { get; set; } = new();
}

/// <summary>A delay outside [0, ceiling] of the profile: the channel, the delay it needs and by how much it misses the
/// range. <see cref="Code"/> is stable English (DELAY_ABOVE_CEILING or DELAY_BELOW_ZERO); <see cref="Message"/> is the
/// reason in Portuguese.</summary>
public sealed class DelayInfeasibilityDto
{
    public string ChannelId { get; set; } = string.Empty;
    public string ChannelName { get; set; } = string.Empty;
    public double DelayMs { get; set; }
    public double MaxDelayMs { get; set; }
    public double ExcessMs { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

public sealed class AutoSetupCrossoverRequest
{
    public List<VirtualChannelDto> Channels { get; set; } = new();
    public List<string> Families { get; set; } = new() { "LinkwitzRiley", "Butterworth", "Bessel" };
    public double MinCrossoverHz { get; set; } = 20;
    public double MaxCrossoverHz { get; set; } = 20000;
    public bool IndependentSlopes { get; set; } = true;
    public double? SubElevationDb { get; set; }
}

public sealed class ChannelCrossoverProposalDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DetectedDriverType { get; set; } = string.Empty;
    public double DetectedLowHz { get; set; }
    public double DetectedHighHz { get; set; }
    public double DetectedLevelDb { get; set; }

    public string CrossoverKind { get; set; } = "Off";
    public double? HighPassHz { get; set; }
    public string? HighPassFamily { get; set; }
    public int? HighPassSlopeDbOct { get; set; }
    public double? LowPassHz { get; set; }
    public string? LowPassFamily { get; set; }
    public int? LowPassSlopeDbOct { get; set; }
    public double ProposedGainDb { get; set; }
    public bool ProposedInvertPolarity { get; set; }
}

public sealed class AutoSetupCrossoverResponse
{
    public bool Success { get; set; }
    public string Summary { get; set; } = string.Empty;
    public double MagnitudeScore { get; set; }
    public double? AchievabilityPenaltyDb { get; set; }
    public double TotalScore { get; set; }
    public bool IsConventional24 { get; set; }
    public double MeasuredSubElevationDb { get; set; }
    public List<ChannelCrossoverProposalDto> Proposals { get; set; } = new();
}

public sealed class TuneJunctionRequest
{
    public VirtualChannelDto LowerChannel { get; set; } = new();
    public VirtualChannelDto UpperChannel { get; set; } = new();
    public List<string> Families { get; set; } = new() { "LinkwitzRiley", "Butterworth", "Bessel" };
    public double MinCrossoverHz { get; set; } = 40;
    public double MaxCrossoverHz { get; set; } = 8000;
    public bool IndependentSlopes { get; set; } = true;
    public bool SplitCorners { get; set; } = false;
}

public sealed class TuneJunctionResponse
{
    public bool Success { get; set; }
    public bool Changed { get; set; }
    public bool Moves { get; set; }
    public int CandidatesEvaluated { get; set; }
    public double RankingBandLowHz { get; set; }
    public double RankingBandHighHz { get; set; }
    public string Summary { get; set; } = string.Empty;

    public double? CurrentLowPassHz { get; set; }
    public string? CurrentLowPassFamily { get; set; }
    public int? CurrentLowPassSlope { get; set; }
    public double? CurrentHighPassHz { get; set; }
    public string? CurrentHighPassFamily { get; set; }
    public int? CurrentHighPassSlope { get; set; }
    public double CurrentScoreDb { get; set; }
    public double CurrentLossDb { get; set; }
    public double CurrentDipDb { get; set; }

    public double? BestLowPassHz { get; set; }
    public string? BestLowPassFamily { get; set; }
    public int? BestLowPassSlope { get; set; }
    public double? BestHighPassHz { get; set; }
    public string? BestHighPassFamily { get; set; }
    public int? BestHighPassSlope { get; set; }
    public double BestScoreDb { get; set; }
    public double BestLossDb { get; set; }
    public double BestDipDb { get; set; }
    public double? RecommendedUpperExtraDelayMs { get; set; }
    public bool? RecommendedUpperInvert { get; set; }
}

public static class AutoAlignmentService
{
    private const double SpeedOfSoundMetersPerSecond = 343.2;
    private const int BaseSampleRate = 48_000;
    private const int BaseSearchCropLength = 65_536;
    private const int MaxSearchCropLength = 262_144;

    private sealed class RuntimeChannel : IAlignmentChannel
    {
        public required VirtualChannelDto Dto { get; init; }
        public required Complex[] RawImpulseResponse { get; init; }
        public required double[] RawRealImpulseResponse { get; init; }
        public required double[]? RawCoherence { get; init; }
        public required int RawPeakIndex { get; init; }
        public required string PairKey { get; init; }
        public required bool IsMono { get; init; }
        public required bool IsRight { get; init; }
        public required string NormalizedZone { get; init; }

        public string Name => Dto.Name;
        public int SampleRate => Dto.SampleRate > 0 ? Dto.SampleRate : 48000;
        public int ProcessorSampleRate => Dto.ProcessorSampleRate > 0 ? Dto.ProcessorSampleRate : SampleRate;

        // Mutable working state during multi-stage alignment
        public double WorkingDelayMs { get; set; }
        public bool WorkingInvertPolarity { get; set; }
        public double WorkingGainDb { get; set; }
    }

    public static AutoAlignStudioResponse RunAutoAlign(AutoAlignStudioRequest request) =>
        RunAutoAlign(request, ResolveProfile(request));

    internal static AutoAlignStudioResponse RunAutoAlign(AutoAlignStudioRequest request, DeviceProfile? profile)
    {
        var log = new StringBuilder();
        ListeningPosition listeningPosition = RequireListeningPosition(request.ListeningPosition);
        try
        {
            return RunAutoAlignCore(request, profile, listeningPosition, log);
        }
        catch (DelayRangeExceededException refusal) when (profile is not null)
        {
            // The measured spread is wider than the device's output-delay range: no proposal fits and none is clamped.
            return RefusedAlignmentResponse(refusal, profile, listeningPosition, log);
        }
    }

    private static AutoAlignStudioResponse RunAutoAlignCore(
        AutoAlignStudioRequest request,
        DeviceProfile? profile,
        ListeningPosition listeningPosition,
        StringBuilder log)
    {
        var enabledDtos = request.Channels.Where(c => c.Enabled).ToList();
        if (enabledDtos.Count == 0)
        {
            throw new ArgumentException("Pelo menos um canal habilitado é necessário para o alinhamento.");
        }

        ApplyProcessorSampleRate(enabledDtos, request, profile);
        // Only the output delay aligns (Req. 1.8): with a profile, its ceiling bounds every search pass (Req. 2.4).
        double maxDelayMs = profile?.Grid.MaxDelayMs ?? request.MaxDelayMs;
        AppendSetupHeader(log, profile, listeningPosition, request.QuantizeToDspClock);
        if (request.PhaseStepDegrees > 0)
        {
            double stepDeg = request.PhaseStepDegrees;
            foreach (var dto in enabledDtos)
            {
                if (dto.PhaseRotationDegrees > 0)
                {
                    dto.PhaseRotationDegrees = Math.Clamp(Math.Round(dto.PhaseRotationDegrees / stepDeg) * stepDeg, 0, 180);
                }
            }
        }

        List<RuntimeChannel> runtimeChannels = ResolveRuntimeChannels(enabledDtos);

        // Snapshot BEFORE state
        var beforeSnapshots = BuildSnapshots(runtimeChannels, overrides: null);
        var beforeJunctions = EvaluateAllJunctions(runtimeChannels, beforeSnapshots);
        (double minWindowHz, double maxWindowHz) = GetCrossoverWindow(runtimeChannels);
        var beforeCurves = BuildSystemCurves(
            runtimeChannels,
            beforeSnapshots,
            minWindowHz,
            maxWindowHz,
            request.SmoothingInverseOctaves);

        // Separate Front/Subwoofer stage vs Rear and Center stages (matching Resonalyze VirtualCrossoverAlignmentStages)
        var frontChannels = runtimeChannels
            .Where(c => c.NormalizedZone == "Front")
            .ToList();
        var rearChannels = runtimeChannels
            .Where(c => c.NormalizedZone == "Rear")
            .ToList();
        var centerChannels = runtimeChannels
            .Where(c => c.NormalizedZone == "Center")
            .ToList();

        var decisions = new Dictionary<IAlignmentChannel, AlignmentDecision>();
        var lockedDelays = runtimeChannels
            .Where(c => c.Dto.DelayLocked)
            .ToDictionary(
                c => (IAlignmentChannel)c,
                c => c.WorkingDelayMs);
        var lockedPolarities = runtimeChannels
            .Where(c => c.Dto.PolarityLocked)
            .ToDictionary(
                c => (IAlignmentChannel)c,
                c => c.WorkingInvertPolarity);

        AlignmentReprocessor reprocess = CreateReprocessor(runtimeChannels);

        // 1. Align Front Stage (including Subwoofer as Mono Front member, exactly as upstream Resonalyze)
        var frontLeft = frontChannels.Where(c => !c.IsRight || c.IsMono).ToList();
        var frontRight = frontChannels.Where(c => c.IsRight || c.IsMono).ToList();
        bool hasStereoFront = request.TuneBothSides &&
            frontChannels.Any(c => !c.IsRight && !c.IsMono) &&
            frontChannels.Any(c => c.IsRight && !c.IsMono);

        if (hasStereoFront && frontLeft.Count >= 1 && frontRight.Count >= 1)
        {
            var initialSnapshots = reprocess(new Dictionary<IAlignmentChannel, AlignmentOverride>());
            var snapByChannel = initialSnapshots.ToDictionary(s => s.Channel);

            // Reference side is Left in LHD, Right in RHD
            var refSideChannels = (request.RightHandDrive ? frontRight : frontLeft)
                .OrderBy(BandCenterHz)
                .ToList();
            var farSideChannels = (request.RightHandDrive ? frontLeft : frontRight)
                .OrderBy(BandCenterHz)
                .ToList();

            var refSnapshots = refSideChannels.Select(c => snapByChannel[c]).ToList();
            var farSnapshots = farSideChannels.Select(c => snapByChannel[c]).ToList();

            var refJunctions = BuildAdjacentJunctions(refSideChannels, snapByChannel);
            var farJunctions = BuildAdjacentJunctions(farSideChannels, snapByChannel);
            var monos = frontChannels.Where(c => c.IsMono).Cast<IAlignmentChannel>().ToList();

            // Build stereo pair links (matching pair keys between reference and far side)
            var stereoPairs = BuildStereoPairs(refSideChannels, farSideChannels);
            if (stereoPairs.Count > 0)
            {
                var bridge = ChooseBridgePair(stereoPairs);
                var pairLinks = stereoPairs
                    .Where(p => p != bridge)
                    .Select(p => new StereoPairLink(p.Ref, p.Far, p.BandLowHz, p.BandHighHz))
                    .ToList();

                var stereoPlan = new StereoAlignmentPlan(
                    refSnapshots,
                    refJunctions,
                    farSnapshots,
                    farJunctions,
                    monos,
                    bridge.Ref,
                    bridge.Far,
                    bridge.BandLowHz,
                    bridge.BandHighHz,
                    request.SceneOffsetMs,
                    pairLinks);

                var stereoOverrides = new Dictionary<IAlignmentChannel, AlignmentOverride>();
                var stereoDecisions = new Dictionary<IAlignmentChannel, AlignmentDecision>();
                AutoAlignmentEngine.ComputeStereo(
                    stereoPlan,
                    reprocess,
                    stereoOverrides,
                    log,
                    stereoDecisions,
                    maxDelayMs);

                foreach (var kv in stereoOverrides)
                {
                    if (kv.Key is RuntimeChannel rc)
                    {
                        rc.WorkingDelayMs = lockedDelays.TryGetValue(rc, out var lockedDelay) ? lockedDelay : kv.Value.DelayMs;
                        rc.WorkingInvertPolarity = lockedPolarities.TryGetValue(rc, out var lockedPol) ? lockedPol : kv.Value.InvertPolarity;
                    }
                }
                foreach (var kv in stereoDecisions)
                {
                    decisions[kv.Key] = kv.Value;
                }
            }
            else
            {
                RunSingleSideFront(frontChannels, reprocess, log, lockedDelays, lockedPolarities, maxDelayMs, decisions);
            }
        }
        else if (frontChannels.Count >= 2)
        {
            RunSingleSideFront(frontChannels, reprocess, log, lockedDelays, lockedPolarities, maxDelayMs, decisions);
        }

        // 2. Stage 2 & 3: Rear Fill (with Haas precedence offset) & Center speaker placement
        if (rearChannels.Count > 0 || centerChannels.Count > 0)
        {
            SettleAuxiliaryStages(
                runtimeChannels,
                frontChannels,
                rearChannels,
                centerChannels,
                reprocess,
                request,
                maxDelayMs,
                lockedDelays,
                lockedPolarities,
                decisions,
                log);
        }

        // 3. Gain Balance (cut-only 1/f-weighted band power + L/R near-side cut)
        var gainResultsByChannel = new Dictionary<IAlignmentChannel, GainBalanceResult>();
        if (request.BalanceGains)
        {
            var currentOverrides = runtimeChannels.ToDictionary(
                c => (IAlignmentChannel)c,
                c => new AlignmentOverride(c.WorkingDelayMs, c.WorkingInvertPolarity));
            var alignedSnapshots = reprocess(currentOverrides).ToDictionary(s => s.Channel);

            // Only balance Front & Subwoofer channels (or all non-Rear channels)
            var gainInputs = new List<GainBalanceInput>();
            foreach (var rc in runtimeChannels.Where(c => c.NormalizedZone != "Rear"))
            {
                (double lowHz, double highHz) = GetChannelBand(rc);
                RuntimeChannel? leftPeer = null;
                if (rc.IsRight && !rc.IsMono)
                {
                    leftPeer = runtimeChannels.FirstOrDefault(
                        p => !p.IsRight && !p.IsMono && p.PairKey == rc.PairKey && p.NormalizedZone == rc.NormalizedZone);
                }

                bool hasCrossover = rc.Dto.HighPassHz.HasValue || rc.Dto.LowPassHz.HasValue;
                gainInputs.Add(new GainBalanceInput(
                    rc,
                    alignedSnapshots[rc].ImpulseResponse,
                    rc.SampleRate,
                    rc.WorkingGainDb,
                    lowHz,
                    highHz,
                    hasCrossover,
                    rc.IsMono,
                    rc.IsRight && !rc.IsMono,
                    leftPeer));
            }

            if (gainInputs.Count > 0)
            {
                log.AppendLine();
                double signedNearSideCut = request.RightHandDrive ? request.NearSideCutDb : -request.NearSideCutDb;
                var gainResults = GainBalanceEngine.Compute(gainInputs, signedNearSideCut, log);
                foreach (var gr in gainResults)
                {
                    gainResultsByChannel[gr.Channel] = gr;
                    if (gr.Adjusted && gr.Channel is RuntimeChannel rc)
                    {
                        rc.WorkingGainDb = gr.ProposedGainDb;
                    }
                }
            }
        }

        // A profile with a delay step puts every delay on the device grid; otherwise the optional hardware DSP sample clock
        // quantization (48 kHz / 96 kHz / 192 kHz) applies as before (Req. 2.9).
        if (profile is { HasDelayStep: true })
        {
            QuantizeToDeviceGrid(runtimeChannels, profile.Grid, lockedDelays, log);
        }
        else if (request.QuantizeToDspClock)
        {
            log.AppendLine();
            log.AppendLine("── Quantização para o Clock Interno do DSP ──");
            foreach (var rc in runtimeChannels)
            {
                if (lockedDelays.ContainsKey(rc))
                {
                    continue;
                }
                int procRate = rc.ProcessorSampleRate;
                double stepMs = 1000.0 / procRate;
                double quantizedMs = Math.Round(rc.WorkingDelayMs / stepMs) * stepMs;
                log.AppendLine(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "  {0}: {1:0.000} ms -> {2:0.000} ms ({3:0} samples @ {4} Hz, passo {5:0.0000} ms)",
                        rc.Dto.Name,
                        rc.WorkingDelayMs,
                        quantizedMs,
                        Math.Round(rc.WorkingDelayMs / stepMs),
                        procRate,
                        stepMs));
                rc.WorkingDelayMs = quantizedMs;
            }
        }

        List<DelayInfeasibilityDto> infeasible = CheckDelayRange(runtimeChannels, profile, log);

        // 4. Snapshot AFTER state (with new delays, polarities, and gains)
        var afterSnapshots = BuildSnapshots(runtimeChannels, overrides: null);
        var afterJunctions = EvaluateAllJunctions(runtimeChannels, afterSnapshots);
        var afterCurves = BuildSystemCurves(
            runtimeChannels,
            afterSnapshots,
            minWindowHz,
            maxWindowHz,
            request.SmoothingInverseOctaves);

        var channelDtos = new List<ChannelAlignmentResultDto>(runtimeChannels.Count);
        foreach (var rc in runtimeChannels)
        {
            (double lowHz, double highHz) = GetChannelBand(rc);
            decisions.TryGetValue(rc, out var decision);
            gainResultsByChannel.TryGetValue(rc, out var gainResult);

            double newDelayMs = Math.Round(rc.WorkingDelayMs, 4);
            double oldDelayMs = Math.Round(rc.Dto.DelayMs, 4);
            double delayCm = DelayCm(newDelayMs, profile);
            double delaySamples = Math.Round((newDelayMs / 1000.0) * rc.ProcessorSampleRate, 2);

            var polarityEst = VirtualCrossoverAnalysis.EstimatePolarity(rc.RawImpulseResponse);

            channelDtos.Add(new ChannelAlignmentResultDto
            {
                Id = rc.Dto.Id,
                Name = rc.Dto.Name,
                Zone = rc.Dto.Zone,
                Side = rc.Dto.Side,
                Role = rc.Dto.Role,
                PairKey = rc.PairKey,
                OldDelayMs = oldDelayMs,
                NewDelayMs = newDelayMs,
                DelayDeltaMs = Math.Round(newDelayMs - oldDelayMs, 3),
                NewDelayCm = delayCm,
                NewDelaySamples = delaySamples,
                OldInvertPolarity = rc.Dto.InvertPolarity,
                NewInvertPolarity = rc.WorkingInvertPolarity,
                PolarityFlipped = rc.WorkingInvertPolarity != rc.Dto.InvertPolarity,
                OldGainDb = Math.Round(rc.Dto.GainDb, 2),
                NewGainDb = Math.Round(rc.WorkingGainDb, 2),
                MeasuredBandLevelDb = gainResult != null && double.IsFinite(gainResult.LevelDb)
                    ? Math.Round(gainResult.LevelDb, 2)
                    : null,
                GainSpreadDb = gainResult != null && double.IsFinite(gainResult.SpreadDb)
                    ? Math.Round(gainResult.SpreadDb, 2)
                    : null,
                GainConfidence = gainResult?.Confidence?.ToString(),
                GainDetail = gainResult?.Detail,
                DecisionKind = decision?.Kind.ToString() ?? "Reference",
                Confidence = decision?.Confidence?.ToString(),
                DecisionDetail = decision?.Detail ?? "Fixed reference channel (0.00 ms)",
                BandLowHz = Math.Round(lowHz, 1),
                BandHighHz = Math.Round(highHz, 1),
                DetectedPolarity = polarityEst.ToString()
            });
        }

        string summary = BuildExecutiveSummary(
            channelDtos,
            beforeCurves.AverageSumLossDb,
            afterCurves.AverageSumLossDb,
            afterJunctions);
        if (infeasible.Count > 0)
        {
            summary = $"{InfeasibleSummary(profile!, infeasible)} {summary}";
        }

        return new AutoAlignStudioResponse
        {
            Success = true,
            Summary = summary,
            EngineLog = log.ToString(),
            Channels = channelDtos,
            JunctionsBefore = beforeJunctions,
            JunctionsAfter = afterJunctions,
            AverageSumLossBeforeDb = beforeCurves.AverageSumLossDb,
            AverageSumLossAfterDb = afterCurves.AverageSumLossDb,
            DeepestDipBeforeDb = beforeCurves.DeepestDipDb,
            DeepestDipAfterDb = afterCurves.DeepestDipDb,
            SumMagnitudeBefore = beforeCurves.SumMagnitude,
            SumMagnitudeAfter = afterCurves.SumMagnitude,
            SumPhaseBefore = beforeCurves.SumPhase,
            SumPhaseAfter = afterCurves.SumPhase,
            SumLossCurveBefore = beforeCurves.SumLossCurve,
            SumLossCurveAfter = afterCurves.SumLossCurve,
            LeftSumMagnitudeAfter = afterCurves.LeftSumMagnitude,
            RightSumMagnitudeAfter = afterCurves.RightSumMagnitude,
            ChannelCurvesAfter = afterCurves.ChannelCurves,
            ProfileId = profile?.PresetId,
            ListeningPosition = listeningPosition,
            Feasible = infeasible.Count == 0,
            InfeasibleChannels = infeasible
        };
    }

    public static AutoAlignStudioResponse SimulateCurrentState(AutoAlignStudioRequest request)
    {
        var enabledDtos = request.Channels.Where(c => c.Enabled).ToList();
        if (enabledDtos.Count == 0)
        {
            throw new ArgumentException("Pelo menos um canal habilitado é necessário.");
        }

        DeviceProfile? profile = ResolveProfile(request);
        ListeningPosition listeningPosition = RequireListeningPosition(request.ListeningPosition);
        ApplyProcessorSampleRate(enabledDtos, request, profile);
        if (request.PhaseStepDegrees > 0)
        {
            double stepDeg = request.PhaseStepDegrees;
            foreach (var dto in enabledDtos)
            {
                if (dto.PhaseRotationDegrees > 0)
                {
                    dto.PhaseRotationDegrees = Math.Clamp(Math.Round(dto.PhaseRotationDegrees / stepDeg) * stepDeg, 0, 180);
                }
            }
        }

        List<RuntimeChannel> runtimeChannels = ResolveRuntimeChannels(enabledDtos);
        if (profile is { HasDelayStep: true })
        {
            // The device holds only whole steps, so the simulation plays the delays it would hold.
            DeviceGrid grid = profile.Grid;
            foreach (var rc in runtimeChannels)
            {
                rc.WorkingDelayMs = grid.DelayMs(grid.ToDelayTicks(rc.WorkingDelayMs));
            }
        }
        else if (request.QuantizeToDspClock)
        {
            foreach (var rc in runtimeChannels)
            {
                double stepMs = 1000.0 / rc.ProcessorSampleRate;
                rc.WorkingDelayMs = Math.Round(rc.WorkingDelayMs / stepMs) * stepMs;
            }
        }
        List<DelayInfeasibilityDto> infeasible = CheckDelayRange(runtimeChannels, profile, log: null);
        var snapshots = BuildSnapshots(runtimeChannels, overrides: null);
        var junctions = EvaluateAllJunctions(runtimeChannels, snapshots);
        (double minWindowHz, double maxWindowHz) = GetCrossoverWindow(runtimeChannels);
        var curves = BuildSystemCurves(
            runtimeChannels,
            snapshots,
            minWindowHz,
            maxWindowHz,
            request.SmoothingInverseOctaves);

        var channelDtos = runtimeChannels.Select(rc =>
        {
            (double lowHz, double highHz) = GetChannelBand(rc);
            double delayMs = Math.Round(rc.WorkingDelayMs, 4);
            return new ChannelAlignmentResultDto
            {
                Id = rc.Dto.Id,
                Name = rc.Dto.Name,
                Zone = rc.Dto.Zone,
                Side = rc.Dto.Side,
                Role = rc.Dto.Role,
                PairKey = rc.PairKey,
                OldDelayMs = delayMs,
                NewDelayMs = delayMs,
                DelayDeltaMs = 0,
                NewDelayCm = DelayCm(delayMs, profile),
                NewDelaySamples = Math.Round((delayMs / 1000.0) * rc.ProcessorSampleRate, 2),
                OldInvertPolarity = rc.WorkingInvertPolarity,
                NewInvertPolarity = rc.WorkingInvertPolarity,
                PolarityFlipped = false,
                OldGainDb = Math.Round(rc.WorkingGainDb, 2),
                NewGainDb = Math.Round(rc.WorkingGainDb, 2),
                DecisionKind = "Simulated",
                DecisionDetail = "Estado atual da cadeia DSP simulada.",
                BandLowHz = Math.Round(lowHz, 1),
                BandHighHz = Math.Round(highHz, 1),
                DetectedPolarity = VirtualCrossoverAnalysis.EstimatePolarity(rc.RawImpulseResponse).ToString()
            };
        }).ToList();

        string summary = $"Simulação em tempo real concluída ({runtimeChannels.Count} canais ativos, perda média de soma: {curves.AverageSumLossDb?.ToString("0.00", CultureInfo.InvariantCulture) ?? "0.00"} dB).";
        if (infeasible.Count > 0)
        {
            summary = $"{InfeasibleSummary(profile!, infeasible)} {summary}";
        }

        return new AutoAlignStudioResponse
        {
            Success = true,
            Summary = summary,
            EngineLog = "Simulação direta da cadeia DSP (ApplyChain + JunctionPhaseSpectra + SumLossCurve).",
            Channels = channelDtos,
            JunctionsBefore = junctions,
            JunctionsAfter = junctions,
            AverageSumLossBeforeDb = curves.AverageSumLossDb,
            AverageSumLossAfterDb = curves.AverageSumLossDb,
            DeepestDipBeforeDb = curves.DeepestDipDb,
            DeepestDipAfterDb = curves.DeepestDipDb,
            SumMagnitudeBefore = curves.SumMagnitude,
            SumMagnitudeAfter = curves.SumMagnitude,
            SumPhaseBefore = curves.SumPhase,
            SumPhaseAfter = curves.SumPhase,
            SumLossCurveBefore = curves.SumLossCurve,
            SumLossCurveAfter = curves.SumLossCurve,
            LeftSumMagnitudeAfter = curves.LeftSumMagnitude,
            RightSumMagnitudeAfter = curves.RightSumMagnitude,
            ChannelCurvesAfter = curves.ChannelCurves,
            ProfileId = profile?.PresetId,
            ListeningPosition = listeningPosition,
            Feasible = infeasible.Count == 0,
            InfeasibleChannels = infeasible
        };
    }

    public static AutoSetupCrossoverResponse RunAutoSetupCrossovers(AutoSetupCrossoverRequest request)
    {
        var enabledDtos = request.Channels.Where(c => c.Enabled).ToList();
        if (enabledDtos.Count == 0)
        {
            throw new ArgumentException("Pelo menos um canal habilitado é necessário.");
        }

        List<RuntimeChannel> runtimeChannels = ResolveRuntimeChannels(enabledDtos);
        var families = ParseFamilies(request.Families);
        double sampleRate = runtimeChannels[0].SampleRate;
        double processorRate = runtimeChannels[0].ProcessorSampleRate;

        var options = new CrossoverAutoSetupOptions(
            families,
            Math.Max(20, request.MinCrossoverHz),
            Math.Min(20_000, request.MaxCrossoverHz),
            request.IndependentSlopes,
            sampleRate,
            processorRate,
            request.SubElevationDb);

        // Compute FDW-8 psychoacoustic magnitude curves per channel (matching VirtualCrossoverAutoSetup.ReadChannels)
        var fdwOptions = new FrequencyResponseOptions
        {
            SmoothingInverseOctaves = SpectrumSmoothing.PsychoacousticCode,
            MagnitudeWindowMode = PhaseWindowMode.FrequencyDependent,
            MagnitudeFdwCycles = 8
        };
        int sr = (int)Math.Round(sampleRate);
        (fdwOptions.Window, fdwOptions.LeftTukeyWindow, fdwOptions.RightTukeyWindow) =
            FrequencyResponseOptions.TrimGateToFft(
                (int)Math.Round(2.0 / 1000.0 * sr),
                (int)Math.Round(180.0 / 1000.0 * sr),
                (int)Math.Round(20.0 / 1000.0 * sr));

        var channelEstimates = new Dictionary<RuntimeChannel, (IReadOnlyList<SignalPoint> Curve, IReadOnlyList<double>? Coherence, DriverBandEstimate Band, DriverType DriverType)>();
        foreach (var rc in runtimeChannels)
        {
            var dominant = TransferIrDiagnostics.DetectDominantBand(rc.RawRealImpulseResponse, rc.SampleRate);
            var curve = DataHelper.GetPrimarySpectrum(
                new MeasurementAdapter(rc.RawImpulseResponse, rc.RawPeakIndex, rc.SampleRate, dominant.LowHz, dominant.HighHz),
                fdwOptions,
                null);
            IReadOnlyList<double>? coh = rc.RawCoherence is { Length: > 1 } linear
                ? curve.Points.Select(p =>
                {
                    int bin = (int)Math.Round(p.X * rc.RawImpulseResponse.Length / rc.SampleRate);
                    bin = Math.Clamp(bin, 0, linear.Length - 1);
                    return double.IsFinite(linear[bin]) ? Math.Clamp(linear[bin], 0.0, 1.0) : 0.0;
                }).ToList()
                : null;
            var band = CrossoverAutoSetup.EstimateBand(curve.Points, coh, null);
            var driverType = ParseDriverType(rc.Dto.Role, band.SuggestedType);
            channelEstimates[rc] = (curve.Points, coh, band, driverType);
        }

        // Group by PairKey so L and R peers receive identical electrical crossovers (as in upstream VirtualCrossoverAutoSetup.Write)
        var pairGroups = runtimeChannels
            .GroupBy(c => (c.NormalizedZone, c.PairKey))
            .Select(g => g.First())
            .ToList();

        var frontRepChannels = pairGroups
            .Where(c => c.NormalizedZone == "Front")
            .OrderBy(c => channelEstimates[c].DriverType)
            .ThenBy(c => Math.Sqrt(channelEstimates[c].Band.LowHz * channelEstimates[c].Band.HighHz))
            .ToList();

        var proposalsByPair = new Dictionary<(string Zone, string PairKey), CrossoverProposal>();
        double magnitudeScore = 0;
        double? achievabilityPenalty = null;
        double totalScore = 0;
        bool isConventional24 = true;
        double measuredSubElevation = 0;
        double? frontReferenceLevelDb = null;

        if (frontRepChannels.Count >= 2)
        {
            var sources = frontRepChannels
                .Select(c => new AutoSetupSource(
                    channelEstimates[c].Curve,
                    channelEstimates[c].DriverType,
                    channelEstimates[c].Coherence))
                .ToList();
            var irs = frontRepChannels.Select(c => c.RawImpulseResponse).ToList();

            var ranked = CrossoverAutoSetup.ProposeRanked(sources, options, irs, candidateCount: 25);
            var winner = ranked[0];
            magnitudeScore = Math.Round(winner.MagnitudeScore, 2);
            achievabilityPenalty = winner.AchievabilityPenaltyDb.HasValue
                ? Math.Round(winner.AchievabilityPenaltyDb.Value, 2)
                : null;
            totalScore = Math.Round(winner.TotalScore, 2);
            isConventional24 = winner.IsConventional24;
            measuredSubElevation = Math.Round(
                CrossoverAutoSetup.MeasuredSubElevationDb(sources, winner.Proposals, sampleRate), 2);
            frontReferenceLevelDb = CrossoverAutoSetup.ReferenceLevelDb(sources, winner.Proposals, sampleRate);

            for (int i = 0; i < frontRepChannels.Count; i++)
            {
                var rep = frontRepChannels[i];
                proposalsByPair[(rep.NormalizedZone, rep.PairKey)] = winner.Proposals[i];
            }
        }
        else if (frontRepChannels.Count == 1)
        {
            var rep = frontRepChannels[0];
            var src = new AutoSetupSource(
                channelEstimates[rep].Curve,
                channelEstimates[rep].DriverType,
                channelEstimates[rep].Coherence);
            proposalsByPair[(rep.NormalizedZone, rep.PairKey)] = CrossoverAutoSetup.ProposeSingle(src, options);
        }

        // Auxiliary stages (Rear Fill & Center)
        foreach (var auxZone in new[] { "Rear", "Center" })
        {
            var auxReps = pairGroups
                .Where(c => c.NormalizedZone == auxZone)
                .OrderBy(c => channelEstimates[c].DriverType)
                .ToList();
            if (auxReps.Count == 0) continue;

            var auxSources = auxReps
                .Select(c => new AutoSetupSource(
                    channelEstimates[c].Curve,
                    channelEstimates[c].DriverType,
                    channelEstimates[c].Coherence))
                .ToList();

            IReadOnlyList<CrossoverProposal> auxProposals;
            if (auxReps.Count >= 2)
            {
                auxProposals = CrossoverAutoSetup.Propose(auxSources, options);
            }
            else
            {
                auxProposals = new[] { CrossoverAutoSetup.ProposeSingle(auxSources[0], options) };
            }

            if (frontReferenceLevelDb.HasValue)
            {
                auxProposals = CrossoverAutoSetup.OffsetToReferenceLevel(
                    auxSources, auxProposals, sampleRate, frontReferenceLevelDb.Value);
            }

            for (int i = 0; i < auxReps.Count; i++)
            {
                proposalsByPair[(auxReps[i].NormalizedZone, auxReps[i].PairKey)] = auxProposals[i];
            }
        }

        var responseProposals = new List<ChannelCrossoverProposalDto>(runtimeChannels.Count);
        foreach (var rc in runtimeChannels)
        {
            var est = channelEstimates[rc];
            proposalsByPair.TryGetValue((rc.NormalizedZone, rc.PairKey), out var prop);
            prop ??= new CrossoverProposal(CrossoverKind.Off, null, null, 0, false);

            responseProposals.Add(new ChannelCrossoverProposalDto
            {
                Id = rc.Dto.Id,
                Name = rc.Dto.Name,
                DetectedDriverType = est.Band.SuggestedType.ToString(),
                DetectedLowHz = Math.Round(est.Band.LowHz, 1),
                DetectedHighHz = Math.Round(est.Band.HighHz, 1),
                DetectedLevelDb = Math.Round(est.Band.LevelDb, 1),
                CrossoverKind = prop.Kind.ToString(),
                HighPassHz = prop.HighPassEdge is { } hp ? Math.Round(hp.FrequencyHz, 1) : null,
                HighPassFamily = prop.HighPassEdge?.Family.ToString(),
                HighPassSlopeDbOct = prop.HighPassEdge?.SlopeDbPerOctave,
                LowPassHz = prop.LowPassEdge is { } lp ? Math.Round(lp.FrequencyHz, 1) : null,
                LowPassFamily = prop.LowPassEdge?.Family.ToString(),
                LowPassSlopeDbOct = prop.LowPassEdge?.SlopeDbPerOctave,
                ProposedGainDb = Math.Round(prop.GainDb, 2),
                ProposedInvertPolarity = prop.InvertPolarity
            });
        }

        return new AutoSetupCrossoverResponse
        {
            Success = true,
            Summary = $"Auto-Setup de Crossovers concluído: Score total {totalScore:0.00} dB " +
                      (achievabilityPenalty.HasValue ? $"(Penalidade de junção: {achievabilityPenalty.Value:0.00} dB)" : ""),
            MagnitudeScore = magnitudeScore,
            AchievabilityPenaltyDb = achievabilityPenalty,
            TotalScore = totalScore,
            IsConventional24 = isConventional24,
            MeasuredSubElevationDb = measuredSubElevation,
            Proposals = responseProposals
        };
    }

    public static TuneJunctionResponse RunTuneJunction(TuneJunctionRequest request)
    {
        var resolved = ResolveRuntimeChannels(new List<VirtualChannelDto> { request.LowerChannel, request.UpperChannel });
        var lower = resolved[0];
        var upper = resolved[1];

        var side = new JunctionTuneSide(
            $"{lower.Name} + {upper.Name}",
            lower.RawImpulseResponse,
            BuildDspChain(lower, lower.WorkingDelayMs, lower.WorkingInvertPolarity, lower.WorkingGainDb),
            upper.RawImpulseResponse,
            BuildDspChain(upper, upper.WorkingDelayMs, upper.WorkingInvertPolarity, upper.WorkingGainDb),
            lower.SampleRate);

        var families = ParseFamilies(request.Families);
        var options = new JunctionTuneOptions(
            families,
            Slopes: null,
            MinCrossoverHz: Math.Max(20, request.MinCrossoverHz),
            MaxCrossoverHz: Math.Min(20_000, request.MaxCrossoverHz),
            IndependentSlopes: request.IndependentSlopes,
            ProcessorSampleRateHz: lower.ProcessorSampleRate,
            SplitCorners: request.SplitCorners);

        var result = CrossoverJunctionTuner.Tune(new[] { side }, options);
        var currentSide = result.Current.Sides.FirstOrDefault();
        var bestSide = result.Best.Sides.FirstOrDefault();
        var bestAfterDelay = result.BestAfterDelay.FirstOrDefault();

        return new TuneJunctionResponse
        {
            Success = true,
            Changed = result.Changed,
            Moves = result.Moves,
            CandidatesEvaluated = result.CandidatesEvaluated,
            RankingBandLowHz = Math.Round(result.RankingBandLowHz, 1),
            RankingBandHighHz = Math.Round(result.RankingBandHighHz, 1),
            Summary = result.Moves
                ? $"Otimização de junção avaliou {result.CandidatesEvaluated} candidatos: " +
                  $"LPF {result.Best.LowerLowPass?.FrequencyHz:0} Hz ({result.Best.LowerLowPass?.Family} {result.Best.LowerLowPass?.SlopeDbPerOctave} dB/oct) / " +
                  $"HPF {result.Best.UpperHighPass?.FrequencyHz:0} Hz ({result.Best.UpperHighPass?.Family} {result.Best.UpperHighPass?.SlopeDbPerOctave} dB/oct)."
                : $"O crossover atual já é ótimo entre {result.CandidatesEvaluated} combinações testadas.",
            CurrentLowPassHz = result.Current.LowerLowPass?.FrequencyHz,
            CurrentLowPassFamily = result.Current.LowerLowPass?.Family.ToString(),
            CurrentLowPassSlope = result.Current.LowerLowPass?.SlopeDbPerOctave,
            CurrentHighPassHz = result.Current.UpperHighPass?.FrequencyHz,
            CurrentHighPassFamily = result.Current.UpperHighPass?.Family.ToString(),
            CurrentHighPassSlope = result.Current.UpperHighPass?.SlopeDbPerOctave,
            CurrentScoreDb = double.IsFinite(result.Current.ScoreDb) ? Math.Round(result.Current.ScoreDb, 2) : 0,
            CurrentLossDb = currentSide != null ? Math.Round(currentSide.LossDb, 2) : 0,
            CurrentDipDb = currentSide != null ? Math.Round(currentSide.DipDb, 2) : 0,
            BestLowPassHz = result.Best.LowerLowPass?.FrequencyHz,
            BestLowPassFamily = result.Best.LowerLowPass?.Family.ToString(),
            BestLowPassSlope = result.Best.LowerLowPass?.SlopeDbPerOctave,
            BestHighPassHz = result.Best.UpperHighPass?.FrequencyHz,
            BestHighPassFamily = result.Best.UpperHighPass?.Family.ToString(),
            BestHighPassSlope = result.Best.UpperHighPass?.SlopeDbPerOctave,
            BestScoreDb = double.IsFinite(result.Best.ScoreDb) ? Math.Round(result.Best.ScoreDb, 2) : 0,
            BestLossDb = bestSide != null ? Math.Round(bestSide.LossDb, 2) : 0,
            BestDipDb = bestSide != null ? Math.Round(bestSide.DipDb, 2) : 0,
            RecommendedUpperExtraDelayMs = bestAfterDelay != null ? Math.Round(bestAfterDelay.ExtraDelayMs, 3) : null,
            RecommendedUpperInvert = bestAfterDelay?.InvertUpper
        };
    }

    private static void RunSingleSideFront(
        List<RuntimeChannel> frontChannels,
        AlignmentReprocessor reprocess,
        StringBuilder log,
        Dictionary<IAlignmentChannel, double> lockedDelays,
        Dictionary<IAlignmentChannel, bool> lockedPolarities,
        double maxDelayMs,
        Dictionary<IAlignmentChannel, AlignmentDecision> decisions)
    {
        var initialSnapshots = reprocess(new Dictionary<IAlignmentChannel, AlignmentOverride>());
        var snapByChannel = initialSnapshots.ToDictionary(s => s.Channel);
        var ordered = frontChannels.OrderBy(BandCenterHz).ToList();
        var orderedSnaps = ordered.Select(c => snapByChannel[c]).ToList();
        var junctions = BuildAdjacentJunctions(ordered, snapByChannel);

        var overrides = new Dictionary<IAlignmentChannel, AlignmentOverride>();
        var singleDecisions = new Dictionary<IAlignmentChannel, AlignmentDecision>();
        AutoAlignmentEngine.Compute(
            orderedSnaps,
            junctions,
            reprocess,
            overrides,
            log,
            singleDecisions,
            maxDelayMs);

        foreach (var kv in overrides)
        {
            if (kv.Key is RuntimeChannel rc)
            {
                rc.WorkingDelayMs = lockedDelays.TryGetValue(rc, out var lockedDelay) ? lockedDelay : kv.Value.DelayMs;
                rc.WorkingInvertPolarity = lockedPolarities.TryGetValue(rc, out var lockedPol) ? lockedPol : kv.Value.InvertPolarity;
            }
        }
        foreach (var kv in singleDecisions)
        {
            decisions[kv.Key] = kv.Value;
        }
    }

    private static void SettleAuxiliaryStages(
        List<RuntimeChannel> allChannels,
        List<RuntimeChannel> frontChannels,
        List<RuntimeChannel> rearChannels,
        List<RuntimeChannel> centerChannels,
        AlignmentReprocessor reprocess,
        AutoAlignStudioRequest request,
        double maxDelayMs,
        Dictionary<IAlignmentChannel, double> lockedDelays,
        Dictionary<IAlignmentChannel, bool> lockedPolarities,
        Dictionary<IAlignmentChannel, AlignmentDecision> decisions,
        StringBuilder log)
    {
        // Auxiliary stages: align Rear first (with RearFillOffsetMs Haas precedence), then Center
        foreach (var (stageName, stageChannels, extraOffsetMs) in new[]
        {
            ("Rear", rearChannels, request.RearFillOffsetMs),
            ("Center", centerChannels, 0.0)
        })
        {
            if (stageChannels.Count == 0) continue;

            log.AppendLine();
            log.AppendLine($"=== {stageName} Stage Placement ===");

            // Settle internal multi-way within the auxiliary group if > 1 channel on a side
            if (stageChannels.Count >= 2)
            {
                var subDecisions = new Dictionary<IAlignmentChannel, AlignmentDecision>();
                RunSingleSideFront(stageChannels, reprocess, log, lockedDelays, lockedPolarities, maxDelayMs, subDecisions);
                foreach (var kv in subDecisions)
                {
                    decisions[kv.Key] = kv.Value;
                }
            }

            // Now place the auxiliary group relative to the settled Front stage using VirtualCrossoverGroupPlacement
            var currentOverrides = allChannels.ToDictionary(
                c => (IAlignmentChannel)c,
                c => new AlignmentOverride(c.WorkingDelayMs, c.WorkingInvertPolarity));
            var snaps = reprocess(currentOverrides).ToDictionary(s => s.Channel);

            foreach (var aux in stageChannels)
            {
                if (aux.Dto.DelayLocked)
                {
                    continue;
                }

                (double auxLow, double auxHigh) = GetChannelBand(aux);
                // Pick the front reference channel with greatest band overlap on the same side (or reference side for Center)
                var candidateFronts = frontChannels
                    .Where(f => stageName == "Center" || f.IsRight == aux.IsRight || f.IsMono)
                    .ToList();
                if (candidateFronts.Count == 0)
                {
                    candidateFronts = frontChannels;
                }

                RuntimeChannel? bestRef = candidateFronts
                    .OrderByDescending(f =>
                    {
                        (double fLow, double fHigh) = GetChannelBand(f);
                        double lo = Math.Max(auxLow, fLow);
                        double hi = Math.Min(auxHigh, fHigh);
                        return hi > lo ? Math.Log2(hi / lo) : -1.0;
                    })
                    .FirstOrDefault();

                if (bestRef != null)
                {
                    (double refLow, double refHigh) = GetChannelBand(bestRef);
                    double overlapLow = Math.Max(20, Math.Max(auxLow, refLow));
                    double overlapHigh = Math.Min(20_000, Math.Min(auxHigh, refHigh));
                    if (overlapHigh <= overlapLow * 1.2)
                    {
                        overlapLow = Math.Max(80, auxLow);
                        overlapHigh = Math.Min(4000, auxHigh);
                    }

                    var refSnap = snaps[bestRef];
                    var auxSnap = snaps[aux];
                    double refArrival = VirtualCrossoverAnalysis.AnalyzeBandLimitedArrival(
                        refSnap.ImpulseResponse, bestRef.SampleRate, overlapLow, overlapHigh, refSnap.ValidRange).FirstArrivalDelayMilliseconds;
                    double auxArrival = VirtualCrossoverAnalysis.AnalyzeBandLimitedArrival(
                        auxSnap.ImpulseResponse, aux.SampleRate, overlapLow, overlapHigh, auxSnap.ValidRange).FirstArrivalDelayMilliseconds;

                    if (double.IsFinite(refArrival) && double.IsFinite(auxArrival))
                    {
                        double baseDeltaMs = refArrival - auxArrival;
                        double appliedShiftMs = baseDeltaMs + extraOffsetMs;
                        aux.WorkingDelayMs = Math.Max(0, aux.WorkingDelayMs + appliedShiftMs);
                        decisions[aux] = new AlignmentDecision(
                            AlignmentDecisionKind.Search,
                            AlignmentConfidence.High,
                            stageName == "Rear"
                                ? FormattableString.Invariant($"Placed to Front ({bestRef.Name}) + {extraOffsetMs:0.0} ms Haas rear-fill precedence offset")
                                : FormattableString.Invariant($"Placed to Front center arrival ({bestRef.Name})"));
                        log.AppendLine(FormattableString.Invariant(
                            $"  {aux.Name}: aligned to {bestRef.Name} ({overlapLow:0}-{overlapHigh:0} Hz), delta={baseDeltaMs:+0.00;-0.00} ms, extra={extraOffsetMs:0.00} ms -> delay={aux.WorkingDelayMs:0.00} ms"));
                    }
                }
            }
        }

        // Normalize all unlocked delays so the earliest channel sits at 0.00 ms
        double minUnlockedDelay = allChannels
            .Where(c => !c.Dto.DelayLocked)
            .Select(c => c.WorkingDelayMs)
            .DefaultIfEmpty(0.0)
            .Min();
        if (minUnlockedDelay < 0)
        {
            foreach (var c in allChannels.Where(c => !c.Dto.DelayLocked))
            {
                c.WorkingDelayMs = Math.Max(0.0, c.WorkingDelayMs - minUnlockedDelay);
            }
        }
    }

    private sealed record StereoPairCandidate(
        RuntimeChannel Ref,
        RuntimeChannel Far,
        double BandLowHz,
        double BandHighHz);

    private static List<StereoPairCandidate> BuildStereoPairs(
        List<RuntimeChannel> refChannels,
        List<RuntimeChannel> farChannels)
    {
        var pairs = new List<StereoPairCandidate>();
        foreach (var r in refChannels.Where(c => !c.IsMono))
        {
            var f = farChannels.FirstOrDefault(c => !c.IsMono && c.PairKey == r.PairKey);
            if (f == null) continue;

            (double rLow, double rHigh) = GetChannelBand(r);
            (double fLow, double fHigh) = GetChannelBand(f);
            double low = Math.Max(rLow, fLow);
            double high = Math.Min(rHigh, fHigh);
            if (high > low)
            {
                pairs.Add(new StereoPairCandidate(r, f, low, high));
            }
        }
        return pairs;
    }

    private static StereoPairCandidate ChooseBridgePair(List<StereoPairCandidate> pairs)
    {
        return pairs
            .OrderByDescending(p => AutoAlignmentEngine.ReferenceBandCoverageOctaves(p.BandLowHz, p.BandHighHz))
            .ThenByDescending(p => Math.Sqrt(p.BandLowHz * p.BandHighHz))
            .First();
    }

    private static List<AlignmentJunction> BuildAdjacentJunctions(
        List<RuntimeChannel> orderedByBand,
        Dictionary<IAlignmentChannel, AlignmentSnapshot> snapshots)
    {
        var junctions = new List<AlignmentJunction>();
        for (int i = 0; i < orderedByBand.Count - 1; i++)
        {
            var lower = orderedByBand[i];
            var upper = orderedByBand[i + 1];
            if (!HandsOver(lower, upper))
            {
                continue;
            }

            double fc = GetPairCrossoverHz(lower, upper);
            (double bandLow, double bandHigh) = OverlapBand(fc);
            junctions.Add(new AlignmentJunction(
                snapshots[lower],
                snapshots[upper],
                fc,
                bandLow,
                bandHigh));
        }
        return junctions;
    }

    private static List<JunctionAnalysisDto> EvaluateAllJunctions(
        List<RuntimeChannel> allChannels,
        IReadOnlyList<AlignmentSnapshot> snapshots)
    {
        var snapByChannel = snapshots.ToDictionary(s => s.Channel);
        var results = new List<JunctionAnalysisDto>();

        var frontChannels = allChannels.Where(c => c.NormalizedZone == "Front").ToList();
        var leftSide = frontChannels.Where(c => !c.IsRight || c.IsMono).OrderBy(BandCenterHz).ToList();
        var rightSide = frontChannels.Where(c => c.IsRight || c.IsMono).OrderBy(BandCenterHz).ToList();

        EvaluateSideJunctions("Left", leftSide, snapByChannel, results);
        if (frontChannels.Any(c => c.IsRight && !c.IsMono))
        {
            EvaluateSideJunctions("Right", rightSide, snapByChannel, results);
        }

        return results;
    }

    private static void EvaluateSideJunctions(
        string sideLabel,
        List<RuntimeChannel> orderedSide,
        Dictionary<IAlignmentChannel, AlignmentSnapshot> snapByChannel,
        List<JunctionAnalysisDto> results)
    {
        if (orderedSide.Count < 2) return;

        // Build 8-cycle FDW gated spectra shared across the side (matching JunctionPhaseSpectra.Build)
        int maxSampleRate = orderedSide.Max(c => c.SampleRate);
        var placementChannels = orderedSide.Select(c =>
        {
            var snap = snapByChannel[c];
            return new PlacementChannel(
                snap.ImpulseResponse,
                snap.PeakIndex,
                snap.ValidRange);
        }).ToList();
        var sampleRates = orderedSide.Select(c => c.SampleRate).ToList();

        List<Complex[]> fdwSpectra = JunctionPhaseSpectra.Build(
            placementChannels,
            sampleRates,
            maxSampleRate,
            pinnedOffsetMs: null,
            leftMs: 2.0,
            plateauMs: 10.0,
            rightMs: 5.0);

        for (int i = 0; i < orderedSide.Count - 1; i++)
        {
            var lower = orderedSide[i];
            var upper = orderedSide[i + 1];
            if (!HandsOver(lower, upper)) continue;

            double fc = GetPairCrossoverHz(lower, upper);
            (double bandLow, double bandHigh) = OverlapBand(fc);

            var lowerSnap = snapByChannel[lower];
            var upperSnap = snapByChannel[upper];

            JunctionPhaseResult? phaseResult = null;
            var sweepPoints = new List<double[]>();
            if (fdwSpectra[i].Length == fdwSpectra[i + 1].Length && lower.SampleRate == upper.SampleRate)
            {
                phaseResult = JunctionPhaseAlignment.AnalyzeWindowedSpectra(
                    fdwSpectra[i],
                    fdwSpectra[i + 1],
                    lower.SampleRate,
                    fc,
                    bandLow,
                    bandHigh,
                    lower.ProcessorSampleRate);

                double periodMs = 1000.0 / Math.Max(fc, 20.0);
                double rangeMs = Math.Clamp(1.25 * periodMs, 1.0, 20.0);
                double stepMs = rangeMs / 80.0;
                var rawSweep = JunctionPhaseAlignment.SweepCurve(
                    fdwSpectra[i],
                    fdwSpectra[i + 1],
                    lower.SampleRate,
                    fc,
                    bandLow,
                    bandHigh,
                    rangeMs,
                    stepMs,
                    lower.ProcessorSampleRate);
                if (rawSweep != null)
                {
                    sweepPoints = rawSweep
                        .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y))
                        .Select(p => new[] { Math.Round(p.X, 3), Math.Round(p.Y, 4) })
                        .ToList();
                }
            }

            JunctionSpectrumReading? spectrumReading = null;
            if (lower.SampleRate == upper.SampleRate)
            {
                spectrumReading = VirtualCrossoverAnalysis.MeasureJunctionSpectrum(
                    upperSnap.ImpulseResponse,
                    new[] { lowerSnap.ImpulseResponse },
                    lower.SampleRate,
                    bandLow,
                    bandHigh,
                    upperSnap.ValidRange,
                    new[] { lowerSnap.ValidRange });
            }

            results.Add(new JunctionAnalysisDto
            {
                Side = sideLabel,
                LowerChannelId = lower.Dto.Id,
                LowerChannelName = lower.Name,
                UpperChannelId = upper.Dto.Id,
                UpperChannelName = upper.Name,
                CrossoverHz = Math.Round(fc, 1),
                BandLowHz = Math.Round(bandLow, 1),
                BandHighHz = Math.Round(bandHigh, 1),
                PhaseScore = phaseResult != null && double.IsFinite(phaseResult.CurrentScore)
                    ? Math.Round(phaseResult.CurrentScore, 3)
                    : null,
                PhaseAtCrossoverDeg = phaseResult != null && double.IsFinite(phaseResult.PhaseAtCrossoverDeg)
                    ? Math.Round(phaseResult.PhaseAtCrossoverDeg, 1)
                    : null,
                PhaseConsistency = phaseResult != null && double.IsFinite(phaseResult.PhaseConsistency)
                    ? Math.Round(phaseResult.PhaseConsistency, 3)
                    : null,
                BestExtraDelayMs = phaseResult != null && double.IsFinite(phaseResult.BestExtraDelayMs)
                    ? Math.Round(phaseResult.BestExtraDelayMs, 3)
                    : null,
                BestInvert = phaseResult?.BestInvert,
                BestScore = phaseResult != null && double.IsFinite(phaseResult.BestScore)
                    ? Math.Round(phaseResult.BestScore, 3)
                    : null,
                OppositePolarityScore = phaseResult != null && double.IsFinite(phaseResult.OppositePolarityScore)
                    ? Math.Round(phaseResult.OppositePolarityScore, 3)
                    : null,
                FitDelayMs = phaseResult != null && double.IsFinite(phaseResult.FitDelayMs)
                    ? Math.Round(phaseResult.FitDelayMs, 3)
                    : null,
                FitRmsDeg = phaseResult != null && double.IsFinite(phaseResult.FitRmsDeg)
                    ? Math.Round(phaseResult.FitRmsDeg, 1)
                    : null,
                PhaseSweepCurve = sweepPoints,
                LossDb = spectrumReading != null && double.IsFinite(spectrumReading.LossDb)
                    ? Math.Round(spectrumReading.LossDb, 2)
                    : null,
                DipDb = spectrumReading != null && double.IsFinite(spectrumReading.DipDb)
                    ? Math.Round(spectrumReading.DipDb, 2)
                    : null,
                RippleDb = spectrumReading != null && double.IsFinite(spectrumReading.RippleDb)
                    ? Math.Round(spectrumReading.RippleDb, 2)
                    : null
            });
        }
    }

    private sealed record SystemCurvesBundle(
        List<double?[]> SumMagnitude,
        List<double?[]> SumPhase,
        List<double?[]> SumLossCurve,
        List<double?[]> LeftSumMagnitude,
        List<double?[]> RightSumMagnitude,
        double? AverageSumLossDb,
        double? DeepestDipDb,
        List<ProcessedChannelCurveDto> ChannelCurves);

    private static SystemCurvesBundle BuildSystemCurves(
        List<RuntimeChannel> channels,
        IReadOnlyList<AlignmentSnapshot> snapshots,
        double minWindowHz,
        double maxWindowHz,
        int smoothingInverseOctaves)
    {
        var snapByChannel = snapshots.ToDictionary(s => s.Channel);
        int sampleRate = channels[0].SampleRate;

        // Shared anchor across all channels so summed IR and individual channel spectra share the exact time origin
        int sharedAnchor = snapshots.Min(s => s.ValidRange.IsKnown
            ? Math.Max(0, s.PeakIndex - s.ValidRange.LeadSamples)
            : s.PeakIndex);

        var unsmoothedOptions = new FrequencyResponseOptions
        {
            SmoothingInverseOctaves = 0
        };
        var displayOptions = new FrequencyResponseOptions
        {
            SmoothingInverseOctaves = smoothingInverseOctaves
        };
        var phaseSettings = new PhaseAnalysisSettings(
            PhaseWindowMode.FrequencyDependent,
            FdwCycles: PhaseAnalysisSettings.DisplayFdwCycles,
            PhaseDetrendMode.Auto,
            ManualDetrendMilliseconds: 0.0,
            GateOffsetMs: 0.0,
            LeftMs: 2.0,
            PlateauMs: 10.0,
            RightMs: 5.0,
            Unwrap: false,
            SmoothingInverseOctaves: smoothingInverseOctaves);

        // Display only: the curves of every channel and of the sums share one Grade_Log and one display smoothing.
        var display = new DisplayOptions(SmoothingCode: smoothingInverseOctaves);

        var channelDtos = new List<ProcessedChannelCurveDto>(channels.Count);
        var unsmoothedChannelPoints = new List<IReadOnlyList<SignalPoint>>(channels.Count);

        foreach (var rc in channels)
        {
            var snap = snapByChannel[rc];
            var view = new MeasurementAdapter(snap.ImpulseResponse, sharedAnchor, rc.SampleRate);
            var unsmoothed = DataHelper.GetPrimarySpectrum(view, unsmoothedOptions, null);
            unsmoothedChannelPoints.Add(unsmoothed.Points);

            var phaseView = new MeasurementAdapter(snap.ImpulseResponse, snap.PeakIndex, rc.SampleRate);
            DisplayCurves curves = DisplayCurveBuilder.Shared.Build(phaseView, null, display);

            channelDtos.Add(new ProcessedChannelCurveDto
            {
                Id = rc.Dto.Id,
                Name = rc.Name,
                Side = rc.Dto.Side,
                Zone = rc.Dto.Zone,
                Role = rc.Dto.Role,
                Magnitude = CurveValue.ToPairs(curves.Magnitude),
                Phase = CurveValue.ToPairs(curves.Phase),
                GroupDelay = CurveValue.ToPairs(curves.GroupDelay)
            });
        }

        // Coherent time-domain sum of all channels
        Complex[] totalSumIr = VirtualCrossoverAnalysis.SumImpulseResponses(
            snapshots.Select(s => s.ImpulseResponse).ToList());
        int sumPeak = VirtualCrossoverAnalysis.FindPeakIndex(totalSumIr);
        var sumView = new MeasurementAdapter(totalSumIr, sharedAnchor, sampleRate);
        var sumUnsmoothed = DataHelper.GetPrimarySpectrum(sumView, unsmoothedOptions, null);
        DisplayCurves sumCurves = DisplayCurveBuilder.Shared.Build(
            new MeasurementAdapter(totalSumIr, sumPeak, sampleRate), null, display);

        // The loss readings are decisions, so they read the unsmoothed pair (Req. 5.10); the curve handed back is the
        // display copy, carrying the display smoothing.
        List<SignalPoint> lossReading = snapshots.Count >= 2
            ? VirtualCrossoverAnalysis.SumLossCurve(sumUnsmoothed.Points, unsmoothedChannelPoints, smoothingInverseOctaves: 0)
            : new List<SignalPoint>();
        List<SignalPoint> lossCurve = smoothingInverseOctaves == 0
            ? lossReading
            : snapshots.Count >= 2
                ? VirtualCrossoverAnalysis.SumLossCurve(
                    sumUnsmoothed.Points, unsmoothedChannelPoints, smoothingInverseOctaves)
                : new List<SignalPoint>();

        double? avgLossDb = lossReading.Count > 0
            ? VirtualCrossoverAnalysis.AverageSumLossDb(lossReading, minWindowHz, maxWindowHz)
            : null;
        double? minDipDb = lossReading.Count > 0
            ? VirtualCrossoverAnalysis.MinimumSumLossDb(lossReading, minWindowHz, maxWindowHz)
            : null;

        // Per-side sums (Left + Mono and Right + Mono)
        var leftIrs = channels
            .Where(c => !c.IsRight || c.IsMono)
            .Select(c => snapByChannel[c].ImpulseResponse)
            .ToList();
        var rightIrs = channels
            .Where(c => c.IsRight || c.IsMono)
            .Select(c => snapByChannel[c].ImpulseResponse)
            .ToList();

        List<double?[]> leftSumMag = leftIrs.Count > 0
            ? CurveValue.ToPairs(DisplayCurveBuilder.Shared.Build(
                new MeasurementAdapter(
                    VirtualCrossoverAnalysis.SumImpulseResponses(leftIrs), sharedAnchor, sampleRate),
                null,
                display).Magnitude)
            : new List<double?[]>();

        List<double?[]> rightSumMag = rightIrs.Count > 0
            ? CurveValue.ToPairs(DisplayCurveBuilder.Shared.Build(
                new MeasurementAdapter(
                    VirtualCrossoverAnalysis.SumImpulseResponses(rightIrs), sharedAnchor, sampleRate),
                null,
                display).Magnitude)
            : new List<double?[]>();

        return new SystemCurvesBundle(
            CurveValue.ToPairs(sumCurves.Magnitude),
            CurveValue.ToPairs(sumCurves.Phase),
            ToPointArrays(lossCurve),
            leftSumMag,
            rightSumMag,
            avgLossDb.HasValue && double.IsFinite(avgLossDb.Value) ? Math.Round(avgLossDb.Value, 2) : null,
            minDipDb.HasValue && double.IsFinite(minDipDb.Value) ? Math.Round(minDipDb.Value, 2) : null,
            channelDtos);
    }

    private static List<double?[]> ToPointArrays(IReadOnlyList<SignalPoint> points) =>
        points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y))
            .Select(p => new double?[] { Math.Round(p.X, 2), Math.Round(p.Y, 3) })
            .ToList();

    private static AlignmentReprocessor CreateReprocessor(List<RuntimeChannel> channels)
    {
        int maxRate = channels.Max(c => c.SampleRate);
        int cropLen = SearchCropLength(maxRate);
        int prePeak = SearchCropPrePeakSamples(maxRate);

        Complex[][] croppedInputs = VirtualCrossoverAnalysis.CropSharedDirectSoundWindow(
            channels.Select(c => c.RawImpulseResponse).ToArray(),
            cropLen,
            prePeak);

        var cache = new Dictionary<(IAlignmentChannel Channel, double DelayMs, bool Invert), (Complex[] Ir, int PeakIndex, ValidSampleRange ValidRange, DspChannelChain Chain)>();
        var bypassedIrs = new Complex[channels.Count][];
        var bypassedRanges = new ValidSampleRange[channels.Count];

        for (int i = 0; i < channels.Count; i++)
        {
            var rc = channels[i];
            bypassedIrs[i] = VirtualCrossoverAnalysis.ApplyChain(
                croppedInputs[i],
                DspChannelChain.Identity,
                rc.SampleRate,
                rc.ProcessorSampleRate,
                out bypassedRanges[i]);
        }

        return overrides =>
        {
            var list = new List<AlignmentSnapshot>(channels.Count);
            for (int i = 0; i < channels.Count; i++)
            {
                var rc = channels[i];
                bool hasOverride = overrides.TryGetValue(rc, out AlignmentOverride ov);
                double delayMs = hasOverride ? ov.DelayMs : 0.0;
                bool invert = hasOverride && ov.InvertPolarity;

                var key = ((IAlignmentChannel)rc, delayMs, invert);
                if (!cache.TryGetValue(key, out var entry))
                {
                    var chain = BuildDspChain(rc, delayMs, invert, rc.WorkingGainDb);
                    Complex[] processed = VirtualCrossoverAnalysis.ApplyChain(
                        croppedInputs[i],
                        chain,
                        rc.SampleRate,
                        rc.ProcessorSampleRate,
                        out ValidSampleRange validRange);
                    int peak = VirtualCrossoverAnalysis.FindPeakIndex(processed);
                    entry = (processed, peak, validRange, chain);
                    cache[key] = entry;
                }

                list.Add(new AlignmentSnapshot(
                    rc,
                    entry.Ir,
                    entry.PeakIndex,
                    entry.ValidRange,
                    entry.Chain,
                    bypassedIrs[i],
                    bypassedRanges[i]));
            }
            return list;
        };
    }

    private static IReadOnlyList<AlignmentSnapshot> BuildSnapshots(
        List<RuntimeChannel> channels,
        IReadOnlyDictionary<IAlignmentChannel, AlignmentOverride>? overrides)
    {
        int maxRate = channels.Max(c => c.SampleRate);
        Complex[][] croppedInputs = VirtualCrossoverAnalysis.CropSharedDirectSoundWindow(
            channels.Select(c => c.RawImpulseResponse).ToArray(),
            SearchCropLength(maxRate),
            SearchCropPrePeakSamples(maxRate));

        var list = new List<AlignmentSnapshot>(channels.Count);
        for (int i = 0; i < channels.Count; i++)
        {
            var rc = channels[i];
            double delayMs = rc.WorkingDelayMs;
            bool invert = rc.WorkingInvertPolarity;
            if (overrides != null && overrides.TryGetValue(rc, out var ov))
            {
                delayMs = ov.DelayMs;
                invert = ov.InvertPolarity;
            }

            var chain = BuildDspChain(rc, delayMs, invert, rc.WorkingGainDb);
            Complex[] processed = VirtualCrossoverAnalysis.ApplyChain(
                croppedInputs[i],
                chain,
                rc.SampleRate,
                rc.ProcessorSampleRate,
                out ValidSampleRange validRange);
            int peak = VirtualCrossoverAnalysis.FindPeakIndex(processed);
            list.Add(new AlignmentSnapshot(rc, processed, peak, validRange, chain));
        }

        return list;
    }

    private static DspChannelChain BuildDspChain(
        RuntimeChannel rc,
        double delayMs,
        bool invertPolarity,
        double gainDb)
    {
        var dto = rc.Dto;
        CrossoverEdge? hpEdge = dto.HighPassHz is > 0
            ? new CrossoverEdge(ParseFamily(dto.HighPassFamily), dto.HighPassHz.Value, dto.HighPassSlopeDbOct, dto.HighPassQ)
            : null;
        CrossoverEdge? lpEdge = dto.LowPassHz is > 0
            ? new CrossoverEdge(ParseFamily(dto.LowPassFamily), dto.LowPassHz.Value, dto.LowPassSlopeDbOct, dto.LowPassQ)
            : null;

        CrossoverKind kind = (hpEdge != null, lpEdge != null) switch
        {
            (true, true) => CrossoverKind.BandPass,
            (true, false) => CrossoverKind.HighPass,
            (false, true) => CrossoverKind.LowPass,
            _ => CrossoverKind.Off
        };

        var crossover = new CrossoverSpec(
            kind,
            lpEdge ?? new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, 80, 24),
            hpEdge ?? new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, 80, 24));

        EqualizationCurve? peq = dto.AllPassEnabled
            ? new EqualizationCurve(new[]
            {
                new PeqBand(
                    Math.Clamp(dto.AllPassFrequencyHz, 20, 20000),
                    Math.Clamp(dto.AllPassQ, 0.1, 10.0),
                    0,
                    dto.AllPassOrder == 1 ? PeqBandType.AllPassFirstOrder : PeqBandType.AllPassSecondOrder)
            })
            : null;
        var phaseRot = dto.PhaseRotationDegrees > 0
            ? new PhaseRotationSpec(
                Math.Clamp(dto.PhaseRotationDegrees, 0, 180),
                lpEdge?.FrequencyHz ?? hpEdge?.FrequencyHz ?? 80.0,
                lpEdge.HasValue)
            : default;

        return new DspChannelChain(
            GainDb: gainDb,
            DelayMs: delayMs,
            InvertPolarity: invertPolarity,
            Crossover: crossover,
            Peq: peq,
            PhaseRotation: phaseRot,
            Fir: null);
    }

    private static List<RuntimeChannel> ResolveRuntimeChannels(List<VirtualChannelDto> dtos)
    {
        var list = new List<RuntimeChannel>(dtos.Count);
        foreach (var dto in dtos)
        {
            double[]? fallbackIr = dto.Impulse?.Count > 0 ? dto.Impulse.Select(p => p[1]).ToArray() : null;
            double[]? fallbackTimes = dto.Impulse?.Count > 0 ? dto.Impulse.Select(p => p[0]).ToArray() : null;
            var resolved = MeasurementSessionStore.ResolveForDsp(
                dto.MeasurementId,
                dto.FullImpulse ?? fallbackIr,
                fallbackTimes,
                dto.SampleRate > 0 ? dto.SampleRate : 48000);

            Complex[] cleanedIr = resolved.ComplexImpulseResponse;
            var crosstalk = TransferIrDiagnostics.DetectCrosstalkHead(resolved.ImpulseResponse, resolved.SampleRate);
            if (crosstalk.HasValue)
            {
                cleanedIr = TransferIrDiagnostics.CleanCrosstalkHead(cleanedIr, resolved.SampleRate, crosstalk.Value);
            }

            double[] realIr = new double[cleanedIr.Length];
            for (int i = 0; i < cleanedIr.Length; i++)
            {
                realIr[i] = cleanedIr[i].Real;
            }

            string normalizedSide = NormalizeSide(dto.Side, dto.Zone, dto.Role);
            bool isMono = normalizedSide == "Mono";
            bool isRight = normalizedSide == "Right";
            string normalizedZone = NormalizeZone(dto.Zone, dto.Role);
            string pairKey = !string.IsNullOrWhiteSpace(dto.PairKey)
                ? dto.PairKey.Trim()
                : $"{normalizedZone}:{dto.Role.Trim().ToLowerInvariant()}";

            list.Add(new RuntimeChannel
            {
                Dto = dto,
                RawImpulseResponse = cleanedIr,
                RawRealImpulseResponse = realIr,
                RawCoherence = resolved.Coherence,
                RawPeakIndex = VirtualCrossoverAnalysis.FindPeakIndex(cleanedIr),
                PairKey = pairKey,
                IsMono = isMono,
                IsRight = isRight,
                NormalizedZone = normalizedZone,
                WorkingDelayMs = dto.DelayMs,
                WorkingInvertPolarity = dto.InvertPolarity,
                WorkingGainDb = dto.GainDb
            });
        }
        return list;
    }

    private static string NormalizeSide(string? side, string? zone, string? role)
    {
        if (string.Equals(zone, "Subwoofer", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(zone, "Center", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role, "Subwoofer", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(side) || string.Equals(side, "Mono", StringComparison.OrdinalIgnoreCase))
            {
                return "Mono";
            }
        }
        if (string.Equals(side, "Right", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(side, "R", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(side, "FR", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(side, "RR", StringComparison.OrdinalIgnoreCase))
        {
            return "Right";
        }
        if (string.Equals(side, "Mono", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(side, "Center", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(side, "Sub", StringComparison.OrdinalIgnoreCase))
        {
            return "Mono";
        }
        return "Left";
    }

    private static string NormalizeZone(string? zone, string? role)
    {
        if (string.Equals(zone, "Rear", StringComparison.OrdinalIgnoreCase))
        {
            return "Rear";
        }
        if (string.Equals(zone, "Center", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(zone, "Centre", StringComparison.OrdinalIgnoreCase))
        {
            return "Center";
        }
        // Subwoofer is part of the Front alignment chain (Stage 1) in Resonalyze
        return "Front";
    }

    private static (double LowHz, double HighHz) GetChannelBand(RuntimeChannel rc)
    {
        double lowHz = rc.Dto.HighPassHz ?? DefaultRoleBand(rc.Dto.Role).LowHz;
        double highHz = rc.Dto.LowPassHz ?? DefaultRoleBand(rc.Dto.Role).HighHz;
        return highHz > lowHz ? (lowHz, highHz) : (20, 20_000);
    }

    private static (double LowHz, double HighHz) DefaultRoleBand(string? role) =>
        (role?.Trim().ToLowerInvariant()) switch
        {
            "subwoofer" => (20, 80),
            "woofer" => (45, 250),
            "midbass" => (70, 400),
            "midrange" => (350, 3500),
            "tweeter" => (3000, 20000),
            _ => (20, 20000)
        };

    private static double BandCenterHz(RuntimeChannel rc)
    {
        (double lowHz, double highHz) = GetChannelBand(rc);
        return Math.Sqrt(lowHz * highHz);
    }

    private static (double LowHz, double HighHz) OverlapBand(double centerHz) =>
        (Math.Max(20, centerHz / 2.0), Math.Min(20_000, centerHz * 2.0));

    private static double GetPairCrossoverHz(RuntimeChannel lower, RuntimeChannel upper)
    {
        (double lowerLow, double lowerHigh) = GetChannelBand(lower);
        (double upperLow, double upperHigh) = GetChannelBand(upper);
        if (lower.Dto.LowPassHz is > 0 && upper.Dto.HighPassHz is > 0)
        {
            return Math.Sqrt(lower.Dto.LowPassHz.Value * upper.Dto.HighPassHz.Value);
        }
        if (lower.Dto.LowPassHz is > 0)
        {
            return lower.Dto.LowPassHz.Value;
        }
        if (upper.Dto.HighPassHz is > 0)
        {
            return upper.Dto.HighPassHz.Value;
        }
        return Math.Sqrt(Math.Sqrt(lowerLow * lowerHigh) * Math.Sqrt(upperLow * upperHigh));
    }

    private static bool HandsOver(RuntimeChannel lower, RuntimeChannel upper)
    {
        double fc = GetPairCrossoverHz(lower, upper);
        (double bandLow, double bandHigh) = OverlapBand(fc);
        (double lowerLow, double lowerHigh) = GetChannelBand(lower);
        (double upperLow, double upperHigh) = GetChannelBand(upper);
        return lowerHigh > bandLow && lowerLow < bandHigh &&
               upperHigh > bandLow && upperLow < bandHigh;
    }

    private static (double MinHz, double MaxHz) GetCrossoverWindow(List<RuntimeChannel> channels)
    {
        var corners = new List<double>();
        foreach (var rc in channels)
        {
            if (rc.Dto.LowPassHz is > 0) corners.Add(rc.Dto.LowPassHz.Value);
            if (rc.Dto.HighPassHz is > 0) corners.Add(rc.Dto.HighPassHz.Value);
        }
        if (corners.Count == 0)
        {
            return (60, 8000);
        }
        return (Math.Max(20, corners.Min() / 2.0), Math.Min(20_000, corners.Max() * 2.0));
    }

    private static CrossoverFilterFamily ParseFamily(string? family) =>
        (family?.Trim().ToLowerInvariant()) switch
        {
            "butterworth" => CrossoverFilterFamily.Butterworth,
            "bessel" => CrossoverFilterFamily.Bessel,
            "chebyshev" => CrossoverFilterFamily.Chebyshev,
            _ => CrossoverFilterFamily.LinkwitzRiley
        };

    private static List<CrossoverFilterFamily> ParseFamilies(List<string>? families)
    {
        if (families == null || families.Count == 0)
        {
            return new List<CrossoverFilterFamily>
            {
                CrossoverFilterFamily.LinkwitzRiley,
                CrossoverFilterFamily.Butterworth,
                CrossoverFilterFamily.Bessel
            };
        }
        return families.Select(ParseFamily).Distinct().ToList();
    }

    private static DriverType ParseDriverType(string? role, DriverType fallback) =>
        (role?.Trim().ToLowerInvariant()) switch
        {
            "subwoofer" => DriverType.Subwoofer,
            "woofer" => DriverType.Woofer,
            "midbass" => DriverType.Midbass,
            "midrange" => DriverType.Midrange,
            "tweeter" => DriverType.Tweeter,
            _ => fallback
        };

    private static int SearchCropLength(int maxSampleRate)
    {
        int scaled = (int)Math.Ceiling((double)BaseSearchCropLength * Math.Max(maxSampleRate, BaseSampleRate) / BaseSampleRate);
        return Math.Min(DspMath.NextPowerOfTwo(scaled), MaxSearchCropLength);
    }

    private static int SearchCropPrePeakSamples(int maxSampleRate) =>
        SearchCropLength(maxSampleRate) / 8;

    // Null or blank keeps the request-driven path; an unknown id or an invalid fact is refused with the reason in Portuguese.
    private static DeviceProfile? ResolveProfile(AutoAlignStudioRequest request)
    {
        Dictionary<string, DeviceFact<object?>>? stated = request.ProfileOverrides;
        bool hasOverrides = stated is { Count: > 0 };
        if (string.IsNullOrWhiteSpace(request.ProfileId))
        {
            if (hasOverrides)
            {
                throw new ArgumentException(
                    "Escolha o perfil do processador (profileId) para aplicar os fatos informados.");
            }

            return null;
        }

        if (!hasOverrides)
        {
            return DeviceProfile.FromPreset(request.ProfileId);
        }

        foreach (var (factKey, fact) in stated!)
        {
            if (fact is not null && !Enum.IsDefined(fact.Status))
            {
                throw new ArgumentException(
                    $"O status do fato '{factKey}' precisa ser Unverified (não verificado), UserProvided (informado " +
                    "pelo usuário) ou Verified (verificado).");
            }
        }

        return DeviceProfile.FromPreset(request.ProfileId, ProfileOverrides.From(stated!));
    }

    private static ListeningPosition RequireListeningPosition(ListeningPosition position)
    {
        if (!Enum.IsDefined(position))
        {
            throw new ArgumentException("A posição de escuta precisa ser Driver (Motorista) ou Both (Ambos).");
        }

        return position;
    }

    // A profile's internal rate is the device's filter rate (Req. 1.9); without one the request's rate applies as before.
    private static void ApplyProcessorSampleRate(
        List<VirtualChannelDto> dtos,
        AutoAlignStudioRequest request,
        DeviceProfile? profile)
    {
        int processorSampleRate = profile?.SampleRateHz.Value ?? request.ProcessorSampleRate;
        if (processorSampleRate <= 0)
        {
            return;
        }

        foreach (var dto in dtos)
        {
            dto.ProcessorSampleRate = processorSampleRate;
        }
    }

    private static void AppendSetupHeader(
        StringBuilder log,
        DeviceProfile? profile,
        ListeningPosition listeningPosition,
        bool quantizeToDspClock)
    {
        string seats = listeningPosition == ListeningPosition.Both ? "Ambos" : "Motorista";
        if (profile is null)
        {
            // The request-driven log stays as it was unless the request asks for something it did not have before.
            if (listeningPosition != ListeningPosition.Driver)
            {
                log.AppendLine($"Posição de escuta: {seats}.");
            }

            return;
        }

        DeviceGrid grid = profile.Grid;
        log.AppendLine($"── Perfil do processador: {profile.DisplayName} ──");
        log.AppendLine(FormattableString.Invariant(
            $"  Taxa interna: {profile.SampleRateHz.Value} Hz. Delay de saída: de 0 a {grid.MaxDelayMs:0.00##} ms."));
        if (profile.HasDelayStep)
        {
            log.AppendLine(FormattableString.Invariant(
                $"  Passo do delay: {grid.DelayStepMs:0.00##} ms; todo delay recomendado fica na grade do aparelho."));
            if (quantizeToDspClock)
            {
                log.AppendLine("  O passo do perfil substitui a quantização pelo clock de amostra.");
            }
        }
        else
        {
            log.AppendLine("  O perfil não informa o passo do delay: vale a quantização pelo clock de amostra, quando pedida.");
        }

        log.AppendLine($"  Posição de escuta: {seats}.");
    }

    // Every delay becomes a whole number of device steps, a locked one too: the device holds nothing else (Req. 2.1, 2.2).
    private static void QuantizeToDeviceGrid(
        List<RuntimeChannel> channels,
        DeviceGrid grid,
        IReadOnlyDictionary<IAlignmentChannel, double> lockedDelays,
        StringBuilder log)
    {
        log.AppendLine();
        log.AppendLine(FormattableString.Invariant(
            $"── Quantização para a grade do delay de saída (passo de {grid.DelayStepMs:0.00##} ms) ──"));
        foreach (var rc in channels)
        {
            int ticks = grid.ToDelayTicks(rc.WorkingDelayMs);
            double quantizedMs = grid.DelayMs(ticks);
            string lockedNote = lockedDelays.ContainsKey(rc) && quantizedMs != rc.WorkingDelayMs
                ? " (delay travado levado à grade do aparelho)"
                : string.Empty;
            log.AppendLine(FormattableString.Invariant(
                $"  {rc.Dto.Name}: {rc.WorkingDelayMs:0.000} ms -> {quantizedMs:0.00##} ms ({ticks} passos){lockedNote}"));
            rc.WorkingDelayMs = quantizedMs;
        }
    }

    // Nothing is limited in silence: with a profile, a delay outside [0, ceiling] marks the result infeasible with the
    // channel and the excess (Req. 2.5). Without one there is no device range to check.
    private static List<DelayInfeasibilityDto> CheckDelayRange(
        List<RuntimeChannel> channels,
        DeviceProfile? profile,
        StringBuilder? log)
    {
        var infeasible = new List<DelayInfeasibilityDto>();
        if (profile is null)
        {
            return infeasible;
        }

        DeviceGrid grid = profile.Grid;
        foreach (var rc in channels)
        {
            GridResult<int> check = grid.CheckDelayTicks(grid.ToDelayTicks(rc.WorkingDelayMs), rc.Name);
            if (!check.IsAccepted)
            {
                infeasible.Add(ToInfeasibility(rc.Dto.Id, rc.Name, check, grid));
            }
        }

        if (log is not null)
        {
            log.AppendLine();
            log.AppendLine(FormattableString.Invariant($"── Teto do delay de saída ({grid.MaxDelayMs:0.00##} ms) ──"));
            if (infeasible.Count == 0)
            {
                log.AppendLine(FormattableString.Invariant(
                    $"  Todos os delays ficam entre 0 e {grid.MaxDelayMs:0.00##} ms."));
            }

            foreach (var item in infeasible)
            {
                log.AppendLine($"  {item.Message}");
            }
        }

        return infeasible;
    }

    // The engine refuses a span past the ceiling plus half a hundredth of a millisecond; rounding the need up to the grid
    // keeps it past the ceiling on steps coarser than that, such as a 48 kHz sample period.
    private static AutoAlignStudioResponse RefusedAlignmentResponse(
        DelayRangeExceededException refusal,
        DeviceProfile profile,
        ListeningPosition listeningPosition,
        StringBuilder log)
    {
        DeviceGrid grid = profile.Grid;
        int ticks = Math.Max(grid.ToDelayTicks(refusal.RequiredDelayMs), grid.MaxDelayTicks + 1);
        string channelName = refusal.Channel.Name;
        string channelId = refusal.Channel is RuntimeChannel channel ? channel.Dto.Id : string.Empty;
        DelayInfeasibilityDto infeasibility = ToInfeasibility(
            channelId, channelName, grid.CheckDelayTicks(ticks, channelName), grid);

        log.AppendLine();
        log.AppendLine("── Solução inviável ──");
        log.AppendLine($"  {infeasibility.Message}");

        return new AutoAlignStudioResponse
        {
            Success = false,
            Summary = $"{InfeasibleSummary(profile, new[] { infeasibility })} A diferença de chegada entre o canal mais " +
                      "adiantado e o mais atrasado passa do que o delay de saída do aparelho alcança, então nenhum " +
                      "alinhamento foi proposto.",
            EngineLog = log.ToString(),
            ProfileId = profile.PresetId,
            ListeningPosition = listeningPosition,
            Feasible = false,
            InfeasibleChannels = new List<DelayInfeasibilityDto> { infeasibility }
        };
    }

    private static DelayInfeasibilityDto ToInfeasibility(
        string channelId,
        string channelName,
        GridResult<int> check,
        DeviceGrid grid) => new()
    {
        ChannelId = channelId,
        ChannelName = channelName,
        DelayMs = grid.DelayMs(check.Value),
        MaxDelayMs = grid.MaxDelayMs,
        ExcessMs = check.ExcessMs ?? 0.0,
        Code = check.Code ?? string.Empty,
        Message = check.Message ?? string.Empty
    };

    private static string InfeasibleSummary(DeviceProfile profile, IEnumerable<DelayInfeasibilityDto> infeasible) =>
        $"Solução inviável no perfil {profile.DisplayName}. {string.Join(" ", infeasible.Select(item => item.Message))}";

    // On a device grid the path length comes from the tick count (Req. 2.10); otherwise from the delay, as before.
    private static double DelayCm(double delayMs, DeviceProfile? profile) =>
        profile is { HasDelayStep: true }
            ? profile.Grid.DelayCm(profile.Grid.ToDelayTicks(delayMs))
            : Math.Round((delayMs / 1000.0) * SpeedOfSoundMetersPerSecond * 100.0, 2);

    private static string BuildExecutiveSummary(
        List<ChannelAlignmentResultDto> channels,
        double? lossBeforeDb,
        double? lossAfterDb,
        List<JunctionAnalysisDto> junctionsAfter)
    {
        var sb = new StringBuilder();
        sb.Append($"Alinhamento automático concluído para {channels.Count} canais. ");
        if (lossBeforeDb.HasValue && lossAfterDb.HasValue)
        {
            double gainDb = lossAfterDb.Value - lossBeforeDb.Value;
            sb.Append(FormattableString.Invariant(
                $"Perda média de soma nas junções: {lossBeforeDb.Value:0.00} dB → {lossAfterDb.Value:0.00} dB ({gainDb:+0.00;-0.00} dB). "));
        }
        var validPhaseScores = junctionsAfter
            .Where(j => j.PhaseScore.HasValue)
            .Select(j => j.PhaseScore!.Value)
            .ToList();
        if (validPhaseScores.Count > 0)
        {
            sb.Append(FormattableString.Invariant(
                $"Score médio de fase nas junções (Σw·cos Δφ): {validPhaseScores.Average():+0.00;-0.00}."));
        }
        return sb.ToString().Trim();
    }
}
