using System.Globalization;
using Resonalyze.Tuning.Verification;

namespace Resonalyze.Tuning.Review;

/// <summary>Stable codes of a refused guided-decision operation (T30). Each names the kind of refusal, so the API
/// answers with a status and a code instead of guessing from a message.</summary>
public static class GuidedDecisionCodes
{
    /// <summary>The measured repeatability is missing, negative or not a finite number.</summary>
    public const string InvalidRepeatabilityCode = "GUIDED_INVALID_REPEATABILITY";

    /// <summary>The decision the request names does not exist in the project.</summary>
    public const string UnknownDecisionCode = "GUIDED_UNKNOWN_DECISION";

    /// <summary>The decision already carries its verdict; the first one is the one that stands.</summary>
    public const string AlreadyFinalizedCode = "GUIDED_ALREADY_FINALIZED";

    /// <summary>The measurement names a step the plan does not have.</summary>
    public const string UnknownStepCode = "GUIDED_UNKNOWN_STEP";

    /// <summary>The predictions cannot be replaced: control measurements were already attached.</summary>
    public const string SealedPredictionsCode = "GUIDED_SEALED_PREDICTIONS";

    /// <summary>The record does not hold together as content.</summary>
    public const string InvalidRecordCode = "GUIDED_INVALID_RECORD";

    /// <summary>A measurement carries a value that is not a finite number.</summary>
    public const string InvalidMeasurementCode = "GUIDED_INVALID_MEASUREMENT";

    /// <summary>The plan cannot name the candidate under trial: the review did not answer and the request named none.</summary>
    public const string NoCandidateCode = "GUIDED_NO_CANDIDATE";
}

/// <summary>A refused guided-decision operation (T30), with its stable code and the reason in Portuguese.</summary>
public sealed class GuidedDecisionRefusal(string code, string message) : Exception(message)
{
    /// <summary>One of <see cref="GuidedDecisionCodes"/>.</summary>
    public string Code { get; } = code;
}

/// <summary>Which engine a prediction, reading or error belongs to (T30).</summary>
public enum GuidedEngine
{
    /// <summary>The C# engine, through <c>SubIntegrationSolver</c>.</summary>
    CSharp = 0,

    /// <summary>The Python bench of the T29 review.</summary>
    Python = 1
}

/// <summary>What one guided measurement captures (T30), which is what lets the first trial separate the three causes
/// of a bass mismatch.</summary>
public enum GuidedTrialKind
{
    /// <summary>Close to a door, with the microphone at the driver's own plane: the emission next to the door.</summary>
    NearfieldDoor = 0,

    /// <summary>The subwoofer alone at the bench's fixed point.</summary>
    SoloSub = 1,

    /// <summary>One midbass alone at the bench's fixed point.</summary>
    SoloMidbass = 2,

    /// <summary>The sum the junction plays at the bench's fixed point.</summary>
    Sum = 3
}

/// <summary>The ways a guided step plays (T30). The planner never names a device channel: it names the role the
/// profile's topology gives it, so the same plan serves any hardware.</summary>
public enum GuidedWay
{
    /// <summary>The subwoofer alone.</summary>
    Subwoofer = 0,

    /// <summary>The left midbass alone.</summary>
    MidbassLeft = 1,

    /// <summary>The right midbass alone.</summary>
    MidbassRight = 2,

    /// <summary>Both ways of the junction together.</summary>
    Sum = 3
}

/// <summary>The verdict of a guided decision (T30). <see cref="Pending"/> is the state of a decision whose control
/// measurements were not yet read.</summary>
public enum GuidedVerdict
{
    /// <summary>The decision is open: the plan exists, the measurements do not.</summary>
    Pending = 0,

    /// <summary>The change to the divergent candidate was confirmed by the measurement and by the levelled A/B.</summary>
    ConfirmedChange = 1,

    /// <summary>The current candidate was confirmed: the measurement and the listening kept it.</summary>
    KeptOriginal = 2,

    /// <summary>One engine's prediction did not survive the measured sum: the trial found an engine error.</summary>
    RevealedEngineError = 3,

    /// <summary>The evidence is real but does not separate the candidates: a tie, never a forced winner.</summary>
    Tie = 4,

    /// <summary>The evidence is missing or inconclusive: the verdict says exactly what is missing.</summary>
    Inconclusive = 5
}

/// <summary>The cause of a bass mismatch the first trial can separate (T30).</summary>
public enum GuidedCauseKind
{
    /// <summary>Nothing the first trial covers explains the difference, or the trial's data is incomplete.</summary>
    None = 0,

    /// <summary>The emission next to the door already differs: the driver or the door itself.</summary>
    DoorEmission = 1,

    /// <summary>The emission at the door is fine but the level is lost along the path to the bench.</summary>
    PathLoss = 2,

    /// <summary>Both ways reach the bench but the sum loses energy at the junction.</summary>
    JunctionCancellation = 3
}

