using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>Examples of the target curve (Req. 18.1–18.3, 18.10, 18.12). Expected values come from
/// <see cref="LevelAcoustics"/>, which evaluates the shelf through its transfer function and interpolates by a plain scan.</summary>
public class TargetCurveExampleTests
{
    private static TargetCurve Parametric(double boost, double tilt, double corner = 100.0)
    {
        TargetCurveResult result = TargetCurve.CreateParametric(boost, tilt, corner);
        Assert.True(result.IsSuccess, result.Message);
        return result.Curve!;
    }

    private static TargetCurve Imported(string text)
    {
        TargetCurveResult result = TargetCurve.FromRewText(text);
        Assert.True(result.IsSuccess, result.Message);
        return result.Curve!;
    }

    [Fact]
    public void FlatParametricTarget_IsZeroOnTheWholeGrid()
    {
        TargetCurve curve = Parametric(0.0, 0.0);

        Assert.All(curve.OnLogGrid(), point => Assert.InRange(point.Y!.Value, -1e-12, 1e-12));
        Assert.Equal(0.0, curve.LevelAt(TargetCurve.AnchorHz));
    }

    [Fact]
    public void BassShelf_GivesHalfItsBoostAtTheCorner_AndTheFullBoostFarBelow()
    {
        TargetCurve curve = Parametric(12.0, 0.0);

        // A shelf with S = 1 sits exactly halfway, in dB, at its corner: 6 dB of a 12 dB boost, less its tail at 1 kHz.
        Assert.InRange(curve.LevelAt(100.0)!.Value - LevelAcoustics.ParametricDb(100.0, 12.0, 0.0), -1e-4, 1e-4);
        Assert.InRange(curve.LevelAt(100.0)!.Value, 5.99, 6.0);
        Assert.InRange(curve.LevelAt(20.0)!.Value - LevelAcoustics.ParametricDb(20.0, 12.0, 0.0), -1e-9, 1e-9);
        Assert.InRange(curve.LevelAt(20.0)!.Value, 11.9, 12.0);

        IReadOnlyList<CurveValue> grid = curve.OnLogGrid();
        for (int i = 1; i < grid.Count; i++)
        {
            Assert.True(grid[i].Y!.Value <= grid[i - 1].Y!.Value + 1e-12, $"not monotone at {grid[i].X} Hz");
        }
    }

    [Fact]
    public void TiltAlone_MovesExactlyItsSlopePerDecade()
    {
        TargetCurve curve = Parametric(0.0, -1.5);

        Assert.InRange(curve.LevelAt(100.0)!.Value - 1.5, -1e-9, 1e-9);
        Assert.InRange(curve.LevelAt(10_000.0)!.Value + 1.5, -1e-9, 1e-9);
        Assert.InRange(curve.LevelAt(20_000.0)!.Value + (1.5 * Math.Log10(20.0)), -1e-9, 1e-9);
    }

    [Fact]
    public void RewExportWithHeadersAndPhase_IsReadAndNormalisedAt1kHz()
    {
        const string text =
            "* Measurement data measured by REW V5.20.13\n" +
            "* Source: UMIK-1\n" +
            "* Format: 1/48 octave smoothing\n" +
            "* Freq(Hz) SPL(dB) Phase(degrees)\n" +
            "10.0 92.0 10.0\n" +
            "100.0 90.0 -20.0\n" +
            "1000.0 84.0 5.0\n" +
            "10000.0 80.0 0.0\n" +
            "24000.0 78.0 0.0\n";
        TargetCurve curve = Imported(text);
        double[] hz = [10.0, 100.0, 1_000.0, 10_000.0, 24_000.0];
        double[] db = [92.0, 90.0, 84.0, 80.0, 78.0];

        // On the Grade_Log the curve is the file interpolated in ln f, less its level at 1 kHz, exactly.
        foreach (CurveValue point in curve.OnLogGrid())
        {
            double expected = LevelAcoustics.InterpolateLogF(hz, db, point.X)!.Value - 84.0;
            Assert.InRange(point.Y!.Value - expected, -1e-9, 1e-9);
        }

        Assert.Equal(0.0, curve.LevelAt(1_000.0));
        double expected20 = 92.0 - (2.0 * Math.Log(2.0) / Math.Log(10.0)) - 84.0;
        Assert.InRange(curve.LevelAt(20.0)!.Value - expected20, -1e-9, 1e-9);

        // Off the grid a file's kink is read through the grid: within |Δslope|·Δ/4, here 4 dB/decade · 0.00293/4 ≈ 0.003 dB.
        Assert.InRange(curve.LevelAt(100.0)!.Value - 6.0, -0.005, 0.005);
        Assert.InRange(curve.LevelAt(10_000.0)!.Value + 4.0, -0.005, 0.005);
    }

