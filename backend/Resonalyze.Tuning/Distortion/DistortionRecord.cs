namespace Resonalyze.Tuning.Distortion;

/// <summary>The harmonic distortion of a native capture on the log grid (Grade_Log, Req. 8.1, 8.2): the fundamental in dB,
/// and the harmonics, THD and noise floor as amplitude ratios to the fundamental. A null entry is a frequency without a
/// reliable reading.</summary>
/// <param name="FrequenciesHz">The frequencies of every curve, ascending.</param>
/// <param name="FundamentalDb">The level of the fundamental, in dB.</param>
/// <param name="HarmonicRatio">By harmonic order, from 2 (HD2) to 5 (HD5).</param>
/// <param name="ThdRatio">The total harmonic distortion.</param>
/// <param name="NoiseFloorRatio">The noise floor.</param>
/// <param name="UnreliableOrders">The harmonic orders the analysis could not isolate.</param>
/// <param name="Warnings">The analysis warnings, in Portuguese.</param>
public sealed record DistortionRecord(
    double[] FrequenciesHz,
    double?[] FundamentalDb,
    IReadOnlyDictionary<int, double?[]> HarmonicRatio,
    double?[] ThdRatio,
    double?[] NoiseFloorRatio,
    IReadOnlyList<int> UnreliableOrders,
    IReadOnlyList<string> Warnings);