/// <summary>One candidate's predicted readings at one physical point, per engine (T30). The metrics are read on the
/// predicted sum, exactly as the T29 report publishes them, so the guided comparison never re-derives an engine's own
/// numbers.</summary>
/// <param name="Position">"central", "esquerdo" or "direito".</param>
/// <param name="PointId">The microphone point the prediction was read at.</param>
/// <param name="Side">"esquerdo" or "direito", as the report names the side.</param>
/// <param name="CSharpWidthOct">The C# Largura_30 at this point, in octaves; null when unavailable.</param>
/// <param name="PythonWidthOct">The Python Largura_30 at this point, in octaves; null when unavailable.</param>
/// <param name="CSharpLossDb">The C# Perda_de_Soma at this point, in dB; null when unavailable.</param>
/// <param name="PythonLossDb">The Python Perda_de_Soma at this point, in dB; null when unavailable.</param>
/// <param name="CSharpDipDb">The C# Vale at this point, in dB; null when unavailable.</param>
/// <param name="PythonDipDb">The Python Vale at this point, in dB; null when unavailable.</param>
public sealed record GuidedPointPrediction(
    string Position,
    string PointId,
    string Side,
    double? CSharpWidthOct,
    double? PythonWidthOct,
    double? CSharpLossDb,
    double? PythonLossDb,
    double? CSharpDipDb,
    double? PythonDipDb);

/// <summary>One candidate's prediction as the snapshot keeps it (T30): the aggregate metrics and the per-point
/// readings of both engines.</summary>
/// <param name="Key">The candidate's stable key.</param>
/// <param name="CSharpMarginOct">The C# Margin, in octaves; null when unavailable.</param>
/// <param name="PythonMarginOct">The Python Margin, in octaves; null when unavailable.</param>
/// <param name="Points">The per-point predictions.</param>
public sealed record GuidedCandidatePrediction(
    string Key,
    double? CSharpMarginOct,
    double? PythonMarginOct,
    IReadOnlyList<GuidedPointPrediction> Points);

/// <summary>One position's choice, per engine (T30).</summary>
/// <param name="Position">"central", "esquerdo" or "direito".</param>
/// <param name="CSharpChosen">The C# choice at this position; null when no candidate is comparable there.</param>
/// <param name="PythonChosen">The Python choice at this position; null when no candidate is comparable there.</param>
/// <param name="Agrees">True when both engines choose the same candidate at this position.</param>
public sealed record GuidedPositionChoice(
    string Position,
    string? CSharpChosen,
    string? PythonChosen,
    bool Agrees);

