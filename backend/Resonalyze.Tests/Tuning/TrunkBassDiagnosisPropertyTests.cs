using System.Text.RegularExpressions;
using FsCheck;
using FsCheck.Xunit;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Diagnosis;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Junctions;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Property 37 (Req. 19.11, 19.12): the diagnosis's findings come out in the design's fixed priority order, ties inside one
/// priority broken by the worse severity, and the answer never depends on the order the checks ran in. The oracle is the
/// requirement's own rule, written out pair by pair — not the diagnosis's comparison, which is what is under test.
/// </summary>
public sealed class TrunkBassDiagnosisPropertyTests
{
    private static readonly Regex Numeric = new(@"\d", RegexOptions.CultureInvariant);

    // Feature: car-audio-alignment-wizard, Property 37: Ordem dos achados do diagnóstico
    // **Validates: Requirements 19.11, 19.12**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(DiagnosisGenerators) })]
    public void FindingsComeOutByPriorityThenByWorseSeverityThenByCode(DiagnosisFindingCase sample)
    {
        IReadOnlyList<DiagnosisFinding> ordered = TrunkBassDiagnosis.Sort(sample.Findings);

        // Nothing is lost or invented: the answer is a permutation of what went in.
        Assert.Equal(sample.Findings.Count, ordered.Count);
        Assert.Equal(
            sample.Findings.Select(finding => finding.Cause).OrderBy(cause => cause, StringComparer.Ordinal),
            ordered.Select(finding => finding.Cause).OrderBy(cause => cause, StringComparer.Ordinal));

        // The requirement's own rule, checked on every pair: a finding never precedes one that must come before it.
        for (int i = 0; i < ordered.Count; i++)
        {
            for (int j = i + 1; j < ordered.Count; j++)
            {
                Assert.True(
                    MustPrecede(ordered[i], ordered[j]),
                    $"'{ordered[i].Cause}' (priority {ordered[i].Priority}, severity {ordered[i].Severity}) " +
                    $"came before '{ordered[j].Cause}' (priority {ordered[j].Priority}, severity {ordered[j].Severity})");
            }
        }

        // Req. 19.11: every finding carries a concrete action, and it names at least one number.
        Assert.All(ordered, finding =>
        {
            Assert.False(string.IsNullOrWhiteSpace(finding.Action));
            Assert.Matches(Numeric, finding.Action);
        });
    }

    // Feature: car-audio-alignment-wizard, Property 37: Ordem dos achados do diagnóstico
    // **Validates: Requirements 19.12**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(DiagnosisGenerators) })]
    public void TheOrderNeverDependsOnTheOrderTheChecksRanIn(DiagnosisFindingCase sample)
    {
        IReadOnlyList<DiagnosisFinding> ordered = TrunkBassDiagnosis.Sort(sample.Findings);

        // Every rotation and the reversal of the input must produce the same sequence: the sort is a function of the
        // findings, not of their arrival order.
        for (int shift = 0; shift < sample.Findings.Count; shift++)
        {
            var rotated = new List<DiagnosisFinding>(sample.Findings.Count);
            for (int i = 0; i < sample.Findings.Count; i++)
            {
                rotated.Add(sample.Findings[(i + shift) % sample.Findings.Count]);
            }

            Assert.Equal(Keys(ordered), Keys(TrunkBassDiagnosis.Sort(rotated)));
        }

        var reversed = sample.Findings.Reverse().ToArray();
        Assert.Equal(Keys(ordered), Keys(TrunkBassDiagnosis.Sort(reversed)));
    }

