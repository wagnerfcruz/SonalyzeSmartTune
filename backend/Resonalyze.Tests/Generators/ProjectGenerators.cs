using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using FsCheck;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tests.Generators;

/// <summary>Input for Property 2: a valid project along with the unquantized double-precision IR and coherence arrays
/// before float32 base64 encoding.</summary>
public sealed record ProjectRoundTripCase(
    ProjectDocument Document,
    IReadOnlyList<double[]> RawImpulses,
    IReadOnlyList<double[]?> RawCoherences);

/// <summary>Input for Property 3: a sequence of configuration-version drafts whose original channel lists remain
/// mutable on the caller side so immutability after append can be verified.</summary>
public sealed record VersionAppendSequenceCase(
    IReadOnlyList<(ConfigVersion Draft, List<ChannelConfig> MutableChannels)> Drafts);

/// <summary>Wrapper for Property 4 so FsCheck uses our custom slug/adversarial string generator.</summary>
public sealed record ProjectIdCandidate(string? Value);

/// <summary>
/// FsCheck generators for project persistence (Properties 2–4).
/// </summary>
public static class ProjectGenerators
{
    private const string SlugChars = "abcdefghijklmnopqrstuvwxyz0123456789";

    private static readonly string[] PresetIds =
    [
        "steg-ss-dsp12",
        "helix-dsp-ultra-s",
        "jl-audio-twk-88",
        "amp-panacea-v1-v2"
    ];

    private static readonly string[] PointIds = ["p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9", "pa1", "pa2", "pa3"];
    private static readonly double[] AmplitudeScales = [0.0, 1e-20, 1e-8, 1e-4, 0.5, 1.0, 12.5, 1e5, 1e12];

    public static Arbitrary<ProjectRoundTripCase> RoundTripCases() =>
        RoundTripProjectGen().ToArbitrary();

    public static Arbitrary<VersionAppendSequenceCase> VersionSequences() =>
        VersionSequenceGen().ToArbitrary();

    public static Arbitrary<ProjectIdCandidate> IdCandidates() =>
        IdCandidateGen().ToArbitrary();

    private static Gen<ProjectRoundTripCase> RoundTripProjectGen() =>
        from projectId in ValidProjectIdGen()
        from name in Gen.Elements("Civic STEG", "Gol SQ", "Cabine Teste 1", "Projeto Áudio")
        from createdUtc in TimestampGen()
        from updatedDeltaMinutes in Gen.Choose(0, 5000)
        let updatedUtc = createdUtc.AddMinutes(updatedDeltaMinutes)
        from car in CarSetupGen()
        from profile in ProfileStateGen()
        from target in TargetSpecGen()
        from versionCount in Gen.Choose(1, 4)
        from versionDrafts in Gen.ListOf(versionCount, ConfigVersionDraftGen(car.Channels))
        let configVersions = BuildVersions(versionDrafts)
        from roundCount in Gen.Choose(0, 3)
        from rounds in Gen.ListOf(roundCount, RoundGen(configVersions))
        let distinctRounds = DeduplicateRounds(rounds)
        from captureCount in Gen.Choose(0, 4)
        from captureTuples in distinctRounds.Count == 0
            ? Gen.Constant(Array.Empty<(CaptureDocument Doc, double[] Ir, double[]? Coh)>())
            : Gen.ListOf(captureCount, CaptureGen(car.Channels, distinctRounds)).Select(items => items.ToArray())
        let captures = DeduplicateCaptures(captureTuples)
        from variantCount in Gen.Choose(0, 2)
        from variants in Gen.ListOf(variantCount, VariantGen(configVersions, car.Channels))
        let distinctVariants = DeduplicateVariants(variants)
        select new ProjectRoundTripCase(
            Document: new ProjectDocument(
                FormatVersion: ProjectDocument.CurrentFormatVersion,
                ProjectId: projectId,
                Name: name,
                CreatedUtc: createdUtc,
                UpdatedUtc: updatedUtc,
                Car: car,
                Profile: profile,
                Target: target,
                ConfigVersions: configVersions,
                Rounds: distinctRounds,
                Captures: captures.Select(c => c.Doc).ToArray(),
                Variants: distinctVariants),
            RawImpulses: captures.Select(c => c.Ir).ToArray(),
            RawCoherences: captures.Select(c => c.Coh).ToArray());

    private static Gen<VersionAppendSequenceCase> VersionSequenceGen() =>
        from count in Gen.Choose(1, 12)
        from items in Gen.ListOf(count, VersionWithAdversarialMetadataGen())
        select new VersionAppendSequenceCase(items.ToArray());

