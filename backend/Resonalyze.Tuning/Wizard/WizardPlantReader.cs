using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Verification;

namespace Resonalyze.Tuning.Wizard;

public sealed record WizardMeasurement(CaptureDocument Capture, double ArrivalMs, double OffsetArrivalMs,
    IReadOnlyDictionary<JunctionClass, PointSpectrum> Spectra, double ResidualDelayMs = 0.0);

public sealed record WizardWay(string ChannelId, ChannelSetup Channel, ChannelConfig? Config,
    IReadOnlyDictionary<string, WizardMeasurement> Measurements)
{
    public ChannelSide Side => Channel.Side;
    public ChannelRole Role => Channel.Role;
    public double DelayMs => Config?.DelayMs ?? 0;
    public WizardWay At(IReadOnlyList<string> points) => this with
    {
        Measurements = Measurements.Where(pair => points.Contains(pair.Key)).ToDictionary()
    };

    public double ArrivalAt(string point) => Measurements[point].ArrivalMs;
    public IReadOnlyDictionary<string, PointSpectrum> Spectra(JunctionClass junction) =>
        Measurements.ToDictionary(pair => pair.Key, pair => pair.Value.Spectra[junction]);
}

public static class WizardPlantReader
{
    public static IReadOnlyList<WizardWay> Read(ProjectSnapshot project, IReadOnlyList<CaptureDocument> documents,
        string roundId, string? configVersionId, DeviceProfile profile, IReadOnlyList<ChannelRole> roles,
        ICollection<CaptureIssue>? refusals = null)
    {
        var ways = new List<WizardWay>();
        bool hasMidrange = project.Car.Channels.Any(c => c.Role == ChannelRole.Midrange);
        foreach (var channel in project.Car.Channels.Where(c => roles.Contains(c.Role)).OrderBy(c => c.ChannelId, StringComparer.Ordinal))
        {
            var config = project.ChannelConfigFor(configVersionId, channel.ChannelId);
            var measurements = new Dictionary<string, WizardMeasurement>(StringComparer.Ordinal);
            foreach (var capture in documents.Where(c => c.RoundId == roundId && c.ChannelId == channel.ChannelId &&
                         c.Kind == CaptureKind.Acoustic).OrderBy(c => c.CreatedUtc).ThenBy(c => c.Id, StringComparer.Ordinal))
            {
                if (!WizardPoints.TryCanonical(capture.PointId, channel.ChannelId, out string point)) continue;
                var residual = project.ResidualChainFor(roundId, channel.ChannelId, capture.Id, documents);
                var refusal = Refusal(capture, residual, profile) ??
                    CoverageRefusal(capture, JunctionsOf(channel.Role, project.Car));
                bool filtersDeclared = (project.FiltersDeclared(roundId, channel.ChannelId) ?? config?.FiltersDeclared) == true;
                if (refusal is null && !filtersDeclared)
                    refusal = new("FILTERS_UNDECLARED", "Os filtros ativos da via não foram declarados para a rodada.");
                if (refusal is null && project.Round(roundId) is { } round && capture.SampleRateHz != round.SampleRateHz)
                    refusal = new("SAMPLE_RATE_MISMATCH", "A taxa da captura difere da taxa declarada na rodada.");
                if (refusal is null)
                {
                    try
                    {
                        var impulse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
                        if (capture.SampleRateHz <= 0 || capture.PeakIndex < 0 || capture.PeakIndex >= impulse.Length ||
                            !impulse.All(double.IsFinite) || !impulse.Any(x => x != 0))
                            throw new FormatException();
                        var complex = Array.ConvertAll(impulse, x => new Complex(x, 0));
                        var spectra = Classes(channel.Role, hasMidrange).ToDictionary(j => j,
                            j => ReadDivided(complex, capture.SampleRateHz, residual, profile, j));
                        double residualDelayMs = double.IsFinite(residual.DelayMs) ? residual.DelayMs : 0.0;
                        double arrival = VirtualCrossoverAnalysis.FindPeakIndex(complex) * 1000.0 / capture.SampleRateHz - residualDelayMs;
                        double offset = double.NaN;
                        if (channel.Role is ChannelRole.Midbass or ChannelRole.Midrange or ChannelRole.Tweeter &&
                            CrossoverPlanner.ArrivalPoints.Contains(point) &&
                            CrossoverPlanner.ArrivalBandOf(channel.Role).Hi < capture.SampleRateHz / 2.0)
                            offset = CrossoverPlanner.ReadArrivalMs(impulse, capture.SampleRateHz, channel.Role) - residualDelayMs;
                        measurements[point] = new WizardMeasurement(capture, arrival, offset, spectra, residualDelayMs);
                        continue;
                    }
                    catch (FormatException)
                    {
                        refusal = new("INVALID_IMPULSE", "O impulso da captura não pôde ser lido.");
                    }
                }
                refusals?.Add(new CaptureIssue(channel.ChannelId, point, refusal.Message, refusal.Code));
            }
            ways.Add(new WizardWay(channel.ChannelId, channel, config, measurements));
        }
        return ways;
    }

