using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The microphone-placement half of <see cref="CauseSearch"/> (Req. 23.3): the same sum predicted at every point of the
/// protocol the round actually captured, so the best point is one the project has data for — never a guess.
/// </summary>
public static partial class CauseSearch
{
    // ---------------------------------------------------------------------------------------------------------------
    // The microphone at another point: the same sum predicted where the microphone really was.
    // ---------------------------------------------------------------------------------------------------------------

    private static double MicHypothesis(
        VerificationInputs inputs,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        Score baseline,
        ICollection<CauseHypothesis> hypotheses)
    {
        var points = plants
            .Select(plant => plant.PointId)
            .Distinct(StringComparer.Ordinal)
            .Where(WizardPoints.IsProtocolPoint)
            .Order(StringComparer.Ordinal)
            .ToArray();

        double best = 0.0;
        Score bestScore = baseline;
        string? bestPoint = null;
        foreach (string point in points)
        {
            // A sum predicted at a point where any member was not captured has no comparison at all; the walk skips it rather
            // than scoring a partial sum that would "win" by predicting the wrong thing.
            Score score = ScoreAtPoint(inputs.Profile, plants, targets, point, inputs.FrameworkDb);
            if (!Score.TryExplained(baseline, score, out double explained) || !(explained > 1e-15))
            {
                continue;
            }

            // A point is only better when its error is actually smaller over a comparable span of bins: a point that read a
            // handful of bins against a wide one would otherwise win on coverage alone. The grid is shared, so an honest point
            // reads nearly the same bins; half of them is the fewest that still speaks for the band.
            if (!(score.MeanSquare < bestScore.MeanSquare) || score.Bins * 2 < baseline.Bins)
            {
                continue;
            }

            bestScore = score;
            best = explained;
            bestPoint = point;
        }

        if (bestPoint is null || best < MinimumExplained)
        {
            return 0.0;
        }

        hypotheses.Add(new CauseHypothesis(
            CauseKind.MicPosition,
            ChannelId: null,
            Description: $"A soma medida casa melhor com a previsão no ponto {bestPoint}: o microfone parece ter " +
                         "sido posicionado ali, e não no ponto informado.",
            ExplainedFraction: Math.Clamp(best, 0.0, 1.0),
            ErrorBeforeDb: baseline.Db,
            ErrorAfterDb: bestScore.Db));

        return Math.Clamp(best, 0.0, 1.0);
    }

    /// <summary>
    /// The reading over every failing sum at one point, with every member required at that point. <see cref="Score.Empty"/>
    /// when no band could be read there, which the caller treats as "this point explains nothing".
    /// </summary>
    private static Score ScoreAtPoint(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        string pointId,
        double frameworkDb)
    {
        double squared = 0.0;
        double ratio = 0.0;
        int bins = 0;
        foreach (CauseTarget target in targets)
        {
            PredictedSum? sum = SumPredictor.Sum(profile, plants, target.Chains, target.MemberChannelIds, pointId);
            if (sum is null)
            {
                continue;
            }

            foreach (JunctionClass junction in target.Bands)
            {
                if (!TryBand(sum.Spectrum, target.Measured, junction, frameworkDb, out double bandSquared, out double bandRatio, out int bandBins))
                {
                    continue;
                }

                squared += bandSquared;
                ratio += bandRatio;
                bins += bandBins;
            }
        }

        return bins >= VerificationTolerances.MinimumBins ? new Score(squared, ratio, bins) : Score.Empty;
    }
}