/// <summary>
/// The predictions as they stood BEFORE the presets were applied (T30): both engines' readings of every candidate at
/// every physical point, the candidate each engine chose, and the kind of divergence the T29 review found. The record
/// is written once; the decision refuses to replace it after the first control measurement is attached, so a prediction
/// can never be rewritten to match what was measured.
/// </summary>
/// <param name="CreatedUtc">When the snapshot was taken, in UTC.</param>
/// <param name="ContractVersion">The contract version both engines read.</param>
/// <param name="JunctionClassName">The junction's class name.</param>
/// <param name="ReviewStatus">What the T29 bench answered: "Ok", "Unavailable" or "Failed".</param>
/// <param name="ReviewMessage">The reason in Portuguese when the bench did not answer; null otherwise.</param>
/// <param name="Divergence">"Calculation", "Criterion", or null when the engines agree.</param>
/// <param name="CSharpChosen">The C# engine's choice; null when it had no candidate.</param>
/// <param name="PythonChosen">The Python bench's choice; null when it did not answer.</param>
/// <param name="CurrentCandidateKey">The candidate the car is dialled on when the snapshot is taken.</param>
/// <param name="Positions">The choice per physical position.</param>
/// <param name="Candidates">The per-candidate prediction of both engines.</param>
public sealed record GuidedPredictionSnapshot(
    DateTimeOffset CreatedUtc,
    string ContractVersion,
    string JunctionClassName,
    string ReviewStatus,
    string? ReviewMessage,
    string? Divergence,
    string? CSharpChosen,
    string? PythonChosen,
    string CurrentCandidateKey,
    IReadOnlyList<GuidedPositionChoice> Positions,
    IReadOnlyList<GuidedCandidatePrediction> Candidates)
{
    /// <summary>
    /// The candidate key a decision carries when no candidate can be named — the review did not answer and the request
    /// named none. It is a real, non-empty value on purpose: the project file requires the member, and an empty string
    /// would pass the record's own rules while breaking the document validator on the next load.
    /// </summary>
    public const string NoCandidateKey = "atual";

    /// <summary>True when the review answered and both engines agree.</summary>
    public bool EnginesAgree => string.Equals(ReviewStatus, "Ok", StringComparison.Ordinal) && Divergence is null;

    /// <summary>The candidate prediction named <paramref name="key"/>; null when the snapshot does not carry it.</summary>
    /// <param name="key">The candidate's key.</param>
    public GuidedCandidatePrediction? CandidateOf(string? key) =>
        key is null
            ? null
            : Candidates.FirstOrDefault(candidate => string.Equals(candidate.Key, key, StringComparison.Ordinal));

    /// <summary>
    /// The snapshot of a T29 report (T30). The metrics are copied from the report's own comparison, so the guided flow
    /// reads the engines' published readings and never recomputes them.
    /// </summary>
    /// <param name="report">The review's report.</param>
    /// <param name="currentCandidateKey">The candidate the car is dialled on; null for the C# engine's choice.</param>
    /// <param name="nowUtc">When the snapshot is taken; the current UTC time when null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is null.</exception>
    public static GuidedPredictionSnapshot FromReport(
        PythonReviewReport report, string? currentCandidateKey, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(report);

        var candidates = new List<GuidedCandidatePrediction>(report.Calculation.Count);
        foreach (PythonReviewCandidateComparison comparison in report.Calculation)
        {
            var points = new List<GuidedPointPrediction>(comparison.Points.Count);
            foreach (PythonReviewPointComparison point in comparison.Points)
            {
                points.Add(new GuidedPointPrediction(
                    point.Position,
                    point.PointId,
                    point.Side,
                    MetricOf(point, "widthOct")?.CSharp,
                    MetricOf(point, "widthOct")?.Python,
                    MetricOf(point, "lossDb")?.CSharp,
                    MetricOf(point, "lossDb")?.Python,
                    MetricOf(point, "dipDb")?.CSharp,
                    MetricOf(point, "dipDb")?.Python));
            }

            candidates.Add(new GuidedCandidatePrediction(
                comparison.Key,
                MetricOf(comparison, "marginOct")?.CSharp,
                MetricOf(comparison, "marginOct")?.Python,
                Array.AsReadOnly(points.ToArray())));
        }

        var positions = new List<GuidedPositionChoice>(report.Positions.Count);
        foreach (PythonReviewPositionResult position in report.Positions)
        {
            positions.Add(new GuidedPositionChoice(
                position.Position, position.CSharpChosen, position.PythonChosen, position.Agrees));
        }

        string? chosen = currentCandidateKey ?? report.Criterion.CSharpChosen;
        if (string.IsNullOrWhiteSpace(chosen) && candidates.Count > 0)
        {
            chosen = candidates[0].Key;
        }

        // A review that did not answer carries no candidate at all: the decision still has to name the one in use, and
        // the sentinel says exactly that instead of an empty member the file would refuse.
        if (string.IsNullOrWhiteSpace(chosen))
        {
            chosen = NoCandidateKey;
        }

        return new GuidedPredictionSnapshot(
            nowUtc ?? DateTimeOffset.UtcNow,
            report.ContractVersion,
            report.JunctionClassName,
            report.Status.ToString(),
            report.Message,
            report.Divergence?.ToString(),
            report.Criterion.CSharpChosen,
            report.Criterion.PythonChosen,
            chosen,
            Array.AsReadOnly(positions.ToArray()),
            Array.AsReadOnly(candidates.ToArray()));
    }

    private static PythonReviewMetricComparison? MetricOf(PythonReviewPointComparison point, string name) =>
        point.Metrics.FirstOrDefault(metric => string.Equals(metric.Metric, name, StringComparison.Ordinal));

    private static PythonReviewMetricComparison? MetricOf(PythonReviewCandidateComparison candidate, string name) =>
        candidate.Metrics.FirstOrDefault(metric => string.Equals(metric.Metric, name, StringComparison.Ordinal));
}

/// <summary>One step of the guided plan (T30): what to measure, with which way, where, and under which candidate.</summary>
/// <param name="Id">A stable id, so a measurement is attached to exactly one step.</param>
/// <param name="Kind">What the step captures.</param>
/// <param name="Way">Which way plays.</param>
/// <param name="Position">The physical position: "central", "esquerdo", "direito", "porta-esquerda" or
/// "porta-direita".</param>
/// <param name="PointId">The protocol point of the fixed bench microphone; null for a nearfield step.</param>
/// <param name="CandidateKey">The candidate the step is taken under; null means "under the candidate in use".</param>
/// <param name="Description">The instruction in Portuguese, as the operator reads it.</param>
/// <param name="Required">True when the verdict cannot be read without this step.</param>
public sealed record GuidedMeasurementStep(
    string Id,
    GuidedTrialKind Kind,
    GuidedWay Way,
    string Position,
    string? PointId,
    string? CandidateKey,
    string Description,
    bool Required);

/// <summary>
/// The guided plan (T30): whether a discriminating trial is needed at all, why, and exactly which steps to take. A plan
/// that says <see cref="TrialNeeded"/> false keeps the current candidate and names the reason — a divergence inside the
/// measured repeatability, a divergence that cannot change the choice, or a review that did not answer.
/// </summary>
/// <param name="TrialNeeded">True when the divergence exceeds the repeatability AND can change the choice.</param>
/// <param name="Reason">Why the plan asks for a trial, or why it does not, in Portuguese.</param>
/// <param name="DivergentPositions">The positions where the engines' predictions differ beyond the repeatability (or
/// where the choice flips, for a criterion divergence).</param>
/// <param name="CandidateKeys">The candidates the plan evaluates.</param>
/// <param name="Steps">The steps to take, in the order the operator should take them.</param>
/// <param name="DiscriminatingCandidateKey">The candidate the trial must decide on — the one the divergent engine
/// chooses when it is not the current one; null when the trial is not needed.</param>
/// <param name="RequiresListening">True when a levelled A/B is part of the evidence: a criterion divergence is decided
/// by listening, a calculation divergence by the measured sum.</param>
public sealed record GuidedMeasurementPlan(
    bool TrialNeeded,
    string Reason,
    IReadOnlyList<string> DivergentPositions,
    IReadOnlyList<string> CandidateKeys,
    IReadOnlyList<GuidedMeasurementStep> Steps,
    string? DiscriminatingCandidateKey,
    bool RequiresListening)
{
    /// <summary>The steps the verdict cannot be read without.</summary>
    public IReadOnlyList<GuidedMeasurementStep> RequiredSteps =>
        Array.AsReadOnly(Steps.Where(step => step.Required).ToArray());

    /// <summary>The step named <paramref name="id"/>; null when the plan does not carry it.</summary>
    /// <param name="id">The step's id.</param>
    public GuidedMeasurementStep? StepOf(string? id) =>
        id is null ? null : Steps.FirstOrDefault(step => string.Equals(step.Id, id, StringComparison.Ordinal));
}

