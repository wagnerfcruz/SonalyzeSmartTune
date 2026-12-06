using Resonalyze.Tuning.Curves;

namespace Resonalyze.Tuning.Level;

/// <summary>One ISO 266 third-octave band of the residual table (Req. 18.9): its exact base-10 centre and edges, and the
/// nominal label the 31-band EQ shows.</summary>
/// <param name="Index">0 for the 20 Hz band, 30 for the 20 kHz band.</param>
/// <param name="NominalHz">The nominal ISO label: 20, 25, 31.5 … 20000.</param>
/// <param name="CenterHz">The exact centre, 1000·10^((Index − 17)/10) Hz.</param>
/// <param name="LowHz">The lower edge, the centre times 10^(−1/20).</param>
/// <param name="HighHz">The upper edge, the centre times 10^(1/20).</param>
public readonly record struct ThirdOctaveBand(int Index, double NominalHz, double CenterHz, double LowHz, double HighHz);

/// <summary>The 31 base-10 third-octave bands from 20 Hz to 20 kHz (design C5). The first and last bands reach half a band
/// beyond the Grade_Log; <see cref="Support"/> clips them to it.</summary>
public static class ThirdOctaveBands
{
    /// <summary>How many bands the residual table has.</summary>
    public const int Count = 31;

    // Band 0 is n = −17 in 1000·10^(n/10).
    private const int FirstExponent = -17;

    private static readonly double[] Nominal =
    [
        20, 25, 31.5, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800,
        1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500, 16000, 20000
    ];

    /// <summary>The bands, from 20 Hz up.</summary>
    public static IReadOnlyList<ThirdOctaveBand> All { get; } = Build();

    /// <summary>The nominal labels, in band order.</summary>
    public static IReadOnlyList<double> NominalCentersHz { get; } = Array.AsReadOnly(Nominal.ToArray());

    /// <summary>The part of <paramref name="band"/> inside the Grade_Log, 20 Hz to 20 kHz.</summary>
    public static (double LowHz, double HighHz) Support(ThirdOctaveBand band) =>
        (Math.Max(band.LowHz, LogGrid.StartHz), Math.Min(band.HighHz, LogGrid.StopHz));

    private static ThirdOctaveBand[] Build()
    {
        var bands = new ThirdOctaveBand[Count];
        double halfBand = Math.Pow(10.0, 1.0 / 20.0);
        for (int i = 0; i < Count; i++)
        {
            double center = 1_000.0 * Math.Pow(10.0, (FirstExponent + i) / 10.0);
            bands[i] = new ThirdOctaveBand(i, Nominal[i], center, center / halfBand, center * halfBand);
        }

        return bands;
    }
}
