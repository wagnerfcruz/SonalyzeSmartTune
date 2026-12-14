using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Import;

public sealed record RewImportFailure(string Code, string Message);

public static class RewImportMessages
{
    internal static RewImportFailure FromParser(RewImportProblem problem) => problem switch
    {
        RewImportProblem.NoHeaders => new("REW_NO_HEADERS",
            "A exportação não tem os cabeçalhos do REW com a base de tempo. Exporte novamente com os cabeçalhos."),
        RewImportProblem.Unreadable => new("REW_UNREADABLE",
            "A exportação contém dados ilegíveis. Exporte novamente como resposta ao impulso em texto."),
        RewImportProblem.WindowApplied => new("REW_WINDOW_APPLIED",
            "A janela de IR foi aplicada: exporte novamente com a janela desligada."),
        RewImportProblem.MinimumPhase => new("REW_MINIMUM_PHASE",
            "A exportação é de fase mínima: o tempo de chegada foi removido."),
        RewImportProblem.NoSampleInterval => new("REW_NO_SAMPLE_INTERVAL",
            "A exportação não informa um intervalo de amostragem válido. Exporte novamente com os cabeçalhos."),
        RewImportProblem.FractionalRate => new("REW_FRACTIONAL_RATE",
            "O intervalo de amostragem da exportação não corresponde a uma taxa inteira em Hz."),
        RewImportProblem.NoStartTime => new("REW_NO_START_TIME",
            "A exportação não informa o tempo inicial. Exporte novamente com os cabeçalhos."),
        RewImportProblem.Truncated => new("REW_TRUNCATED",
            "A exportação está truncada ou foi editada. Exporte novamente o arquivo completo."),
        RewImportProblem.TimeZeroOutsideBuffer => new("REW_T0_OUTSIDE",
            "O instante t = 0 está fora do buffer da resposta ao impulso. Confira a referência de tempo e o deslocamento."),
        RewImportProblem.NormalisedWithoutPeak => new("REW_NORMALISED_NO_PEAK",
            "A exportação foi normalizada sem declarar o valor de pico. Exporte novamente com a normalização desligada."),
        RewImportProblem.Empty => new("REW_EMPTY", "A exportação não contém amostras da resposta ao impulso."),
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null)
    };

    internal static RewImportFailure NoLoopback { get; } = new("REW_NO_LOOPBACK",
        "A medição não usou referência de tempo por loopback: não há tempo absoluto.");

    internal static RewImportFailure RateMismatch(int exportRate, int roundRate) => new("REW_RATE_MISMATCH",
        $"A exportação tem taxa de {PtBr.Number(exportRate)} Hz e a rodada usa {PtBr.Number(roundRate)} Hz. " +
        "Selecione uma rodada com a mesma taxa de amostragem.");

    internal static RewImportFailure ArrivalBeforeReference(double maxDisplacementSeconds) =>
        new("REW_ARRIVAL_BEFORE_REFERENCE",
            "O deslocamento coloca a chegada antes da referência. " +
            // The magnitude of the displacement, in the direction of the reference: the sentence already says "em direção à
            // referência", so a leading minus sign would read as a second, contradictory direction.
            $"O deslocamento máximo em direção à referência é {PtBr.Number(Math.Abs(maxDisplacementSeconds) * 1000)} ms. " +
            $"Use um deslocamento de tempo do REW de pelo menos {PtBr.Number(-Math.Abs(maxDisplacementSeconds) * 1000)} ms.");

    internal static RewImportFailure InvalidTimingOffset { get; } =
        new("REW_INVALID_TIMING_OFFSET", "Informe um deslocamento de tempo finito em segundos.");
}