    [Fact]
    public void DecimalCommaFile_ReadsLikeADecimalPointFile()
    {
        TargetCurve comma = Imported("20,5 3,25\n1000 1,5\n20000 -2,75\n");
        TargetCurve point = Imported("20.5 3.25\n1000 1.5\n20000 -2.75\n");

        IReadOnlyList<CurveValue> a = comma.OnLogGrid();
        IReadOnlyList<CurveValue> b = point.OnLogGrid();
        for (int i = 0; i < a.Count; i++)
        {
            Assert.Equal(b[i].Y, a[i].Y);
        }
    }

    [Fact]
    public void PartialCoverage_LeavesNullsOutsideTheFileSpan()
    {
        TargetCurve curve = Imported("100 3\n1000 0\n10000 -3\n");

        Assert.Equal(100.0, curve.CoverageLowHz);
        Assert.Equal(10_000.0, curve.CoverageHighHz);
        foreach (CurveValue point in curve.OnLogGrid())
        {
            Assert.Equal(point.X >= 100.0 && point.X <= 10_000.0, point.HasValue);
        }

        Assert.Null(curve.LevelAt(99.9));
        Assert.Null(curve.LevelAt(10_000.1));
    }

    [Theory]
    [InlineData("", TargetCurveCodes.Empty)]
    [InlineData("   \n  ", TargetCurveCodes.Empty)]
    [InlineData("* Impulse Response data saved by REW V5.20\n0 1\n1 0\n", TargetCurveCodes.IsImpulse)]
    [InlineData("* Freq(Hz) Impedance(ohms)\n20 4\n1000 6\n20000 8\n", TargetCurveCodes.NotDb)]
    [InlineData("20 1\n1000 0\n500 2\n", TargetCurveCodes.NotAscending)]
    [InlineData("1000 0\n", TargetCurveCodes.TooFewPoints)]
    [InlineData("20 1\n1000 NaN\n20000 0\n", TargetCurveCodes.NonFinite)]
    [InlineData("20 1\n1000 Infinity\n20000 0\n", TargetCurveCodes.NonFinite)]
    [InlineData("2000 0\n20000 -1\n", TargetCurveCodes.NoAnchor)]
    [InlineData("990 0\n1010 1\n", TargetCurveCodes.TooNarrow)]
    [InlineData("20 1\nabc def\n1000 0\n", TargetCurveCodes.BadLine)]
    public void UnreadableTargets_AreRefusedWithACodeAndAPortugueseReason(string text, string code)
    {
        TargetCurveResult result = TargetCurve.FromRewText(text);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Curve);
        Assert.Equal(code, result.Code);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.DoesNotContain("the ", result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(25.0, 0.0, 100.0)]
    [InlineData(-1.0, 0.0, 100.0)]
    [InlineData(6.0, -20.0, 100.0)]
    [InlineData(6.0, 13.0, 100.0)]
    [InlineData(6.0, 0.0, 10.0)]
    [InlineData(6.0, 0.0, 301.0)]
    [InlineData(double.NaN, 0.0, 100.0)]
    [InlineData(6.0, double.PositiveInfinity, 100.0)]
    public void ParametersOutsideTheApprovedRanges_AreRefused(double boost, double tilt, double corner)
    {
        TargetCurveResult result = TargetCurve.CreateParametric(boost, tilt, corner);

        Assert.False(result.IsSuccess);
        Assert.Equal(TargetCurveCodes.ParameterOutOfRange, result.Code);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }

    [Fact]
    public void RewRoundTripUnderPtBr_KeepsASharpKinkAt1kHz_AndTheName()
    {
        // 40 dB per decade either side of a kink at 1 kHz: the case where resampling and renormalising would drift.
        double[] hz = [20.0, 500.0, 1_000.0, 2_000.0, 20_000.0];
        double[] db = [-12.0, -12.0, 0.0, -12.0, -12.0];
        TargetCurve curve = TargetCurve.FromRewText(LevelAcoustics.RewText(hz, db), "Alvo São\nPaulo").Curve!;

        TargetCurveResult back;
        string text;
        using (LevelAcoustics.Culture("pt-BR"))
        {
            text = curve.ToRewText();
            back = TargetCurve.FromRewText(text);
        }

        Assert.True(back.IsSuccess, back.Message);
        Assert.Equal("Alvo São Paulo", curve.Name);
        Assert.Equal(curve.Name, back.Curve!.Name);
        IReadOnlyList<CurveValue> before = curve.OnLogGrid();
        IReadOnlyList<CurveValue> after = back.Curve.OnLogGrid();
        Assert.All(before, point => Assert.True(point.HasValue));
        for (int i = 0; i < before.Count; i++)
        {
            Assert.True(after[i].HasValue, $"no value at {after[i].X} Hz after the round trip");
            Assert.InRange(after[i].Y!.Value - before[i].Y!.Value, -0.01, 0.01);
        }

        Assert.Equal(0.0, back.Curve.LevelAt(1_000.0));
        Assert.DoesNotContain(text.Split('\n').Where(line => line.Length > 0 && line[0] != '*'), line => line.Contains(','));
    }

    [Fact]
    public void SpecRoundTrip_IsIdempotent_AndALegacyRawSpecIsNormalised()
    {
        TargetCurve parametric = Parametric(8.0, -1.0, 80.0);
        TargetCurve fromSpec = TargetCurve.FromSpec(parametric.ToSpec()).Curve!;
        Assert.Equal(TargetKind.Parametric, fromSpec.Kind);
        Assert.Equal(parametric.Parametric, fromSpec.Parametric);
        Assert.Equal(parametric.LevelsDb, fromSpec.LevelsDb);

        TargetCurve imported = Imported("30 6\n1000 2\n16000 -1\n");
        TargetCurve again = TargetCurve.FromSpec(imported.ToSpec()).Curve!;
        Assert.Equal(imported.FrequenciesHz, again.FrequenciesHz);
        Assert.Equal(imported.LevelsDb, again.LevelsDb);

        var legacy = new TargetSpec(TargetKind.Imported, "Antiga", null,
            [new TargetPoint(20.0, 5.0), new TargetPoint(1_000.0, 3.0), new TargetPoint(20_000.0, 1.0)]);
        TargetCurve normalised = TargetCurve.FromSpec(legacy).Curve!;
        Assert.Equal(0.0, normalised.LevelAt(1_000.0));
        Assert.InRange(normalised.LevelAt(20.0)!.Value - 2.0, -1e-9, 1e-9);
        Assert.InRange(normalised.LevelAt(20_000.0)!.Value + 2.0, -1e-9, 1e-9);
    }

    [Fact]
    public void Sample_IsNullOutsideTheCoverageAndForFrequenciesThatAreNotPositive()
    {
        TargetCurve curve = Parametric(4.0, -1.0);

        IReadOnlyList<double?> values = curve.Sample([0.0, -5.0, double.NaN, 19.99, 20.0, 20_000.0, 20_000.01]);

        Assert.Null(values[0]);
        Assert.Null(values[1]);
        Assert.Null(values[2]);
        Assert.Null(values[3]);
        Assert.NotNull(values[4]);
        Assert.NotNull(values[5]);
        Assert.Null(values[6]);
    }
}
