using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tuning.Quality;

/// <summary>Reads a magnitude curve's slope between two frequencies, interpolated in log frequency.</summary>
public static class MagnitudeSlope
{
    /// <summary>The value of <paramref name="curve"/> at <paramref name="hz"/>, interpolated linearly in log frequency
    /// between its two neighbouring points; null when a neighbour has no value or the curve does not reach the
    /// frequency.</summary>
    public static double? ValueAt(IReadOnlyList<CurveValue> curve, double hz)
    {
        ArgumentNullException.ThrowIfNull(curve);
        if (!(hz > 0.0))
        {
            return null;
        }

        int above = -1;
        for (int i = 0; i < curve.Count; i++)
        {
            if (!curve[i].HasValue)
            {
                continue;
            }

            if (curve[i].X == hz)
            {
                return curve[i].Y;
            }

            if (curve[i].X > hz)
            {
                above = i;
                break;
            }
        }

        if (above <= 0)
        {
            return null;
        }

        CurveValue lower = curve[above - 1];
        CurveValue upper = curve[above];
        if (!lower.HasValue || !upper.HasValue || !(lower.X > 0.0) || !(upper.X > lower.X))
        {
            return null;
        }

        double span = Math.Log(upper.X) - Math.Log(lower.X);
        if (!(span > 0.0))
        {
            return null;
        }

        double fraction = (Math.Log(hz) - Math.Log(lower.X)) / span;
        return lower.Y!.Value + fraction * (upper.Y!.Value - lower.Y!.Value);
    }

    /// <summary>The slope between <paramref name="lowHz"/> and <paramref name="highHz"/> in dB per octave; null when either
    /// read falls in a gap.</summary>
    public static double? DbPerOctave(IReadOnlyList<CurveValue> curve, double lowHz, double highHz)
    {
        ArgumentNullException.ThrowIfNull(curve);
        if (!(lowHz > 0.0) || !(highHz > lowHz))
        {
            return null;
        }

        double? low = ValueAt(curve, lowHz);
        double? high = ValueAt(curve, highHz);
        return low is { } l && high is { } h ? (h - l) / Math.Log2(highHz / lowHz) : null;
    }

}

/// <summary>
/// The forgotten-subsonic check (Req. 11.7): the subwoofer's decision magnitude, with the declared chain already removed,
/// rises more than <see cref="WarningSlopeDbPerOctave"/> between 12 and 20 Hz while no high-pass is declared, which points
/// at a subsonic filter left on in the DSP and never stated.
/// </summary>
/// <remarks>
/// The band is narrow and low on purpose. A forgotten Butterworth of 24 dB/oct at 20 Hz barely changes the slope between
/// 20 and 35 Hz (about 4 dB/octave), but adds about 20 dB/octave between 12 and 20 Hz, while a sealed subwoofer with cabin
/// gain sits near 0 and a vented one below tuning near 12 dB/octave. The check is heuristic: it warns, it never blocks a
/// decision.
/// </remarks>
public static class ForgottenSubsonicDetector
{
    /// <summary>Stable English code of the check.</summary>
    public const string Code = "SUBSONIC_UNDECLARED";

    /// <summary>Lower read frequency, in Hz.</summary>
    public const double LowHz = 12.0;

    /// <summary>Upper read frequency, in Hz.</summary>
    public const double HighHz = 20.0;

    /// <summary>Slopes above this, with no ≤high-pass declared, warn.</summary>
    public const double WarningSlopeDbPerOctave = 18.0;

    /// <summary>The warning text of Req. 11.7.</summary>
    public const string Message =
        "Possível subsônico ativo e não declarado: confira o DSP e declare o filtro.";

    /// <summary>
    /// Checks the subwoofer's decision magnitude against its declared chain (Req. 11.7). Not evaluated when the measured
    /// band starts above <paramref name="lowestMeasuredHz"/>'s read frequency — the slope would be an extrapolation — or
    /// when the curve has no value at either read. Warns when the slope passes
    /// <see cref="WarningSlopeDbPerOctave"/> and no high-pass is declared; passes otherwise.
    /// </summary>
    /// <param name="subMagnitude">The subwoofer's magnitude in dB on a frequency curve, the declared chain removed.</param>
    /// <param name="declared">The chain declared for the subwoofer's channel.</param>
    /// <param name="lowestMeasuredHz">The lowest frequency the capture measured, in Hz.</param>
    public static QualityCheck Check(
        IReadOnlyList<CurveValue> subMagnitude, DeclaredChain declared, double lowestMeasuredHz)
    {
        ArgumentNullException.ThrowIfNull(subMagnitude);
        ArgumentNullException.ThrowIfNull(declared);

        if (!(lowestMeasuredHz <= LowHz))
        {
            return new QualityCheck(
                Code,
                CheckStatus.NotEvaluated,
                $"A banda medida do subwoofer começa em {PtBr.Number(Math.Max(0.0, lowestMeasuredHz))} Hz, acima de " +
                $"{PtBr.Number(LowHz)} Hz, então a queda entre {PtBr.Number(LowHz)} e {PtBr.Number(HighHz)} Hz não " +
                $"pôde ser lida. Meça o sub com varredura a partir de {PtBr.Number(10.0)} Hz.",
                null,
                WarningSlopeDbPerOctave);
        }

        double? slope = MagnitudeSlope.DbPerOctave(subMagnitude, LowHz, HighHz);
        if (slope is not { } measured || !double.IsFinite(measured))
        {
            return new QualityCheck(
                Code,
                CheckStatus.NotEvaluated,
                $"A magnitude do subwoofer não tem valor entre {PtBr.Number(LowHz)} e {PtBr.Number(HighHz)} Hz, " +
                "então a inclinação não pôde ser medida.",
                null,
                WarningSlopeDbPerOctave);
        }

        if (declared.HasHighPass)
        {
            return new QualityCheck(
                Code,
                CheckStatus.Passed,
                $"Inclinação de {PtBr.Number(measured)} dB/oct entre {PtBr.Number(LowHz)} e {PtBr.Number(HighHz)} Hz, " +
                "com passa-altas declarado no canal do subwoofer.",
                measured,
                WarningSlopeDbPerOctave);
        }

        if (measured > WarningSlopeDbPerOctave)
        {
            return new QualityCheck(
                Code,
                CheckStatus.Warning,
                $"{Message} Inclinação de {PtBr.Number(measured)} dB/oct entre {PtBr.Number(LowHz)} e " +
                $"{PtBr.Number(HighHz)} Hz, acima de {PtBr.Number(WarningSlopeDbPerOctave)} dB/oct, e nenhum " +
                "passa-altas declarado no canal do subwoofer.",
                measured,
                WarningSlopeDbPerOctave);
        }

        return new QualityCheck(
            Code,
            CheckStatus.Passed,
            $"Inclinação de {PtBr.Number(measured)} dB/oct entre {PtBr.Number(LowHz)} e {PtBr.Number(HighHz)} Hz, " +
            "como se espera de um subwoofer sem subsônico ativo.",
            measured,
            WarningSlopeDbPerOctave);
    }
}
