using Resonalyze.Tuning;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Diagnosis;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Junctions;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtask 14.3 (Req. 19.1–19.14): one synthetic case per cause of the trunk-bass diagnosis, each asserting that the cause
/// comes out on top and that its action carries the numbers the user dials, plus the clean case and the localization
/// statement. The inputs are built by hand — the diagnosis reads readings, it does not take them — so each case isolates
/// exactly one check.
/// </summary>
public sealed class TrunkBassDiagnosisTests
{
    // ---------------------------------------------------------------------------------------------------------------
    // One case per cause, in the design's priority order
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AnUndeclaredSubsonicComesFirstAndNamesTheDetectorsThreshold()
    {
        DiagnosisInputs inputs = Inputs(
            subsonicWarning: "Subsônico não declarado.",
            subsonicSlope: 24.0,
            subLevelOverTargetDb: 8.0);

        DiagnosisFinding top = Top(inputs);

        Assert.Equal(DiagnosisCause.SubsonicUndeclared, top.Cause);
        Assert.Equal(1, top.Priority);
        // The precondition outranks the level finding that also fired (Req. 19.10, 19.12).
        Assert.Contains(DiagnosisCause.SubLevel, Causes(inputs));
        Assert.Contains("24,0 dB/oct", top.Detail);
        Assert.Contains("18 dB/oct", top.Action);
        Assert.Contains("12", top.Action);
        Assert.Contains("20", top.Action);
    }

    [Fact]
    public void ACycleSkipNamesTheCyclesAndTheDelayToDialOnTheFront()
    {
        // 70 Hz has a 14,29 ms period; the current front sits one whole period before the best candidate.
        DiagnosisInputs inputs = Inputs(
            current: new DiagnosisCandidate(FrontShiftMs: 0.0, WorstWidthOct: 1.5, CrossingHz: 70.0),
            best: new DiagnosisCandidate(FrontShiftMs: 14.29, WorstWidthOct: 1.5, CrossingHz: 70.0));

        DiagnosisFinding top = Top(inputs);

        Assert.Equal(DiagnosisCause.CycleSkip, top.Cause);
        Assert.Equal(2, top.Priority);
        Assert.Contains("1 ciclo(s)", top.Title);
        // The action states the CORRECTION to apply, not the candidate's absolute shift (Req. 19.2, 19.11).
        Assert.Contains("Atrase toda a frente em 14,29 ms", top.Action);
        Assert.Contains("corrigindo o salto de 1 ciclo(s)", top.Action);
        Assert.Contains("sub está atrasado", top.Detail);
    }

    [Fact]
    public void ACycleSkipThatNeedsLessDelayTellsTheUserToReduceIt()
    {
        // The better candidate's front is EARLIER than the current one: the correction is a reduction, and telling the
        // user to "delay" would send them a whole cycle the wrong way (Req. 19.2, 19.11).
        DiagnosisInputs inputs = Inputs(
            current: new DiagnosisCandidate(FrontShiftMs: 14.29, WorstWidthOct: 1.5, CrossingHz: 70.0),
            best: new DiagnosisCandidate(FrontShiftMs: 0.0, WorstWidthOct: 1.5, CrossingHz: 70.0));

        DiagnosisFinding top = Top(inputs);

        Assert.Equal(DiagnosisCause.CycleSkip, top.Cause);
        Assert.Contains("Reduza o atraso de toda a frente em 14,29 ms", top.Action);
        Assert.DoesNotContain("Atrase", top.Action);
        Assert.Contains("sub está adiantado", top.Detail);
    }

    [Fact]
    public void ANarrowWidthReportsTheCurrentAndTheBestWidths()
    {
        DiagnosisInputs inputs = Inputs(
            current: new DiagnosisCandidate(FrontShiftMs: 3.0, WorstWidthOct: 0.6, CrossingHz: 70.0),
            best: new DiagnosisCandidate(FrontShiftMs: 3.0, WorstWidthOct: 1.4, CrossingHz: 70.0));

        DiagnosisFinding top = Top(inputs);

        Assert.Equal(DiagnosisCause.NarrowWidth, top.Cause);
        Assert.Equal(3, top.Priority);
        Assert.Contains("0,600 oitava", top.Detail);
        Assert.Contains("1,400 oitava", top.Detail);
        Assert.Contains("0,400 oitava", top.Action);
    }