    private static Gen<(ConfigVersion Draft, List<ChannelConfig> MutableChannels)> VersionWithAdversarialMetadataGen() =>
        from badId in Gen.Elements("", "v99", "wrong", "v0")
        from badSeq in Gen.Choose(-5, 50)
        from kind in Gen.Elements(Enum.GetValues<ConfigKind>())
        from created in TimestampGen()
        from note in Gen.Elements<string?>(null, "v0 bruta", "alinhamento fino", "exportado")
        from solId in Gen.Elements<string?>(null, "sol-1", "cand-2")
        from chCount in Gen.Choose(1, 4)
        from chConfigs in Gen.ListOf(chCount, ChannelConfigGen("ch"))
        let uniqueChannels = DeduplicateChannelConfigs(chConfigs)
        let mutableList = new List<ChannelConfig>(uniqueChannels)
        select (
            new ConfigVersion(badId, badSeq, kind, created, note, solId, mutableList),
            mutableList);

    private static Gen<ProjectIdCandidate> IdCandidateGen() =>
        Gen.Frequency(
            Tuple.Create(4, ValidProjectIdGen().Select(s => new ProjectIdCandidate(s))),
            Tuple.Create(1, EdgeValidIdGen().Select(s => new ProjectIdCandidate(s))),
            Tuple.Create(3, AdversarialInvalidIdGen().Select(s => new ProjectIdCandidate(s))),
            Tuple.Create(2, Arb.Default.String().Generator.Select(s => new ProjectIdCandidate(s))));

    private static Gen<string> ValidProjectIdGen() =>
        from groupCount in Gen.Choose(1, 4)
        from groups in Gen.ListOf(groupCount, SlugGroupGen(1, 8))
        let candidate = string.Join("-", groups)
        select candidate.Length <= ProjectRepository.MaxIdLength
            ? candidate
            : candidate[..ProjectRepository.MaxIdLength].TrimEnd('-');

    private static Gen<string> EdgeValidIdGen() =>
        Gen.Elements(
            "a",
            "0",
            "a-b",
            "0-9-z",
            new string('a', 64),
            "civic-2026-steg-ss-dsp12");

    private static Gen<string?> AdversarialInvalidIdGen() =>
        Gen.Elements<string?>(
            null,
            "",
            " ",
            "Civic",
            "civic_steg",
            "ação",
            "-civic",
            "civic-",
            "civic--steg",
            "civic\n",
            "../civic",
            "..\\civic",
            "sub/civic",
            "civic\0steg",
            "civic.sstproj.json",
            "a\u00b2",
            new string('a', 65),
            new string('x', 63) + "-");

    private static Gen<string> SlugGroupGen(int minLen, int maxLen) =>
        from len in Gen.Choose(minLen, maxLen)
        from chars in Gen.ListOf(len, Gen.Elements(SlugChars.ToCharArray()))
        select new string(chars.ToArray());

