using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtask 13.3 (Req. 18.1–18.3, 18.10): the target routes — import a REW file, compose the parametric target, export the
/// session's target — and the setup screen's import, all delegated to <see cref="TargetCurve"/>. The handlers are static, so
/// the tests call them without a server.
/// </summary>
public sealed class TargetEndpointsTests
{
    private static readonly string Harman = LevelAcoustics.RewText([20.0, 100.0, 1_000.0, 10_000.0, 20_000.0], [9.0, 6.0, 3.0, 0.0, -1.5]);

    private static WizardSessionState Session() => new(new InMemoryCaptureSession());

    private static TargetCurveDto Success(Results<JsonHttpResult<TargetCurveDto>, ProblemHttpResult> result) =>
        Assert.IsType<JsonHttpResult<TargetCurveDto>>(result.Result).Value!;

    private static ProblemHttpResult Problem<T>(Results<T, ProblemHttpResult> result)
        where T : IResult => Assert.IsType<ProblemHttpResult>(result.Result);

    // Records compare their lists by reference: two specs are the same target when their parts are.
    private static void AssertSameSpec(TargetSpec expected, TargetSpec? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.Kind, actual!.Kind);
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Parametric, actual.Parametric);
        Assert.Equal(expected.Points, actual.Points);
    }

    private static double At(TargetCurveDto dto, double hz) =>
        dto.Curve.Where(point => point.Y is not null).OrderBy(point => Math.Abs(Math.Log(point.X / hz))).First().Y!.Value;

    [Fact]
    public void ImportingARewFile_MakesItTheSessionsTarget_AnchoredAt1kHz()
    {
        WizardSessionState state = Session();

        TargetCurveDto dto = Success(TargetEndpoints.Import(new TargetImportRequest(Harman, "Harman do teste"), state));

        // The file reads 3 dB at 1 kHz: the target keeps its shape and is moved to 0 dB there.
        Assert.Equal(TargetKind.Imported, dto.Spec.Kind);
        Assert.Equal("Harman do teste", dto.Spec.Name);
        Assert.InRange(TargetCurve.FromSpec(dto.Spec).Curve!.LevelAt(1_000.0)!.Value, -1e-9, 1e-9);
        Assert.InRange(At(dto, 20.0) - 6.0, -0.05, 0.05);
        Assert.InRange(dto.CoverageLowHz, 19.999, 20.001);
        Assert.InRange(dto.CoverageHighHz, 19_999.0, 20_001.0);
        Assert.Equal(LogGrid.Default.Count, dto.Curve.Count);
        AssertSameSpec(dto.Spec, state.GetSnapshot().Target);
    }

    [Fact]
    public void ARefusedFile_IsA400WithTheTargetsCodeAndReason_AndTheSessionKeepsItsTarget()
    {
        WizardSessionState state = Session();
        TargetCurveDto kept = Success(TargetEndpoints.Import(new TargetImportRequest(Harman), state));

        (string Text, string Code, string Reason)[] refusals =
        [
            ("   ", TargetCurveCodes.Empty, "está vazio"),
            ("* Freq(Hz) SPL(dB)\n20 1.0\n1000 NaN\n20000 0.0\n", TargetCurveCodes.NonFinite, "não é número"),
            (LevelAcoustics.RewText([20.0, 200.0], [3.0, 0.0]), TargetCurveCodes.NoAnchor, "precisa cobrir 1 kHz"),
        ];
        foreach ((string text, string code, string reason) in refusals)
        {
            ProblemHttpResult problem = Problem(TargetEndpoints.Import(new TargetImportRequest(text), state));
            Assert.Equal(400, problem.StatusCode);
            Assert.Equal(code, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
            Assert.Contains(reason, (string)problem.ProblemDetails.Extensions[ApiProblems.MessageKey]!, StringComparison.Ordinal);
        }

        ProblemHttpResult missing = Problem(TargetEndpoints.Import(null, state));
        Assert.Equal(TargetEndpoints.InvalidRequestCode, missing.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        AssertSameSpec(kept.Spec, state.GetSnapshot().Target);
    }

    [Fact]
    public void TheParametricTarget_IsComposedAndAdopted_AndAParameterOutOfRangeIsRefusedInPortuguese()
    {
        WizardSessionState state = Session();

        TargetCurveDto dto = Success(TargetEndpoints.Parametric(new TargetParametricRequest(6.0, -1.0), state));

        Assert.Equal(TargetKind.Parametric, dto.Spec.Kind);
        Assert.Equal(new ParametricTarget(6.0, TargetCurve.DefaultLfCornerHz, -1.0), dto.Spec.Parametric);
        Assert.InRange(At(dto, 1_000.0), -0.01, 0.01);
        Assert.True(At(dto, 30.0) > 5.0, "the 6 dB shelf is on the target below its corner");
        AssertSameSpec(dto.Spec, state.GetSnapshot().Target);

        ProblemHttpResult boost = Problem(TargetEndpoints.Parametric(new TargetParametricRequest(25.0, 0.0), state));
        Assert.Equal(TargetCurveCodes.ParameterOutOfRange, boost.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Contains("entre 0 e 20 dB", (string)boost.ProblemDetails.Extensions[ApiProblems.MessageKey]!, StringComparison.Ordinal);
        ProblemHttpResult corner = Problem(TargetEndpoints.Parametric(new TargetParametricRequest(6.0, 0.0, 20.5), state));
        Assert.Contains("entre 40 e 300 Hz", (string)corner.ProblemDetails.Extensions[ApiProblems.MessageKey]!, StringComparison.Ordinal);
        ProblemHttpResult incomplete = Problem(TargetEndpoints.Parametric(new TargetParametricRequest(6.0, null), state));
        Assert.Equal(TargetEndpoints.InvalidRequestCode, incomplete.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        AssertSameSpec(dto.Spec, state.GetSnapshot().Target);
    }

    [Fact]
    public void TheExport_IsTheSessionsTargetAsARewFile_ThatReadsBackTheSameCurve_WhateverTheCulture()
    {
        WizardSessionState state = Session();
        TargetCurveDto adopted = Success(TargetEndpoints.Parametric(new TargetParametricRequest(8.5, -1.5, 120.0, "Alvo: João/porta-malas"), state));

        FileContentHttpResult file;
        using (LevelAcoustics.Culture("pt-BR"))
        {
            file = Assert.IsType<FileContentHttpResult>(TargetEndpoints.Export(state).Result);
        }

        Assert.Equal("text/plain; charset=utf-8", file.ContentType);
        Assert.Equal("Alvo_ João_porta-malas.txt", file.FileDownloadName);
        string text = Encoding.UTF8.GetString(file.FileContents.Span);
        Assert.DoesNotContain(",", text.Split('\n').Last(line => line.Length > 0), StringComparison.Ordinal);
        TargetCurve back = TargetCurve.FromRewText(text).Curve!;
        TargetCurve original = TargetCurve.FromSpec(adopted.Spec).Curve!;
        IReadOnlyList<CurveValue> before = original.OnLogGrid();
        IReadOnlyList<CurveValue> after = back.OnLogGrid();
        for (int i = 0; i < before.Count; i++)
        {
            Assert.InRange(after[i].Y!.Value - before[i].Y!.Value, -0.01, 0.01);
        }

        Assert.Equal("Alvo: João/porta-malas", back.Name);
    }

    [Fact]
    public void TheExportWithoutATarget_IsA404ThatSaysWhatToDo()
    {
        ProblemHttpResult problem = Problem(TargetEndpoints.Export(Session()));

        Assert.Equal(404, problem.StatusCode);
        Assert.Equal(TargetEndpoints.NoTargetCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Contains("importe um arquivo do REW", (string)problem.ProblemDetails.Extensions[ApiProblems.MessageKey]!, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSetupScreensImport_ReturnsTheTargetCurvesCanonicalSpec_AndItsReasons()
    {
        var result = WizardSetupEndpoints.ImportTarget(new WizardSetupEndpoints.TargetFile("harman.txt", Harman));

        TargetSpec spec = Assert.IsType<JsonHttpResult<TargetSpec>>(result.Result).Value!;
        Assert.Equal(TargetKind.Imported, spec.Kind);
        Assert.Equal("harman.txt", spec.Name);
        Assert.Equal(TargetCurve.FromRewText(Harman, "harman.txt").Curve!.ToSpec().Points, spec.Points);
        Assert.Contains(spec.Points, point => point.FrequencyHz == 1_000.0 && point.LevelDb == 0.0);

        ProblemHttpResult refused = Assert.IsType<ProblemHttpResult>(WizardSetupEndpoints.ImportTarget(
            new WizardSetupEndpoints.TargetFile("curta.txt", LevelAcoustics.RewText([20.0, 200.0], [3.0, 0.0]))).Result);
        Assert.Equal("INVALID_WIZARD_SETUP", refused.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Contains("precisa cobrir 1 kHz", (string)refused.ProblemDetails.Extensions[ApiProblems.MessageKey]!, StringComparison.Ordinal);
        Assert.IsType<ProblemHttpResult>(WizardSetupEndpoints.ImportTarget(null).Result);
    }

    [Fact]
    public void FileNames_DropWhatASystemRefuses_AndEndInTxtOnce()
    {
        Assert.Equal("curva-alvo.txt", TargetEndpoints.FileName("  "));
        Assert.Equal("a_b_c.txt", TargetEndpoints.FileName("a/b\\c"));
        Assert.Equal("alvo.TXT", TargetEndpoints.FileName("alvo.TXT"));
        Assert.Equal("x_y.txt", TargetEndpoints.FileName("x\ny."));
    }
}
