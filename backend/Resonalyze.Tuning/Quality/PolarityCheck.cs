using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Quality;

/// <summary>
/// The polarity check (Req. 10.12–10.14): each driver's absolute polarity is reported as information, and a pair whose
/// left and right drivers come out opposite with confidence raises the wiring warning. The engine never takes a relative
/// polarity from this: relative polarity is decided only by the sum of the ways (Req. 10.14).
/// </summary>
public static class PolarityCheck
{
    /// <summary>Stable English code of the informational absolute-polarity report (Req. 10.12).</summary>
    public const string AbsoluteCode = "POLARITY_ABSOLUTE";

    /// <summary>Stable English code of the pair check.</summary>
    public const string Code = "POLARITY_MISMATCH";

    /// <summary>The warning of Req. 10.13.</summary>
    public const string Message = "Polaridade L/R divergente: verifique a fiação.";

    /// <summary>Minimum confidence, on each driver, for the pair warning: the estimate is stable enough to act on.</summary>
    public const double MinimumConfidence = 0.5;

    /// <summary>
    /// The absolute polarity of one driver as information (Req. 10.12); never a failure.
    /// </summary>
    /// <param name="estimate">The estimate <see cref="VirtualCrossoverAnalysis.EstimatePolarity"/> returned.</param>
    /// <param name="confidence">How strongly the estimate reads, from 0 to 1.</param>
    public static QualityCheck Absolute(PolarityEstimate estimate, double confidence = 1.0)
    {
        string label = estimate switch
        {
            PolarityEstimate.Positive => "positiva",
            PolarityEstimate.Negative => "negativa",
            _ => "indeterminada"
        };

        return new QualityCheck(
            AbsoluteCode,
            CheckStatus.Passed,
            $"Polaridade absoluta estimada: {label}.",
            estimate switch
            {
                PolarityEstimate.Positive => 1.0,
                PolarityEstimate.Negative => -1.0,
                _ => null
            },
            null)
        {
            // Information only (Req. 10.12): it never decides the verdict (Req. 10.14).
            Informational = true
        };
    }

    /// <summary>
    /// Warns when the left and right drivers of one pair come out opposite with confidence (Req. 10.13); passes when they
    /// agree or when either estimate is not confident enough to say anything.
    /// </summary>
    public static QualityCheck PairCheck(
        PolarityEstimate left, PolarityEstimate right, double confidenceLeft, double confidenceRight)
    {
        bool invalidConfidence =
            !double.IsFinite(confidenceLeft) || !double.IsFinite(confidenceRight) ||
            confidenceLeft < 0.0 || confidenceLeft > 1.0 ||
            confidenceRight < 0.0 || confidenceRight > 1.0;
        double weakest = invalidConfidence ? double.NaN : Math.Min(confidenceLeft, confidenceRight);
        if (left == PolarityEstimate.Unknown || right == PolarityEstimate.Unknown ||
            invalidConfidence || weakest < MinimumConfidence)
        {
            return new QualityCheck(
                Code,
                CheckStatus.NotEvaluated,
                "A polaridade absoluta de um dos lados do par não foi determinada com confiança.",
                null,
                MinimumConfidence);
        }

        bool opposite = left != right;
        return new QualityCheck(
            Code,
            opposite ? CheckStatus.Warning : CheckStatus.Passed,
            opposite
                ? $"{Message} (esquerdo {Describe(left)}, direito {Describe(right)})."
                : $"Polaridade dos dois lados do par coerente ({Describe(left)}).",
            opposite ? 1.0 : 0.0,
            MinimumConfidence);
    }

    private static string Describe(PolarityEstimate estimate) =>
        estimate == PolarityEstimate.Negative ? "negativa" : "positiva";
}
