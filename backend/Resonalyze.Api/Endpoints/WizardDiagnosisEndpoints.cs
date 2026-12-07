using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Diagnosis;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Api.Endpoints;

/// <summary>One measured harmonic component as the API shows it (Req. 19.14): its order, the fundamental it was measured
/// at and the frequency it irradiates, n·f, in Hz.</summary>
public sealed record HarmonicToneDto(int Order, double FundamentalHz, double IrradiatedHz, double RatioPercent);

/// <summary>One finding of the trunk-bass diagnosis as the API shows it (Req. 19.11, 19.12).</summary>
public sealed record DiagnosisFindingDto(
    string Cause,
    int Priority,
    double Severity,
    string Title,
    string Detail,
    string Action,
    IReadOnlyList<HarmonicToneDto> Harmonics);

/// <summary>The trunk-bass diagnosis as the API shows it (Req. 19).</summary>
/// <param name="Findings">The findings, ordered by priority and then by severity (Req. 19.12).</param>
/// <param name="Location">Whether the frontal localization is a prediction or is confirmed by listening (Req. 19.14).</param>
/// <param name="LocationStatement">The same, as the user reads it, in Portuguese.</param>
/// <param name="ResidualGroupDelayMs">The residual delay available to the front, in ms; null when unavailable.</param>
/// <param name="ResidualGroupDelayReason">Why it is unavailable, in Portuguese; null when it is available.</param>
/// <param name="LeakCrossingHz">The acoustic crossing the leak reading is anchored at, in Hz, measured on the evaluated
/// configuration's own simulated pairs — PEQ included. Null when the ways do not cross, in which case the reading falls
/// back to the window's centre.</param>
public sealed record TrunkBassDiagnosisDto(
    IReadOnlyList<DiagnosisFindingDto> Findings,
    string Location,
    string LocationStatement,
    double? ResidualGroupDelayMs,
    string? ResidualGroupDelayReason,
    double? LeakCrossingHz = null);

/// <summary>Request body for <c>POST /api/wizard/diagnose-trunk-bass</c>.</summary>
/// <param name="RoundId">The round whose captures are diagnosed; the project's latest when null.</param>
/// <param name="SubChannelId">The subwoofer's channel; the project's only subwoofer when null.</param>
/// <param name="LeftMidbassChannelId">The left midbass; the project's own when null.</param>
/// <param name="RightMidbassChannelId">The right midbass; the project's own when null.</param>
/// <param name="SubAdjustDb">The user's subwoofer level over the target, limited to ±6 dB (Req. 18.6).</param>
/// <param name="FrontalConfirmedByListening">The user's own listening report for THIS configuration: the bass localizes
/// in front. Only this evidence may state a confirmed frontal localization (Req. 19.14).</param>
public sealed record DiagnoseTrunkBassRequest(
    string? RoundId = null,
    string? SubChannelId = null,
    string? LeftMidbassChannelId = null,
    string? RightMidbassChannelId = null,
    double SubAdjustDb = 0.0,
    bool FrontalConfirmedByListening = false);

/// <summary>
/// <c>POST /api/wizard/diagnose-trunk-bass</c> (Req. 19): runs the trunk-bass diagnosis over the open project's current
/// configuration version. The handler is static so a test calls it without a server.
/// </summary>
public static partial class WizardEndpoints
{
    /// <summary>Problem code of a diagnosis run with no measurement round.</summary>
    public const string DiagnoseNoRoundCode = "DIAGNOSE_NO_ROUND";

    /// <summary>Problem code of a diagnosis run whose round cannot be solved for the bass junction.</summary>
    public const string DiagnoseNoJunctionCode = "DIAGNOSE_NO_JUNCTION";

    /// <summary>Problem code of a diagnosis run with a non-finite subwoofer adjustment.</summary>
    public const string DiagnoseInvalidSubAdjustCode = "DIAGNOSE_INVALID_SUB_ADJUST";

    /// <summary>Problem code of a subwoofer adjustment outside the ±6 dB the level planner accepts (Req. 18.6).</summary>
    public const string DiagnoseSubAdjustOutOfRangeCode = "DIAGNOSE_SUB_ADJUST_OUT_OF_RANGE";

    /// <summary>The largest subwoofer adjustment the level planner accepts, in dB (Req. 18.6).</summary>
    public const double SubAdjustLimitDb = 6.0;

    /// <summary>
    /// The grid the diagnosis reads its curves on: the bass junction's own 96 points per octave, extended to 4 kHz so the
    /// levelling band of Req. 19.4 (300 Hz–3 kHz) is actually covered. The junction's decision grid stops at 630 Hz, which
    /// is right for the sum but would leave the levelled reference with no data at all.
    /// </summary>
    public static JunctionClass DiagnosisGrid { get; } = JunctionClass.Bass with { Grid = (20.0, 4_000.0) };

