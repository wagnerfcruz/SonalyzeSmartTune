namespace Resonalyze.Tuning.Profiles;

/// <summary>Whole-step arithmetic for device grids. A quotient within <see cref="ToleranceSteps"/> of a tie or of a whole
/// step is read as one, so binary noise never moves a value across a step: 0.145 ms on a 0.01 ms grid is the decimal tie
/// it was typed as and rounds away from zero to 0.15 ms, and a 50 ms ceiling over a 1/96 ms step holds 4800 steps.</summary>
internal static class StepMath
{
    public const double ToleranceSteps = 1e-9;

    private const int MaxDecimalPlaces = 10;
    private const double DecimalFormTolerance = 1e-12;

    /// <summary>Index of the multiple of <paramref name="step"/> nearest to <paramref name="value"/>, ties away from zero.
    /// A double, so every finite input has one; infinite only when the quotient overflows.</summary>
    public static double NearestIndex(double value, double step)
    {
        double quotient = value / step;
        double floor = Math.Floor(quotient);
        if (Math.Abs(quotient - floor - 0.5) <= ToleranceSteps)
        {
            return quotient > 0 ? floor + 1 : floor;
        }

        return Math.Round(quotient, MidpointRounding.AwayFromZero);
    }

    /// <summary>Index of the largest multiple of <paramref name="step"/> at or below <paramref name="value"/>.</summary>
    public static double FloorIndex(double value, double step) => Math.Floor(value / step + ToleranceSteps);

    /// <summary>Index of the smallest multiple of <paramref name="step"/> at or above <paramref name="value"/>.</summary>
    public static double CeilingIndex(double value, double step) => Math.Ceiling(value / step - ToleranceSteps);

    /// <summary>Decimal places that write <paramref name="step"/> exactly (0.01 → 2, 0.5 → 1, 1 → 0), or null for a step
    /// with no short decimal form, such as a 1/96 ms sample period.</summary>
    public static int? DecimalPlaces(double step)
    {
        for (int places = 0; places <= MaxDecimalPlaces; places++)
        {
            if (Math.Abs(Math.Round(step, places) - step) <= step * DecimalFormTolerance)
            {
                return places;
            }
        }

        return null;
    }

    /// <summary><paramref name="index"/> × <paramref name="step"/>, rounded to the step's decimal places so the result is
    /// the double nearest to the decimal the device shows (138 × 0.01 → 1.38, not 1.3800000000000001).</summary>
    public static double Value(double index, double step, int? decimalPlaces)
    {
        double value = index * step;
        if (decimalPlaces is int places)
        {
            value = Math.Round(value, places, MidpointRounding.AwayFromZero);
        }

        // −0.0 would print as "-0".
        return value == 0 ? 0 : value;
    }

    /// <summary>The multiple of <paramref name="step"/> nearest to <paramref name="value"/>. A value too large for double
    /// precision to resolve the grid is its own nearest multiple.</summary>
    public static double Nearest(double value, double step, int? decimalPlaces)
    {
        double index = NearestIndex(value, step);
        if (!double.IsFinite(index))
        {
            return value;
        }

        double result = Value(index, step, decimalPlaces);
        return double.IsFinite(result) ? result : value;
    }
}