    // Feature: car-audio-alignment-wizard, Property 37: Ordem dos achados do diagnóstico
    // **Validates: Requirements 19.11, 19.12, 19.13**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(DiagnosisGenerators) })]
    public void ARunIsAlwaysOrderedAndEveryFindingCarriesANumber(DiagnosisInputsCase sample)
    {
        IReadOnlyList<DiagnosisFinding> findings = TrunkBassDiagnosis.Run(sample.Inputs);

        Assert.NotEmpty(findings);
        for (int i = 0; i < findings.Count; i++)
        {
            Assert.False(string.IsNullOrWhiteSpace(findings[i].Action));
            Assert.Matches(Numeric, findings[i].Action);
            Assert.False(string.IsNullOrWhiteSpace(findings[i].Title));
            Assert.False(string.IsNullOrWhiteSpace(findings[i].Detail));

            for (int j = i + 1; j < findings.Count; j++)
            {
                Assert.True(
                    MustPrecede(findings[i], findings[j]),
                    $"'{findings[i].Cause}' came before '{findings[j].Cause}'");
            }
        }

        // A clean run says so, and it is the ONLY finding when it appears: a real cause never travels beside it
        // (Req. 19.13). The same holds for the run that could not verify anything — it is never a clean pass.
        bool clean = findings.Any(finding => finding.Cause == DiagnosisCause.NoCauseFound);
        if (clean)
        {
            Assert.Single(findings);
            Assert.Contains("Nenhuma causa encontrada", findings[0].Title);
            Assert.Contains("Valores verificados", findings[0].Detail);
        }

        bool unverified = findings.Any(finding => finding.Cause == DiagnosisCause.NotVerified);
        if (unverified)
        {
            Assert.Single(findings);
            Assert.DoesNotContain("Nenhuma causa encontrada", findings[0].Title);
            Assert.DoesNotContain("Nada a ajustar", findings[0].Action);
            // The state names how many checks really ran — a factual zero, not a bare reassurance (Req. 19.11).
            Assert.Contains($"0 de {TrunkBassDiagnosis.CheckCount} verificações concluídas", findings[0].Action);
        }

        // The priority each finding carries is the design's own for its cause (Req. 19.12), checked against the
        // requirement's ladder written out here — not against the diagnosis's own table, which is what is under test.
        Assert.All(findings, finding =>
            Assert.Equal(DesignPriority(finding.Cause), finding.Priority));

        // And the sequence itself follows the requirement's ladder, read from the CAUSES alone: the oracle never consults
        // the priority the finding carries, so a wrong table cannot make the order look right.
        for (int i = 0; i < findings.Count; i++)
        {
            for (int j = i + 1; j < findings.Count; j++)
            {
                int left = DesignPriority(findings[i].Cause);
                int right = DesignPriority(findings[j].Cause);
                Assert.True(
                    left < right || (left == right && findings[i].Severity >= findings[j].Severity),
                    $"'{findings[i].Cause}' (prioridade {left}) veio antes de '{findings[j].Cause}' (prioridade {right})");
            }
        }
    }

    [Fact]
    public void TheUnverifiedStateCarriesItsFactualCount()
    {
        // A deterministic example of the branch the generator can now reach: no reading at all, so no claim of a clean run
        // (Req. 19.13). The action names 0 of the nine checks instead of a bare "nothing to adjust".
        DiagnosisInputs inputs = new(
            Current: null,
            Best: null,
            Leak: null,
            SubLevelOverTargetDb: null,
            Distortion: null,
            SubsonicWarning: null,
            SubsonicSlopeDbPerOctave: null,
            ResidualGroupDelayMs: double.NaN,
            ResidualGroupDelayReason: "a fase não sustentou a leitura",
            MidbassRawDb: Array.Empty<CurveValue>(),
            TargetDb: Array.Empty<double?>(),
            MidbassFilteredDb: Array.Empty<CurveValue>());

        DiagnosisFinding only = Assert.Single(TrunkBassDiagnosis.Run(inputs));

        Assert.Equal(DiagnosisCause.NotVerified, only.Cause);
        Assert.Equal(DesignPriority(only.Cause), only.Priority);
        Assert.Matches(Numeric, only.Action);
        Assert.Contains($"0 de {TrunkBassDiagnosis.CheckCount} verificações concluídas", only.Action);
        Assert.Contains("Refaça as capturas com referência de loopback", only.Action);
    }

