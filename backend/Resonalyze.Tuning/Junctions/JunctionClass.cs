namespace Resonalyze.Tuning.Junctions;

/// <summary>
/// The method's own reading window and metric bands for one kind of junction (Req. 13.12): where each side's crossover may
/// sit, where the crossing is looked for, the band the response is read on, the dip and the dip-fitting bands, whether the
/// junction is scored by coherent power sum, and the reach of its Margin. The three classes are the constants of the design
/// — the bass, the midbass↔mid and the mid↔tweeter junctions.
/// </summary>
/// <param name="Name">The class as the user reads it.</param>
/// <param name="LowPassBounds">Where the lower way's low-pass may sit, in Hz.</param>
/// <param name="HighPassBounds">Where the upper way's high-pass may sit, in Hz.</param>
/// <param name="CrossingWindow">Where the acoustic crossing is searched for, in Hz.</param>
/// <param name="Grid">The grid the response is read on, in Hz.</param>
/// <param name="DipBand">The band the dip (Vale) is measured in, in Hz.</param>
/// <param name="DipFitBand">The band the dip's offset is fitted over, in Hz.</param>
/// <param name="PowerSum">Score by the coherent power sum instead of the phase width: true from 1 kHz up (Req. 13.11).</param>
/// <param name="ReachMs">The reach of the Margin, in ms: 0.10 below 1 kHz and 0.02 above (Req. 13.3, 13.11).</param>
/// <param name="ThdWarnPercent">The THD above which a candidate of this junction is demoted, in percent (Req. 15.10). The
/// limit is the class's own: a subwoofer tolerates far more distortion than a tweeter, and one number for every junction
/// would either pass an audible tweeter or refuse a usable sub.</param>
public sealed record JunctionClass(
    string Name,
    (double Lo, double Hi) LowPassBounds,
    (double Lo, double Hi) HighPassBounds,
    (double Lo, double Hi) CrossingWindow,
    (double Lo, double Hi) Grid,
    (double Lo, double Hi) DipBand,
    (double Lo, double Hi) DipFitBand,
    bool PowerSum,
    double ReachMs,
    double ThdWarnPercent)
{
    /// <summary>The sub↔midbass junction: 40–200 Hz low-pass, 40–125 Hz high-pass, read on 20–630 Hz. The low-pass reaches
    /// 200 Hz so a sub with an early natural roll-off can still cross acoustically at 80–100 Hz; the acoustic leak gates
    /// (−24 dB at 100·k Hz and −30 dB over 125–200·k Hz) keep it from bleeding into the midbass band.</summary>
    public static JunctionClass Bass { get; } = new(
        Name: "grave",
        LowPassBounds: (40.0, 200.0),
        HighPassBounds: (40.0, 125.0),
        CrossingWindow: (35.0, 200.0),
        Grid: (20.0, 630.0),
        DipBand: (45.0, 110.0),
        DipFitBand: (100.0, 250.0),
        PowerSum: false,
        ReachMs: JunctionConstants.DelayToleranceMs,
        ThdWarnPercent: 10.0);

    /// <summary>The midbass↔mid junction: 150–600 Hz crossovers, read on 20–1600 Hz.</summary>
    public static JunctionClass MidbassMid { get; } = new(
        Name: "midbass-mid",
        LowPassBounds: (150.0, 600.0),
        HighPassBounds: (150.0, 600.0),
        CrossingWindow: (150.0, 800.0),
        Grid: (20.0, 1_600.0),
        DipBand: (180.0, 600.0),
        DipFitBand: (700.0, 1_500.0),
        PowerSum: false,
        ReachMs: JunctionConstants.DelayToleranceMs,
        ThdWarnPercent: 3.0);

    /// <summary>The mid↔tweeter junction: 1.6–5 kHz crossovers, read on 400 Hz–20 kHz, scored by the power sum with a
    /// 0.02 ms margin (Req. 13.11).</summary>
    public static JunctionClass MidTweeter { get; } = new(
        Name: "mid-tweeter",
        LowPassBounds: (1_600.0, 5_000.0),
        HighPassBounds: (2_000.0, 5_000.0),
        CrossingWindow: (1_200.0, 7_000.0),
        Grid: (400.0, 20_000.0),
        DipBand: (1_600.0, 6_300.0),
        DipFitBand: (700.0, 1_500.0),
        PowerSum: true,
        ReachMs: JunctionConstants.UpperDelayToleranceMs,
        ThdWarnPercent: 2.0);

    /// <summary>Every class, in the order the design lists them.</summary>
    public static IReadOnlyList<JunctionClass> All { get; } = Array.AsReadOnly(new[]
    {
        Bass,
        MidbassMid,
        MidTweeter
    });

    /// <summary>The class whose crossing window contains <paramref name="crossoverHz"/>; null when none does.</summary>
    public static JunctionClass? ForCrossover(double crossoverHz) =>
        !double.IsFinite(crossoverHz)
            ? null
            : All.FirstOrDefault(c => crossoverHz >= c.CrossingWindow.Lo && crossoverHz <= c.CrossingWindow.Hi);
}
