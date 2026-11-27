namespace Resonalyze.Tuning.Junctions;

/// <summary>
/// The method's own constants for junction decisions (Req. 13.1–13.13): the phase window the width is counted in, the
/// Margin's reach, the near-tie tolerances, the dip limit, the subwoofer's level grid, the null's perturbations, the leak
/// thresholds and the triangulation spread. They are the design's table, in one place so the metrics, the ranking and the
/// solver cannot drift apart.
/// </summary>
public static class JunctionConstants
{
    /// <summary>How far from the crossing an angle may stray and still count as in phase (Largura_30).</summary>
    public const double PhaseWindowDeg = 30.0;

    /// <summary>Points per octave the decision grid is read at (Req. 13.12).</summary>
    public const double PointsPerOctave = 96.0;

    /// <summary>The vector average window, in octaves (Req. 13.12).</summary>
    public const double AverageOctaves = 1.0 / 6.0;

    /// <summary>The Margin's reach below 1 kHz, in ms (Req. 13.3).</summary>
    public const double DelayToleranceMs = 0.10;

    /// <summary>The Margin's reach from 1 kHz up, in ms (Req. 13.11).</summary>
    public const double UpperDelayToleranceMs = 0.02;

    /// <summary>Two candidates whose Margins differ by less than this are a near tie (Req. 13.5), in octaves.</summary>
    public const double NearTieMarginOct = 0.02;

    /// <summary>Two candidates whose median losses differ by less than this are a near tie (Req. 13.5), in dB.</summary>
    public const double NearTieLossDb = 0.1;

    /// <summary>A candidate whose median dip falls below this is refused (Req. 13.8), in dB.</summary>
    public const double DipLimitDb = -3.5;

    /// <summary>The subwoofer's relative level grid: −6 to +12 dB in 2 dB steps (Req. 14.1).</summary>
    public const double SubLevelLowDb = -6.0;
    public const double SubLevelHighDb = 12.0;
    public const double SubLevelStepDb = 2.0;

    /// <summary>How far above the crossing's own leak threshold the subwoofer is allowed to be one octave up (Req. 15).</summary>
    public const double LeakDb = -24.0;

    /// <summary>The upper leak threshold, from 125·k to 200·k Hz, in dB.</summary>
    public const double UpperLeakDb = -30.0;

    /// <summary>The bass junction may lose at most this much Margin when an upper candidate recomputes it, in octaves.</summary>
    public const double BassDropOct = 0.1;

    /// <summary>The left/right delay difference window, in ms (Req. 15).</summary>
    public const double LrOffsetToleranceMs = 0.10;

    /// <summary>The triangulation's spread above which the subwoofer's arrival is "mal-posto" (Req. 14.4), in ms.</summary>
    public const double TriangulationSpreadMs = 0.15;

    /// <summary>The default tape prior's standard deviation (Req. 14.8), in ms.</summary>
    public const double TapeSigmaMs = 1.0;

    /// <summary>The tape divergence at which the recommendation warns (Req. 14.9).</summary>
    public const double TapeWarningSigmas = 3.0;

    /// <summary>The read window below 1 kHz: from 5 ms before the peak to 500 ms after it (Req. 13.12), in ms.</summary>
    public const double ReadBelowPreMs = 5.0;
    public const double ReadBelowPostMs = 500.0;

    /// <summary>The cosine taper at the end of the below-1 kHz window, as a fraction of it.</summary>
    public const double ReadBelowTaperFraction = 0.10;

    /// <summary>The read window from 1 kHz up: from 1 ms before the peak to 4 ms after it (Req. 13.12), in ms.</summary>
    public const double ReadAbovePreMs = 1.0;
    public const double ReadAbovePostMs = 4.0;

    /// <summary>The half-Hann taper of the above-1 kHz window's last samples, in ms (Req. 13.12).</summary>
    public const double ReadAboveTaperMs = 2.0;

    /// <summary>The level below which a bin's phase is not trusted, relative to the peak, in dB.</summary>
    public const double PhaseFloorDb = -40.0;

    /// <summary>How far below the band's maximum a bin may sit and still enter the null's robust search, in dB.</summary>
    public const double NullBandFloorDb = 20.0;
}