    [Fact]
    public void ASubTooLoudNamesTheExcessAndTheCut()
    {
        DiagnosisInputs inputs = Inputs(subLevelOverTargetDb: 6.5);

        DiagnosisFinding top = Top(inputs);

        Assert.Equal(DiagnosisCause.SubLevel, top.Cause);
        Assert.Equal(4, top.Priority);
        Assert.Contains("6,5 dB", top.Detail);
        Assert.Contains("Corte o ganho do sub em 6,5 dB", top.Action);
    }

    [Fact]
    public void ALeakNamesTheReadingAndTheLowPassToAdvance()
    {
        DiagnosisInputs inputs = Inputs(
            leak: new LeakReading(PointDb: -18.0, WorstBandDb: -22.0, AnchorHz: 130.0, Leaks: true, Reason: null));

        DiagnosisFinding top = Top(inputs);

        Assert.Equal(DiagnosisCause.SubLeak, top.Cause);
        Assert.Equal(5, top.Priority);
        Assert.Contains("-18,0 dB", top.Detail);
        Assert.Contains("130 Hz", top.Detail);
        // The anchor is the frequency actually evaluated, so the suggested corner is half of it (Req. 19.5).
        Assert.Contains("65 Hz", top.Action);
    }

    [Fact]
    public void DistortionNamesTheHarmonicItsFundamentalAndTheFrequencyItIrradiates()
    {
        DiagnosisInputs inputs = Inputs(distortion: Distortion(
            hd2: 0.15, thd: 0.15, fundamentalHz: 50.0));

        DiagnosisFinding top = Top(inputs);

        Assert.Equal(DiagnosisCause.Distortion, top.Cause);
        Assert.Equal(6, top.Priority);
        Assert.Contains("15,0 %", top.Detail);
        Assert.Contains("10 %", top.Action);

        // Req. 19.14: the measured harmonic is tied to its fundamental f and to the frequency it irradiates, n·f.
        HarmonicTone tone = Assert.Single(top.Harmonics);
        Assert.Equal(2, tone.Order);
        Assert.Equal(50.0, tone.FundamentalHz);
        Assert.Equal(100.0, tone.IrradiatedHz);
        Assert.Equal(15.0, tone.RatioPercent, 6);
        Assert.Contains("ordem 2", top.Detail);
        Assert.Contains("50 Hz", top.Detail);
        Assert.Contains("100 Hz", top.Detail);
    }

    [Fact]
    public void AThdOverTheLimitWithoutHd2StillReportsTheMeasuredOrders()
    {
        // HD2 stays under 10 % but THD passes it: THD aggregates orders and names no frequency, so the finding must carry
        // the orders that were actually measured, each with its fundamental f and the frequency it irradiates, n·f
        // (Req. 19.14).
        DiagnosisInputs inputs = Inputs(distortion: Distortion(
            hd2: 0.04, hd3: 0.09, hd4: 0.05, thd: 0.14, fundamentalHz: 50.0));

        DiagnosisFinding top = Top(inputs);

        Assert.Equal(DiagnosisCause.Distortion, top.Cause);
        Assert.Contains("4,0 %", top.Detail);
        Assert.Contains("14,0 %", top.Detail);

        // Every measured order travels with the finding, each tied to its own fundamental and irradiated frequency.
        Assert.Equal(3, top.Harmonics.Count);
        Assert.All(top.Harmonics, tone => Assert.Equal(50.0, tone.FundamentalHz));
        Assert.Contains(top.Harmonics, tone => tone.Order == 2 && tone.IrradiatedHz == 100.0);
        Assert.Contains(top.Harmonics, tone => tone.Order == 3 && tone.IrradiatedHz == 150.0);
        Assert.Contains(top.Harmonics, tone => tone.Order == 4 && tone.IrradiatedHz == 200.0);
        Assert.Contains("ordem 3 em 50 Hz irradia 150 Hz", top.Detail);
    }

    [Fact]
    public void HighOrderHarmonicsAreReportedAsPossibleVibration()
    {
        DiagnosisInputs inputs = Inputs(distortion: Distortion(hd4: 0.008, hd5: 0.006, fundamentalHz: 40.0));

        DiagnosisFinding top = Top(inputs);

        Assert.Equal(DiagnosisCause.Vibration, top.Cause);
        Assert.Equal(7, top.Priority);
        Assert.Contains("1,40 %", top.Detail);
        Assert.Contains("porta-malas", top.Action);
        // The action names how far the energy must fall to return to the 1 % limit.
        Assert.Contains("0,40 %", top.Action);

        // Both orders travel with the finding, each with its own irradiated frequency.
        Assert.Equal(2, top.Harmonics.Count);
        Assert.All(top.Harmonics, tone => Assert.Equal(40.0, tone.FundamentalHz));
        Assert.Contains(top.Harmonics, tone => tone.Order == 4 && tone.IrradiatedHz == 160.0);
        Assert.Contains(top.Harmonics, tone => tone.Order == 5 && tone.IrradiatedHz == 200.0);
    }

