using Resonalyze.Tuning.Junctions;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The band levels the A/B is levelled on (Req. 23.4): the energy per octave between 100 Hz and 10 kHz, the band in which a
/// listener judges loudness between two configurations.
/// </summary>
public static class BandLevel
{
    /// <summary>The lower edge of the levelling band, in Hz.</summary>
    public const double LowHz = 100.0;

    /// <summary>The upper edge of the levelling band, in Hz.</summary>
    public const double HighHz = 10_000.0;

    /// <summary>
    /// The 1/f-weighted level of <paramref name="spectrum"/> between <see cref="LowHz"/> and <see cref="HighHz"/>, in dB.
    /// Weighting each bin by 1/f counts every octave the same, so a narrow peak cannot speak for the band. NaN when the band
    /// carries no energy, which the caller reads as "this variant has no level to compare" rather than as 0 dB.
    /// </summary>
    /// <param name="spectrum">The response to read, on the method's decision grid.</param>
    /// <exception cref="ArgumentNullException"><paramref name="spectrum"/> is null.</exception>
    public static double OneOverFLevelDb(PointSpectrum spectrum)
    {
        ArgumentNullException.ThrowIfNull(spectrum);

        double weightedPower = 0.0;
        double weightSum = 0.0;
        for (int i = 0; i < spectrum.Count; i++)
        {
            double hz = spectrum.FrequenciesHz[i];
            if (hz < LowHz || hz > HighHz)
            {
                continue;
            }

            if (spectrum.Values[i] is not { } value)
            {
                continue;
            }

            double magnitude = value.Magnitude;
            if (!(magnitude > 0.0) || !double.IsFinite(magnitude))
            {
                continue;
            }

            double weight = 1.0 / hz;
            weightedPower += weight * magnitude * magnitude;
            weightSum += weight;
        }

        return weightSum > 0.0 && weightedPower > 0.0
            ? 10.0 * Math.Log10(weightedPower / weightSum)
            : double.NaN;
    }

    /// <summary>The median of the finite readings; NaN when there are none.</summary>
    /// <param name="values">The readings to take the median of.</param>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
    public static double Median(IEnumerable<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var finite = values.Where(double.IsFinite).Order().ToArray();
        if (finite.Length == 0)
        {
            return double.NaN;
        }

        int middle = finite.Length / 2;
        return finite.Length % 2 == 1
            ? finite[middle]
            : (finite[middle - 1] + finite[middle]) / 2.0;
    }
}