    [Fact]
    public void TheCleanStateWithoutAResidualStillCarriesItsCount()
    {
        // The other terminal branch: one check really ran and passed, and the residual is unavailable. The action still
        // names a factual number — how many checks ran — so it never loses its only value (Req. 19.11).
        DiagnosisInputs inputs = new(
            Current: new DiagnosisCandidate(FrontShiftMs: 3.0, WorstWidthOct: 1.6, CrossingHz: 70.0),
            Best: null,
            Leak: null,
            SubLevelOverTargetDb: null,
            Distortion: null,
            SubsonicWarning: null,
            SubsonicSlopeDbPerOctave: null,
            ResidualGroupDelayMs: double.NaN,
            ResidualGroupDelayReason: "a fase não sustentou a leitura",
            MidbassRawDb: Array.Empty<CurveValue>(),
            TargetDb: Array.Empty<double?>(),
            MidbassFilteredDb: Array.Empty<CurveValue>());

        DiagnosisFinding only = Assert.Single(TrunkBassDiagnosis.Run(inputs));

        Assert.Equal(DiagnosisCause.NoCauseFound, only.Cause);
        Assert.Equal(DesignPriority(only.Cause), only.Priority);
        Assert.Matches(Numeric, only.Action);
        Assert.Contains($"1 de {TrunkBassDiagnosis.CheckCount} verificações concluídas", only.Action);
        Assert.Contains("sem atraso residual medido", only.Action);
    }

    // Req. 19.12's fixed order, written out independently of the diagnosis's own table: subsônico não declarado, Salto_de_
    // Ciclo, Largura_30 estreita, nível do sub, Vazamento_do_Sub, distorção, vibração, suporte do midbass, corte excessivo.
    // The two terminal states sort after every real cause, and the unverified run after the clean one.
    private static int DesignPriority(string cause) => cause switch
    {
        DiagnosisCause.SubsonicUndeclared => 1,
        DiagnosisCause.CycleSkip => 2,
        DiagnosisCause.NarrowWidth => 3,
        DiagnosisCause.SubLevel => 4,
        DiagnosisCause.SubLeak => 5,
        DiagnosisCause.Distortion => 6,
        DiagnosisCause.Vibration => 7,
        DiagnosisCause.MidbassSupport => 8,
        DiagnosisCause.MidbassCut => 9,
        DiagnosisCause.NotVerified => 10,
        DiagnosisCause.NoCauseFound => 11,
        _ => throw new ArgumentOutOfRangeException(nameof(cause), cause, "Causa fora da ordem do Requisito 19.12.")
    };

    // The requirement's rule, written independently of the diagnosis's comparison: priority ascending, then the worse
    // severity, then the code's ordinal order so the answer is total and deterministic.
    private static bool MustPrecede(DiagnosisFinding left, DiagnosisFinding right)
    {
        if (left.Priority != right.Priority)
        {
            return left.Priority < right.Priority;
        }

        if (left.Severity != right.Severity)
        {
            return left.Severity > right.Severity;
        }

        return string.CompareOrdinal(left.Cause, right.Cause) <= 0;
    }

    private static string[] Keys(IReadOnlyList<DiagnosisFinding> findings) =>
        findings.Select(finding => $"{finding.Cause}|{finding.Priority}|{finding.Severity}").ToArray();
}

/// <summary>A set of findings to order, drawn so ties in priority and in severity are common.</summary>
public sealed record DiagnosisFindingCase(IReadOnlyList<DiagnosisFinding> Findings);

/// <summary>The readings a diagnosis run takes, drawn around every threshold so both sides of each are exercised.</summary>
public sealed record DiagnosisInputsCase(DiagnosisInputs Inputs);

