using Resonalyze.Api.Endpoints;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>The crossovers endpoint's bass target (Req. 13.8, 15.9) is the <see cref="TargetCurve"/> on the bass grid: the
/// same curve the level stage reads and the export writes, and the flat line, said, when the stored target is unreadable.</summary>
public sealed class BassTargetEndpointsTests
{
    private static readonly double[] Grid = JunctionReader.GridOf(JunctionClass.Bass);

    [Fact]
    public void WithoutATarget_TheBassGridIsFlat_AndNothingIsSaid()
    {
        (IReadOnlyList<double?> target, WizardMessage? problem) = WizardEndpoints.BassTarget(null);

        Assert.Equal(Grid.Length, target.Count);
        Assert.All(target, value => Assert.Equal(0.0, value));
        Assert.Null(problem);
    }

    [Fact]
    public void TheParametricTarget_IsTheRbjShelf_AtHalfItsGainAtTheCorner()
    {
        var spec = new TargetSpec(TargetKind.Parametric, "Alvo", new ParametricTarget(6.0, 100.0, 0.0), []);

        (IReadOnlyList<double?> target, WizardMessage? problem) = WizardEndpoints.BassTarget(spec);

        Assert.Null(problem);
        Assert.Equal(TargetCurve.FromSpec(spec).Curve!.Sample(Grid), target);

        // The S = 1 shelf is at half its gain in dB at its corner: 3 dB at 100 Hz, where B/√(1 + (f/fc)⁴) read 4.24 dB.
        int corner = Enumerable.Range(0, Grid.Length).MinBy(i => Math.Abs(Math.Log(Grid[i] / 100.0)));
        Assert.InRange(target[corner]!.Value, 2.9, 3.1);
        Assert.InRange(target[0]!.Value, 5.9, 6.0);
    }

    [Fact]
    public void AnImportedTarget_IsAnchoredAt1kHz_AndHasNoValueBelowWhatItCovers()
    {
        var spec = new TargetSpec(
            TargetKind.Imported, "Curto", null, [new(30.0, 4.0), new(1_000.0, 1.0), new(20_000.0, 0.0)]);

        (IReadOnlyList<double?> target, WizardMessage? problem) = WizardEndpoints.BassTarget(spec);

        Assert.Null(problem);
        for (int i = 0; i < Grid.Length; i++)
        {
            if (Grid[i] < 30.0 * (1.0 - 1e-9))
            {
                Assert.Null(target[i]);
            }
            else
            {
                // 4 dB at 30 Hz and 1 dB at 1 kHz, linear in log f, less the 1 dB at 1 kHz.
                double expected = 4.0 - (3.0 * Math.Log(Grid[i] / 30.0) / Math.Log(1_000.0 / 30.0)) - 1.0;
                Assert.InRange(target[i]!.Value - expected, -1e-9, 1e-9);
            }
        }
    }

    [Fact]
    public void AnUnreadableTarget_FallsBackToFlat_AndThePlanIsToldWhy()
    {
        var spec = new TargetSpec(TargetKind.Imported, "Sem 1 kHz", null, [new(20.0, 3.0), new(200.0, 0.0)]);

        (IReadOnlyList<double?> target, WizardMessage? problem) = WizardEndpoints.BassTarget(spec);

        Assert.All(target, value => Assert.Equal(0.0, value));
        Assert.NotNull(problem);
        Assert.Equal(TargetCurveCodes.NoAnchor, problem!.Code);
        Assert.Equal(WizardMessageSeverity.Warning, problem.Severity);
        Assert.Contains("precisa cobrir 1 kHz", problem.Message, StringComparison.Ordinal);
        Assert.Contains("usam o alvo plano", problem.Message, StringComparison.Ordinal);
    }
}
