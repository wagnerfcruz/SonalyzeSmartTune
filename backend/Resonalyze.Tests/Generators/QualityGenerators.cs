using System.Numerics;
using FsCheck;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tests.Generators;

/// <summary>The numbers the quality gate reads from one capture, generated around every threshold so both sides of each
/// boundary are exercised. A null measurement is one the capture does not carry, such as a REW import's coherence.</summary>
public sealed record QualityMeasurementCase(
    bool HasLoopback,
    double? LoopbackPeakDbfs,
    double? MicPeakDbfs,
    bool? Clipping,
    double? SnrDb,
    double? CoherenceMedian,
    double? DriftMs,
    bool? FiltersDeclared)
{
    public CaptureMeasurements ToMeasurements() => new(
        HasLoopbackReference: HasLoopback,
        LoopbackPeakDbfs: LoopbackPeakDbfs,
        MicPeakDbfs: MicPeakDbfs,
        Clipping: Clipping,
        SnrDb: SnrDb,
        CoherenceMedian: CoherenceMedian,
        DriftMs: DriftMs,
        FiltersDeclared: FiltersDeclared);

    /// <summary>Whether the loopback check fails because there is no reference at all (Req. 10.2).</summary>
    public bool LoopbackAbsent => !HasLoopback;

    /// <summary>The peak the clipping check reads: the larger of the two the capture reports.</summary>
    public double? ClippingPeak =>
        MicPeakDbfs is { } mic && LoopbackPeakDbfs is { } loop
            ? Math.Max(mic, loop)
            : MicPeakDbfs ?? LoopbackPeakDbfs;
}

/// <summary>A pair of capture metadata for the summability rule: two round ids, two configuration versions, two rates and
/// the two phase flags, each drawn so the four conditions are hit independently.</summary>
public sealed record SummabilityCase(
    string RoundA, string RoundB,
    string VersionA, string VersionB,
    int RateA, int RateB,
    bool LoopbackA, bool LoopbackB,
    bool MinimumPhaseA, bool MinimumPhaseB)
{
    public CaptureMeta First => new(RoundA, VersionA, RateA, LoopbackA, MinimumPhaseA);

    public CaptureMeta Second => new(RoundB, VersionB, RateB, LoopbackB, MinimumPhaseB);

    /// <summary>The condition the rule must name: the first one that differs, in the rule's own order.</summary>
    public SumCondition? ExpectedCondition =>
        RoundA != RoundB ? SumCondition.Round
        : VersionA != VersionB ? SumCondition.ConfigVersion
        : RateA != RateB ? SumCondition.SampleRate
        : !LoopbackA || !LoopbackB || MinimumPhaseA || MinimumPhaseB ? SumCondition.Phase
        : null;
}

/// <summary>One capture of the protocol: its channel, its point, the gate's verdict and the role it belongs to.</summary>
public sealed record ProtocolCaptureCase(string ChannelId, string PointId, CheckStatus? Verdict);

/// <summary>A car of channels with their roles, a listening position and captures whose verdicts are drawn from the gate's
/// four outcomes, so both the accepted and the rejected points are exercised.</summary>
public sealed record ProtocolCase(
    IReadOnlyList<(string ChannelId, ChannelRole Role)> Channels,
    ListeningPosition ListeningPosition,
    IReadOnlyList<ProtocolCaptureCase> Captures)
{
    public CarSetup Car => new(
        ListeningPosition,
        SteeringSide.Lhd,
        Array.AsReadOnly(Channels
            .Select((channel, index) => new ChannelSetup(channel.ChannelId, channel.ChannelId, index, channel.Role,
                channel.Role == ChannelRole.Subwoofer ? ChannelSide.Mono : ChannelSide.Left, null))
            .ToArray()));

    public IReadOnlyList<ProtocolCapture> ToCaptures() => Array.AsReadOnly(Captures
        .Select(capture => new ProtocolCapture(capture.ChannelId, capture.PointId, capture.Verdict))
        .ToArray());
}