    private static Gen<DateTimeOffset> TimestampGen() =>
        from days in Gen.Choose(0, 1000)
        from seconds in Gen.Choose(0, 86_399)
        from offsetHours in Gen.Elements(0, -3, 2)
        select new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.FromHours(offsetHours))
            .AddDays(days)
            .AddSeconds(seconds);

    private static Gen<CarSetup> CarSetupGen() =>
        from pos in Gen.Elements(ListeningPosition.Driver, ListeningPosition.Both)
        from steering in Gen.Elements(SteeringSide.Lhd, SteeringSide.Rhd)
        from count in Gen.Choose(1, 5)
        from roles in Gen.ListOf(count, Gen.Elements(Enum.GetValues<ChannelRole>()))
        from sides in Gen.ListOf(count, Gen.Elements(Enum.GetValues<ChannelSide>()))
        from hasTape in Gen.ListOf(count, Gen.Elements(false, true))
        from tapes in Gen.ListOf(count, Gen.Choose(50, 320))
        let channels = Enumerable.Range(0, count).Select(i => new ChannelSetup(
            ChannelId: $"ch-{i}",
            DisplayName: $"Canal {i + 1}",
            DspOutput: i + 1,
            Role: roles[i],
            Side: sides[i],
            TapeDistanceCm: hasTape[i] ? tapes[i] + 0.5 : null)).ToArray()
        select new CarSetup(pos, steering, channels);

    private static Gen<ProfileState> ProfileStateGen() =>
        from presetId in Gen.Elements(PresetIds)
        from maxDelayOverride in Gen.Elements<double?>(null, 15.0, 20.0)
        from gainVerified in Gen.Elements(false, true)
        from withFingerprint in Gen.Elements(false, true)
        from created in TimestampGen()
        select BuildProfileState(presetId, maxDelayOverride, gainVerified, withFingerprint, created);

    private static ProfileState BuildProfileState(
        string presetId,
        double? maxDelayOverride,
        bool gainVerified,
        bool withFingerprint,
        DateTimeOffset created)
    {
        DeviceProfile profile = DeviceProfile.FromPreset(presetId);
        if (maxDelayOverride is double delay)
        {
            profile = profile.WithUserValue(DeviceFactKeys.MaxDelayMs, delay);
        }

        FitError? err = gainVerified ? new FitError(0.2, 0.4, 1.5, 3.0) : null;
        if (gainVerified)
        {
            profile = profile.WithFingerprint(DeviceFactKeys.GainRange, new GainRange(-20.0, 0.0, 0.5), err!);
        }

        FingerprintReport? report = withFingerprint
            ? new FingerprintReport(
                created,
                [
                    new FingerprintFit(
                        "e1-hp-lr24",
                        DeviceFactKeys.FilterGrid,
                        JsonSerializer.SerializeToElement(new { family = "LinkwitzRiley", slope = 24 }),
                        JsonSerializer.SerializeToElement(new { family = "LinkwitzRiley", slope = 24 }),
                        new FitError(0.15, 0.3, 1.2, 2.5),
                        true,
                        "Filtro confirmado dentro do limite.")
                ])
            : null;

        return ProjectMapper.ToProfileState(profile, report);
    }

    private static Gen<TargetSpec?> TargetSpecGen() =>
        Gen.OneOf(
            Gen.Constant<TargetSpec?>(null),
            from boost in Gen.Choose(0, 8)
            from tilt in Gen.Choose(-4, 0)
            select (TargetSpec?)new TargetSpec(
                TargetKind.Parametric,
                "Alvo Paramétrico",
                new ParametricTarget(boost, 100.0, tilt * 0.5),
                Array.Empty<TargetPoint>()),
            Gen.Constant<TargetSpec?>(new TargetSpec(
                TargetKind.Imported,
                "alvo-rew.txt",
                null,
                [new TargetPoint(20.0, 4.0), new TargetPoint(1000.0, 0.0), new TargetPoint(20000.0, -3.5)])));

    private static Gen<ConfigVersion> ConfigVersionDraftGen(IReadOnlyList<ChannelSetup> channels) =>
        from kind in Gen.Elements(Enum.GetValues<ConfigKind>())
        from created in TimestampGen()
        from note in Gen.Elements<string?>(null, "nota teste")
        from solId in Gen.Elements<string?>(null, "sol-1")
        from configs in Gen.Sequence(channels.Select(c => ChannelConfigGen(c.ChannelId)))
        select new ConfigVersion("v0", 0, kind, created, note, solId, configs.ToArray());

    private static Gen<ChannelConfig> ChannelConfigGen(string prefixOrId) =>
        from delay in Gen.Choose(0, 2000).Select(t => t * 0.01)
        from invert in Gen.Elements(false, true)
        from gain in Gen.Choose(-40, 0).Select(g => g * 0.5)
        from hasHp in Gen.Elements(false, true)
        from hpFreq in Gen.Choose(20, 4000)
        from hasLp in Gen.Elements(false, true)
        from lpFreq in Gen.Choose(60, 12000)
        from rotation in Gen.Elements<double?>(null, 45.0, 180.0)
        from hasAp in Gen.Elements(false, true)
        from declared in Gen.Elements(false, true)
        select new ChannelConfig(
            ChannelId: prefixOrId,
            DelayMs: delay,
            Invert: invert,
            GainDb: gain,
            HighPass: hasHp ? new FilterSetting(CrossoverFilterFamily.Butterworth, 24, hpFreq) : null,
            LowPass: hasLp ? new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, lpFreq) : null,
            RotationDegrees: rotation,
            AllPass: hasAp ? new AllPassSetting(2, 250.0, 0.7071) : null,
            FiltersDeclared: declared);

    private static Gen<RoundDocument> RoundGen(IReadOnlyList<ConfigVersion> versions) =>
        from idNum in Gen.Choose(1, 20)
        from ver in Gen.Elements(versions.ToArray())
        from rate in Gen.Elements(48_000, 96_000, 192_000)
        from src in Gen.Elements(Enum.GetValues<CaptureSource>())
        from created in TimestampGen()
        select new RoundDocument($"r{idNum}", ver.Id, rate, src, created);

    private static Gen<(CaptureDocument Doc, double[] Ir, double[]? Coh)> CaptureGen(
        IReadOnlyList<ChannelSetup> channels,
        IReadOnlyList<RoundDocument> rounds) =>
        from idNum in Gen.Choose(1, 10_000)
        from channel in Gen.Elements(channels.ToArray())
        from point in Gen.Elements(PointIds)
        from round in Gen.Elements(rounds.ToArray())
        from kind in Gen.Elements(Enum.GetValues<CaptureKind>())
        from sumKind in Gen.Elements(Enum.GetValues<SumKind>())
        from len in Gen.Elements(16, 64, 128)
        from scale in Gen.Elements(AmplitudeScales)
        from irSign in Gen.ListOf(len, Gen.Choose(-1000, 1000))
        from hasCoh in Gen.Elements(false, true)
        from cohVals in Gen.ListOf(len, Gen.Choose(0, 1000))
        from hasLoop in Gen.Elements(false, true)
        from minPhase in Gen.Elements(false, true)
        from calApplied in Gen.Elements(false, true)
        from micPeak in Gen.Elements<double?>(null, -18.5, -6.2)
        from loopPeak in Gen.Elements<double?>(null, -12.0, -3.5)
        from clipping in Gen.Elements<bool?>(null, false, true)
        from hasQuality in Gen.Elements(false, true)
        from hasDistortion in Gen.Elements(false, true)
        from created in TimestampGen()
        let ir = irSign.Select(v => v / 1000.0 * scale).ToArray()
        let coh = hasCoh ? cohVals.Select(v => v / 1000.0).ToArray() : null
        let peakIdx = FindPeakIndex(ir)
        let quality = hasQuality
            ? new QualityVerdict(
                CheckStatus.Passed,
                [new QualityCheck("SNR", CheckStatus.Passed, "SNR adequado.", 42.5, 30.0)])
            : null
        let distortion = hasDistortion
            ? new DistortionRecord(
                [50.0, 100.0],
                [-3.5, -1.0],
                new Dictionary<int, double?[]> { [2] = [0.02, 0.015], [3] = [null, 0.005] },
                [0.02, 0.016],
                [0.0001, 0.0002],
                [4],
                ["Aviso sintético."])
            : null
        let doc = new CaptureDocument(
            Id: $"cap-{idNum}-{channel.ChannelId}-{point}",
            ChannelId: channel.ChannelId,
            PointId: point,
            RoundId: round.Id,
            Kind: kind,
            Sum: kind == CaptureKind.VerificationSum ? sumKind : null,
            SampleRateHz: round.SampleRateHz,
            PeakIndex: peakIdx,
            ImpulseFloat32Base64: Float32Base64.Encode(ir),
            CoherenceFloat32Base64: coh is null ? null : Float32Base64.Encode(coh),
            HasLoopbackReference: hasLoop,
            IsMinimumPhase: minPhase,
            CalibrationApplied: calApplied,
            LowFrequencyHz: 20.0,
            HighFrequencyHz: 20_000.0,
            Source: round.Source,
            MicPeakDbfs: micPeak,
            LoopbackPeakDbfs: loopPeak,
            Clipping: clipping,
            Quality: quality,
            Distortion: distortion,
            CreatedUtc: created)
        select (doc, ir, coh);

    private static Gen<VariantDocument> VariantGen(
        IReadOnlyList<ConfigVersion> versions,
        IReadOnlyList<ChannelSetup> channels) =>
        from idNum in Gen.Choose(1, 100)
        from ver in Gen.Elements(versions.ToArray())
        from configs in Gen.Sequence(channels.Select(c => ChannelConfigGen(c.ChannelId)))
        select new VariantDocument(
            Id: $"var-{idNum}",
            Name: $"Variante {idNum}",
            BaseConfigVersionId: ver.Id,
            Channels: configs.ToArray(),
            Origin: "wizard");

    private static IReadOnlyList<ConfigVersion> BuildVersions(IEnumerable<ConfigVersion> drafts) =>
        drafts.Select((draft, i) => draft with { Id = ConfigVersion.IdFor(i), Sequence = i }).ToArray();

    private static IReadOnlyList<RoundDocument> DeduplicateRounds(IEnumerable<RoundDocument> rounds) =>
        rounds.GroupBy(r => r.Id, StringComparer.Ordinal).Select(g => g.First()).ToArray();

    private static IReadOnlyList<(CaptureDocument Doc, double[] Ir, double[]? Coh)> DeduplicateCaptures(
        IEnumerable<(CaptureDocument Doc, double[] Ir, double[]? Coh)> captures) =>
        captures
            .Select((item, idx) => (item with { Doc = item.Doc with { Id = $"cap-{idx}-{item.Doc.ChannelId}" } }))
            .ToArray();

    private static IReadOnlyList<VariantDocument> DeduplicateVariants(IEnumerable<VariantDocument> variants) =>
        variants.GroupBy(v => v.Id, StringComparer.Ordinal).Select(g => g.First()).ToArray();

    private static IReadOnlyList<ChannelConfig> DeduplicateChannelConfigs(IEnumerable<ChannelConfig> configs) =>
        configs.Select((c, idx) => c with { ChannelId = $"ch-{idx}" }).ToArray();

    private static int FindPeakIndex(double[] ir)
    {
        int best = 0;
        double max = 0.0;
        for (int i = 0; i < ir.Length; i++)
        {
            double abs = Math.Abs(ir[i]);
            if (abs > max)
            {
                max = abs;
                best = i;
            }
        }

        return best;
    }
}
