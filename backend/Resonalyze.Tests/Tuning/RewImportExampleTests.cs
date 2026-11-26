using System.Globalization;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Import;
using Resonalyze.Tuning.Projects;
using Xunit;

namespace Resonalyze.Tests.Tuning;

public sealed class RewImportExampleTests
{
    internal static readonly RewImportRequest Request = new("sub", ChannelRole.Subwoofer, ChannelSide.Mono, "p5");
    internal static readonly RoundContext Round = new("r1", 48_000);
    private static readonly RewImportCase Example = new(48_000, 96, 48, 4, -0.25, true);

    public static TheoryData<int, string, string> Refusals => new()
    {
        { (int)RewExportMutation.WindowApplied, "REW_WINDOW_APPLIED",
            "A janela de IR foi aplicada: exporte novamente com a janela desligada." },
        { (int)RewExportMutation.MinimumPhase, "REW_MINIMUM_PHASE",
            "A exportação é de fase mínima: o tempo de chegada foi removido." },
        { (int)RewExportMutation.NoLoopback, "REW_NO_LOOPBACK",
            "A medição não usou referência de tempo por loopback: não há tempo absoluto." },
        { (int)RewExportMutation.DifferentRate, "REW_RATE_MISMATCH",
            "A exportação tem taxa de 96000 Hz e a rodada usa 48000 Hz. Selecione uma rodada com a mesma taxa de amostragem." },
        { (int)RewExportMutation.NoHeaders, "REW_NO_HEADERS",
            "A exportação não tem os cabeçalhos do REW com a base de tempo. Exporte novamente com os cabeçalhos." },
        { (int)RewExportMutation.Truncated, "REW_TRUNCATED",
            "A exportação está truncada ou foi editada. Exporte novamente o arquivo completo." },
        { (int)RewExportMutation.NormalisedWithoutPeak, "REW_NORMALISED_NO_PEAK",
            "A exportação foi normalizada sem declarar o valor de pico. Exporte novamente com a normalização desligada." },
        { (int)RewExportMutation.TimeZeroOutsideBuffer, "REW_T0_OUTSIDE",
            "O instante t = 0 está fora do buffer da resposta ao impulso. Confira a referência de tempo e o deslocamento." },
        { (int)RewExportMutation.ArrivalBeforeReference, "REW_ARRIVAL_BEFORE_REFERENCE",
            "O deslocamento coloca a chegada antes da referência. O deslocamento máximo em direção à referência é 1 ms. " +
            "Use um deslocamento de tempo do REW de pelo menos -1 ms." }
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void RefusesInvalidExportsWithExactPortugueseMessages(int mutation, string code, string message)
    {
        RewExportMutation change = (RewExportMutation)mutation;
        string text = RewImpulseTextWriter.Mutate(Example.Write(), change, 96_000);
        var request = change == RewExportMutation.ArrivalBeforeReference
            ? Request with { TimingOffsetSeconds = -0.00125 }
            : Request;

        RewImportResult result = RewImportService.Import(text, request, Round);
        Assert.Null(result.Capture);
        Assert.Equal(new RewImportFailure(code, message), result.Failure);
    }

    [Fact]
    public void ImportsNormalisedExportWithAbsoluteTimeAndRewMetadata()
    {
        RewImportResult result = RewImportService.Import(Example.Write(), Request, Round);

        Assert.Null(result.Failure);
        RewImportedCapture capture = Assert.IsType<RewImportedCapture>(result.Capture);
        Assert.Equal(Request, capture.Request);
        Assert.Equal(Round.RoundId, capture.RoundId);
        Assert.Equal(CaptureSource.Rew, capture.Source);
        Assert.True(capture.HasLoopbackReference);
        Assert.False(capture.CalibrationApplied);
        Assert.Null(capture.Coherence);
        Assert.Null(capture.Distortion);
        Assert.Equal(10, capture.LowFrequencyHz);
        Assert.Equal(24_000, capture.HighFrequencyHz);
        Assert.Equal(-0.25, capture.ImpulseResponse[48], precision: 10);
    }

    [Theory]
    [InlineData(-0.001, 0)]
    [InlineData(0.00025, 60)]
    public void AppliesTimingOffsetInRewConvention(double offsetSeconds, int expectedPeak)
    {
        RewImportResult result = RewImportService.Import(
            Example.Write(), Request with { TimingOffsetSeconds = offsetSeconds }, Round);

        Assert.Null(result.Failure);
        RewImportedCapture capture = Assert.IsType<RewImportedCapture>(result.Capture);
        Assert.Equal(expectedPeak, capture.ArrivalSamples, precision: 10);
        Assert.Equal(-0.25, capture.ImpulseResponse[expectedPeak], precision: 10);
    }

    [Fact]
    public void ParserPreservesLegacyErrorAndExposesTypedProblem()
    {
        string text = RewImpulseTextWriter.Mutate(Example.Write(), RewExportMutation.WindowApplied, 96_000);
        Assert.False(RewImpulseResponseTextFile.TryParse(text, out var legacyFile, out string? legacyMessage));
        Assert.False(RewImpulseResponseTextFile.TryParse(text, out var file, out string? message, out var code));
        Assert.Null(legacyFile);
        Assert.Null(file);
        Assert.Equal(legacyMessage, message);
        Assert.Equal(RewImportProblem.WindowApplied, code);
    }

    internal static RewImportFailure ExpectedFailure(RewExportMutation mutation, RewImportedCapture original, int otherRate)
    {
        object[] expected = Assert.Single(Refusals, row => (int)row[0] == (int)mutation);
        string code = (string)expected[1];
        string message = (string)expected[2];
        if (mutation == RewExportMutation.DifferentRate)
        {
            message = FormattableString.Invariant(
                $"A exportação tem taxa de {otherRate} Hz e a rodada usa {original.SampleRateHz} Hz. ") +
                "Selecione uma rodada com a mesma taxa de amostragem.";
        }
        else if (mutation == RewExportMutation.ArrivalBeforeReference)
        {
            CultureInfo portuguese = CultureInfo.GetCultureInfo("pt-BR");
            double limitMs = original.ArrivalSamples * 1000 / original.SampleRateHz;
            message = "O deslocamento coloca a chegada antes da referência. " +
                $"O deslocamento máximo em direção à referência é {limitMs.ToString("0.##########", portuguese)} ms. " +
                $"Use um deslocamento de tempo do REW de pelo menos {(-limitMs).ToString("0.##########", portuguese)} ms.";
        }

        return new RewImportFailure(code, message);
    }
}