/// <summary>A plant response and the chain the DSP was running, for the deembedding property: arbitrary complex plants on a
/// log grid and a declared chain from the device's own filter grid.</summary>
public sealed record DeembedCase(
    IReadOnlyList<double> Frequencies,
    IReadOnlyList<Complex> Plant,
    DeclaredChain Chain,
    int ProcessorSampleRateHz);

/// <summary>A synthetic subwoofer response: a cabin and box magnitude with an optional high-pass of 2 to 8 orders between
/// 15 and 30 Hz, sometimes declared.</summary>
public sealed record SubResponseCase(
    double CabinGainDb,
    CrossoverFilterFamily HighPassFamily,
    int HighPassSlope,
    double HighPassHz,
    bool HasSubsonic,
    bool Declared,
    double LowestMeasuredHz);

public static class QualityGenerators
{
    /// <summary>Values with two decimals, so ties and boundary readings are exact rather than noisy.</summary>
    private static Gen<double> Hundredths(double min, double max) =>
        from hundredths in Gen.Choose((int)Math.Round(min * 100), (int)Math.Round(max * 100))
        select hundredths / 100.0;

    private static Gen<double?> HundredthsOrNull(double min, double max) =>
        from present in Arb.Generate<bool>()
        from value in Hundredths(min, max)
        select present ? value : (double?)null;

    private static Gen<bool?> FlagsOrNull() =>
        from state in Gen.Choose(0, 2)
        select state switch
        {
            0 => (bool?)null,
            1 => false,
            _ => true
        };

    public static Arbitrary<QualityMeasurementCase> Measurements() => Arb.From(
        from hasLoopback in Arb.Generate<bool>()
        from loopbackPeak in Hundredths(-60, 0)
        from micPeak in HundredthsOrNull(-60, 0)
        from clipping in FlagsOrNull()
        from snr in HundredthsOrNull(0, 60)
        from coherence in HundredthsOrNull(0, 1)
        from drift in HundredthsOrNull(-0.1, 0.1)
        from declared in FlagsOrNull()
        select new QualityMeasurementCase(
            hasLoopback, hasLoopback ? loopbackPeak : null, micPeak, clipping, snr, coherence, drift, declared));

    public static Arbitrary<SummabilityCase> Summability() => Arb.From(
        from roundA in Gen.Elements("r1", "r2", "r3")
        from roundB in Gen.Elements("r1", "r2", "r3")
        from versionA in Gen.Elements("v0", "v1", "v2")
        from versionB in Gen.Elements("v0", "v1", "v2")
        from rateA in Gen.Elements(44_100, 48_000, 96_000)
        from rateB in Gen.Elements(44_100, 48_000, 96_000)
        from loopA in Arb.Generate<bool>()
        from loopB in Arb.Generate<bool>()
        from phaseA in Arb.Generate<bool>()
        from phaseB in Arb.Generate<bool>()
        select new SummabilityCase(roundA, roundB, versionA, versionB, rateA, rateB, loopA, loopB, !phaseA, !phaseB));

    private static readonly ChannelRole[] Roles =
        [ChannelRole.Tweeter, ChannelRole.Midrange, ChannelRole.Midbass, ChannelRole.Subwoofer, ChannelRole.Rear];

    private static readonly string[] Points =
        ["p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9", "pa1", "pa2", "pa3"];

    public static Arbitrary<ProtocolCase> Protocols() => Arb.From(
        from channelCount in Gen.Choose(1, 5)
        from roles in Gen.ArrayOf(channelCount, Gen.Elements(Roles))
        from driverOrBoth in Arb.Generate<bool>()
        from captureCount in Gen.Choose(0, 40)
        from channelIds in Gen.ArrayOf(captureCount, Gen.Choose(0, channelCount - 1))
        from pointIndexes in Gen.ArrayOf(captureCount, Gen.Choose(0, Points.Length - 1))
        from verdictIndexes in Gen.ArrayOf(captureCount, Gen.Choose(0, 3))
        select Build(channelCount, roles, driverOrBoth, channelIds, pointIndexes, verdictIndexes));