    [Fact]
    public void AWeakRawMidbassNamesTheBandAndTheDeficit()
    {
        // The raw midbass sits 9 dB under the target across 60–250 Hz; the levelling band is untouched, so the offset is 0.
        DiagnosisInputs inputs = Inputs(
            midbassRaw: Curve(hz => hz is >= 60.0 and <= 250.0 ? -9.0 : 0.0),
            midbassFiltered: Curve(_ => 0.0));

        DiagnosisFinding top = Top(inputs);

        Assert.Equal(DiagnosisCause.MidbassSupport, top.Cause);
        Assert.Equal(8, top.Priority);
        Assert.Contains("9,0 dB", top.Detail);
        // The band is named by its centre, the geometric mean of the third-octave window.
        Assert.Contains("63,5677856616 Hz", top.Detail);
        Assert.Contains("3,0 dB", top.Action);
    }

    [Fact]
    public void AnExcessiveCutNamesTheBandAndTheHighPassToAdvance()
    {
        // Only the FILTERED midbass is short between 130 and 250 Hz: the DSP is cutting what the driver can deliver.
        DiagnosisInputs inputs = Inputs(
            midbassRaw: Curve(_ => 0.0),
            midbassFiltered: Curve(hz => hz is >= 130.0 and <= 250.0 ? -5.0 : 0.0));

        DiagnosisFinding top = Top(inputs);

        Assert.Equal(DiagnosisCause.MidbassCut, top.Cause);
        Assert.Equal(9, top.Priority);
        Assert.Contains("5,0 dB", top.Detail);
        Assert.Contains("137,7302022667 Hz", top.Detail);
        Assert.Contains("69 Hz", top.Action);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The clean case and the localization statement
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ACleanRunSaysNoCauseWasFoundAndListsTheVerifiedValues()
    {
        DiagnosisInputs inputs = Inputs(
            current: new DiagnosisCandidate(FrontShiftMs: 3.0, WorstWidthOct: 1.6, CrossingHz: 70.0),
            best: new DiagnosisCandidate(FrontShiftMs: 3.0, WorstWidthOct: 1.6, CrossingHz: 70.0),
            leak: new LeakReading(PointDb: -30.0, WorstBandDb: -36.0, AnchorHz: 130.0, Leaks: false, Reason: null),
            subLevelOverTargetDb: 0.5,
            subsonicSlope: 6.0,
            midbassRaw: Curve(_ => 0.0),
            midbassFiltered: Curve(_ => 0.0),
            maxDelayMs: 20.0,
            frontDelayMs: 3.5);

        IReadOnlyList<DiagnosisFinding> findings = TrunkBassDiagnosis.Run(inputs);

        DiagnosisFinding only = Assert.Single(findings);
        Assert.Equal(DiagnosisCause.NoCauseFound, only.Cause);
        Assert.Contains("Nenhuma causa encontrada", only.Title);
        Assert.Contains("Valores verificados", only.Detail);
        // The values it actually verified are listed, not a generic "all good" (Req. 19.13).
        Assert.Contains("1,600 oitava", only.Detail);
        Assert.Contains("0,5 dB", only.Detail);
        Assert.Contains("6,0 dB/oct", only.Detail);
        Assert.Contains("-30,0 dB", only.Detail);
        Assert.Contains("atraso de grupo residual da junção de 3,50 ms", only.Detail);
        // Even the clean case carries a number to act on (Req. 19.11): the DSP's spare delay, which is the budget a delay
        // action would spend from — a different number from the junction's residual group delay, which is a phase reading.
        Assert.Contains("folga de delay no DSP", only.Action);
    }

    [Fact]
    public void APredictionNeverClaimsTheEarsEvidence()
    {
        DiagnosisInputs predicted = Inputs(location: DiagnosisLocation.RobustJunctionPredicted);
        DiagnosisInputs confirmed = Inputs(location: DiagnosisLocation.FrontalConfirmedByListening);

        Assert.Contains("previsão", TrunkBassDiagnosis.LocationStatement(predicted));
        Assert.DoesNotContain("confirmada", TrunkBassDiagnosis.LocationStatement(predicted));
        Assert.Contains("confirmada por escuta", TrunkBassDiagnosis.LocationStatement(confirmed));
    }

    [Fact]
    public void TheResidualDelayIsReportedWhateverTheChecksFind()
    {
        DiagnosisInputs available = Inputs(residualMs: 4.25);
        DiagnosisInputs unavailable = Inputs(residualMs: double.NaN, residualReason: "a fase não sustentou a leitura");

        Assert.Contains("atraso de grupo residual da junção de 4,25 ms", Top(available).Detail);
        Assert.Contains("atraso de grupo residual da junção indisponível", Top(unavailable).Detail);
        Assert.Contains("a fase não sustentou a leitura", Top(unavailable).Detail);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Ordering and robustness
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void FindingsComeOutInTheDesignsPriorityOrder()
    {
        // Every check that can fire at once, deliberately fed in the reverse of the design's order.
        DiagnosisInputs inputs = Inputs(
            current: new DiagnosisCandidate(FrontShiftMs: 0.0, WorstWidthOct: 0.5, CrossingHz: 70.0),
            best: new DiagnosisCandidate(FrontShiftMs: 14.29, WorstWidthOct: 1.4, CrossingHz: 70.0),
            leak: new LeakReading(PointDb: -18.0, WorstBandDb: -22.0, AnchorHz: 130.0, Leaks: true, Reason: null),
            subLevelOverTargetDb: 6.5,
            distortion: Distortion(hd2: 0.15, hd4: 0.008, hd5: 0.006, thd: 0.15, fundamentalHz: 50.0),
            subsonicWarning: "Subsônico não declarado.",
            subsonicSlope: 24.0,
            midbassRaw: Curve(hz => hz is >= 60.0 and <= 250.0 ? -9.0 : 0.0),
            midbassFiltered: Curve(hz => hz is >= 130.0 and <= 250.0 ? -5.0 : 0.0));

        IReadOnlyList<DiagnosisFinding> findings = TrunkBassDiagnosis.Run(inputs);

        Assert.Equal(
            new[]
            {
                DiagnosisCause.SubsonicUndeclared,
                DiagnosisCause.CycleSkip,
                DiagnosisCause.NarrowWidth,
                DiagnosisCause.SubLevel,
                DiagnosisCause.SubLeak,
                DiagnosisCause.Distortion,
                DiagnosisCause.Vibration,
                DiagnosisCause.MidbassSupport,
                DiagnosisCause.MidbassCut
            },
            findings.Select(finding => finding.Cause).ToArray());
        Assert.Equal(findings.Select(finding => finding.Priority).OrderBy(priority => priority), findings.Select(finding => finding.Priority));
        Assert.All(findings, finding => Assert.False(string.IsNullOrWhiteSpace(finding.Action)));
    }

    [Fact]
    public void MissingReadingsAreSkippedAndNeverReportedAsAPass()
    {
        // No junction, no leak, no distortion, no midbass curves: only the residual delay was read. That is NOT a clean
        // pass — the run verified nothing, and saying "nada a ajustar" would tell the user the car is fine on the strength
        // of no evidence at all (Req. 19.13).
        DiagnosisInputs inputs = new(
            Current: null,
            Best: null,
            Leak: null,
            SubLevelOverTargetDb: null,
            Distortion: null,
            SubsonicWarning: null,
            SubsonicSlopeDbPerOctave: null,
            ResidualGroupDelayMs: 2.0,
            ResidualGroupDelayReason: null,
            MidbassRawDb: Array.Empty<CurveValue>(),
            TargetDb: Array.Empty<double?>(),
            MidbassFilteredDb: Array.Empty<CurveValue>());

        DiagnosisFinding only = Assert.Single(TrunkBassDiagnosis.Run(inputs));

        Assert.Equal(DiagnosisCause.NotVerified, only.Cause);
        Assert.DoesNotContain("Nenhuma causa encontrada", only.Title);
        Assert.DoesNotContain("Nada a ajustar", only.Action);
        Assert.Contains("atraso de grupo residual da junção de 2,00 ms", only.Detail);
        // Nothing else was verified, so nothing else is claimed.
        Assert.DoesNotContain("Largura_30", only.Detail);
        Assert.DoesNotContain("vazamento", only.Detail);
    }

    [Fact]
    public void AMidbassThatCouldNotBeComparedToTheTargetIsNotACoverageClaim()
    {
        // The response is finite at 160 Hz, but the target has no value there: no third-octave band of either midbass
        // check can be compared. A finite curve is NOT a pass — the run must say it verified nothing (Req. 19.13).
        AssertUnverifiedWithoutTargetComparison(filtered: false);
        AssertUnverifiedWithoutTargetComparison(filtered: true);
    }

    [Fact]
    public void AMidbassThatWasComparedAndFitsIsACleanRun()
    {
        // The control: the same response, now with a target that covers it. The comparison happens, every band fits, and
        // the run is a legitimate clean pass that names what it verified. The response is finite across the LEVELLING band
        // too — the offset the comparison is levelled against is read there, and a band with no reading at all leaves the
        // comparison unavailable rather than levelled against a 0 dB that was never measured.
        DiagnosisInputs inputs = Inputs(
            midbassRaw: Curve(hz => hz is >= 150.0 and <= 170.0 or >= 300.0 and <= 3_000.0 ? 0.0 : double.NaN),
            midbassFiltered: Curve(hz => hz is >= 150.0 and <= 170.0 or >= 300.0 and <= 3_000.0 ? 0.0 : double.NaN),
            targetAt: _ => 0.0);

        DiagnosisFinding only = Assert.Single(TrunkBassDiagnosis.Run(inputs));

        Assert.Equal(DiagnosisCause.NoCauseFound, only.Cause);
        Assert.Contains("midbass bruto cobre", only.Detail);
    }

    [Fact]
    public void ATerminalActionNamesTheChecksThatActuallyRan()
    {
        DiagnosisInputs unverified = new(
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
        DiagnosisInputs clean = Inputs(
            current: new DiagnosisCandidate(FrontShiftMs: 3.0, WorstWidthOct: 1.6, CrossingHz: 70.0),
            residualMs: double.NaN,
            residualReason: "a fase não sustentou a leitura");

        // Both terminal states carry a factual count, so neither action is left without a number (Req. 19.11).
        DiagnosisFinding notVerified = Top(unverified);
        Assert.Equal(DiagnosisCause.NotVerified, notVerified.Cause);
        Assert.Contains("0 de 9 verificações concluídas", notVerified.Action);

        DiagnosisFinding noCause = Top(clean);
        Assert.Equal(DiagnosisCause.NoCauseFound, noCause.Cause);
        Assert.Contains("1 de 9 verificações concluídas", noCause.Action);
        Assert.Contains("sem folga de delay medida no DSP", noCause.Action);
    }

    // A response that is finite only around 160 Hz with a target that never covers it: nothing can be compared.
    private static void AssertUnverifiedWithoutTargetComparison(bool filtered)
    {
        IReadOnlyList<CurveValue> band = Curve(hz => hz is >= 150.0 and <= 170.0 ? 0.0 : double.NaN);
        var empty = Array.Empty<CurveValue>();
        DiagnosisInputs inputs = Inputs(
            midbassRaw: filtered ? empty : band,
            midbassFiltered: filtered ? band : empty,
            targetAt: _ => null);

        DiagnosisFinding only = Assert.Single(TrunkBassDiagnosis.Run(inputs));

        Assert.Equal(DiagnosisCause.NotVerified, only.Cause);
        Assert.DoesNotContain("cobre", only.Detail);
        Assert.DoesNotContain("Nenhuma causa encontrada", only.Title);
    }

    [Fact]
    public void OneReadCheckIsEnoughToClaimACleanRun()
    {
        // The width was read and passed; the rest was not read at all. The run may say no cause was found, and it lists
        // only what it actually verified (Req. 19.13).
        DiagnosisInputs inputs = Inputs(
            current: new DiagnosisCandidate(FrontShiftMs: 3.0, WorstWidthOct: 1.6, CrossingHz: 70.0));

        DiagnosisFinding only = Assert.Single(TrunkBassDiagnosis.Run(inputs));

        Assert.Equal(DiagnosisCause.NoCauseFound, only.Cause);
        Assert.Contains("1,600 oitava", only.Detail);
        Assert.DoesNotContain("vazamento", only.Detail);
    }

    [Fact]
    public void NonFiniteReadingsDoNotThrowAndDoNotFire()
    {
        DiagnosisInputs inputs = Inputs(
            current: new DiagnosisCandidate(FrontShiftMs: double.NaN, WorstWidthOct: double.NaN, CrossingHz: double.NaN),
            best: new DiagnosisCandidate(FrontShiftMs: double.NaN, WorstWidthOct: double.NaN, CrossingHz: double.NaN),
            leak: new LeakReading(double.NaN, double.NaN, double.NaN, Leaks: false, Reason: "sem leitura"),
            subLevelOverTargetDb: double.NaN,
            subsonicSlope: double.NaN,
            residualMs: double.NaN);

        IReadOnlyList<DiagnosisFinding> findings = TrunkBassDiagnosis.Run(inputs);

        // Nothing was readable, so nothing was verified: the run says so instead of claiming a clean pass (Req. 19.13).
        Assert.Equal(DiagnosisCause.NotVerified, Assert.Single(findings).Cause);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Fixtures
    // ---------------------------------------------------------------------------------------------------------------

    private static DiagnosisFinding Top(DiagnosisInputs inputs) => TrunkBassDiagnosis.Run(inputs)[0];

    private static string[] Causes(DiagnosisInputs inputs) =>
        TrunkBassDiagnosis.Run(inputs).Select(finding => finding.Cause).ToArray();

    private static DiagnosisInputs Inputs(
        DiagnosisCandidate? current = null,
        DiagnosisCandidate? best = null,
        LeakReading? leak = null,
        double? subLevelOverTargetDb = null,
        DistortionRecord? distortion = null,
        string? subsonicWarning = null,
        double? subsonicSlope = null,
        double residualMs = 3.5,
        string? residualReason = null,
        IReadOnlyList<CurveValue>? midbassRaw = null,
        IReadOnlyList<CurveValue>? midbassFiltered = null,
        DiagnosisLocation location = DiagnosisLocation.Undetermined,
        Func<double, double?>? targetAt = null,
        double? maxDelayMs = null,
        double? frontDelayMs = null)
    {
        IReadOnlyList<CurveValue> raw = midbassRaw ?? Array.Empty<CurveValue>();
        IReadOnlyList<CurveValue> filtered = midbassFiltered ?? Array.Empty<CurveValue>();

        // The target is on the RAW curve's grid, flat at 0 dB by default. A case that needs the target to have NO value in
        // a band passes targetAt, which is how "a comparison that never happened" is exercised.
        IReadOnlyList<CurveValue> targetGrid = raw.Count > 0 ? raw : filtered;
        IReadOnlyList<double?> target = targetGrid.Count > 0
            ? Array.AsReadOnly(targetGrid
                .Select(point => targetAt is null ? (double?)0.0 : targetAt(point.X))
                .ToArray())
            : Array.Empty<double?>();

        return new DiagnosisInputs(
            Current: current,
            Best: best,
            Leak: leak,
            SubLevelOverTargetDb: subLevelOverTargetDb,
            Distortion: distortion,
            SubsonicWarning: subsonicWarning,
            SubsonicSlopeDbPerOctave: subsonicSlope,
            ResidualGroupDelayMs: residualMs,
            ResidualGroupDelayReason: residualReason,
            MidbassRawDb: raw,
            TargetDb: target,
            MidbassFilteredDb: filtered,
            Location: location,
            MaxDelayMs: maxDelayMs,
            FrontDelayMs: frontDelayMs);
    }

    // A response on a 1/12-octave ladder from 20 Hz to 4 kHz, so the levelling band (300 Hz–3 kHz) and every band the
    // checks read are populated.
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

    // A distortion record with only the orders the case needs; a null ratio is a bin the analyser could not read.
    private static DistortionRecord Distortion(
        double? hd2 = null,
        double? hd3 = null,
        double? hd4 = null,
        double? hd5 = null,
        double? thd = null,
        double fundamentalHz = 50.0)
    {
        double[] frequencies = [fundamentalHz];
        var harmonics = new Dictionary<int, double?[]>();
        if (hd2 is { } second)
        {
            harmonics[2] = [second];
        }

        if (hd3 is { } third)
        {
            harmonics[3] = [third];
        }

        if (hd4 is { } fourth)
        {
            harmonics[4] = [fourth];
        }

        if (hd5 is { } fifth)
        {
            harmonics[5] = [fifth];
        }

        return new DistortionRecord(
            FrequenciesHz: frequencies,
            FundamentalDb: [0.0],
            HarmonicRatio: harmonics,
            ThdRatio: [thd],
            NoiseFloorRatio: [null],
            UnreliableOrders: Array.Empty<int>(),
            Warnings: Array.Empty<string>());
    }
}