    /// <summary>
    /// Why the capture itself, whatever chain it was measured through, cannot be used where timing matters; null when it can.
    /// A verification sum ignores the drift check: that gate compares it with a solo capture of one channel, which is a
    /// different sound, not a repetition.
    /// </summary>
    public static WizardInputProblem? CaptureRefusal(CaptureDocument capture)
    {
        if (!capture.HasLoopbackReference) return new("LOOPBACK", "A captura não tem referência de loopback.");
        if (capture.IsMinimumPhase) return new("MINIMUM_PHASE", "A captura de fase mínima não preserva a chegada.");
        if (capture.Quantity?.Contains("MMM", StringComparison.OrdinalIgnoreCase) == true)
            return new("MMM", "A magnitude estatística MMM não preserva a fase.");
        // The flag stands on its own: a capture can be marked clipped with no verdict, or with one that passed.
        if (capture.Clipping == true)
            return new(QualityGates.ClippingCode, "A captura saturou (clipping): o sinal gravado não é o que tocou.");
        var failures = capture.Quality?.Checks.Where(c => c.Status == CheckStatus.Failed).ToArray() ?? [];
        var failed = failures.FirstOrDefault(c =>
            capture.Kind != CaptureKind.VerificationSum || c.Code != QualityGates.DriftCode);
        if (failed is not null)
            return new(failed.Code, failed.Message);
        if (capture.Quality?.Overall == CheckStatus.Failed && failures.Length == 0)
            return new("QUALITY_FAILED", "A captura foi reprovada pelos portões de qualidade.");
        return null;
    }

    /// <summary>
    /// Why the capture was not swept over the bands the verification will judge <paramref name="junctions"/> on; null when it
    /// was, or when it declares no range. Outside the sweep the record is only leakage, which reads as a natural roll-off.
    /// The verification has its own check, because it knows the applied chain and accepts a legitimate stopband.
    /// </summary>
    public static WizardInputProblem? CoverageRefusal(CaptureDocument capture, params JunctionClass[] junctions)
    {
        if (junctions.Length == 0) return null;
        double low = junctions.Min(j => VerificationTolerances.BandOf(j).LowHz);
        double high = junctions.Max(j => VerificationTolerances.BandOf(j).HighHz);
        (double sweptLow, double sweptHigh) = ChannelPlant.DeclaredRange(capture);
        if (capture.SampleRateHz > 0) sweptHigh = Math.Min(sweptHigh, capture.SampleRateHz / 2.0);
        return sweptLow <= low && sweptHigh >= high
            ? null
            : new("INSUFFICIENT_COVERAGE", $"A captura vai de {PtBr.Number(sweptLow, 0)} a {PtBr.Number(sweptHigh, 0)} Hz e " +
                $"esta via precisa de {PtBr.Number(low, 0)} a {PtBr.Number(high, 0)} Hz. " +
                "Meça de novo com a varredura cobrindo essa faixa.");
    }

    /// <summary>The junctions a role really takes part in, given the ways the car has. A rear fill takes part in none.</summary>
    public static JunctionClass[] JunctionsOf(ChannelRole role, CarSetup car)
    {
        bool Has(ChannelRole other) => car.Channels.Any(c => c.Role == other);
        return role switch
        {
            ChannelRole.Subwoofer => [JunctionClass.Bass],
            ChannelRole.Midbass when Has(ChannelRole.Midrange) => [JunctionClass.Bass, JunctionClass.MidbassMid],
            ChannelRole.Midbass when Has(ChannelRole.Tweeter) => [JunctionClass.Bass, JunctionClass.MidTweeter],
            ChannelRole.Midbass => [JunctionClass.Bass],
            ChannelRole.Midrange when Has(ChannelRole.Tweeter) => [JunctionClass.MidbassMid, JunctionClass.MidTweeter],
            ChannelRole.Midrange => [JunctionClass.MidbassMid],
            ChannelRole.Tweeter => [JunctionClass.MidTweeter],
            _ => []
        };
    }

    public static WizardInputProblem? Refusal(CaptureDocument capture, DeclaredChain residual, DeviceProfile profile)
    {
        if (CaptureRefusal(capture) is { } problem) return problem;
        if (residual.ResolvedPeqBank.State == PeqDeclarationState.Unknown)
            return new("PEQ_UNKNOWN", $"O banco PEQ do canal '{capture.ChannelId}' não foi declarado.");
        if (residual.RotationDegrees is > 0)
        {
            if (!profile.CanProposeRotation)
                return new("ROTATION_UNVERIFIED", "A rotação de fase exige uma lei verificada.");
            if (capture.Processing?.RotationLawRevision != PhaseRotationLaws.RevisionOf(profile))
                return new("ROTATION_REVISION_MISMATCH", "A revisão da lei de rotação da captura difere da lei do perfil.");
        }
        return null;
    }

    public static PointSpectrum ReadDivided(Complex[] impulse, int rate, DeclaredChain residual,
        DeviceProfile profile, JunctionClass junction)
    {
        Complex[] divisor = residual.IsTransparent ? [] : ChainDeembedder.ChainResponse(
            JunctionReader.GridOf(junction), residual, profile.Grid.ProcessorSampleRateHz,
            ChainSimulator.BesselCornerScaleOf(profile), ChainSimulator.LawFor(profile));
        return JunctionReader.ReadDivided(impulse, rate, junction, divisor);
    }

    private static JunctionClass[] Classes(ChannelRole role, bool hasMidrange) => role switch
    {
        // Without a midrange the midbass meets the tweeter itself.
        ChannelRole.Midbass when !hasMidrange => [JunctionClass.Bass, JunctionClass.MidbassMid, JunctionClass.MidTweeter],
        ChannelRole.Midbass => [JunctionClass.Bass, JunctionClass.MidbassMid],
        ChannelRole.Midrange => [JunctionClass.MidbassMid, JunctionClass.MidTweeter],
        ChannelRole.Tweeter => [JunctionClass.MidTweeter],
        _ => [JunctionClass.Bass]
    };
}