/// <summary>The generators of Property 37.</summary>
public static class DiagnosisGenerators
{
    private static readonly string[] Causes =
    [
        DiagnosisCause.SubsonicUndeclared,
        DiagnosisCause.CycleSkip,
        DiagnosisCause.NarrowWidth,
        DiagnosisCause.SubLevel,
        DiagnosisCause.SubLeak,
        DiagnosisCause.Distortion,
        DiagnosisCause.Vibration,
        DiagnosisCause.MidbassSupport,
        DiagnosisCause.MidbassCut,
        DiagnosisCause.NoCauseFound
    ];

    // A coarse severity ladder, so two findings of one priority tie often and the code's ordinal order is exercised.
    private static readonly double[] Severities = [0.0, 5.0, 5.0, 12.5, 12.5, 40.0, 99.0, 100.0];

    public static Arbitrary<DiagnosisFindingCase> FindingSets() => Arb.From(
        from count in Gen.Choose(0, 8)
        from causes in Gen.ArrayOf(count, Gen.Elements(Causes))
        from priorities in Gen.ArrayOf(count, Gen.Choose(1, 10))
        from severities in Gen.ArrayOf(count, Gen.Elements(Severities))
        select new DiagnosisFindingCase(Array.AsReadOnly(
            causes.Select((cause, index) => DiagnosisFinding.WithoutHarmonics(
                cause,
                priorities[index],
                severities[index],
                $"Achado {cause}.",
                $"Detalhe de {cause}.",
                $"Ação com o valor {priorities[index]} a ajustar.")).ToArray())));

    public static Arbitrary<DiagnosisInputsCase> Inputs() => Arb.From(
        from hasJunction in Arb.Generate<bool>()
        from currentShift in Gen.Choose(-40, 40)
        from bestShift in Gen.Choose(-40, 40)
        from currentWidth in Gen.Choose(0, 300)
        from bestWidth in Gen.Choose(0, 300)
        from crossing in Gen.Elements(45, 55, 63, 70, 80, 95)
        from hasLeak in Arb.Generate<bool>()
        from leakPoint in Gen.Choose(-40, 0)
        from leakBand in Gen.Choose(-40, 0)
        from anchor in Gen.Elements(80.0, 100.0, 130.0, 160.0)
        from subLevel in Gen.Choose(-60, 120)
        from hasDistortion in Arb.Generate<bool>()
        from hd2 in Gen.Choose(0, 400)
        from hd4 in Gen.Choose(0, 40)
        from hd5 in Gen.Choose(0, 40)
        from thd in Gen.Choose(0, 400)
        from subsonic in Arb.Generate<bool>()
        from slope in Gen.Choose(0, 400)
        from rawDeficit in Gen.Choose(0, 150)
        from filteredDeficit in Gen.Choose(0, 150)
        from residual in Gen.Choose(0, 100)
        from residualUnavailable in Arb.Generate<bool>()
        from targetCoverage in Gen.Elements(
            TargetCoverage.Full, TargetCoverage.None, TargetCoverage.BelowBand)
        from location in Gen.Elements(
            DiagnosisLocation.RobustJunctionPredicted,
            DiagnosisLocation.FrontalConfirmedByListening,
            DiagnosisLocation.Undetermined)
        select new DiagnosisInputsCase(Build(
            hasJunction, currentShift, bestShift, currentWidth, bestWidth, crossing,
            hasLeak, leakPoint, leakBand, anchor, subLevel,
            hasDistortion, hd2, hd4, hd5, thd,
            subsonic, slope, rawDeficit, filteredDeficit, residual, residualUnavailable, targetCoverage, location)));