/// <summary>One control measurement attached to a decision (T30).</summary>
/// <param name="StepId">The plan step it answers.</param>
/// <param name="Kind">What was measured.</param>
/// <param name="Way">Which way played.</param>
/// <param name="Position">The physical position.</param>
/// <param name="CandidateKey">The candidate the measurement was taken under; null for "the one in use".</param>
/// <param name="LevelDb">The 1/f band level, in dB, on the verification's own band.</param>
/// <param name="WidthOct">The Largura_30 read on the measured sum, in octaves; null when not read.</param>
/// <param name="LossDb">The Perda_de_Soma read on the measured sum, in dB; null when not read.</param>
/// <param name="DipDb">The Vale read on the measured sum, in dB; null when not read.</param>
/// <param name="MeasurementId">The capture the reading came from; null when the reading was typed in.</param>
public sealed record GuidedMeasurement(
    string StepId,
    GuidedTrialKind Kind,
    GuidedWay Way,
    string Position,
    string? CandidateKey,
    double LevelDb,
    double? WidthOct = null,
    double? LossDb = null,
    double? DipDb = null,
    string? MeasurementId = null);

/// <summary>
/// The levelled A/B as the decision reads it (T30): the preference, how equal the loudness of the variants actually was
/// after the trim, and the residual the profile's gain step could not remove. The levels come from the T18 leveler, so
/// the listening is compared at equal loudness and the residual is exactly what the quantisation left.
/// </summary>
/// <remarks>
/// The A/B is evidence only when the listener heard the variants at the SAME loudness. Equality is what makes the
/// preference a judgement of the sound rather than of the level, so the test is that both the difference between the
/// levelled levels and the residual the trim left stay INSIDE the loudness tolerance — never that one exceeds the other.
/// A leveler whose cut was clamped, or a set with fewer than two variants, cannot produce that equality at all, and the
/// listening is then not evidence.
/// </remarks>
/// <param name="PreferredCandidateKey">The candidate the listener preferred; null when they heard no preference.</param>
/// <param name="LevelDifferenceDb">The largest difference of levelled level among the variants heard, in dB.</param>
/// <param name="ResidualDb">The largest residual the trim could not remove, in dB.</param>
/// <param name="Comparisons">How many A/B switches were heard.</param>
/// <param name="LevelledVariants">How many variants the leveler actually levelled; zero when it levelled none.</param>
/// <param name="Clamped">True when the trim of at least one variant stopped at the profile's gain floor, so the leveler
/// could not bring it to the reference's loudness.</param>
public sealed record GuidedAbResult(
    string? PreferredCandidateKey,
    double LevelDifferenceDb,
    double ResidualDb,
    int Comparisons,
    int LevelledVariants = 0,
    bool Clamped = false,
    bool PairLevelled = true)
{
    /// <summary>The fewest switches an A/B needs before it is read at all (T30).</summary>
    public const int MinimumComparisons = 3;

    /// <summary>
    /// How far apart two levelled variants may sit and still count as heard at the same loudness, in dB. A preference
    /// heard with more than this between the variants may be a judgement of level, not of the sound.
    /// </summary>
    public const double LoudnessToleranceDb = 0.5;

    /// <summary>
    /// True when the listening can decide: a preference was heard, enough switches were heard, at least two variants were
    /// levelled including the compared pair without the cut being clamped, and both the levelled level difference and the
    /// residual the trim left stay inside <see cref="LoudnessToleranceDb"/>. A preference heard over an unequal level is
    /// not evidence.
    /// </summary>
    public bool IsConclusive =>
        PreferredCandidateKey is not null &&
        Comparisons >= MinimumComparisons &&
        LevelledVariants >= 2 &&
        PairLevelled &&
        !Clamped &&
        double.IsFinite(LevelDifferenceDb) &&
        double.IsFinite(ResidualDb) &&
        LevelDifferenceDb <= LoudnessToleranceDb &&
        ResidualDb <= LoudnessToleranceDb;

    /// <summary>
    /// Why the listening is not evidence, in Portuguese; null when <see cref="IsConclusive"/> is true. Each reason names
    /// the one thing that failed, so the operator knows what to redo.
    /// </summary>
    public string? InconclusiveReason
    {
        get
        {
            if (PreferredCandidateKey is null)
            {
                return "o ouvinte não declarou preferência";
            }

            if (Comparisons < MinimumComparisons)
            {
                return $"foram ouvidas {Tuning.PtBr.Number(Comparisons)} troca(s) e o mínimo é " +
                       $"{Tuning.PtBr.Number(MinimumComparisons)}";
            }

            if (LevelledVariants < 2)
            {
                return "não houve nivelamento válido: são precisas ao menos duas variantes niveladas";
            }

            if (!PairLevelled)
            {
                return "os candidatos comparados na escuta não estavam entre as variantes efetivamente niveladas";
            }

            if (Clamped)
            {
                return "o corte de nivelamento de uma variante parou no piso de ganho do perfil, então as variantes não " +
                       "foram ouvidas no mesmo nível";
            }

            if (!double.IsFinite(LevelDifferenceDb) || !double.IsFinite(ResidualDb))
            {
                return "a diferença de nível ou o resíduo do nivelamento não é um número finito";
            }

            if (LevelDifferenceDb > LoudnessToleranceDb)
            {
                return $"as variantes ficaram a {Tuning.PtBr.Number(LevelDifferenceDb, 2)} dB de diferença, acima da " +
                       $"tolerância de igualdade de {Tuning.PtBr.Number(LoudnessToleranceDb, 2)} dB";
            }

            if (ResidualDb > LoudnessToleranceDb)
            {
                return $"o resíduo que o passo de ganho não removeu foi de {Tuning.PtBr.Number(ResidualDb, 2)} dB, " +
                       $"acima da tolerância de igualdade de {Tuning.PtBr.Number(LoudnessToleranceDb, 2)} dB";
            }

            return null;
        }
    }

    /// <summary>
    /// The A/B result of the T18 leveler's own output (T30): the level difference, the residual and whether the cut was
    /// clamped are read from the variants <see cref="VariantLeveler"/> levelled, never recomputed here. The preference is
    /// the operator's, stated against the plan's candidates; a preference for anything else is not evidence and reads as
    /// no preference.
    /// </summary>
    /// <param name="variants">The variants <see cref="VariantLeveler"/> levelled.</param>
    /// <param name="preferredCandidateKey">The candidate the listener preferred; null for no preference.</param>
    /// <param name="comparisons">How many A/B switches were heard.</param>
    /// <param name="candidateKeys">The plan's candidates; a preference outside them reads as none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="variants"/> or <paramref name="candidateKeys"/> is
    /// null.</exception>
    public static GuidedAbResult FromLeveled(
        IReadOnlyList<AbVariant> variants,
        string? preferredCandidateKey,
        int comparisons,
        IReadOnlyList<string> candidateKeys,
        IReadOnlyList<string>? requiredCandidateKeys = null,
        IReadOnlyDictionary<string, string>? candidateVariantIds = null)
    {
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentNullException.ThrowIfNull(candidateKeys);

        // The leveler cuts every variant towards the QUIETEST of the three it shows, so that one's levelled level is the
        // reference the others must reach: the difference is measured from it, never from whichever came first.
        double difference = 0.0;
        double residual = 0.0;
        bool clamped = false;
        double reference = variants.Count > 0
            ? variants.Min(variant => variant.LevelledLevelDb)
            : 0.0;
        var levelledIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < variants.Count; i++)
        {
            difference = Math.Max(difference, Math.Abs(variants[i].LevelledLevelDb - reference));
            residual = Math.Max(residual, Math.Abs(variants[i].ResidualDb));
            clamped |= variants[i].Clamped;
            if (!string.IsNullOrWhiteSpace(variants[i].VariantId))
            {
                levelledIds.Add(variants[i].VariantId);
            }
        }

        string? preferred = string.IsNullOrWhiteSpace(preferredCandidateKey)
            ? null
            : candidateKeys.FirstOrDefault(key =>
                string.Equals(key, preferredCandidateKey, StringComparison.Ordinal));

        string? ResolveLevelledId(string key)
        {
            if (levelledIds.Contains(key))
            {
                return key;
            }

            if (candidateVariantIds is not null &&
                candidateVariantIds.TryGetValue(key, out string? variantId) &&
                !string.IsNullOrWhiteSpace(variantId) &&
                levelledIds.Contains(variantId))
            {
                return variantId;
            }

            return null;
        }

        // Every compared candidate (preferred plus required pair) must map to a levelled variant AND distinct
        // candidates must map to DISTINCT levelled variant IDs so two candidates can never alias onto the same variant.
        var comparedKeys = new HashSet<string>(StringComparer.Ordinal);
        if (preferred is not null)
        {
            comparedKeys.Add(preferred);
        }

        if (requiredCandidateKeys is not null)
        {
            foreach (string requiredKey in requiredCandidateKeys)
            {
                if (!string.IsNullOrWhiteSpace(requiredKey))
                {
                    comparedKeys.Add(requiredKey);
                }
            }
        }

        bool allDistinctLevelled = preferred is not null && comparedKeys.Count > 0;
        var usedVariantIds = new HashSet<string>(StringComparer.Ordinal);
        if (allDistinctLevelled)
        {
            foreach (string key in comparedKeys)
            {
                string? resolvedId = ResolveLevelledId(key);
                if (resolvedId is null || !usedVariantIds.Add(resolvedId))
                {
                    allDistinctLevelled = false;
                    break;
                }
            }
        }

        bool pairLevelled = variants.Count >= 2 && allDistinctLevelled;

        return new GuidedAbResult(preferred, difference, residual, comparisons, variants.Count, clamped, pairLevelled);
    }
}