    /// <summary>Registers the diagnosis route beside the other wizard routes.</summary>
    public static IEndpointRouteBuilder MapDiagnosisEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost(
            "/api/wizard/diagnose-trunk-bass",
            (DiagnoseTrunkBassRequest? request, WizardSessionState state) => DiagnoseTrunkBass(request, state));
        return endpoints;
    }

    /// <summary>Runs the trunk-bass diagnosis for the open project's current configuration version.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is null.</exception>
    public static Results<JsonHttpResult<TrunkBassDiagnosisDto>, ProblemHttpResult> DiagnoseTrunkBass(
        DiagnoseTrunkBassRequest? request, WizardSessionState state) => DiagnoseTrunkBass(request, state, observe: null);

    /// <summary>
    /// The same handler, with a hook that sees the request the diagnosis really hands the solver — the production route
    /// always passes null. A test uses it to assert what the route computed (the front block's delay budget, the dialled
    /// filters) without having to infer it from the answer.
    /// </summary>
    /// <param name="request">The request body; null reads the defaults.</param>
    /// <param name="state">The open project.</param>
    /// <param name="observe">Called with the solver's request before it runs; null does nothing.</param>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is null.</exception>
    public static Results<JsonHttpResult<TrunkBassDiagnosisDto>, ProblemHttpResult> DiagnoseTrunkBass(
        DiagnoseTrunkBassRequest? request, WizardSessionState state, Action<SubSolveRequest>? observe)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new DiagnoseTrunkBassRequest();

        if (!double.IsFinite(request.SubAdjustDb))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Ajuste do sub inválido", DiagnoseInvalidSubAdjustCode,
                "O ajuste do sub precisa ser um número finito; o valor recebido não é.");
        }

        // Req. 18.6: the level planner refuses an adjustment outside ±6 dB, and the diagnosis reads the same level. The
        // route says so in Portuguese instead of letting the engine's ArgumentOutOfRangeException escape.
        if (Math.Abs(request.SubAdjustDb) > SubAdjustLimitDb)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Ajuste do sub fora da faixa", DiagnoseSubAdjustOutOfRangeCode,
                $"O ajuste do sub precisa ficar entre -{PtBr.Number(SubAdjustLimitDb, 0)} dB e " +
                $"+{PtBr.Number(SubAdjustLimitDb, 0)} dB; o valor recebido é {PtBr.Number(request.SubAdjustDb, 1)} dB.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);

        string? roundId = request.RoundId ?? project.Rounds.OrderBy(round => round.CreatedUtc).LastOrDefault()?.Id;
        if (string.IsNullOrWhiteSpace(roundId) || project.Round(roundId) is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem rodada", DiagnoseNoRoundCode,
                "O projeto ainda não tem nenhuma rodada de medição para diagnosticar.");
        }

        ChannelSetup? sub = ResolveChannel(project, request.SubChannelId, ChannelRole.Subwoofer, ChannelSide.Mono);
        if (sub is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem subwoofer", UnknownChannelCode,
                "O projeto não tem um canal de subwoofer.");
        }

        ChannelSetup? left = ResolveChannel(project, request.LeftMidbassChannelId, ChannelRole.Midbass, ChannelSide.Left);
        ChannelSetup? right = ResolveChannel(project, request.RightMidbassChannelId, ChannelRole.Midbass, ChannelSide.Right);
        if (left is null || right is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Sem midbass", UnknownChannelCode,
                "O projeto não tem os dois canais de midbass, esquerdo e direito.");
        }

        // The plants come from the round's captures, with each channel's declared chain divided out — the same reading the
        // sub-candidates route takes, so the diagnosis and the solution cannot disagree about the car.
        DeviceProfile profile = snapshot.Profile;
        IReadOnlyList<CaptureDocument> documents = ProjectMapper.ToCaptureDocuments(snapshot.Captures);

        var refusals = new List<SideRefusal>();
        Dictionary<string, CaptureDocument> CaptureSet(ChannelSetup channel) =>
            CapturesByPoint(documents, roundId, channel.ChannelId, refusals,
                capture => capture.HasLoopbackReference
                    ? UnavailableReason(project, documents, roundId, capture, profile)
                    : "a captura não tem referência temporal de loopback.");

        var subPoints = CaptureSet(sub);
        var leftPoints = CaptureSet(left);
        var rightPoints = CaptureSet(right);
        string? incomplete = MandatoryPointsRefusal(subPoints, leftPoints, rightPoints, left.ChannelId, right.ChannelId, refusals);
        if (incomplete is not null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Capturas insuficientes", InvalidRequestCode, incomplete);
        }

        BuiltSide leftBuilt = PairCaptures(project, documents, roundId, left, profile, subPoints, leftPoints);
        BuiltSide rightBuilt = PairCaptures(project, documents, roundId, right, profile, subPoints, rightPoints);
        if (leftBuilt.Refusals.Count > 0 || rightBuilt.Refusals.Count > 0)
        {
            string detail = string.Join(" | ", leftBuilt.Refusals.Concat(rightBuilt.Refusals).Select(DescribeRefusal));
            return ApiProblems.Create(StatusCodes.Status400BadRequest, "Junção indisponível", RefusedSumCode, detail);
        }

        // The configuration being EVALUATED is the project's current one, not the round's raw v0: the diagnosis answers
        // "why does the bass localize at the trunk in the configuration I have now", and reading v0 would describe a car
        // the user already changed. The round's own version stays the one the CAPTURES were taken under, which is what the
        // plants and the de-embedding need.
        string? captureVersionId = project.ConfigVersionOfRound(roundId)?.Id;
        string? currentVersionId = snapshot.CurrentConfigVersion?.Id ?? captureVersionId;
        ChannelConfig? subConfig = project.ChannelConfigFor(currentVersionId, sub.ChannelId);
        ChannelConfig? leftConfig = project.ChannelConfigFor(currentVersionId, left.ChannelId);
        ChannelConfig? rightConfig = project.ChannelConfigFor(currentVersionId, right.ChannelId);

        JunctionSide leftSide = leftBuilt.Side with
        {
            SideDelayMs = leftConfig?.DelayMs ?? 0.0,
            Filters = new MidbassFilters(leftConfig?.HighPass, leftConfig?.LowPass)
        };
        JunctionSide rightSide = rightBuilt.Side with
        {
            SideDelayMs = rightConfig?.DelayMs ?? 0.0,
            Filters = new MidbassFilters(rightConfig?.HighPass, rightConfig?.LowPass)
        };

        var filters = new SubFilters(
            SubHighPass: subConfig?.HighPass,
            SubLowPass: subConfig?.LowPass,
            MidbassHighPass: leftConfig?.HighPass,
            MidbassLowPass: leftConfig?.LowPass,
            SubLevelHighDb: profile.Grid.Gain.MaxDb);

        // The curves the diagnosis reads are taken on the extended grid, so the 300 Hz–3 kHz levelling band has data; the
        // solver keeps the junction's own decision grid, which is what its metrics are defined on.
        IReadOnlyList<double> grid = JunctionReader.GridOf(DiagnosisGrid);
        (IReadOnlyList<double?> targetDb, _) = BassTarget(snapshot.Target, grid);

        var solveRequest = new SubSolveRequest(
            Left: leftSide,
            Right: rightSide,
            Filters: filters,
            Profile: profile,
            // The delay budget belongs to the configuration being EVALUATED, exactly like its own delays: reading the
            // round's raw version here would let v1's channel delays sit under v0's ceiling (Req. 14.1, 14.6).
            Front: new FrontBlock(LargestInternalDelayMs(project, currentVersionId, sub.ChannelId)),
            JunctionClass: JunctionClass.Bass,
            TargetDb: targetDb,
            TopN: 3,
            SubArrival: ReadSubArrival(documents, roundId, sub.ChannelId),
            SubsonicWarning: SubsonicWarningOf(documents, roundId, sub.ChannelId));

        observe?.Invoke(solveRequest);

        SubSolveResult solved = SubIntegrationSolver.Solve(solveRequest);
        if (solved.Top.Count == 0)
        {
            string reason = solved.Warnings.Count > 0
                ? string.Join(" | ", solved.Warnings)
                : "O solver não entregou nenhum candidato para a junção do grave.";
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Junção não resolvida", DiagnoseNoJunctionCode, reason);
        }

        // The configuration being evaluated is the one the CURRENT version dials: the front's own delay against the sub,
        // with the polarity and the level the version declares. It is scored by the solver's own exact evaluation, so the
        // diagnosis reads the same metrics the fine-tune view would.
        //
        // The shift handed to the solver is ONLY the sub's own delay, negated: the solver simulates each midbass with
        // DelayMs = shift + side.SideDelayMs, and the sides above already carry the midbass channels' own delays. The
        // configuration's relative front-to-sub delay is therefore (front delay − sub delay) = (side.SideDelayMs − sub
        // delay), which is exactly what shift = −subDelay produces. Adding the front's delay here as well would count it
        // twice and score a car the user does not have.
        double frontGainDb = leftConfig?.GainDb ?? 0.0;
        double currentLevelDb = (subConfig?.GainDb ?? 0.0) - frontGainDb + request.SubAdjustDb;
        bool currentInvert = subConfig?.Invert ?? false;
        double currentShiftMs = -(subConfig?.DelayMs ?? 0.0);

        DiagnosisCandidate best = DiagnosisCandidate.From(solved.Top[0]);
        DiagnosisCandidate? current = CurrentCandidate(
            solveRequest, currentShiftMs, currentInvert, currentLevelDb, profile);

        // The sub's response through the chain the current version dials — its own filters, polarity, gain and delay, plus
        // the user's SubAdjustDb — so the level and the subsonic slope describe the configuration being evaluated and not
        // the bare plant (Req. 19.4).
        //
        // The spectra stay keyed by physical POINT, not only reduced to a median: the crossing the leak is anchored at has
        // to be measured on pairs of the SAME microphone, and only then may each way collapse to its spatial median.
        Dictionary<string, PointSpectrum> subByPoint = SubSpectra(
            project, documents, roundId, subPoints, profile, subConfig, request.SubAdjustDb);
        IReadOnlyList<CurveValue> subRaw = MedianCurve(subByPoint.Values.ToList());
        IReadOnlyList<CurveValue> midbassRaw = MedianCurve(MidbassSpectra(
            project, documents, roundId, (leftSide, left, Config: (ChannelConfig?)null),
            (rightSide, right, Config: (ChannelConfig?)null), profile));

        // Each side's filtered midbass, kept apart as well as together: the leak reads the two SIDES and the worst one
        // decides, so one side's clean reading never hides the other's (Req. 19.5).
        Dictionary<string, PointSpectrum> leftByPoint = SideSpectra(
            project, documents, roundId, (leftSide, left, leftConfig), profile);
        Dictionary<string, PointSpectrum> rightByPoint = SideSpectra(
            project, documents, roundId, (rightSide, right, rightConfig), profile);
        IReadOnlyList<CurveValue> leftFiltered = MedianCurve(leftByPoint.Values.ToList());
        IReadOnlyList<CurveValue> rightFiltered = MedianCurve(rightByPoint.Values.ToList());
        IReadOnlyList<CurveValue> midbassFiltered = MedianOfTwo(leftFiltered, rightFiltered);

        // The crossing is measured on the evaluated configuration's OWN simulated pairs, PEQ included. Taking it from the
        // solver's candidate would mix two cars: the candidate is evaluated with the cut filters alone, so its crossing
        // describes the car WITHOUT the bands the user dialled, while the magnitudes below describe the car WITH them —
        // and k, the point and the search band all follow that frequency (Req. 13.1, 19.5).
        double leakCrossingHz = CommonCrossingHz(subByPoint, leftByPoint, rightByPoint, JunctionClass.Bass);

        // The leak is read from the evaluated configuration's OWN curves, never from a candidate of the solver's top-N:
        // the solver is called with the filters alone, so its candidates carry no PEQ bank, and reusing one would report a
        // leak for a car without the bands the user actually dialled. The reading is the sub's magnitude over the
        // midbass's at 100·k Hz and over [125·k, 200·k] Hz, per side, the worst side deciding (Req. 15, 19.5).
        LeakReading? leak = LeakAtCurrent(
            new[] { subRaw, subRaw },
            new[] { leftFiltered, rightFiltered },
            leakCrossingHz,
            JunctionClass.Bass);

        // Req. 19.14: the prediction is about the configuration being EVALUATED, so it reads that configuration's own
        // width — never the best candidate's. A robust best candidate says nothing about the car as it is dialled now.
        DiagnosisLocation location = request.FrontalConfirmedByListening
            ? DiagnosisLocation.FrontalConfirmedByListening
            : current is { } evaluated && double.IsFinite(evaluated.WorstWidthOct) &&
              evaluated.WorstWidthOct >= TrunkBassDiagnosis.NarrowWidthOct
                ? DiagnosisLocation.RobustJunctionPredicted
                : DiagnosisLocation.Undetermined;

        var inputs = new DiagnosisInputs(
            Current: current,
            Best: best,
            Leak: leak,
            SubLevelOverTargetDb: SubLevelOverTarget(subRaw, midbassRaw, targetDb),
            Distortion: DistortionOf(documents, roundId, sub.ChannelId),
            SubsonicWarning: SubsonicWarningOf(documents, roundId, sub.ChannelId),
            SubsonicSlopeDbPerOctave: SubsonicSlopeOf(project, documents, roundId, subPoints, profile),
            ResidualGroupDelayMs: solved.Top[0].ResidualGroupDelayMs,
            ResidualGroupDelayReason: solved.Top[0].ResidualGroupDelayReason,
            MidbassRawDb: midbassRaw,
            TargetDb: targetDb,
            MidbassFilteredDb: midbassFiltered,
            Location: location);

        IReadOnlyList<DiagnosisFinding> findings = TrunkBassDiagnosis.Run(inputs);

        var dtos = new DiagnosisFindingDto[findings.Count];
        for (int i = 0; i < findings.Count; i++)
        {
            DiagnosisFinding finding = findings[i];
            var harmonics = new HarmonicToneDto[finding.Harmonics.Count];
            for (int h = 0; h < harmonics.Length; h++)
            {
                HarmonicTone tone = finding.Harmonics[h];
                harmonics[h] = new HarmonicToneDto(tone.Order, tone.FundamentalHz, tone.IrradiatedHz, tone.RatioPercent);
            }

            dtos[i] = new DiagnosisFindingDto(
                finding.Cause,
                finding.Priority,
                finding.Severity,
                finding.Title,
                finding.Detail,
                finding.Action,
                Array.AsReadOnly(harmonics));
        }

        return TypedResults.Json(
            new TrunkBassDiagnosisDto(
                Array.AsReadOnly(dtos),
                location.ToString(),
                TrunkBassDiagnosis.LocationStatement(inputs),
                Fn(solved.Top[0].ResidualGroupDelayMs),
                solved.Top[0].ResidualGroupDelayReason,
                Fn(leakCrossingHz)),
            JsonOptions,
            statusCode: StatusCodes.Status200OK);
    }

    // The configuration the version dials, scored by the solver's own exact evaluation. A shift the device's grid cannot
    // hold is NOT scored and NOT replaced by the best candidate: substituting the best candidate's reading would describe
    // a car the user does not have, and the diagnosis would then report a width the current configuration never produced.
    // The caller gets null, and every check that needs the current candidate is skipped rather than passed (Req. 19.13).
    private static DiagnosisCandidate? CurrentCandidate(
        SubSolveRequest request,
        double frontShiftMs,
        bool subInvert,
        double subLevelDb,
        DeviceProfile profile)
    {
        if (!double.IsFinite(frontShiftMs) || !double.IsFinite(subLevelDb))
        {
            return null;
        }

        int maxTicks = profile.Grid.MaxDelayTicks -
                       Math.Max(0, profile.Grid.ToDelayTicks(request.Front.LargestInternalDelayMs));
        if (maxTicks < 0)
        {
            return null;
        }

        int ticks;
        try
        {
            ticks = profile.Grid.ToDelayTicks(frontShiftMs);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }

        // A negative shift means the sub is delayed past the front, which the front's own grid cannot express: the
        // configuration is real but not scorable by this model, and saying so is better than scoring a clamped 0 ms.
        if (ticks < 0 || ticks > maxTicks)
        {
            return null;
        }

        try
        {
            JunctionScore score = SubIntegrationSolver.EvaluateAt(request, ticks, subInvert, subLevelDb, rotation: null);
            return new DiagnosisCandidate(profile.Grid.DelayMs(ticks), score.WorstWidthOct, score.CrossingHz);
        }
        catch (ArgumentOutOfRangeException)
        {
            // The solver's own validation refused the level or the shift: the configuration cannot be scored, and the
            // diagnosis must not pretend it was.
            return null;
        }
    }

    // The leak of the configuration being evaluated, read from its own simulated spectra — the only path, so no candidate
    // of the solver's top-N can stand in for a configuration it does not represent (Req. 19.5).
    // delivered candidates. The rule is the solver's own (Req. 15): the sub over the midbass at 100·k Hz and the worst bin
    // of [125·k, 200·k] Hz, k = max(1, fx/65), each SIDE the spatial median over its points and the WORST side deciding —
    // never one side's clean reading hiding the other's leak. The delay does not enter the leak, so the current
    // configuration's own chain is all that is needed.
    private static LeakReading? LeakAtCurrent(
        IReadOnlyList<IReadOnlyList<CurveValue>> subPerSide,
        IReadOnlyList<IReadOnlyList<CurveValue>> midbassPerSide,
        double crossingHz,
        JunctionClass junction)
    {
        double fx = double.IsFinite(crossingHz)
            ? crossingHz
            : (junction.CrossingWindow.Lo + junction.CrossingWindow.Hi) / 2.0;
        double k = Math.Max(1.0, fx / JunctionConstants.LeakAnchorHz);
        double pointHz = JunctionConstants.LeakPointMultiple * k;
        double bandLow = JunctionConstants.LeakBandLowMultiple * k;
        double bandHigh = JunctionConstants.LeakBandHighMultiple * k;

        double worstPoint = double.NegativeInfinity;
        double worstBand = double.NegativeInfinity;
        double bandWorstHz = double.NaN;
        bool any = false;
        for (int side = 0; side < subPerSide.Count && side < midbassPerSide.Count; side++)
        {
            IReadOnlyList<CurveValue> sub = subPerSide[side];
            IReadOnlyList<CurveValue> midbass = midbassPerSide[side];
            if (sub.Count == 0 || midbass.Count == 0)
            {
                continue;
            }

            double pointDb = SubMinusMidAt(sub, midbass, pointHz);
            if (double.IsFinite(pointDb))
            {
                worstPoint = any ? Math.Max(worstPoint, pointDb) : pointDb;
                any = true;
            }

            for (int i = 0; i < sub.Count && i < midbass.Count; i++)
            {
                double hz = sub[i].X;
                if (hz < bandLow || hz > bandHigh)
                {
                    continue;
                }

                double value = SubMinusMidAt(sub, midbass, hz);
                if (double.IsFinite(value) && value > worstBand)
                {
                    worstBand = value;
                    bandWorstHz = hz;
                }
            }
        }

        if (!any || !double.IsFinite(worstPoint))
        {
            return LeakReading.Unavailable("Não há resposta suficiente para medir o vazamento do sub.");
        }

        bool leaks = worstPoint > JunctionConstants.LeakDb || worstBand > JunctionConstants.UpperLeakDb;
        double anchorHz = double.IsFinite(bandWorstHz) ? bandWorstHz : pointHz;
        return new LeakReading(worstPoint, worstBand, anchorHz, leaks, null);
    }

    // The common acoustic crossing of the evaluated configuration, in Hz, measured the way the junction metrics measure it
    // (Req. 13.1): at each frequency, over the pairs of the SAME physical point, the mean POWER of each way is taken,
    // converted to dB, and the first descent through zero inside the bass crossing window is the crossing. The pairs are
    // read BEFORE either way collapses to its spatial median — a median of magnitudes is not the magnitude of a pair, and
    // reducing first would lose exactly the per-point pairs the crossing needs. NaN when the ways never cross; the caller
    // then falls back to the window's centre.
    private static double CommonCrossingHz(
        IReadOnlyDictionary<string, PointSpectrum> subByPoint,
        IReadOnlyDictionary<string, PointSpectrum> leftByPoint,
        IReadOnlyDictionary<string, PointSpectrum> rightByPoint,
        JunctionClass junction)
    {
        PointSpectrum? template = subByPoint.Values.FirstOrDefault();
        if (template is null || template.Count == 0)
        {
            return double.NaN;
        }

        int count = template.Count;
        var lowerPower = new double[count];
        var upperPower = new double[count];
        var pairCounts = new int[count];
        foreach (IReadOnlyDictionary<string, PointSpectrum> side in new[] { leftByPoint, rightByPoint })
        {
            foreach ((string pointId, PointSpectrum mid) in side)
            {
                if (!subByPoint.TryGetValue(pointId, out PointSpectrum? sub))
                {
                    continue;
                }

                for (int i = 0; i < count && i < sub.Count && i < mid.Count; i++)
                {
                    if (sub.Values[i] is not { } subValue || mid.Values[i] is not { } midValue)
                    {
                        continue;
                    }

                    double subSquare = subValue.Magnitude * subValue.Magnitude;
                    double midSquare = midValue.Magnitude * midValue.Magnitude;
                    if (!double.IsFinite(subSquare) || !double.IsFinite(midSquare))
                    {
                        continue;
                    }

                    lowerPower[i] += subSquare;
                    upperPower[i] += midSquare;
                    pairCounts[i]++;
                }
            }
        }

        var lower = new double[count];
        var upper = new double[count];
        for (int i = 0; i < count; i++)
        {
            bool usable = pairCounts[i] > 0 && lowerPower[i] > 0.0 && upperPower[i] > 0.0;
            lower[i] = usable ? 10.0 * Math.Log10(lowerPower[i] / pairCounts[i]) : double.NaN;
            upper[i] = usable ? 10.0 * Math.Log10(upperPower[i] / pairCounts[i]) : double.NaN;
        }

        int first = -1;
        int last = -1;
        for (int i = 0; i < count; i++)
        {
            double hz = template.FrequenciesHz[i];
            if (hz < junction.CrossingWindow.Lo || hz > junction.CrossingWindow.Hi)
            {
                continue;
            }

            if (first < 0)
            {
                first = i;
            }

            last = i;
        }

        if (first < 0)
        {
            return double.NaN;
        }

        int? crossing = JunctionMetrics.CrossingIndex(lower, upper, first, last);
        return crossing is { } index && index < count ? template.FrequenciesHz[index] : double.NaN;
    }

    // The sub's magnitude over the midbass's at <paramref name="hz"/>, in dB; NaN where either has no reading.
    private static double SubMinusMidAt(
        IReadOnlyList<CurveValue> sub, IReadOnlyList<CurveValue> midbass, double hz)
    {
        double? subDb = TrunkBassDiagnosis.ValueAt(sub, hz);
        double? midDb = TrunkBassDiagnosis.ValueAt(midbass, hz);
        return subDb is { } s && midDb is { } m && double.IsFinite(s) && double.IsFinite(m) ? s - m : double.NaN;
    }

    // The subwoofer's response on the diagnosis grid: the spatial median over its points of the plant, which already has
    // the declared chain divided out, through the chain the current version dials — its filters, polarity, gain and delay,
    // plus the user's SubAdjustDb. Without the chain the reading would describe the bare driver and the level check of
    // Req. 19.4 would compare a response the DSP never produces.
    private static IReadOnlyList<CurveValue> SubResponse(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        Dictionary<string, CaptureDocument> points,
        DeviceProfile profile,
        ChannelConfig? config,
        double subAdjustDb)
    {
        var spectra = SubSpectra(project, documents, roundId, points, profile, config, subAdjustDb);
        return MedianCurve(spectra.Values.ToList());
    }

    // The subwoofer's simulated spectra, one per usable point, on the diagnosis grid. The sub is mono, so its points are
    // shared by both sides; the leak still reads the two SIDES separately, through each side's own midbass points.
    private static Dictionary<string, PointSpectrum> SubSpectra(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        Dictionary<string, CaptureDocument> points,
        DeviceProfile profile,
        ChannelConfig? config,
        double subAdjustDb)
    {
        int processorRate = profile.Grid.ProcessorSampleRateHz;
        IPhaseRotationLaw law = ChainSimulator.LawFor(profile);
        double bessel = ChainSimulator.BesselCornerScaleOf(profile);
        // The declared PEQ bank travels with the chain: a band the user dialled shapes the response the DSP really
        // produces, and omitting it would make the level, the leak and the subsonic slope describe a car with no PEQ at
        // all (Req. 11.11, 19.4).
        ChannelChain? chain = config is null
            ? null
            : new ChannelChain(
                HighPass: config.HighPass,
                LowPass: config.LowPass,
                PeqBank: config.PeqBank,
                Invert: config.Invert,
                GainDb: config.GainDb + subAdjustDb,
                DelayMs: config.DelayMs,
                RotationDegrees: config.RotationDegrees,
                RotationReferenceHz: (config.HighPass ?? config.LowPass)?.FrequencyHz ?? 0.0,
                AllPass: config.AllPass);

        // Keyed by the canonical physical point, because the crossing pairs each way's reading at the SAME microphone.
        var spectra = new Dictionary<string, PointSpectrum>(points.Count, StringComparer.Ordinal);
        foreach ((string pointId, CaptureDocument capture) in points)
        {
            PointSpectrum? plant = PlantOf(
                project, documents, roundId, capture, profile, DiagnosisGrid, out _);
            if (plant is not null)
            {
                spectra[pointId] = chain is null
                    ? plant
                    : ChainSimulator.Simulate(plant, chain, processorRate, law, bessel);
            }
        }

        return spectra;
    }

    // The midbass's response on the diagnosis grid: the spatial median over the points of both sides. Without chains it is
    // the RAW plant; with them it is the plant through the chain each side's own channel dials (Req. 19.8, 19.9).
    //
    // The plants were read on the junction's own 20–630 Hz decision grid, which stops short of the 300 Hz–3 kHz band the
    // target is levelled on. The response is therefore re-read on the extended grid from the same captures, so the
    // levelling reference has data instead of being silently empty above 630 Hz.
    private static IReadOnlyList<CurveValue> MidbassResponse(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        (JunctionSide Side, ChannelSetup Channel, ChannelConfig? Config) left,
        (JunctionSide Side, ChannelSetup Channel, ChannelConfig? Config) right,
        DeviceProfile profile,
        IReadOnlyList<double> grid) =>
        MedianCurve(MidbassSpectra(project, documents, roundId, left, right, profile));

    // The midbass's simulated spectra, one per usable point of BOTH sides, on the diagnosis grid. The side is kept by the
    // caller through the per-side medians below, so the leak can read each side on its own.
    private static List<PointSpectrum> MidbassSpectra(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        (JunctionSide Side, ChannelSetup Channel, ChannelConfig? Config) left,
        (JunctionSide Side, ChannelSetup Channel, ChannelConfig? Config) right,
        DeviceProfile profile) =>
        SideSpectra(project, documents, roundId, left, profile).Values
            .Concat(SideSpectra(project, documents, roundId, right, profile).Values)
            .ToList();

    // One side's simulated midbass spectra on the diagnosis grid, through the chain that side's channel dials.
    private static Dictionary<string, PointSpectrum> SideSpectra(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        (JunctionSide Side, ChannelSetup Channel, ChannelConfig? Config) way,
        DeviceProfile profile)
    {
        int processorRate = profile.Grid.ProcessorSampleRateHz;
        IPhaseRotationLaw law = ChainSimulator.LawFor(profile);
        double bessel = ChainSimulator.BesselCornerScaleOf(profile);
        // The filtered path carries the side's declared PEQ bank as well: a band on the right midbass changes that side's
        // response, and with it the leak read against the sub (Req. 11.11, 19.5). The RAW path never reaches here — it is
        // simulated without a chain at all — so the support check of Req. 19.8 still reads the bare driver.
        ChannelChain? chain = way.Config is null
            ? null
            : new ChannelChain(
                HighPass: way.Config.HighPass,
                LowPass: way.Config.LowPass,
                PeqBank: way.Config.PeqBank,
                Invert: way.Config.Invert,
                GainDb: way.Config.GainDb,
                DelayMs: way.Config.DelayMs,
                RotationDegrees: way.Config.RotationDegrees,
                RotationReferenceHz: (way.Config.HighPass ?? way.Config.LowPass)?.FrequencyHz ?? 0.0,
                AllPass: way.Config.AllPass);

        var spectra = new Dictionary<string, PointSpectrum>(way.Side.Points.Count, StringComparer.Ordinal);
        foreach (JunctionPoint point in way.Side.Points)
        {
            PointSpectrum plant = ReReadOnDiagnosisGrid(
                project, documents, roundId, way.Channel.ChannelId, point, profile);
            spectra[point.PointId] = chain is null
                ? plant
                : ChainSimulator.Simulate(plant, chain, processorRate, law, bessel);
        }

        return spectra;
    }

    // The midbass plant of one point re-read on the diagnosis grid. The junction point only carries the spectrum already
    // read on the bass decision grid, so the capture is read again through the same de-embedding the junction used; a
    // capture that cannot be re-read keeps the decision-grid spectrum, which still covers 20–630 Hz.
    private static PointSpectrum ReReadOnDiagnosisGrid(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        string channelId,
        JunctionPoint point,
        DeviceProfile profile)
    {
        CaptureDocument? capture = documents.FirstOrDefault(candidate =>
            string.Equals(candidate.RoundId, roundId, StringComparison.Ordinal) &&
            string.Equals(candidate.ChannelId, channelId, StringComparison.Ordinal) &&
            candidate.Kind == CaptureKind.Acoustic &&
            TryCanonicalPoint(candidate.PointId, channelId, out string canonical) &&
            string.Equals(canonical, point.PointId, StringComparison.Ordinal));
        if (capture is null)
        {
            return point.Midbass.Spectrum;
        }

        PointSpectrum? plant = PlantOf(project, documents, roundId, capture, profile, DiagnosisGrid, out _);
        return plant ?? point.Midbass.Spectrum;
    }

    // The bin-by-bin median of the spectra's magnitudes, in dB; a bin without a finite reading in any spectrum stays null,
    // so a gap is never read as silence.
    private static IReadOnlyList<CurveValue> MedianCurve(IReadOnlyList<PointSpectrum> spectra)
    {
        if (spectra.Count == 0)
        {
            return Array.Empty<CurveValue>();
        }

        int count = spectra[0].Count;
        var values = new CurveValue[count];
        var column = new List<double>(spectra.Count);
        for (int i = 0; i < count; i++)
        {
            column.Clear();
            foreach (PointSpectrum spectrum in spectra)
            {
                if (i < spectrum.Count && spectrum[i].MagnitudeDb is var db && double.IsFinite(db))
                {
                    column.Add(db);
                }
            }

            values[i] = column.Count == 0
                ? new CurveValue(spectra[0].FrequenciesHz[i], null)
                : CurveValue.From(spectra[0].FrequenciesHz[i], Median(column));
        }

        return Array.AsReadOnly(values);
    }

    // The subwoofer's level over the LEVELLED target in 30–80 Hz, in dB (Req. 19.4): the spatial median of its response
    // less the target, where the target is first levelled on 300 Hz–3 kHz.
    //
    // The offset is read from the MIDBASS's response, never the sub's own: the sub is low-passed well below 300 Hz, so its
    // own reading there is the skirt of its low-pass, and levelling against that would make the excess cancel itself —
    // adding 6 dB to the sub would raise the numerator and the offset by the same 6 dB, and the finding would never move.
    // The system's passband above the bass is what "levelled" means.
    private static double? SubLevelOverTarget(
        IReadOnlyList<CurveValue> sub,
        IReadOnlyList<CurveValue> levellingReference,
        IReadOnlyList<double?> targetDb)
    {
        (double Lo, double Hi) band = TrunkBassDiagnosis.SubLevelBand;
        double offset = LevellingOffsetOf(levellingReference, targetDb);
        var excesses = new List<double>(sub.Count);
        for (int i = 0; i < sub.Count && i < targetDb.Count; i++)
        {
            double hz = sub[i].X;
            if (hz < band.Lo || hz > band.Hi || !sub[i].HasValue || targetDb[i] is not { } target)
            {
                continue;
            }

            double excess = sub[i].Y!.Value - (target + offset);
            if (double.IsFinite(excess))
            {
                excesses.Add(excess);
            }
        }

        return excesses.Count == 0 ? null : Median(excesses);
    }

    // The offset that levels the target against the sub's own response over 300 Hz–3 kHz, in dB. The sub's response is
    // the only curve the route has that reaches that band, and the levelling is a property of the car, not of the way it
    // is read from — so the same offset the midbass checks use is the one the level check uses.
    private static double LevellingOffsetOf(IReadOnlyList<CurveValue> response, IReadOnlyList<double?> targetDb) =>
        TrunkBassDiagnosis.LevellingOffsetDb(response, targetDb, TrunkBassDiagnosis.LevellingBand);

    // The slope the forgotten-subsonic detector measured between 12 and 20 Hz for the subwoofer's own capture, in dB/oct;
    // null when the capture does not reach that band or could not be read.
    private static double? SubsonicSlopeOf(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        Dictionary<string, CaptureDocument> points,
        DeviceProfile profile)
    {
        CaptureDocument? capture = null;
        foreach (CaptureDocument candidate in points.Values)
        {
            if (capture is null || candidate.CreatedUtc > capture.CreatedUtc)
            {
                capture = candidate;
            }
        }

        if (capture is null)
        {
            return null;
        }

        try
        {
            double[] impulse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
            DeclaredChain residual = project.ResidualChainFor(roundId, capture.ChannelId, capture.Id, documents);
            IReadOnlyList<CurveValue> magnitude = SubsonicMagnitude.FromCapture(
                impulse,
                capture.SampleRateHz,
                residual,
                profile.Grid.ProcessorSampleRateHz,
                besselCornerScale: ChainSimulator.BesselCornerScaleOf(profile),
                rotationLaw: profile.CanProposeRotation ? ChainSimulator.LawFor(profile) : null);

            double? slope = MagnitudeSlope.DbPerOctave(
                magnitude, ForgottenSubsonicDetector.LowHz, ForgottenSubsonicDetector.HighHz);
            return slope is { } value && double.IsFinite(value) ? value : null;
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException)
        {
            return null;
        }
    }

    // The subwoofer's measured harmonics for the round: the first capture that carries a distortion record (Req. 19.6,
    // 19.7). REW imports carry none, and the diagnosis then says nothing about distortion rather than assuming silence.
    private static DistortionRecord? DistortionOf(
        IReadOnlyList<CaptureDocument> documents, string roundId, string subChannelId)
    {
        foreach (CaptureDocument capture in documents)
        {
            if (string.Equals(capture.RoundId, roundId, StringComparison.Ordinal) &&
                string.Equals(capture.ChannelId, subChannelId, StringComparison.Ordinal) &&
                capture.Distortion is { } distortion)
            {
                return distortion;
            }
        }

        return null;
    }

    // The spatial median of two already-read side curves, bin by bin; a bin without a finite reading in either side stays
    // null, so a gap is never read as silence.
    private static IReadOnlyList<CurveValue> MedianOfTwo(IReadOnlyList<CurveValue> left, IReadOnlyList<CurveValue> right)
    {
        int count = Math.Min(left.Count, right.Count);
        var values = new CurveValue[count];
        for (int i = 0; i < count; i++)
        {
            bool hasLeft = left[i].HasValue;
            bool hasRight = right[i].HasValue;
            double? value = hasLeft && hasRight
                ? 0.5 * (left[i].Y!.Value + right[i].Y!.Value)
                : hasLeft ? left[i].Y : hasRight ? right[i].Y : null;
            values[i] = new CurveValue(left[i].X, value);
        }

        return Array.AsReadOnly(values);
    }

    private static double Median(List<double> values)
    {
        var sorted = values.ToArray();
        Array.Sort(sorted);
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : 0.5 * (sorted[middle - 1] + sorted[middle]);
    }
}