    private static DiagnosisInputs Build(
        bool hasJunction,
        int currentShift,
        int bestShift,
        int currentWidth,
        int bestWidth,
        int crossing,
        bool hasLeak,
        int leakPoint,
        int leakBand,
        double anchor,
        int subLevel,
        bool hasDistortion,
        int hd2,
        int hd4,
        int hd5,
        int thd,
        bool subsonic,
        int slope,
        int rawDeficit,
        int filteredDeficit,
        int residual,
        bool residualUnavailable,
        TargetCoverage targetCoverage,
        DiagnosisLocation location)
    {
        DiagnosisCandidate? current = hasJunction
            ? new DiagnosisCandidate(currentShift / 10.0, currentWidth / 100.0, crossing)
            : null;
        DiagnosisCandidate? best = hasJunction
            ? new DiagnosisCandidate(bestShift / 10.0, bestWidth / 100.0, crossing)
            : null;

        LeakReading? leak = hasLeak
            ? new LeakReading(leakPoint / 2.0, leakBand / 2.0, anchor, Leaks: leakPoint / 2.0 > -24.0, Reason: null)
            : null;

        DistortionRecord? distortion = hasDistortion
            ? new DistortionRecord(
                FrequenciesHz: [50.0],
                FundamentalDb: [0.0],
                HarmonicRatio: new Dictionary<int, double?[]>
                {
                    [2] = [hd2 / 1000.0],
                    [4] = [hd4 / 1000.0],
                    [5] = [hd5 / 1000.0]
                },
                ThdRatio: [thd / 1000.0],
                NoiseFloorRatio: [null],
                UnreliableOrders: Array.Empty<int>(),
                Warnings: Array.Empty<string>())
            : null;

        IReadOnlyList<CurveValue> raw = Curve(hz => hz is >= 60.0 and <= 250.0 ? -rawDeficit / 10.0 : 0.0);
        IReadOnlyList<CurveValue> filtered = Curve(hz => hz is >= 130.0 and <= 250.0 ? -filteredDeficit / 10.0 : 0.0);

        // The target's coverage decides whether the two midbass checks can COMPARE at all: with no value in their band
        // they compare nothing, which must not be reported as coverage (Req. 19.13).
        IReadOnlyList<double?> target = Array.AsReadOnly(raw
            .Select(point => targetCoverage switch
            {
                TargetCoverage.None => (double?)null,
                TargetCoverage.BelowBand => point.X < 60.0 ? 0.0 : null,
                _ => 0.0
            })
            .ToArray());

        // A residual the phase could not support: the terminal clean state then has no delay to name, and its action must
        // still carry a factual number (Req. 19.11).
        double residualMs = residualUnavailable ? double.NaN : residual / 10.0;
        string? residualReason = residualUnavailable ? "a fase não sustentou a leitura" : null;

        return new DiagnosisInputs(
            Current: current,
            Best: best,
            Leak: leak,
            SubLevelOverTargetDb: subLevel / 10.0,
            Distortion: distortion,
            SubsonicWarning: subsonic ? "Subsônico não declarado." : null,
            SubsonicSlopeDbPerOctave: slope / 10.0,
            ResidualGroupDelayMs: residualMs,
            ResidualGroupDelayReason: residualReason,
            MidbassRawDb: raw,
            TargetDb: target,
            MidbassFilteredDb: filtered,
            Location: location);
    }

    /// <summary>How much of the midbass bands the target covers.</summary>
    public enum TargetCoverage
    {
        /// <summary>A target value at every frequency: both checks can compare.</summary>
        Full = 0,

        /// <summary>No target value anywhere: neither check can compare.</summary>
        None = 1,

        /// <summary>A target below 60 Hz only: neither check's band has a value.</summary>
        BelowBand = 2
    }

    private static IReadOnlyList<CurveValue> Curve(Func<double, double> level)
    {
        var points = new List<CurveValue>();
        double ratio = Math.Pow(2.0, 1.0 / 12.0);
        for (double hz = 20.0; hz <= 4_000.0; hz *= ratio)
        {
            points.Add(CurveValue.From(hz, level(hz)));
        }

        return Array.AsReadOnly(points.ToArray());
    }
}
