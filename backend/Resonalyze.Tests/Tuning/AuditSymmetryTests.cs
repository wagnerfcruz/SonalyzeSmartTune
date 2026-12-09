using Resonalyze.Dsp;
using Resonalyze.Tuning.Audit;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Sheets;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The audit's example cases for the left/right checks (Req. 15.5, 15.6, 10.14, 24.2): a divergent crossover between the
/// sides of one way fails the symmetry section even with the delays inside the tolerance, and a divergent polarity between
/// the sides of one way fails the polarity section — while the symmetric car passes both.
/// </summary>
public sealed class AuditSymmetryTests
{
    [Fact]
    public void ADivergentCrossoverBetweenTheSidesFailsTheSymmetryEvenWithTheDelaysInTolerance()
    {
        // The counterexample: mb-l dials Butterworth 24 dB/oct at 80 Hz and mb-r dials Linkwitz-Riley 12 dB/oct at 120 Hz,
        // and both sit at 0 ms — so delay_L − delay_R is inside the ±0.10 ms tolerance and only the crossover differs.
        ProjectDocument project = AuditFixtures.Project();
        DspSheet sheet = AuditFixtures.SheetWith(project, "mb-r", row => row with
        {
            HighPass = new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 12, 120.0)
        });

        AuditSection symmetry = AuditFixtures.Audit(project, sheet).Section(AuditService.SymmetryKey)!;

        Assert.Equal(AuditStatus.Failed, symmetry.Status);

        AuditItem crossover = Assert.Single(symmetry.Items.Where(item => item.Key == "lr.midbass.crossover"));
        Assert.True(crossover.Metric.IsAvailable);
        Assert.Equal(1.0, crossover.Metric.Value!.Value, 9);
        Assert.Contains("Linkwitz-Riley", crossover.Detail, StringComparison.Ordinal);
        Assert.Contains("Butterworth", crossover.Detail, StringComparison.Ordinal);
        Assert.NotNull(crossover.Action);
        Assert.Contains("mesmo crossover", crossover.Action!, StringComparison.Ordinal);

        // The delays are still inside the tolerance, so the defect is the crossover's alone — and that is exactly the case
        // the delay check used to miss.
        AuditItem delays = Assert.Single(symmetry.Items.Where(item => item.Key == "lr.midbass"));
        Assert.Equal(0.0, delays.Metric.Value!.Value, 9);
    }

    [Fact]
    public void ADivergentLowPassBetweenTheSidesFailsTheSymmetry()
    {
        ProjectDocument project = AuditFixtures.Project();
        DspSheet sheet = AuditFixtures.SheetWith(project, "mb-r", row => row with
        {
            LowPass = new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 500.0)
        });

        AuditSection symmetry = AuditFixtures.Audit(project, sheet).Section(AuditService.SymmetryKey)!;

        Assert.Equal(AuditStatus.Failed, symmetry.Status);
        AuditItem crossover = Assert.Single(symmetry.Items.Where(item => item.Key == "lr.midbass.crossover"));
        Assert.Contains("Passa-baixas", crossover.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void AFilterOnOneSideAndNoneOnTheOtherFailsTheSymmetry()
    {
        ProjectDocument project = AuditFixtures.Project();
        DspSheet sheet = AuditFixtures.SheetWith(project, "tw-r", row => row with { HighPass = null });

        AuditSection symmetry = AuditFixtures.Audit(project, sheet).Section(AuditService.SymmetryKey)!;

        Assert.Equal(AuditStatus.Failed, symmetry.Status);
        AuditItem crossover = Assert.Single(symmetry.Items.Where(item => item.Key == "lr.tweeter.crossover"));
        Assert.Contains("sem filtro", crossover.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSymmetricCarPassesTheCrossoverCheck()
    {
        ProjectDocument project = AuditFixtures.Project();
        AuditSection symmetry = AuditFixtures.Audit(project, AuditFixtures.Sheet(project))
            .Section(AuditService.SymmetryKey)!;

        foreach (string role in new[] { "midbass", "midrange", "tweeter" })
        {
            AuditItem crossover = Assert.Single(symmetry.Items.Where(item => item.Key == $"lr.{role}.crossover"));
            Assert.Equal(0.0, crossover.Metric.Value!.Value, 9);
        }
    }

    [Fact]
    public void ADivergentPolarityBetweenTheSidesFailsThePolaritySection()
    {
        // mb-r inverted against mb-l: the two sides of one way disagree, which the section must report on its own — reading
        // only the first channel of the role would hide it.
        ProjectDocument project = AuditFixtures.Project();
        DspSheet sheet = AuditFixtures.SheetWith(project, "mb-r", row => row with { Invert = true });

        AuditSection polarity = AuditFixtures.Audit(project, sheet).Section(AuditService.JunctionPolarityKey)!;

        Assert.Equal(AuditStatus.Failed, polarity.Status);
        AuditItem midbass = Assert.Single(polarity.Items.Where(item => item.Key == "sub-midbass.polarity.midbass"));
        Assert.True(midbass.Metric.IsAvailable);
        Assert.Equal(180.0, midbass.Metric.Value!.Value, 9);
        Assert.Contains("polaridades opostas", midbass.Detail, StringComparison.Ordinal);
        Assert.NotNull(midbass.Action);

        // The left side stands for the way in the relative reading, so the junction's own polarity is the dialled 0°.
        AuditItem relative = Assert.Single(polarity.Items.Where(item => item.Key == "sub-midbass.polarity"));
        Assert.Equal(0.0, relative.Metric.Value!.Value, 9);
    }

    [Fact]
    public void TheSymmetricPolarityPasses()
    {
        ProjectDocument project = AuditFixtures.Project();
        AuditSection polarity = AuditFixtures.Audit(project, AuditFixtures.Sheet(project))
            .Section(AuditService.JunctionPolarityKey)!;

        Assert.Equal(AuditStatus.Passed, polarity.Status);
        foreach (string role in new[] { "midbass", "midrange", "tweeter" })
        {
            // A role sits in TWO junctions (the midbass is the upper way of the bass junction and the lower way of the
            // midbass↔mid one), so the check reads every line the role has and requires all of them to be symmetric.
            AuditItem[] items = polarity.Items
                .Where(candidate => candidate.Key.EndsWith(".polarity." + role, StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(items);
            foreach (AuditItem item in items)
            {
                Assert.Equal(0.0, item.Metric.Value!.Value, 9);
            }
        }
    }
}