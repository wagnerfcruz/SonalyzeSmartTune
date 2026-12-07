using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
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
public sealed record TrunkBassDiagnosisDto(
    IReadOnlyList<DiagnosisFindingDto> Findings,
    string Location,
    string LocationStatement,
    double? ResidualGroupDelayMs,
    string? ResidualGroupDelayReason);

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
        DiagnoseTrunkBassRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new DiagnoseTrunkBassRequest();

        if (!double.IsFinite(request.SubAdjustDb))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Ajuste do sub inválido", DiagnoseInvalidSubAdjustCode,
                "O ajuste do sub precisa ser um número finito; o valor recebido não é.");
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

        string? versionId = project.ConfigVersionOfRound(roundId)?.Id;
        ChannelConfig? subConfig = project.ChannelConfigFor(versionId, sub.ChannelId);
        ChannelConfig? leftConfig = project.ChannelConfigFor(versionId, left.ChannelId);
        ChannelConfig? rightConfig = project.ChannelConfigFor(versionId, right.ChannelId);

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

        IReadOnlyList<double> grid = JunctionReader.GridOf(JunctionClass.Bass);
        IReadOnlyList<double?> targetDb = TargetOnGrid(snapshot.Target, grid);

        var solveRequest = new SubSolveRequest(
            Left: leftSide,
            Right: rightSide,
            Filters: filters,
            Profile: profile,
            Front: new FrontBlock(LargestInternalDelayMs(project, roundId, sub.ChannelId)),
            JunctionClass: JunctionClass.Bass,
            TargetDb: targetDb,
            TopN: 3,
            SubArrival: ReadSubArrival(documents, roundId, sub.ChannelId),
            SubsonicWarning: SubsonicWarningOf(documents, roundId, sub.ChannelId));

        SubSolveResult solved = SubIntegrationSolver.Solve(solveRequest);
        if (solved.Top.Count == 0)
        {
            string reason = solved.Warnings.Count > 0
                ? string.Join(" | ", solved.Warnings)
                : "O solver não entregou nenhum candidato para a junção do grave.";
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Junção não resolvida", DiagnoseNoJunctionCode, reason);
        }

        // The configuration being evaluated is the one the round's version dials: the front's own delay against the sub,
        // with the polarity and the level the version declares. It is scored by the solver's own exact evaluation, so the
        // diagnosis reads the same metrics the fine-tune view would.
        double frontGainDb = leftConfig?.GainDb ?? 0.0;
        double currentLevelDb = (subConfig?.GainDb ?? 0.0) - frontGainDb;
        bool currentInvert = subConfig?.Invert ?? false;
        double currentShiftMs = (leftConfig?.DelayMs ?? 0.0) - (subConfig?.DelayMs ?? 0.0);

        DiagnosisCandidate best = DiagnosisCandidate.From(solved.Top[0]);
        DiagnosisCandidate current = CurrentCandidate(
            solveRequest, currentShiftMs, currentInvert, currentLevelDb, profile, best);

        // The leak depends on the dialled filters and the level, never on the delay: the reading is the sub's magnitude
        // over the midbass's at 100·k Hz and over [125·k, 200·k] Hz. The solver only exposes it per candidate, so the one
        // whose polarity and level match the evaluated configuration is the reading of that configuration.
        LeakReading? leak = LeakOf(solved.Top, currentInvert, currentLevelDb);

        IReadOnlyList<CurveValue> subRaw = SubResponse(project, documents, roundId, subPoints, profile);
        IReadOnlyList<CurveValue> midbassRaw = MidbassResponse(
            leftSide, rightSide, configs: null, profile, grid);
        IReadOnlyList<CurveValue> midbassFiltered = MidbassResponse(
            leftSide, rightSide, (leftConfig, rightConfig), profile, grid);

        DiagnosisLocation location = request.FrontalConfirmedByListening
            ? DiagnosisLocation.FrontalConfirmedByListening
            : double.IsFinite(best.WorstWidthOct) && best.WorstWidthOct >= TrunkBassDiagnosis.NarrowWidthOct
                ? DiagnosisLocation.RobustJunctionPredicted
                : DiagnosisLocation.Undetermined;

        var inputs = new DiagnosisInputs(
            Current: current,
            Best: best,
            Leak: leak,
            SubLevelOverTargetDb: SubLevelOverTarget(subRaw, targetDb),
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
                solved.Top[0].ResidualGroupDelayReason),
            JsonOptions,
            statusCode: StatusCodes.Status200OK);
    }

    // The configuration the version dials, scored by the solver's own exact evaluation. A front delay the device's grid
    // cannot hold is not scored: the best candidate's own reading stands, which is the honest "what the junction can be"
    // rather than a number the device would never produce.
    private static DiagnosisCandidate CurrentCandidate(
        SubSolveRequest request,
        double frontShiftMs,
        bool subInvert,
        double subLevelDb,
        DeviceProfile profile,
        DiagnosisCandidate best)
    {
        int ticks = profile.Grid.ToDelayTicks(Math.Max(0.0, frontShiftMs));
        int maxTicks = profile.Grid.MaxDelayTicks -
                       Math.Max(0, profile.Grid.ToDelayTicks(request.Front.LargestInternalDelayMs));
        ticks = Math.Clamp(ticks, 0, Math.Max(0, maxTicks));

        try
        {
            JunctionScore score = SubIntegrationSolver.EvaluateAt(request, ticks, subInvert, subLevelDb, rotation: null);
            return new DiagnosisCandidate(profile.Grid.DelayMs(ticks), score.WorstWidthOct, score.CrossingHz);
        }
        catch (ArgumentOutOfRangeException)
        {
            return best;
        }
    }

    // The solver's reading of the evaluated configuration's leak: the candidate whose polarity matches and whose level is
    // nearest the dialled one. Every candidate of the call shares the dialled filters, which are what the leak is read
    // through, so the remaining freedom is the level alone.
    private static LeakReading? LeakOf(IReadOnlyList<SubCandidate> top, bool invert, double levelDb)
    {
        LeakReading? chosen = null;
        double distance = double.PositiveInfinity;
        foreach (SubCandidate candidate in top)
        {
            if (candidate.Leak is not { } leak)
            {
                continue;
            }

            double candidateDistance = (candidate.SubInvert == invert ? 0.0 : 100.0) +
                                       Math.Abs(candidate.SubLevelDb - levelDb);
            if (candidateDistance < distance)
            {
                distance = candidateDistance;
                chosen = leak;
            }
        }

        return chosen;
    }

    // The subwoofer's response on the bass grid: the spatial median over its points of the plant, which already has the
    // declared chain divided out, through the chain the version dials.
    private static IReadOnlyList<CurveValue> SubResponse(
        ProjectSnapshot project,
        IReadOnlyList<CaptureDocument> documents,
        string roundId,
        Dictionary<string, CaptureDocument> points,
        DeviceProfile profile)
    {
        var spectra = new List<PointSpectrum>(points.Count);
        foreach (CaptureDocument capture in points.Values)
        {
            PointSpectrum? plant = PlantOf(
                project, documents, roundId, capture, profile, JunctionClass.Bass, out _);
            if (plant is not null)
            {
                spectra.Add(plant);
            }
        }

        return MedianCurve(spectra);
    }

    // The midbass's response on the bass grid: the spatial median over the points of both sides. Without chains it is the
    // RAW plant; with them it is the plant through the chain each side's own channel dials (Req. 19.8, 19.9).
    private static IReadOnlyList<CurveValue> MidbassResponse(
        JunctionSide left,
        JunctionSide right,
        (ChannelConfig? Left, ChannelConfig? Right)? configs,
        DeviceProfile profile,
        IReadOnlyList<double> grid)
    {
        int processorRate = profile.Grid.ProcessorSampleRateHz;
        IPhaseRotationLaw law = ChainSimulator.LawFor(profile);
        double bessel = ChainSimulator.BesselCornerScaleOf(profile);

        var spectra = new List<PointSpectrum>(left.Points.Count + right.Points.Count);
        foreach ((JunctionSide side, ChannelConfig? config) in new[]
                 {
                     (left, configs?.Left), (right, configs?.Right)
                 })
        {
            ChannelChain? chain = config is null
                ? null
                : new ChannelChain(
                    HighPass: config.HighPass,
                    LowPass: config.LowPass,
                    Invert: config.Invert,
                    GainDb: config.GainDb,
                    DelayMs: config.DelayMs,
                    RotationDegrees: config.RotationDegrees,
                    RotationReferenceHz: (config.HighPass ?? config.LowPass)?.FrequencyHz ?? 0.0,
                    AllPass: config.AllPass);

            foreach (JunctionPoint point in side.Points)
            {
                spectra.Add(chain is null
                    ? point.Midbass.Spectrum
                    : ChainSimulator.Simulate(point.Midbass.Spectrum, chain, processorRate, law, bessel));
            }
        }

        return MedianCurve(spectra);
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

    // The subwoofer's level over the target in 30–80 Hz, in dB: the spatial median of its response less the target. The
    // target is anchored at 1 kHz by construction, so its 300 Hz–3 kHz portion IS the level reference the requirement
    // names (Req. 19.4).
    private static double? SubLevelOverTarget(IReadOnlyList<CurveValue> sub, IReadOnlyList<double?> targetDb)
    {
        (double Lo, double Hi) band = TrunkBassDiagnosis.SubLevelBand;
        var excesses = new List<double>(sub.Count);
        for (int i = 0; i < sub.Count && i < targetDb.Count; i++)
        {
            double hz = sub[i].X;
            if (hz < band.Lo || hz > band.Hi || !sub[i].HasValue || targetDb[i] is not { } target)
            {
                continue;
            }

            double excess = sub[i].Y!.Value - target;
            if (double.IsFinite(excess))
            {
                excesses.Add(excess);
            }
        }

        return excesses.Count == 0 ? null : Median(excesses);
    }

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

    // The target on the bass decision grid, so the level and the midbass checks read the same curve the planner does; a
    // flat 0 dB target when the project has none.
    private static IReadOnlyList<double?> TargetOnGrid(TargetSpec? spec, IReadOnlyList<double> grid)
    {
        if (spec is null)
        {
            var flat = new double?[grid.Count];
            for (int i = 0; i < flat.Length; i++)
            {
                flat[i] = 0.0;
            }

            return Array.AsReadOnly(flat);
        }

        TargetCurveResult read = TargetCurve.FromSpec(spec);
        return read.Curve is { } curve
            ? curve.Sample(grid)
            : Array.AsReadOnly(new double?[grid.Count]);
    }

    private static double Median(List<double> values)
    {
        var sorted = values.ToArray();
        Array.Sort(sorted);
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : 0.5 * (sorted[middle - 1] + sorted[middle]);
    }
}