    private static ProtocolCase Build(
        int channelCount,
        ChannelRole[] roles,
        bool both,
        int[] channelIds,
        int[] pointIndexes,
        int[] verdictIndexes)
    {
        var channels = new List<(string, ChannelRole)>(channelCount);
        for (int i = 0; i < channelCount; i++)
        {
            channels.Add(($"c{i}", roles[i]));
        }

        var captures = new List<ProtocolCaptureCase>(channelIds.Length);
        for (int i = 0; i < channelIds.Length; i++)
        {
            captures.Add(new ProtocolCaptureCase(
                $"c{channelIds[i]}",
                Points[pointIndexes[i]],
                verdictIndexes[i] switch
                {
                    0 => CheckStatus.Passed,
                    1 => CheckStatus.Warning,
                    2 => CheckStatus.Failed,
                    _ => (CheckStatus?)null
                }));
        }

        return new ProtocolCase(
            channels.ToArray(),
            both ? ListeningPosition.Both : ListeningPosition.Driver,
            captures.ToArray());
    }

    public static Arbitrary<DeembedCase> Deembeds() => Arb.From(
        from binCount in Gen.Choose(24, 96)
        from family in Gen.Elements(CrossoverFilterFamily.Butterworth, CrossoverFilterFamily.LinkwitzRiley,
            CrossoverFilterFamily.Bessel)
        from corner in Hundredths(20, 2_000)
        from kind in Gen.Choose(0, 2)
        from invert in Arb.Generate<bool>()
        from gain in Hundredths(-20, 0)
        from delay in Hundredths(0, 20)
        from rotation in Gen.Choose(0, 12)
        from plantAmplitudes in Gen.ArrayOf(binCount, Gen.Choose(-60, 0))
        from plantPhases in Gen.ArrayOf(binCount, Gen.Choose(-314, 314))
        select BuildDeembed(binCount, family, kind, corner, invert, gain, delay, rotation, plantAmplitudes, plantPhases));

    private static DeembedCase BuildDeembed(
        int binCount,
        CrossoverFilterFamily family,
        int kind,
        double corner,
        bool invert,
        double gain,
        double delay,
        int rotationSteps,
        int[] amplitudes,
        int[] phases)
    {
        // A slope the family really offers, so the chain is one the device could be running.
        IReadOnlyList<int> offered = CrossoverFilter.SupportedSlopes(family);
        int slope = offered[offered.Count / 2];
        FilterSetting? highPass = kind is 0 or 2 ? new FilterSetting(family, slope, corner) : null;
        FilterSetting? lowPass = kind is 1 or 2
            ? new FilterSetting(family, slope, Math.Min(corner * 4.0, 3_000.0))
            : null;

        var frequencies = new double[binCount];
        for (int i = 0; i < binCount; i++)
        {
            frequencies[i] = 20.0 * Math.Pow(1_000.0, (double)i / Math.Max(1, binCount - 1));
        }

        var plant = new Complex[binCount];
        for (int i = 0; i < binCount; i++)
        {
            plant[i] = Complex.FromPolarCoordinates(
                Math.Pow(10.0, amplitudes[i] / 20.0), phases[i] / 100.0);
        }

        var chain = new DeclaredChain(
            HighPass: highPass,
            LowPass: lowPass,
            Invert: invert,
            GainDb: gain,
            DelayMs: delay,
            RotationDegrees: rotationSteps == 0 ? null : rotationSteps * 15.0,
            RotationReferenceHz: corner,
            AllPass: null);

        return new DeembedCase(frequencies, plant, chain, 48_000);
    }

    public static Arbitrary<SubResponseCase> SubResponses() => Arb.From(
        from cabinGain in Gen.Choose(-6, 18)
        from family in Gen.Elements(CrossoverFilterFamily.Butterworth, CrossoverFilterFamily.LinkwitzRiley)
        from slope in Gen.Elements(12, 24, 36, 48)
        from corner in Gen.Choose(15, 30)
        from hasSubsonic in Arb.Generate<bool>()
        from declared in Arb.Generate<bool>()
        from measuredFrom in Gen.Elements(10.0, 12.0, 15.0, 20.0)
        select new SubResponseCase(cabinGain, family, slope, corner, hasSubsonic, declared, measuredFrom));
}