/// <summary>One metric's comparison between a prediction and the measured sum (T30).</summary>
/// <param name="Metric">The metric's name, e.g. "widthOct".</param>
/// <param name="Engine">The engine whose prediction was compared.</param>
/// <param name="Predicted">The predicted value.</param>
/// <param name="Measured">The measured value.</param>
/// <param name="Difference">The absolute difference, in the metric's own unit.</param>
/// <param name="Tolerance">The repeatability the metric was held to.</param>
/// <param name="WithinTolerance">True when the difference is inside the repeatability.</param>
public sealed record GuidedMetricReading(
    string Metric,
    GuidedEngine Engine,
    double Predicted,
    double Measured,
    double Difference,
    double Tolerance,
    bool WithinTolerance);

/// <summary>
/// The decision's verdict (T30): what the evidence showed, which engine's prediction survived the measured sum, which
/// cause the first trial separated, and exactly what was missing when the verdict is inconclusive.
/// </summary>
/// <param name="Verdict">The classification.</param>
/// <param name="Explanation">The verdict in Portuguese, with the numbers it was read at.</param>
/// <param name="CorrectEngine">The engine whose prediction the measured sum confirms; null when none did or the
/// divergence was not about the calculation.</param>
/// <param name="ErringEngine">The engine whose prediction the measured sum refutes; null when none did.</param>
/// <param name="RecommendedCandidateKey">The candidate the evidence recommends; null when it recommends neither.</param>
/// <param name="Cause">The cause the first trial separated; <see cref="GuidedCauseKind.None"/> when its data is
/// incomplete or explains nothing.</param>
/// <param name="CauseExplanation">The cause in Portuguese, with the levels it was read at; null when none.</param>
/// <param name="MissingSteps">The required steps with no measurement, in Portuguese; empty for a decided verdict.</param>
/// <param name="Readings">Every prediction-versus-measurement comparison the verdict was read on.</param>
public sealed record GuidedDecisionOutcome(
    GuidedVerdict Verdict,
    string Explanation,
    GuidedEngine? CorrectEngine,
    GuidedEngine? ErringEngine,
    string? RecommendedCandidateKey,
    GuidedCauseKind Cause,
    string? CauseExplanation,
    IReadOnlyList<string> MissingSteps,
    IReadOnlyList<GuidedMetricReading> Readings)
{
    /// <summary>True when the verdict was reached with the complete evidence the plan asked for.</summary>
    public bool IsDecided => Verdict is not (GuidedVerdict.Pending or GuidedVerdict.Inconclusive);
}

