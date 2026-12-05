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
        double baseline,
        double baselineEnergy,
        ICollection<CauseHypothesis> hypotheses)
    {
        var points = plants
            .Select(plant => plant.PointId)
            .Distinct(StringComparer.Ordinal)
            .Where(WizardPoints.IsProtocolPoint)
            .Order(StringComparer.Ordinal)
            .ToArray();

        double best = 0.0;
        double bestEnergy = baselineEnergy;
        string? bestPoint = null;
        foreach (string point in points)
        {
            // A sum predicted at a point no member was captured at has nothing to compare with; the walk skips it.
            (double energy, int _) = EnergyAtPoint(inputs.Profile, plants, targets, point);
            if (double.IsNaN(energy) || !(energy < bestEnergy - 1e-15))
            {
                continue;
            }

            bestEnergy = energy;
            best = 1.0 - (energy / baselineEnergy);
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
            ErrorBeforeDb: baseline,
            ErrorAfterDb: VerificationErrorReader.ToDb(bestEnergy, 1)));

        return Math.Clamp(best, 0.0, 1.0);
    }

    /// <summary>
    /// The mean squared relative ratio over every failing sum, at one point, as an energy-like quantity: the caller compares
    /// two of these as a ratio, which is the only domain in which "how much of the error this removes" means anything.
    /// </summary>
    private static (double Energy, int Bins) EnergyAtPoint(
        DeviceProfile profile,
        IReadOnlyList<ChannelPlant> plants,
        IReadOnlyList<CauseTarget> targets,
        string pointId)
    {
        double squared = 0.0;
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
                (double low, double high) = VerificationTolerances.BandOf(junction);
                (double bandSquared, int bandBins) = VerificationErrorReader.Ratios(
                    sum.Spectrum, target.Measured, low, high);
                if (bandBins >= VerificationTolerances.MinimumBins)
                {
                    squared += bandSquared;
                    bins += bandBins;
                }
            }
        }

        return (squared, bins);
    }
}