/// <summary>
/// One guided decision as the project keeps it (T30): the predictions taken before the presets were applied, the plan
/// they justify, the control measurements read afterwards, the levelled A/B, and the verdict. The record is immutable;
/// replacing the predictions after the first measurement is refused, so the snapshot always predates the evidence.
/// </summary>
/// <param name="Id">The decision's id, unique within the project.</param>
/// <param name="RoundId">The round the control measurements belong to.</param>
/// <param name="ConfigVersionId">The configuration version the car is dialled on when the decision opens.</param>
/// <param name="CandidateKey">The candidate under trial.</param>
/// <param name="CreatedUtc">When the decision was opened, in UTC.</param>
/// <param name="FinalizedUtc">When the verdict was written, in UTC; null while the decision is open.</param>
/// <param name="RepeatabilityDb">The measured repeatability of a level reading, in dB (≥ 0).</param>
/// <param name="RepeatabilityWidthOct">The measured repeatability of a width reading, in octaves (≥ 0).</param>
/// <param name="Predictions">The predictions as they stood before the presets were applied.</param>
/// <param name="Plan">The plan the predictions justify.</param>
/// <param name="Measurements">The control measurements read after the plan, in the order they were recorded.</param>
/// <param name="Ab">The levelled A/B, when it was heard; null otherwise.</param>
/// <param name="Outcome">The verdict; null while the decision is open.</param>
public sealed record GuidedDecisionRecord(
    string Id,
    string RoundId,
    string ConfigVersionId,
    string CandidateKey,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? FinalizedUtc,
    double RepeatabilityDb,
    double RepeatabilityWidthOct,
    GuidedPredictionSnapshot Predictions,
    GuidedMeasurementPlan Plan,
    IReadOnlyList<GuidedMeasurement> Measurements,
    GuidedAbResult? Ab,
    GuidedDecisionOutcome? Outcome)
{
    /// <summary>The verdict; <see cref="GuidedVerdict.Pending"/> while the decision is open.</summary>
    public GuidedVerdict Verdict => Outcome?.Verdict ?? GuidedVerdict.Pending;

    /// <summary>True when the decision already carries its verdict.</summary>
    public bool IsFinalized => Outcome is not null;

    /// <summary>The measurement that answers <paramref name="stepId"/>: the LAST one recorded, so a remeasurement
    /// replaces the reading without erasing the fact that it was redone.</summary>
    /// <param name="stepId">The step's id.</param>
    public GuidedMeasurement? MeasurementOf(string? stepId)
    {
        if (stepId is null)
        {
            return null;
        }

        GuidedMeasurement? found = null;
        foreach (GuidedMeasurement measurement in Measurements)
        {
            if (string.Equals(measurement.StepId, stepId, StringComparison.Ordinal))
            {
                found = measurement;
            }
        }

        return found;
    }

    /// <summary>
    /// The record with its predictions replaced. Refused once a control measurement is attached: the snapshot exists to
    /// be read before the evidence, and rewriting it afterwards would let a prediction be fitted to what was measured.
    /// </summary>
    /// <param name="predictions">The predictions to record.</param>
    /// <exception cref="ArgumentNullException"><paramref name="predictions"/> is null.</exception>
    /// <exception cref="GuidedDecisionRefusal">A measurement is already attached.</exception>
    public GuidedDecisionRecord WithPredictions(GuidedPredictionSnapshot predictions)
    {
        ArgumentNullException.ThrowIfNull(predictions);
        if (Measurements.Count > 0)
        {
            throw new GuidedDecisionRefusal(
                GuidedDecisionCodes.SealedPredictionsCode,
                $"As previsões da decisão '{Id}' não podem ser substituídas: medições de controle já foram anexadas.");
        }

        return this with { Predictions = predictions };
    }

    /// <summary>The record with one measurement appended. A step measured twice keeps both readings, and the last one is
    /// the one the verdict reads.</summary>
    /// <param name="measurement">The measurement to attach.</param>
    /// <exception cref="ArgumentNullException"><paramref name="measurement"/> is null.</exception>
    /// <exception cref="GuidedDecisionRefusal">The decision is finalized, the step is not in the plan, or a value is not
    /// finite.</exception>
    public GuidedDecisionRecord WithMeasurement(GuidedMeasurement measurement)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        if (IsFinalized)
        {
            throw new GuidedDecisionRefusal(
                GuidedDecisionCodes.AlreadyFinalizedCode,
                $"A decisão '{Id}' já foi finalizada: a medição não pode mais ser anexada.");
        }

        if (Plan.StepOf(measurement.StepId) is null)
        {
            throw new GuidedDecisionRefusal(
                GuidedDecisionCodes.UnknownStepCode,
                $"O plano da decisão '{Id}' não tem a etapa '{measurement.StepId}'.");
        }

        string? problem = FindMeasurementProblem(measurement, $"measurements[{Measurements.Count}]");
        if (problem is not null)
        {
            throw new GuidedDecisionRefusal(GuidedDecisionCodes.InvalidMeasurementCode, problem);
        }

        return this with { Measurements = Array.AsReadOnly(Measurements.Concat(new[] { measurement }).ToArray()) };
    }

    /// <summary>The record with its verdict written. Refused when it already carries one: the first verdict stands.</summary>
    /// <param name="outcome">The verdict.</param>
    /// <param name="nowUtc">When the verdict was written; the current UTC time when null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="outcome"/> is null.</exception>
    /// <exception cref="GuidedDecisionRefusal">The decision is already finalized.</exception>
    public GuidedDecisionRecord WithOutcome(GuidedDecisionOutcome outcome, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (IsFinalized)
        {
            throw new GuidedDecisionRefusal(
                GuidedDecisionCodes.AlreadyFinalizedCode,
                $"A decisão '{Id}' já foi finalizada com o veredito {Verdict}.");
        }

        return this with { Outcome = outcome, FinalizedUtc = nowUtc ?? DateTimeOffset.UtcNow };
    }

    /// <summary>
    /// The first content problem of <paramref name="record"/>, or null when it holds together: a missing identity, a
    /// repeatability that is negative or not finite, a plan whose steps repeat an id, a measurement the plan does not
    /// carry, or a verdict that contradicts the evidence it claims. The references to the project's rounds and versions
    /// belong to <see cref="Projects.ProjectIntegrity"/>, which reads the whole project.
    /// </summary>
    /// <param name="record">The record to check.</param>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is null.</exception>
    public static string? FindProblem(GuidedDecisionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (string.IsNullOrWhiteSpace(record.Id))
        {
            return "o identificador da decisão guiada está vazio";
        }

        if (string.IsNullOrWhiteSpace(record.RoundId) || string.IsNullOrWhiteSpace(record.ConfigVersionId))
        {
            return $"a decisão '{record.Id}' não informa a rodada e a versão de configuração";
        }

        // The candidate is a required member of the file: a decision that names none is refused here, with the same
        // reason the document validator would give, instead of being written and refused on the next load.
        if (string.IsNullOrWhiteSpace(record.CandidateKey))
        {
            return $"o candidato da decisão '{record.Id}' está vazio: use " +
                   $"'{GuidedPredictionSnapshot.NoCandidateKey}' quando nenhum candidato puder ser nomeado";
        }

        if (!double.IsFinite(record.RepeatabilityDb) || record.RepeatabilityDb < 0.0)
        {
            return $"a repetibilidade em dB da decisão '{record.Id}' precisa ser um número finito maior ou igual a zero";
        }

        if (!double.IsFinite(record.RepeatabilityWidthOct) || record.RepeatabilityWidthOct < 0.0)
        {
            return $"a repetibilidade em oitavas da decisão '{record.Id}' precisa ser um número finito maior ou igual a zero";
        }

        if (record.Predictions is null || record.Plan is null)
        {
            return $"a decisão '{record.Id}' precisa das previsões e do plano";
        }

        if (record.Measurements is null)
        {
            return $"falta a lista de medições da decisão '{record.Id}'";
        }

        var stepIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < record.Plan.Steps.Count; i++)
        {
            GuidedMeasurementStep? step = record.Plan.Steps[i];
            if (step is null)
            {
                return $"o plano da decisão '{record.Id}' lista uma etapa vazia";
            }

            if (string.IsNullOrWhiteSpace(step.Id) || !stepIds.Add(step.Id))
            {
                return $"o plano da decisão '{record.Id}' repete ou deixa vazio o identificador da etapa {step.Id}";
            }
        }

        for (int i = 0; i < record.Measurements.Count; i++)
        {
            GuidedMeasurement? measurement = record.Measurements[i];
            string path = string.Create(CultureInfo.InvariantCulture, $"measurements[{i}]");
            if (measurement is null)
            {
                return $"falta o valor de {path}";
            }

            string? problem = FindMeasurementProblem(measurement, path);
            if (problem is not null)
            {
                return problem;
            }

            if (!stepIds.Contains(measurement.StepId))
            {
                return $"{path}.stepId cita a etapa '{measurement.StepId}', que o plano não tem";
            }
        }

        if (record.Ab is { } ab)
        {
            if (!double.IsFinite(ab.LevelDifferenceDb) || ab.LevelDifferenceDb < 0.0 ||
                !double.IsFinite(ab.ResidualDb) || ab.ResidualDb < 0.0)
            {
                return $"a escuta A/B da decisão '{record.Id}' precisa de diferença e resíduo finitos e não negativos";
            }

            if (ab.Comparisons < 0)
            {
                return $"o valor de ab.comparisons da decisão '{record.Id}' precisa ser zero ou maior";
            }
        }

        if (record.Outcome is { } outcome)
        {
            if (record.FinalizedUtc is null)
            {
                return $"falta o valor de finalizedUtc: a decisão '{record.Id}' já tem veredito";
            }

            if (outcome.Verdict == GuidedVerdict.Pending)
            {
                return $"o veredito da decisão '{record.Id}' não pode ser Pending quando já está finalizada";
            }

            if (outcome.MissingSteps is null)
            {
                return $"falta a lista de etapas faltantes do veredito da decisão '{record.Id}'";
            }

            if (outcome.Verdict == GuidedVerdict.Inconclusive && outcome.MissingSteps.Count == 0)
            {
                return $"o veredito inconclusivo da decisão '{record.Id}' precisa dizer o que falta";
            }

            if (outcome.Verdict != GuidedVerdict.Inconclusive && outcome.MissingSteps.Count > 0)
            {
                return $"o veredito {outcome.Verdict} da decisão '{record.Id}' não pode ter etapas faltantes";
            }

            if (outcome.Verdict is GuidedVerdict.ConfirmedChange or GuidedVerdict.KeptOriginal &&
                string.IsNullOrWhiteSpace(outcome.RecommendedCandidateKey))
            {
                return $"o veredito {outcome.Verdict} da decisão '{record.Id}' precisa indicar o candidato recomendado";
            }

            foreach (GuidedMetricReading? reading in outcome.Readings)
            {
                if (reading is null ||
                    !double.IsFinite(reading.Predicted) ||
                    !double.IsFinite(reading.Measured) ||
                    !double.IsFinite(reading.Difference) ||
                    !double.IsFinite(reading.Tolerance))
                {
                    return $"as leituras do veredito da decisão '{record.Id}' precisam de números finitos";
                }
            }
        }
        else if (record.FinalizedUtc is not null)
        {
            return $"o valor de finalizedUtc da decisão '{record.Id}' precisa ser nulo enquanto não há veredito";
        }

        return null;
    }

    private static string? FindMeasurementProblem(GuidedMeasurement measurement, string path)
    {
        if (string.IsNullOrWhiteSpace(measurement.StepId))
        {
            return $"{path}.stepId está vazio";
        }

        if (!Enum.IsDefined(measurement.Kind) || !Enum.IsDefined(measurement.Way))
        {
            return $"{path} tem um tipo de etapa ou uma via inválida";
        }

        if (string.IsNullOrWhiteSpace(measurement.Position))
        {
            return $"{path}.position está vazio";
        }

        if (!double.IsFinite(measurement.LevelDb))
        {
            return $"{path}.levelDb precisa ser um número finito";
        }

        if (!IsFiniteOrNull(measurement.WidthOct) || !IsFiniteOrNull(measurement.LossDb) ||
            !IsFiniteOrNull(measurement.DipDb))
        {
            return $"{path} tem uma métrica que não é um número finito";
        }

        return null;
    }

    private static bool IsFiniteOrNull(double? value) => value is not { } number || double.IsFinite(number);
}
